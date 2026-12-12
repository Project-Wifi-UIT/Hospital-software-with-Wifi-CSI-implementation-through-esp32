using System.Text.Json;
using HospitalUsers.Models;

namespace HospitalApi;

internal sealed record AccessEvaluation(string Reason, bool? Doctor = null, bool? Consent = null,
    bool? Permission = null, bool? Unexpired = null, int? GrantRevision = null)
{
    public bool Allowed => Reason == "allowed";
    public object Checks => new { Doctor = Label(Doctor), Consent = Label(Consent), Grant = Label(Permission), Expiry = Label(Unexpired) };
    private static string Label(bool? value) => value switch { true => "passed", false => "failed", _ => "not_evaluated" };
}

internal sealed record AuditedRoute(string Action);

internal sealed class ObservationAudit(HttpContext context, TimeProvider clock, AuditDelivery delivery, string action, Guid resourceId)
{
    private readonly Guid requestId = Guid.NewGuid();
    private readonly DateTimeOffset started = clock.GetUtcNow();
    private ReceiptWindow? receiptDeadline;
    private string resourceType = "unknown";
    private string? staffId;
    private string outcome = "response_finished";
    private bool excluded;

    public static ObservationAudit? For(HttpContext context) => context.Features.Get<ObservationAudit>();

    public static async Task Invoke(HttpContext context, RequestDelegate next)
    {
        var route = context.GetEndpoint()?.Metadata.GetMetadata<AuditedRoute>();
        if (route is null || !Guid.TryParse(context.Request.RouteValues["id"]?.ToString(), out var id))
        {
            await next(context);
            return;
        }

        var audit = new ObservationAudit(context, context.RequestServices.GetRequiredService<TimeProvider>(),
            context.RequestServices.GetRequiredService<AuditDelivery>(), route.Action, id);
        context.Features.Set(audit);
        context.Response.Headers["X-Request-ID"] = audit.requestId.ToString();
        try
        {
            await next(context);
            if (audit.excluded) return;
            await context.Response.CompleteAsync();
            await audit.RecordOutcome(context.RequestAborted.IsCancellationRequested ? "response_interrupted" : audit.outcome);
        }
        catch (Exception) when (context.Response.HasStarted || context.RequestAborted.IsCancellationRequested)
        {
            if (!audit.excluded) await audit.RecordOutcome("response_interrupted");
            throw;
        }
        catch (Exception ex) when (!audit.excluded)
        {
            context.RequestServices.GetRequiredService<ILogger<ObservationAudit>>()
                .LogError("Clinical read failed. Failure {Failure}", ex.GetType().Name);
            var failure = await audit.StopAsync("service_error", 503);
            await failure.ExecuteAsync(context);
            await context.Response.CompleteAsync();
            await audit.RecordOutcome(audit.outcome);
        }
        finally { audit.receiptDeadline?.Dispose(); }
    }

    public void Identify(string kind)
    {
        if (kind == "ImagingStudy") excluded = true;
        if (kind == "Observation") resourceType = kind;
    }

    public async Task<bool> DecideAsync(string stage, string decision, AccessEvaluation evaluation, int? policyVersion)
    {
        if (context.Items["AuthenticatedUser"] is User user) staffId = user.StaffId;
        receiptDeadline ??= new ReceiptWindow();
        var item = Event("decision", stage, decision, evaluation.Reason, evaluation, policyVersion, null);
        return await delivery.DeliverAsync(item, receiptDeadline);
    }

    public async Task<IResult> StopAsync(string reason, int status)
    {
        var verified = await DecideAsync(reason, "not_evaluated", new(reason), null);
        return Error(verified ? status : 503);
    }

    public IResult Error(int status)
    {
        string code = status switch
        {
            401 => "AUTHENTICATION_REQUIRED",
            404 => "ACCESS_UNVERIFIED",
            429 => "RATE_LIMITED",
            _ => "TEMPORARY_SERVICE_ERROR"
        };
        string message = status switch
        {
            401 => "Vui lòng đăng nhập lại.",
            404 => "Hệ thống chưa xác minh được quyền truy cập của bạn.",
            429 => "Có quá nhiều yêu cầu. Vui lòng thử lại.",
            _ => "Hệ thống tạm thời chưa thể xử lý yêu cầu. Vui lòng thử lại."
        };
        context.Response.Headers["X-Support-Code"] = code;
        outcome = receiptDeadline?.Failure ?? "error_response_finished";
        return Results.Json(new { success = false, code, message, requestId, recordedAtUtc = started }, statusCode: status);
    }

    private async Task RecordOutcome(string result)
    {
        using var deadline = new ReceiptWindow();
        await delivery.DeliverAsync(Event("outcome", "response", null, result, null, null, context.Response.StatusCode), deadline);
    }

    private EvidenceSubmission Event(string eventType, string stage, string? policyDecision, string reason,
        AccessEvaluation? evaluation, int? policyVersion, int? status)
    {
        var eventId = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var payload = new
        {
            eventId, requestId, recordedAtUtc = now, eventType, resourceType, resourceId, staffId, action,
            stage, reason, policyDecision, checks = evaluation?.Checks, grantRevision = evaluation?.GrantRevision,
            policyVersion, httpStatus = status
        };
        return new(eventId, requestId, now, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web));
    }
}
