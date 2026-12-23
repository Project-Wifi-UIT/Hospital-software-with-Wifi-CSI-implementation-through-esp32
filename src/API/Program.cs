// Khoi dong may chu va noi cac dia chi API voi ham xu ly.
// Kiem tra phien dang nhap, gioi han yeu cau, ranh gioi mang quan tri Tailscale va he thong phan cap 22 vai tro (ScopedAuthority).
// Khi ScopedAuthority:Enabled=true: chan Classroom:DirectSqlEnabled, bo sung transitionStatus tren /api/me
// va ap dung cong phien ban client (ScopedAuthority:MinimumClientVersion -> 426) cho tuyen quan tri cu.
using System.Net;
using System.Threading.RateLimiting;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.Services.FhirObservation;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace HospitalApi;

public static class Program
{
    // Diem vao chinh: kiem tra cau hinh DB/MFA khi truyen co hoac chay may chu API.
    public static async Task Main(string[] args)
    {
        if (args.Contains("--clinical-rotation-worker"))
        {
            var worker = Host.CreateApplicationBuilder(args.Where(arg => arg != "--clinical-rotation-worker").ToArray());
            worker.Services.AddSingleton(TimeProvider.System);
            worker.Services.AddSingleton<IWorkflowStore>(_ => new SqlWorkflowStore(() => worker.Configuration["HOSPITAL_DB_CONNECTION"] ?? ""));
            ClinicalEndpoints.Register(worker.Services, worker.Configuration);
            worker.Services.AddHostedService<ClinicalRotationWorker>();
            await worker.Build().RunAsync();
            return;
        }
        if (args.Contains("--check-otp-config") || args.Contains("--check-auth-config"))
        {
            await using var app = ApiHost.Build([]);
            _ = app.Services.GetRequiredService<MfaSecretProtector>();
            bool migration = await ((UserRepository)app.Services.GetRequiredService<IUserRepository>()).CanResetPasswordAsync();
            bool authenticator = await ((SqlAuthenticatorRepository)app.Services.GetRequiredService<IAuthenticatorRepository>()).IsConfigured();
            Console.WriteLine($"Authenticator key configured: True; authenticator schema accessible: {authenticator}; password-reset procedure accessible: {migration}");
            Environment.ExitCode = authenticator && migration ? 0 : 1;
            return;
        }
        await ApiHost.Build(args).RunAsync();
    }
}

