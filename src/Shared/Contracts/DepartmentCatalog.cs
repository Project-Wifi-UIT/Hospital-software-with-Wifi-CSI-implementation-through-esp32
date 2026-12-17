using System.Text.Json;
using System.Text.RegularExpressions;

namespace HospitalUsers.Models;

public sealed record DepartmentSummary(string Code, string Name, string DisplayName, bool PatientCare);
public sealed record DepartmentCatalogResponse(string Version, string DataClassification,
    string ClinicalReviewStatus, IReadOnlyList<DepartmentSummary> Departments);
public sealed record DepartmentGuidanceCard(string DepartmentCode, string DepartmentName,
    string Location, string Hours, IReadOnlyList<string> Services, string Directions, string Note);
public sealed record AssistantQuickAction(string Label, string Message);
public sealed record AssistantClarification(string Question);

public sealed record DepartmentDefinition(DepartmentSummary Summary, bool RegistrationEnabled,
    bool ScopeEnabled, IReadOnlyList<string> IntentCodes, DepartmentGuidanceCard? Card);

public static class DepartmentCatalog
{
    private const string Resource = "Hospital.DepartmentCatalog.json";
    public static Stream OpenReference() => typeof(DepartmentCatalog).Assembly.GetManifestResourceStream(Resource)
        ?? throw new InvalidDataException("Missing department catalog.");

    internal sealed record Landmark(string Id, string Name, string Location, string Hours, string Directions);
    internal static IReadOnlyList<Landmark> Landmarks { get; }
    internal static Landmark Reception { get; }

    public static IReadOnlyList<DepartmentDefinition> All { get; }
    public static DepartmentCatalogResponse Public { get; }
    public static DepartmentDefinition? Find(string? code) =>
        All.FirstOrDefault(d => string.Equals(d.Summary.Code, code, StringComparison.Ordinal));

    static DepartmentCatalog()
    {
        using var stream = OpenReference();
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var meta = root.GetProperty("metadata");
        var departments = new List<DepartmentDefinition>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var intents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in root.GetProperty("departments").EnumerateArray())
        {
            string code = Text(item, "departmentCode");
            string name = Text(item, "repoUserDepartmentValue");
            bool clinical = item.GetProperty("isClinical").GetBoolean();
            bool patientCare = item.GetProperty("isPatientCareDepartment").GetBoolean();
            bool scope = item.GetProperty("scopeEnabled").GetBoolean();
            var keys = item.GetProperty("intentCodes").Deserialize<string[]>()!;
            if (!ValidCode(code) || !codes.Add(code) || name.Length > 30 || !names.Add(name) ||
                clinical != patientCare || clinical == (code == "CNTT") ||
                (!clinical && (scope || keys.Length != 0)) ||
                keys.Any(k => !ValidCode(k) || !intents.Add(k)))
                throw new InvalidDataException($"Invalid department definition: {code}.");

            var summary = new DepartmentSummary(code, name, Text(item, "nameVi"), patientCare);
            DepartmentGuidanceCard? card = null;
            if (patientCare)
            {
                foreach (var room in item.GetProperty("roomIds").EnumerateArray())
                    if (string.IsNullOrWhiteSpace(room.GetString()) || !rooms.Add(room.GetString()!))
                        throw new InvalidDataException($"Invalid room for {code}.");
                var services = item.GetProperty("services").EnumerateArray().Select(s => Text(s, "nameVi")).ToList();
                if (services.Count == 0 || services.Distinct().Count() != services.Count)
                    throw new InvalidDataException($"Invalid services for {code}.");
                card = new(code, summary.DisplayName, Text(item.GetProperty("location"), "zoneLabelVi"),
                    Text(item.GetProperty("operatingHours"), "scheduleVi"), services.AsReadOnly(),
                    Text(item.GetProperty("wayfindingFromMainEntrance"), "summaryVi"), Text(item, "patientGuidanceNoteVi"));
            }
            departments.Add(new(summary, item.GetProperty("registrationEnabled").GetBoolean(),
                scope, Array.AsReadOnly(keys), card));
        }
        if (!codes.Contains("CNTT") || !codes.Contains("CAP_CUU"))
            throw new InvalidDataException("Required departments missing.");
        foreach (var route in root.GetProperty("symptomToDepartmentGuidance").GetProperty("routingTable").EnumerateArray())
            if (!departments.Any(d => d.Summary.PatientCare && d.Summary.Code == Text(route, "suggestedDepartmentCode")))
                throw new InvalidDataException("Unknown referral destination.");
        var landmarks = root.GetProperty("landmarks").EnumerateArray().Select(item => new Landmark(
            Text(item, "landmarkId"), Text(item, "nameVi"),
            Text(item.GetProperty("location"), "zoneLabelVi"),
            Text(item.GetProperty("operatingHours"), "scheduleVi"),
            Text(item, "directionsFromMainEntranceVi"))).ToList();
        const string receptionName = "Quầy Tiếp nhận";
        const string receptionId = "RECEPTION_DESK";
        var desks = landmarks.Where(l =>
            l.Id.Trim().Equals(receptionId, StringComparison.OrdinalIgnoreCase) ||
            l.Name.Trim().Equals(receptionName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (desks.Count != 1 || desks[0].Id != receptionId || desks[0].Name != receptionName)
            throw new InvalidDataException("Expected exactly one reception desk.");
        Reception = desks[0];
        Landmarks = landmarks.AsReadOnly();
        All = departments.AsReadOnly();
        Public = new(Text(meta, "schemaVersion"), Text(meta, "dataClassification"), Text(meta, "clinicalReviewStatus"),
            departments.Where(d => d.RegistrationEnabled).Select(d => d.Summary).ToList().AsReadOnly());
    }

    private static bool ValidCode(string? code) => code is not null &&
        Regex.IsMatch(code, @"\A[A-Z][A-Z0-9_]{0,49}\z");

    private static string Text(JsonElement item, string key) =>
        item.GetProperty(key).GetString() is string s && !string.IsNullOrWhiteSpace(s)
            ? s : throw new InvalidDataException($"Missing department field: {key}.");
}
