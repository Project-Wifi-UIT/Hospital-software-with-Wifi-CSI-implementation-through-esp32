using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Hospital.Imaging;

namespace HospitalImagingImporter;

/// <summary>Xác minh, lưu và công bố ImagingStudy sau khi kiểm tra tệp gốc.</summary>
/// <param name="fhir">Máy khách FHIR với quyền đọc và ghi.</param>
/// <param name="dicom">Máy khách mTLS với quyền DICOMweb của công cụ nhập.</param>
/// <param name="patientSystem">URI của hệ định danh bệnh nhân bệnh viện.</param>
public sealed class StudyImporter(FhirClient fhir, DicomWebClient dicom, string patientSystem)
{
    private const string ObservationSystem = "urn:hospital:synthetic-observation";

    /// <summary>Tạo có điều kiện và xác minh Patient cùng Observation tổng hợp.</summary>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<string> Seed(string patientId, CancellationToken ct)
    {
        if (!DicomFixture.IsDemoPatient(patientId)) throw new InvalidDataException("Use a synthetic DEMO- patient ID.");
        string match = patientSystem + "|" + patientId;
        await fhir.ConditionalCreate("Patient", match, new
        {
            resourceType = "Patient", identifier = new[] { new { system = patientSystem, value = patientId } },
            name = new[] { new { text = "Synthetic Demo Patient" } }
        }, ct);
        string id = await FindPatient(patientId, ct);
        var subject = new { reference = "Patient/" + id };
        await fhir.ConditionalCreate("Observation", ObservationSystem + "|" + patientId, new
        {
            resourceType = "Observation", status = "final",
            identifier = new[] { new { system = ObservationSystem, value = patientId } },
            code = new { text = "Synthetic demo observation" }, subject,
            valueString = "Generated data for interoperability demonstration"
        }, ct);
        var observation = await One("Observation", ObservationSystem + "|" + patientId, ct);
        if (observation is null || !HasIdentifier(observation.Value, ObservationSystem, patientId) ||
            observation.Value.Property("subject").Text("reference") != subject.reference)
            throw new InvalidDataException("Synthetic Observation did not resolve to the same patient.");
        return id;
    }

    /// <summary>Kiểm tra chỉ đọc hoặc ghi tuần tự Orthanc rồi Azure FHIR.</summary>
    /// <param name="fixture">Tệp DICOM tổng hợp đã phân tích.</param>
    /// <param name="mappedFhirId">Mã logic Patient do HospitalApi trả về.</param>
    /// <param name="validateOnly">Chỉ đối chiếu dữ liệu và không gửi thao tác tạo khi được bật.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<string?> Execute(DicomFixture fixture, string mappedFhirId, bool validateOnly, CancellationToken ct)
    {
        string id = await FindPatient(fixture.PatientId, ct);
        if (id != mappedFhirId) throw new InvalidDataException("Hospital mapping disagrees with the FHIR patient.");
        string reference = "Patient/" + id;
        var existing = await FindStudy(fixture, reference, ct);
        bool stored = await dicom.HasMatchingInstance(fixture.Uids, fixture.PatientId, ct);
        if (stored)
            await VerifyOriginal(fixture, ct);
        else if (existing is not null)
            throw new InvalidDataException("FHIR points to a missing archive instance. Restore the trusted archive before retrying.");

        // Khi chỉ xác minh, hoặc khi nghiên cứu khớp hoàn toàn, giữ nguyên dữ liệu hai dịch vụ.
        if (validateOnly) return existing?.Id;
        if (existing is not null) return existing.Id;

        if (!stored)
        {
            try { await dicom.Store(fixture.Bytes, ct); }
            catch (Exception ex) when (Uncertain(ex, ct))
            {
                // Xác minh bằng QIDO-RS và byte gốc khi phản hồi ghi có thể bị mất.
            }
            if (!await dicom.HasMatchingInstance(fixture.Uids, fixture.PatientId, ct))
                throw new IOException("Archive storage is unconfirmed. Retry with the same fixture.");
            await VerifyOriginal(fixture, ct);
        }

        try { await fhir.ConditionalCreate("ImagingStudy", StudyIdentifier(fixture), CreateStudy(fixture, reference), ct); }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            // 412 từ thao tác tạo có điều kiện phải được người vận hành đối chiếu.
            throw new InvalidDataException("FHIR rejected the conditional create. Operator review is required.", ex);
        }
        catch (Exception ex) when (Uncertain(ex, ct))
        {
            // Tìm lại theo UID để phân biệt đã ghi với lỗi trước khi ghi.
        }

