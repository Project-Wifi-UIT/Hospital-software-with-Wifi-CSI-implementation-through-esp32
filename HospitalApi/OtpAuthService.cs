using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;

namespace HospitalApi;

public sealed class OtpAuthService(IUserRepository repository, AuthService auth, OtpStore store,
    SessionStore sessions, IOtpEmailSender sender, OtpMailQueue mail, TimeProvider clock)
{
    public async Task<(ApiResult Result, int Status)> BeginRegistration(Registration r)
    {
        r = r with { StaffId = r.StaffId ?? "", FullName = r.FullName ?? "", Email = r.Email ?? "", Phone = r.Phone ?? "",
            Password = r.Password ?? "", Confirmation = r.Confirmation ?? "" };
        var errors = Validation.Register(r);
        if (errors.Count > 0) return (new(false, "Vui lòng kiểm tra thông tin đăng ký.", errors), 400);
        if (!sender.IsConfigured) return Unconfigured();
        r = r with { StaffId = r.StaffId.Trim(), FullName = Validation.NormalizeName(r.FullName), Email = r.Email.Trim().ToLowerInvariant(), Phone = r.Phone.Trim() };
        if (await repository.ExistsAsync(r.StaffId, r.Email)) return (new(false, "Mã nhân viên hoặc email đã được sử dụng."), 400);
        var hash = await Task.Run(() => PasswordHasher.Create(r.Password));
        var payload = new OtpPayload("registration", r.Email, r.StaffId, "", r with { Password = "", Confirmation = "" }, hash.Salt, hash.Hash);
        return Delivery(payload);
    }

    public async Task<(ApiResult Result, int Status)> BeginLogin(LoginRequest request)
    {
        var result = await auth.VerifyCredentialsAsync(request.Identifier ?? "", request.Password ?? "");
        if (!result.Success) return (new(false, result.Message == AuthService.InvalidCredentials || result.Errors is not null ? result.Message : "Máy chủ không thể xác thực tài khoản.", result.Errors),
            result.Errors is not null ? 400 : result.Message == AuthService.InvalidCredentials ? 401 : 503);
        if (!sender.IsConfigured) return Unconfigured();
        var user = result.User!;
        return Delivery(new("login", user.Email.ToLowerInvariant(), user.StaffId, OtpStore.CredentialVersion(user)));
    }

    public async Task<(ApiResult Result, int Status)> BeginRecovery(RecoveryRequest request)
    {
        if (!sender.IsConfigured) return Unconfigured();
        string identifier = (request.Identifier ?? "").Trim();
        if (!Validation.IsStaffId(identifier) && !Validation.IsEmail(identifier)) return (new(false, "Nhập mã nhân viên hoặc email hợp lệ."), 400);
        var user = await repository.FindAsync(identifier);
        return Delivery(new("recovery", user?.Email.ToLowerInvariant(), user?.StaffId ?? "", user is null ? "" : OtpStore.CredentialVersion(user)));
    }

    private (ApiResult, int) Delivery(OtpPayload payload) => (new(true,
        "Nhập email đã đăng ký để nhận mã OTP.", ExpiresAt: clock.GetUtcNow().AddMinutes(5), OtpPurpose: payload.Purpose,
        DeliveryTicket: store.CreateDeliveryTicket(payload)), 200);

    public (ApiResult Result, int Status) Send(OtpDeliveryRequest request)
    {
        if (!sender.IsConfigured) return Unconfigured();
        var payload = store.DeliveryTicket(request.DeliveryTicket);
        if (payload is null) return InvalidOtp();
        string email = (request.Email ?? "").Trim().ToLowerInvariant();
        if (!Validation.IsEmail(email)) return (new(false, "Nhập email nhận OTP thuộc tên miền được phép."), 400);
        if (payload.Email != email)
        {
            if (payload.Purpose != "recovery") return (new(false, "Email phải trùng với email đã đăng ký của tài khoản."), 400);
            // Recovery must not confirm account/email existence, even at this step.
            payload = payload with { Email = null, StaffId = "", CredentialVersion = "" };
        }
        var issue = store.Issue(payload, email);
        if (issue is null) return (new(false, "Vui lòng chờ 60 giây. Mỗi địa chỉ nhận tối đa 5 mã mỗi giờ cho một thao tác."), 429);
        if (store.DeliveryTicket(request.DeliveryTicket, consume: true) is null) { store.Cancel(issue.Id); return InvalidOtp(); }
        if (!mail.Enqueue(issue)) { store.Cancel(issue.Id); return (new(false, "Dịch vụ gửi email đang bận."), 503); }
        return Challenge(issue);
    }

    public (ApiResult Result, int Status) Resend(ResendRequest request)
    {
        if (!sender.IsConfigured) return Unconfigured();
        var payload = store.Peek(request.ChallengeId);
        if (payload is null) return InvalidOtp();
        var issue = store.Issue(payload, payload.Email ?? request.ChallengeId!, request.ChallengeId);
        if (issue is null) return (new(false, "Vui lòng chờ 60 giây trước khi gửi lại mã."), 429);
        if (!mail.Enqueue(issue)) { store.Cancel(issue.Id); return (new(false, "Dịch vụ gửi email đang bận."), 503); }
        return Challenge(issue);
    }

    public async Task<(ApiResult Result, int Status)> Verify(OtpRequest request)
    {
        var payload = store.Consume(request.ChallengeId, request.Code ?? "", request.Purpose ?? "");
        if (payload is null) return InvalidOtp();
        if (payload.Purpose == "registration")
        {
            try { await repository.AddAsync(payload.Registration!, payload.Salt!, payload.Hash!); }
            catch (DuplicateUserException) { return (new(false, "Mã nhân viên hoặc email đã được sử dụng."), 400); }
            return (new(true, "Email đã xác thực. Tài khoản đang chờ admin duyệt vai trò."), 201);
        }
        var user = await repository.FindAsync(payload.StaffId);
        if (user is null || OtpStore.CredentialVersion(user) != payload.CredentialVersion) return InvalidOtp();
        if (payload.Purpose == "recovery") return (new(true, "Đã xác thực OTP. Hãy đặt mật khẩu mới.",
            RecoveryToken: store.CreateRecoveryGrant(payload), ExpiresAt: clock.GetUtcNow().AddMinutes(5)), 200);
        if (payload.Purpose != "login") return InvalidOtp();
        var lastLogin = await repository.UpdateLastLoginAsync(user.UserId);
        var session = sessions.Create(user.StaffId, payload.CredentialVersion);
        if (session is null) return (new(false, "Máy chủ đang bận."), 503);
        return (new(true, "Đăng nhập thành công.", User: UserProfile.From(user with { LastLogin = lastLogin }),
            AccessToken: session.Value.Token, ExpiresAt: session.Value.ExpiresAt), 200);
    }

    public async Task<(ApiResult Result, int Status)> Reset(PasswordResetRequest request)
    {
        var payload = store.RecoveryGrant(request.RecoveryToken);
        if (payload is null) return InvalidOtp();
        var user = await repository.FindAsync(payload.StaffId);
        if (user is null || OtpStore.CredentialVersion(user) != payload.CredentialVersion) return InvalidOtp();
        string password = request.Password ?? "";
        var error = Validation.PasswordError(password, user.FullName, user.Email);
        if (error is not null) return (new(false, error), 400);
        if (password != request.Confirmation) return (new(false, "Mật khẩu xác nhận không khớp."), 400);
        if (await Task.Run(() => PasswordHasher.Verify(password, user.Salt, user.PasswordHash))) return (new(false, "Mật khẩu mới phải khác mật khẩu hiện tại."), 400);
        if (store.RecoveryGrant(request.RecoveryToken, consume: true) is null) return InvalidOtp();
        var hash = await Task.Run(() => PasswordHasher.Create(password));
        if (!await repository.ResetPasswordAsync(user.UserId, user.PasswordHash, hash.Salt, hash.Hash)) return InvalidOtp();
        sessions.RevokeUser(user.StaffId);
        store.InvalidateUser(user.StaffId);
        return (new(true, "Đã đổi mật khẩu. Các phiên cũ đã bị thu hồi. Vui lòng đăng nhập lại với OTP."), 200);
    }
    private static (ApiResult, int) Challenge(OtpIssue issue) => (new(true,
        "Nếu thông tin khớp với tài khoản, mã OTP sẽ được gửi tới email. Mã hết hạn sau 5 phút.",
        ChallengeId: issue.Id, OtpPurpose: issue.Payload.Purpose, ExpiresAt: issue.ExpiresAt), 200);
    private static (ApiResult, int) Unconfigured() => (new(false, "Máy chủ chưa cấu hình dịch vụ email OTP. Hãy liên hệ admin."), 503);
    private static (ApiResult, int) InvalidOtp() => (new(false, "Mã OTP hoặc yêu cầu không hợp lệ, đã hết hạn hoặc đã được sử dụng. Hãy yêu cầu mã mới."), 400);
}
