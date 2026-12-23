using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HospitalApi;

internal enum RateLimitCaptureStatus
{
    QueuedIndividual,
    AggregatedOverflow,
    CaptureFailed
}

internal sealed record RateLimitRejectionRequest(
    Guid RequestId,
    DateTimeOffset RecordedAtUtc,
    string Action,
    Guid ResourceId,
    int? RequestedVersion);

internal sealed record RateLimitCaptureResult(
    RateLimitCaptureStatus Status,
    Guid? DecisionEventId = null,
    Guid? OutcomeEventId = null,
    Guid? SummaryEventId = null);

internal sealed record RateLimitSummaryWindow(
    Guid EventId,
    DateTimeOffset IntervalStartUtc,
    DateTimeOffset IntervalEndUtc,
    long RejectedCount,
    DateTimeOffset? RecordedAtUtc = null);

internal interface IRateLimitAuditBuffer
{
    Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken cancellationToken);
    Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken cancellationToken);
}

internal interface IEvidenceTrafficCoordinator
{
    IDisposable BeginForegroundRead();
    bool HasForegroundActivity { get; }
    Task<IDisposable> AcquireBackgroundSlotAsync(CancellationToken cancellationToken);
}

internal static class AuditEventFactory
{
    public static EvidenceSubmission CreateIndividualEvent(
        Guid eventId,
        Guid requestId,
        DateTimeOffset recordedAtUtc,
        string eventType,
        string resourceType,
        Guid resourceId,
        int? requestedVersion,
        int? clinicalVersion,
        string? staffId,
        string action,
        string stage,
        string reason,
        string? policyDecision,
        object? checks,
        int? grantRevision,
        int? policyVersion,
        int? httpStatus)
    {
        var utc = recordedAtUtc.ToUniversalTime();
        var payload = new
        {
            eventId,
            requestId,
            recordedAtUtc = utc,
            eventType,
            resourceType,
            resourceId,
            requestedVersion,
            clinicalVersion,
            staffId,
            action,
            stage,
            reason,
            policyDecision,
            checks,
            grantRevision,
            policyVersion,
            httpStatus
        };
        return new(eventId, requestId, utc, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web));
    }

    public static EvidenceSubmission CreateRateLimitDecision(RateLimitRejectionRequest rejection, Guid eventId) =>
        CreateIndividualEvent(
            eventId: eventId,
            requestId: rejection.RequestId,
            recordedAtUtc: rejection.RecordedAtUtc,
            eventType: "decision",
            resourceType: "unknown",
            resourceId: rejection.ResourceId,
            requestedVersion: rejection.RequestedVersion,
            clinicalVersion: null,
            staffId: null,
            action: rejection.Action,
            stage: "rate_limited",
            reason: "rate_limited",
            policyDecision: "not_evaluated",
            checks: null,
            grantRevision: null,
            policyVersion: null,
            httpStatus: null);

    public static EvidenceSubmission CreateRateLimitOutcome(
        RateLimitRejectionRequest rejection,
        Guid outcomeEventId,
        DateTimeOffset outcomeRecordedAtUtc,
        string reason = "error_response_finished",
        int httpStatus = 429) =>
        CreateIndividualEvent(
            eventId: outcomeEventId,
            requestId: rejection.RequestId,
            recordedAtUtc: outcomeRecordedAtUtc,
            eventType: "outcome",
            resourceType: "unknown",
            resourceId: rejection.ResourceId,
            requestedVersion: rejection.RequestedVersion,
            clinicalVersion: null,
            staffId: null,
            action: rejection.Action,
            stage: "response",
            reason: reason,
            policyDecision: null,
            checks: null,
            grantRevision: null,
            policyVersion: null,
            httpStatus: httpStatus);

    public static EvidenceSubmission CreateRateLimitSummary(
        Guid eventId,
        DateTimeOffset recordedAtUtc,
        DateTimeOffset intervalStartUtc,
        DateTimeOffset intervalEndUtc,
        long rejectedCount)
    {
        if (eventId == Guid.Empty) throw new ArgumentException("Summary eventId must be non-empty.", nameof(eventId));
        var utc = recordedAtUtc.ToUniversalTime();
        var start = intervalStartUtc.ToUniversalTime();
        var end = intervalEndUtc.ToUniversalTime();
        if (start >= end) throw new ArgumentException("Summary intervalStartUtc must precede intervalEndUtc.");
        if (end > utc) throw new ArgumentException("Summary intervalEndUtc cannot exceed recordedAtUtc.");
        if (rejectedCount < 1) throw new ArgumentOutOfRangeException(nameof(rejectedCount));
        var payload = new
        {
            eventId,
            requestId = eventId,
            recordedAtUtc = utc,
            eventType = "rate_limit_summary",
            intervalStartUtc = start,
            intervalEndUtc = end,
            rejectedCount,
            stage = "rate_limited",
            reason = "rate_limited_overflow"
        };
        return new(eventId, eventId, utc, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web));
    }

    // Ma tai nguyen chi lien ket hai su kien cua cung mot yeu cau, khong dinh danh benh nhan.
    public static Guid AssistantResourceId(Guid requestId)
    {
        if (requestId == Guid.Empty) throw new ArgumentException("Missing request ID.", nameof(requestId));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            $"hospital-patient-assistant-exchange-v2:{requestId:N}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public static EvidenceSubmission CreateAssistantDecision(
        PatientAssistantAuditContext context,
        DateTimeOffset recordedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        return CreateAssistantEvent(context, recordedAtUtc, "decision", context.PolicyDecision, null, null);
    }

    public static EvidenceSubmission CreateAssistantOutcome(
        PatientAssistantAuditContext context,
        DateTimeOffset recordedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        return CreateAssistantEvent(context, recordedAtUtc, "outcome", null, context.ResponseId, context.HttpStatus);
    }

    private static EvidenceSubmission CreateAssistantEvent(
        PatientAssistantAuditContext context,
        DateTimeOffset recordedAtUtc,
        string eventType,
        string? policyDecision,
        string? responseId,
        int? httpStatus)
    {
        if (context.RequestId == Guid.Empty)
            throw new ArgumentException("Patient assistant requestId must be non-empty.", nameof(context));

        var utc = recordedAtUtc.ToUniversalTime();
        var eventId = Guid.NewGuid();
        var payload = new
        {
            eventId,
            requestId = context.RequestId,
            recordedAtUtc = utc,
            eventType,
            resourceType = "PatientAssistant",
            resourceId = AssistantResourceId(context.RequestId),
            staffId = (string?)null,
            action = "patient_assistant",
            stage = context.Stage,
            reason = context.Reason,
            policyDecision,
            promptTopicClass = context.PromptTopicClass,
            guardVerdict = context.GuardVerdict,
            responseId = MistralPatientAssistantClient.NormalizeResponseId(responseId),
            httpStatus,
            routeKind = context.RouteKind is "department" or "reception" or "clarification" or "landmark"
                ? context.RouteKind : null,
            departmentCode = context.RouteKind == "department"
                ? HospitalUsers.Models.DepartmentCatalog.Find(context.DepartmentCode)?.Card?.DepartmentCode : null,
            elapsedMs = context.ElapsedMs
        };
        var eventJson = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
        if (Encoding.UTF8.GetByteCount(eventJson) > 32768)
            throw new InvalidOperationException("Patient assistant audit event exceeds the evidence payload limit.");

        return new(eventId, context.RequestId, utc, eventJson);
    }
}
