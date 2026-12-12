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
    Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

internal interface IEvidenceTrafficCoordinator
{
    IDisposable BeginForegroundRead();
    bool HasForegroundActivity { get; }
    Task<IDisposable> AcquireBackgroundSlotAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IDisposable>(NoopLease.Instance);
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
}

file sealed class NoopLease : IDisposable
{
    public static readonly NoopLease Instance = new();
    public void Dispose() { }
}
