using System.Collections.Concurrent;
using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

internal sealed record RateLimitAuditOptions(int MaxIndividualQueueDepth, TimeSpan SummaryInterval,
    TimeSpan WorkerPollInterval, TimeSpan CaptureTimeout, string? SpoolPath, TimeSpan OutcomeGracePeriod, Guid ProcessInstanceId)
{
    public static RateLimitAuditOptions From(IConfiguration config)
    {
        var settings = config.GetSection("Audit:RateLimit");
        int depth = settings.GetValue("MaxQueueDepth", 128);
        int interval = settings.GetValue("SummaryIntervalSeconds", 60);
        int timeout = settings.GetValue("CaptureTimeoutMs", 1000);
        int grace = settings.GetValue("OutcomeGraceSeconds", 15);
        if (grace <= 0 || depth is < 1 or > 4096 || interval <= 0 || timeout <= 0)
            throw new InvalidOperationException("Invalid rate-limit audit capacity, interval or capture timeout.");
        string? path = settings["SpoolPath"];
        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(config["HOSPITAL_DB_CONNECTION"]) &&
            !string.IsNullOrWhiteSpace(config["Workflow:LocalPath"]))
            path = Path.GetFullPath(config["Workflow:LocalPath"]!) + ".rate-limit-audit.json";
        return new(depth, TimeSpan.FromSeconds(interval), TimeSpan.FromMilliseconds(Math.Max(10,
            settings.GetValue("WorkerPollMs", 200))), TimeSpan.FromMilliseconds(timeout),
            string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path), TimeSpan.FromSeconds(grace), Guid.NewGuid());
    }
}

internal sealed class EvidenceTrafficCoordinator : IEvidenceTrafficCoordinator, IDisposable
{
    private readonly object gate = new();
    private readonly SemaphoreSlim backgroundSlot = new(1, 1);
    private int active;
    private TaskCompletionSource idle = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public EvidenceTrafficCoordinator() => idle.SetResult();
    public bool HasForegroundActivity => Volatile.Read(ref active) > 0;

    public IDisposable BeginForegroundRead()
    {
        lock (gate)
        {
            if (active++ == 0) idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        return new Lease(() =>
        {
            lock (gate)
            {
                if (--active == 0) idle.TrySetResult();
            }
        });
    }

    public async Task<IDisposable> AcquireBackgroundSlotAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task available;
            lock (gate) available = idle.Task;
            await available.WaitAsync(cancellationToken);
            await backgroundSlot.WaitAsync(cancellationToken);
            lock (gate)
            {
                if (active == 0) return new Lease(() => backgroundSlot.Release());
            }
            backgroundSlot.Release();
        }
    }

    private sealed class Lease(Action release) : IDisposable
    {
        private Action? action = release;
        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }

    public void Dispose() => backgroundSlot.Dispose();
}

internal sealed record QueuedAuditEvent(EvidenceSubmission Submission, byte[] Proof,
    bool Journaled = false, bool EvidenceAcknowledged = false, byte[]? JournaledProof = null, byte[]? AcknowledgedProof = null)
{
    public static QueuedAuditEvent Seal(EvidenceSubmission item, AuditReplayProof replay) => new(item, replay.Seal(item));
    public bool HasJournalCheckpoint(AuditReplayProof replay) =>
        Journaled && replay.MatchesCheckpoint(Submission, "journaled", JournaledProof);
    public bool HasAcknowledgment(AuditReplayProof replay) =>
        EvidenceAcknowledged && replay.MatchesCheckpoint(Submission, "evidence-acknowledged", AcknowledgedProof);
    public bool Complete(AuditReplayProof replay) =>
        Proof is not null && replay.Matches(Submission, Proof) && HasJournalCheckpoint(replay) && HasAcknowledgment(replay);

    public QueuedAuditEvent Mark(AuditReplayProof replay, bool acknowledged)
    {
        if (Proof is null || !replay.Matches(Submission, Proof) || (acknowledged && !HasJournalCheckpoint(replay)))
            throw new InvalidOperationException("Invalid rate-limit audit proof at checkpoint.");
        if (acknowledged)
            return this with { EvidenceAcknowledged = true, AcknowledgedProof = replay.SealCheckpoint(Submission, "evidence-acknowledged") };
        bool validAck = HasAcknowledgment(replay);
        return this with { Journaled = true, JournaledProof = replay.SealCheckpoint(Submission, "journaled"),
            EvidenceAcknowledged = validAck, AcknowledgedProof = validAck ? AcknowledgedProof : null };
    }
}

internal sealed record QueuedRejection(QueuedAuditEvent Decision, QueuedAuditEvent? Outcome, Guid ProcessInstanceId,
    DateTimeOffset? OwnerLeaseExpiresUtc = null)
{
    public static QueuedRejection Create(RateLimitRejectionRequest request, AuditReplayProof replay, Guid processInstanceId) =>
        new(QueuedAuditEvent.Seal(AuditEventFactory.CreateRateLimitDecision(request, Guid.NewGuid()), replay), null, processInstanceId);

    public bool Orphaned(RateLimitAuditOptions options, DateTimeOffset now) =>
        ProcessInstanceId != options.ProcessInstanceId &&
        (options.SpoolPath is not null || ((OwnerLeaseExpiresUtc is null || OwnerLeaseExpiresUtc <= now) &&
            now - Decision.Submission.RecordedAtUtc >= options.OutcomeGracePeriod));

    public OutcomeRecordStatus AttachmentStatus(EvidenceSubmission outcome) =>
        Outcome is null ? OutcomeRecordStatus.Attached :
        Outcome.Submission.EventId == outcome.EventId ? OutcomeRecordStatus.AlreadyAttached :
        throw new InvalidOperationException("A different outcome is already attached.");

    public QueuedAuditEvent SealOutcome(EvidenceSubmission outcome, AuditReplayProof replay)
    {
        if (Outcome is not null || Decision.Submission.RequestId != outcome.RequestId ||
            Decision.Proof is null || !replay.Matches(Decision.Submission, Decision.Proof))
            throw new InvalidOperationException("Cannot attach outcome to rate-limit decision.");
        return QueuedAuditEvent.Seal(outcome with { RecordedAtUtc = outcome.RecordedAtUtc.ToUniversalTime() }, replay);
    }
}

