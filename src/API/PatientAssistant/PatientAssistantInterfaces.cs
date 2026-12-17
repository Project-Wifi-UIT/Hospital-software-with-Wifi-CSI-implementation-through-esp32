namespace HospitalApi;

internal interface IPatientAssistantReferenceStore
{
    string GetProjectedContextJson();
}

internal sealed record PatientAssistantAuditContext(
    Guid RequestId,
    string PatientId,
    string PromptTopicClass,
    string GuardVerdict,
    string Stage,
    string Reason,
    string? PolicyDecision,
    string? ResponseId,
    int? HttpStatus);

internal interface IPatientAssistantAuditSink
{
    bool IsAuditEnabled { get; }
    Task<bool> RecordDecisionAsync(PatientAssistantAuditContext context, CancellationToken cancellationToken);
    Task RecordOutcomeAsync(PatientAssistantAuditContext context, CancellationToken cancellationToken);
}
