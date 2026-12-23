using Csi.Research.Replay;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Performance;

internal sealed class Ownership
{
    public int Active, Starts, Overlap;
}

// The first session is gated for exact overload and shutdown tests. The second
// supplies a paced feed. ElapsedUs is stamped at yield, never a scheduled time.
internal sealed class Producer(Ownership owned, bool burst) : IResearchBackend
{
    public Guid Session { get; } = Guid.NewGuid();
    public ResearchMode Mode => ResearchMode.Synthetic;
    public readonly Stopwatch Clock = new();
    public readonly TaskCompletionSource Ready = Gate(), Go = Gate(), Full = Gate(), Stopping = Gate(), Exit = Gate();
    public readonly TaskCompletionSource Pause = Gate(), Paused = Gate();
    public int Readers, Disposals, Produced;
    public double ProductionSeconds;
    public bool Cancelled;
    public static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task StartAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref owned.Starts);
        if (Interlocked.Increment(ref owned.Active) != 1) Interlocked.Increment(ref owned.Overlap);
        return Task.CompletedTask;
    }

    public Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken ct) =>
        throw new NotSupportedException();

    public async IAsyncEnumerable<SignalFrame> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        Interlocked.Increment(ref Readers);
        Ready.SetResult();
        try
        {
            await Go.Task.WaitAsync(ct);
            Clock.Start();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (burst && Produced == 512)
                {
                    Full.SetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                }
                if (!burst)
                {
                    if (Pause.Task.IsCompleted)
                    {
                        ProductionSeconds = Clock.Elapsed.TotalSeconds;
                        Paused.SetResult();
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    double delay = Produced * 1000d / 120 - Clock.Elapsed.TotalMilliseconds;
                    if (delay > 0) await Task.Delay((int)Math.Ceiling(delay), ct);
                }
                var links = Workloads.Pair(Produced);
                yield return new(Session, ++Produced, Clock.Elapsed.Ticks / 10, links, .3, "synthetic", null);
            }
        }
        finally
        {
            Cancelled = ct.IsCancellationRequested;
            Clock.Stop();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref Disposals);
        Stopping.TrySetResult();
        if (burst) await Exit.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Interlocked.Decrement(ref owned.Active);
    }
}

internal sealed class CameraFeed : ICameraPreviewAdapter
{
    readonly object gate = new();
    readonly byte[] latest = new byte[PreviewSession.FrameSize];
    readonly Stopwatch clock = new();
    PreviewStatus status = new("off");
    Task? worker;
    public int Stops, Copies, Produced, Skipped, Scores;
    public TaskCompletionSource? StopGate { get; set; }
    public double Seconds => clock.Elapsed.TotalSeconds;
    public long CopiedSequence = -1;
    public readonly Latency Age = new();
    public IReadOnlyList<CameraChoice> Cameras { get; } = [new("sim", "Synthetic")];
    public CalibrationStatus? Calibration => null;
    public PreviewStatus Status { get { lock (gate) return status; } }

    public Task<BackendReply> StartAsync(string camera, bool consent, CancellationToken ct)
    {
        if (!consent || camera != "sim" || worker != null) throw new InvalidOperationException();
        status = new("starting");
        clock.Start();
        worker = Task.WhenAll(Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    lock (gate)
                    {
                        Array.Fill(latest, (byte)++Produced);
                        status = new("running", "cpu", Produced, clock.Elapsed.Ticks / 10,
                            ScoreHz: Scores / Math.Max(.1, Seconds), PreviewFps: Produced / Math.Max(.1, Seconds));
                    }
                    int next = (int)Math.Ceiling(Produced * 1000d / 30 - clock.Elapsed.TotalMilliseconds);
                    await Task.Delay(Math.Max(1, next), ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }), Task.Run(() => SampleAsync(ct)));
        return Task.FromResult(new BackendReply(true, "ok", null));
    }

    // Synthetic load only. Each RGB triplet has equal components, so sampling
    // every fourth pixel and row yields a 160x90 grayscale difference workload.
    async Task SampleAsync(CancellationToken ct)
    {
        var previous = new byte[160 * 90];
        int sequence = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                lock (gate)
                {
                    if (sequence == Produced) continue;
                    int difference = 0;
                    for (int y = 0, i = 0; y < 360; y += 4)
                        for (int x = 0; x < 640; x += 4, i++)
                        {
                            byte value = latest[(y * 640 + x) * 3];
                            difference += Math.Abs(value - previous[i]);
                            previous[i] = value;
                        }
                    if (difference != 160 * 90 * Math.Abs((byte)Produced - (byte)sequence))
                        throw new InvalidOperationException("inconsistent synthetic sample");
                    sequence = Produced;
                    Scores++;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { Array.Clear(previous); }
    }

    public bool TryCopyLatest(Span<byte> destination, out PreviewStatus snapshot)
    {
        lock (gate)
        {
            snapshot = status;
            if (snapshot.State != "running") return false;
            if (snapshot.Sequence != CopiedSequence)
            {
                Skipped += (int)(snapshot.Sequence - Math.Max(0, CopiedSequence) - 1);
                CopiedSequence = snapshot.Sequence;
                Age.Add(clock.Elapsed.TotalMilliseconds - snapshot.ElapsedUs / 1000d);
                Copies++;
            }
            latest.CopyTo(destination);
            return true;
        }
    }

    public async Task<BackendReply> StopAsync()
    {
        Stops++;
        if (StopGate != null) await StopGate.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        await worker!.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        clock.Stop();
        Array.Clear(latest);
        lock (gate) status = new("off");
        return new(true, "ok", null);
    }
}

internal sealed class OfflineFixtures(CancellationToken revoked) : IEvaluationSource, IReplaySource
{
    static readonly DatasetInfo Details = new(new(new string('a', 64), new string('b', 64)), "verified", 2,
        false, 2, [new("validation", "train", 4095, 4095, 1365, 1365, 1365)]);
    public EvaluationAccess Access { get; } = new(ResearchMode.Offline, Guid.NewGuid(), Details, "validation", revoked);
    public ReplayAccess Replay { get; } = new(ResearchMode.Offline, Guid.NewGuid(), Details.Selection, "validation", revoked);
    ReplayAccess IReplaySource.Access => Replay;
    public CancellationToken ReplayLease;
    public readonly TaskCompletionSource Cancelled = Producer.Gate();
    public readonly TaskCompletionSource Finish = Producer.Gate();

    public async Task<ModelEvaluation> EvaluateAsync(EvaluationAccess expected, string model, bool consent, CancellationToken ct)
    {
        if (expected != Access || !consent || model != "v1") throw new InvalidOperationException();
        using var registration = ct.Register(() => Cancelled.TrySetResult());
        // Deliver a late error after cancellation. It must not clear a new binding.
        await Finish.Task.ConfigureAwait(false);
        throw new BackendException("denied");
    }

    public Task<ReplaySnapshot> OpenAsync(ReplayAccess expected, bool consent, CancellationToken lifetime)
    {
        if (expected != Replay || !consent) throw new InvalidOperationException();
        ReplayLease = lifetime;
        return Task.Run(() =>
        {
            string[] labels = ["standing", "sitting", "walking"];
            var windows = Enumerable.Range(0, 4095).Select(i => new ReplayWindow(
                new(Replay.Session, i, i * 1_000_000L, Workloads.Pair(i), .3, "synthetic", null), true, labels[i % 3]));
            return new ReplaySnapshot(expected, Details, windows.ToArray(), []);
        }, lifetime);
    }
}