internal sealed record OverflowSummary(RateLimitSummaryWindow Window, string Status, QueuedAuditEvent? Delivery = null, byte[]? OpenProof = null)
{
    public static RateLimitSummaryWindow NewWindow(DateTimeOffset at, TimeSpan interval)
    {
        long startTicks = at.UtcTicks / interval.Ticks * interval.Ticks;
        var start = new DateTimeOffset(startTicks, TimeSpan.Zero);
        return new(Guid.NewGuid(), start, start + interval, 1);
    }

    public OverflowSummary Close(DateTimeOffset now, AuditReplayProof replay)
    {
        var window = Window with { RecordedAtUtc = now.ToUniversalTime() };
        var item = AuditEventFactory.CreateRateLimitSummary(window.EventId, window.RecordedAtUtc.Value,
            window.IntervalStartUtc, window.IntervalEndUtc, window.RejectedCount);
        return new(window, "closed", QueuedAuditEvent.Seal(item, replay));
    }
}

internal sealed record RateLimitAuditSnapshot(List<QueuedRejection> Individuals, List<OverflowSummary> Summaries);
internal enum OutcomeRecordStatus { Attached, AlreadyAttached, DecisionNotFound }
internal enum RateLimitPart { Decision, Outcome, Summary }

internal interface IRateLimitAuditStore
{
    Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct);
    Task RenewOwnerLeaseAsync(DateTimeOffset nowUtc, CancellationToken ct);
    Task<OutcomeRecordStatus> RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct);
    Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct);
    Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct);
    Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct);
    Task CompleteAsync(Guid rowId, bool summary, CancellationToken ct);
}

internal sealed class FileRateLimitAuditStore : IRateLimitAuditStore, IDisposable
{
    private readonly RateLimitAuditOptions options;
    private readonly AuditReplayProof replay;
    private readonly FileStream? owner;
    private readonly ILogger<FileRateLimitAuditStore>? logger;
    internal FileWorkflowStore? BackingFileStore => store as FileWorkflowStore;
    private readonly IWorkflowStore store;
    private const string Bucket = "rate-limit-audit-v2";
    private readonly ConcurrentDictionary<Guid, long> openHighWater = new();
    private readonly SemaphoreSlim fileGate = new(1);
    private bool migrationChecked;

    private sealed class SpoolBucket
    {
        public int FormatVersion { get; set; } = 2;
        public bool LegacyMigrated { get; set; }
        public List<JsonElement> Individuals { get; set; } = [];
        public List<JsonElement> Summaries { get; set; } = [];
        public List<JsonElement> Quarantined { get; set; } = [];
    }

    public FileRateLimitAuditStore(RateLimitAuditOptions options, AuditReplayProof replay, ILogger<FileRateLimitAuditStore>? logger = null)
    {
        this.logger = logger;
        this.options = options;
        this.replay = replay;
        string path = options.SpoolPath!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        owner = new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        store = new FileWorkflowStore(path);
    }

    internal FileRateLimitAuditStore(RateLimitAuditOptions options, AuditReplayProof replay, IWorkflowStore store,
        ILogger<FileRateLimitAuditStore>? logger = null)
    {
        this.options = options;
        this.replay = replay;
        this.store = store;
        this.logger = logger;
    }

    public Task RenewOwnerLeaseAsync(DateTimeOffset nowUtc, CancellationToken ct) => Task.CompletedTask;

    private static JsonElement Encode<T>(T value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);

