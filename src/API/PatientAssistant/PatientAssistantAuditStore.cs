// Kho doc nhat ky quan tri tro ly cong benh nhan (GET /api/admin/patient-assistant/audit).
// Che do doc:
// - Audit:Enabled=true -> "sql": doc truc tiep dbo.ClinicalRecordAccessEvents, chon ung vien theo action
//   patient_assistant hoac resourceType PatientAssistant (khong loc truoc eventType), xac thuc ReplayProof
//   cua tung dong truoc khi xuat du lieu.
// - Audit tat nhung PatientAssistant:Enabled=true -> "memory": doc bo nho trong tien trinh cua PatientAssistantAudit.
// - Ca hai deu tat -> "disabled": tra danh sach rong.
// Seam raw SQL (IPatientAssistantAuditSqlExecutor) co the thay bang gia lap trong smoke test de kiem thu anh xa that.
using System.Data;
using System.Text.Json;
using HospitalUsers.Models;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

// Mot dong doc duoc tu nguon SQL hoac bo nho: cac cot + payload JSON + proof.
internal sealed record PatientAssistantAuditEventRow(
    Guid EventId, Guid RequestId, DateTimeOffset RecordedAtUtc, string EventJson, byte[]? ReplayProof, bool EvidenceAcknowledged);

// Tham so raw SQL co kieu, de seam kiem thu tu tao cau lenh that.
internal sealed record PatientAssistantAuditSqlParam(string Name, SqlDbType Type, object? Value);

// Seam thuc thi raw SQL: ban san xuat mo ket noi SQL that; smoke test co the dang ky gia lap tra dong.
internal interface IPatientAssistantAuditSqlExecutor
{
    Task<IReadOnlyList<PatientAssistantAuditEventRow>> ExecuteQueryAsync(
        string commandText, IReadOnlyList<PatientAssistantAuditSqlParam> parameters, CancellationToken cancellationToken);
}

internal sealed class SqlPatientAssistantAuditSqlExecutor(IConfiguration config) : IPatientAssistantAuditSqlExecutor
{
    private readonly Func<CancellationToken, Task<SqlConnection>> connect = ct => AuditSqlConnection.OpenAsync(config, ct);

    internal SqlPatientAssistantAuditSqlExecutor(IConfiguration config, Func<CancellationToken, Task<SqlConnection>> connectionFactory)
        : this(config) => connect = connectionFactory;

    public async Task<IReadOnlyList<PatientAssistantAuditEventRow>> ExecuteQueryAsync(
        string commandText, IReadOnlyList<PatientAssistantAuditSqlParam> parameters, CancellationToken cancellationToken)
    {
        await using var connection = await connect(cancellationToken);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = commandText;
        foreach (var source in parameters)
        {
            var parameter = cmd.Parameters.Add(source.Name, source.Type);
            if (source.Type is SqlDbType.NVarChar or SqlDbType.VarChar or SqlDbType.NText)
                parameter.Size = -1;
            parameter.Value = source.Value ?? DBNull.Value;
        }
        var rows = new List<PatientAssistantAuditEventRow>();
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new PatientAssistantAuditEventRow(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetDateTimeOffset(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetFieldValue<byte[]>(4),
                reader.GetBoolean(5)));
        }
        return rows;
    }
}

