using System.Security.Cryptography.X509Certificates;
using Hospital.Imaging;

namespace HospitalApi;

/// <summary>Kết nối đến Azure FHIR và Orthanc, tách cấu hình của từng dịch vụ.</summary>
internal sealed class CloudImagingArchive : IImagingArchive, IDisposable
{
    private readonly Lazy<(FhirClient Client, HttpClient Http, X509Certificate2 Certificate)> fhir;
    private readonly Lazy<(DicomWebClient Client, HttpClient Http, X509Certificate2 Certificate)> orthanc;

    /// <summary>Chỉ nạp chứng thư và tạo kết nối khi có yêu cầu hình ảnh.</summary>
    /// <param name="config">Cấu hình Imaging chứa URL, danh tính và đường dẫn PFX.</param>
    public CloudImagingArchive(IConfiguration config)
    {
        var section = config.GetSection("Imaging");
        fhir = new(() =>
        {
            var origin = ImagingTransport.HttpsBase(section["Fhir:BaseUrl"]);
            var cert = ImagingTransport.LoadCertificate(section["Fhir:CertificatePath"], section["Fhir:CertificatePassword"]);
            var http = ImagingTransport.CreateHttp();
            try
            {
                return (new FhirClient(http, origin, ImagingTransport.FhirTokens(
                    origin, section["Fhir:TenantId"], section["Fhir:ClientId"], cert)), http, cert);
            }
            catch
            {
                http.Dispose();
                cert.Dispose();
                throw;
            }
        });
        orthanc = new(() =>
        {
            var origin = ImagingTransport.HttpsBase(section["Orthanc:BaseUrl"]);
            var cert = ImagingTransport.LoadCertificate(section["Orthanc:CertificatePath"],
                section["Orthanc:CertificatePassword"], forTls: true);
            try
            {
                var http = ImagingTransport.CreateHttp(cert, useProxy: false, trustedCaPath: section["Orthanc:TrustedCaPath"]);
                return (new DicomWebClient(http, origin), http, cert);
            }
            catch
            {
                cert.Dispose();
                throw;
            }
        });
    }

    /// <summary>Tìm nghiên cứu, loại trừ kết quả trùng và giới hạn phân trang.</summary>
    /// <param name="fhirPatientId">Mã logic Patient đã xác minh từ cơ sở dữ liệu.</param>
    /// <param name="limit">Số nghiên cứu tối đa cần lấy.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<IReadOnlyList<ImagingStudy>> ListStudies(string fhirPatientId, int limit, CancellationToken ct)
    {
        var client = fhir.Value.Client;
        var page = await client.Search("ImagingStudy", "patient", "Patient/" + fhirPatientId, limit, "-started", ct);
        var studies = new List<ImagingStudy>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var pages = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            foreach (var resource in page.Resources)
            {
                var study = Map(FhirStudy.Parse(resource));
                if (study.Subject != "Patient/" + fhirPatientId || !ids.Add(study.Id))
                    throw new InvalidDataException("FHIR search returned an inconsistent study.");
                studies.Add(study);
            }
            if (studies.Count >= limit || page.Next is null) break;
            if (pages.Count >= 16 || !pages.Add(page.Next))
                throw new InvalidDataException("FHIR search exceeded its continuation limit.");
            page = await client.ContinueSearch("ImagingStudy", page.Next, ct);
        }
        return studies.OrderByDescending(s => s.Started).ThenBy(s => s.Id, StringComparer.Ordinal).Take(limit).ToArray();
    }

    /// <summary>Đọc một ImagingStudy theo mã tài nguyên.</summary>
    /// <param name="studyId">Mã logic ImagingStudy.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<ImagingStudy?> FindStudy(string studyId, CancellationToken ct)
    {
        var resource = await fhir.Value.Client.Read("ImagingStudy", studyId, ct);
        return resource is null ? null : Map(FhirStudy.Parse(resource.Value));
    }

    /// <summary>Chuyển bộ UID đã kiểm tra cho máy khách Orthanc.</summary>
    /// <param name="instance">Ba UID của ảnh.</param>
    /// <param name="maxBytes">Giới hạn dung lượng PNG.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<byte[]?> RenderFirstFrame(DicomInstance instance, int maxBytes, CancellationToken ct) =>
        orthanc.Value.Client.RenderFirstFrame(new(instance.StudyUid, instance.SeriesUid, instance.SopInstanceUid), maxBytes, ct);

    /// <summary>Chuyển kết quả FHIR sang hợp đồng kho nội bộ.</summary>
    /// <param name="study">Nghiên cứu đã được phân tích.</param>
    private static ImagingStudy Map(FhirStudy study) => new(study.Id, study.PatientReference, study.Started, study.Modalities,
        study.Image is { } image ? new(image.StudyUid, image.SeriesUid, image.SopInstanceUid) : null);

    /// <summary>Giải phóng HTTP và chứng thư cho các dịch vụ đã khởi tạo.</summary>
    public void Dispose()
    {
        if (fhir.IsValueCreated)
        {
            fhir.Value.Http.Dispose();
            fhir.Value.Certificate.Dispose();
        }
        if (orthanc.IsValueCreated)
        {
            orthanc.Value.Http.Dispose();
            orthanc.Value.Certificate.Dispose();
        }
    }
}