    private static byte[]? Proof(JsonElement row, string name, bool required = false)
    {
        if (row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
        {
            string encoded = value.GetString()!;
            var bytes = new byte[encoded.Length];
            if (Convert.TryFromBase64String(encoded, bytes, out int length)) return bytes[..length];
        }
        if (required) throw new JsonException($"Invalid {name}.");
        return null;
    }

    private static QueuedAuditEvent Event(JsonElement row, bool checkpoints = true)
    {
        var data = row.GetProperty("submission");
        var submission = new EvidenceSubmission(data.GetProperty("eventId").GetGuid(), data.GetProperty("requestId").GetGuid(),
            data.GetProperty("recordedAtUtc").GetDateTimeOffset(), data.GetProperty("eventJson").GetString() ?? throw new JsonException());
        bool Flag(string name) => checkpoints && row.TryGetProperty(name, out var flag) && flag.GetBoolean();
        return new(submission, Proof(row, "proof", true)!, Flag("journaled"), Flag("evidenceAcknowledged"),
            checkpoints ? Proof(row, "journaledProof") : null, checkpoints ? Proof(row, "acknowledgedProof") : null);
    }

    private static QueuedAuditEvent? OptionalEvent(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? Event(value) : null;

    private static QueuedRejection Individual(JsonElement row) => new(Event(row.GetProperty("decision")),
        OptionalEvent(row, "outcome"), row.GetProperty("processInstanceId").GetGuid());

    private OverflowSummary Summary(JsonElement row, SpoolBucket bucket)
    {
        var data = row.GetProperty("window");
        var window = new RateLimitSummaryWindow(data.GetProperty("eventId").GetGuid(),
            data.GetProperty("intervalStartUtc").GetDateTimeOffset(), data.GetProperty("intervalEndUtc").GetDateTimeOffset(),
            data.GetProperty("rejectedCount").GetInt64(), data.TryGetProperty("recordedAtUtc", out var at) &&
                at.ValueKind != JsonValueKind.Null ? at.GetDateTimeOffset() : null);
        string? status = row.GetProperty("status").GetString();
        if (status is not ("open" or "closed" or "tampered")) throw new JsonException("Invalid summary status.");
        var delivery = status == "closed" ? Event(row.GetProperty("delivery")) : null;
        if (status == "open" && (!row.TryGetProperty("openProof", out var proof) || proof.ValueKind == JsonValueKind.Null))
        {
            bucket.Quarantined.Add(row);
            return Quarantine(new(window, status));
        }
        return new(window, status, delivery, Proof(row, "openProof", status == "open"));
    }

    private static bool Malformed(Exception ex) =>
        ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException;

    private List<T> Decode<T>(List<JsonElement> rows, Func<JsonElement, T> parse, SpoolBucket bucket)
    {
        List<T> result = [];
        foreach (var row in rows)
        {
            try { result.Add(parse(row)); }
            catch (Exception ex) when (Malformed(ex))
            {
                bucket.Quarantined.Add(row);
                logger?.LogError("Quarantined malformed rate-limit {RowType} row", typeof(T).Name);
            }
        }
        return result;
    }

    private void Migrate(JsonElement raw, RateLimitAuditSnapshot state, SpoolBucket bucket)
    {
        bucket.Quarantined.Add(Encode(new { kind = "legacy_rate_limit_audit", raw }));
        logger?.LogError("Quarantined legacy rate-limit audit spool for investigation");
        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("individuals", out var rows) ||
            rows.ValueKind != JsonValueKind.Array) return;
        var known = state.Individuals.Select(i => i.Decision.Submission.EventId).ToHashSet();
        foreach (var row in rows.EnumerateArray())
        {
            try
            {
                var decision = Event(row.GetProperty("decision"), checkpoints: false);
                if (!replay.Matches(decision.Submission, decision.Proof)) continue;
                using var payload = JsonDocument.Parse(decision.Submission.EventJson);
                if (payload.RootElement.GetProperty("eventType").GetString() == "decision" &&
                    payload.RootElement.GetProperty("stage").GetString() == "rate_limited" && known.Add(decision.Submission.EventId))
                    state.Individuals.Add(new(decision, null, Guid.Empty));
            }
            catch (Exception ex) when (Malformed(ex)) { /* The raw legacy row remains in quarantine. */ }
        }
    }

    private async Task<T> ChangeAsync<T>(Func<RateLimitAuditSnapshot, (RateLimitAuditSnapshot? State, T Result)> change,
        CancellationToken ct)
    {
        await fileGate.WaitAsync(ct);
        try
        {
            using var legacy = migrationChecked ? null : await store.ReadAsync<JsonDocument>("rate-limit-audit", ct);
            List<OverflowSummary>? committed = null;
            var result = await store.ChangeAsync<SpoolBucket, T>(Bucket, previous =>
            {
                var bucket = previous ?? new();
                int before = bucket.Quarantined.Count;
                var state = new RateLimitAuditSnapshot(Decode(bucket.Individuals, Individual, bucket),
                    Decode(bucket.Summaries, row => Summary(row, bucket), bucket));
                bool migrate = !bucket.LegacyMigrated && legacy is not null;
                if (migrate) Migrate(legacy!.RootElement, state, bucket);
                var (updated, value) = change(state);
                if (updated is null && before == bucket.Quarantined.Count && !migrate) return (null, value);
                bucket.LegacyMigrated = true;
                bucket.Individuals = state.Individuals.Select(Encode).ToList();
                bucket.Summaries = state.Summaries.Select(Encode).ToList();
                committed = state.Summaries;
                return (bucket, value);
            }, ct);
            migrationChecked = true;
            if (committed is not null)
                foreach (var summary in committed)
                    if (summary.Status == "open" && replay.MatchesOpenSummary(summary.Window, summary.OpenProof))
                        Observe(summary.Window);
                    else if (summary.Status != "open") openHighWater.TryRemove(summary.Window.EventId, out _);
            return result;
        }
        finally { fileGate.Release(); }
    }

    internal async Task<IReadOnlyList<JsonElement>> ReadQuarantinedAsync(CancellationToken ct)
    {
        await ReadSnapshotAsync(ct);
        return (await store.ReadAsync<SpoolBucket>(Bucket, ct))?.Quarantined ?? [];
    }

    public Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct) =>
        ChangeAsync(state => ((RateLimitAuditSnapshot?)null, state), ct);

    private long Observe(RateLimitSummaryWindow window) =>
        openHighWater.AddOrUpdate(window.EventId, window.RejectedCount, (_, previous) => Math.Max(previous, window.RejectedCount));

    private bool ValidOpen(OverflowSummary row) =>
        replay.MatchesOpenSummary(row.Window, row.OpenProof) && Observe(row.Window) == row.Window.RejectedCount;

