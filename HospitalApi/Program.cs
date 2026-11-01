using System.Net;
using System.Threading.RateLimiting;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace HospitalApi;

public static class Program
{
    public static async Task Main(string[] args)
    {
        if (args.Contains("--check-otp-config"))
        {
            await using var app = ApiHost.Build([]);
            bool smtp = app.Services.GetRequiredService<IOtpEmailSender>().IsConfigured;
            bool migration = await ((UserRepository)app.Services.GetRequiredService<IUserRepository>()).CanResetPasswordAsync();
            Console.WriteLine($"SMTP configured: {smtp}; password-reset procedure accessible: {migration}");
            Environment.ExitCode = smtp && migration ? 0 : 1;
            return;
        }
        await ApiHost.Build(args).RunAsync();
    }
}

public static class ApiHost
{
    public static WebApplication Build(string[] args, IUserRepository? testRepository = null, TimeProvider? clock = null, IOtpEmailSender? testEmailSender = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16384);
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1; // Trust only the loopback tunnel proxy (the framework default).
        });
        builder.Services.AddSingleton<IUserRepository>(testRepository ?? new UserRepository(
            () => builder.Configuration["HOSPITAL_DB_CONNECTION"] ?? ""));
        builder.Services.AddSingleton(new SessionStore(clock ?? TimeProvider.System));
        builder.Services.AddSingleton(clock ?? TimeProvider.System);
        builder.Services.AddSingleton(new OtpStore(clock ?? TimeProvider.System));
        builder.Services.AddSingleton<IOtpEmailSender>(testEmailSender ?? new SmtpOtpEmailSender(builder.Configuration));
        builder.Services.AddSingleton<OtpMailQueue>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<OtpMailQueue>());
        builder.Services.AddScoped<OtpAuthService>();
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<AdminService>();
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
        });
        var app = builder.Build();
        app.UseForwardedHeaders();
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
                app.Logger.LogError("API failure: {ExceptionType}", ex.GetType().Name);
                ctx.Response.StatusCode = 503;
                await ctx.Response.WriteAsJsonAsync(new ApiResult(false, HospitalApiMessage));
            }
        });
        app.UseRateLimiter();

        app.MapGet("/", () => Results.Content("""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="description" content="Public status page for the Hospital API prototype.">
              <title>Hospital API · Status</title>
              <style>
                :root { color-scheme: light; font-family: Inter, ui-sans-serif, system-ui, -apple-system, "Segoe UI", sans-serif; background: #071b2c; color: #17324d; }
                * { box-sizing: border-box; }
                body { margin: 0; min-height: 100vh; display: grid; place-items: center; padding: 1.25rem; background: radial-gradient(circle at 12% 8%, #3c94b6 0, transparent 30%), radial-gradient(circle at 90% 92%, #227d78 0, transparent 30%), linear-gradient(135deg, #071b2c, #103f58 58%, #176b71); }
                main { width: min(100%, 44rem); overflow: hidden; border: 1px solid #ffffff42; border-radius: 1.6rem; background: #f8fbfc; box-shadow: 0 2rem 5rem #020d1838; }
                .hero { position: relative; padding: clamp(2rem, 7vw, 4.25rem); background: linear-gradient(145deg, #ffffff 0%, #eff8f8 100%); }
                .hero::after { position: absolute; right: -5rem; bottom: -7rem; width: 15rem; height: 15rem; border: 1px solid #0c748018; border-radius: 50%; box-shadow: 0 0 0 1.5rem #0c74800b, 0 0 0 3rem #0c748006; content: ""; pointer-events: none; }
                .brand { display: flex; align-items: center; gap: .8rem; color: #356275; font-size: .8rem; font-weight: 800; letter-spacing: .13em; text-transform: uppercase; }
                .mark { display: grid; width: 2.7rem; height: 2.7rem; place-items: center; border-radius: .85rem; background: linear-gradient(145deg, #0d8290, #096473); color: #fff; box-shadow: 0 .65rem 1.2rem #0c748033; }
                .mark svg { width: 1.35rem; height: 1.35rem; }
                .status { display: inline-flex; align-items: center; gap: .55rem; margin-top: 2.75rem; padding: .45rem .7rem; border: 1px solid #2fb36f38; border-radius: 999px; background: #eaf8f0; color: #146c43; font-size: .76rem; font-weight: 800; letter-spacing: .09em; text-transform: uppercase; }
                .status::before { content: ""; width: .65rem; height: .65rem; border-radius: 50%; background: #2fb36f; box-shadow: 0 0 0 .25rem #2fb36f22; }
                h1 { position: relative; z-index: 1; max-width: 18ch; margin: 1rem 0 1.1rem; color: #102e43; font-size: clamp(2.35rem, 8vw, 4.2rem); line-height: .96; letter-spacing: -.055em; }
                .intro { position: relative; z-index: 1; max-width: 35rem; margin: 0; color: #526b7d; font-size: 1.04rem; line-height: 1.7; }
                .actions { position: relative; z-index: 1; display: flex; flex-wrap: wrap; align-items: center; gap: 1rem; margin-top: 2.25rem; }
                button { display: inline-flex; align-items: center; gap: .55rem; padding: .9rem 1.15rem; border: 0; border-radius: .75rem; background: linear-gradient(135deg, #1769aa, #145786); color: #fff; font: inherit; font-weight: 750; cursor: pointer; box-shadow: 0 .65rem 1.15rem #1769aa38; }
                button:hover { background: linear-gradient(135deg, #1d78bd, #0e4f83); }
                button:focus-visible, a:focus-visible { outline: .2rem solid #f6b73c; outline-offset: .2rem; }
                button svg, a svg { width: 1rem; height: 1rem; }
                .toast { min-height: 1.4rem; margin: 1.15rem 0 .65rem; color: #146c43; font-size: .9rem; font-weight: 750; }
                .technical-link { position: relative; z-index: 1; color: #526b7d; font-size: .85rem; font-weight: 650; text-underline-offset: .2rem; }
                .technical-link:hover { color: #1769aa; }
                .note { margin: 0; color: #5d7482; font-size: .9rem; }
                footer { display: flex; align-items: flex-start; gap: .7rem; padding: 1.25rem clamp(2rem, 7vw, 4.25rem); border-top: 1px solid #dbe8ed; color: #607986; font-size: .82rem; line-height: 1.55; }
                footer::before { flex: 0 0 auto; width: .45rem; height: .45rem; margin-top: .35rem; border-radius: 50%; background: #f0ad3d; content: ""; }
                @media (prefers-reduced-motion: no-preference) { a { transition: background .2s ease, transform .2s ease; } a:hover { transform: translateY(-2px); } }
              </style>
            </head>
            <body>
              <main>
                <section class="hero">
                  <div class="brand">
                    <span class="mark" aria-hidden="true">
                      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M12 3v18M3 12h18" />
                      </svg>
                    </span>
                    Hospital API
                  </div>
                  <div class="status">Online and responding</div>
                  <h1>A calm, clear sign that the service is here.</h1>
                  <p class="intro">The API is available for the Windows hospital application. Check the liveness endpoint whenever you need a simple connectivity signal.</p>
                  <div class="actions">
                    <button id="status-button" type="button" aria-controls="status-message">
                      Show online status
                      <svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true">
                        <path d="M8 3v10M3 8h10" />
                      </svg>
                    </button>
                    <p class="note">No sign-in is needed.</p>
                  </div>
                  <p id="status-message" class="toast" role="status" aria-live="polite"></p>
                  <a class="technical-link" href="/health">Technical health check</a>
                </section>
                <footer>This is a prototype service status page. It does not display patient information or operational diagnostics.</footer>
              </main>
              <script>
                document.getElementById("status-button").addEventListener("click", function () {
                  document.getElementById("status-message").textContent = "API is online and responding.";
                });
              </script>
            </body>
            </html>
            """, "text/html"));
        app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "hospital-api" }));
        static IResult Reply((ApiResult Result, int Status) r) => Results.Json(r.Result, statusCode: r.Status);
        app.MapPost("/api/auth/register", async (Registration input, OtpAuthService otp) => Reply(await otp.BeginRegistration(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/login", async (LoginRequest input, OtpAuthService otp) => Reply(await otp.BeginLogin(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/forgot-password", async (RecoveryRequest input, OtpAuthService otp) => Reply(await otp.BeginRecovery(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/otp/send", (OtpDeliveryRequest input, OtpAuthService otp) => Reply(otp.Send(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/otp/verify", async (OtpRequest input, OtpAuthService otp) => Reply(await otp.Verify(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/otp/resend", (ResendRequest input, OtpAuthService otp) => Reply(otp.Resend(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/reset-password", async (PasswordResetRequest input, OtpAuthService otp) => Reply(await otp.Reset(input))).RequireRateLimiting("auth");
        app.MapPost("/api/auth/logout", (HttpContext ctx, SessionStore store) =>
        { store.Revoke(Token(ctx)); return Results.Ok(new ApiResult(true, "Đã đăng xuất.")); });

        var authenticated = app.MapGroup("/api");
        authenticated.AddEndpointFilter(async (context, next) =>
        {
            var ctx = context.HttpContext;
            var session = ctx.RequestServices.GetRequiredService<SessionStore>().Find(Token(ctx));
            if (session is null) return Results.Json(new ApiResult(false, "Vui lòng đăng nhập lại."), statusCode: 401);
            var user = await ctx.RequestServices.GetRequiredService<IUserRepository>().FindAsync(session.StaffId);
            if (user is null || session.CredentialVersion != OtpStore.CredentialVersion(user)) return Results.Json(new ApiResult(false, "Vui lòng đăng nhập lại."), statusCode: 401);
            ctx.Items["AuthenticatedUser"] = user;
            return await next(context);
        });
        authenticated.MapGet("/me", (HttpContext ctx) => Results.Ok(new ApiResult(true, "", User: UserProfile.From(Current(ctx)))));
        var admin = authenticated.MapGroup("/admin");
        admin.AddEndpointFilter(async (context, next) => Current(context.HttpContext).IsAdmin
            ? await next(context) : Results.Json(new ApiResult(false, "Tài khoản này không có quyền quản trị."), statusCode: 403));
        admin.MapGet("/pending", async (HttpContext ctx, AdminService service) =>
        {
            var r = await service.LoadPendingAsync(Current(ctx));
            return Results.Json(new PendingResponse(r.Error is null, SafeMessage(r.Error ?? ""), r.Users?.Select(UserProfile.From).ToArray()),
                statusCode: r.Error is null ? 200 : 503);
        });
        admin.MapPost("/users/{id:int}/decision", async (int id, DecisionRequest request, HttpContext ctx, AdminService service) =>
        {
            var r = await service.DecideAsync(Current(ctx), id, request.Decision ?? "", request.ApprovedRole);
            return Results.Json(new ApiResult(r.Success, SafeMessage(r.Message)), statusCode: r.Success ? 200 : 400);
        });
        return app;
    }

    private const string HospitalApiMessage = "Máy chủ không thể hoàn tất thao tác. Vui lòng thử lại.";
    private static string SafeMessage(string message) => message == AuthService.ConnectionError || message.Contains("Start-App.ps1")
        ? HospitalApiMessage : message;
    private static bool IsServerFailure(string message) => message == AuthService.ConnectionError || message.Contains("Start-App.ps1")
        || message.StartsWith("Cơ sở dữ liệu") || message.StartsWith("Không thể hoàn tất");
    private static User Current(HttpContext ctx) => (User)ctx.Items["AuthenticatedUser"]!;
    private static string? Token(HttpContext ctx)
    {
        var value = ctx.Request.Headers.Authorization.ToString();
        return value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? value[7..].Trim() : null;
    }
}
