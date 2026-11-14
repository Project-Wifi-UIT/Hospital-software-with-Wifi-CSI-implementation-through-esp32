// Tao va kiem tra ve dang nhap JWT co chu ky cua may chu.
// Chi may chu giu khoa; phan quyen van doc tai khoan moi nhat tu database.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HospitalApi;

// Tao va kiem tra ve dang nhap. Khoa chi nam tren may chu, khong gui cho ung dung.
public sealed class JwtTokenManager
{
    private const string Header = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9";
    private readonly byte[] key;
    private readonly TimeProvider clock;
    // Kiem tra khoa ky JWT phai du 32 byte truoc khi sao chep vao bo nho rieng.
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

    // Ky token JWT (HS256) gom ma nhan vien, dinh danh token duy nhat jti va han su dung.
    public string Issue(string staffId, DateTimeOffset expiry)
    {
        long now = clock.GetUtcNow().ToUnixTimeSeconds();
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = "HospitalApi", aud = "HospitalUsers", sub = staffId,
            jti = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            iat = now, nbf = now, exp = expiry.ToUnixTimeSeconds()
        });
        string unsigned = Header + "." + Encode(body);
        return unsigned + "." + Encode(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(unsigned)));
    }

    // Kiem tra do dai, header co dinh, chu ky HMAC-SHA256, truong trung lap va han toi da 8 gio.
    public bool TryValidate(string? token, out string staffId)
    {
        staffId = "";
        if (token is null || token.Length is < 1 or > 2048) return false;
        var parts = token.Split('.');
        if (parts.Length != 3 || parts[0] != Header) return false;
        try
        {
            var signature = Decode(parts[2]);
            var expected = HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]));
            if (!CryptographicOperations.FixedTimeEquals(signature, expected)) return false;
            using var doc = JsonDocument.Parse(Decode(parts[1]));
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
        catch (Exception ex) when (ex is FormatException or JsonException or KeyNotFoundException or InvalidOperationException or OverflowException)
        { return false; }
    }

    // Ma hoa va giai ma Base64Url chuan; bat buoc ma hoa nguoc khop hoan toan de chong gia mao padding.
    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] Decode(string text)
    {
        if (text.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')) throw new FormatException();
        var bytes = Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='));
        if (Encode(bytes) != text) throw new FormatException();
        return bytes;
    }
}