    public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct) =>
        ChangeAsync<RateLimitCaptureResult>(state =>
        {
            if (state.Individuals.Count < options.MaxIndividualQueueDepth)
            {
                var item = QueuedRejection.Create(rejection, replay, options.ProcessInstanceId);
                state.Individuals.Add(item);
                return (state, new(RateLimitCaptureStatus.QueuedIndividual, item.Decision.Submission.EventId));
            }

            var window = OverflowSummary.NewWindow(rejection.RecordedAtUtc, options.SummaryInterval);
            int index = state.Summaries.FindIndex(s => s.Status == "open" &&
                s.Window.IntervalStartUtc == window.IntervalStartUtc && s.Window.IntervalEndUtc == window.IntervalEndUtc);
            if (index >= 0)
            {
                var existing = state.Summaries[index];
                if (ValidOpen(existing))
                {
                    window = existing.Window with { RejectedCount = checked(existing.Window.RejectedCount + 1) };
                    state.Summaries[index] = new(window, "open", OpenProof: replay.SealOpenSummary(window));
                    return (state, new(RateLimitCaptureStatus.AggregatedOverflow, SummaryEventId: window.EventId));
                }
                state.Summaries[index] = Quarantine(existing);
            }
            state.Summaries.Add(new(window, "open", OpenProof: replay.SealOpenSummary(window)));
            return (state, new(RateLimitCaptureStatus.AggregatedOverflow, SummaryEventId: window.EventId));
        }, ct);

    private OverflowSummary Quarantine(OverflowSummary summary)
    {
        logger?.LogError("Invalid open rate-limit summary proof or count for row {RowId}", summary.Window.EventId);
        return summary with { Status = "tampered" };
    }

    public Task<OutcomeRecordStatus> RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct) =>
        ChangeAsync<OutcomeRecordStatus>(state =>
        {
            int index = state.Individuals.FindIndex(i => i.Decision.Submission.EventId == decisionEventId);
            if (index < 0) return (null, OutcomeRecordStatus.DecisionNotFound);
            var item = state.Individuals[index];
            var status = item.AttachmentStatus(outcome);
            if (status == OutcomeRecordStatus.AlreadyAttached) return (null, status);
            state.Individuals[index] = item with { Outcome = item.SealOutcome(outcome, replay) };
            return (state, status);
        }, ct);

    public Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct) =>
        ChangeAsync<bool>(state =>
        {
            bool changed = false;
            for (int i = 0; i < state.Summaries.Count; i++)
            {
                var summary = state.Summaries[i];
                if (summary.Status != "open") continue;
                if (!ValidOpen(summary))
                    state.Summaries[i] = Quarantine(summary);
                else if (summary.Window.IntervalEndUtc <= nowUtc)
                    state.Summaries[i] = summary.Close(nowUtc, replay);
                else continue;
                changed = true;
            }
            return (changed ? state : null, changed);
        }, ct);

    public Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct) =>
        ChangeAsync<bool>(state =>
        {
            if (part == RateLimitPart.Summary)
            {
                int index = state.Summaries.FindIndex(s => s.Window.EventId == rowId && s.Status == "closed");
                if (index < 0) return (null, false);
                var summary = state.Summaries[index];
                var current = summary.Delivery!;
                state.Summaries[index] = summary with { Delivery = current.Mark(replay, acknowledged) };
            }
            else
            {
                int index = state.Individuals.FindIndex(i => i.Decision.Submission.EventId == rowId);
                if (index < 0) return (null, false);
                var item = state.Individuals[index];
                var updated = part == RateLimitPart.Decision ? item.Decision : item.Outcome;
                if (updated is null) return (null, false);
                updated = updated.Mark(replay, acknowledged);
                item = part == RateLimitPart.Decision ? item with { Decision = updated } : item with { Outcome = updated };
                state.Individuals[index] = item;
            }
            return (state, true);
        }, ct);

    public Task CompleteAsync(Guid rowId, bool summary, CancellationToken ct) =>
        ChangeAsync<bool>(state =>
        {
            int removed = summary
                ? state.Summaries.RemoveAll(s => s.Window.EventId == rowId && s.Status == "closed" && s.Delivery?.Complete(replay) == true)
                : state.Individuals.RemoveAll(i => i.Decision.Submission.EventId == rowId &&
                    i.Decision.Complete(replay) && (i.Outcome?.Complete(replay) ?? i.ProcessInstanceId != options.ProcessInstanceId));
            return (removed > 0 ? state : null, removed > 0);
        }, ct);

    public void Dispose()
    {
        fileGate.Dispose();
        if (owner is not null)
        {
            BackingFileStore?.Dispose();
            owner.Dispose();
        }
    }
}

