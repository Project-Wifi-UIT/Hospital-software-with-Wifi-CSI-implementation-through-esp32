using System.Collections.Immutable;
using System.Diagnostics;

namespace Csi.Research.Studio;

public enum StudioState { Idle, Starting, Running, Unavailable, Disconnected, Failed, Stopping, Stopped, CleanupIncomplete }

// Only these fields can enter the session log. Never retain exceptions or frame contents there.
public sealed record StudioLogEntry(StudioState Code, ResearchMode Mode, long Dropped, TimeSpan Elapsed);
public sealed record StudioSignal(Guid Session, long Sequence, long ElapsedUs,
    ImmutableArray<LinkSample> Links, double? Threshold, string State, string? Model);
public sealed record StudioSnapshot(StudioState State, ImmutableArray<StudioSignal> Signals, long Dropped);

/// <summary>One use only. Start and stop on the UI thread. Await stop before replacing a session.</summary>
public sealed class StudioSession : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly SynchronizationContext ui;
    private readonly Func<ResearchMode, IResearchBackend>? create;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Stopwatch clock = new();
    private readonly List<StudioLogEntry> log = [];
    private readonly Queue<StudioSignal> pending = new();
    private bool posted;
    private StudioState? lastDispatchedState;
    private long dropped;
    private StudioState state;
    private Task<bool> worker = Task.FromResult(true);
    private Task<bool>? shutdown;
    private Task? cancellation;

    internal StudioSession(SynchronizationContext ui, ResearchMode mode,
        Func<ResearchMode, IResearchBackend>? create)
    {
        this.ui = ui;
        Mode = mode;
        this.create = create;
        Cancellation = lifetime.Token;
    }

    internal IResearchBackend? RunningBackend { get; private set; }
    public ResearchMode Mode { get; }
    public CancellationToken Cancellation { get; }
    public event Action<StudioSnapshot>? Updated;
    public ImmutableArray<StudioLogEntry> Log { get { lock (gate) return [.. log]; } }
    public StudioState State { get { lock (gate) return state; } }

    public void Start()
    {
        lock (gate)
        {
            if (state != StudioState.Idle) throw new InvalidOperationException();
            clock.Start();
            Record(create == null ? StudioState.Unavailable : StudioState.Starting);
            if (create != null) worker = Task.Run(RunAsync);
        }
        ScheduleUpdate();
    }

    private async Task<bool> RunAsync()
    {
        IResearchBackend? backend = null;
        Task? interruptedPump = null;
        bool clean = true;
        try
        {
            Cancellation.ThrowIfCancellationRequested();
            backend = create!(Mode);
            if (backend.Mode != Mode) throw new InvalidOperationException();
            var pump = Task.Run(() => PumpAsync(backend), Cancellation);
            // Stop must be able to initiate disposal even when a read needs disposal to unblock.
            try
            {
                await pump.WaitAsync(Cancellation);
                PublishTerminal(StudioState.Disconnected);
            }
            catch (Exception) when (Cancellation.IsCancellationRequested)
            {
                // Cancellation can race a pump fault. Observe its actual outcome after disposal.
                interruptedPump = pump;
            }
        }
        catch (OperationCanceledException) when (Cancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            PublishTerminal(StudioState.Failed);
        }
        finally
        {
            if (backend != null)
            {
                try { await backend.DisposeAsync(); }
                catch (Exception) { clean = false; PublishTerminal(StudioState.CleanupIncomplete); }
            }
            if (interruptedPump != null)
            {
                try { await interruptedPump; }
                catch (OperationCanceledException ex) when (ex.CancellationToken == Cancellation) { }
                // Closing the pipe may interrupt an exact read with EOF during shutdown.
                catch (EndOfStreamException) { }
                catch (Exception) { clean = false; }
            }
        }
        return clean;
    }

    private async Task PumpAsync(IResearchBackend backend)
    {
        await backend.StartAsync(Cancellation);
        Cancellation.ThrowIfCancellationRequested();
        var id = backend.Session;
        if (id == Guid.Empty) throw new InvalidDataException();
        lock (gate)
        {
            if (shutdown != null) return;
            RunningBackend = backend;
            Record(StudioState.Running);
        }
        ScheduleUpdate();

        long sequence = -1, elapsed = 0;
        await foreach (var frame in backend.ReadAsync(Cancellation).WithCancellation(Cancellation))
        {
            Cancellation.ThrowIfCancellationRequested();
            if (frame.Session != id || frame.Sequence <= sequence || frame.ElapsedUs < elapsed ||
                frame.Links.Length > 2) throw new InvalidDataException();
            sequence = frame.Sequence;
            elapsed = frame.ElapsedUs;
            lock (gate)
            {
                if (shutdown != null) return;
                if (pending.Count == 128)
                {
                    pending.Dequeue();
                    dropped++;
                }
                pending.Enqueue(new(id, sequence, elapsed, [.. frame.Links], frame.Threshold,
                    frame.State, frame.Model));
            }
            ScheduleUpdate();
        }
    }

    private void PublishTerminal(StudioState next)
    {
        lock (gate)
        {
            if (shutdown != null) return;
            pending.Clear();
            Record(next);
            cancellation ??= lifetime.CancelAsync();
        }
        ScheduleUpdate();
    }

    // At most one queued UI callback, even if the window is stalled.
    private void ScheduleUpdate()
    {
        bool batch;
        lock (gate)
        {
            if (posted || shutdown != null) return;
            // A prior UI post may have drained this frame between enqueue and scheduling.
            if (pending.Count == 0 && lastDispatchedState == state) return;
            posted = true;
            batch = state == StudioState.Running && lastDispatchedState == state;
        }
        if (batch) _ = PostBatchAsync();
        else PostUpdate();
    }

    // A continuous stream of posted messages can starve WM_TIMER and WM_PAINT.
    // Let frames accumulate in the bounded queue for one display interval.
    private async Task PostBatchAsync()
    {
        try { await Task.Delay(16, Cancellation).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* Publish terminal state without waiting. */ }
        lock (gate)
            if (shutdown != null) return;
        PostUpdate();
    }

    private void PostUpdate()
    {
        try { ui.Post(_ => Dispatch(), null); }
        catch (InvalidOperationException) { _ = StopAsync(); }
    }

    private void Dispatch()
    {
        StudioSnapshot snapshot;
        lock (gate)
        {
            posted = false;
            if (shutdown != null) return;
            snapshot = new(state, [.. pending], dropped);
            lastDispatchedState = state;
            pending.Clear();
        }
        Updated?.Invoke(snapshot);
    }

    private void Record(StudioState next)
    {
        if (next != StudioState.Running) RunningBackend = null;
        state = next;
        log.Add(new(next, Mode, dropped, clock.Elapsed));
    }

    public Task<bool> StopAsync()
    {
        lock (gate)
        {
            if (shutdown != null) return shutdown;
            pending.Clear();
            Updated = null;
            Record(StudioState.Stopping);
            shutdown = DrainAsync();
            return shutdown;
        }
    }

    private async Task<bool> DrainAsync()
    {
        cancellation ??= lifetime.CancelAsync();
        var drain = Task.WhenAll(cancellation, worker);
        bool clean = false;
        try
        {
            await drain.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            clean = await worker.ConfigureAwait(false);
        }
        catch (Exception) { /* Deadline or a failing cancellation callback. */ }
        finally
        {
            _ = drain.ContinueWith(t =>
            {
                _ = t.Exception;
                lifetime.Dispose();
            }, TaskScheduler.Default);
        }
        lock (gate) Record(clean ? StudioState.Stopped : StudioState.CleanupIncomplete);
        return clean;
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
