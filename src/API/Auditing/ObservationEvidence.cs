using System.Data;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hospital.Imaging;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

internal sealed record EvidenceSubmission(Guid EventId, Guid RequestId, DateTimeOffset RecordedAtUtc, string EventJson);
internal sealed record EvidenceReceipt(Guid EventId, string EventHash, DateTimeOffset AcknowledgedAtUtc, string KeyId, string Tag);

internal sealed class ReceiptWindow(CancellationToken token = default) : IDisposable
{
    private readonly CancellationTokenSource deadline = Start(token);
    public CancellationToken Token => deadline.Token;
    public bool RetryAvailable { get; private set; } = true;
    public string? Failure { get; set; }
    public void ConsumeRetry() => RetryAvailable = false;
    public void Dispose() => deadline.Dispose();

    private static CancellationTokenSource Start(CancellationToken token)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        source.CancelAfter(TimeSpan.FromSeconds(2));
        return source;
    }
}

internal interface IReceiptService
{
    Task SubmitAndVerifyAsync(EvidenceSubmission item, CancellationToken token);
}

internal sealed class ReceiptService(IHttpClientFactory clients) : IReceiptService
{
    public async Task SubmitAndVerifyAsync(EvidenceSubmission item, CancellationToken token)
    {
        using var http = clients.CreateClient(nameof(IReceiptService));
        using var response = await http.PostAsJsonAsync("events", item, token);
        response.EnsureSuccessStatusCode();
        var receipt = await response.Content.ReadFromJsonAsync<EvidenceReceipt>(token);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.EventJson)));
        if (receipt is null || receipt.EventId != item.EventId || receipt.EventHash != hash ||
            string.IsNullOrEmpty(receipt.Tag) || string.IsNullOrEmpty(receipt.KeyId))
            throw new InvalidDataException("Evidence receipt mismatch.");
        using var verification = await http.PostAsJsonAsync("receipts/verify",
            new { item.EventId, EventHash = hash, Receipt = receipt }, token);
        verification.EnsureSuccessStatusCode();
        if (verification.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidDataException("Unexpected receipt verification response.");
    }
}

internal interface IAuditJournal
{
    Task AppendAsync(EvidenceSubmission item, CancellationToken token);
    Task AcknowledgeAsync(Guid eventId, CancellationToken token);
    Task<PendingBatch> PendingAsync(Guid? after, CancellationToken token);
}

internal sealed record PendingBatch(List<EvidenceSubmission> Items, Guid? NextCursor);

internal sealed class AuditReplayProof(IDataProtectionProvider protection)
{
    private readonly IDataProtector protector = protection.CreateProtector("HospitalApi.ObservationAudit.Replay.v1");
    private static byte[] Fingerprint(EvidenceSubmission item) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item, JsonSerializerOptions.Web));

    private readonly IDataProtector openSummaryProtector = protection.CreateProtector("HospitalApi.ObservationAudit.OpenSummary.v1");
    private readonly IDataProtector checkpointProtector = protection.CreateProtector("HospitalApi.ObservationAudit.Checkpoint.v1");

    private static byte[]? OpenSummaryFingerprint(RateLimitSummaryWindow window)
    {
        if (window.EventId == Guid.Empty || window.IntervalStartUtc.Offset != TimeSpan.Zero ||
            window.IntervalEndUtc.Offset != TimeSpan.Zero || window.IntervalStartUtc >= window.IntervalEndUtc ||
            window.RejectedCount < 1) return null;
        string canonical = string.Join('\n', "open-summary-v1", window.EventId.ToString("D"),
            window.IntervalStartUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            window.IntervalEndUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            window.RejectedCount.ToString(CultureInfo.InvariantCulture));
        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
    }

    public byte[] SealOpenSummary(RateLimitSummaryWindow window) =>
        openSummaryProtector.Protect(OpenSummaryFingerprint(window)
            ?? throw new InvalidOperationException("Cannot seal invalid open summary window."));

    public bool MatchesOpenSummary(RateLimitSummaryWindow window, byte[]? proof)
    {
        if (proof is null || OpenSummaryFingerprint(window) is not { } expected) return false;
        try { return CryptographicOperations.FixedTimeEquals(expected, openSummaryProtector.Unprotect(proof)); }
        catch (CryptographicException) { return false; }
    }

    private static byte[] CheckpointFingerprint(EvidenceSubmission item, string checkpoint)
    {
        if (checkpoint is not ("journaled" or "evidence-acknowledged"))
            throw new ArgumentOutOfRangeException(nameof(checkpoint));
        byte[] itemHash = Fingerprint(item);
        byte[] tag = Encoding.UTF8.GetBytes($"checkpoint-v1\n{checkpoint}\n");
        return SHA256.HashData([.. tag, .. itemHash]);
    }

    public byte[] SealCheckpoint(EvidenceSubmission item, string checkpoint) =>
        checkpointProtector.Protect(CheckpointFingerprint(item, checkpoint));

    public bool MatchesCheckpoint(EvidenceSubmission item, string checkpoint, byte[]? proof)
    {
        if (proof is null || checkpoint is not ("journaled" or "evidence-acknowledged")) return false;
        try { return CryptographicOperations.FixedTimeEquals(CheckpointFingerprint(item, checkpoint), checkpointProtector.Unprotect(proof)); }
        catch (CryptographicException) { return false; }
    }

    public byte[] Seal(EvidenceSubmission item) => protector.Protect(Fingerprint(item));

    public bool Matches(EvidenceSubmission item, byte[] proof)
    {
        try { return CryptographicOperations.FixedTimeEquals(Fingerprint(item), protector.Unprotect(proof)); }
        catch (CryptographicException) { return false; }
    }
}

