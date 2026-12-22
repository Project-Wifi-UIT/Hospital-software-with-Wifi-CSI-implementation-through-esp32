using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

/// <summary>
/// Registration payload submitted from <c>PatientRegisterForm</c>.
/// </summary>
public sealed record PatientRegisterRequest(
    string FullName,
    string Phone,
    string Email,
    DateOnly BirthDate,
    string? NationalIdOrRecordCode,
    string Password,
    string ConfirmPassword,
    bool AcceptedTerms);

/// <summary>
/// Result contract for patient registration, OTP verification, and password reset operations.
/// </summary>
public sealed record PatientAuthActionResult(
    bool Success,
    string Message,
    IReadOnlyDictionary<string, string>? Errors = null,
    string? PatientId = null,
    string? SuggestedLoginIdentifier = null);

/// <summary>
/// Result contract for requesting a password reset OTP code.
/// </summary>
public sealed record PatientPasswordResetOtpResult(
    bool Success,
    string Message,
    IReadOnlyDictionary<string, string>? Errors = null,
    string? MaskedDestination = null,
    int ResendCooldownSeconds = 60,
    string? DemoOtpCode = null);

/// <summary>
/// Complete in-memory mock authentication service for the Patient Portal auth suite
/// (login, registration, and 3-step OTP password reset).
/// Keeps zero dependencies on <c>HospitalApi</c> or SQL Server.
/// </summary>
public sealed class PatientPortalAuthService : IPatientAuthService, IPatientPortalService
{
    public const string DemoPatientId = "BN-202601";
    public const string DemoPatientPhone = "0912345678";
    public const string DemoPatientPassword = "BenhNhan@2026";
    public const string InvalidCredentialsMessage = "Mã bệnh nhân, số điện thoại, email hoặc mật khẩu không chính xác.";

    private const int MaxFailedLoginAttempts = 5;
    private const int MaxOtpVerifyAttempts = 5;
    private const int DefaultResendCooldownSeconds = 60;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(5);

    private const string SensorDisclaimer =
        "Thiết bị hỗ trợ theo dõi chuyển động phòng bệnh — chỉ số tham khảo, không thay thế chẩn đoán y khoa.";

