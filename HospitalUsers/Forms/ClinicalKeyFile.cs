using System.Security.Cryptography;
using HospitalUsers.Models;
using HospitalUsers.Security;

namespace HospitalUsers.Forms;

internal static class ClinicalKeyFile
{
    public static string? Choose(IWin32Window owner)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Chọn khóa CP-ABE của bạn",
            Filter = "Khóa CP-ABE (*.key)|*.key|Tất cả tệp (*.*)|*.*"
        };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    public static async Task<byte[]> OpenAsync(ClinicalCryptography crypto, ClinicalEnvelope envelope, string path,
        CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > 128 * 1024) throw new CryptographicException("Invalid CP-ABE key file size.");
        var key = new byte[file.Length];
        try
        {
            await file.ReadExactlyAsync(key, cancellationToken);
            return await crypto.OpenAsync(envelope, key, cancellationToken);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