internal sealed class PatientAssistantAuditStore(
    IConfiguration config,
    IPatientAssistantAuditSqlExecutor sql,
    AuditReplayProof replay,
    IPatientAssistantAuditSink? sink = null,
    ILogger<PatientAssistantAuditStore>? logger = null)
{
    internal const int DefaultLimit = 200;
    internal const int MaxLimit = 500;
    internal const string SqlMode = "sql";
    internal const string MemoryMode = "memory";
    internal const string DisabledMode = "disabled";

    // Bang chi co dau van tay ReplayProof, khong co cot phan loai rieng nen chon ung vien bang JSON chinh xac:
    // action='patient_assistant' HOAC resourceType='PatientAssistant', KHONG loc truoc theo eventType vi mot
    // truong bi sua rieng phai van toi duoc xac thuc proof (neu loc truoc, dong bi sua se bien mat khoi feed).
    // Chon @limit RequestId rieng biet moi nhat theo max RecordedAtUtc giam dan, roi lay nguyen nhom.
    internal const string SelectEvents = """
        WITH AssistantEvents AS (
            SELECT EventId, RequestId, RecordedAtUtc, EventJson, ReplayProof, EvidenceAcknowledged
            FROM dbo.ClinicalRecordAccessEvents
            WHERE (JSON_VALUE(EventJson, '$.action') = N'patient_assistant'
                   OR JSON_VALUE(EventJson, '$.resourceType') = N'PatientAssistant')
              AND (@request IS NULL OR RequestId = @request)
        ), LatestGroups AS (
            SELECT TOP (@limit) RequestId
            FROM AssistantEvents
            GROUP BY RequestId
            ORDER BY MAX(RecordedAtUtc) DESC, RequestId DESC
        )
        SELECT EventId, RequestId, RecordedAtUtc, EventJson, ReplayProof, EvidenceAcknowledged
        FROM AssistantEvents
        WHERE RequestId IN (SELECT RequestId FROM LatestGroups)
        ORDER BY RecordedAtUtc DESC, EventId DESC
        """;

    public string StorageMode => config.GetValue<bool>("Audit:Enabled") ? SqlMode
        : config.GetValue<bool>("PatientAssistant:Enabled") ? MemoryMode
        : DisabledMode;

    // Tra null khi requestId duoc yeu cau nhung khong ton tai (endpoint tra 404).
    public async Task<PatientAssistantAdminAuditResponse?> GetAsync(Guid? requestId, int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaxLimit) throw new ArgumentOutOfRangeException(nameof(limit));
        string mode = StorageMode;
        if (mode == DisabledMode)
            return requestId is null ? new PatientAssistantAdminAuditResponse(DisabledMode, []) : null;

        bool requireProof = mode == SqlMode;
        IReadOnlyList<PatientAssistantAuditEventRow> rows;
        if (mode == MemoryMode)
            rows = sink is PatientAssistantAudit memory ? memory.SnapshotRows() : [];
        else
            rows = await sql.ExecuteQueryAsync(SelectEvents, BuildParameters(requestId, limit), cancellationToken);

        // Loc ung vien giong SQL: dong login/429/clinical khong bao gio tham gia feed ke ca khi executor tra ve;
        // yeu cau chi tiet theo requestId chi con dong ung vien -> 404 neu khong con dong nao.
        rows = rows.Where(IsCandidate).ToArray();

        if (requestId is { } requested)
        {
            if (rows.All(row => row.RequestId != requested))
                return null;
            // Loc theo mot request: chi anh xa dung nhom do (SQL da loc qua @request, day la phong thu cho seam/bo nho).
            rows = rows.Where(row => row.RequestId == requested).ToArray();
        }
        return new PatientAssistantAdminAuditResponse(mode, MapEntries(rows, requireProof, limit));
    }

    private static IReadOnlyList<PatientAssistantAuditSqlParam> BuildParameters(Guid? requestId, int limit) =>
    [
        new("@request", SqlDbType.UniqueIdentifier, (object?)requestId ?? DBNull.Value),
        new("@limit", SqlDbType.Int, limit),
    ];

    // Ung vien tro ly cong: giong dieu kien SQL, JSON chinh xac action='patient_assistant' HOAC
    // resourceType='PatientAssistant' (mot truong bi sua rieng van la ung vien de proof phat hien).
    // Dong khong phai ung vien hoac JSON khong hop le thi bo qua, khong bao gio nem ra ngoai.
    private static bool IsCandidate(PatientAssistantAuditEventRow row)
    {
        try
        {
            using var document = JsonDocument.Parse(row.EventJson);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                ((root.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.String &&
                    action.GetString() == "patient_assistant") ||
                 (root.TryGetProperty("resourceType", out var resourceType) && resourceType.ValueKind == JsonValueKind.String &&
                    resourceType.GetString() == "PatientAssistant"));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Anh xa dong SQL/bo nho thanh DTO: nhom theo RequestId (moi request mot entry), lay @limit nhom moi nhat
    // theo max RecordedAtUtc giam dan, xac thuc ReplayProof va chi xuat cac truong metadata co dinh.
    internal IReadOnlyList<PatientAssistantAdminAuditEntry> MapEntries(
        IReadOnlyList<PatientAssistantAuditEventRow> rows, bool requireProof, int limit)
    {
        var groups = new Dictionary<Guid, List<MappedEvent>>();
        // Phong thu them: dong khong phai ung vien tro ly (login/429/clinical) khong bao gio vao feed
        // ke ca khi seam SQL tra ve chung.
        foreach (var row in rows.Where(IsCandidate))
        {
            var mapped = MapEvent(row, requireProof);
            if (!groups.TryGetValue(row.RequestId, out var events))
                groups[row.RequestId] = events = [];
            events.Add(mapped);
        }
        return groups
            .Select(pair => BuildEntry(pair.Key, pair.Value))
            .OrderByDescending(entry => entry.RecordedAtUtc)
            .ThenByDescending(entry => entry.RequestId)
            .Take(limit)
            .ToArray();
    }

    private MappedEvent MapEvent(PatientAssistantAuditEventRow row, bool requireProof)
    {
        // Mot dong hong sai khong bao gio nem ra ngoai: anh xa thanh su kien "invalid", cac dong hop le khac van duoc giu nguyen.
        try
        {
            var submission = new EvidenceSubmission(row.EventId, row.RequestId, row.RecordedAtUtc, row.EventJson);
            // SQL: moi dong phai co proof hop le (proof NULL nghia la dong bi sua -> invalid). Bo nho: khong co proof -> null.
            bool? proof = requireProof
                ? row.ReplayProof is { } bytes && ReplayMatchesSafe(submission, bytes)
                : null;
            var payload = AssistantEventPayload.TryParse(row, out var slot);
            if (payload is null)
            {
                proof = false;
                logger?.LogError("Patient assistant audit event {EventId} has an invalid payload.", row.EventId);
            }
            else if (proof == false)
                logger?.LogError("Patient assistant audit replay proof is invalid for event {EventId}.", row.EventId);
            return new MappedEvent(row, payload, proof, slot);
        }
        catch (Exception ex)
        {
            logger?.LogError("Patient assistant audit event {EventId} could not be mapped ({Failure}).", row.EventId, ex.GetType().Name);
            return new MappedEvent(row, null, false, null);
        }
    }

    private bool ReplayMatchesSafe(EvidenceSubmission submission, byte[] proof)
    {
        try { return replay.Matches(submission, proof); }
        catch (Exception) { return false; }
    }

    private PatientAssistantAdminAuditEntry BuildEntry(Guid requestId, List<MappedEvent> events)
    {
        events.Sort(static (a, b) => a.Row.RecordedAtUtc != b.Row.RecordedAtUtc
            ? a.Row.RecordedAtUtc.CompareTo(b.Row.RecordedAtUtc)
            : a.Row.EventId.CompareTo(b.Row.EventId));
        var decision = events.FirstOrDefault(e => e.Slot == "decision");
        var outcome = events.FirstOrDefault(e => e.Slot == "outcome");
        var decisionDto = decision is null ? null : ToDto(decision);
        var outcomeDto = outcome is null ? null : ToDto(outcome);
        var primary = outcomeDto ?? decisionDto;
        var all = events.Select(ToDto).ToArray();
        // Chi su kien "tin cay" (payload hop le VA proof khong invalid khi SQL yeu cau) moi duoc tinh la paired delivery;
        // su kien proof-invalid hoac malformed khong bao gio dem la paired.
        bool paired = decision is { Payload: not null, Proof: not false } &&
            outcome is { Payload: not null, Proof: not false };
        return new PatientAssistantAdminAuditEntry(
            requestId,
            all.Max(e => e.RecordedAtUtc),
            primary is not null && primary.ResourceId != Guid.Empty ? primary.ResourceId : null,
            primary?.PromptTopicClass,
            primary?.GuardVerdict,
            outcomeDto?.HttpStatus ?? decisionDto?.HttpStatus,
            outcomeDto?.ResponseId ?? decisionDto?.ResponseId,
            paired,
            all.Length > 0 && all.All(e => e.EvidenceAcknowledged),
            all.All(e => e.ReplayProofValid == true) ? true : all.Any(e => e.ReplayProofValid == false) ? false : null,
            SeverityOf(all, paired),
            StatusOf(all, paired),
            decisionDto,
            outcomeDto);
    }

    private static PatientAssistantAdminAuditEvent ToDto(MappedEvent mapped)
    {
        // Chi xuat truong metadata co dinh khi payload hop le VA proof hop le; payload invalid -> truong cho + co invalid,
        // khong bao gio sao chep payload tho hay truong tuy y trong JSON.
        var payload = mapped.Payload;
        bool expose = payload is not null && mapped.Proof != false;
        return new PatientAssistantAdminAuditEvent(
            mapped.Row.EventId,
            mapped.Row.RequestId,
            mapped.Row.RecordedAtUtc,
            expose ? payload!.EventType : "invalid",
            // Projection rieng AssistantResourceId(requestId) cho moi dong hop le, ke ca dong lich su; request GUID rong thi redact.
            expose && mapped.Row.RequestId != Guid.Empty ? AuditEventFactory.AssistantResourceId(mapped.Row.RequestId) : Guid.Empty,
            expose ? payload!.Stage : "",
            expose ? payload!.Reason : "invalid_payload",
            expose ? payload!.PolicyDecision : null,
            expose ? payload!.PromptTopicClass : "",
            expose ? payload!.GuardVerdict : "",
            expose ? payload!.HttpStatus : null,
            expose ? MistralPatientAssistantClient.NormalizeResponseId(payload!.ResponseId) : null,
            mapped.Row.EvidenceAcknowledged,
            mapped.Proof,
            expose ? payload!.RouteKind : null,
            expose ? payload!.DepartmentCode : null,
            expose ? payload!.ElapsedMs : null);
    }

    private static string SeverityOf(IReadOnlyList<PatientAssistantAdminAuditEvent> events, bool paired)
    {
        if (!paired || events.Any(e => e.ReplayProofValid == false) ||
            events.Any(e => e.GuardVerdict == PatientAssistantVerdicts.EmergencyEscalated) ||
            events.Any(e => e.Reason == "audit_decision_rejected"))
            return "CRITICAL";
        if (events.Any(e => e.GuardVerdict == PatientAssistantVerdicts.Refused) ||
            events.Any(e => e.Reason is "mistral_unavailable" or "response_interrupted") ||
            events.Any(e => e.HttpStatus is 429 or 503))
            return "WARNING";
        return "INFO";
    }

    private static string StatusOf(IReadOnlyList<PatientAssistantAdminAuditEvent> events, bool paired)
    {
        if (!paired ||
            events.Any(e => e.Reason is "audit_decision_rejected" or "mistral_unavailable" or "response_interrupted") ||
            events.Any(e => e.HttpStatus == 503))
            return "FAILED";
        if (events.Any(e => e.GuardVerdict == PatientAssistantVerdicts.Refused) ||
            events.Any(e => e.HttpStatus is 400 or 401 or 429))
            return "DENIED";
        // SUCCESS chi khi cap tin cay (paired) ket thuc that bang outcome 200 response_finished voi verdict allowed/emergency;
        // moi truong hop con lai fail-closed thanh FAILED.
        return events.Any(e => e.EventType == "outcome" && e.HttpStatus == 200 && e.Reason == "response_finished" &&
                e.GuardVerdict is PatientAssistantVerdicts.Allowed or PatientAssistantVerdicts.EmergencyEscalated)
            ? "SUCCESS"
            : "FAILED";
    }

    private sealed record MappedEvent(PatientAssistantAuditEventRow Row, AssistantEventPayload? Payload, bool? Proof, string? Slot);

    // Chi cac truong metadata duoc phep xuat; moi truong khac trong payload khong bao gio duoc sao chep.
    private sealed record AssistantEventPayload(string EventType, Guid ResourceId, string Stage, string Reason,
        string? PolicyDecision, string PromptTopicClass, string GuardVerdict, int? HttpStatus, string? ResponseId,
        string? RouteKind, string? DepartmentCode, int? ElapsedMs)
    {
        public static AssistantEventPayload? TryParse(PatientAssistantAuditEventRow row, out string? slot)
        {
            slot = null;
            // Dong co GUID rong (request/event) hoac JSON rong la malformed: khong bao gio tin hay anh xa, khong nem loi.
            if (row.EventId == Guid.Empty || row.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(row.EventJson))
                return null;
            try
            {
                using var document = JsonDocument.Parse(row.EventJson);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;
                if (!TryGetString(root, "eventType", out var eventType) || eventType is not ("decision" or "outcome")) return null;
                if (!TryGetString(root, "resourceType", out var resourceType) || resourceType != "PatientAssistant") return null;
                // resourceType, eventType va action deu duoc xac thuc sau khi proof hop le (MapEvent chi xuat
                // khi proof khong invalid); sua mot truong trong ba truong nay deu lam hong dau van tay.
                if (!TryGetString(root, "action", out var action) || action != "patient_assistant") return null;
                slot = eventType;
                // Kiem tra kieu JSON (String) truoc moi getter GUID/date/string de dong malformed khong gay throw.
                if (!TryGetGuid(root, "eventId", out var parsedEventId) || parsedEventId != row.EventId) return null;
                if (!TryGetGuid(root, "requestId", out var parsedRequestId) || parsedRequestId != row.RequestId) return null;
                if (!TryGetDateTimeOffset(root, "recordedAtUtc", out var parsedRecorded) || parsedRecorded != row.RecordedAtUtc) return null;
                if (!TryGetGuid(root, "resourceId", out var parsedResourceId)) return null;
                if (!TryGetString(root, "stage", out var stage)) return null;
                if (!TryGetString(root, "reason", out var reason)) return null;
                if (!TryGetString(root, "promptTopicClass", out var topic)) return null;
                if (!TryGetString(root, "guardVerdict", out var verdict)) return null;
                if (!TryGetOptionalString(root, "policyDecision", out var policyDecision)) return null;
                if (!TryGetOptionalString(root, "responseId", out var responseId)) return null;
                if (!TryGetOptionalInt(root, "httpStatus", out var httpStatus)) return null;
                if (!TryGetOptionalString(root, "routeKind", out var route) ||
                    !TryGetOptionalString(root, "departmentCode", out var department) ||
                    !TryGetOptionalInt(root, "elapsedMs", out var elapsed) || elapsed < 0 ||
                    route is not (null or "department" or "reception" or "clarification" or "landmark") ||
                    (department is not null && (route != "department" || DepartmentCatalog.Find(department)?.Card is null)))
                    return null;
                return new(eventType, parsedResourceId, stage, reason,
                    policyDecision, topic, verdict, httpStatus, responseId, route, department, elapsed);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static bool TryGetString(JsonElement root, string name, out string value)
        {
            value = "";
            if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String) return false;
            value = element.GetString()!;
            return true;
        }

        private static bool TryGetGuid(JsonElement root, string name, out Guid value)
        {
            value = Guid.Empty;
            return root.TryGetProperty(name, out var element) &&
                element.ValueKind == JsonValueKind.String && element.TryGetGuid(out value);
        }

        private static bool TryGetDateTimeOffset(JsonElement root, string name, out DateTimeOffset value)
        {
            value = default;
            return root.TryGetProperty(name, out var element) &&
                element.ValueKind == JsonValueKind.String && element.TryGetDateTimeOffset(out value);
        }

        private static bool TryGetOptionalString(JsonElement root, string name, out string? value)
        {
            value = null;
            if (!root.TryGetProperty(name, out var element)) return true;
            if (element.ValueKind == JsonValueKind.Null) return true;
            if (element.ValueKind != JsonValueKind.String) return false;
            value = element.GetString();
            return true;
        }

        private static bool TryGetOptionalInt(JsonElement root, string name, out int? value)
        {
            value = null;
            if (!root.TryGetProperty(name, out var element)) return true;
            if (element.ValueKind == JsonValueKind.Null) return true;
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var parsed)) return false;
            value = parsed;
            return true;
        }
    }
}
