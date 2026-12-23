using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;
using System.Security.Cryptography;

namespace HospitalApi;

internal static class MailRecovery
{
    internal const string Patient = "patient-mail", Staff = "staff-mail";
    private static ApiResult Invalid() => new(false, "Mã không hợp lệ, đã dùng hoặc hết hạn.");

    internal static ApiResult Send(OtpPayload? payload, RecoveryMailbox mail, OtpStore store)
    {
        if (!mail.Ready) return new(false, "Máy chủ chưa cấu hình email khôi phục.");
        var issue = payload is null ? null : store.Issue(payload, payload.StaffId);
        if (issue != null && !mail.Enqueue(issue)) { store.Cancel(issue.Id); issue = null; }
        return new(true, "Nếu tài khoản hợp lệ, mã sẽ đến email đã đăng ký. Mã có hiệu lực 5 phút.",
            ChallengeId: issue?.Id ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }

    internal static void Map(WebApplication app, RouteGroupBuilder admin, bool patients)
    {
        var staff = app.MapGroup("/api/auth/recovery").RequireRateLimiting("auth");
        staff.MapPost("/authenticator", async (RecoveryRequest body, AuthenticatorService service) =>
        {
            var (result, status) = await service.SelfReset(body);
            return Results.Json(result, statusCode: status);
        });
        staff.MapPost("/send", async (RecoveryRequest body, StaffReviews reviews, RecoveryMailbox mail, OtpStore store) =>
        {
            string id = body.Identifier?.Trim() ?? "";
            OtpPayload? payload = null;
            if ((Validation.IsStaffId(id) || Validation.IsEmail(id)) &&
                await reviews.Eligible(id) is { } match && Validation.IsEmail(match.User.Email))
                payload = new(Staff, match.User.Email, match.User.StaffId,
                    AuthenticatorService.SessionVersion(match.User, match.Factor));
            return Send(payload, mail, store);
        });
        staff.MapPost("/verify", async (OtpRequest input, OtpStore store, StaffReviews reviews) =>
        {
            var payload = store.Consume(input.ChallengeId, input.Code ?? "", Staff);
            if (payload == null || await reviews.Eligible(payload.StaffId, payload.CredentialVersion) is not { } match ||
                reviews.Submit(match.User, payload.CredentialVersion) is not Guid id) return Invalid();
            return new ApiResult(true, "Email đã xác minh. Hãy chờ quản trị viên duyệt trong 5 phút.",
                DeliveryTicket:store.CreateRecoveryGrant(payload with { ReviewId = id }));
        });
        staff.MapPost("/claim", async (ResendRequest input, OtpStore store, StaffReviews reviews,
            AuthenticatorChallenges challenges, CancellationToken ct) =>
        {
            if (store.RecoveryGrant(input.ChallengeId) is not { Purpose: Staff } payload) return Invalid();
            var result = await reviews.Claim(payload, challenges, ct);
            if (result.Success) store.RecoveryGrant(input.ChallengeId, true);
            return result;
        });
        admin.MapGet("/users/recovery", (HttpContext ctx, StaffReviews reviews) => reviews.Dashboard(ctx, null, false));
        admin.MapPost("/users/recovery/{id:guid}", (Guid id, ResetDecision input, HttpContext ctx, StaffReviews reviews) =>
            reviews.Dashboard(ctx, id, input.Approve));

        if (!patients) return;
        var portal = app.MapGroup("/api/patient/auth/recovery").RequireRateLimiting("auth");
        portal.MapPost("/send", (RecoveryRequest body, PatientPasswords passwords, IPatientPortalStore portalStore,
            RecoveryMailbox mail, OtpStore store) =>
        {
            var id = passwords.Find(body.Identifier?.Trim() ?? "");
            OtpPayload? payload = null;
            if (id != null && portalStore.GetProfile(id) is { Active: true } profile)
                payload = new(Patient, passwords.Address(id), profile.PatientId, passwords.Version(profile.PatientId));
            return Send(payload, mail, store);
        });
        portal.MapPost("/verify", (OtpRequest input, OtpStore store) =>
        {
            var payload = store.Consume(input.ChallengeId, input.Code ?? "", Patient);
            return payload == null ? Invalid() :
                new ApiResult(true, "Đã xác minh email.", RecoveryToken:store.CreateRecoveryGrant(payload));
        });
        portal.MapPost("/reset", ResetPatient);
    }

    internal static ApiResult ResetPatient(PasswordResetRequest input, OtpStore store, PatientSessionStore sessions,
        IPatientPortalStore portalStore, PatientPasswords passwords)
    {
        if (store.RecoveryGrant(input.RecoveryToken) is not { Purpose: Patient } payload ||
            portalStore.GetProfile(payload.StaffId) is not { Active: true } profile ||
            passwords.Address(profile.PatientId) != payload.Email ||
            passwords.Version(profile.PatientId) != payload.CredentialVersion) return Invalid();
        string password = input.Password ?? "";
        if (password != input.Confirmation) return new(false, "Mật khẩu xác nhận không khớp.");
        if (Validation.PasswordError(password, profile.FullName, payload.Email!) is string error) return new(false, error);
        if (passwords.Matches(profile.PatientId, password, "")) return new(false, "Hãy chọn mật khẩu khác mật khẩu cũ.");
        var hash = PasswordHasher.Create(password);
        if (store.RecoveryGrant(input.RecoveryToken, true) == null ||
            !sessions.Reset(profile.PatientId, payload.CredentialVersion, hash)) return Invalid();
        return new(true, "Đã đổi mật khẩu. Đăng nhập bằng mã bệnh nhân.", LoginIdentifier: profile.PatientId);
    }
}
