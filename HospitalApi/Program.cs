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
              <title>Hospital API status</title>
              <style>
                :root { color-scheme: light; font-family: system-ui, -apple-system, "Segoe UI", sans-serif; }
                body { margin: 0; min-height: 100vh; display: grid; place-items: center; background: #eef4f8; color: #17324d; }
                main { width: min(100% - 2rem, 38rem); box-sizing: border-box; padding: 2.5rem; border: 1px solid #d5e2eb; border-radius: 1.25rem; background: #fff; box-shadow: 0 1rem 2.5rem #17324d18; }
                .status { display: inline-flex; align-items: center; gap: .5rem; color: #146c43; font-weight: 700; letter-spacing: .04em; text-transform: uppercase; }
                .status::before { content: ""; width: .65rem; height: .65rem; border-radius: 50%; background: #2fb36f; box-shadow: 0 0 0 .25rem #2fb36f22; }
                h1 { margin: 1rem 0 .75rem; font-size: clamp(2rem, 7vw, 3rem); line-height: 1.05; }
                p { margin: 0; color: #526b7d; line-height: 1.6; }
                a { display: inline-block; margin-top: 1.5rem; padding: .7rem 1rem; border-radius: .6rem; background: #1769aa; color: #fff; font-weight: 650; text-decoration: none; }
                a:hover, a:focus-visible { background: #0e4f83; }
              </style>
            </head>
            <body>
              <main>
                <div class="status">Online</div>
                <h1>Hospital API is ready.</h1>
                <p>This service is available for the Windows hospital application. Use the health check below to verify basic connectivity.</p>
                <a href="/health">View health check</a>
              </main>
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
