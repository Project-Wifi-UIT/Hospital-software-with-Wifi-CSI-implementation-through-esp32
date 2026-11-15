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

        string patientId = input.PatientId?.Trim() ?? string.Empty;
        string csiData = input.CsiAmplitudeString?.Trim() ?? string.Empty;

        // Tu choi neu ma benh nhan bi bo trong.
        if (string.IsNullOrWhiteSpace(patientId))
        {
            return new(FhirObservationOutcome.MissingPatientId);
        }

        // Tu choi neu chuoi du lieu CSI bi bo trong.
        if (string.IsNullOrWhiteSpace(csiData))
        {
            return new(FhirObservationOutcome.MissingCsiData);
        }

        // Kiem tra phong thu theo chieu sau: gioi han toi da 64 ky tu va chi nhan ky tu hop le theo mau FHIR Id.
        if (patientId.Length > CsiObservationInputDto.MaxPatientIdLength ||
            !FhirPatientIdPattern.IsMatch(patientId))
        {
            return new(FhirObservationOutcome.InvalidPatientId);
        }

        // Kiem tra do dai ky tu va so byte UTF-8 khong vuot qua gioi han 64 KiB cho phep.
        if (csiData.Length > CsiObservationInputDto.MaxCsiLength ||
            Encoding.UTF8.GetByteCount(csiData) > CsiObservationInputDto.MaxCsiLength)
        {
            return new(FhirObservationOutcome.InvalidCsiLength);
        }

        // Du lieu CSI la thong so vo tuyen tho; day khong phai ket luan chan doan y khoa hay phat hien te nga.
        // Su dung he thong ma noi bo urn:hospitalusers:csi thay vi ma LOINC lam sang chinh thuc.
        string fhirJson = SerializeObservation(csiData, timeProvider.GetUtcNow(), patientId);

        // Luong chuyen doi nay chi tra ve JSON FHIR va khong goi co so du lieu SQL.
        return new(FhirObservationOutcome.Success, fhirJson);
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
