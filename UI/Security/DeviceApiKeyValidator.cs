// Ho tro xac thuc SQL truc tiep trong HospitalUsers; khong thay bao mat HospitalApi.
using System.Security.Cryptography;

namespace HospitalUsers.Security;

public static class DeviceApiKeyValidator
{
    public const string HeaderName = "X-Device-Api-Key";
    private const int KeySizeBytes = 32;
    private const int Base64KeyLength = 44;

    public static bool Verify(string? providedApiKey)
    {
        // That bai an toan neu chua cau hinh khoa thiet bi hop le trong HOSPITAL_DEVICE_API_KEY.
        string? configuredKey = Environment.GetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY");
        if (!TryDecodeCanonicalBase64Key(configuredKey, out byte[] expectedBytes) ||
            !TryDecodeCanonicalBase64Key(providedApiKey, out byte[] providedBytes))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    private static bool TryDecodeCanonicalBase64Key(string? base64Key, out byte[] keyBytes)
    {
        keyBytes = Array.Empty<byte>();
        if (base64Key is null || base64Key.Length != Base64KeyLength)
            return false;

        byte[] buffer = new byte[KeySizeBytes];
        if (!Convert.TryFromBase64String(base64Key, buffer, out int written) || written != KeySizeBytes)
            return false;

        if (!string.Equals(Convert.ToBase64String(buffer), base64Key, StringComparison.Ordinal))
            return false;

        keyBytes = buffer;
        return true;
    }
}