[method: ActivatorUtilitiesConstructor]
internal sealed class SqlRateLimitAuditStore(IConfiguration config, RateLimitAuditOptions options, AuditReplayProof replay,
    TimeProvider? clock = null, ILogger<SqlRateLimitAuditStore>? logger = null)
    : IRateLimitAuditStore
{
    private readonly ConcurrentDictionary<Guid, long> openHighWater = new();
    private readonly Func<CancellationToken, Task<SqlConnection>> connect = ct => AuditSqlConnection.OpenAsync(config, ct);
    internal Func<Task>? OnAfterCommitForTests { get; set; }

    internal SqlRateLimitAuditStore(IConfiguration config, RateLimitAuditOptions options, AuditReplayProof replay,
        TimeProvider? clock, ILogger<SqlRateLimitAuditStore>? logger, Func<CancellationToken, Task<SqlConnection>> connectionFactory)
        : this(config, options, replay, clock, logger) => connect = connectionFactory;

    private long Observe(RateLimitSummaryWindow window) =>
        openHighWater.AddOrUpdate(window.EventId, window.RejectedCount, (_, previous) => Math.Max(previous, window.RejectedCount));

    private bool ValidOpen(OverflowSummary row) =>
        replay.MatchesOpenSummary(row.Window, row.OpenProof) && Observe(row.Window) == row.Window.RejectedCount;

    private async Task<T> InTransaction<T>(Func<SqlCommand, Task<T>> action, CancellationToken ct,
        bool enforceCaptureTimeout = false, Action<T>? committing = null)
    {
        await using var connection = await connect(ct);
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        int lockTimeout = enforceCaptureTimeout ? (int)Math.Clamp(options.CaptureTimeout.TotalMilliseconds, 1, 5000) : 5000;
        cmd.CommandTimeout = enforceCaptureTimeout ? (lockTimeout + 999) / 1000 + 1 : 30;
        cmd.Parameters.AddWithValue("@lockMs", lockTimeout);
        cmd.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource='HospitalApi.RateLimitAudit.v1',
                @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=@lockMs;
            IF @result < 0 THROW 51000, 'Rate-limit audit lock unavailable.', 1;
            """;
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
        var result = await action(cmd);
        ct.ThrowIfCancellationRequested();
        committing?.Invoke(result);
        await tx.CommitAsync(CancellationToken.None);
        if (OnAfterCommitForTests is { } hook) await hook();
        return result;
    }

    public Task RenewOwnerLeaseAsync(DateTimeOffset nowUtc, CancellationToken ct) =>
        InTransaction(cmd => RenewLease(cmd, nowUtc, ct), ct);

    private Task<int> RenewLease(SqlCommand cmd, DateTimeOffset nowUtc, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = """
            UPDATE dbo.RateLimitAuditOwners SET LeaseExpiresUtc=@expires WHERE ProcessInstanceId=@owner;
            IF @@ROWCOUNT=0 INSERT dbo.RateLimitAuditOwners(ProcessInstanceId, LeaseExpiresUtc) VALUES(@owner, @expires);
            """;
        cmd.Parameters.AddWithValue("@expires", nowUtc.ToUniversalTime() + options.OutcomeGracePeriod);
        cmd.Parameters.AddWithValue("@owner", options.ProcessInstanceId);
        return cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct)
    {
        Guid token = Guid.Empty;
        RateLimitCaptureResult? committing = null;
        RateLimitSummaryWindow? sealedWindow = null;
        Guid? quarantined = null;
        async Task<RateLimitCaptureResult> Capture(SqlCommand cmd)
        {
            cmd.CommandText = "SELECT COUNT_BIG(*) FROM dbo.RateLimitRejectionQueue";
            if ((long)(await cmd.ExecuteScalarAsync(ct))! < options.MaxIndividualQueueDepth)
            {
                var item = QueuedRejection.Create(rejection, replay, options.ProcessInstanceId);
                await RenewLease(cmd, (clock ?? TimeProvider.System).GetUtcNow(), ct);
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    INSERT dbo.RateLimitRejectionQueue(DecisionEventId, ProcessInstanceId, RequestId, RecordedAtUtc,
                        DecisionJson, DecisionProof) VALUES(@id, @process, @request, @recorded, @json, @proof);
                    """;
                cmd.Parameters.AddWithValue("@id", item.Decision.Submission.EventId);
                cmd.Parameters.AddWithValue("@process", item.ProcessInstanceId);
                cmd.Parameters.AddWithValue("@request", rejection.RequestId);
                cmd.Parameters.AddWithValue("@recorded", item.Decision.Submission.RecordedAtUtc);
                cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = item.Decision.Submission.EventJson;
                cmd.Parameters.Add("@proof", SqlDbType.VarBinary, 1024).Value = item.Decision.Proof;
                await cmd.ExecuteNonQueryAsync(ct);
                return new(RateLimitCaptureStatus.QueuedIndividual, item.Decision.Submission.EventId);
            }

            var window = OverflowSummary.NewWindow(rejection.RecordedAtUtc, options.SummaryInterval);
            cmd.Parameters.Clear();
            cmd.CommandText = SelectSummaries + " WHERE Status='open' AND IntervalStartUtc=@start AND IntervalEndUtc=@end";
            cmd.Parameters.AddWithValue("@start", window.IntervalStartUtc);
            cmd.Parameters.AddWithValue("@end", window.IntervalEndUtc);
            var existing = (await ReadSummaries(cmd, ct)).SingleOrDefault();
            if (existing is not null && !ValidOpen(existing))
            {
                await Quarantine(cmd, existing.Window.EventId, ct);
                quarantined = existing.Window.EventId;
                existing = null;
            }
            cmd.Parameters.Clear();
            if (existing is null)
            {
                cmd.CommandText = """
                    INSERT dbo.RateLimitOverflowSummaries(EventId, IntervalStartUtc, IntervalEndUtc, RejectedCount, Status, OpenProof)
                    VALUES(@id, @start, @end, @count, 'open', @proof)
                    """;
                cmd.Parameters.AddWithValue("@start", window.IntervalStartUtc);
                cmd.Parameters.AddWithValue("@end", window.IntervalEndUtc);
            }
            else
            {
                window = existing.Window with { RejectedCount = checked(existing.Window.RejectedCount + 1) };
                cmd.CommandText = "UPDATE dbo.RateLimitOverflowSummaries SET RejectedCount=@count, OpenProof=@proof WHERE EventId=@id AND Status='open'";
            }
            cmd.Parameters.AddWithValue("@id", window.EventId);
            cmd.Parameters.AddWithValue("@count", window.RejectedCount);
            cmd.Parameters.Add("@proof", SqlDbType.VarBinary, 1024).Value = replay.SealOpenSummary(window);
            await cmd.ExecuteNonQueryAsync(ct);
            sealedWindow = window;
            token = Guid.NewGuid();
            cmd.Parameters.Clear();
            cmd.CommandText = """
                DECLARE @seq bigint = ISNULL((SELECT MAX(Sequence) FROM dbo.RateLimitCommitSlots), 0) + 1;
                DECLARE @slot smallint = CAST(@seq % 1024 AS smallint);
                UPDATE dbo.RateLimitCommitSlots SET Sequence=@seq, CommitToken=@token, RecordedAtUtc=@now WHERE Slot=@slot;
                IF @@ROWCOUNT=0 INSERT dbo.RateLimitCommitSlots(Slot, Sequence, CommitToken, RecordedAtUtc)
                    VALUES(@slot, @seq, @token, @now);
                """;
            cmd.Parameters.AddWithValue("@token", token);
            cmd.Parameters.AddWithValue("@now", rejection.RecordedAtUtc.ToUniversalTime());
            await cmd.ExecuteNonQueryAsync(ct);
            return new(RateLimitCaptureStatus.AggregatedOverflow, SummaryEventId: window.EventId);
        }

        RateLimitCaptureResult result;
        try
        {
            result = await InTransaction(Capture, ct, enforceCaptureTimeout: true, committing: value => committing = value);
        }
        catch (Exception) when (committing is not null)
        {
            if (!await TryReconcileCaptureAsync(committing, token))
            {
                logger?.LogError("Unable to confirm indeterminate rate-limit capture commit");
                throw;
            }
            result = committing;
        }
        if (quarantined is Guid id) openHighWater.TryRemove(id, out _);
        if (sealedWindow is not null) Observe(sealedWindow);
        return result;
    }

    private async Task<bool> TryReconcileCaptureAsync(RateLimitCaptureResult result, Guid token)
    {
        using var timeout = new CancellationTokenSource(options.CaptureTimeout);
        try
        {
            await using var connection = await connect(timeout.Token);
            using var cmd = connection.CreateCommand();
            cmd.CommandText = result.DecisionEventId.HasValue ? """
                SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.RateLimitRejectionQueue WHERE DecisionEventId=@id)
                    OR EXISTS (SELECT 1 FROM dbo.ClinicalRecordAccessEvents WHERE EventId=@id) THEN 1 ELSE 0 END
                """ : "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.RateLimitCommitSlots WHERE CommitToken=@id) THEN 1 ELSE 0 END";
            cmd.Parameters.AddWithValue("@id", result.DecisionEventId ?? token);
            return (int)(await cmd.ExecuteScalarAsync(timeout.Token))! == 1;
        }
        catch (Exception ex)
        {
            logger?.LogError("Rate-limit capture commit probe failed ({Failure})", ex.GetType().Name);
            return false;
        }
    }

    private async Task Quarantine(SqlCommand cmd, Guid id, CancellationToken ct)
    {
        logger?.LogError("Invalid open rate-limit summary proof or count for row {RowId}", id);
        cmd.Parameters.Clear();
        cmd.CommandText = "UPDATE dbo.RateLimitOverflowSummaries SET Status='tampered' WHERE EventId=@id AND Status='open'";
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private const string SelectSummaries = """
        SELECT EventId, IntervalStartUtc, IntervalEndUtc, RejectedCount, Status, RecordedAtUtc, EventJson,
            ReplayProof, Journaled, EvidenceAcknowledged, JournaledProof, AcknowledgedProof, OpenProof FROM dbo.RateLimitOverflowSummaries
        """;

    private static async Task<List<OverflowSummary>> ReadSummaries(SqlCommand cmd, CancellationToken ct)
    {
        var result = new List<OverflowSummary>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var window = new RateLimitSummaryWindow(reader.GetGuid(0), reader.GetDateTimeOffset(1),
                reader.GetDateTimeOffset(2), reader.GetInt64(3), reader.IsDBNull(5) ? null : reader.GetDateTimeOffset(5));
            QueuedAuditEvent? delivery = null;
            if (window.RecordedAtUtc is { } recorded && !reader.IsDBNull(6) && !reader.IsDBNull(7))
                delivery = new(new(window.EventId, window.EventId, recorded, reader.GetString(6)),
                    reader.GetFieldValue<byte[]>(7), reader.GetBoolean(8), reader.GetBoolean(9), Bytes(reader, 10), Bytes(reader, 11));
            result.Add(new(window, reader.GetString(4), delivery, Bytes(reader, 12)));
        }
        return result;
    }

    public async Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct)
    {
        var retired = await InTransaction(async cmd =>
        {
            cmd.CommandText = SelectSummaries + " WHERE Status='open'";
            var elapsed = await ReadSummaries(cmd, ct);
            List<Guid> removed = [];
            foreach (var open in elapsed)
            {
                if (!ValidOpen(open))
                {
                    await Quarantine(cmd, open.Window.EventId, ct);
                    removed.Add(open.Window.EventId);
                    continue;
                }
                if (open.Window.IntervalEndUtc > nowUtc) continue;
                var delivery = open.Close(nowUtc, replay).Delivery!;
                cmd.CommandText = """
                    UPDATE dbo.RateLimitOverflowSummaries SET Status='closed', RecordedAtUtc=@now,
                        EventJson=@json, ReplayProof=@proof WHERE EventId=@id AND Status='open';
                    """;
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("@now", delivery.Submission.RecordedAtUtc);
                cmd.Parameters.AddWithValue("@id", open.Window.EventId);
                cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = delivery.Submission.EventJson;
                cmd.Parameters.Add("@proof", SqlDbType.VarBinary, 1024).Value = delivery.Proof;
                await cmd.ExecuteNonQueryAsync(ct);
                removed.Add(open.Window.EventId);
            }
            return removed;
        }, ct);
        foreach (var id in retired) openHighWater.TryRemove(id, out _);
    }

    private static byte[]? Bytes(SqlDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetFieldValue<byte[]>(index);

    private static async Task<List<QueuedRejection>> ReadIndividuals(SqlCommand cmd, Guid? id, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = """
            SELECT RequestId, q.ProcessInstanceId,
                DecisionEventId, RecordedAtUtc, DecisionJson, DecisionProof, DecisionJournaled, DecisionAcknowledged,
                DecisionJournaledProof, DecisionAcknowledgedProof,
                OutcomeEventId, OutcomeRecordedAtUtc, OutcomeJson, OutcomeProof, OutcomeJournaled, OutcomeAcknowledged,
                OutcomeJournaledProof, OutcomeAcknowledgedProof, o.LeaseExpiresUtc
            FROM dbo.RateLimitRejectionQueue q LEFT JOIN dbo.RateLimitAuditOwners o ON o.ProcessInstanceId=q.ProcessInstanceId
            """;
        if (id.HasValue)
        {
            cmd.CommandText += " WHERE DecisionEventId=@id";
            cmd.Parameters.AddWithValue("@id", id.Value);
        }
        cmd.CommandText += " ORDER BY RecordedAtUtc, DecisionEventId";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        QueuedAuditEvent ReadEvent(int i) => new(new(reader.GetGuid(i), reader.GetGuid(0),
            reader.GetDateTimeOffset(i + 1), reader.GetString(i + 2)), reader.GetFieldValue<byte[]>(i + 3),
            reader.GetBoolean(i + 4), reader.GetBoolean(i + 5), Bytes(reader, i + 6), Bytes(reader, i + 7));
        var items = new List<QueuedRejection>();
        while (await reader.ReadAsync(ct))
            items.Add(new(ReadEvent(2), reader.IsDBNull(10) ? null : ReadEvent(10), reader.GetGuid(1),
                reader.IsDBNull(18) ? null : reader.GetDateTimeOffset(18)));
        return items;
    }

    private static async Task<QueuedAuditEvent?> ReadClosedSummary(SqlCommand cmd, Guid id, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = SelectSummaries + " WHERE EventId=@id AND Status='closed'";
        cmd.Parameters.AddWithValue("@id", id);
        return (await ReadSummaries(cmd, ct)).SingleOrDefault()?.Delivery;
    }

    public Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct) =>
        InTransaction<RateLimitAuditSnapshot>(async cmd =>
        {
            var items = await ReadIndividuals(cmd, null, ct);
            cmd.Parameters.Clear();
            cmd.CommandText = SelectSummaries;
            return new(items, await ReadSummaries(cmd, ct));
        }, ct);

    public Task<OutcomeRecordStatus> RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            var item = (await ReadIndividuals(cmd, decisionEventId, ct)).SingleOrDefault();
            if (item is null) return OutcomeRecordStatus.DecisionNotFound;
            if (item.AttachmentStatus(outcome) == OutcomeRecordStatus.AlreadyAttached) return OutcomeRecordStatus.AlreadyAttached;
            var entry = item.SealOutcome(outcome, replay);
            cmd.Parameters.Clear();
            cmd.CommandText = """
                UPDATE dbo.RateLimitRejectionQueue SET OutcomeEventId=@event, OutcomeRecordedAtUtc=@recorded,
                    OutcomeJson=@json, OutcomeProof=@proof WHERE DecisionEventId=@id AND OutcomeEventId IS NULL
                """;
            cmd.Parameters.AddWithValue("@id", decisionEventId);
            cmd.Parameters.AddWithValue("@event", entry.Submission.EventId);
            cmd.Parameters.AddWithValue("@recorded", entry.Submission.RecordedAtUtc);
            cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = entry.Submission.EventJson;
            cmd.Parameters.Add("@proof", SqlDbType.VarBinary, 1024).Value = entry.Proof;
            await cmd.ExecuteNonQueryAsync(ct);
            return OutcomeRecordStatus.Attached;
        }, ct, enforceCaptureTimeout: true);

    public Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            QueuedAuditEvent? current;
            if (part == RateLimitPart.Summary)
            {
                current = await ReadClosedSummary(cmd, rowId, ct);
                cmd.CommandText = """
                    UPDATE dbo.RateLimitOverflowSummaries SET Journaled=1, JournaledProof=@journal,
                        EvidenceAcknowledged=@ack, AcknowledgedProof=@ackProof WHERE EventId=@id AND Status='closed'
                    """;
            }
            else
            {
                var item = (await ReadIndividuals(cmd, rowId, ct)).SingleOrDefault();
                current = part == RateLimitPart.Decision ? item?.Decision : item?.Outcome;
                string prefix = part == RateLimitPart.Decision ? "Decision" : "Outcome";
                cmd.CommandText = $"""
                    UPDATE dbo.RateLimitRejectionQueue SET {prefix}Journaled=1, {prefix}JournaledProof=@journal,
                        {prefix}Acknowledged=@ack, {prefix}AcknowledgedProof=@ackProof WHERE DecisionEventId=@id
                    """;
            }
            if (current is null) return 0;
            var entry = current.Mark(replay, acknowledged);
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("@id", rowId);
            cmd.Parameters.Add("@journal", SqlDbType.VarBinary, 1024).Value = entry.JournaledProof!;
            cmd.Parameters.AddWithValue("@ack", entry.EvidenceAcknowledged);
            cmd.Parameters.Add("@ackProof", SqlDbType.VarBinary, 1024).Value = (object?)entry.AcknowledgedProof ?? DBNull.Value;
            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);

    public Task CompleteAsync(Guid rowId, bool summary, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            if (summary)
            {
                var entry = await ReadClosedSummary(cmd, rowId, ct);
                if (entry?.Complete(replay) != true) return 0;
                cmd.CommandText = "DELETE dbo.RateLimitOverflowSummaries WHERE EventId=@id AND Status='closed'";
            }
            else
            {
                var item = (await ReadIndividuals(cmd, rowId, ct)).SingleOrDefault();
                if (item is null || !item.Decision.Complete(replay) ||
                    !(item.Outcome?.Complete(replay) ?? item.Orphaned(options, (clock ?? TimeProvider.System).GetUtcNow())))
                    return 0;
                cmd.CommandText = "DELETE dbo.RateLimitRejectionQueue WHERE DecisionEventId=@id";
            }
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("@id", rowId);
            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);
}

