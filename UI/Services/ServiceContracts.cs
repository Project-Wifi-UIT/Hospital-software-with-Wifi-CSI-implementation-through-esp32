// Dinh nghia cac ham ma giao dien co the goi de dang nhap va quan tri.
// Nho dung chung danh sach ham, giao dien co the lam viec voi API hoac kho thu.
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

public interface IAdminLogReader
{
    Task<IReadOnlyList<AdminSystemLogEntry>> GetLogsAsync(User admin, string? keyword = null,
        string? severity = null, string? status = null);

    Task<AdminSystemLogEntry?> GetLogByIdAsync(User admin, string logId);
}

// Hop dong dang ky, dang nhap, tai lai ho so va dang xuat co ban cua tang giao dien.
public interface IAuthService
{
    Task<OperationResult> RegisterAsync(Registration input);
    Task<OperationResult> LoginAsync(string identifier, string password);
    Task LogoutAsync();
    Task<OperationResult> ValidateSessionTokenAsync(string? jwtToken);
    Task<OperationResult> RefreshProfileAsync(User currentUser);
}

// Ket qua gui thong tin quan sat benh nhan cua Bac si va du lieu FHIR R4 Observation tra ve.
public sealed record DoctorObservationResult(bool Success, string Message, string? FhirJson = null);

// Hop dong gui thong tin / quan sat benh nhan danh cho tai khoan Bac si da duoc duyet.
public interface IDoctorObservationService
{
    Task<DoctorObservationResult> SendPatientObservationAsync(User doctor, DoctorObservationInputDto input);
}

// Hop dong doc danh sach cho duyet va duyet/tu choi vai tro cho quan tri vien.
public interface IAdminService
{
    Task<(IReadOnlyList<User>? Users, string? Error)> LoadPendingAsync(User admin);
    Task<(bool Success, string Message)> DecideAsync(User admin, int staffUserId, string decision, string? approvedRole);
    Task<(bool Success, string Message)> RevokeSessionsAsync(User admin, string targetStaffId);
    Task<(bool Success, string Message)> SuspendUserAsync(User admin, string targetStaffId);
    Task<(bool Success, string Message)> UnsuspendUserAsync(User admin, string targetStaffId);
    Task<(bool Success, string Message)> AssignNurseRoomAsync(User admin, string nurseStaffId, string roomNumber);
}

// Mo rong xac thuc hai buoc (OTP/TOTP va khoi phuc mat khau).
public interface IOtpAuthService : IAuthService
{
    Task<OperationResult> SendOtpAsync(string deliveryTicket, string email);
    Task<OperationResult> VerifyOtpAsync(string challengeId, string code, string purpose);
    Task<OperationResult> ResendOtpAsync(string challengeId);
    Task<OperationResult> BeginRecoveryAsync(string identifier);
    Task<OperationResult> ResetPasswordAsync(string recoveryToken, string password, string confirmation);
}

// Bo sung buoc nhap ma thiet lap TOTP mot lan do quan tri cap qua SSH.
public interface IAuthenticatorAuthService : IOtpAuthService
{
    Task<OperationResult> BeginAuthenticatorSetupAsync(string challengeId, string enrollmentToken);
}

// Hop dong doc danh sach tai khoan toan he thong va thuc thi chan/bo chan/xoa tai khoan.
public interface IUserManagementService
{
    Task<IReadOnlyList<ManagedAccountSummary>> GetAllAccountsAsync(
        User admin,
        string? keyword = null,
        string? status = null);

    Task<AdminActionResult> SetBlockedAsync(
        User admin,
        string targetStaffId,
        bool block,
        string? reason = null);

    Task<AdminActionResult> DeleteAccountAsync(
        User admin,
        string targetStaffId,
        string? reason = null);
}
