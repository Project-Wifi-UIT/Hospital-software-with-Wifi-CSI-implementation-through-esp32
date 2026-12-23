// Cac tuyen cong benh nhan map TRUC TIEP tren app, NGOAI nhom /api da xac thuc cua nhan vien.
// Moi tuyen deu doc token rieng qua PatientSessionStore (aud "HospitalPatientPortal", typ "patient");
// token nhan vien nhan 401 o day va token benh nhan nhan 401 o cac tuyen nhan vien.
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HospitalUsers.Models;

namespace HospitalApi;

internal static class PatientAssistantEndpoints
{
    private static readonly Regex IdPattern = new(@"^[A-Za-z0-9_-]{1,64}\z", RegexOptions.Compiled);

    public static void Map(WebApplication app)
    {
        // Dang nhap cong benh nhan: anonymous, gioi han "auth" 12/phut theo IP.
        app.MapPost("/api/patient/auth/login", async (HttpContext ctx, IPatientPortalStore store, PatientSessionStore sessions, SessionAudit audit) =>
        {
            PatientLoginRequest? request;
            try
            {
                request = await ctx.Request.ReadFromJsonAsync<PatientLoginRequest>(JsonSerializerOptions.Web, ctx.RequestAborted);
            }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException)
            {
                await WriteAsync(ctx, StatusCodes.Status400BadRequest,
                    new PatientLoginResponse(false, "Dữ liệu gửi lên không hợp lệ."));
                return;
            }
            if (request is null)
            {
                await WriteAsync(ctx, StatusCodes.Status400BadRequest,
                    new PatientLoginResponse(false, "Dữ liệu gửi lên không hợp lệ."));
                return;
            }

            PatientPortalLoginResult result = store.Login(request.Identifier ?? "", request.Password ?? "");
            if (result.BlockedUntil is not null)
            {
                await WriteAsync(ctx, StatusCodes.Status429TooManyRequests,
                    new PatientLoginResponse(false, result.Message, BlockedUntil: result.BlockedUntil));
                return;
            }
            if (result.Errors is { Count: > 0 })
            {
                await WriteAsync(ctx, StatusCodes.Status400BadRequest,
                    new PatientLoginResponse(false, result.Message, Errors: result.Errors));
                return;
            }
            if (!result.Success || result.Patient is null)
            {
                await WriteAsync(ctx, StatusCodes.Status401Unauthorized, new PatientLoginResponse(false, result.Message));
                return;
            }

            // Cap phien rieng trong PatientSessionStore; day du 10000 phien -> 503.
            var session = sessions.Create(result.Patient.PatientId);
            if (session is null)
            {
                await WriteAsync(ctx, StatusCodes.Status503ServiceUnavailable,
                    new PatientLoginResponse(false, "Máy chủ đang bận. Vui lòng thử lại."));
                return;
            }
            audit.Record(patient: true, login: true);
            await WriteAsync(ctx, StatusCodes.Status200OK, new PatientLoginResponse(true, result.Message,
                session.Value.Token, session.Value.ExpiresAt, result.Patient));
        }).RequireRateLimiting("auth");

        app.MapPost("/api/patient/auth/logout", (HttpContext ctx, PatientSessionStore sessions, PatientAssistantService assistant, SessionAudit audit) =>
        {
            var token = Token(ctx);
            var active = sessions.Find(token);
            if (sessions.Revoke(token) is { } patientId)
            {
                assistant.ClearPatient(patientId);
                if (active is not null) audit.Record(patient: true, login: false);
            }
            return Results.Ok(new PatientLoginResponse(true, "Đã đăng xuất."));
        });

        // Ho so cua chinh benh nhan dang dang nhap.
        app.MapGet("/api/patient/me", (HttpContext ctx, PatientSessionStore sessions, IPatientPortalStore store) =>
        {
            var session = sessions.Find(Token(ctx));
            var profile = session is null ? null : store.GetProfile(session.PatientId);
            if (profile is null)
                return Results.Json(new PatientProfileResponse(false, "Vui lòng đăng nhập lại."), statusCode: StatusCodes.Status401Unauthorized);
            return Results.Ok(new PatientProfileResponse(true, "", profile));
        });

