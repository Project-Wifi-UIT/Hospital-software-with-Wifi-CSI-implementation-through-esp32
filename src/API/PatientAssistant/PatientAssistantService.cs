// Dieu phoi pipeline tro ly cong benh nhan: A red-flag dinh danh -> B GuardModel -> C audit "decision" fail-closed
// -> D emergency / refused / catalog / AnswerModel -> E audit "outcome" sau khi phan hoi xong.
// Khong bao gio dua noi dung tin nhan cua benh nhan vao audit hoac log.
using System.Text.Encodings.Web;
using System.Text.Json;
using HospitalUsers.Models;

namespace HospitalApi;

// Ket qua xu ly mot yeu cau tro ly; endpoint chi viec viet JSON + header, service chiu trach nhiem toan bo pipeline.
internal sealed record PatientAssistantOutcome(
    int HttpStatus,
    string Message,
    string GuardVerdict,
    string PromptTopicClass,
    string? ResponseId,
    string? Disclaimer,
    bool IsEmergency,
    string Reason,
    string? PolicyDecision,
    Guid RequestId,
    string PatientId,
    DepartmentGuidanceCard? GuidanceCard = null,
    AssistantClarification? Clarification = null,
    IReadOnlyList<AssistantQuickAction>? QuickActions = null,
    string? RouteKind = null);

internal sealed class PatientAssistantAuditState
{
    private PatientAssistantOutcome? latestOutcome;
    private int decisionAttempted;
    private int outcomeSent;

    public bool DecisionAttempted => Volatile.Read(ref decisionAttempted) != 0;
    public PatientAssistantOutcome? LatestOutcome => Volatile.Read(ref latestOutcome);
    public void MarkDecisionAttempted(PatientAssistantOutcome outcome)
    {
        Volatile.Write(ref latestOutcome, outcome);
        Volatile.Write(ref decisionAttempted, 1);
    }
    public void UpdateOutcome(PatientAssistantOutcome outcome) => Volatile.Write(ref latestOutcome, outcome);
    public bool TryMarkOutcomeSent() => Interlocked.CompareExchange(ref outcomeSent, 1, 0) == 0;
}

