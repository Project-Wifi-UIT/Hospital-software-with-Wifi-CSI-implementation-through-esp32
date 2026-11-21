using HospitalUsers.Services;
using HospitalUsers.Data;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Services.FhirObservation;

namespace HospitalUsers.Diagnostics;

// Local session state for the isolated UI and SQL diagnostics.
internal sealed class DiagnosticAuthService(IUserRepository repository) : AuthService(repository), IAuthService, IDoctorObservationService
{
    private readonly FhirObservationService fhirService = new();
    private User? signedInUser;
    private static string Role(User user) => user.IsAdmin ? "Admin" : user.ApprovedRole ?? user.RequestedRole ?? "Nurse";
    public string? CurrentToken { get; private set; }

    public async Task LogoutAsync()
    {
        if (signedInUser is not null)
        {
            try { await Repository.RevokeSessionsAsync(signedInUser.StaffId, signedInUser.StaffId); }
            catch { /* Van xoa phien cuc bo khi loi ket noi. */ }
        }
        signedInUser = null;
        CurrentToken = null;
    }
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
            var lastLogin = await Repository.UpdateLastLoginAsync(user.UserId);
            var safeUser = user with { LastLogin = lastLogin, Salt = "", PasswordHash = "" };

            signedInUser = safeUser;
            CurrentToken = Guid.NewGuid().ToString("N");

            return new(true, "Đăng nhập thành công.", User: safeUser, AccessToken: CurrentToken);
        }
        catch (Exception ex) { return Failure(ex); }
    }

    public async Task<OperationResult> ValidateSessionTokenAsync(string? token)
    {
        var session = signedInUser;
        if (session is null || CurrentToken is null || token != CurrentToken)
            return new(false, "Phiên đăng nhập không hợp lệ.");

        try
        {
            var user = await Repository.FindAsync(session.StaffId);
            if (user is null || user.ApprovalStatus == "SUSPENDED" || user.ApprovalStatus == "REJECTED")
                return new(false, "Tài khoản không còn hoạt động hoặc đã bị khóa.");

            if (user.TokenVersion != session.TokenVersion)
                return new(false, "token đã bị thu hồi (TokenVersion không khớp).");

            string currentRole = Role(user);
            if (!string.Equals(currentRole, Role(session), StringComparison.Ordinal))
                return new(false, "Quyền truy cập của tài khoản đã thay đổi.");

            return new(true, "Phiên hợp lệ.", User: user with { Salt = "", PasswordHash = "" }, AccessToken: token);
        }
        catch (Exception ex) { return Failure(ex); }
    }

    // Tai lai ho so nguoi dung trong phien hien tai (ho tro cap nhat trang thai tu PENDING sang APPROVED ma khong can dang xuat).
    public async Task<OperationResult> RefreshProfileAsync(User currentUser)
    {
        if (string.IsNullOrWhiteSpace(CurrentToken))
            return new(false, "Phiên đăng nhập chưa được khởi tạo hoặc đã kết thúc. Vui lòng đăng nhập lại.");

        var session = signedInUser;
        if (session is null) return new(false, "Phiên đăng nhập không hợp lệ.");
        try
        {
            var latest = await Repository.FindAsync(session.StaffId);
            if (latest is null)
            {
                signedInUser = null;
                CurrentToken = null;
                return new(false, "Tài khoản không còn tồn tại trong hệ thống.");
            }

            var safeUser = latest with { Salt = "", PasswordHash = "" };
            if (latest.ApprovalStatus == "SUSPENDED")
            {
                signedInUser = null;
                CurrentToken = null;
                return new(false, "Tài khoản đã bị tạm khóa (SUSPENDED).", User: safeUser);
            }

            if (latest.ApprovalStatus == "REJECTED")
            {
                signedInUser = null;
                CurrentToken = null;
                return new(false, "Yêu cầu tài khoản đã bị từ chối.", User: safeUser);
            }

            // Chi tu dong cap lai token cuc bo neu tai khoan vua chuyen dung 1 buoc tu PENDING sang APPROVED.
            string expectedRole = Role(latest);
            if (session.ApprovalStatus == "PENDING"
                && latest.ApprovalStatus == "APPROVED"
                && latest.TokenVersion == session.TokenVersion + 1
                && string.Equals(expectedRole, Role(session), StringComparison.Ordinal))
            {
                signedInUser = safeUser;
                CurrentToken = Guid.NewGuid().ToString("N");
                return new(true, "Tài khoản đã được quản trị viên phê duyệt.", User: safeUser, AccessToken: CurrentToken);
            }

            if (latest.TokenVersion != session.TokenVersion || !string.Equals(expectedRole, Role(session), StringComparison.Ordinal))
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

}
