using System.Data;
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

internal sealed record QueuedRejection(QueuedAuditEvent Decision, QueuedAuditEvent? Outcome, Guid ProcessInstanceId)
{
    public static QueuedRejection Create(RateLimitRejectionRequest request, AuditReplayProof replay, Guid processInstanceId) =>
        new(QueuedAuditEvent.Seal(AuditEventFactory.CreateRateLimitDecision(request, Guid.NewGuid()), replay), null, processInstanceId);

    public bool Orphaned(RateLimitAuditOptions options, DateTimeOffset now) =>
        ProcessInstanceId != options.ProcessInstanceId &&
        (options.SpoolPath is not null || now - Decision.Submission.RecordedAtUtc >= options.OutcomeGracePeriod);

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
internal enum RateLimitPart { Decision, Outcome, Summary }

internal interface IRateLimitAuditStore
{
    Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct);
    Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct);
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
    private const string Bucket = "rate-limit-audit";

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

    public async Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct) =>
        await store.ReadAsync<RateLimitAuditSnapshot>(Bucket, ct) ?? new([], []);

    public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct) =>
        store.ChangeAsync<RateLimitAuditSnapshot, RateLimitCaptureResult>(Bucket, state =>
        {
            state ??= new([], []);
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
                if (replay.MatchesOpenSummary(existing.Window, existing.OpenProof))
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
        logger?.LogError("Invalid open rate-limit summary proof for row {RowId}", summary.Window.EventId);
        return summary with { Status = "tampered" };
    }

    public Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct) =>
        store.ChangeAsync<RateLimitAuditSnapshot, bool>(Bucket, state =>
        {
            int index = state?.Individuals.FindIndex(i => i.Decision.Submission.EventId == decisionEventId) ?? -1;
            if (index < 0) throw new InvalidOperationException("Rate-limit decision was not found.");
            var item = state!.Individuals[index];
            state.Individuals[index] = item with { Outcome = item.SealOutcome(outcome, replay) };
            return (state, true);
        }, ct);

    public Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct) =>
        store.ChangeAsync<RateLimitAuditSnapshot, bool>(Bucket, state =>
        {
            if (state is null) return (null, false);
            bool changed = false;
            for (int i = 0; i < state.Summaries.Count; i++)
            {
                var summary = state.Summaries[i];
                if (summary.Status != "open") continue;
                if (!replay.MatchesOpenSummary(summary.Window, summary.OpenProof))
                    state.Summaries[i] = Quarantine(summary);
                else if (summary.Window.IntervalEndUtc <= nowUtc)
                    state.Summaries[i] = summary.Close(nowUtc, replay);
                else continue;
                changed = true;
            }
            return (changed ? state : null, changed);
        }, ct);

    public Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct) =>
        store.ChangeAsync<RateLimitAuditSnapshot, bool>(Bucket, state =>
        {
            if (state is null) return (null, false);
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
        store.ChangeAsync<RateLimitAuditSnapshot, bool>(Bucket, state =>
        {
            if (state is null) return (null, false);
            int removed = summary
                ? state.Summaries.RemoveAll(s => s.Window.EventId == rowId && s.Status == "closed" && s.Delivery?.Complete(replay) == true)
                : state.Individuals.RemoveAll(i => i.Decision.Submission.EventId == rowId &&
                    i.Decision.Complete(replay) && (i.Outcome?.Complete(replay) ?? i.ProcessInstanceId != options.ProcessInstanceId));
            return (removed > 0 ? state : null, removed > 0);
        }, ct);

    public void Dispose()
    {
        if (owner is not null)
        {
            BackingFileStore?.Dispose();
            owner.Dispose();
        }
    }
}

internal sealed class SqlRateLimitAuditStore(IConfiguration config, RateLimitAuditOptions options, AuditReplayProof replay,
    TimeProvider? clock = null, ILogger<SqlRateLimitAuditStore>? logger = null)
    : IRateLimitAuditStore
{
    private async Task<T> InTransaction<T>(Func<SqlCommand, Task<T>> action, CancellationToken ct, bool enforceCaptureTimeout = false)
    {
        await using var connection = new SqlConnection(config["HOSPITAL_DB_CONNECTION"]);
        await connection.OpenAsync(ct);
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
        await tx.CommitAsync(CancellationToken.None);
        return result;
    }

    public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct) =>
        InTransaction<RateLimitCaptureResult>(async cmd =>
        {
            cmd.CommandText = "SELECT COUNT_BIG(*) FROM dbo.RateLimitRejectionQueue";
            if ((long)(await cmd.ExecuteScalarAsync(ct))! < options.MaxIndividualQueueDepth)
            {
                var item = QueuedRejection.Create(rejection, replay, options.ProcessInstanceId);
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
            if (existing is not null && !replay.MatchesOpenSummary(existing.Window, existing.OpenProof))
            {
                await Quarantine(cmd, existing.Window.EventId, ct);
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
            return new(RateLimitCaptureStatus.AggregatedOverflow, SummaryEventId: window.EventId);
        }, ct, enforceCaptureTimeout: true);

    private async Task Quarantine(SqlCommand cmd, Guid id, CancellationToken ct)
    {
        logger?.LogError("Invalid open rate-limit summary proof for row {RowId}", id);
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

    public Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            cmd.CommandText = SelectSummaries + " WHERE Status='open'";
            var elapsed = await ReadSummaries(cmd, ct);
            foreach (var open in elapsed)
            {
                if (!replay.MatchesOpenSummary(open.Window, open.OpenProof))
                {
                    await Quarantine(cmd, open.Window.EventId, ct);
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
            }
            return elapsed.Count;
        }, ct);

    private static byte[]? Bytes(SqlDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetFieldValue<byte[]>(index);

    private static async Task<List<QueuedRejection>> ReadIndividuals(SqlCommand cmd, Guid? id, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = """
            SELECT RequestId, ProcessInstanceId,
                DecisionEventId, RecordedAtUtc, DecisionJson, DecisionProof, DecisionJournaled, DecisionAcknowledged,
                DecisionJournaledProof, DecisionAcknowledgedProof,
                OutcomeEventId, OutcomeRecordedAtUtc, OutcomeJson, OutcomeProof, OutcomeJournaled, OutcomeAcknowledged,
                OutcomeJournaledProof, OutcomeAcknowledgedProof
            FROM dbo.RateLimitRejectionQueue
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
            items.Add(new(ReadEvent(2), reader.IsDBNull(10) ? null : ReadEvent(10), reader.GetGuid(1)));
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

    public Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            var item = (await ReadIndividuals(cmd, decisionEventId, ct)).SingleOrDefault()
                ?? throw new InvalidOperationException("Rate-limit decision was not found.");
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
            return await cmd.ExecuteNonQueryAsync(ct);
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
    AuditDelivery delivery, ILogger<RateLimitAuditBuffer> logger) : IRateLimitAuditBuffer
{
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

    public async Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.CaptureTimeout);
        string? failure = null;
        try { await store.RecordOutcomeAsync(decisionEventId, outcome, timeout.Token); }
        catch (Exception ex)
        {
            failure = "hospital_journal_unavailable";
            logger.LogError("Rate-limit outcome capture failed ({Failure})", ex.GetType().Name);
        }
        await delivery.Observe("rate_limit_outcome_capture", failure, outcome.RequestId);
    }
}

internal sealed class RateLimitAuditWorker(IRateLimitAuditStore store, RateLimitAuditOptions options,
    AuditReplayProof replay, AuditDelivery delivery, IAuditJournal journal, IEvidenceTrafficCoordinator traffic,
    TimeProvider clock, ILogger<RateLimitAuditWorker> logger) : BackgroundService
{
    private readonly SemaphoreSlim drain = new(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
