// Bao ve khoa ung dung xac thuc va kiem tra ma sau chu so.
// Khoa luu tren may chu; ma khoi phuc chi luu ban bam, khong luu ma goc.
using System.Security.Cryptography;
using System.Text;
using OtpNet;

namespace HospitalApi;

// Ma hoa va giai ma khoa bi mat TOTP bang AES-GCM 256-bit, gan chat voi ma nhan vien.
public sealed class MfaSecretProtector
{
    private readonly byte[] key;
    public MfaSecretProtector(byte[] key)
    {
        if (key.Length != 32) throw new InvalidOperationException("MFA key must be 32 bytes.");
        this.key = key.ToArray();
    }
    // Doc khoa ma hoa MFA tu tep rieng chi dinh trong cau hinh; tren Linux bat buoc quyen rieng tu.
    public static MfaSecretProtector FromConfiguration(IConfiguration config)
    {
        var path = config["HOSPITAL_MFA_KEY_FILE"];
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new InvalidOperationException("MFA key file is required.");
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new InvalidOperationException("MFA key file must be private.");
        return new(File.ReadAllBytes(path));
    }
    // Tao nonce ngau nhien 12 byte va ma hoa khoa TOTP cung du lieu xac thuc bo sung la staffId.
    public string Protect(string secret, string staffId)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12), plain = Encoding.UTF8.GetBytes(secret), cipher = new byte[plain.Length], tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(staffId));
        return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }
    // Tach nonce (12 byte), tag (16 byte) va ban ma roi giai ma bang dung staffId.
    public string Unprotect(string value, string staffId)
    {
        var bytes = Convert.FromBase64String(value);
        if (bytes.Length < 29) throw new CryptographicException();
        var plain = new byte[bytes.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(bytes.AsSpan(0,12), bytes.AsSpan(28), bytes.AsSpan(12,16), plain, Encoding.UTF8.GetBytes(staffId));
        return Encoding.UTF8.GetString(plain);
    }
}

// Cac ham tien ich sinh khoa TOTP, kiem tra ma 6 so, bam SHA-256 va tao ma khoi phuc.
public static class AuthenticatorCodes
{
    // Sinh khoa TOTP ngau nhien 20 byte dang Base32 de quet QR tren ung dung xac thuc.
    public static string NewSecret() => Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
    // Kiem tra ma 6 chu so theo chuan TOTP (cho phep lech +/- 2 buoc 30 giay de chong lech dong ho giua may chu va dien thoai) va tra ve step da khop.
    public static bool Verify(string secret, string code, DateTimeOffset now, out long step)
    {
        step = -1;
        return code.Length == 6 && code.All(char.IsAsciiDigit)
            && new Totp(Base32Encoding.ToBytes(secret)).VerifyTotp(now.UtcDateTime, code, out step, new VerificationWindow(2,2));
    }
    // Bam chuoi bang SHA-256 thanh hex chu hoa de luu va so sanh an toan.
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    // Chuan hoa ma khoi phuc 32 ky tu hex (bo dau gach ngang) roi bam SHA-256 de so khop trong DB.
    public static string? RecoveryHash(string? value)
    {
        var normalized = (value ?? "").Replace("-", "").Trim().ToUpperInvariant();
        return normalized.Length == 32 && normalized.All(Uri.IsHexDigit) ? Hash(normalized) : null;
    }
    // Tao 10 ma khoi phuc ngau nhien, chia nhom 8 ky tu cho de doc va chi hien thi mot lan.
    public static string[] NewRecoveryCodes() => Enumerable.Range(0,10).Select(_ =>
    {
        string code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return string.Join("-", Enumerable.Range(0,4).Select(i => code.Substring(i*8,8)));
    }).ToArray();
}
