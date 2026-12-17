// Quan ly ho so benh nhan lam sang, chinh sach xoay khoa, grant cu (cau hinh + workflow) va kiem tra quyen AllowsAsync.
// Khi bat ScopedAuthority:Enabled, quyen truy cap di qua AssignmentAuthority.EffectiveGrantAsync va chan PendingVerification;
// ConfiguredGrants ho tro dien tap kiem ke rollback cho nguon grant tinh truoc khi tat co.
using Hospital.Imaging;
using HospitalUsers.Models;

namespace HospitalApi;

// Scope là khóa bệnh nhân. OrganizationScope là đơn vị do máy chủ gắn với bệnh nhân.
internal sealed record ClinicalPatient(string PatientId, Guid Scope, string? DicomPatientId, string HospitalPatientId, string DisplayName,
    string? OrganizationScope = null);

internal sealed record ClinicalPermissionAudit(string Actor, string Target, string Action, DateTimeOffset At, Guid? AppointmentId = null);

internal sealed record ClinicalPatientState(Dictionary<string, ClinicalGrant> Grants,
    Dictionary<string, ClinicalPolicyStatus> Policies, List<ClinicalPermissionAudit> Audit)
{
    public Dictionary<Guid, StoredImagingAssignment> Assignments { get; init; } = [];
    public Dictionary<Guid, StoredPatientHandover> Handovers { get; init; } = [];
    public string? CurrentRoom { get; init; }
    public Dictionary<Guid, string> Records { get; init; } = [];
    public static ClinicalPatientState Empty() => new(new(StringComparer.Ordinal), new(StringComparer.Ordinal), []);
    public ClinicalPolicyStatus Policy(string category) => Policies.GetValueOrDefault(category) ?? new(0, false);
}

internal sealed class ClinicalAccess(IConfiguration configuration, TimeProvider clock, IWorkflowStore store, AssignmentAuthority authority)
{
    public ClinicalPatient? FindById(string? patientId) =>
        IsFhirId(patientId) ? Find("PatientId", patientId!) : null;

    public ClinicalPatient? FindByScope(Guid scope) => scope == Guid.Empty ? null : Find("Scope", scope.ToString("N"));

    public ClinicalPatient? FindByHospitalId(string hospitalPatientId) =>
        IsFhirId(hospitalPatientId) && Patients().Where(patient => patient.HospitalPatientId == hospitalPatientId)
            .Take(2).ToArray() is [var patient] ? patient : null;

    public static bool IsFhirId(string? value) => ImagingTransport.IsId(value);

    public IEnumerable<ClinicalPatient> Patients() => configuration.GetSection("Clinical:Patients").GetChildren()
        .Select(entry => FindById(entry["PatientId"])).OfType<ClinicalPatient>();

    public static string StateKey(Guid scope) => $"clinical/patient/{scope:N}";

    public static string Category(string kind) => kind == "Observation" ? "observation" : "imaging";

    public Task<ClinicalPatientState?> StateAsync(Guid scope, CancellationToken cancellationToken) =>
        store.ReadAsync<ClinicalPatientState>(StateKey(scope), cancellationToken);

