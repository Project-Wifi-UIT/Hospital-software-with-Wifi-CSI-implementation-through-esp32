using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;
using Microsoft.Data.SqlClient;

namespace HospitalUsers.Services;

// Dich vu dang ky va kiem tra mat khau truc tiep voi kho SQL (hoac duoc API goi lai).
public class AuthService(IUserRepository repository, PasswordAttempts? passwordAttempts = null)
{
    private readonly PasswordAttempts attempts = passwordAttempts ?? new(TimeProvider.System);
    protected IUserRepository Repository { get; } = repository;

    public const string InvalidCredentials = "Mã nhân viên/Email hoặc mật khẩu không chính xác.";
    public const string ConnectionError = "Không thể kết nối cơ sở dữ liệu. Vui lòng kiểm tra máy chủ và kết nối SSH rồi thử lại.";
    public const string ConfigurationError = "Chưa có cấu hình kết nối cơ sở dữ liệu.";
    private const string Duplicate = "Mã nhân viên hoặc email đã được sử dụng.";
    // A dummy PBKDF2 verification keeps unknown-user work comparable to a wrong password.
    // Chay bam PBKDF2 gia khi khong tim thay tai khoan de thoi gian phan hoi dong deu, tranh do tai khoan.
    private const string DummySalt = "AAAAAAAAAAAAAAAAAAAAAA==";
    private const string DummyHash = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    // Kiem tra du lieu dau vao, bam mat khau bang PBKDF2 va luu ho so dang ky moi.
    public async Task<OperationResult> RegisterAsync(Registration input)
    {
        var errors = Validation.Register(input);
        if (errors.Count > 0) return new(false, "Vui lòng kiểm tra các ô được đánh dấu.", errors);
        var r = input with { StaffId = input.StaffId.Trim(), FullName = Validation.NormalizeName(input.FullName),
            Email = input.Email.Trim().ToLowerInvariant(), Phone = input.Phone.Trim() };
        try
        {
            if (await Repository.ExistsAsync(r.StaffId, r.Email)) return new(false, Duplicate);
            var password = await Task.Run(() => PasswordHasher.Create(r.Password));
            await Repository.AddAsync(r, password.Salt, password.Hash);
            return new(true, "Đăng ký thành công. Bạn có thể đăng nhập để xem hồ sơ cá nhân.");
        }
        catch (DuplicateUserException) { return new(false, Duplicate); }
        catch (Exception ex) { return Failure(ex); }
    }

    // Chi kiem tra mat khau; ben goi kiem tra trang thai va TOTP truoc khi cap phien.
    public async Task<OperationResult> VerifyCredentialsAsync(string identifier, string password)
    {
        var errors = Validation.Login(identifier, password);
        if (errors.Count > 0) return new(false, "Vui lòng kiểm tra thông tin đăng nhập.", errors);
        try
        {
            identifier = identifier.Trim();
            var user = await Repository.FindAsync(identifier);
            // attemptKey gom email va ma nhan vien cua cung user vao mot bo dem.
            string attemptKey = user is null ? "unknown:" + identifier : "user:" + user.UserId;
            // verified la ket qua bam mat khau; blockedUntil bao thoi diem het khoa cho nguoi goi.
            var (verified, blockedUntil) = await attempts.VerifyAsync(attemptKey,
                () => PasswordHasher.Verify(password, user?.Salt ?? DummySalt, user?.PasswordHash ?? DummyHash));
            if (blockedUntil is not null)
                return new(false, "Đã nhập sai mật khẩu 5 lần. Vui lòng thử lại khi hết thời gian khóa 5 phút.", BlockedUntil: blockedUntil);
            if (user is null || !verified) return new(false, InvalidCredentials);
            return new(true, "Đã xác thực mật khẩu.", User: user);
        }
        catch (Exception ex) { return Failure(ex); }
    }

    // Chuyen doi ngoai le he thong thanh thong bao than thien cho giao dien.
    internal static OperationResult Failure(Exception ex) => ex switch
    {
        ConfigurationException => new(false, ConfigurationError),
        SqlException sql when sql.Number is 207 or 208 => new(false, "Cơ sở dữ liệu chưa được cập nhật cho biểu mẫu này. Hãy chạy bước cập nhật cấu trúc."),
        SqlException or TimeoutException or System.IO.IOException => new(false, ConnectionError),
        _ => new(false, "Không thể hoàn tất thao tác. Vui lòng thử lại hoặc liên hệ người quản trị.")
    };
}
