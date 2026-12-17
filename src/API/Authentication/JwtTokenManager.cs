// Tao va kiem tra ve dang nhap JWT duoc ma hoa tren may chu.
// Chi may chu giu khoa; phan quyen van doc tai khoan moi nhat tu database.
using System.Security.Cryptography;
using System.Text.Json;
using HospitalUsers.Security;

namespace HospitalApi;

// Tao va kiem tra ve dang nhap. Khoa chi nam tren may chu, khong gui cho ung dung.
public sealed class JwtTokenManager
{
    // key duoc Issue va TryValidate dung de ma hoa va giai ma JWT.
    private readonly byte[] key;
    // clock cung cap thoi gian cho Issue va TryValidate kiem tra hieu luc.
    private readonly TimeProvider clock;
    // Kiem tra khoa AES-256 phai du 32 byte truoc khi sao chep vao bo nho rieng.
    public JwtTokenManager(byte[] key, TimeProvider clock)
    {
        if (key.Length != 32) throw new InvalidOperationException("JWT key must contain 32 random bytes.");
        this.key = key.ToArray();
        this.clock = clock;
    }

    public static JwtTokenManager FromConfiguration(IConfiguration config, TimeProvider clock)
    {
        // Khong co khoa mac dinh: thieu khoa thi dung khoi dong de tranh mo cua sai.
        if (!DeviceApiKeyValidator.TryDecodeKey(config["HOSPITAL_JWT_KEY"], out var bytes))
            throw new InvalidOperationException("HOSPITAL_JWT_KEY must be canonical Base64 of 32 random bytes.");
        return new(bytes, clock);
    }

    // Ma hoa JWT gom ma nhan vien, dinh danh token duy nhat jti va han su dung.
    public string Issue(string staffId, DateTimeOffset expiry)
    {
        // now va body la thoi diem phat hanh va tap claims duoc Issue ma hoa.
        long now = clock.GetUtcNow().ToUnixTimeSeconds();
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = "HospitalApi", aud = "HospitalUsers", sub = staffId,
            jti = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            iat = now, nbf = now, exp = expiry.ToUnixTimeSeconds()
        });
        return CompactJwe.Encrypt(key, body);
    }

    // Ma hoa JWT rieng cho cong benh nhan: aud "HospitalPatientPortal" va typ "patient".
    // sub la ma benh nhan (1..32 ky tu), khong dung chung phien voi nhan vien.
    public string IssuePatient(string patientId, DateTimeOffset expiry)
    {
        if (string.IsNullOrWhiteSpace(patientId) || patientId.Length > 32)
            throw new ArgumentOutOfRangeException(nameof(patientId), "Patient id must be 1..32 characters.");
        // now va body giong Issue nhung mang claims rieng biet cho cong benh nhan.
        long now = clock.GetUtcNow().ToUnixTimeSeconds();
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = "HospitalApi", aud = "HospitalPatientPortal", typ = "patient", sub = patientId,
            jti = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            iat = now, nbf = now, exp = expiry.ToUnixTimeSeconds()
        });
        return CompactJwe.Encrypt(key, body);
    }

    // Xac thuc JWE cua cong benh nhan: yeu cau dung aud "HospitalPatientPortal" va typ "patient".
    // Token nhan vien (aud "HospitalUsers", khong typ) se khong bao gio qua ham nay.
    public bool TryValidatePatient(string? token, out string patientId)
    {
        patientId = "";
        if (token is null || token.Length is < 1 or > 2048) return false;
        try
        {
            using var doc = JsonDocument.Parse(CompactJwe.Decrypt(key, token));
            var p = doc.RootElement;
            // Tu choi payload co khoa JSON trung lap giong TryValidate cua nhan vien.
            if (p.EnumerateObject().Select(x => x.Name).Distinct().Count() != p.EnumerateObject().Count()) return false;
            if (p.GetProperty("iss").GetString() != "HospitalApi"
                || p.GetProperty("aud").GetString() != "HospitalPatientPortal"
                || p.GetProperty("typ").GetString() != "patient") return false;
            long now = clock.GetUtcNow().ToUnixTimeSeconds();
            long start = p.GetProperty("nbf").GetInt64(), issued = p.GetProperty("iat").GetInt64(), end = p.GetProperty("exp").GetInt64();
            if (start > now || issued > now || end <= now || start != issued || end <= issued || end - (decimal)issued > 28800) return false;
            string? id = p.GetProperty("sub").GetString(), nonce = p.GetProperty("jti").GetString();
            if (string.IsNullOrWhiteSpace(id) || id.Length > 32 || nonce?.Length != 64 || !nonce.All(Uri.IsHexDigit)) return false;
            patientId = id;
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException or KeyNotFoundException or InvalidOperationException or OverflowException)
        { return false; }
    }

    // Xac thuc va giai ma JWE, sau do kiem tra claims va han toi da 8 gio.
    public bool TryValidate(string? token, out string staffId)
    {
        staffId = "";
        if (token is null || token.Length is < 1 or > 2048) return false;
        try
        {
            // doc va p giu claims sau giai ma de TryValidate doi chieu cac rang buoc.
            using var doc = JsonDocument.Parse(CompactJwe.Decrypt(key, token));
            var p = doc.RootElement;
            // Tu choi payload co khoa JSON trung lap de tranh lech cach doc giua cac bo phan tich.
            if (p.EnumerateObject().Select(x => x.Name).Distinct().Count() != p.EnumerateObject().Count()) return false;
            if (p.GetProperty("iss").GetString() != "HospitalApi" || p.GetProperty("aud").GetString() != "HospitalUsers") return false;
            long now = clock.GetUtcNow().ToUnixTimeSeconds();
            long start = p.GetProperty("nbf").GetInt64(), issued = p.GetProperty("iat").GetInt64(), end = p.GetProperty("exp").GetInt64();
            if (start > now || issued > now || end <= now || start != issued || end <= issued || end - (decimal)issued > 28800) return false;
            string? id = p.GetProperty("sub").GetString(), nonce = p.GetProperty("jti").GetString();
            if (string.IsNullOrWhiteSpace(id) || id.Length > 20 || nonce?.Length != 64 || !nonce.All(Uri.IsHexDigit)) return false;
            staffId = id;
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException or KeyNotFoundException or InvalidOperationException or OverflowException)
        { return false; }
    }
}
