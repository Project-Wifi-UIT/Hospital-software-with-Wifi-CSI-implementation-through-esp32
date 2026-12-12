using System.Data;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

internal sealed record RateLimitAuditOptions(int MaxIndividualQueueDepth, TimeSpan SummaryInterval,
    TimeSpan WorkerPollInterval, TimeSpan CaptureTimeout, string? SpoolPath)
{
    public static RateLimitAuditOptions From(IConfiguration config)
    {
        var settings = config.GetSection("Audit:RateLimit");
        int depth = settings.GetValue("MaxQueueDepth", 128);
        int interval = settings.GetValue("SummaryIntervalSeconds", 60);
        int timeout = settings.GetValue("CaptureTimeoutMs", 1000);
        if (depth is < 1 or > 4096 || interval <= 0 || timeout <= 0)
            throw new InvalidOperationException("Invalid rate-limit audit capacity, interval or capture timeout.");
        string? path = settings["SpoolPath"];
        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(config["HOSPITAL_DB_CONNECTION"]) &&
            !string.IsNullOrWhiteSpace(config["Workflow:LocalPath"]))
            path = Path.GetFullPath(config["Workflow:LocalPath"]!) + ".rate-limit-audit.json";
        return new(depth, TimeSpan.FromSeconds(interval), TimeSpan.FromMilliseconds(Math.Max(10,
            settings.GetValue("WorkerPollMs", 200))), TimeSpan.FromMilliseconds(timeout),
            string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path));
    }
}

internal sealed class EvidenceTrafficCoordinator : IEvidenceTrafficCoordinator
{
    private int active;
    public bool HasForegroundActivity => Volatile.Read(ref active) > 0;

    public IDisposable BeginForegroundRead()
    {
        Interlocked.Increment(ref active);
        return new Lease(this);
    }

    private sealed class Lease(EvidenceTrafficCoordinator owner) : IDisposable
    {
        private EvidenceTrafficCoordinator? current = owner;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref current, null) is { } target)
                Interlocked.Decrement(ref target.active);
        }
    }
}

internal sealed record QueuedAuditEvent(EvidenceSubmission Submission, byte[] Proof,
    bool Journaled = false, bool EvidenceAcknowledged = false)
{
    public static QueuedAuditEvent Seal(EvidenceSubmission item, AuditReplayProof replay) => new(item, replay.Seal(item));
}

internal sealed record QueuedRejection(QueuedAuditEvent Decision, QueuedAuditEvent Outcome)
{
    public static QueuedRejection Create(RateLimitRejectionRequest request, AuditReplayProof replay) => new(
        QueuedAuditEvent.Seal(AuditEventFactory.CreateRateLimitDecision(request, Guid.NewGuid()), replay),
        QueuedAuditEvent.Seal(AuditEventFactory.CreateRateLimitOutcome(request, Guid.NewGuid(), request.RecordedAtUtc), replay));
}

internal sealed record OverflowSummary(RateLimitSummaryWindow Window, string Status, QueuedAuditEvent? Delivery = null)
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
    Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct);
    Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct);
    Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct);
    Task CompleteAsync(Guid rowId, bool summary, CancellationToken ct);
}

internal sealed class FileRateLimitAuditStore : IRateLimitAuditStore, IDisposable
{
    private readonly RateLimitAuditOptions options;
    private readonly AuditReplayProof replay;
    private readonly FileStream owner;
    private readonly IWorkflowStore store;
    private const string Bucket = "rate-limit-audit";

    public FileRateLimitAuditStore(RateLimitAuditOptions options, AuditReplayProof replay)
    {
        this.options = options;
        this.replay = replay;
        string path = options.SpoolPath!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        owner = new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        store = new FileWorkflowStore(path);
    }