    public IEnumerable<Guid> ImagingRecordIds(Guid scope, ClinicalPatientState? state) =>
        (state?.Records.Where(record => record.Value == "imaging").Select(record => record.Key) ?? [])
        .Concat(configuration.GetSection($"Clinical:LegacyRecordIds:{scope:N}:imaging").GetChildren()
            .Select(record => Guid.TryParse(record.Value, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)).Distinct();

    public Task QueueStaleRecordAsync(ClinicalEnvelope envelope, CancellationToken cancellationToken) =>
        store.ChangeAsync<ClinicalPatientState, bool>(StateKey(envelope.Scope), state =>
        {
            var category = Category(envelope.Kind);
            var current = state?.Policy(category);
            if (state is null || current is null || current.Pending || envelope.PolicyVersion >= current.Version) return (null, false);
            state.Policies[category] = current with { Pending = true, Generation = checked(current.Generation + 1) };
            return (state, true);
        }, cancellationToken);

    public Task<bool> SaveAuthorizedAsync(ClinicalPatient patient, User doctor, string permission, StoredClinicalRecord record,
        System.Text.Json.Nodes.JsonObject? imagingStudy, IClinicalStore destination, CancellationToken cancellationToken) =>
        SaveAuthorizedAsync(patient, doctor, permission, record.Envelope.Id, Category(record.Envelope.Kind),
            record.Envelope.PolicyVersion, false, async () =>
            {
                await destination.SaveAsync(record, imagingStudy, cancellationToken);
                return true;
            }, cancellationToken);

    public async Task<TResult> SaveAuthorizedAsync<TResult>(ClinicalPatient patient, User doctor, string permission, Guid recordId,
        string category, int version, TResult stale, Func<Task<TResult>> save, CancellationToken cancellationToken)
    {
        string key = StateKey(patient.Scope);
        // Catalog first so a provider write can always be found after an interrupted request.
        bool tracked = await store.ChangeLockedAsync<ClinicalPatientState, bool>(key, async existing =>
        {
            if (!await CanSaveAsync(existing)) return (null, false);
            var state = existing ?? ClinicalPatientState.Empty();
            state.Records[recordId] = category;
            return (state, true);
        }, cancellationToken);
        if (!tracked) return stale;

        return await store.ReadLockedAsync<ClinicalPatientState, TResult>(key,
            async current => await CanSaveAsync(current) ? await save() : stale, cancellationToken);

        async Task<bool> CanSaveAsync(ClinicalPatientState? current) => version == (current?.Policy(category).Version ?? 0) &&
            (category != "imaging" || current?.Policy(category).Pending != true) &&
            await CanUseSavePermissionAsync(current);

        async Task<bool> CanUseSavePermissionAsync(ClinicalPatientState? current)
        {
            if (authority.Scoped)
                return await AllowsAsync(doctor, patient, current, permission) &&
                    (permission != "Update" || await AllowsAsync(doctor, patient, current, "Read"));
            return LegacyAllows(doctor, patient, current, permission) &&
                (permission != "Update" || LegacyAllows(doctor, patient, current, "Read"));
        }
    }

    public async Task<bool> AllowsAsync(User doctor, ClinicalPatient patient, ClinicalPatientState? state, string permission) =>
        (await EvaluateAsync(doctor, patient, state, permission)).Allowed;

    public async Task<AccessEvaluation> EvaluateAsync(User doctor, ClinicalPatient patient, ClinicalPatientState? state,
        string permission, CancellationToken cancellationToken = default)
    {
        if (!authority.Enabled)
        {
            if (doctor.IsAdmin || doctor.ApprovalStatus != "APPROVED" || doctor.ApprovedRole != "Doctor")
                return new("doctor_required", false);
            if (!Consents(patient))
                return new("consent_absent", true, false);
            var grant = Grant(patient, state, doctor.StaffId);
            int revision = state?.Audit.Count(entry => entry.Target == doctor.StaffId) ?? 0;
            if (!grant.Allows(permission)) return new("permission_missing", true, true, false, null, revision);
            bool active = grant.ExpiresAt > clock.GetUtcNow();
            return new(active ? "allowed" : "grant_expired", true, true, true, active, revision);
        }

        if (doctor.IsAdmin || doctor.ApprovalStatus != "APPROVED" || doctor.ApprovedRole != "Doctor")
            return new("doctor_required", false);
        if (authority.Scoped && FindByScope(patient.Scope) != patient)
            return new("patient_mapping_missing", true);
        if (authority.Scoped && await authority.IsPendingVerificationAsync(doctor.StaffId, cancellationToken))
            return new("pending_verification", true);
        if (!authority.Scoped && permission != "ReadImaging")
            return new("permission_missing", true, null, false);
        if (!Consents(patient))
            return new("consent_absent", true, false);
        var status = await authority.EvaluatePermissionAsync(patient, state, doctor, permission);
        int scopedRevision = state is null ? 0 :
            state.Audit.Count(entry => entry.Target == doctor.StaffId) +
            state.Assignments.Values.Count(a => a.Terms.StaffId == doctor.StaffId) +
            state.Assignments.Values.Count(a => a.Terms.StaffId == doctor.StaffId && a.Revoked is not null) +
            state.Assignments.Values.Count(a => a.Terms.StaffId == doctor.StaffId && a.HandoverEndsAt is not null);
        return status switch
        {
            AssignmentPermissionStatus.Allowed => new("allowed", true, true, true, true, scopedRevision),
            AssignmentPermissionStatus.Expired => new("grant_expired", true, true, true, false, scopedRevision),
            _ => new("permission_missing", true, true, false, null, scopedRevision)
        };
    }

    private bool Consents(ClinicalPatient patient) =>
        FindEntry("Scope", patient.Scope.ToString("N"))?.GetValue<bool>("TreatmentConsent") == true;

    private bool LegacyAllows(User doctor, ClinicalPatient patient, ClinicalPatientState? state, string permission)
    {
        if (authority.Enabled || doctor.IsAdmin || doctor.ApprovalStatus != "APPROVED" || doctor.ApprovedRole != "Doctor") return false;
        if (!Consents(patient)) return false;
        var grant = Grant(patient, state, doctor.StaffId);
        return grant.Allows(permission) && grant.ExpiresAt > clock.GetUtcNow();
    }

    public ClinicalGrant Grant(ClinicalPatient patient, ClinicalPatientState? state, string staffId)
    {
        if (state?.Grants.TryGetValue(staffId, out var saved) == true) return saved;
        var matches = FindEntry("Scope", patient.Scope.ToString("N"))?.GetSection("Grants").GetChildren()
            .Where(grant => string.Equals(grant["StaffId"], staffId, StringComparison.Ordinal)).Take(2).ToArray();
        return ParseGrantSection(matches is { Length: 1 } ? matches[0] : null);
    }

    public IReadOnlyList<(string StaffId, ClinicalGrant Grant)> ConfiguredGrants(ClinicalPatient patient)
    {
        var section = FindEntry("Scope", patient.Scope.ToString("N"))?.GetSection("Grants");
        if (section is null) return [];
        var byStaff = new Dictionary<string, (int Count, IConfigurationSection Row)>(StringComparer.Ordinal);
        foreach (var row in section.GetChildren())
        {
            if (row["StaffId"] is not { } staffId || !HospitalUsers.Services.Validation.IsStaffId(staffId)) continue;
            byStaff[staffId] = byStaff.TryGetValue(staffId, out var prev) ? (prev.Count + 1, prev.Row) : (1, row);
        }
        var result = new List<(string, ClinicalGrant)>();
        foreach (var (staffId, (count, row)) in byStaff)
        {
            if (count != 1) continue;
            result.Add((staffId, ParseGrantSection(row)));
        }
        return result;
    }

    private static ClinicalGrant ParseGrantSection(IConfigurationSection? configured) =>
        new(configured?.GetValue<DateTimeOffset?>("ExpiresAt"), configured?.GetValue<bool>("Write") == true,
            configured?.GetValue<bool>("Read") == true, configured?.GetValue<bool>("LinkImaging") == true,
            configured?.GetValue<bool>("ReadImaging") == true, configured?.GetValue<bool>("Update") == true,
            configured?.GetValue<bool>("ReadHistory") == true);

    private ClinicalPatient? Find(string field, string value)
    {
        var entry = FindEntry(field, value);
        if (entry is null || entry["PatientId"] is not { } id || !IsFhirId(id) ||
            !Guid.TryParseExact(entry["Scope"], "N", out var scope) || scope == Guid.Empty ||
            FindEntry("PatientId", id)?.Path != entry.Path || FindEntry("Scope", scope.ToString("N"))?.Path != entry.Path)
            return null;
        string hospitalId = entry["HospitalPatientId"] ?? id;
        if (!IsFhirId(hospitalId)) return null;
        var organizationScope = entry["OrganizationScope"];
        return new(id, scope, entry["DicomPatientId"], hospitalId, entry["DisplayName"] ?? hospitalId,
            ScopedAuthority.ValidScope(organizationScope) ? organizationScope : null);
    }

    private IConfigurationSection? FindEntry(string field, string value)
    {
        var matches = configuration.GetSection("Clinical:Patients").GetChildren()
            .Where(entry => string.Equals(entry[field], value, StringComparison.Ordinal)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}
