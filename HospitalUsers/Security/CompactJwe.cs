using System.Security.Cryptography;
using System.Text;

namespace HospitalUsers.Security;

internal static class CompactJwe
{
    // Header khai bao thuat toan, ProtectedHeader va AssociatedData duoc Encrypt va Decrypt dung de xac thuc header.
    private const string Header = """{"alg":"dir","enc":"A256GCM","typ":"JWT"}""";
    private static readonly string ProtectedHeader = Encode(Encoding.ASCII.GetBytes(Header));
    private static readonly byte[] AssociatedData = Encoding.ASCII.GetBytes(ProtectedHeader);

    // Ma hoa plaintext bang key, tao IV ngau nhien va ghep cac phan thanh JWE.
    public static string Encrypt(byte[] key, byte[] plaintext)
    {
        // iv duoc tao moi moi lan; ciphertext va tag la ket qua ma hoa AES-GCM.
        byte[] iv = RandomNumberGenerator.GetBytes(12);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[16];
        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(iv, plaintext, ciphertext, tag, AssociatedData);
        return $"{ProtectedHeader}..{Encode(iv)}.{Encode(ciphertext)}.{Encode(tag)}";
    }

    // Tach token, kiem tra cau truc va xac thuc tag truoc khi tra plaintext.
    public static byte[] Decrypt(byte[] key, string token)
    {
        // parts giu nam thanh phan JWE de Decrypt kiem tra va giai ma.
        string[] parts = token.Split('.');
        if (parts.Length != 5 || parts[0] != ProtectedHeader || parts[1].Length != 0)
            throw new FormatException();

        byte[] iv = Decode(parts[2]);
        byte[] ciphertext = Decode(parts[3]);
        byte[] tag = Decode(parts[4]);
        if (iv.Length != 12 || tag.Length != 16 || ciphertext.Length == 0)
            throw new FormatException();

        byte[] plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, tag.Length);
        aes.Decrypt(iv, ciphertext, tag, plaintext, AssociatedData);
        return plaintext;
    }

    // Encode duoc Encrypt va Decode dung de tao va kiem tra Base64Url chuan.
    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // Decode duoc Decrypt dung de doc cac phan JWE va tu choi Base64Url khong chuan.
    private static byte[] Decode(string text)
    {
        if (text.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')) throw new FormatException();
        byte[] bytes = Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='));
        if (Encode(bytes) != text) throw new FormatException();
        return bytes;
    }
}
