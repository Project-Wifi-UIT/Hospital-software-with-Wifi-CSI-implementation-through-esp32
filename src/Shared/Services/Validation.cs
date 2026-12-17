// Kiem tra cac o nhap nhu ma nhan vien, email, dien thoai va mat khau.
// Dang ky chi cho chon Bac si hoac Dieu duong; quyen quan tri khong tu dang ky.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

// Quy tac kiem tra du lieu nhap dung chung giua giao dien Windows va API may chu.
public static class Validation
{
    public static readonly string[] Roles = ["Doctor", "Nurse"];
    public static string[] Departments => DepartmentCatalog.Public.Departments.Select(d => d.Name).ToArray();
    public static string EmailDomain => "hospitalX.vn";
    // Kiem tra ma nhan vien theo mau BV-XXXX..XXXXXXX.
    public static bool IsStaffId(string value) => Regex.IsMatch(value, @"\ABV-[A-Z0-9]{4,7}\z");
    // Kiem tra dinh dang email va ten mien nam trong danh sach cho phep.
    public static bool IsEmail(string value)
    {
        if (value.Length > 100 || !Regex.IsMatch(value, @"\A[A-Z0-9_%+-]+(?:\.[A-Z0-9_%+-]+)*@[A-Z0-9.-]+\z", RegexOptions.IgnoreCase)) return false;
        string domain = value.Split('@')[1];
        var domains = (Environment.GetEnvironmentVariable("HOSPITAL_EMAIL_DOMAINS") ?? "hospitalX.vn,gmail.com")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return domains.Contains(domain, StringComparer.OrdinalIgnoreCase);
    }
    public static string NormalizeName(string name) => Regex.Replace(name.Trim().Normalize(), @"\s+", " ");

    // Kiem tra toan bo truong dang ky va tra ve ban do loi theo tung ten o nhap.
    public static Dictionary<string, string> Register(Registration input)
    {
        var errors = new Dictionary<string, string>();
        if (!IsStaffId(input.StaffId.Trim())) errors["StaffId"] = "Nhập đúng mã nhân viên bệnh viện.";
        string name = NormalizeName(input.FullName);
        if (name.Length is < 2 or > 50 || !Regex.IsMatch(name, @"\A[\p{L}\p{M}]+(?: [\p{L}\p{M}]+)*\z"))
            errors["FullName"] = "Họ tên từ 2–50 ký tự, chỉ gồm chữ cái và khoảng trắng.";
        if (!IsEmail(input.Email.Trim())) errors["Email"] = "Nhập email do bệnh viện cung cấp cho mỗi nhân viên";
        if (input.Department is not null && !DepartmentCatalog.Public.Departments.Any(d => d.Name == input.Department))
            errors["Department"] = "Vui lòng chọn khoa trong danh sách.";
        if (input.RequestedRole is null || !Roles.Contains(input.RequestedRole)) errors["Role"] = "Vui lòng chọn vai trò công tác.";
        if (!Regex.IsMatch(input.Phone.Trim(), @"\A0[35789][0-9]{8}\z")) errors["Phone"] = "Nhập 10 chữ số, bắt đầu bằng 03, 05, 07, 08 hoặc 09.";
        string p = input.Password;
        var passwordError = PasswordError(p, name, input.Email);
        if (passwordError is not null) errors["Password"] = passwordError;
        if (p != input.Confirmation) errors["Confirmation"] = "Mật khẩu xác nhận không khớp.";
        if (!input.Consent) errors["Consent"] = "Bạn cần đồng ý cam kết bảo mật trước khi đăng ký.";
        return errors;
    }

    // Bat buoc mat khau dai 12-64 ky tu, du 4 nhom ky tu va khong chua ten hoac ten email.
    public static string? PasswordError(string p, string name, string email)
    {
        if (p.Length is < 12 or > 64 || !p.Any(char.IsUpper) || !p.Any(char.IsLower) ||
            !p.Any(char.IsDigit) || !p.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
            return "Mật khẩu 12–64 ký tự, có chữ hoa, chữ thường, số và ký tự đặc biệt.";
        else
        {
            string foldedPassword = Fold(p);
            string localEmail = email.Trim().Split('@')[0];
            if ((localEmail.Length > 0 && foldedPassword.Contains(Fold(localEmail))) ||
                name.Split(' ').Where(x => x.Length >= 2).Any(x => foldedPassword.Contains(Fold(x))))
                return "Mật khẩu không được chứa tên hoặc phần tên email.";
        }
        return null;
    }

    // Kiem tra dinh dang ma nhan vien/email va do dai mat khau truoc khi gui dang nhap.
    public static Dictionary<string, string> Login(string identifier, string password)
    {
        var errors = new Dictionary<string, string>();
        if (!IsStaffId(identifier.Trim()) && !IsEmail(identifier.Trim()))
            errors["Identifier"] = "Nhập chính xác mã nhân viên hoặc email nhân viên";
        if (password.Length is < 8 or > 64) errors["Password"] = "Vui lòng nhập mật khẩu từ 8–64 ký tự.";
        return errors;
    }

    // Bo dau tieng Viet va chu thuong hoa de so sanh tranh mat khau chua ten nguoi dung.
    private static string Fold(string value) => new string(value.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .ToArray()).Replace('đ', 'd').Replace('Đ', 'D').ToLowerInvariant();
}
