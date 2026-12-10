// Dich vu chuyen doi du lieu bien do song WiFi CSI sang chuoi JSON chuan y te FHIR R4 Observation.
// Chi thuc hien kiem tra dau vao va dong goi JSON trong bo nho; khong ghi truc tiep xuong SQL Server.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HospitalUsers.DTOs.FhirObservation;

namespace HospitalUsers.Services.FhirObservation;

// Cai dat bo chuyen doi CSI sang FHIR R4 Observation dung System.Text.Json va TimeProvider cua du an.
public sealed class FhirObservationService(TimeProvider? clock = null) : IFhirObservationService
{
    // Bieu thuc chinh quy kiem tra ma benh nhan theo chuan FHIR Id: chi gom chu cai ASCII, so, dau cham va dau gach ngang.
    private static readonly Regex FhirPatientIdPattern = new(
        @"\A[A-Za-z0-9.-]+\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private readonly TimeProvider timeProvider = clock ?? TimeProvider.System;

    // Kiem tra ma benh nhan va du lieu CSI, sau do tao chuoi JSON tai nguyen FHIR R4 Observation.
    public FhirObservationResult ConvertCsi(CsiObservationInputDto input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!TryValidateObservationInputs(input.PatientId, input.CsiAmplitudeString,
                out string patientId, out string csiData, out FhirObservationOutcome error))
        {
            return new(error);
        }

        // Du lieu CSI la thong so vo tuyen tho; day khong phai ket luan chan doan y khoa hay phat hien te nga.
        // Su dung he thong ma noi bo urn:hospitalusers:csi thay vi ma LOINC lam sang chinh thuc.
        string fhirJson = SerializeObservation(csiData, timeProvider.GetUtcNow(), patientId);

        // Luong chuyen doi nay chi tra ve JSON FHIR va khong goi co so du lieu SQL.
        return new(FhirObservationOutcome.Success, fhirJson);
    }

    // Kiem tra va dong goi thong tin quan sat benh nhan do Bac si gui kem dinh danh nguoi thuc hien.
    public FhirObservationResult ConvertDoctorObservation(
        DoctorObservationInputDto input, string doctorStaffId, string doctorFullName)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!TryValidateObservationInputs(input.PatientId, input.ObservationData,
                out string patientId, out string observationData, out FhirObservationOutcome error))
        {
            return new(error);
        }

        string category = string.IsNullOrWhiteSpace(input.ObservationType)
            ? "Patient Clinical Observation"
            : input.ObservationType.Trim();
        string? patientName = string.IsNullOrWhiteSpace(input.PatientName) ? null : input.PatientName.Trim();
        string? room = string.IsNullOrWhiteSpace(input.RoomNumber) ? null : input.RoomNumber.Trim();

        // Dong goi tai nguyen FHIR R4 Observation cho quan sat cua Bac si, khong luu DB rieng cho FHIR.
        var payload = new Dictionary<string, object?>
        {
            ["resourceType"] = "Observation",
            ["id"] = Guid.NewGuid().ToString("D"),
            ["status"] = "final",
            ["code"] = new
            {
                coding = new[]
                {
                    new
                    {
                        system = "urn:hospitalusers:observation",
                        code = "DOCTOR-OBS",
                        display = "Doctor Patient Observation"
                    }
                },
                text = category
            },
            ["subject"] = patientName is null
                ? (object)new { reference = $"Patient/{patientId}" }
                : new { reference = $"Patient/{patientId}", display = patientName },
            ["performer"] = new[]
            {
                new
                {
                    reference = $"Practitioner/{doctorStaffId}",
                    display = doctorFullName
                }
            },
            ["effectiveDateTime"] = timeProvider.GetUtcNow().ToUniversalTime().ToString("o"),
            ["valueString"] = observationData
        };

        if (room is not null)
        {
            payload["note"] = new[] { new { text = $"Room: {room}" } };
        }

        return new(FhirObservationOutcome.Success, JsonSerializer.Serialize(payload));
    }

    // Ham dung chung kiem tra dinh danh benh nhan theo chuan FHIR Id va kich thuoc du lieu quan sat.
    private static bool TryValidateObservationInputs(
        string? rawPatientId,
        string? rawData,
        out string patientId,
        out string data,
        out FhirObservationOutcome error)
    {
        patientId = rawPatientId?.Trim() ?? string.Empty;
        data = rawData?.Trim() ?? string.Empty;

        // Tu choi neu ma benh nhan bi bo trong.
        if (string.IsNullOrWhiteSpace(patientId))
        {
            error = FhirObservationOutcome.MissingPatientId;
            return false;
        }

        // Tu choi neu chuoi du lieu quan sat / CSI bi bo trong.
        if (string.IsNullOrWhiteSpace(data))
        {
            error = FhirObservationOutcome.MissingCsiData;
            return false;
        }

        // Kiem tra phong thu theo chieu sau: gioi han toi da 64 ky tu va chi nhan ky tu hop le theo mau FHIR Id.
        if (patientId.Length > CsiObservationInputDto.MaxPatientIdLength ||
            !FhirPatientIdPattern.IsMatch(patientId))
        {
            error = FhirObservationOutcome.InvalidPatientId;
            return false;
        }

        // Kiem tra do dai ky tu va so byte UTF-8 khong vuot qua gioi han 64 KiB cho phep.
        if (data.Length > CsiObservationInputDto.MaxCsiLength ||
            Encoding.UTF8.GetByteCount(data) > CsiObservationInputDto.MaxCsiLength)
        {
            error = FhirObservationOutcome.InvalidCsiLength;
            return false;
        }

        error = FhirObservationOutcome.Success;
        return true;
    }

    // Ham dung chung tao chuoi JSON FHIR R4 Observation cho ca luong benh nhan (co Subject) va luong theo phong.
    public static string SerializeObservation(string csiData, DateTimeOffset effectiveUtc, string? patientId = null)
    {
        if (string.IsNullOrWhiteSpace(patientId))
        {
            return JsonSerializer.Serialize(new
            {
                resourceType = "Observation",
                id = Guid.NewGuid().ToString("D"),
                status = "final",
                code = new
                {
                    coding = new[]
                    {
                        new
                        {
                            system = "urn:hospitalusers:csi",
                            code = "CSI-WIFI",
                            display = "Raw WiFi Channel State Information"
                        }
                    }
                },
                effectiveDateTime = effectiveUtc.ToUniversalTime().ToString("o"),
                valueString = csiData
            });
        }

        return JsonSerializer.Serialize(new
        {
            resourceType = "Observation",
            id = Guid.NewGuid().ToString("D"),
            status = "final",
            code = new
            {
                coding = new[]
                {
                    new
                    {
                        system = "urn:hospitalusers:csi",
                        code = "CSI-WIFI",
                        display = "Raw WiFi Channel State Information"
                    }
                },
                text = "Raw WiFi Channel State Information"
            },
            subject = new
            {
                reference = $"Patient/{patientId}"
            },
            effectiveDateTime = effectiveUtc.ToUniversalTime().ToString("o"),
            valueString = csiData
        });
    }
}