internal static class AuditSqlConnection
{
    internal static async Task<SqlConnection> OpenAsync(IConfiguration config, CancellationToken token)
    {
        var connection = new SqlConnection(config["HOSPITAL_DB_CONNECTION"]);
        try
        {
            await connection.OpenAsync(token);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}

[method: ActivatorUtilitiesConstructor]
internal sealed class SqlAuditJournal(IConfiguration config, IDataProtectionProvider protection, ILogger<SqlAuditJournal> logger) : IAuditJournal
{
    private readonly AuditReplayProof replay = new(protection);
    private readonly Func<CancellationToken, Task<SqlConnection>> connect = ct => AuditSqlConnection.OpenAsync(config, ct);

    internal SqlAuditJournal(IConfiguration config, IDataProtectionProvider protection, ILogger<SqlAuditJournal> logger,
        Func<CancellationToken, Task<SqlConnection>> connectionFactory) : this(config, protection, logger)
        => connect = connectionFactory;

    public async Task AppendAsync(EvidenceSubmission item, CancellationToken token)
    {
        await using var connection = await connect(token);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT dbo.ClinicalRecordAccessEvents(EventId,RequestId,RecordedAtUtc,EventJson,ReplayProof)
            SELECT @id,@request,@recorded,@json,@proof
            WHERE NOT EXISTS (SELECT 1 FROM dbo.ClinicalRecordAccessEvents WITH (UPDLOCK, HOLDLOCK) WHERE EventId=@id);
            """;
        cmd.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = item.EventId;
        cmd.Parameters.Add("@request", SqlDbType.UniqueIdentifier).Value = item.RequestId;
        cmd.Parameters.Add("@recorded", SqlDbType.DateTimeOffset).Value = item.RecordedAtUtc;
        cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = item.EventJson;
        cmd.Parameters.Add("@proof", SqlDbType.VarBinary, 1024).Value = replay.Seal(item);
        await cmd.ExecuteNonQueryAsync(token);
    }

    public async Task AcknowledgeAsync(Guid eventId, CancellationToken token)
    {
        await using var connection = await connect(token);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE dbo.ClinicalRecordAccessEvents SET EvidenceAcknowledged=1 WHERE EventId=@id";
        cmd.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = eventId;
        if (await cmd.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidOperationException("Hospital audit journal event was not found for acknowledgment.");
    }

    public async Task<PendingBatch> PendingAsync(Guid? after, CancellationToken token)
    {
        await using var connection = await connect(token);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT TOP (100) EventId,RequestId,RecordedAtUtc,EventJson,ReplayProof
            FROM dbo.ClinicalRecordAccessEvents
            WHERE EvidenceAcknowledged=0 AND (@after IS NULL OR EventId>@after) ORDER BY EventId;
            """;
        cmd.Parameters.Add("@after", SqlDbType.UniqueIdentifier).Value = (object?)after ?? DBNull.Value;
        using var reader = await cmd.ExecuteReaderAsync(token);
        var result = new List<EvidenceSubmission>();
        int scanned = 0;
        Guid? last = null;
        while (await reader.ReadAsync(token))
        {
            var item = new EvidenceSubmission(reader.GetGuid(0), reader.GetGuid(1), reader.GetDateTimeOffset(2), reader.GetString(3));
            // A SQL operator can change a pending row. Never attest to unsigned SQL data under HospitalApi's mTLS identity.
            if (!reader.IsDBNull(4) && replay.Matches(item, reader.GetFieldValue<byte[]>(4)))
                result.Add(item);
            else
                logger.LogError("Hospital audit replay proof is invalid for event {EventId}.", item.EventId);
            scanned++;
            last = item.EventId;
        }
        return new(result, scanned == 100 ? last : null);
    }
}

internal sealed class AuditDelivery(IReceiptService receipts, IAuditJournal journal, ILogger<AuditDelivery> logger,
    TimeProvider clock, OpsAlertQueue? alerts = null, TimeSpan? alertObserveTimeout = null)
{
    public static void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<IAuditJournal, SqlAuditJournal>();
        services.AddSingleton<IReceiptService, ReceiptService>();
        services.AddHttpClient(nameof(IReceiptService), http =>
        {
            http.BaseAddress = ImagingTransport.HttpsBase(config["Audit:EvidenceUrl"]);
            http.MaxResponseContentBufferSize = 8192;
            http.Timeout = Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(() => ImagingTransport.CreateHandler(
            ImagingTransport.LoadCertificate(config["Audit:CertificatePath"], config["Audit:CertificatePassword"], true),
            useProxy: false, trustedCaPath: config["Audit:TrustedCaPath"]));
        var options = RateLimitAuditOptions.From(config);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? alertsPath = config["Audit:Alerts:SpoolPath"];
        static string? LockPath(string? path) => string.IsNullOrWhiteSpace(path) ? null : path + ".lock";
        foreach (var path in new[] { config["Workflow:LocalPath"], options.SpoolPath, LockPath(options.SpoolPath),
            alertsPath, LockPath(alertsPath) })
            if (!string.IsNullOrWhiteSpace(path) && !paths.Add(Path.GetFullPath(path)))
                throw new InvalidOperationException("Workflow, rate-limit audit and operations alerts require separate files.");
        services.AddSingleton(options);
        services.AddSingleton<AuditReplayProof>();
        services.AddSingleton<EvidenceTrafficCoordinator>();
        services.AddSingleton<IEvidenceTrafficCoordinator>(sp => sp.GetRequiredService<EvidenceTrafficCoordinator>());
        if (options.SpoolPath is null)
            services.AddSingleton<IRateLimitAuditStore, SqlRateLimitAuditStore>();
        else
            services.AddSingleton<IRateLimitAuditStore, FileRateLimitAuditStore>();
        services.AddSingleton<RateLimitAuditBuffer>();
        services.AddSingleton<IRateLimitAuditBuffer>(sp => sp.GetRequiredService<RateLimitAuditBuffer>());
        services.AddSingleton<RateLimitAuditWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<RateLimitAuditWorker>());
        int alertTimeoutMs = config.GetValue("Audit:Alerts:ObserveTimeoutMs", 250);
        if (alertTimeoutMs <= 0) throw new InvalidOperationException("Alert observation timeout must be positive.");
        services.AddTransient(sp => new AuditDelivery(sp.GetRequiredService<IReceiptService>(),
            sp.GetRequiredService<IAuditJournal>(), sp.GetRequiredService<ILogger<AuditDelivery>>(),
            sp.GetRequiredService<TimeProvider>(), sp.GetService<OpsAlertQueue>(), TimeSpan.FromMilliseconds(alertTimeoutMs)));
        services.AddSingleton<AuditReplayWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<AuditReplayWorker>());
        if (config.GetValue<bool>("Audit:Alerts:Enabled"))
        {
            services.AddSingleton(sp => new OpsAlertQueue(
                config["Audit:Alerts:SpoolPath"] ?? throw new InvalidOperationException("Set a private operations alert spool path."),
                config["Audit:Alerts:Environment"] ?? throw new InvalidOperationException("Set the alert environment label."),
                sp.GetRequiredService<TimeProvider>()));
            services.AddHttpClient("MistralOps", client => client.MaxResponseContentBufferSize = 32768)
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            services.AddSingleton<IOperationsReview, MistralOperationsReview>();
            services.AddSingleton<IOperationsMail, SmtpOperationsMail>();
            services.AddHostedService<OperationsAlertWorker>();
        }
    }

    public async Task<bool> DeliverAsync(EvidenceSubmission item, ReceiptWindow window)
    {
        // A database outage cannot cancel an independent receipt, and a receipt outage must leave a retryable SQL row.
        var local = JournalAsync(item.RequestId, "journal_append", token => journal.AppendAsync(item, token), window.Token);
        bool accepted = await SendAsync(item, window);
        if (await local && accepted)
            await JournalAsync(item.RequestId, "journal_acknowledge", token => journal.AcknowledgeAsync(item.EventId, token), window.Token);
        return accepted;
    }

    internal async Task<bool> JournalAsync(Guid requestId, string operation, Func<CancellationToken, Task> write, CancellationToken deadline)
    {
        try { await write(deadline); }
        catch (Exception ex)
        {
            logger.LogError("Hospital audit journal unavailable. Failure {Failure}", ex.GetType().Name);
            await Observe(operation, "hospital_journal_unavailable", requestId);
            return false;
        }
        await Observe(operation, null, requestId);
        return true;
    }

    internal async Task Observe(string operation, string? failure, Guid request)
    {
        if (alerts is null) return;
        using var timeout = new CancellationTokenSource(alertObserveTimeout ?? TimeSpan.FromMilliseconds(250));
        try
        {
            var observedAt = clock.GetUtcNow();
            var token = timeout.Token;
            var task = Task.Run(() => alerts.Observe(operation, failure, request, observedAt, token), token);
            _ = task.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            await task.WaitAsync(token);
        }
        catch (Exception ex)
        { logger.LogError("Operations alert outbox failure ({Failure})", ex.GetType().Name); }
    }

    public async Task<bool> SendAsync(EvidenceSubmission item, ReceiptWindow window)
    {
        // A successful outcome submission cannot close an incident affecting the decision operation.
        using var payload = JsonDocument.Parse(item.EventJson);
        var operation = payload.RootElement.GetProperty("eventType").GetString() switch
        {
            "outcome" => "outcome",
            "rate_limit_summary" => "rate_limit_summary",
            _ => "decision"
        };
        while (!window.Token.IsCancellationRequested)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(window.Token);
            if (window.RetryAvailable) timeout.CancelAfter(TimeSpan.FromSeconds(1));
            try
            {
                await receipts.SubmitAndVerifyAsync(item, timeout.Token);
                await Observe(operation, null, item.RequestId);
                return true;
            }
            catch (OperationCanceledException) when (window.RetryAvailable && !window.Token.IsCancellationRequested)
            { window.ConsumeRetry(); }
            catch (HttpRequestException ex) when (window.RetryAvailable && !window.Token.IsCancellationRequested &&
                (ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError ||
                 ex.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway))
            { window.ConsumeRetry(); }
            catch (Exception ex)
            {
                window.Failure = ex switch
                {
                    OperationCanceledException => "receipt_timeout",
                    HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "evidence_tls_failed",
                    HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "evidence_identity_rejected",
                    HttpRequestException { StatusCode: HttpStatusCode.UnprocessableEntity } or InvalidDataException or JsonException => "receipt_invalid",
                    HttpRequestException { StatusCode: HttpStatusCode.Conflict } => "event_id_conflict",
                    _ => "evidence_unavailable"
                };
                logger.LogError("Independent evidence unavailable. Failure {Failure}", window.Failure);
                await Observe(operation, window.Failure, item.RequestId);
                return false;
            }
        }
        window.Failure = "receipt_timeout";
        logger.LogError("Independent evidence deadline expired.");
        await Observe(operation, window.Failure, item.RequestId);
        return false;
    }
}

internal sealed class AuditReplayWorker(IServiceProvider services, ILogger<AuditReplayWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        Guid? after = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
                after = await ReplayOnceAsync(after, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            { logger.LogError("Evidence reconciliation failed. Failure {Failure}", ex.GetType().Name); }
        }
    }

    internal async Task<Guid?> ReplayOnceAsync(Guid? after, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var journal = scope.ServiceProvider.GetRequiredService<IAuditJournal>();
        var delivery = scope.ServiceProvider.GetRequiredService<AuditDelivery>();
        var traffic = scope.ServiceProvider.GetService<IEvidenceTrafficCoordinator>();
        var batch = await journal.PendingAsync(after, ct);
        foreach (var item in batch.Items)
        {
            using var slot = traffic is null ? null : await traffic.AcquireBackgroundSlotAsync(ct);
            using var deadline = new ReceiptWindow(ct);
            if (await delivery.SendAsync(item, deadline))
                await journal.AcknowledgeAsync(item.EventId, ct);
        }
        return batch.NextCursor;
    }
}