    public async Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct) =>
        await store.ReadAsync<RateLimitAuditSnapshot>(Bucket, ct) ?? new([], []);

    public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct) =>
        store.ChangeAsync<RateLimitAuditSnapshot, RateLimitCaptureResult>(Bucket, state =>
        {
            state ??= new([], []);
            if (state.Individuals.Count < options.MaxIndividualQueueDepth)
            {
                var item = QueuedRejection.Create(rejection, replay);
                state.Individuals.Add(item);
                return (state, new(RateLimitCaptureStatus.QueuedIndividual, item.Decision.Submission.EventId,
                    item.Outcome.Submission.EventId));
            }

            var window = OverflowSummary.NewWindow(rejection.RecordedAtUtc, options.SummaryInterval);
            int index = state.Summaries.FindIndex(s => s.Status == "open" &&
                s.Window.IntervalStartUtc == window.IntervalStartUtc && s.Window.IntervalEndUtc == window.IntervalEndUtc);
            if (index >= 0)
            {
                var existing = state.Summaries[index].Window;
                window = existing with { RejectedCount = checked(existing.RejectedCount + 1) };
                state.Summaries[index] = new(window, "open");
            }
            else state.Summaries.Add(new(window, "open"));
            return (state, new(RateLimitCaptureStatus.AggregatedOverflow, SummaryEventId: window.EventId));
        }, ct);

    public Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct) =>
        store.ChangeAsync<RateLimitAuditSnapshot, bool>(Bucket, state =>
        {
            if (state is null) return (null, false);
            bool changed = false;
            for (int i = 0; i < state.Summaries.Count; i++)
            {
                var summary = state.Summaries[i];
                if (summary.Status != "open" || summary.Window.IntervalEndUtc > nowUtc) continue;
                state.Summaries[i] = summary.Close(nowUtc, replay);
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
                state.Summaries[index] = summary with { Delivery = current with {
                    Journaled = true, EvidenceAcknowledged = acknowledged || current.EvidenceAcknowledged } };
            }
            else
            {
                int index = state.Individuals.FindIndex(i => i.Decision.Submission.EventId == rowId);
                if (index < 0) return (null, false);
                var item = state.Individuals[index];
                var updated = part == RateLimitPart.Decision ? item.Decision : item.Outcome;
                updated = updated with { Journaled = true, EvidenceAcknowledged = acknowledged || updated.EvidenceAcknowledged };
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
                ? state.Summaries.RemoveAll(s => s.Window.EventId == rowId && s.Delivery is { Journaled: true, EvidenceAcknowledged: true })
                : state.Individuals.RemoveAll(i => i.Decision.Submission.EventId == rowId &&
                    i.Decision is { Journaled: true, EvidenceAcknowledged: true } &&
                    i.Outcome is { Journaled: true, EvidenceAcknowledged: true });
            return (removed > 0 ? state : null, removed > 0);
        }, ct);

    public void Dispose()
    {
        ((IDisposable)store).Dispose();
        owner.Dispose();
    }
}