public static class ApiHost
{
    // Cau hinh dich vu, gioi han toc do, ranh gioi mang quan tri va cac tuyen API.
    public static WebApplication Build(string[] args, IUserRepository? testRepository = null, TimeProvider? clock = null,
        IAuthenticatorRepository? testCredentials = null, MfaSecretProtector? testProtector = null,
        Action<IServiceCollection>? configureTestServices = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        bool clinicalEnabled = builder.Configuration.GetValue<bool>("Clinical:Enabled");
        bool assistantEnabled = builder.Configuration.GetValue<bool>("PatientAssistant:Enabled");
        if (clinicalEnabled && builder.Configuration["Clinical:AccessFile"] is { Length: > 0 } accessFile)
            builder.Configuration.AddJsonFile(Path.GetFullPath(accessFile), optional: false, reloadOnChange: true);
        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16384);
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1; // Trust only the loopback tunnel proxy (the framework default).
            // Chi tin 1 buoc proxy loopback tu tunnel noi bo.
        });
        builder.Services.AddSingleton<IUserRepository>(testRepository ?? new UserRepository(
            () => builder.Configuration["HOSPITAL_DB_CONNECTION"] ?? ""));
        var jwt = JwtTokenManager.FromConfiguration(builder.Configuration, clock ?? TimeProvider.System);
        builder.Services.AddSingleton(jwt);
        builder.Services.AddSingleton(new SessionStore(clock ?? TimeProvider.System, jwt));
        builder.Services.AddSingleton(new DeviceApiKeyValidator(builder.Configuration));
        builder.Services.AddScoped<IOperationsRepository>(_ => new SqlOperationsRepository(() => builder.Configuration["HOSPITAL_DB_CONNECTION"] ?? ""));
        builder.Services.AddSingleton(clock ?? TimeProvider.System);
        var handoffProtection = builder.Services.AddDataProtection().SetApplicationName("HospitalApi");
        if (builder.Configuration["Workflow:ProtectionKeys"] is { Length: > 0 } protectionPath)
            handoffProtection.PersistKeysToFileSystem(new DirectoryInfo(Path.GetFullPath(protectionPath)));
        builder.Services.AddSingleton<IWorkflowStore>(_ => builder.Configuration["Workflow:LocalPath"] is { Length: > 0 } workflowPath
            ? new FileWorkflowStore(Path.GetFullPath(workflowPath))
            : new SqlWorkflowStore(() => builder.Configuration["HOSPITAL_DB_CONNECTION"] ?? ""));
        bool scopedEnabled = builder.Configuration.GetValue<bool>("ScopedAuthority:Enabled");
        if (scopedEnabled && builder.Configuration.GetValue<bool>("Classroom:DirectSqlEnabled"))
            throw new InvalidOperationException("Classroom direct SQL mode cannot be enabled in a protected ScopedAuthority deployment.");
        Version? minClientVersion = null;
        if (builder.Configuration["ScopedAuthority:MinimumClientVersion"] is { Length: > 0 } rawMinClient)
        {
            string normalizedMin = rawMinClient.Split(['-', '+'], 2)[0];
            if (!Version.TryParse(normalizedMin, out minClientVersion))
                throw new InvalidOperationException("Invalid ScopedAuthority:MinimumClientVersion configuration.");
        }
        builder.Services.AddSingleton(sp => new ScopedAuthority(builder.Configuration, sp.GetRequiredService<IUserRepository>(),
            sp.GetRequiredService<IWorkflowStore>(), sp.GetRequiredService<TimeProvider>(), scopedEnabled));
        builder.Services.AddSingleton<IAuthenticatorRepository>(testCredentials ?? new SqlAuthenticatorRepository(() => builder.Configuration["HOSPITAL_DB_CONNECTION"] ?? ""));
        builder.Services.AddSingleton(new AuthenticatorChallenges(clock ?? TimeProvider.System));
        builder.Services.AddSingleton(sp => testProtector ?? MfaSecretProtector.FromConfiguration(builder.Configuration));
        builder.Services.AddScoped<AuthenticatorService>();
        builder.Services.AddSingleton<OtpStore>();
        builder.Services.AddSingleton<RecoveryMailbox>();
        builder.Services.AddSingleton<IRecoveryMail, GmailRecoveryMail>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<RecoveryMailbox>());
        builder.Services.AddSingleton<StaffReviews>();
        builder.Services.AddSingleton<PatientPasswords>();
        // AuthService chia se bo dem PasswordAttempts giua cac request trong tien trinh API.
        builder.Services.AddSingleton<PasswordAttempts>();
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<AdminService>();
        builder.Services.AddSingleton<IFhirObservationService>(sp => new FhirObservationService(sp.GetRequiredService<TimeProvider>()));
        // Tro ly cong benh nhan cung tham gia audit: bat Audit khi clinical HOAC assistant duoc bat.
        bool auditEnabled = (clinicalEnabled || assistantEnabled) && builder.Configuration.GetValue<bool>("Audit:Enabled");
        if (auditEnabled) AuditDelivery.Register(builder.Services, builder.Configuration);
        if (assistantEnabled)
        {
            // Dich vu cong benh nhan: kho phien rieng (JWE aud "HospitalPatientPortal"), kho ho so gia lap
            // va proxy Mistral chi dang ky khi bat co. Token nhan vien va benh nhan khong dung chung store.
            builder.Services.AddSingleton<IPatientPortalStore>(sp => new PatientPortalStore(sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<PatientPasswords>()));
            builder.Services.AddSingleton(sp => new PatientSessionStore(sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<JwtTokenManager>(), sp.GetRequiredService<IPatientPortalStore>()));
            // Ket noi kho danh muc tinh va dich vu audit/evidence that cho tro ly cong benh nhan.
            builder.Services.AddSingleton<IPatientAssistantReferenceStore, PatientAssistantReferenceStore>();
            builder.Services.AddSingleton<IPatientAssistantAuditSink>(sp => new PatientAssistantAudit(
                sp.GetService<AuditDelivery>(),
                sp.GetRequiredService<TimeProvider>()));
            builder.Services.AddSingleton<IPatientAssistantLlmClient, MistralPatientAssistantClient>();
            builder.Services.AddSingleton<PatientAssistantService>();
            // Khong redirect, khong cookie; timeout rieng tung cuoc goi, gioi han buffer phan hoi 64 KiB.
            builder.Services.AddHttpClient("MistralPatientAssistant", client =>
            {
                client.MaxResponseContentBufferSize = 65536;
                client.Timeout = Timeout.InfiniteTimeSpan;
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        }
        // Kho doc nhat ky quan tri tro ly cong benh nhan: luon dang ky, khong phu thuoc co bat assistant.
        // Che do doc: Audit:Enabled -> SQL (ke ca khi assistant tat), nguoc lai neu assistant bat -> bo nho, con lai -> disabled.
        // Seam raw SQL dang ky rieng de smoke test co the thay bang gia lap ma van kiem thu anh xa that.
        builder.Services.AddSingleton<IPatientAssistantAuditSqlExecutor, SqlPatientAssistantAuditSqlExecutor>();
        builder.Services.AddSingleton(sp => new PatientAssistantAuditStore(
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<IPatientAssistantAuditSqlExecutor>(),
            sp.GetService<AuditReplayProof>() ?? new AuditReplayProof(sp.GetRequiredService<IDataProtectionProvider>()),
            sp.GetService<IPatientAssistantAuditSink>(),
            sp.GetService<ILogger<PatientAssistantAuditStore>>()));
        if (clinicalEnabled)
        {
            bool phase2 = builder.Configuration.GetValue<bool>("Clinical:Phase2:Enabled");
            if (scopedEnabled && !phase2)
                throw new InvalidOperationException("ScopedAuthority requires Clinical:Phase2:Enabled when Clinical is enabled.");
            builder.Services.AddSingleton(sp => new AssignmentAuthority(builder.Configuration,
                sp.GetRequiredService<IUserRepository>(), sp.GetRequiredService<TimeProvider>(), phase2,
                sp.GetRequiredService<ScopedAuthority>()));
            builder.Services.AddSingleton<ClinicalAccess>();
            ClinicalEndpoints.Register(builder.Services, builder.Configuration);
        }
        if (clinicalEnabled && builder.Configuration.GetValue<bool>("Clinical:RunRotationWorker"))
            builder.Services.AddHostedService<ClinicalRotationWorker>();
        // Gioi han tan suat theo IP: 12 yeu cau/phut cho xac thuc, 60 yeu cau/phut cho luong thiet bi CSI-FHIR,
        // 20 yeu cau/phut cho tro ly cong benh nhan va 120 yeu cau/phut cho toan API.
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.OnRejected = async (rejection, _) =>
            {
                var ctx = rejection.HttpContext;
                if (ObservationAudit.For(ctx) is { } audit)
                    await (await audit.HandleRateLimitedAsync()).ExecuteAsync(ctx);
                else if (ctx.Request.Path.StartsWithSegments("/api/patient-assistant", StringComparison.OrdinalIgnoreCase)
                    || ctx.Request.Path.StartsWithSegments("/api/patient", StringComparison.OrdinalIgnoreCase))
                {
                    // Tuyen cong benh nhan nam ngoai ObservationAudit: tra JSON 429 co X-Request-ID, khong co noi dung nhay cam.
                    var patientRequestId = Guid.NewGuid();
                    ctx.Response.Headers["X-Request-ID"] = patientRequestId.ToString("D");
                    ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    await ctx.Response.WriteAsJsonAsync(new PatientAssistantApiResponse(
                        false,
                        "Bạn đã gửi quá nhiều yêu cầu. Vui lòng thử lại sau ít phút.",
                        patientRequestId,
                        null,
                        PatientAssistantVerdicts.NotEvaluated,
                        PatientAssistantPromptTopics.Unclassified,
                        null,
                        null,
                        false));
                }
            };
            o.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            o.AddPolicy("device-csi", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            if (assistantEnabled)
                o.AddPolicy("patient-assistant", context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                    { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
        });
        // In-process test composition only; the production entry point supplies no callback.
        // Callback nay chi dung trong bai kiem thu tu dong, ban chay that khong truyen vao.
        configureTestServices?.Invoke(builder.Services);
        var app = builder.Build();
        // Use socket addresses, not proxy-supplied client addresses. Cloudflare
        // reaches the loopback listener and must never enter the admin surface.
        // Chan duong /admin va /api/admin neu khong di qua IP Tailscale rieng; tra 404 de an duong quan tri.
        app.Use(async (ctx, next) =>
        {
            if ((ctx.Request.Path.StartsWithSegments("/api/admin", StringComparison.OrdinalIgnoreCase)
                 || ctx.Request.Path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase))
                && !AdminNetworkBoundary.Allows(ctx.Connection.LocalIpAddress,
                    ctx.Connection.RemoteIpAddress, builder.Configuration["HOSPITAL_ADMIN_TAILSCALE_IP"]))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                ctx.Response.Headers.CacheControl = "no-store";
                return;
            }
            await next();
        });
        app.UseForwardedHeaders();
        // Gan header chong cache/sniffing va bat loi chung de khong lo chuoi ket noi hay mat khau.
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            try { await next(); }
            catch (BadHttpRequestException ex) when (!ctx.Response.HasStarted)
            { ctx.Response.StatusCode = ex.StatusCode; await ctx.Response.WriteAsJsonAsync(new ApiResult(false, "Dữ liệu gửi lên không hợp lệ.")); }
            catch (Exception ex) when (!ctx.Response.HasStarted)
            {
                // Log exception type only; never connection strings, credentials, or request bodies.
                // Chi ghi ten loai ngoai le; khong ghi chuoi ket noi hay noi dung yeu cau.
                app.Logger.LogError("API failure: {ExceptionType}", ex.GetType().Name);
                ctx.Response.StatusCode = 503;
                await ctx.Response.WriteAsJsonAsync(new ApiResult(false, HospitalApiMessage));
            }
        });
        if (auditEnabled) app.Use(ObservationAudit.Invoke);
        app.UseRateLimiter();
        // Ban ghi CSI co the can nhieu ky tu JSON hon so byte du lieu ben trong (64 KiB cho /api/csi/records, 256 KiB cho /api/FhirObservation/receive-csi).
        app.Use(async (ctx, next) =>
        {
            if (clinicalEnabled && HttpMethods.IsPost(ctx.Request.Method) &&
                ctx.Request.Path.StartsWithSegments("/api/clinical/imaging-import-patients", StringComparison.OrdinalIgnoreCase))
            {
                var size = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
                if (size is { IsReadOnly: false }) size.MaxRequestBodySize = Hospital.Imaging.DicomFixture.MaxBytes;
            }
            else if (ctx.Request.Path.Equals("/api/csi/records", StringComparison.OrdinalIgnoreCase))
            {
                var size = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
                if (size is { IsReadOnly: false }) size.MaxRequestBodySize = 65536;
            }
            else if (ctx.Request.Path.Equals("/api/FhirObservation/receive-csi", StringComparison.OrdinalIgnoreCase)
                || ctx.Request.Path.Equals("/api/fhir/observations", StringComparison.OrdinalIgnoreCase)
                || clinicalEnabled && HttpMethods.IsPost(ctx.Request.Method) &&
                   (ctx.Request.Path.Equals("/api/clinical/observations", StringComparison.OrdinalIgnoreCase) ||
                    ctx.Request.Path.StartsWithSegments("/api/clinical/records", out var remainder) &&
                    (remainder.Value ?? "").EndsWith("/versions", StringComparison.OrdinalIgnoreCase)))
            {
                var size = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
                if (size is { IsReadOnly: false }) size.MaxRequestBodySize = 256 * 1024;
            }
            await next();
        });

        // Cac tuyen cong khai kiem tra trang thai va xac thuc dang ky/dang nhap/TOTP.
        app.MapGet("/", () => Results.Content(StatusPageHtml, "text/html; charset=utf-8"));
        var departmentCatalog = DepartmentCatalog.Public;
        app.MapGet("/api/departments", () => Results.Ok(departmentCatalog));
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        static IResult Reply((ApiResult Result, int Status) r) => Results.Json(r.Result, statusCode: r.Status);
        app.MapPost("/api/auth/register", async (Registration input, AuthenticatorService auth) => Reply(await auth.Register(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/login", async (LoginRequest input, AuthenticatorService auth) => Reply(await auth.Login(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/forgot-password", async (RecoveryRequest input, AuthenticatorService auth) => Reply(await auth.Recovery(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/authenticator/setup", async (AuthenticatorSetupRequest input, AuthenticatorService auth) => Reply(await auth.Setup(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/otp/send", () => Results.Json(new ApiResult(false,"Email OTP đã được thay bằng ứng dụng xác thực. Hãy cập nhật ứng dụng."),statusCode:410)).RequireRateLimiting("auth");
        app.MapPost("/api/auth/otp/verify", async (OtpRequest input, AuthenticatorService auth) => Reply(await auth.Verify(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/otp/resend", () => Results.Json(new ApiResult(false,"Mở ứng dụng xác thực để lấy mã mới."),statusCode:410)).RequireRateLimiting("auth");
        app.MapPost("/api/auth/reset-password", async (PasswordResetRequest input, AuthenticatorService auth) => Reply(await auth.Reset(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/logout", (HttpContext ctx, SessionStore store) =>
        { store.Revoke(Token(ctx)); return Results.Ok(new ApiResult(true, "Đã đăng xuất.")); });

        // Nhom /api yeu cau JWT con hieu luc, tai khoan chua bi khoa va khop phien ban thong tin moi nhat.
        var authenticated = app.MapGroup("/api");
        authenticated.AddEndpointFilter(async (context, next) =>
        {
            var ctx = context.HttpContext;
            var user = await FindCurrentUserAsync(ctx);
            if (user is null)
                return ObservationAudit.For(ctx) is { } audit
                    ? await audit.StopAsync("authentication_failed", 401)
                    : InvalidSession();
            ctx.Items["AuthenticatedUser"] = user;
            if (scopedEnabled && !ctx.GetEndpoint()!.Metadata.Contains(ScopedAuthority.LockAtRelease) &&
                (ctx.Request.Path.StartsWithSegments("/api/admin", StringComparison.OrdinalIgnoreCase) ||
                ctx.Request.Path.StartsWithSegments("/api/clinical", StringComparison.OrdinalIgnoreCase) ||
                ctx.Request.Path.StartsWithSegments("/api/imaging", StringComparison.OrdinalIgnoreCase) ||
                ctx.Request.Path.StartsWithSegments("/api/csi", StringComparison.OrdinalIgnoreCase) ||
                ctx.Request.Path.StartsWithSegments("/api/fhir", StringComparison.OrdinalIgnoreCase) ||
                ctx.Request.Path.StartsWithSegments("/api/handoff", StringComparison.OrdinalIgnoreCase)))
            {
                var authority = ctx.RequestServices.GetRequiredService<ScopedAuthority>();
                return await authority.SerializeAsync(async () =>
                {
                    var current = await FindCurrentUserAsync(ctx);
                    if (current is null)
                        return ObservationAudit.For(ctx) is { } audit
                            ? await audit.StopAsync("authentication_failed", 401)
                            : InvalidSession();
                    ctx.Items["AuthenticatedUser"] = current;
                    return await next(context);
                }, ctx.RequestAborted);
            }
            return await next(context);
        });
        authenticated.MapGet("/me", async (HttpContext ctx, IWorkflowStore workflow, CancellationToken ct) =>
        {
            var user = Current(ctx);
            if (!scopedEnabled)
                return Results.Ok(new ApiResult(true, "", User: UserProfile.From(user)));
            var transition = await workflow.ReadAsync<TransitionLedger>(TransitionEndpoints.StateKey, ct);
            var pending = transition?.PendingAccounts.GetValueOrDefault(user.StaffId);
            return Results.Ok(new
            {
                success = true,
                message = "",
                user = UserProfile.From(user),
                transitionStatus = pending is not null ? "PendingVerification" : "Verified",
                pendingReasons = pending?.Reasons ?? []
            });
        });
        // Nhom /api/admin kiem tra them quyen IsAdmin tren ban ghi tai khoan moi doc tu DB.
        var admin = authenticated.MapGroup("/admin");
        if (scopedEnabled)
        {
            ScopedAuthorityEndpoints.Map(admin);
            if (minClientVersion is not null)
            {
                admin.AddEndpointFilter(async (context, next) =>
                {
                    if (IsLegacyUnsupportedAdminRequest(context.HttpContext.Request))
                    {
                        bool okVersion = context.HttpContext.Request.Headers.TryGetValue("X-Hospital-Client-Version", out var values) &&
                            values.Count == 1 &&
                            Version.TryParse(values[0]?.Split(['-', '+'], 2)[0], out var clientVersion) &&
                            clientVersion >= minClientVersion;
                        if (!okVersion)
                        {
                            return Results.Json(new
                            {
                                success = false,
                                message = "Phiên bản ứng dụng đã cũ và không còn hỗ trợ quy trình quản trị cũ; vui lòng nâng cấp client.",
                                minimumClientVersion = minClientVersion.ToString()
                            }, statusCode: StatusCodes.Status426UpgradeRequired);
                        }
                    }
                    return await next(context);
                });
            }
        }
        else
            admin.AddEndpointFilter(async (context, next) => Current(context.HttpContext).IsAdmin
                ? await next(context) : Results.Json(new ApiResult(false, "Tài khoản này không có quyền quản trị."), statusCode: 403));
        admin.MapGet("/account-access", async (HttpContext ctx, ScopedAuthority authority) =>
            Results.Ok(new AccountAccess(scopedEnabled, scopedEnabled
                ? await authority.ManagementAppointmentsAsync(Current(ctx), await authority.ReadAsync(ctx.RequestAborted),
                    includeAssistantAudit: ctx.Request.Query["includeAssistantAudit"] == "true") : [])));
        admin.MapGet("/users", (HttpContext ctx, IUserRepository users) =>
            ScopedAuthorityEndpoints.ListAccounts(ctx, users, scopedEnabled));
        admin.MapGet("/users/activity", (HttpContext ctx, IOperationsRepository repository, ScopedAuthority authority, long? id) =>
            ScopedAuthorityEndpoints.ListAccountActivity(ctx, repository, authority, scopedEnabled, id));
        admin.MapDelete("/users/{staffId}", async (string staffId, HttpContext ctx, IOperationsRepository repo) =>
        {
            if (!scopedEnabled) return Results.Json(new ApiResult(false, "Xóa tài khoản yêu cầu bật quản trị theo phạm vi."), statusCode: 403);
            if (!Validation.IsStaffId(staffId)) return Results.BadRequest();
            return await ScopedAuthorityEndpoints.AccountAsync(staffId, "delete", ctx, repo);
        });
        admin.MapGet("/pending", async (HttpContext ctx, AdminService service) =>
        {
            if (scopedEnabled) return Results.StatusCode(403);
            var r = await service.LoadPendingAsync(Current(ctx));
            return Results.Json(new PendingResponse(r.Error is null, SafeMessage(r.Error ?? ""), r.Users?.Select(UserProfile.From).ToArray()),
                statusCode: r.Error is null ? 200 : 503);
        });
        admin.MapPost("/users/{id:int}/decision", async (int id, DecisionRequest request, HttpContext ctx, AdminService service) =>
        {
            if (scopedEnabled) return Results.StatusCode(403);
            var r = await service.DecideAsync(Current(ctx), id, request.Decision ?? "", request.ApprovedRole);
            return Results.Json(new ApiResult(r.Success, SafeMessage(r.Message)), statusCode: r.Success ? 200 : 400);
        });
        OperationsEndpoints.Map(app, authenticated, admin, scopedEnabled);
        HandoffEndpoints.Map(authenticated);
        // Nhat ky quan tri tro ly cong benh nhan nam trong nhom /api/admin da xac thuc san
        // (ke thua Tailscale, lock pham vi, admin cu va 401 token benh nhan).
        MailRecovery.Map(app, admin, assistantEnabled);
        PatientAssistantEndpoints.MapAdmin(admin, scopedEnabled);
        if (clinicalEnabled)
        {
            ClinicalEndpoints.Map(authenticated);
            ClinicalGrantEndpoints.Map(admin);
        }
        // Cac tuyen cong benh nhan map TRUC TIEP tren app, NGOAI nhom /api da xac thuc cua nhan vien.
        if (assistantEnabled) PatientAssistantEndpoints.Map(app);
        return app;
    }

    private const string HospitalApiMessage = "Máy chủ không thể hoàn tất thao tác. Vui lòng thử lại.";
    private const string StatusPageHtml = """
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <meta name="color-scheme" content="light">
          <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'">
          <title>Hospital API status</title>
          <style>
            :root { color-scheme: light; font-family: system-ui, sans-serif; color: #17324d; background: #edf5f8; }
            * { box-sizing: border-box; }
            body { margin: 0; min-height: 100vh; display: grid; place-items: center; padding: 1.5rem; }
            main { width: min(100%, 42rem); padding: clamp(1.75rem, 5vw, 3.5rem); background: #fff; border: 1px solid #d5e3e8; border-radius: 1.5rem; box-shadow: 0 1rem 3rem #17324d18; }
            .eyebrow { margin: 0 0 .75rem; color: #26726b; font-size: .8rem; font-weight: 700; letter-spacing: .12em; text-transform: uppercase; }
            h1 { margin: 0; color: #102a43; font-size: clamp(2rem, 7vw, 3.25rem); line-height: 1.05; }
            .summary { margin: 1rem 0 2rem; max-width: 34rem; color: #52697a; font-size: 1.08rem; line-height: 1.6; }
            .status { display: flex; align-items: center; gap: .75rem; margin: 0; padding: 1rem 1.1rem; border-radius: .9rem; background: #e8f7ef; color: #14633f; font-weight: 700; }
            .status::before { content: ""; width: .75rem; height: .75rem; flex: 0 0 auto; border-radius: 50%; background: #20a464; }
            .status[data-state="checking"] { background: #eef4f7; color: #52697a; }
            .status[data-state="checking"]::before { background: #8aa0ad; }
            .status[data-state="unavailable"] { background: #fff1ed; color: #9a3e2d; }
            .status[data-state="unavailable"]::before { background: #d65b43; }
            footer { margin-top: 2rem; color: #6a7f8e; font-size: .9rem; line-height: 1.5; }
          </style>
        </head>
        <body>
          <main>
            <p class="eyebrow">Public service status</p>
            <h1>Hospital API</h1>
            <p class="summary">A simple status view for the hospital application. This page reports whether the public API is reachable; it does not display application or database details.</p>
            <p id="status" class="status" data-state="checking" role="status" aria-live="polite">Checking availability…</p>
            <footer>For application access, use the hospital desktop application.</footer>
          </main>
          <script>
            fetch("/health", { headers: { "Accept": "application/json" } })
              .then(response => { if (!response.ok) throw new Error("unavailable"); return response.json(); })
              .then(data => {
                const status = document.getElementById("status");
                const available = data.status === "ok";
                status.dataset.state = available ? "available" : "unavailable";
                status.textContent = available ? "API is available" : "API is not available";
              })
              .catch(() => {
                const status = document.getElementById("status");
                status.dataset.state = "unavailable";
                status.textContent = "API availability could not be confirmed";
              });
          </script>
        </body>
        </html>
        """;
    private static string SafeMessage(string message) => message == AuthService.ConnectionError || message == AuthService.ConfigurationError
        ? HospitalApiMessage : message;
    private static bool IsServerFailure(string message) => message == AuthService.ConnectionError || message == AuthService.ConfigurationError
        || message.StartsWith("Cơ sở dữ liệu") || message.StartsWith("Không thể hoàn tất");
    internal static IResult InvalidSession() => Results.Json(new ApiResult(false, "Vui lòng đăng nhập lại."), statusCode: 401);

    /// <summary>Đối chiếu phiên, trạng thái tài khoản và phiên bản thông tin xác thực hiện tại.</summary>
    /// <param name="ctx">Yêu cầu chứa bearer token do bộ lọc xác thực tiếp nhận.</param>
    internal static async Task<User?> FindCurrentUserAsync(HttpContext ctx)
    {
        var sessionStore = ctx.RequestServices.GetRequiredService<SessionStore>();
        string? bearer = Token(ctx);
        var session = sessionStore.Find(bearer);
        if (session is null) return null;
        var user = await ctx.RequestServices.GetRequiredService<IUserRepository>().FindAsync(session.StaffId);
        var authenticator = user is null ? null : await ctx.RequestServices.GetRequiredService<IAuthenticatorRepository>().Get(user.UserId);
        if (user is null || user.ApprovalStatus is "SUSPENDED" or "REJECTED" || authenticator is null)
            return null;

        string currentVersion = AuthenticatorService.SessionVersion(user, authenticator);
        if (session.CredentialVersion != currentVersion)
        {
            // Cho phep phien dang cho duyet (PENDING) tu dong nang cap 1 lan duy nhat khi admin duyet thanh APPROVED.
            // Cac thao tac thu hoi phien, doi mat khau, khoa tai khoan hay doi phong van lam lech version va bi tu choi 401.
            bool approvedTransition = session.PendingApproval
                && user.ApprovalStatus == "APPROVED"
                && user.TokenVersion > 1
                && session.CredentialVersion == AuthenticatorService.SessionVersion(
                    user with { TokenVersion = user.TokenVersion - 1 }, authenticator);
            if (!approvedTransition)
                return null;
            sessionStore.MarkApproved(bearer!, currentVersion);
        }

        // Phiên có thể bị thu hồi trong lúc đọc tài khoản hoặc thông tin MFA.
        return sessionStore.Find(bearer)?.CredentialVersion == currentVersion ? user : null;
    }

    private static User Current(HttpContext ctx) => (User)ctx.Items["AuthenticatedUser"]!;
    private static bool IsLegacyUnsupportedAdminRequest(HttpRequest request)
    {
        var segments = (request.Path.Value ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 3 &&
            segments[0].Equals("api", StringComparison.OrdinalIgnoreCase) &&
            segments[1].Equals("admin", StringComparison.OrdinalIgnoreCase) &&
            segments[2].Equals("pending", StringComparison.OrdinalIgnoreCase) &&
            HttpMethods.IsGet(request.Method))
            return true;
        if (segments.Length == 5 &&
            segments[0].Equals("api", StringComparison.OrdinalIgnoreCase) &&
            segments[1].Equals("admin", StringComparison.OrdinalIgnoreCase) &&
            segments[2].Equals("users", StringComparison.OrdinalIgnoreCase) &&
            ((segments[4].Equals("decision", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsPost(request.Method)) ||
             (segments[4].Equals("room", StringComparison.OrdinalIgnoreCase) && (HttpMethods.IsPut(request.Method) || HttpMethods.IsDelete(request.Method)))))
            return true;
        if (segments.Length == 7 &&
            segments[0].Equals("api", StringComparison.OrdinalIgnoreCase) &&
            segments[1].Equals("admin", StringComparison.OrdinalIgnoreCase) &&
            segments[2].Equals("clinical", StringComparison.OrdinalIgnoreCase) &&
            segments[3].Equals("patients", StringComparison.OrdinalIgnoreCase) &&
            segments[5].Equals("grants", StringComparison.OrdinalIgnoreCase) &&
            HttpMethods.IsPut(request.Method))
            return true;
        return false;
    }
    private static string? Token(HttpContext ctx)
    {
        var value = ctx.Request.Headers.Authorization.ToString();
        return value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? value[7..].Trim() : null;
    }
}
