// Dinh nghia cac kieu du lieu phu va bo xuat JSON chuan HL7 FHIR R4 Patient cho cong benh nhan.
// Thuan .NET (khong phu thuoc WinForms/Drawing) de dung chung an toan giua HospitalUsers va HospitalApi.
using System.Text.Encodings.Web;
using System.Text.Json;

namespace HospitalUsers.Models;

// Dinh danh benh nhan theo cau truc FHIR Patient.identifier (chinh thuc hoac dinh danh phu).
public sealed record PatientIdentifier(
    string System,
    string Value,
    string TypeLabel,
    string Use = "official");

// Phuong thuc lien lac cua benh nhan theo FHIR Patient.telecom (phone, email).
public sealed record PatientTelecom(
    string System,
    string Value,
    string Use);

// Dia chi cu tru cua benh nhan theo FHIR Patient.address.
public sealed record PatientAddress(
    string Use,
    string Line,
    string District,
    string City,
    string Country,
    string PostalCode)
{
    // Dinh dang dia chi day du, bo qua cac thanh phan trong.
    public string ToDisplayString() =>
        string.Join(", ", new[] { Line, District, City, Country }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
}

// Thong tin nguoi lien he khan cap theo FHIR Patient.contact.
public sealed record PatientEmergencyContact(
    string FullName,
    string RelationshipCode,
    string RelationshipDisplay,
    string Phone,
    string? Address = null);

// Ngon ngu giao tiep uu tien theo FHIR Patient.communication.
public sealed record PatientCommunication(
    string LanguageCode,
    string LanguageDisplay,
    bool Preferred = true);

// Thong tin tong quan trang thai thiet bi ho tro tai phong benh (chi mang tinh tham khao, khong phai chan doan).
public sealed record PatientRoomSensorOverview(
    string RoomId,
    string DeviceStatusLabel,
    string SupportSummary,
    DateTimeOffset LastCheckedAt);

// Muc dong thuan chia se / giam sat ho tro cua benh nhan (Consent).
public sealed record PatientConsentItem(
    string ConsentId,
    string Category,
    string Title,
    string Description,
    bool Granted,
    DateTimeOffset UpdatedAt,
    string PolicyVersion);

// Ban ghi lich su truy cap ho so benh nhan (Privacy & Audit).
public sealed record PatientAccessHistoryEntry(
    string AuditId,
    DateTimeOffset AccessedAt,
    string ActorDisplay,
    string ActorRole,
    string Purpose,
    string Scope,
    string Decision);

// Bo chuyen doi ho so PatientProfile sang tai nguyen JSON chuan HL7 FHIR R4 Patient.
public static class FhirPatientJsonSerializer
{
    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // Xuat chuoi JSON tai nguyen HL7 FHIR R4 Patient (chi phuc vu tra cuu / trinh dien cau truc du lieu gia lap).
    public static string ToFhirR4Json(PatientProfile patient)
    {
        ArgumentNullException.ThrowIfNull(patient);

        var identifiers = (patient.Identifiers.Count > 0
                ? patient.Identifiers
                : [new PatientIdentifier("urn:hospital-demo:patient-id", patient.PatientId, "Mã hồ sơ bệnh nhân")])
            .Select(id => new Dictionary<string, object?>
            {
                ["use"] = id.Use,
                ["type"] = new Dictionary<string, object?>
                {
                    ["text"] = id.TypeLabel
                },
                ["system"] = id.System,
                ["value"] = id.Value
            })
            .ToArray();

        var telecoms = (patient.Telecoms.Count > 0
                ? patient.Telecoms
                : new[]
                {
                    new PatientTelecom("phone", patient.Phone, "mobile"),
                    new PatientTelecom("email", patient.Email, "home")
                })
            .Where(t => !string.IsNullOrWhiteSpace(t.Value))
            .Select(t => new Dictionary<string, object?>
            {
                ["system"] = t.System,
                ["value"] = t.Value,
                ["use"] = t.Use
            })
            .ToArray();

        string normalizedGender = NormalizeGenderCode(patient.Gender);

        var resource = new Dictionary<string, object?>
        {
            ["resourceType"] = "Patient",
            ["id"] = patient.PatientId,
            ["meta"] = new Dictionary<string, object?>
            {
                ["profile"] = new[] { "http://hl7.org/fhir/StructureDefinition/Patient" },
                ["tag"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["system"] = "urn:hospital-demo:data-classification",
                        ["code"] = "synthetic-demo",
                        ["display"] = "Dữ liệu giả lập minh họa cổng bệnh nhân"
                    }
                }
            },
            ["identifier"] = identifiers,
            ["active"] = patient.Active,
            ["name"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["use"] = "official",
                    ["text"] = patient.FullName
                }
            },
            ["telecom"] = telecoms,
            ["gender"] = normalizedGender,
            ["birthDate"] = patient.BirthDate.ToString("yyyy-MM-dd"),
            ["address"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["use"] = patient.Address.Use,
                    ["type"] = "both",
                    ["text"] = patient.Address.ToDisplayString(),
                    ["line"] = string.IsNullOrWhiteSpace(patient.Address.Line)
                        ? Array.Empty<string>()
                        : new[] { patient.Address.Line },
                    ["district"] = patient.Address.District,
                    ["city"] = patient.Address.City,
                    ["postalCode"] = patient.Address.PostalCode,
                    ["country"] = patient.Address.Country
                }
            },
            ["contact"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["relationship"] = new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["coding"] = new[]
                            {
                                new Dictionary<string, object?>
                                {
                                    ["system"] = "http://terminology.hl7.org/CodeSystem/v2-0131",
                                    ["code"] = patient.EmergencyContact.RelationshipCode,
                                    ["display"] = "Emergency Contact"
                                }
                            },
                            ["text"] = patient.EmergencyContact.RelationshipDisplay
                        }
                    },
                    ["name"] = new Dictionary<string, object?>
                    {
                        ["text"] = patient.EmergencyContact.FullName
                    },
                    ["telecom"] = new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["system"] = "phone",
                            ["value"] = patient.EmergencyContact.Phone,
                            ["use"] = "mobile"
                        }
                    },
                    ["address"] = string.IsNullOrWhiteSpace(patient.EmergencyContact.Address)
                        ? null
                        : new Dictionary<string, object?>
                        {
                            ["text"] = patient.EmergencyContact.Address
                        }
                }
            },
            ["communication"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["language"] = new Dictionary<string, object?>
                    {
                        ["coding"] = new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = "urn:ietf:bcp:47",
                                ["code"] = patient.Communication.LanguageCode,
                                ["display"] = patient.Communication.LanguageDisplay
                            }
                        },
                        ["text"] = patient.Communication.LanguageDisplay
                    },
                    ["preferred"] = patient.Communication.Preferred
                }
            },
            ["generalPractitioner"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["display"] = patient.GeneralPractitioner
                }
            },
            ["managingOrganization"] = new Dictionary<string, object?>
            {
                ["display"] = patient.ManagingOrganization
            }
        };

        return JsonSerializer.Serialize(resource, PrettyOptions);
    }

    // Chuan hoa ma gioi tinh ve tap gia tri bat buoc cua HL7 FHIR R4 AdministrativeGender.
    private static string NormalizeGenderCode(string? gender) =>
        gender?.Trim().ToLowerInvariant() switch
        {
            "male" => "male",
            "female" => "female",
            "other" => "other",
            _ => "unknown"
        };
}
