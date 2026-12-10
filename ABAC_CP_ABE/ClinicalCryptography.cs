using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HospitalUsers.Models;

namespace HospitalUsers.Security;

public sealed class ClinicalCryptography(string toolPath)
{
    public static string DefaultTool => Path.Combine(AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "hospital-abe.exe" : "hospital-abe");

    public async Task<ClinicalEnvelope> SealAsync(string publicKey, Guid id, Guid scope, string kind,
        byte[] plaintext, CancellationToken cancellationToken, int policyVersion = 0, bool recovery = false)
    {
        var dek = RandomNumberGenerator.GetBytes(32);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var ciphertext = new byte[plaintext.Length];
            using var cipher = new AesGcm(dek, tag.Length);
            cipher.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData(id, scope, kind, policyVersion));
            byte[] wrapped = await ExecuteAsync("wrap", publicKey, new(scope.ToString("N"), kind, dek, null, policyVersion, recovery), cancellationToken);
            return new(id, scope, kind, ciphertext, nonce, tag, wrapped, policyVersion);
        }
        finally { CryptographicOperations.ZeroMemory(dek); }
    }

    public async Task<byte[]> OpenAsync(ClinicalEnvelope envelope, byte[] doctorKey, CancellationToken cancellationToken)
    {
        if (envelope.Id == Guid.Empty || envelope.Scope == Guid.Empty || envelope.PolicyVersion < 0 || string.IsNullOrWhiteSpace(envelope.Kind) ||
            envelope.Nonce is not { Length: 12 } || envelope.Tag is not { Length: 16 } ||
            envelope.Ciphertext is not { Length: > 0 and <= 32 * 1024 * 1024 } ||
            envelope.WrappedKey is not { Length: > 0 and <= 64 * 1024 })
            throw new CryptographicException("Invalid clinical envelope.");
        var dek = await ExecuteAsync("unwrap", null, new(null, null, envelope.WrappedKey, doctorKey, 0, false), cancellationToken);
        var plaintext = new byte[envelope.Ciphertext.Length];
        try
        {
            if (dek.Length != 32)
                throw new CryptographicException("Invalid clinical envelope.");
            using var cipher = new AesGcm(dek, 16);
            cipher.Decrypt(envelope.Nonce, envelope.Ciphertext, envelope.Tag, plaintext,
                AssociatedData(envelope.Id, envelope.Scope, envelope.Kind, envelope.PolicyVersion));
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(dek); }
    }

    private static byte[] AssociatedData(Guid id, Guid scope, string kind, int version) => version == 0
        ? Encoding.UTF8.GetBytes($"hospital-clinical-v1\n{kind}\n{id:N}\n{scope:N}")
        : Encoding.UTF8.GetBytes(FormattableString.Invariant($"hospital-clinical-v2\n{kind}\n{id:N}\n{scope:N}\n{version}"));

    private async Task<byte[]> ExecuteAsync(string operation, string? publicKey, ToolRequest request,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(toolPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(operation);
        if (publicKey is not null) start.ArgumentList.Add(publicKey);
        using var process = Process.Start(start) ?? throw new IOException("CP-ABE process unavailable.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        var output = process.StandardOutput.ReadToEndAsync(token);
        var errors = process.StandardError.ReadToEndAsync(token);
        try
        {
            await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, request, JsonSerializerOptions.Web, token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(token);
            await errors;
            var encoded = await output;
            if (process.ExitCode != 0 || encoded.Length > 128 * 1024)
                throw new CryptographicException("Unable to process the CP-ABE key.");
            return JsonSerializer.Deserialize<byte[]>(encoded) ?? throw new CryptographicException("Invalid CP-ABE response.");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
            }
        }
    }

    private sealed record ToolRequest(string? Scope, string? Kind, byte[] Data, byte[]? PrivateKey, int PolicyVersion, bool Recovery);
}
