// Dinh nghia cac kieu du lieu trao doi cho cong thong tin benh nhan va tro ly huong dan (chi doc).
// Thuan .NET de dung chung an toan giua HospitalUsers va HospitalApi.
using System.Text.Json.Serialization;

namespace HospitalUsers.Models;

public static class PatientAssistantPromptTopics
{
    public const string Booking = "booking";
    public const string Wayfinding = "wayfinding";
    public const string Symptoms = "symptoms";
    public const string Qa = "qa";
    public const string OffTopic = "off_topic";
    public const string Emergency = "emergency";
    public const string Unclassified = "unclassified";
}

public static class PatientAssistantVerdicts
{
    public const string Allowed = "allowed";
    public const string Refused = "refused";
    public const string EmergencyEscalated = "emergency_escalated";
    public const string NotEvaluated = "not_evaluated";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PatientLoginRequest(string? Identifier, string? Password);

public sealed record PatientLoginResponse(
    bool Success,
    string Message,
    string? AccessToken = null,
    DateTimeOffset? ExpiresAt = null,
    PatientProfile? Patient = null,
    IReadOnlyDictionary<string, string>? Errors = null,
    DateTimeOffset? BlockedUntil = null);

public sealed record PatientProfileResponse(
    bool Success,
    string Message,
    PatientProfile? Patient = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PatientConsentUpdateRequest(bool? Granted);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PatientAssistantRequest(
    string? Message,
    string? ConversationId = null);

public sealed record PatientAssistantApiResponse(
    bool Success,
    string Message,
    Guid RequestId,
    string? ConversationId,
    string GuardVerdict,
    string PromptTopicClass,
    string? ResponseId,
    string? Disclaimer,
    bool IsEmergency,
    DepartmentGuidanceCard? GuidanceCard = null,
    AssistantClarification? Clarification = null,
    IReadOnlyList<AssistantQuickAction>? QuickActions = null);

public sealed record PatientAssistantResponse(
    int HttpStatus,
    bool Success,
    string Message,
    string? RequestId,
    string? ConversationId,
    string GuardVerdict,
    string PromptTopicClass,
    string? ResponseId,
    string? Disclaimer,
    bool IsEmergency,
    DepartmentGuidanceCard? GuidanceCard = null,
    AssistantClarification? Clarification = null,
    IReadOnlyList<AssistantQuickAction>? QuickActions = null);

public sealed record PatientAssistantAdminAuditResponse(
    string StorageMode,
    IReadOnlyList<PatientAssistantAdminAuditEntry> Entries);

public sealed record PatientAssistantAdminAuditEntry(
    Guid RequestId,
    DateTimeOffset RecordedAtUtc,
    Guid? ResourceId,
    string? PromptTopicClass,
    string? GuardVerdict,
    int? HttpStatus,
    string? ResponseId,
    bool Paired,
    bool EvidenceAcknowledged,
    bool? ReplayProofValid,
    string Severity,
    string Status,
    PatientAssistantAdminAuditEvent? Decision,
    PatientAssistantAdminAuditEvent? Outcome);

public sealed record PatientAssistantAdminAuditEvent(
    Guid EventId,
    Guid RequestId,
    DateTimeOffset RecordedAtUtc,
    string EventType,
    Guid ResourceId,
    string Stage,
    string Reason,
    string? PolicyDecision,
    string PromptTopicClass,
    string GuardVerdict,
    int? HttpStatus,
    string? ResponseId,
    bool EvidenceAcknowledged,
    bool? ReplayProofValid,
    string? RouteKind = null,
    string? DepartmentCode = null,
    int? ElapsedMs = null);

public sealed record SessionAuditEntry(Guid EventId, DateTimeOffset RecordedAtUtc, bool Patient, bool Login);