internal sealed class PatientAssistantService(
    IPatientPortalStore portalStore,
    IPatientAssistantReferenceStore referenceStore,
    IPatientAssistantAuditSink auditSink,
    IPatientAssistantLlmClient llm,
    TimeProvider clock,
    ILogger<PatientAssistantService> logger)
{
    // Bo nho hoi thoai theo (patientId, conversationId): toi da 4 luot doi, TTL 30 phut, chi chua turn "allowed".
    private const int MaxExchangesPerConversation = 4;
    private const int MaxActiveConversations = 512;
    private static readonly TimeSpan ConversationTtl = TimeSpan.FromMinutes(30);
    private static readonly JsonSerializerOptions PromptJson =
        new(JsonSerializerOptions.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const int MaxTurnsPerConversation = 32;
    private sealed class Conversation
    {
        public readonly SemaphoreSlim Order = new(1, 1);
        public int Users;
        public volatile bool Invalidated;
        public DateTimeOffset LastUsedUtc;
        public DateTimeOffset ExpiresAt;
        public DateTimeOffset SessionLimit;
        public bool Pending;
        public string? Topic;
        public IReadOnlyList<PatientAssistantChatTurn> History = [];
    }

    private readonly Dictionary<(string PatientId, string ConversationId), Conversation> conversations = new();
    private readonly object conversationsGate = new();

    // Stage A -> D. Stage C ghi "decision" fail-closed; Stage E do endpoint goi RecordOutcomeAsync sau khi viet xong phan hoi.
    public async Task<PatientAssistantOutcome> ProcessAsync(Guid requestId, string patientId, string message,
        string conversationId, PatientAssistantAuditState auditState, CancellationToken cancellationToken,
        PatientSessionStore.Session? session = null)
    {
        var key = (patientId, conversationId);
        // Red flags must never wait behind a model request.
        if (PatientAssistantGuard.IsEmergencyRedFlag(message))
        {
            var emergency = new PatientAssistantOutcome(StatusCodes.Status200OK, PatientAssistantCopy.EmergencyMessageVi,
                PatientAssistantVerdicts.EmergencyEscalated, PatientAssistantPromptTopics.Emergency, null,
                PatientAssistantCopy.ClinicianDisclaimerVi, true, "emergency_red_flag", "denied", requestId, patientId);
            return await RecordDecisionSafeAsync(emergency, auditState, cancellationToken);
        }

        Conversation? turn;
        Task? admission = null;
        DateTimeOffset pendingUntil = default;
        lock (conversationsGate)
        {
            var now = clock.GetUtcNow();
            turn = session?.IsActive(patientId, now) == false ? null : GetConversation(key, now);
            if (turn != null && turn.Users < MaxTurnsPerConversation)
            {
                // All replies arriving while the same question is pending share its one-question limit.
                if (turn.Pending) pendingUntil = turn.ExpiresAt;
                turn.Users++;
                admission = turn.Order.WaitAsync(cancellationToken);
            }
        }
        var denied = Unauthorized(requestId, patientId);
        if (turn == null || admission == null)
            return await RecordDecisionSafeAsync(session?.IsActive(patientId, clock.GetUtcNow()) == false
                ? denied : Unavailable(requestId, patientId, "conversation_busy"), auditState, cancellationToken);

        bool Active() => !turn.Invalidated && session?.IsActive(patientId, clock.GetUtcNow()) != false;
        try
        {
            await admission;
            if (!Active()) return await RecordDecisionSafeAsync(denied, auditState, cancellationToken);

            // Stage B: GuardModel phan loai; loi transport/config/parse nang -> 503 (not_evaluated).
            MistralChatResult? guard = await llm.ClassifyAsync(PatientAssistantGuard.WrapGuardUserMessage(message), cancellationToken);
            var classification = guard == null ? null : PatientAssistantGuard.ParseGuardContent(guard.Content);
            if (classification?.IsEmergency != true && !Active())
                return await RecordDecisionSafeAsync(denied, auditState, cancellationToken);
            if (classification == null)
                return await RecordDecisionSafeAsync(Unavailable(requestId, patientId), auditState, cancellationToken);

            var outcome = new PatientAssistantOutcome(StatusCodes.Status200OK, "", classification.GuardVerdict,
                classification.PromptTopicClass, null, null, classification.IsEmergency, classification.Reason,
                classification.GuardVerdict == PatientAssistantVerdicts.Allowed ? "allowed" : "denied", requestId, patientId);
            outcome = await RecordDecisionSafeAsync(outcome, auditState, cancellationToken);
            if (outcome.HttpStatus != StatusCodes.Status200OK) return outcome;

            if (outcome.IsEmergency)
                outcome = outcome with { Message = PatientAssistantCopy.EmergencyMessageVi, Disclaimer = PatientAssistantCopy.ClinicianDisclaimerVi };
            else if (!Active())
                outcome = denied;
            else if (outcome.GuardVerdict == PatientAssistantVerdicts.Refused)
                outcome = outcome with { Message = PatientAssistantCopy.OffTopicRefusalVi };
            else
                outcome = await AnswerAsync(outcome, message, classification, turn, pendingUntil, Active, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            lock (conversationsGate)
            {
                if (!Active())
                {
                    if (!outcome.IsEmergency) outcome = denied;
                }
                else if (outcome.HttpStatus == StatusCodes.Status200OK && outcome.Reason != "guard_parse_fail_closed")
                    Publish(turn, outcome, message, session, clock.GetUtcNow());
            }
            outcome = CheckRelease(outcome, session);
            auditState.UpdateOutcome(outcome);
            return outcome;
        }
        finally
        {
            lock (conversationsGate)
            {
                if (admission.IsCompletedSuccessfully) turn.Order.Release();
                turn.Users--;
            }
        }
    }

    internal PatientAssistantOutcome CheckRelease(PatientAssistantOutcome outcome, PatientSessionStore.Session? session) =>
        outcome.IsEmergency || outcome.Reason == "audit_decision_rejected" ||
        session?.IsActive(outcome.PatientId, clock.GetUtcNow()) != false
            ? outcome : Unauthorized(outcome.RequestId, outcome.PatientId);

    private static PatientAssistantOutcome Unauthorized(Guid requestId, string patientId) =>
        new(StatusCodes.Status401Unauthorized, "Vui lòng đăng nhập lại.", PatientAssistantVerdicts.NotEvaluated,
            PatientAssistantPromptTopics.Unclassified, null, null, false, "session_invalid", "not_evaluated", requestId, patientId);

    private static PatientAssistantOutcome Unavailable(Guid requestId, string patientId, string reason = "mistral_unavailable") =>
        new(StatusCodes.Status503ServiceUnavailable, PatientAssistantCopy.AssistantUnavailableMessageVi,
            PatientAssistantVerdicts.NotEvaluated, PatientAssistantPromptTopics.Unclassified, null, null, false,
            reason, "not_evaluated", requestId, patientId);

    // Stage E: ghi "outcome" sau khi phan hoi da hoan tat; best-effort, chi ghi ten loi khi that bai.
    public async Task RecordOutcomeAsync(PatientAssistantOutcome outcome, CancellationToken cancellationToken, bool faulted = false, int? elapsedMs = null)
    {
        if (!auditSink.IsAuditEnabled) return;
        try
        {
            string reason = faulted || cancellationToken.IsCancellationRequested ? "response_interrupted"
                : outcome.HttpStatus == StatusCodes.Status200OK ? "response_finished"
                : outcome.Reason is "mistral_unavailable" or "audit_decision_rejected" ? outcome.Reason
                : "error_response_finished";
            bool delivered = reason == "response_finished" && outcome.GuardVerdict == PatientAssistantVerdicts.Allowed;
            var context = BuildContext(outcome, "response", reason, null, outcome.ResponseId, outcome.HttpStatus);
            await auditSink.RecordOutcomeAsync(context with
            {
                RouteKind = delivered ? outcome.RouteKind : null,
                DepartmentCode = delivered ? outcome.GuidanceCard?.DepartmentCode : null,
                ElapsedMs = elapsedMs
            }, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Patient assistant outcome audit failed ({Failure})", ex.GetType().Name);
        }
    }

    private async Task<PatientAssistantOutcome> AnswerAsync(PatientAssistantOutcome outcome, string message,
        GuardClassification classification, Conversation turn, DateTimeOffset pendingUntil, Func<bool> active,
        CancellationToken cancellationToken)
    {
        var profile = portalStore.GetProfile(outcome.PatientId);
        if (profile == null || !active()) return Unauthorized(outcome.RequestId, outcome.PatientId);

        if (outcome.PromptTopicClass is PatientAssistantPromptTopics.Symptoms or PatientAssistantPromptTopics.Wayfinding)
        {
            var now = clock.GetUtcNow();
            return DepartmentRoutingEngine.Resolve(outcome, classification, message,
                clarificationConsumed: pendingUntil > now || (turn.Pending && turn.ExpiresAt > now));
        }

        bool qa = outcome.PromptTopicClass == PatientAssistantPromptTopics.Qa;
        string profileJson = qa ? ProjectProfile(profile, message) : "{}";
        string referenceJson = qa ? "{}" : referenceStore.GetProjectedContextJson();
        string systemPrompt = PatientAssistantCopy.AnswerSystemPromptTemplate
            .Replace("{TopicClass}", outcome.PromptTopicClass, StringComparison.Ordinal)
            .Replace("{PatientProfileJson}", profileJson, StringComparison.Ordinal)
            .Replace("{HospitalReferenceJson}", referenceJson, StringComparison.Ordinal);

        var wrapped = PatientAssistantGuard.WrapAnswerUserMessage(message);
        var history = turn.ExpiresAt > clock.GetUtcNow() && turn.Topic == outcome.PromptTopicClass ? turn.History : [];
        if (!active()) return Unauthorized(outcome.RequestId, outcome.PatientId);
        MistralChatResult? answer = await llm.AnswerAsync(systemPrompt, history, wrapped, cancellationToken);
        if (!active() || (history.Count > 0 && turn.SessionLimit <= clock.GetUtcNow()))
            return Unauthorized(outcome.RequestId, outcome.PatientId);
        string? responseId = MistralPatientAssistantClient.NormalizeResponseId(answer?.ResponseId);
        string? content = answer?.Content?.Replace(PatientAssistantCopy.ClinicianDisclaimerVi, "", StringComparison.Ordinal)
            .Replace("**", "").Replace("`", "").Trim();
        if (string.IsNullOrWhiteSpace(content) || responseId is null)
            return outcome with
            {
                HttpStatus = StatusCodes.Status503ServiceUnavailable,
                Message = PatientAssistantCopy.AssistantUnavailableMessageVi,
                ResponseId = null,
                Disclaimer = null,
                Reason = "mistral_unavailable"
            };

        return outcome with { Message = content, ResponseId = responseId, Disclaimer = qa ? PatientAssistantCopy.ClinicianDisclaimerVi : null };
    }

    private static string ProjectProfile(PatientProfile profile, string message)
    {
        string tokens = PatientAssistantGuard.NormalizeToAsciiTokens(message);
        bool Mentions(params string[] terms) => terms.Any(term => tokens.Contains($" {term} ", StringComparison.Ordinal));
        var fields = new Dictionary<string, object>();
        if (Mentions("lich kham", "lich tai kham", "tai kham", "hen", "appointment", "follow up")) fields["nextAppointment"] = profile.NextAppointment;
        if (Mentions("bac si", "doctor", "physician")) fields["assignedDoctor"] = profile.AssignedDoctor;
        if (Mentions("khoa", "department")) fields["department"] = profile.Department;
        if (Mentions("phong", "room")) fields["roomId"] = profile.RoomId;
        if (Mentions("nhap vien", "xuat vien", "nam vien", "admission")) fields["admissionStatus"] = profile.AdmissionStatus;
        if (Mentions("bhyt", "bao hiem", "insurance")) fields["identifiers"] = profile.Identifiers;
        if (Mentions("dien thoai", "sdt", "phone")) fields["phone"] = profile.Phone;
        if (Mentions("email", "mail")) fields["email"] = profile.Email;
        if (Mentions("dia chi", "address")) fields["address"] = profile.Address;
        if (Mentions("lien he khan cap", "emergency contact")) fields["emergencyContact"] = profile.EmergencyContact;
        if (Mentions("gioi tinh", "gender")) fields["gender"] = profile.Gender;
        if (Mentions("sinh", "birth", "birthday")) fields["birthDate"] = profile.BirthDate;
        if (Mentions("cham soc", "ghi chu", "notes")) fields["careNotes"] = profile.CareNotes;
        if (Mentions("cam bien", "sensor")) fields["roomSensorOverview"] = profile.RoomSensorOverview;
        if (Mentions("dong thuan", "consent")) fields["consents"] = profile.Consents;
        if (Mentions("truy cap", "access")) fields["accessHistory"] = profile.AccessHistory;
        bool overview = fields.Count == 0 && Mentions("ho so", "record", "profile", "thong tin ca nhan");
        if (overview || Mentions("ma benh nhan", "id")) fields["patientId"] = profile.PatientId;
        if (overview || Mentions("ten", "name")) fields["fullName"] = profile.FullName;
        return JsonSerializer.Serialize(fields, PromptJson);
    }

    // "decision" cho moi nhanh: false hay exception khong phai cancellation deu fail-closed thanh
    // audit_decision_rejected 503; outcome van duoc endpoint ghi o Stage E, cancellation van nem ra ngoai.
    private async Task<PatientAssistantOutcome> RecordDecisionSafeAsync(PatientAssistantOutcome outcome, PatientAssistantAuditState auditState, CancellationToken cancellationToken)
    {
        if (!auditSink.IsAuditEnabled) return outcome;
        auditState.MarkDecisionAttempted(outcome);
        bool recorded;
        try
        {
            recorded = await auditSink.RecordDecisionAsync(
                BuildContext(outcome, "guard", outcome.Reason, outcome.PolicyDecision, null, null), cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Patient assistant decision audit failed ({Failure})", ex.GetType().Name);
            recorded = false;
        }
        if (recorded) return outcome;
        var rejected = outcome with
        {
            HttpStatus = StatusCodes.Status503ServiceUnavailable,
            Message = outcome.IsEmergency ? PatientAssistantCopy.AuditBlockedEmergencyMessageVi : PatientAssistantCopy.AuditBlockedNonEmergencyMessageVi,
            Disclaimer = outcome.IsEmergency ? PatientAssistantCopy.ClinicianDisclaimerVi : null,
            Reason = "audit_decision_rejected"
        };
        auditState.UpdateOutcome(rejected);
        return rejected;
    }

    private static PatientAssistantAuditContext BuildContext(PatientAssistantOutcome o, string stage, string reason,
        string? policyDecision, string? responseId, int? httpStatus) =>
        new(o.RequestId, o.PatientId, o.PromptTopicClass, o.GuardVerdict, stage, reason, policyDecision, responseId, httpStatus);

    public void ResetConversation(string patientId, string conversationId)
    {
        lock (conversationsGate)
        {
            if (conversations.Remove((patientId, conversationId), out var turn)) turn.Invalidated = true;
        }
    }

    public void ClearPatient(string patientId)
    {
        lock (conversationsGate)
        {
            foreach (var key in conversations.Keys.Where(k => k.PatientId == patientId).ToArray())
            {
                conversations[key].Invalidated = true;
                conversations.Remove(key);
            }
        }
    }

    // Under conversationsGate. Never evict a queue with an active or waiting request.
    private Conversation? GetConversation((string PatientId, string ConversationId) key, DateTimeOffset now)
    {
        foreach (var expired in conversations.Where(e => e.Value.Users == 0 && e.Value.ExpiresAt <= now)
                     .Select(e => e.Key).ToArray())
            conversations.Remove(expired);
        if (conversations.TryGetValue(key, out var turn)) return turn;
        if (conversations.Count >= MaxActiveConversations)
        {
            var oldest = conversations.Where(e => e.Value.Users == 0).OrderBy(e => e.Value.LastUsedUtc).FirstOrDefault();
            if (oldest.Value == null) return null;
            conversations.Remove(oldest.Key);
        }
        return conversations[key] = new Conversation();
    }

    // Only successful turns consume pending state. Inherited history cannot outlive its source session.
    private static void Publish(Conversation turn, PatientAssistantOutcome outcome, string message,
        PatientSessionStore.Session? session, DateTimeOffset now)
    {
        var limit = session?.ExpiresAt ?? DateTimeOffset.MaxValue;
        var history = turn.ExpiresAt > now && turn.Topic == outcome.PromptTopicClass ? turn.History : [];
        if (history.Count > 0 && turn.SessionLimit < limit) limit = turn.SessionLimit;
        turn.History = outcome.ResponseId == null ? [] :
            [.. history.TakeLast((MaxExchangesPerConversation - 1) * 2), new("user", message), new("assistant", outcome.Message)];
        turn.Topic = outcome.ResponseId == null ? null : outcome.PromptTopicClass;
        turn.Pending = outcome.Clarification != null;
        turn.LastUsedUtc = now;
        turn.SessionLimit = limit;
        turn.ExpiresAt = now + ConversationTtl < limit ? now + ConversationTtl : limit;
    }
}
