using System.Security.Cryptography;
using System.Text;
using OtpNet;

namespace HospitalApi;

public sealed class MfaSecretProtector
{
    private readonly byte[] key;
    public MfaSecretProtector(byte[] key)
    {
        if (key.Length != 32) throw new InvalidOperationException("MFA key must be 32 bytes.");
        this.key = key.ToArray();
    }
    public static MfaSecretProtector FromConfiguration(IConfiguration config)
    {
        var path = config["HOSPITAL_MFA_KEY_FILE"];
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new InvalidOperationException("MFA key file is required.");
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new InvalidOperationException("MFA key file must be private.");
        return new(File.ReadAllBytes(path));
    }
    public string Protect(string secret, string staffId)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12), plain = Encoding.UTF8.GetBytes(secret), cipher = new byte[plain.Length], tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(staffId));
        return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }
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

public static class AuthenticatorCodes
{
    public static string NewSecret() => Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
    public static bool Verify(string secret, string code, DateTimeOffset now, out long step)
    {
        step = -1;
        return code.Length == 6 && code.All(char.IsAsciiDigit)
            && new Totp(Base32Encoding.ToBytes(secret)).VerifyTotp(now.UtcDateTime, code, out step, new VerificationWindow(1,1));
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string? RecoveryHash(string? value)
    {
        var normalized = (value ?? "").Replace("-", "").Trim().ToUpperInvariant();
        return normalized.Length == 32 && normalized.All(Uri.IsHexDigit) ? Hash(normalized) : null;
    }
    public static string[] NewRecoveryCodes() => Enumerable.Range(0,10).Select(_ =>
    {
        string code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return string.Join("-", Enumerable.Range(0,4).Select(i => code.Substring(i*8,8)));
    }).ToArray();
}
