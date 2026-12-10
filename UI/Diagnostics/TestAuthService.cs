// Dich vu xac thuc dung cho kiem thu voi SQL that, cap token opaque don gian.
// v0.9.0 - Test-only auth service seam thay the DiagnosticAuthService
// v0.9.0 - Da xoa cac phuong thuc khong co trong IAuthService: VerifyCredentialsAsync, SendPatientObservationAsync
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

// TestAuthService la mot IAuthService dung cho cac bai kiem thu UI/SQL voi database that.
// No cap token opaque (non-empty string) de drive LoginForm/RegisterForm ma khong can session state machine.
public sealed class TestAuthService(IUserRepository repository) : IAuthService
{
    private readonly AuthService auth = new(repository);

    // Dang ky tai khoan moi su dung AuthService.RegisterAsync
    public Task<OperationResult> RegisterAsync(Registration input) => auth.RegisterAsync(input);

    // Dang nhap: neu xac thuc thanh cong, tra ve token opaque don gian
    public async Task<OperationResult> LoginAsync(string identifier, string password)
    {
        var verified = await auth.VerifyCredentialsAsync(identifier, password);
        if (!verified.Success) return verified;

        var user = verified.User!;
        if (user.ApprovalStatus == "SUSPENDED")
            return new(false, "Tai khoan da bi tam khoa (SUSPENDED).");

        if (user.ApprovalStatus == "REJECTED")
            return new(false, AuthService.InvalidCredentials);

        // Cap nhat LastLogin va tra ve token opaque don gian
        try
        {
            var lastLogin = await repository.UpdateLastLoginAsync(user.UserId);
            var safeUser = user with { LastLogin = lastLogin, Salt = "", PasswordHash = "" };
            // Token la mot string non-empty don gian, khong phai session state machine
            return new(true, "Dang nhap thanh cong.", User: safeUser, AccessToken: "test-token-opaque");
        }
        catch (Exception) { return new OperationResult(false, "Khong the hoan tat thao tac. Vui long thu lai."); }
    }

    // ValidateSessionToken: chi chap nhan token opaque cua TestAuthService
    public Task<OperationResult> ValidateSessionTokenAsync(string? token)
    {
        if (token != "test-token-opaque")
            return Task.FromResult(new OperationResult(false, "Phien dang nhap khong hop le."));
        // Trong test, khong co session state, chi tra ve ket qua don gian
        return Task.FromResult(new OperationResult(true, "Phien hop le.", AccessToken: token));
    }

    // RefreshProfileAsync: tai lai ho so nguoi dung
    public async Task<OperationResult> RefreshProfileAsync(User currentUser)
    {
        try
        {
            var latest = await repository.FindAsync(currentUser.StaffId);
            if (latest is null)
                return new(false, "Tai khoan khong con ton tai trong he thong.");

            var safeUser = latest with { Salt = "", PasswordHash = "" };
            if (latest.ApprovalStatus == "SUSPENDED")
                return new(false, "Tai khoan da bi tam khoa (SUSPENDED).", User: safeUser);

            if (latest.ApprovalStatus == "REJECTED")
                return new(false, "Yeu cau tai khoan da bi tu choi.", User: safeUser);

            return new(true, "Da cap nhat trang thai ho so moi nhat.", User: safeUser, AccessToken: "test-token-opaque");
        }
        catch (Exception) { return new OperationResult(false, "Khong the hoan tat thao tac. Vui long thu lai."); }
    }

    // Logout: khong lam gi ca, chi tra ve thanh cong
    public Task LogoutAsync() => Task.CompletedTask;
}
