// Xu ly mat khau va luong SQL truc tiep cua bai tap.
// Dang nhap qua Internet phai di tiep qua AuthenticatorService de kiem tra TOTP.
using HospitalUsers.Data;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services.FhirObservation;
using Microsoft.Data.SqlClient;

namespace HospitalUsers.Services;

// Dich vu dang ky va kiem tra mat khau truc tiep voi kho SQL (hoac duoc API goi lai).
public sealed class AuthService(IUserRepository repository, IFhirObservationService? fhirObservationService = null,
    PasswordAttempts? passwordAttempts = null)
    : IAuthService, IDoctorObservationService
{
    private readonly IFhirObservationService fhirService = fhirObservationService ?? new FhirObservationService();
    // VerifyCredentialsAsync dung attempts de gioi han so lan thu mat khau theo tai khoan.
    private readonly PasswordAttempts attempts = passwordAttempts ?? new(TimeProvider.System);
    private string? currentStaffId;
    public string? CurrentToken { get; private set; }

    public async Task LogoutAsync()
    {
        if (!string.IsNullOrWhiteSpace(currentStaffId))
        {
            try { await repository.RevokeSessionsAsync(currentStaffId, currentStaffId); }
            catch { /* Van xoa phien cuc bo khi loi ket noi. */ }
        }
        currentStaffId = null;
        CurrentToken = null;
    }
    public const string InvalidCredentials = "Mã nhân viên/Email hoặc mật khẩu không chính xác.";
    public const string ConnectionError = "Không thể kết nối cơ sở dữ liệu. Vui lòng kiểm tra máy chủ và kết nối SSH rồi thử lại.";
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
            if (await repository.ExistsAsync(r.StaffId, r.Email)) return new(false, Duplicate);
            var password = await Task.Run(() => PasswordHasher.Create(r.Password));
            await repository.AddAsync(r, password.Salt, password.Hash);
            return new(true, "Đăng ký thành công. Bạn có thể đăng nhập để xem hồ sơ cá nhân.");
        }
        catch (DuplicateUserException) { return new(false, Duplicate); }
        catch (Exception ex) { return Failure(ex); }
    }

    // Dang nhap SQL truc tiep: kiem tra trang thai, cap nhat gio va cap JWT.
    public async Task<OperationResult> LoginAsync(string identifier, string password)
    {
        var verified = await VerifyCredentialsAsync(identifier, password);
        if (!verified.Success) return verified;

        var user = verified.User!;
        if (user.ApprovalStatus == "SUSPENDED")
            return new(false, "Tài khoản đã bị tạm khóa (SUSPENDED).");

        if (user.ApprovalStatus == "REJECTED") return new(false, InvalidCredentials);

        try
        {
            var lastLogin = await repository.UpdateLastLoginAsync(user.UserId);
            var safeUser = user with { LastLogin = lastLogin, Salt = "", PasswordHash = "" };

            // Cap JWT co nhung StaffId, Role, Department va TokenVersion
            string jwt = JwtTokenManager.IssueToken(safeUser);
            currentStaffId = safeUser.StaffId;
            CurrentToken = jwt;

            return new(true, "Đăng nhập thành công.", User: safeUser, AccessToken: jwt);
        }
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
            var user = await repository.FindAsync(identifier);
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

    // Giai ma JWT, doi chieu trang thai va TokenVersion moi nhat trong DB.
    public async Task<OperationResult> ValidateSessionTokenAsync(string? jwtToken)
    {
        if (!JwtTokenManager.TryValidateFormatAndSignature(jwtToken, out var payload, out string error))
            return new(false, error);

        try
        {
            var user = await repository.FindAsync(payload!.StaffId);
            if (user is null || user.ApprovalStatus == "SUSPENDED" || user.ApprovalStatus == "REJECTED")
                return new(false, "Tài khoản không còn hoạt động hoặc đã bị khóa.");

            if (user.TokenVersion != payload.TokenVersion)
                return new(false, "JWT đã bị thu hồi (TokenVersion không khớp).");

            string currentRole = user.IsAdmin ? "Admin" : (user.ApprovedRole ?? user.RequestedRole ?? "Nurse");
            if (!string.Equals(currentRole, payload.Role, StringComparison.Ordinal))
                return new(false, "Quyền truy cập của tài khoản đã thay đổi.");

            return new(true, "Phiên hợp lệ.", User: user with { Salt = "", PasswordHash = "" }, AccessToken: jwtToken);
        }
        catch (Exception ex) { return Failure(ex); }
    }

    // Tai lai ho so nguoi dung trong phien hien tai (ho tro cap nhat trang thai tu PENDING sang APPROVED ma khong can dang xuat).
    public async Task<OperationResult> RefreshProfileAsync(User currentUser)
    {
        if (string.IsNullOrWhiteSpace(CurrentToken))
            return new(false, "Phiên đăng nhập chưa được khởi tạo hoặc đã kết thúc. Vui lòng đăng nhập lại.");

        if (!JwtTokenManager.TryValidateFormatAndSignature(CurrentToken, out var payload, out string error))
            return new(false, error);

        try
        {
            var latest = await repository.FindAsync(payload!.StaffId);
            if (latest is null)
            {
                currentStaffId = null;
                CurrentToken = null;
                return new(false, "Tài khoản không còn tồn tại trong hệ thống.");
            }

            var safeUser = latest with { Salt = "", PasswordHash = "" };
            if (latest.ApprovalStatus == "SUSPENDED")
            {
                currentStaffId = null;
                CurrentToken = null;
                return new(false, "Tài khoản đã bị tạm khóa (SUSPENDED).", User: safeUser);
            }

            if (latest.ApprovalStatus == "REJECTED")
            {
                currentStaffId = null;
                CurrentToken = null;
                return new(false, "Yêu cầu tài khoản đã bị từ chối.", User: safeUser);
            }

            // Chi tu dong cap lai JWT cuc bo neu tai khoan vua chuyen dung 1 buoc tu PENDING sang APPROVED.
            string expectedRole = latest.IsAdmin ? "Admin" : (latest.ApprovedRole ?? latest.RequestedRole ?? "Nurse");
            if (currentUser.ApprovalStatus == "PENDING"
                && latest.ApprovalStatus == "APPROVED"
                && latest.TokenVersion == payload.TokenVersion + 1
                && string.Equals(expectedRole, payload.Role, StringComparison.Ordinal))
            {
                CurrentToken = JwtTokenManager.IssueToken(safeUser);
                return new(true, "Tài khoản đã được quản trị viên phê duyệt.", User: safeUser, AccessToken: CurrentToken);
            }

            if (latest.TokenVersion != payload.TokenVersion || !string.Equals(expectedRole, payload.Role, StringComparison.Ordinal))
                return new(false, "Phiên đăng nhập đã hết hiệu lực hoặc quyền đã thay đổi. Vui lòng đăng nhập lại.");

            return new(true, "Đã cập nhật trạng thái hồ sơ mới nhất.", User: safeUser, AccessToken: CurrentToken);
        }
        catch (Exception ex) { return Failure(ex); }
    }

    // Cho phep Bac si da duoc duyet gui thong tin / quan sat benh nhan sang dinh dang FHIR R4 trong che do SQL truc tiep.
    public async Task<DoctorObservationResult> SendPatientObservationAsync(User doctor, DoctorObservationInputDto input)
    {
        var session = await ValidateSessionTokenAsync(CurrentToken);
        if (!session.Success || session.User is null)
            return new(false, session.Message);

        var activeUser = session.User;
        if (activeUser.IsAdmin || activeUser.ApprovalStatus != "APPROVED" || activeUser.ApprovedRole != "Doctor")
            return new(false, "Chỉ Bác sĩ (Doctor) đã được quản trị viên duyệt mới có thể gửi quan sát bệnh nhân.");

        var converted = fhirService.ConvertDoctorObservation(input, activeUser.StaffId, activeUser.FullName);
        if (converted.Outcome != FhirObservationOutcome.Success || string.IsNullOrWhiteSpace(converted.FhirJson))
            return new(false, converted.ToMessage("Thông tin quan sát"));

        return new(true, "Đã ghi nhận và chuyển đổi thông tin bệnh nhân sang chuẩn FHIR R4.", converted.FhirJson);
    }

    // Chuyen doi ngoai le he thong thanh thong bao than thien cho giao dien.
    private static OperationResult Failure(Exception ex) => ex switch
    {
        ConfigurationException => new(false, "Chưa có cấu hình kết nối. Hãy mở ứng dụng bằng Start-App.ps1."),
        SqlException sql when sql.Number is 207 or 208 => new(false, "Cơ sở dữ liệu chưa được cập nhật cho biểu mẫu này. Hãy chạy bước cập nhật cấu trúc."),
        SqlException or TimeoutException or System.IO.IOException => new(false, ConnectionError),
        _ => new(false, "Không thể hoàn tất thao tác. Vui lòng thử lại hoặc liên hệ người quản trị.")
    };
}