    private static readonly Regex PatientCodeRegex = new(@"\ABN-[0-9]{4,8}\z", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PhoneRegex = new(@"\A0[35789][0-9]{8}\z", RegexOptions.Compiled);
    private static readonly Regex EmailRegex = new(@"\A[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\z", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NationalIdRegex = new(@"\A[0-9]{12}\z", RegexOptions.Compiled);

    /// <summary>
    /// Shared in-memory instance preserving newly registered and password-updated accounts across dialogs in a session.
    /// </summary>
    public static PatientPortalAuthService Shared { get; } = new();

    private sealed class AccountRecord
    {
        public required string PatientId { get; init; }
        public required string Password { get; set; }
        public bool IsSessionModified { get; set; }
        public required PatientProfile Profile { get; set; }
        public string? NationalId { get; init; }
        public int FailedAttempts { get; set; }
        public DateTimeOffset? LockedUntil { get; set; }
    }

    private sealed class OtpChallenge
    {
        public required string PatientId { get; init; }
        public required string Contact { get; init; }
        public required string OtpCode { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public int FailedAttempts { get; set; }
        public bool Verified { get; set; }
    }

    private readonly object sync = new();
    private readonly Dictionary<string, AccountRecord> accountsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> aliasToPatientId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OtpChallenge> otpChallengesByPatientId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int FailedAttempts, DateTimeOffset? LockedUntil)> unknownFailures = new(StringComparer.OrdinalIgnoreCase);
    private int nextSequence = 202603;

    public PatientPortalAuthService()
    {
        SeedDefaultAccounts();
    }

    /// <summary>
    /// Checks whether an account exists in memory for the provided patient code, phone, email, or CCCD.
    /// </summary>
    public bool HasAccount(string? identifier)
    {
        string normalized = NormalizeIdentifier(identifier);
        if (normalized.Length == 0)
        {
            return false;
        }

        lock (sync)
        {
            return aliasToPatientId.ContainsKey(normalized);
        }
    }

    public bool HasSessionModifiedAccount(string? identifier)
    {
        string normalized = NormalizeIdentifier(identifier);
        if (normalized.Length == 0)
        {
            return false;
        }

        lock (sync)
        {
            return aliasToPatientId.TryGetValue(normalized, out string? patientId)
                && accountsById.TryGetValue(patientId, out AccountRecord? account)
                && account.IsSessionModified;
        }
    }

    public async Task<PatientLoginResult> LoginAsync(string identifier, string password)
    {
        string normalized = NormalizeIdentifier(identifier);
        string safePassword = password ?? string.Empty;

        var errors = ValidateLoginInput(normalized, safePassword);
        if (errors.Count > 0)
        {
            return new PatientLoginResult(false, "Vui lòng kiểm tra lại thông tin đăng nhập.", errors);
        }

        await Task.Delay(180);

        lock (sync)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;

            if (aliasToPatientId.TryGetValue(normalized, out string? patientId)
                && accountsById.TryGetValue(patientId, out AccountRecord? account))
            {
                if (account.LockedUntil is { } lockedUntil && lockedUntil > now)
                {
                    int seconds = (int)Math.Ceiling((lockedUntil - now).TotalSeconds);
                    return new PatientLoginResult(false, $"Tài khoản tạm khóa do nhập sai nhiều lần. Vui lòng thử lại sau {seconds} giây.");
                }

                if (string.Equals(account.Password, safePassword, StringComparison.Ordinal))
                {
                    account.FailedAttempts = 0;
                    account.LockedUntil = null;
                    return new PatientLoginResult(true, "Đăng nhập cổng bệnh nhân thành công.", Patient: account.Profile);
                }

                account.FailedAttempts++;
                if (account.FailedAttempts >= MaxFailedLoginAttempts)
                {
                    account.LockedUntil = now.Add(LockDuration);
                    account.FailedAttempts = 0;
                    return new PatientLoginResult(false, "Tài khoản tạm khóa 5 phút do nhập sai liên tiếp 5 lần.");
                }

                return new PatientLoginResult(false, InvalidCredentialsMessage);
            }

            if (unknownFailures.TryGetValue(normalized, out var entry))
            {
                if (entry.LockedUntil is { } lockedUntil && lockedUntil > now)
                {
                    int seconds = (int)Math.Ceiling((lockedUntil - now).TotalSeconds);
                    return new PatientLoginResult(false, $"Tài khoản tạm khóa do nhập sai nhiều lần. Vui lòng thử lại sau {seconds} giây.");
                }

                int nextAttempts = entry.FailedAttempts + 1;
                if (nextAttempts >= MaxFailedLoginAttempts)
                {
                    unknownFailures[normalized] = (0, now.Add(LockDuration));
                    return new PatientLoginResult(false, "Tài khoản tạm khóa 5 phút do nhập sai liên tiếp 5 lần.");
                }

                unknownFailures[normalized] = (nextAttempts, null);
            }
            else
            {
                unknownFailures[normalized] = (1, null);
            }

            return new PatientLoginResult(false, InvalidCredentialsMessage);
        }
    }

    public Task LogoutAsync() => Task.CompletedTask;

    public async Task<PatientProfile?> GetProfileAsync(string patientId)
    {
        await Task.Delay(60);
        if (string.IsNullOrWhiteSpace(patientId))
        {
            return null;
        }

        lock (sync)
        {
            return accountsById.TryGetValue(patientId.Trim(), out AccountRecord? account)
                ? account.Profile
                : null;
        }
    }

    public async Task<IReadOnlyList<PatientConsentItem>> GetConsentsAsync(string patientId)
    {
        PatientProfile? profile = await GetProfileAsync(patientId);
        return profile?.Consents ?? [];
    }

    public async Task<PatientProfile?> UpdateConsentAsync(string patientId, string consentId, bool granted)
    {
        await Task.Delay(60);
        if (string.IsNullOrWhiteSpace(patientId))
        {
            return null;
        }

        lock (sync)
        {
            if (!accountsById.TryGetValue(patientId.Trim(), out AccountRecord? account))
            {
                return null;
            }

            PatientProfile current = account.Profile;
            DateTimeOffset updatedAt = DateTimeOffset.Now;
            PatientConsentItem? targetItem = null;

            var updatedConsents = current.Consents
                .Select(item =>
                {
                    if (!string.Equals(item.ConsentId, consentId, StringComparison.OrdinalIgnoreCase))
                    {
                        return item;
                    }

                    targetItem = item with { Granted = granted, UpdatedAt = updatedAt };
                    return targetItem;
                })
                .ToArray();

            if (targetItem is null)
            {
                return current;
            }

            var newAudit = new PatientAccessHistoryEntry(
                AuditId: $"AUD-{RandomNumberGenerator.GetInt32(9100, 9999)}",
                AccessedAt: updatedAt,
                ActorDisplay: $"Bệnh nhân ({current.PatientId})",
                ActorRole: "Bệnh nhân (Tự cập nhật)",
                Purpose: $"Cập nhật quyền đồng thuận: {(granted ? "Bật" : "Tắt")} \"{targetItem.Title}\"",
                Scope: $"Consent ({targetItem.ConsentId})",
                Decision: "Cho phép (Allow)");

            var updatedProfile = current with
            {
                Consents = updatedConsents,
                AccessHistory = new[] { newAudit }.Concat(current.AccessHistory).ToArray()
            };

            account.Profile = updatedProfile;
            return updatedProfile;
        }
    }

    public async Task<IReadOnlyList<PatientAccessHistoryEntry>> GetAccessHistoryAsync(string patientId)
    {
        PatientProfile? profile = await GetProfileAsync(patientId);
        return profile?.AccessHistory ?? [];
    }

    public async Task<string> ExportFhirPatientJsonAsync(string patientId)
    {
        PatientProfile? profile = await GetProfileAsync(patientId);
        return profile is null ? "{}" : FhirPatientJsonSerializer.ToFhirR4Json(profile);
    }

    public async Task<PatientAuthActionResult> RegisterAsync(PatientRegisterRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string fullName = (request.FullName ?? string.Empty).Trim();
        string phone = (request.Phone ?? string.Empty).Trim();
        string email = (request.Email ?? string.Empty).Trim();
        string optionalCode = (request.NationalIdOrRecordCode ?? string.Empty).Trim();
        string password = request.Password ?? string.Empty;
        string confirmPassword = request.ConfirmPassword ?? string.Empty;

        var errors = new Dictionary<string, string>();

        if (fullName.Length < 2)
        {
            errors["FullName"] = "Vui lòng nhập họ và tên đầy đủ (tối thiểu 2 ký tự).";
        }

        string? phoneError = ValidatePhone(phone);
        if (phoneError is not null)
        {
            errors["Phone"] = phoneError;
        }

        string? emailError = ValidateEmail(email);
        if (emailError is not null)
        {
            errors["Email"] = emailError;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        if (request.BirthDate >= today || request.BirthDate < today.AddYears(-120))
        {
            errors["BirthDate"] = "Ngày sinh không hợp lệ.";
        }

        string? optionalCodeError = ValidateNationalIdOrRecordCode(optionalCode);
        if (optionalCodeError is not null)
        {
            errors["NationalIdOrRecordCode"] = optionalCodeError;
        }

        string? passwordError = ValidatePasswordStrength(password);
        if (passwordError is not null)
        {
            errors["Password"] = passwordError;
        }

        if (string.IsNullOrEmpty(confirmPassword))
        {
            errors["ConfirmPassword"] = "Vui lòng xác nhận lại mật khẩu.";
        }
        else if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            errors["ConfirmPassword"] = "Mật khẩu xác nhận không khớp.";
        }

        if (!request.AcceptedTerms)
        {
            errors["AcceptedTerms"] = "Bạn cần đồng ý với điều khoản bảo mật thông tin y tế để tiếp tục.";
        }

        if (errors.Count > 0)
        {
            return new PatientAuthActionResult(false, "Vui lòng kiểm tra lại các thông tin đăng ký.", errors);
        }

        await Task.Delay(220);

        lock (sync)
        {
            if (aliasToPatientId.ContainsKey(phone))
            {
                errors["Phone"] = "Số điện thoại này đã được đăng ký tài khoản bệnh nhân.";
            }

            if (aliasToPatientId.ContainsKey(email))
            {
                errors["Email"] = "Email này đã được đăng ký tài khoản bệnh nhân.";
            }

            bool suppliedPatientCode = optionalCode.Length > 0 && PatientCodeRegex.IsMatch(optionalCode);
            bool suppliedNationalId = optionalCode.Length > 0 && NationalIdRegex.IsMatch(optionalCode);

            if (suppliedPatientCode && accountsById.ContainsKey(optionalCode))
            {
                errors["NationalIdOrRecordCode"] = "Mã hồ sơ này đã tồn tại trên hệ thống.";
            }
            else if (suppliedNationalId && aliasToPatientId.ContainsKey(optionalCode))
            {
                errors["NationalIdOrRecordCode"] = "Số CCCD này đã được liên kết với một tài khoản khác.";
            }

            if (errors.Count > 0)
            {
                return new PatientAuthActionResult(false, "Thông tin đăng ký bị trùng lặp. Vui lòng kiểm tra lại.", errors);
            }

            string patientId = suppliedPatientCode
                ? optionalCode.ToUpperInvariant()
                : GenerateNextPatientId();

            PatientProfile profile = BuildRegisteredProfile(patientId, fullName, phone, email, request.BirthDate, suppliedNationalId ? optionalCode : null);

            var account = new AccountRecord
            {
                PatientId = patientId,
                Password = password,
                IsSessionModified = true,
                Profile = profile,
                NationalId = suppliedNationalId ? optionalCode : null
            };

            RegisterAccountInternal(account);

            return new PatientAuthActionResult(
                Success: true,
                Message: $"Đăng ký thành công! Mã hồ sơ bệnh nhân của bạn là {patientId}.",
                PatientId: patientId,
                SuggestedLoginIdentifier: phone);
        }
    }

    public async Task<PatientPasswordResetOtpResult> RequestPasswordResetAsync(string contact)
    {
        string normalized = NormalizeIdentifier(contact);
        var errors = new Dictionary<string, string>();

        if (!IsValidPhone(normalized) && !IsValidEmail(normalized))
        {
            errors["Contact"] = "Nhập email hoặc số điện thoại 10 chữ số hợp lệ.";
            return new PatientPasswordResetOtpResult(false, "Thông tin liên hệ chưa hợp lệ.", errors);
        }

        await Task.Delay(180);

        lock (sync)
        {
            if (!aliasToPatientId.TryGetValue(normalized, out string? patientId)
                || !accountsById.ContainsKey(patientId))
            {
                errors["Contact"] = "Không tìm thấy tài khoản bệnh nhân với email hoặc số điện thoại này.";
                return new PatientPasswordResetOtpResult(false, errors["Contact"], errors);
            }

            string otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
            otpChallengesByPatientId[patientId] = new OtpChallenge
            {
                PatientId = patientId,
                Contact = normalized,
                OtpCode = otp,
                ExpiresAt = DateTimeOffset.UtcNow.Add(OtpLifetime)
            };

            string masked = MaskContact(normalized);
            return new PatientPasswordResetOtpResult(
                Success: true,
                Message: $"Mã xác thực 6 chữ số đã được gửi tới {masked}.",
                MaskedDestination: masked,
                ResendCooldownSeconds: DefaultResendCooldownSeconds,
                DemoOtpCode: otp);
        }
    }

    public async Task<PatientAuthActionResult> VerifyResetOtpAsync(string contact, string otpCode)
    {
        string normalized = NormalizeIdentifier(contact);
        string trimmedOtp = (otpCode ?? string.Empty).Trim();
        var errors = new Dictionary<string, string>();

        if (trimmedOtp.Length != 6 || !trimmedOtp.All(char.IsAsciiDigit))
        {
            errors["OtpCode"] = "Mã xác thực OTP phải gồm đúng 6 chữ số.";
            return new PatientAuthActionResult(false, errors["OtpCode"], errors);
        }

        await Task.Delay(160);

        lock (sync)
        {
            if (!aliasToPatientId.TryGetValue(normalized, out string? patientId)
                || !otpChallengesByPatientId.TryGetValue(patientId, out OtpChallenge? challenge))
            {
                errors["OtpCode"] = "Phiên xác thực OTP không tồn tại. Vui lòng yêu cầu gửi lại mã mới.";
                return new PatientAuthActionResult(false, errors["OtpCode"], errors);
            }

            if (challenge.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                otpChallengesByPatientId.Remove(patientId);
                errors["OtpCode"] = "Mã OTP đã hết hạn. Vui lòng bấm gửi lại mã mới.";
                return new PatientAuthActionResult(false, errors["OtpCode"], errors);
            }

            if (challenge.FailedAttempts >= MaxOtpVerifyAttempts)
            {
                otpChallengesByPatientId.Remove(patientId);
                errors["OtpCode"] = "Bạn đã nhập sai OTP quá 5 lần. Vui lòng gửi lại mã xác thực mới.";
                return new PatientAuthActionResult(false, errors["OtpCode"], errors);
            }

            if (!string.Equals(challenge.OtpCode, trimmedOtp, StringComparison.Ordinal))
            {
                challenge.FailedAttempts++;
                int remaining = Math.Max(0, MaxOtpVerifyAttempts - challenge.FailedAttempts);
                errors["OtpCode"] = remaining > 0
                    ? $"Mã OTP không chính xác. Bạn còn {remaining} lần thử."
                    : "Bạn đã nhập sai OTP quá 5 lần. Vui lòng gửi lại mã xác thực mới.";
                if (remaining == 0)
                {
                    otpChallengesByPatientId.Remove(patientId);
                }

                return new PatientAuthActionResult(false, errors["OtpCode"], errors);
            }

            challenge.Verified = true;
            return new PatientAuthActionResult(true, "Xác thực mã OTP thành công. Vui lòng tạo mật khẩu mới.", PatientId: patientId);
        }
    }

    public async Task<PatientAuthActionResult> ResetPasswordAsync(
        string contact,
        string otpCode,
        string newPassword,
        string confirmPassword)
    {
        string normalized = NormalizeIdentifier(contact);
        string trimmedOtp = (otpCode ?? string.Empty).Trim();
        string safeNewPassword = newPassword ?? string.Empty;
        string safeConfirmPassword = confirmPassword ?? string.Empty;

        var errors = new Dictionary<string, string>();
        string? passwordError = ValidatePasswordStrength(safeNewPassword);
        if (passwordError is not null)
        {
            errors["NewPassword"] = passwordError;
        }

        if (string.IsNullOrEmpty(safeConfirmPassword))
        {
            errors["ConfirmPassword"] = "Vui lòng xác nhận mật khẩu mới.";
        }
        else if (!string.Equals(safeNewPassword, safeConfirmPassword, StringComparison.Ordinal))
        {
            errors["ConfirmPassword"] = "Mật khẩu xác nhận không khớp.";
        }

        if (errors.Count > 0)
        {
            return new PatientAuthActionResult(false, "Vui lòng kiểm tra lại mật khẩu mới.", errors);
        }

        await Task.Delay(200);

        lock (sync)
        {
            if (!aliasToPatientId.TryGetValue(normalized, out string? patientId)
                || !accountsById.TryGetValue(patientId, out AccountRecord? account)
                || !otpChallengesByPatientId.TryGetValue(patientId, out OtpChallenge? challenge)
                || !challenge.Verified
                || challenge.ExpiresAt <= DateTimeOffset.UtcNow
                || !string.Equals(challenge.OtpCode, trimmedOtp, StringComparison.Ordinal))
            {
                return new PatientAuthActionResult(false, "Phiên xác thực OTP không hợp lệ hoặc đã hết hạn. Vui lòng thực hiện lại từ bước 1.");
            }

            account.Password = safeNewPassword;
            account.IsSessionModified = true;
            account.FailedAttempts = 0;
            account.LockedUntil = null;
            otpChallengesByPatientId.Remove(patientId);

            return new PatientAuthActionResult(
                Success: true,
                Message: "Cập nhật mật khẩu thành công. Vui lòng đăng nhập lại bằng mật khẩu mới.",
                PatientId: patientId,
                SuggestedLoginIdentifier: normalized);
        }
    }

    internal bool TryGetAccountSnapshot(string patientId, out string password, out PatientProfile profile)
    {
        lock (sync)
        {
            if (accountsById.TryGetValue(patientId.Trim(), out AccountRecord? account))
            {
                password = account.Password;
                profile = account.Profile;
                return true;
            }
        }

        password = string.Empty;
        profile = null!;
        return false;
    }

    internal string? ResolvePatientId(string identifier)
    {
        string normalized = NormalizeIdentifier(identifier);
        lock (sync)
        {
            return aliasToPatientId.TryGetValue(normalized, out string? id) ? id : null;
        }
    }

    // --- Shared Validation & Formatting Helpers ---

    public static bool IsValidPhone(string? value)
        => !string.IsNullOrWhiteSpace(value) && PhoneRegex.IsMatch(value.Trim());

    public static bool IsValidEmail(string? value)
        => !string.IsNullOrWhiteSpace(value) && EmailRegex.IsMatch(value.Trim());

    public static bool IsValidPatientCode(string? value)
        => !string.IsNullOrWhiteSpace(value) && PatientCodeRegex.IsMatch(value.Trim());

    public static string? ValidateIdentifier(string? identifier)
    {
        string value = NormalizeIdentifier(identifier);
        if (value.Length == 0)
        {
            return "Vui lòng nhập mã bệnh nhân, số điện thoại hoặc email.";
        }

        if (!IsValidPatientCode(value) && !IsValidPhone(value) && !IsValidEmail(value))
        {
            return "Nhập mã bệnh nhân (BN-xxxxxx), số điện thoại (10 số) hoặc email hợp lệ.";
        }

        return null;
    }

    public static string? ValidatePhone(string? phone)
    {
        string value = (phone ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return "Vui lòng nhập số điện thoại.";
        }

        return PhoneRegex.IsMatch(value)
            ? null
            : "Số điện thoại phải gồm 10 chữ số bắt đầu bằng 03, 05, 07, 08 hoặc 09.";
    }

    public static string? ValidateEmail(string? email)
    {
        string value = (email ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return "Vui lòng nhập địa chỉ email.";
        }

        return EmailRegex.IsMatch(value)
            ? null
            : "Địa chỉ email không đúng định dạng (vd: ten@benhvien.vn).";
    }

    public static string? ValidateNationalIdOrRecordCode(string? code)
    {
        string value = (code ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return null;
        }

        if (NationalIdRegex.IsMatch(value) || PatientCodeRegex.IsMatch(value))
        {
            return null;
        }

        return "Số CCCD gồm 12 chữ số hoặc mã hồ sơ dạng BN-xxxxxx.";
    }

    public static string? ValidatePasswordStrength(string? password)
    {
        string value = password ?? string.Empty;
        if (value.Length < 8)
        {
            return "Mật khẩu phải có tối thiểu 8 ký tự.";
        }

        if (value.Length > 64)
        {
            return "Mật khẩu tối đa 64 ký tự.";
        }

        bool hasLetter = value.Any(char.IsLetter);
        bool hasDigit = value.Any(char.IsAsciiDigit);
        if (!hasLetter || !hasDigit)
        {
            return "Mật khẩu cần bao gồm cả chữ cái và chữ số.";
        }

        return null;
    }

    public static string MaskContact(string contact)
    {
        string trimmed = (contact ?? string.Empty).Trim();
        if (trimmed.Contains('@'))
        {
            int at = trimmed.IndexOf('@');
            string local = trimmed[..at];
            string domain = trimmed[at..];
            string visible = local.Length <= 2 ? local[..1] : local[..2];
            return $"{visible}***{domain}";
        }

        if (trimmed.Length >= 7)
        {
            return $"{trimmed[..3]}****{trimmed[^3..]}";
        }

        return trimmed;
    }

    private static string NormalizeIdentifier(string? identifier)
        => (identifier ?? string.Empty).Trim();

    private static Dictionary<string, string> ValidateLoginInput(string identifier, string password)
    {
        var errors = new Dictionary<string, string>();
        string? identifierError = ValidateIdentifier(identifier);
        if (identifierError is not null)
        {
            errors["Identifier"] = identifierError;
        }

        if (password.Length == 0)
        {
            errors["Password"] = "Vui lòng nhập mật khẩu.";
        }
        else if (password.Length is < 6 or > 64)
        {
            errors["Password"] = "Mật khẩu phải có từ 6 đến 64 ký tự.";
        }

        return errors;
    }

    private string GenerateNextPatientId()
    {
        string candidate;
        do
        {
            candidate = $"BN-{nextSequence++}";
        }
        while (accountsById.ContainsKey(candidate));

        return candidate;
    }

    private void RegisterAccountInternal(AccountRecord account, params string[] extraAliases)
    {
        accountsById[account.PatientId] = account;
        aliasToPatientId[account.PatientId] = account.PatientId;

        if (!string.IsNullOrWhiteSpace(account.Profile.Phone))
        {
            aliasToPatientId[account.Profile.Phone] = account.PatientId;
        }

        if (!string.IsNullOrWhiteSpace(account.Profile.Email))
        {
            aliasToPatientId[account.Profile.Email] = account.PatientId;
        }

        if (!string.IsNullOrWhiteSpace(account.NationalId))
        {
            aliasToPatientId[account.NationalId] = account.PatientId;
        }

        foreach (string alias in extraAliases)
        {
            if (!string.IsNullOrWhiteSpace(alias))
            {
                aliasToPatientId[alias.Trim()] = account.PatientId;
            }
        }
    }

    private void SeedDefaultAccounts()
    {
        var now = DateTimeOffset.Now;

        var profile1 = new PatientProfile(
            PatientId: "BN-202601",
            FullName: "Trần Thị Minh Châu",
            Phone: "0912345678",
            Email: "minhchau.patient@hospitalx.vn",
            RoomId: "room-101",
            Department: "Khoa Cấp cứu",
            AssignedDoctor: "BS. CKII Nguyễn Hoàng Nam",
            AdmissionStatus: "Đang theo dõi nội trú",
            NextAppointment: DateTime.Now.AddDays(3).Date.AddHours(8).AddMinutes(30),
            CareNotes: "Theo dõi dấu hiệu sinh tồn định kỳ 4 giờ/lần; nghỉ ngơi tại phòng có thiết bị hỗ trợ phát hiện chuyển động bất thường.",
            Active: true,
            Gender: "female",
            BirthDate: new DateOnly(1992, 5, 14),
            Identifiers:
            [
                new PatientIdentifier("urn:hospital-demo:patient-id", "BN-202601", "Mã hồ sơ bệnh nhân", "official"),
                new PatientIdentifier("urn:hospital-demo:bhyt", "BHYT-DEMO-7901202601", "Mã thẻ BHYT (giả lập)", "secondary")
            ],
            Telecoms:
            [
                new PatientTelecom("phone", "0912345678", "mobile"),
                new PatientTelecom("email", "minhchau.patient@hospitalx.vn", "home")
            ],
            Address: new PatientAddress("home", "Số 128 Đường Hàn Thuyên", "Phường Bến Nghé, Quận 1", "TP. Hồ Chí Minh", "Việt Nam", "700000"),
            EmergencyContact: new PatientEmergencyContact("Trần Văn Minh", "C", "Anh ruột", "0908112233", "Cùng địa chỉ cư trú"),
            Communication: new PatientCommunication("vi-VN", "Tiếng Việt", Preferred: true),
            GeneralPractitioner: "BS. CKII Nguyễn Hoàng Nam (Khoa Cấp cứu)",
            ManagingOrganization: "Khoa Cấp cứu — Bệnh viện Đa khoa Thực hành",
            RoomSensorOverview: new PatientRoomSensorOverview("room-101", "Đang hoạt động hỗ trợ", SensorDisclaimer, now.AddMinutes(-3)),
            Consents:
            [
                new PatientConsentItem("CONSENT-CSI-01", "Giám sát an toàn phòng bệnh", "Đồng ý giám sát hỗ trợ chuyển động phòng bệnh", "Cho phép thiết bị không tiếp xúc ghi nhận chuyển động bất thường.", true, now.AddDays(-2), "policy-v1.2"),
                new PatientConsentItem("CONSENT-NOTIFY-02", "Thông báo cá nhân", "Đồng ý nhận nhắc lịch tái khám qua Email/SMS", "Nhận thông báo lịch hẹn và thay đổi phòng điều trị.", true, now.AddDays(-2), "policy-v1.2")
            ],
            AccessHistory:
            [
                new PatientAccessHistoryEntry("AUD-9041", now.AddMinutes(-18), "BS. CKII Nguyễn Hoàng Nam (BV-1001)", "Bác sĩ phụ trách", "Xem tóm tắt chăm sóc", "Hồ sơ điều trị", "Cho phép (Allow)")
            ]);

        var profile2 = new PatientProfile(
            PatientId: "BN-202602",
            FullName: "Lê Quốc Bảo",
            Phone: "0987654321",
            Email: "quocbao.patient@hospitalx.vn",
            RoomId: "room-204",
            Department: "Khoa Nội tổng hợp",
            AssignedDoctor: "BS. CKI Phạm Thu Hà",
            AdmissionStatus: "Đã xuất viện — Theo dõi ngoại trú",
            NextAppointment: DateTime.Now.AddDays(10).Date.AddHours(9),
            CareNotes: "Tiếp tục uống thuốc theo đơn ngoại trú và tái khám đúng hẹn.",
            Active: false,
            Gender: "male",
            BirthDate: new DateOnly(1968, 11, 22),
            Identifiers:
            [
                new PatientIdentifier("urn:hospital-demo:patient-id", "BN-202602", "Mã hồ sơ bệnh nhân", "official"),
                new PatientIdentifier("urn:hospital-demo:bhyt", "BHYT-DEMO-7902202602", "Mã thẻ BHYT (giả lập)", "secondary")
            ],
            Telecoms:
            [
                new PatientTelecom("phone", "0987654321", "mobile"),
                new PatientTelecom("email", "quocbao.patient@hospitalx.vn", "home")
            ],
            Address: new PatientAddress("home", "Số 45 Đường Võ Văn Ngân", "Phường Linh Chiểu, TP. Thủ Đức", "TP. Hồ Chí Minh", "Việt Nam", "713000"),
            EmergencyContact: new PatientEmergencyContact("Lê Thị Lan", "C", "Vợ", "0909445566", "Cùng địa chỉ cư trú"),
            Communication: new PatientCommunication("vi-VN", "Tiếng Việt", Preferred: true),
            GeneralPractitioner: "BS. CKI Phạm Thu Hà (Khoa Nội tổng hợp)",
            ManagingOrganization: "Khoa Nội tổng hợp — Bệnh viện Đa khoa Thực hành",
            RoomSensorOverview: new PatientRoomSensorOverview("room-204", "Tạm dừng theo dõi", SensorDisclaimer, now.AddDays(-1)),
            Consents: [],
            AccessHistory: []);

        RegisterAccountInternal(
            new AccountRecord { PatientId = "BN-202601", Password = DemoPatientPassword, Profile = profile1 },
            "minhchau.patient@hospital-demo.vn",
            "minhchau.patient@gmail.com");

        RegisterAccountInternal(
            new AccountRecord { PatientId = "BN-202602", Password = DemoPatientPassword, Profile = profile2 },
            "quocbao.patient@hospital-demo.vn");
    }

    private static PatientProfile BuildRegisteredProfile(
        string patientId,
        string fullName,
        string phone,
        string email,
        DateOnly birthDate,
        string? nationalId)
    {
        var now = DateTimeOffset.Now;
        var identifiers = new List<PatientIdentifier>
        {
            new("urn:hospital-demo:patient-id", patientId, "Mã hồ sơ bệnh nhân", "official")
        };

        if (!string.IsNullOrWhiteSpace(nationalId))
        {
            identifiers.Add(new PatientIdentifier("urn:hospital-demo:cccd", nationalId, "Số CCCD", "secondary"));
        }

        return new PatientProfile(
            PatientId: patientId,
            FullName: fullName,
            Phone: phone,
            Email: email,
            RoomId: "Chưa phân phòng",
            Department: "Tiếp nhận ngoại trú",
            AssignedDoctor: "Chưa phân công",
            AdmissionStatus: "Tài khoản mới đăng ký",
            NextAppointment: DateTime.Now.AddDays(7).Date.AddHours(8),
            CareNotes: "Hồ sơ cổng bệnh nhân mới tạo. Vui lòng cập nhật thêm thông tin khám tại quầy tiếp đón khi cần.",
            Active: true,
            Gender: "unknown",
            BirthDate: birthDate,
            Identifiers: identifiers,
            Telecoms:
            [
                new PatientTelecom("phone", phone, "mobile"),
                new PatientTelecom("email", email, "home")
            ],
            Address: new PatientAddress("home", "Chưa cập nhật", "", "Việt Nam", "Việt Nam", ""),
            EmergencyContact: new PatientEmergencyContact("Chưa cập nhật", "U", "Chưa cập nhật", "", ""),
            Communication: new PatientCommunication("vi-VN", "Tiếng Việt", Preferred: true),
            GeneralPractitioner: "Chưa phân công",
            ManagingOrganization: "Bệnh viện Đa khoa Thực hành",
            RoomSensorOverview: new PatientRoomSensorOverview("N/A", "Không gắn thiết bị phòng bệnh", SensorDisclaimer, now),
            Consents:
            [
                new PatientConsentItem("CONSENT-NOTIFY-02", "Thông báo cá nhân", "Đồng ý nhận nhắc lịch tái khám qua Email/SMS", "Nhận thông báo lịch hẹn và thay đổi thông tin chăm sóc.", true, now, "policy-v1.2")
            ],
            AccessHistory:
            [
                new PatientAccessHistoryEntry($"AUD-{RandomNumberGenerator.GetInt32(9100, 9999)}", now, $"Bệnh nhân ({patientId})", "Bệnh nhân", "Đăng ký tài khoản cổng bệnh nhân", "Tài khoản cá nhân", "Cho phép (Allow)")
            ]);
    }
}
