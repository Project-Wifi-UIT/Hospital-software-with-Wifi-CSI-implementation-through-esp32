// Tao ban bam mat khau va kiem tra mat khau khi dang nhap.
// Moi mat khau co muoi ngau nhien rieng; khong luu mat khau nguyen van.
using System.Security.Cryptography;

namespace HospitalUsers.Security;

// Bam mat khau bang PBKDF2-SHA256 voi 600000 vong va muoi ngau nhien 16 byte.
public static class PasswordHasher
{
    public const int Iterations = 600_000;
    // Tao cap salt + hash moi cho mat khau khi dang ky hoac doi mat khau.
    public static (string Salt, string Hash) Create(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    // Kiem tra mat khau nhap vao voi salt/hash da luu bang so sanh thoi gian hang so.
    public static bool Verify(string password, string saltText, string hashText)
    {
        try
        {
            byte[] salt = Convert.FromBase64String(saltText);
            byte[] expected = Convert.FromBase64String(hashText);
            if (salt.Length != 16 || expected.Length != 32) return false;
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException) { return false; }
    }
}