internal sealed class SqlRateLimitAuditStore(IConfiguration config, RateLimitAuditOptions options, AuditReplayProof replay)
    : IRateLimitAuditStore
{
    private async Task<T> InTransaction<T>(Func<SqlCommand, Task<T>> action, CancellationToken ct)
    {
        await using var connection = new SqlConnection(config["HOSPITAL_DB_CONNECTION"]);
        await connection.OpenAsync(ct);
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource='HospitalApi.RateLimitAudit.v1',
                @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000;
            IF @result < 0 THROW 51000, 'Rate-limit audit lock unavailable.', 1;
            """;
        await cmd.ExecuteNonQueryAsync(ct);
        var result = await action(cmd);
        await tx.CommitAsync(ct);
        return result;
    }

    public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct) =>
        InTransaction<RateLimitCaptureResult>(async cmd =>
        {
            cmd.CommandText = "SELECT COUNT_BIG(*) FROM dbo.RateLimitRejectionQueue";
            if ((long)(await cmd.ExecuteScalarAsync(ct))! < options.MaxIndividualQueueDepth)
            {
                var item = QueuedRejection.Create(rejection, replay);
                cmd.CommandText = """
                    INSERT dbo.RateLimitRejectionQueue(DecisionEventId, OutcomeEventId, RequestId, RecordedAtUtc,
                        DecisionJson, DecisionProof, OutcomeJson, OutcomeProof)
                    VALUES(@decision, @outcome, @request, @recorded, @decisionJson, @decisionProof, @outcomeJson, @outcomeProof);
                    """;
                cmd.Parameters.AddWithValue("@decision", item.Decision.Submission.EventId);
                cmd.Parameters.AddWithValue("@outcome", item.Outcome.Submission.EventId);
                cmd.Parameters.AddWithValue("@request", rejection.RequestId);
                cmd.Parameters.AddWithValue("@recorded", item.Decision.Submission.RecordedAtUtc);
                cmd.Parameters.Add("@decisionJson", SqlDbType.NVarChar, -1).Value = item.Decision.Submission.EventJson;
                cmd.Parameters.Add("@decisionProof", SqlDbType.VarBinary, 1024).Value = item.Decision.Proof;
                cmd.Parameters.Add("@outcomeJson", SqlDbType.NVarChar, -1).Value = item.Outcome.Submission.EventJson;
                cmd.Parameters.Add("@outcomeProof", SqlDbType.VarBinary, 1024).Value = item.Outcome.Proof;
                await cmd.ExecuteNonQueryAsync(ct);
                return new(RateLimitCaptureStatus.QueuedIndividual, item.Decision.Submission.EventId, item.Outcome.Submission.EventId);
            }

            var window = OverflowSummary.NewWindow(rejection.RecordedAtUtc, options.SummaryInterval);
            cmd.CommandText = """
                DECLARE @ids TABLE (EventId uniqueidentifier);
                UPDATE dbo.RateLimitOverflowSummaries SET RejectedCount = RejectedCount + 1 OUTPUT inserted.EventId INTO @ids
                WHERE Status='open' AND IntervalStartUtc=@start AND IntervalEndUtc=@end;
                IF @@ROWCOUNT=0
                    INSERT dbo.RateLimitOverflowSummaries(EventId, IntervalStartUtc, IntervalEndUtc, RejectedCount, Status)
                    OUTPUT inserted.EventId INTO @ids VALUES(@id, @start, @end, 1, 'open');
                SELECT EventId FROM @ids;
                """;
            cmd.Parameters.AddWithValue("@id", window.EventId);
            cmd.Parameters.AddWithValue("@start", window.IntervalStartUtc);
            cmd.Parameters.AddWithValue("@end", window.IntervalEndUtc);
            var id = (Guid)(await cmd.ExecuteScalarAsync(ct))!;
            return new(RateLimitCaptureStatus.AggregatedOverflow, SummaryEventId: id);
        }, ct);

    private const string SelectSummaries = """
        SELECT EventId, IntervalStartUtc, IntervalEndUtc, RejectedCount, Status, RecordedAtUtc, EventJson,
            ReplayProof, Journaled, EvidenceAcknowledged FROM dbo.RateLimitOverflowSummaries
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
                    reader.GetFieldValue<byte[]>(7), reader.GetBoolean(8), reader.GetBoolean(9));
            result.Add(new(window, reader.GetString(4), delivery));
        }
        return result;
    }

    public Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            cmd.CommandText = SelectSummaries + " WHERE Status='open' AND IntervalEndUtc<=@now";
            cmd.Parameters.AddWithValue("@now", nowUtc.ToUniversalTime());
            var elapsed = await ReadSummaries(cmd, ct);
            foreach (var open in elapsed)
            {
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

    public Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct) =>
        InTransaction<RateLimitAuditSnapshot>(async cmd =>
        {
            cmd.CommandText = """
                SELECT RequestId, RecordedAtUtc, DecisionEventId, DecisionJson, DecisionProof, DecisionJournaled,
                    DecisionAcknowledged, OutcomeEventId, OutcomeJson, OutcomeProof, OutcomeJournaled, OutcomeAcknowledged
                FROM dbo.RateLimitRejectionQueue ORDER BY RecordedAtUtc, DecisionEventId;
                """;
            var items = new List<QueuedRejection>();
            using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                QueuedAuditEvent ReadEvent(int offset) => new(
                    new(reader.GetGuid(offset), reader.GetGuid(0), reader.GetDateTimeOffset(1), reader.GetString(offset + 1)),
                    reader.GetFieldValue<byte[]>(offset + 2), reader.GetBoolean(offset + 3), reader.GetBoolean(offset + 4));
                while (await reader.ReadAsync(ct)) items.Add(new(ReadEvent(2), ReadEvent(7)));
            }
            cmd.CommandText = SelectSummaries;
            return new(items, await ReadSummaries(cmd, ct));
        }, ct);

    public Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            if (part == RateLimitPart.Summary)
                cmd.CommandText = acknowledged
                    ? "UPDATE dbo.RateLimitOverflowSummaries SET EvidenceAcknowledged=1 WHERE EventId=@id AND Status='closed' AND Journaled=1"
                    : "UPDATE dbo.RateLimitOverflowSummaries SET Journaled=1 WHERE EventId=@id AND Status='closed'";
            else
            {
                string column = (part == RateLimitPart.Decision ? "Decision" : "Outcome") +
                    (acknowledged ? "Acknowledged" : "Journaled");
                cmd.CommandText = $"UPDATE dbo.RateLimitRejectionQueue SET {column}=1 WHERE DecisionEventId=@id";
            }
            cmd.Parameters.AddWithValue("@id", rowId);
            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);

    public Task CompleteAsync(Guid rowId, bool summary, CancellationToken ct) =>
        InTransaction(async cmd =>
        {
            cmd.CommandText = summary
                ? "DELETE dbo.RateLimitOverflowSummaries WHERE EventId=@id AND Journaled=1 AND EvidenceAcknowledged=1"
                : """
                  DELETE dbo.RateLimitRejectionQueue WHERE DecisionEventId=@id AND DecisionJournaled=1 AND
                      DecisionAcknowledged=1 AND OutcomeJournaled=1 AND OutcomeAcknowledged=1
                  """;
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
            var token = timeout.Token;
            var write = Task.Run(() => store.CaptureAsync(rejection, token), token);
            _ = write.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            var result = await write.WaitAsync(token);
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
                bool outcome = await Deliver(id, RateLimitPart.Outcome, item.Outcome, ct);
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
        if (!entry.Journaled)
        {
            if (!await delivery.JournalAsync(item.RequestId, "journal_append", t => journal.AppendAsync(item, t), ct)) return false;
            await store.MarkAsync(rowId, part, false, ct);
        }
        if (!entry.EvidenceAcknowledged)
        {
            for (int waited = 0; waited < 250 && traffic.HasForegroundActivity; waited += 25)
                await Task.Delay(25, ct);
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
