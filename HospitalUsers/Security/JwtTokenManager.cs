// Ho tro xac thuc SQL truc tiep trong HospitalUsers; khong thay bao mat HospitalApi.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HospitalUsers.Models;

namespace HospitalUsers.Security;

public sealed record JwtPayload(
    string StaffId,
    string Role,
    string Department,
    int TokenVersion,
    long IssuedAtUnix,
    long ExpiresAtUnix);

public static class JwtTokenManager
{
    // IssueToken va TryValidateFormatAndSignature dung khoa dan xuat rieng cho che do SQL truc tiep.
    private static byte[] GetEncryptionKey() =>
        HMACSHA256.HashData(GetSecretKeyBytes(), "HospitalUsers legacy SQL JWT encryption"u8);

    // Doc khoa cau hinh cho GetEncryptionKey va kiem tra do dai truoc khi su dung.
    private static byte[] GetSecretKeyBytes()
    {
        string? key = Environment.GetEnvironmentVariable("HOSPITAL_JWT_KEY");
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Chua cau hinh HOSPITAL_JWT_KEY.");

        if (key.Length == 44)
        {
            byte[] decoded = new byte[32];
            if (Convert.TryFromBase64String(key, decoded, out int written) && written == 32 &&
                string.Equals(Convert.ToBase64String(decoded), key, StringComparison.Ordinal))
            {
                return decoded;
            }
        }

        byte[] bytes = Encoding.UTF8.GetBytes(key);
        if (bytes.Length < 32)
            throw new InvalidOperationException("HOSPITAL_JWT_KEY phai co do dai it nhat 32 byte UTF-8 hoac 44 ky tu Base64.");
        return bytes;
    }

    // Tao claims tu user va ma hoa chung thanh JWE; lifetime mac dinh la tam gio.
    public static string IssueToken(User user, TimeSpan? lifetime = null)
    {
        // effectiveRole la vai tro dua vao payload; now va exp la thoi gian phat va het han.
        string effectiveRole = user.IsAdmin
            ? "Admin"
            : (user.ApprovedRole ?? user.RequestedRole ?? "Nurse");

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long exp = DateTimeOffset.UtcNow.Add(lifetime ?? TimeSpan.FromHours(8)).ToUnixTimeSeconds();

        // payload chua claims duoc CompactJwe.Encrypt ma hoa truoc khi tra ve.
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            nameid = user.StaffId,
            role = effectiveRole,
            DepartmentId = user.Department ?? "",
            TokenVersion = user.TokenVersion,
            nbf = now,
            iat = now,
            exp = exp
        });

        return CompactJwe.Encrypt(GetEncryptionKey(), payload);
    }

    // Giai ma token va kiem tra claims; payload va error tra ket qua cho AuthService.
    public static bool TryValidateFormatAndSignature(
        string? token,
        out JwtPayload? payload,
        out string error)
    {
        payload = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
        {
            error = "Thiếu JWT token.";
            return false;
        }

        // key duoc CompactJwe.Decrypt dung de xac thuc va giai ma token.
        byte[] key;
        try { key = GetEncryptionKey(); }
        catch (InvalidOperationException)
        {
            error = "Cau hinh khoa JWT khong hop le.";
            return false;
        }

        try
        {
            // doc va root chua claims sau giai ma de kiem tra danh tinh, vai tro va thoi han.
            using var doc = JsonDocument.Parse(CompactJwe.Decrypt(key, token));
            var root = doc.RootElement;
            if (root.EnumerateObject().Select(p => p.Name).Distinct().Count() != root.EnumerateObject().Count())
                throw new FormatException();

            string staffId = root.GetProperty("nameid").GetString() ?? "";
            string role = root.GetProperty("role").GetString() ?? "";
            string dept = root.TryGetProperty("DepartmentId", out var d) ? (d.GetString() ?? "") : "";
            int tokenVersion = root.GetProperty("TokenVersion").GetInt32();
            long iat = root.GetProperty("iat").GetInt64();
            long exp = root.GetProperty("exp").GetInt64();
            long nbf = root.GetProperty("nbf").GetInt64();

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (exp < now - 60 || nbf > now + 60 || iat > now + 60 || iat < 0 || nbf != iat || exp <= iat || exp - iat > 28800 ||
                string.IsNullOrWhiteSpace(staffId) || staffId.Length > 20 || tokenVersion < 1)
            {
                error = "Phiên đăng nhập (JWT) đã hết hạn.";
                return false;
            }

            if (role is not ("Admin" or "Doctor" or "Nurse"))
            {
                error = "Vai trò trong JWT không hợp lệ.";
                return false;
            }

            payload = new JwtPayload(staffId, role, dept, tokenVersion, iat, exp);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            error = "JWT không hợp lệ hoặc đã bị sửa đổi.";
            return false;
        }
    }

}
