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

    public static string IssueToken(User user, TimeSpan? lifetime = null)
    {
        string effectiveRole = user.IsAdmin
            ? "Admin"
            : (user.ApprovedRole ?? user.RequestedRole ?? "Nurse");

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long exp = DateTimeOffset.UtcNow.Add(lifetime ?? TimeSpan.FromHours(8)).ToUnixTimeSeconds();

        string headerJson = JsonSerializer.Serialize(new { alg = "HS256", typ = "JWT" });
        string payloadJson = JsonSerializer.Serialize(new
        {
            nameid = user.StaffId,
            role = effectiveRole,
            DepartmentId = user.Department ?? "",
            TokenVersion = user.TokenVersion,
            nbf = now,
            iat = now,
            exp = exp
        });

        string headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        string payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        string unsignedToken = $"{headerB64}.{payloadB64}";

        using var hmac = new HMACSHA256(GetSecretKeyBytes());
        byte[] sigBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(unsignedToken));
        return $"{unsignedToken}.{Base64UrlEncode(sigBytes)}";
    }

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

        string[] parts = token.Split('.');
        if (parts.Length != 3 || parts[0] != Base64UrlEncode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}")))
        {
            error = "Định dạng JWT không hợp lệ.";
            return false;
        }

        string unsignedToken = $"{parts[0]}.{parts[1]}";
        byte[] expectedSig;
        try { expectedSig = HMACSHA256.HashData(GetSecretKeyBytes(), Encoding.UTF8.GetBytes(unsignedToken)); }
        catch (InvalidOperationException)
        {
            error = "Cau hinh khoa JWT khong hop le.";
            return false;
        }

        byte[] providedSig;
        try { providedSig = Base64UrlDecode(parts[2]); }
        catch
        {
            error = "Chữ ký JWT sai định dạng Base64Url.";
            return false;
        }

        if (!CryptographicOperations.FixedTimeEquals(expectedSig, providedSig))
        {
            error = "Chữ ký JWT không hợp lệ hoặc đã bị giả mạo.";
            return false;
        }

        try
        {
            string json = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
            using var doc = JsonDocument.Parse(json);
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
        catch
        {
            error = "Không thể đọc dữ liệu Payload của JWT.";
            return false;
        }
    }

    private static string Base64UrlEncode(byte[] input) =>
        Convert.ToBase64String(input).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        if (input.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw new FormatException();
        string b64 = input.Replace('-', '+').Replace('_', '/');
        switch (b64.Length % 4)
        {
            case 2: b64 += "=="; break;
            case 3: b64 += "="; break;
        }
        byte[] bytes = Convert.FromBase64String(b64);
        if (Base64UrlEncode(bytes) != input) throw new FormatException();
        return bytes;
    }
}