internal sealed class RateLimitAuditBuffer(IRateLimitAuditStore store, RateLimitAuditOptions options,
    AuditDelivery delivery, IAuditJournal journal, ILogger<RateLimitAuditBuffer> logger) : IRateLimitAuditBuffer
{
    private readonly ConcurrentDictionary<Guid, EvidenceSubmission> pendingOutcomes = new();

    public async Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.CaptureTimeout);
        try
        {
            var result = await store.CaptureAsync(rejection, timeout.Token);
            await delivery.Observe("rate_limit_capture", null, rejection.RequestId);
            return result;
        }
        catch (Exception ex)
        {
            logger.LogError("Rate-limit audit capture failed ({Failure})", ex.GetType().Name);
            await delivery.Observe("rate_limit_capture", "hospital_journal_unavailable", rejection.RequestId);
            return new(RateLimitCaptureStatus.CaptureFailed);
        }
    }

    public Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken cancellationToken) =>
        TryRecordOutcomeCoreAsync(decisionEventId, outcome, cancellationToken);

    internal async Task FlushPendingOutcomesAsync(CancellationToken ct)
    {
        foreach (var (id, outcome) in pendingOutcomes)
        {
            ct.ThrowIfCancellationRequested();
            await TryRecordOutcomeCoreAsync(id, outcome, ct);
        }
    }

    private async Task TryRecordOutcomeCoreAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.CaptureTimeout);
        string? failure = null;
        try
        {
            var status = await store.RecordOutcomeAsync(decisionEventId, outcome, timeout.Token);
            if (status == OutcomeRecordStatus.DecisionNotFound && !await delivery.JournalAsync(outcome.RequestId,
                "journal_append", t => journal.AppendAsync(outcome, t), timeout.Token))
                failure = "hospital_journal_unavailable";
        }
        catch (Exception ex)
        {
            failure = "hospital_journal_unavailable";
            logger.LogError("Rate-limit outcome capture failed ({Failure})", ex.GetType().Name);
        }
        if (failure is null) pendingOutcomes.TryRemove(new KeyValuePair<Guid, EvidenceSubmission>(decisionEventId, outcome));
        else pendingOutcomes[decisionEventId] = outcome;
        await delivery.Observe("rate_limit_outcome_capture", failure, outcome.RequestId);
    }
}

