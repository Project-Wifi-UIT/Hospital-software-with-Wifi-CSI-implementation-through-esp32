using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using HospitalUsers.Models;
using HospitalUsers.Security;

namespace HospitalApi;

internal sealed class ClinicalRotationWorker(IWorkflowStore workflow, IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<ClinicalRotationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            do
            {
                try { await RunPendingAsync(stoppingToken); }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                { logger.LogWarning("Clinical rotation scan failed: {Failure}", ex.GetType().Name); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task RunPendingAsync(CancellationToken cancellationToken)
    {
        const string prefix = "clinical/patient/";
        foreach (var key in await workflow.KeysAsync(prefix, cancellationToken))
        {
            if (!Guid.TryParseExact(key[prefix.Length..], "N", out var patientScope)) continue;
            var state = await workflow.ReadAsync<ClinicalPatientState>(key, cancellationToken);
            if (state is null) continue;
            foreach (var (category, job) in state.Policies.Where(policy => policy.Value.Pending))
            {
                string? failure = null;
                try { await RotateAsync(patientScope, category, job.Version, cancellationToken); }
                catch (RotationPrerequisite ex) { failure = ex.Message; }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    failure = "Chưa đổi xong. Dịch vụ sẽ thử lại.";
                    logger.LogWarning("Clinical {Category} rotation failed: {Failure}", category, ex.GetType().Name);
                }
                await workflow.ChangeAsync<ClinicalPatientState, bool>(key, latest =>
                {
                    if (latest is null || latest.Policy(category) is not { Pending: true } current ||
                        current.Version != job.Version || current.Generation != job.Generation) return (null, false);
                    latest.Policies[category] = current with { Pending = failure is not null, Error = failure };
                    return (latest, true);
                }, cancellationToken);
            }
        }
    }

    private async Task RotateAsync(Guid patientScope, string category, int version, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IClinicalStore>();
        var crypto = scope.ServiceProvider.GetRequiredService<ClinicalCryptography>();
        var publicKey = configuration["Clinical:AbePublicKey"] ?? throw new RotationPrerequisite("Thiếu đường dẫn khóa công khai CP-ABE.");
        byte[]? recovery = null;
        byte[]? legacy = null;
        try
        {
            if (category == "imaging")
            {
                var password = configuration["Clinical:OrthancRotationPassword"] ?? throw new RotationPrerequisite("Thiếu tài khoản đổi khóa Orthanc.");
                await scope.ServiceProvider.GetRequiredService<ClinicalOrthanc>().RotateAsync(patientScope, version, password, cancellationToken);
            }

            await foreach (var record in RecordsAsync(store, patientScope, category, cancellationToken))
            {
                var envelope = record.Envelope;
                if (envelope.Scope != patientScope || ClinicalAccess.Category(envelope.Kind) != category || envelope.PolicyVersion >= version) continue;
                recovery ??= await ReadKey(configuration["Clinical:RecoveryKey"], "Thiếu khóa dịch vụ đổi khóa FHIR.", cancellationToken);
                byte[] plaintext;
                try { plaintext = await crypto.OpenAsync(envelope, recovery, cancellationToken); }
                catch (CryptographicException) when (envelope.PolicyVersion == 0)
                {
                    legacy ??= await ReadKey(configuration[$"Clinical:LegacyRecoveryKeys:{patientScope:N}:{category}"],
                        "Hồ sơ FHIR cũ cần khóa hợp lệ để đổi lần đầu.", cancellationToken);
                    plaintext = await crypto.OpenAsync(envelope, legacy, cancellationToken);
                }
                try
                {
                    var replacement = await crypto.SealAsync(publicKey, envelope.Id, envelope.Scope, envelope.Kind,
                        plaintext, cancellationToken, version, recovery: true);
                    await store.RotateAsync(envelope.Id, replacement, cancellationToken);
                }
                finally { CryptographicOperations.ZeroMemory(plaintext); }
            }
        }
        finally
        {
            if (recovery is not null) CryptographicOperations.ZeroMemory(recovery);
            if (legacy is not null) CryptographicOperations.ZeroMemory(legacy);
        }
    }

    private async IAsyncEnumerable<StoredClinicalRecord> RecordsAsync(IClinicalStore store, Guid patientScope, string category,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (store is FileClinicalStore files)
        {
            await foreach (var record in files.EnumerateAsync(cancellationToken)) yield return record;
            yield break;
        }

        if (!configuration.GetValue<bool>("Clinical:LegacyRecordCatalogReady"))
            throw new RotationPrerequisite("Chưa xác nhận danh sách hồ sơ FHIR cũ để đổi khóa.");
        var state = await workflow.ReadAsync<ClinicalPatientState>(ClinicalAccess.StateKey(patientScope), cancellationToken);
        var known = state?.Records.Where(entry => entry.Value == category).Select(entry => entry.Key).ToHashSet() ?? [];
        foreach (var entry in configuration.GetSection($"Clinical:LegacyRecordIds:{patientScope:N}:{category}").GetChildren())
        {
            if (!Guid.TryParse(entry.Value, out var id) || id == Guid.Empty)
                throw new RotationPrerequisite("Mã hồ sơ FHIR cũ trong cấu hình chưa hợp lệ.");
            if (await store.FindAsync(id, cancellationToken) is not { } record || record.Envelope.Scope != patientScope ||
                ClinicalAccess.Category(record.Envelope.Kind) != category)
                throw new RotationPrerequisite("Có hồ sơ FHIR cũ không khớp phạm vi đổi khóa.");
            known.Remove(id);
            yield return record;
        }
        foreach (Guid id in known)
            if (await store.FindAsync(id, cancellationToken) is { } record) yield return record;
    }

    private static async Task<byte[]> ReadKey(string? path, string error, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) throw new RotationPrerequisite(error);
        await using var input = File.OpenRead(path);
        if (input.Length is <= 0 or > 128 * 1024) throw new RotationPrerequisite(error);
        var key = new byte[input.Length];
        try { await input.ReadExactlyAsync(key, cancellationToken); return key; }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    private sealed class RotationPrerequisite(string message) : Exception(message);
}