        // Cap nhat mot muc dong y bang nut Tab 3 rieng; assistant khong bao gio tu thay doi.
        app.MapPut("/api/patient/me/consents/{consentId}", async (string consentId, HttpContext ctx,
            PatientSessionStore sessions, IPatientPortalStore store) =>
        {
            var session = sessions.Find(Token(ctx));
            if (session is null)
                return Results.Json(new PatientProfileResponse(false, "Vui lòng đăng nhập lại."), statusCode: StatusCodes.Status401Unauthorized);
            if (!IdPattern.IsMatch(consentId))
                return Results.Json(new PatientProfileResponse(false, "Mã quyền đồng ý không hợp lệ."), statusCode: StatusCodes.Status400BadRequest);

            PatientConsentUpdateRequest? request;
            try
            {
                request = await ctx.Request.ReadFromJsonAsync<PatientConsentUpdateRequest>(JsonSerializerOptions.Web, ctx.RequestAborted);
            }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException)
            {
                return Results.Json(new PatientProfileResponse(false, "Dữ liệu gửi lên không hợp lệ."), statusCode: StatusCodes.Status400BadRequest);
            }
            if (request?.Granted is not bool granted)
                return Results.Json(new PatientProfileResponse(false, "Thiếu trường granted."), statusCode: StatusCodes.Status400BadRequest);

            PatientConsentUpdateResult result = await store.UpdateConsentAsync(session.PatientId, consentId, granted, ctx.RequestAborted);
            if (!result.PatientFound)
                return Results.Json(new PatientProfileResponse(false, "Vui lòng đăng nhập lại."), statusCode: StatusCodes.Status401Unauthorized);
            if (!result.ConsentFound)
                return Results.Json(new PatientProfileResponse(false, "Không tìm thấy quyền đồng ý."), statusCode: StatusCodes.Status404NotFound);
            return Results.Ok(new PatientProfileResponse(true, "Đã cập nhật quyền đồng ý.", result.Profile));
        });

        app.MapDelete("/api/patient-assistant/conversations/{**conversationId}",
            (string? conversationId, HttpContext ctx, PatientSessionStore sessions, PatientAssistantService assistant) =>
        {
            var session = sessions.Find(Token(ctx));
            if (session is null) return Results.Unauthorized();
            if (conversationId is null || !IdPattern.IsMatch(conversationId))
                return Results.BadRequest(new ApiResult(false, "Mã cuộc trò chuyện không hợp lệ."));
            assistant.ResetConversation(session.PatientId, conversationId);
            return Results.NoContent();
        });

        // Tro ly chi doc: mot request -> mot JSON duy nhat, khong streaming; gioi han "patient-assistant" 20/phut/IP.
        app.MapPost("/api/patient-assistant", async (HttpContext ctx, PatientSessionStore sessions, PatientAssistantService assistant) =>
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var requestId = Guid.NewGuid();
            ctx.Response.Headers["X-Request-ID"] = requestId.ToString("D");
            var ct = ctx.RequestAborted;

            var session = sessions.Find(Token(ctx));
            if (session is null)
            {
                await WriteAssistantAsync(ctx, Error(requestId, null, "Vui lòng đăng nhập lại.", StatusCodes.Status401Unauthorized), ct);
                return;
            }

            // Chi chap nhan dung { message, conversationId? }; truong khong mapping -> 400 (Disallow).
            PatientAssistantRequest? request;
            try
            {
                request = await ctx.Request.ReadFromJsonAsync<PatientAssistantRequest>(JsonSerializerOptions.Web, ct);
            }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException)
            {
                await WriteAssistantAsync(ctx, Error(requestId, null, "Dữ liệu gửi lên không hợp lệ.", StatusCodes.Status400BadRequest), ct);
                return;
            }

            string? message = request?.Message;
            if (message is null || message.Trim().Length is < 1 or > 1000
                || message.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            {
                await WriteAssistantAsync(ctx, Error(requestId, null, "Tin nhắn không hợp lệ.", StatusCodes.Status400BadRequest), ct);
                return;
            }

            string conversationId;
            if (request!.ConversationId is null)
                conversationId = Guid.NewGuid().ToString("N");
            else if (request.ConversationId.Length == 0 || !IdPattern.IsMatch(request.ConversationId))
            {
                await WriteAssistantAsync(ctx, Error(requestId, null, "Mã cuộc trò chuyện không hợp lệ.", StatusCodes.Status400BadRequest), ct);
                return;
            }
            else
                conversationId = request.ConversationId;

            var auditState = new PatientAssistantAuditState();
            var faulted = false;
            try
            {
                PatientAssistantOutcome outcome = await assistant.ProcessAsync(requestId, session.PatientId, message, conversationId, auditState, ct, session);
                outcome = assistant.CheckRelease(outcome, session);
                auditState.UpdateOutcome(outcome);
                var response = new PatientAssistantApiResponse(outcome.HttpStatus == StatusCodes.Status200OK, outcome.Message,
                    requestId, outcome.HttpStatus == StatusCodes.Status401Unauthorized ? null : conversationId,
                    outcome.GuardVerdict, outcome.PromptTopicClass, outcome.ResponseId, outcome.Disclaimer, outcome.IsEmergency,
                    outcome.GuidanceCard, outcome.Clarification, outcome.QuickActions);
                await WriteAssistantAsync(ctx, (outcome.HttpStatus, response), ct);
                await ctx.Response.CompleteAsync();
            }
            catch
            {
                faulted = true;
                throw;
            }
            finally
            {
                if (auditState.DecisionAttempted && auditState.LatestOutcome is { } latestOutcome
                    && auditState.TryMarkOutcomeSent())
                {
                    int effectiveStatus = faulted && !ctx.Response.HasStarted
                        ? StatusCodes.Status503ServiceUnavailable
                        : latestOutcome.HttpStatus;
                    await assistant.RecordOutcomeAsync(latestOutcome with { HttpStatus = effectiveStatus },
                        CancellationToken.None, faulted || ct.IsCancellationRequested,
                        (int)Math.Min(int.MaxValue, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds));
                }
            }
        }).RequireRateLimiting("patient-assistant");
    }

    // Nhat ky quan tri tro ly cong benh nhan: nam trong nhom /api/admin da xac thuc san nen ke thua
    // ranh gioi Tailscale, khoa pham vi (lock), bo loc admin cu va 401 voi token benh nhan.
    // Che do pham vi: ActorAsync phai co ManageAccounts HOAC AuditAccess, neu khong -> 403.
    public static void MapAdmin(RouteGroupBuilder admin, bool scopedEnabled)
    {
        async Task<bool> CanRead(HttpContext ctx, ScopedAuthority authority, CancellationToken ct)
        {
            if (!scopedEnabled) return true; // The parent group already checks IsAdmin.
            var actor = await authority.ActorAsync(ctx, await authority.ReadAsync(ct));
            return actor is not null && (actor.Has(AuthorityPower.ManageAccounts) || actor.Has(AuthorityPower.AuditAccess));
        }

        admin.MapGet("/session-audit", async (HttpContext ctx, ScopedAuthority authority,
            SessionAudit audit, CancellationToken ct) =>
        {
            if (!await CanRead(ctx, authority, ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return Results.Ok(audit.Read());
        });

        admin.MapGet("/patient-assistant/audit", async (HttpContext ctx, ScopedAuthority authority,
            PatientAssistantAuditStore store, ILoggerFactory loggerFactory, CancellationToken cancellationToken) =>
        {
            var logger = loggerFactory.CreateLogger("HospitalApi.PatientAssistantEndpoints");
            if (!await CanRead(ctx, authority, cancellationToken)) return Results.StatusCode(StatusCodes.Status403Forbidden);

            // requestId tuy chon: sai dinh dang hoac GUID rong -> 400; khong ton tai -> 404.
            Guid? requestId = null;
            if (ctx.Request.Query.TryGetValue("requestId", out var rawRequestId))
            {
                if (rawRequestId.Count != 1 || !Guid.TryParse(rawRequestId[0], out var parsedRequestId) || parsedRequestId == Guid.Empty)
                    return Results.BadRequest();
                requestId = parsedRequestId;
            }

            // limit tuy chon 1..500, mac dinh 200; sai -> 400.
            var limit = PatientAssistantAuditStore.DefaultLimit;
            if (ctx.Request.Query.TryGetValue("limit", out var rawLimit))
            {
                if (rawLimit.Count != 1 ||
                    !int.TryParse(rawLimit[0], NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLimit) ||
                    parsedLimit is < 1 or > PatientAssistantAuditStore.MaxLimit)
                    return Results.BadRequest();
                limit = parsedLimit;
            }

            PatientAssistantAdminAuditResponse? audit;
            try
            {
                audit = await store.GetAsync(requestId, limit, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // SQL that bai -> 503 chung, chi ghi ten loai loi, khong lo chi tiet.
                logger.LogError("Patient assistant admin audit read failed. Failure {Failure}", ex.GetType().Name);
                return Results.Json(new ApiResult(false, "Máy chủ không thể hoàn tất thao tác. Vui lòng thử lại."),
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            // Luon tra PatientAssistantAdminAuditResponse voi Entries, ke ca khi loc theo mot requestId.
            return audit is null ? Results.NotFound() : Results.Ok(audit);
        });
    }

    private static (int Status, PatientAssistantApiResponse Body) Error(Guid requestId, string? conversationId, string message, int status) =>
        (status, new PatientAssistantApiResponse(false, message, requestId, conversationId,
            PatientAssistantVerdicts.NotEvaluated, PatientAssistantPromptTopics.Unclassified, null, null, false));

    private static async Task WriteAssistantAsync(HttpContext ctx, (int Status, PatientAssistantApiResponse Body) payload, CancellationToken ct)
    {
        ctx.Response.StatusCode = payload.Status;
        await ctx.Response.WriteAsJsonAsync(payload.Body, JsonSerializerOptions.Web, ct);
    }

    private static Task WriteAsync(HttpContext ctx, int status, PatientLoginResponse body) =>
        WriteJsonAsync(ctx, status, body);

    private static async Task WriteJsonAsync<T>(HttpContext ctx, int status, T body)
    {
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(body, JsonSerializerOptions.Web);
    }

    // Trich Bearer token giong cach ApiHost.Token cua nhom nhan vien.
    private static string? Token(HttpContext ctx)
    {
        var value = ctx.Request.Headers.Authorization.ToString();
        return value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? value[7..].Trim() : null;
    }
}