internal sealed class RateLimitAuditWorker(IRateLimitAuditStore store, RateLimitAuditOptions options,
    AuditReplayProof replay, AuditDelivery delivery, IAuditJournal journal, IEvidenceTrafficCoordinator traffic,
    TimeProvider clock, ILogger<RateLimitAuditWorker> logger, RateLimitAuditBuffer? buffer = null) : BackgroundService
{
    private readonly SemaphoreSlim drain = new(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await store.RenewOwnerLeaseAsync(clock.GetUtcNow(), stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        catch (Exception ex) { logger.LogError("Rate-limit owner lease renewal failed ({Failure})", ex.GetType().Name); }
        using var timer = new PeriodicTimer(options.WorkerPollInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await DrainOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError("Rate-limit audit reconciliation failed ({Failure})", ex.GetType().Name);
            }
        }
    }

    internal async Task DrainOnceAsync(CancellationToken ct)
    {
        await drain.WaitAsync(ct);
        try
        {
            await store.RenewOwnerLeaseAsync(clock.GetUtcNow(), ct);
            if (buffer is not null) await buffer.FlushPendingOutcomesAsync(ct);
            await store.CloseElapsedSummariesAsync(clock.GetUtcNow(), ct);
            var snapshot = await store.ReadSnapshotAsync(ct);
            foreach (var summary in snapshot.Summaries.Where(s => s.Status == "closed"))
            {
                if (await Deliver(summary.Window.EventId, RateLimitPart.Summary, summary.Delivery, ct))
                    await store.CompleteAsync(summary.Window.EventId, true, ct);
            }
            foreach (var item in snapshot.Individuals)
            {
                var id = item.Decision.Submission.EventId;
                bool decision = await Deliver(id, RateLimitPart.Decision, item.Decision, ct);
                bool outcome = item.Outcome is null ? item.Orphaned(options, clock.GetUtcNow()) :
                    await Deliver(id, RateLimitPart.Outcome, item.Outcome, ct);
                if (decision && outcome) await store.CompleteAsync(id, false, ct);
            }
        }
        finally { drain.Release(); }
    }

    private async Task<bool> Deliver(Guid rowId, RateLimitPart part, QueuedAuditEvent? entry, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (entry?.Proof is null || !replay.Matches(entry.Submission, entry.Proof))
        {
            logger.LogError("Invalid rate-limit audit replay proof for row {RowId} ({Part})", rowId, part);
            return false;
        }
        var item = entry.Submission;
        bool journaled = entry.HasJournalCheckpoint(replay);
        bool acknowledged = entry.HasAcknowledgment(replay);
        if (entry.Journaled != journaled || entry.EvidenceAcknowledged != acknowledged)
            logger.LogError("Invalid rate-limit checkpoint proof for row {RowId} ({Part})", rowId, part);
        if (!journaled)
        {
            if (!await delivery.JournalAsync(item.RequestId, "journal_append", t => journal.AppendAsync(item, t), ct)) return false;
            await store.MarkAsync(rowId, part, false, ct);
        }
        if (!acknowledged)
        {
            using var slot = await traffic.AcquireBackgroundSlotAsync(ct);
            using var deadline = new ReceiptWindow(ct);
            if (!await delivery.SendAsync(item, deadline)) return false;
            await store.MarkAsync(rowId, part, true, ct);
        }
        return await delivery.JournalAsync(item.RequestId, "journal_acknowledge",
            t => journal.AcknowledgeAsync(item.EventId, t), ct);
    }

    public override void Dispose()
    {
        base.Dispose();
        drain.Dispose();
    }
}