        return (await FindStudy(fixture, reference, ct))?.Id
            ?? throw new IOException("FHIR publication is unconfirmed. Retry with the same fixture.");
    }

    /// <summary>Xác minh có đúng một Patient theo hệ và mã đã cấu hình.</summary>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private async Task<string> FindPatient(string patientId, CancellationToken ct)
    {
        var patient = await One("Patient", patientSystem + "|" + patientId, ct);
        if (patient is null || !HasIdentifier(patient.Value, patientSystem, patientId) ||
            patient.Value.Text("id") is not { } id || !ImagingTransport.IsId(id))
            throw new InvalidDataException("Expected exactly one verified FHIR Patient.");
        return id;
    }

    /// <summary>Tìm ImagingStudy theo UID và kiểm tra bệnh nhân cùng UID ảnh.</summary>
    /// <param name="fixture">Tệp DICOM tổng hợp đã phân tích.</param>
    /// <param name="reference">Tham chiếu Patient trong FHIR.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private async Task<FhirStudy?> FindStudy(DicomFixture fixture, string reference, CancellationToken ct)
    {
        var resource = await One("ImagingStudy", StudyIdentifier(fixture), ct);
        if (resource is null) return null;
        var study = FhirStudy.Parse(resource.Value);
        if (study.PatientReference != reference || study.Image != fixture.Uids)
            throw new InvalidDataException("Existing ImagingStudy has a conflicting patient or instance.");
        return study;
    }

    /// <summary>Từ chối định danh mơ hồ, kể cả khi máy chủ phân trang.</summary>
    /// <param name="type">Loại tài nguyên cần tìm.</param>
    /// <param name="identifier">Hệ và giá trị định danh FHIR.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private async Task<JsonElement?> One(string type, string identifier, CancellationToken ct)
    {
        var page = await fhir.Search(type, "identifier", identifier, 2, null, ct);
        if (page.Resources.Count > 1 || page.Next is not null)
            throw new InvalidDataException("FHIR identifier matched an ambiguous result.");
        return page.Resources.Count == 0 ? null : page.Resources[0];
    }

    /// <summary>Đọc DICOM gốc từ Orthanc và đối chiếu bộ UID cùng mã băm.</summary>
    /// <param name="fixture">Tệp DICOM tổng hợp đã phân tích.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private async Task VerifyOriginal(DicomFixture fixture, CancellationToken ct)
    {
        var bytes = await dicom.RetrieveOriginal(fixture.Uids, DicomFixture.MaxBytes, ct);
        var remote = DicomFixture.Parse(bytes, fixture.PatientId);
        if (remote.Uids != fixture.Uids ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), SHA256.HashData(fixture.Bytes)))
            throw new InvalidDataException("Archived instance does not match the original DICOM bytes.");
    }

    /// <summary>Tạo giá trị tìm ImagingStudy bằng định danh DICOM chuẩn.</summary>
    /// <param name="fixture">Tệp DICOM tổng hợp đã phân tích.</param>
    private static string StudyIdentifier(DicomFixture fixture) =>
        FhirStudy.UidSystem + "|" + FhirStudy.OidPrefix + fixture.Uids.StudyUid;

    /// <summary>Kiểm tra định danh chính xác trên tài nguyên trả về.</summary>
    /// <param name="resource">Tài nguyên FHIR dạng JSON.</param>
    /// <param name="system">URI của hệ định danh.</param>
    /// <param name="value">Giá trị định danh cần so khớp.</param>
    private static bool HasIdentifier(JsonElement resource, string system, string value) =>
        resource.Array("identifier").Any(i => i.Text("system") == system && i.Text("value") == value);

    /// <summary>Nhận biết lỗi truyền và lỗi máy chủ có thể xảy ra sau khi đã ghi.</summary>
    /// <param name="ex">Lỗi nhận được từ thao tác mạng.</param>
    /// <param name="ct">Tín hiệu từ bên gọi để phân biệt hủy chủ động.</param>
    private static bool Uncertain(Exception ex, CancellationToken ct) => !ct.IsCancellationRequested &&
        (ex is HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError }
            or TimeoutException or OperationCanceledException);

    /// <summary>Tạo tài nguyên R4 liên kết một Patient và một ảnh.</summary>
    /// <param name="fixture">Tệp DICOM tổng hợp đã phân tích.</param>
    /// <param name="subject">Tham chiếu Patient trong FHIR.</param>
    private static object CreateStudy(DicomFixture fixture, string subject)
    {
        var modality = new { system = "http://dicom.nema.org/resources/ontology/DCM", code = fixture.Modality };
        var study = new Dictionary<string, object>
        {
            ["resourceType"] = "ImagingStudy", ["status"] = "available",
            ["identifier"] = new[] { new { system = FhirStudy.UidSystem, value = FhirStudy.OidPrefix + fixture.Uids.StudyUid } },
            ["subject"] = new { reference = subject }, ["modality"] = new[] { modality },
            ["numberOfSeries"] = 1, ["numberOfInstances"] = 1,
            ["series"] = new[]
            {
                new { uid = fixture.Uids.SeriesUid, modality, numberOfInstances = 1,
                    instance = new[] { new { uid = fixture.Uids.SopInstanceUid,
                        sopClass = new { system = "urn:ietf:rfc:3986", code = FhirStudy.OidPrefix + fixture.SopClass } } } }
            }
        };
        if (fixture.StudyDate is not null) study["started"] = fixture.StudyDate;
        return study;
    }
}
