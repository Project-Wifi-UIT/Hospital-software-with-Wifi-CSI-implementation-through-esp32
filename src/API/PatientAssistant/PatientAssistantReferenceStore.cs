using System.Text;
using System.Text.Json;

namespace HospitalApi;

internal sealed class PatientAssistantReferenceStore : IPatientAssistantReferenceStore
{

    private const string NonClinicalBoundaryNote =
        "CNTT là đơn vị hành chính kỹ thuật nội bộ, không phải khoa khám chữa bệnh và không tiếp nhận bệnh nhân; vui lòng đến Quầy Tiếp nhận để được hỗ trợ.";

    private readonly string projectedContextJson;

    public PatientAssistantReferenceStore()
    {
        using var stream = HospitalUsers.Models.DepartmentCatalog.OpenReference();
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        Validate(root);
        projectedContextJson = Project(root);
    }

    public string GetProjectedContextJson() => projectedContextJson;

    private static void Validate(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Patient assistant reference data must be a JSON object.");

        var departments = RequiredArray(root, "departments");
        bool hasClinicalDepartment = false;
        bool hasCntt = false;
        foreach (var department in departments.EnumerateArray())
        {
            if (department.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Patient assistant departments must be JSON objects.");

            var code = RequiredString(department, "departmentCode");
            bool isClinical = RequiredBoolean(department, "isClinical");
            var unitKind = RequiredString(department, "unitKind");
            if (code == "CNTT")
            {
                hasCntt = true;
                if (isClinical || unitKind != "non_clinical_administrative")
                    throw new InvalidDataException("CNTT must remain a non-clinical administrative unit.");
            }
            else if (isClinical)
            {
                if (unitKind != "clinical_department")
                    throw new InvalidDataException($"Clinical department {code} has an invalid unit kind.");
                hasClinicalDepartment = true;
            }
        }

        if (!hasClinicalDepartment)
            throw new InvalidDataException("Patient assistant reference data contains no clinical departments.");
        if (!hasCntt)
            throw new InvalidDataException("Patient assistant reference data is missing the CNTT boundary entry.");

        var guidance = RequiredObject(root, "symptomToDepartmentGuidance");
        if (RequiredString(guidance, "emergencyDepartmentCode") == "CNTT")
            throw new InvalidDataException("CNTT cannot be used as the emergency department.");
        foreach (var route in RequiredArray(guidance, "routingTable").EnumerateArray())
        {
            if (route.ValueKind != JsonValueKind.Object ||
                RequiredString(route, "suggestedDepartmentCode") == "CNTT")
                throw new InvalidDataException("CNTT cannot be used for clinical symptom routing.");
        }

        var metadata = RequiredObject(root, "metadata");
        _ = RequiredString(metadata, "hospitalNameVi");
        _ = RequiredString(metadata, "emergencyHotline");
        _ = RequiredString(metadata, "generalDisclaimerVi");
        _ = RequiredArray(root, "landmarks");
        _ = RequiredObject(root, "bookingWalkthrough");
        _ = RequiredObject(root, "infoChangeWalkthrough");
    }

    private static string Project(JsonElement root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();

            writer.WritePropertyName("metadata");
            writer.WriteStartObject();
            var metadata = root.GetProperty("metadata");
            WriteProperty(metadata, "hospitalNameVi", writer);
            WriteProperty(metadata, "emergencyHotline", writer);
            WriteProperty(metadata, "generalDisclaimerVi", writer);
            writer.WriteEndObject();

            foreach (var propertyName in new[] { "bookingWalkthrough", "infoChangeWalkthrough" })
            {
                writer.WritePropertyName(propertyName);
                WriteVietnameseProjection(root.GetProperty(propertyName), writer);
            }

            writer.WriteString("nonClinicalBoundaryNote", NonClinicalBoundaryNote);
            writer.WriteEndObject();
            writer.Flush();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteProperty(JsonElement source, string propertyName, Utf8JsonWriter writer)
    {
        writer.WritePropertyName(propertyName);
        source.GetProperty(propertyName).WriteTo(writer);
    }

    private static void WriteVietnameseProjection(JsonElement source, Utf8JsonWriter writer)
    {
        switch (source.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in source.EnumerateObject())
                {
                    if (property.Name is "abacScopes" or "intentCodes" or "scopeEnabled" or "registrationEnabled" or "repoUserDepartmentValue" || property.Name.EndsWith("En", StringComparison.Ordinal))
                        continue;
                    writer.WritePropertyName(property.Name);
                    WriteVietnameseProjection(property.Value, writer);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in source.EnumerateArray())
                    WriteVietnameseProjection(item, writer);
                writer.WriteEndArray();
                break;
            default:
                source.WriteTo(writer);
                break;
        }
    }

    private static JsonElement RequiredObject(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Patient assistant reference data is missing object '{propertyName}'.");
        return value;
    }

    private static JsonElement RequiredArray(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Patient assistant reference data is missing array '{propertyName}'.");
        return value;
    }

    private static string RequiredString(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"Patient assistant reference data is missing string '{propertyName}'.");
        return value.GetString()!;
    }

    private static bool RequiredBoolean(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var value) ||
            value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException($"Patient assistant reference data is missing boolean '{propertyName}'.");
        return value.GetBoolean();
    }
}