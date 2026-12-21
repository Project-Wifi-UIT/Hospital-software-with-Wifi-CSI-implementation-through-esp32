using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;

namespace Csi.Research;

internal sealed class SignalFeed
{
    private long dropped;
    private int claimed;
    private readonly Channel<SignalFrame> frames;

    internal SignalFeed()
    {
        frames = Channel.CreateBounded<SignalFrame>(
            new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest },
            _ => Interlocked.Increment(ref dropped));
    }

    internal long Dropped => Interlocked.Read(ref dropped);
    internal void Publish(SignalFrame frame) => frames.Writer.TryWrite(frame);

    internal void Close(string? error = null)
    {
        frames.Writer.TryComplete(error == null ? null : new BackendException(error));
        while (frames.Reader.TryRead(out _)) { }
    }

    internal async IAsyncEnumerable<SignalFrame> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (Interlocked.Exchange(ref claimed, 1) != 0) throw new InvalidOperationException();
        while (await frames.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            if (frames.Reader.TryRead(out var frame)) yield return frame;
        }
    }
}

public sealed class SyntheticBackend : IResearchBackend
{
    public Guid Session { get; } = Guid.NewGuid();
    public ResearchMode Mode => ResearchMode.Synthetic;
    private readonly object gate = new();
    private readonly SignalFeed signals = new();
    private readonly CancellationTokenSource lifetime = new();
    private Task? pump;
    private bool stopped;
    private int hz = 25;

    public Task StartAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (stopped || pump != null) throw new InvalidOperationException();
            pump = GenerateAsync(lifetime.Token);
        }
        return Task.CompletedTask;
    }

    public async Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (stopped || pump == null) return Wire.Error("unavailable");
            if (Wire.ValidateCommand(command, payload, Mode) is string error) return Wire.Error(error);
            switch (command)
            {
                case "health":
                    return Wire.Success(new { mode = "synthetic", collector = "idle", camera = "off", dropped = signals.Dropped });
                case "syntheticStart":
                    Volatile.Write(ref hz, payload!.Value.GetProperty("hz").GetInt32());
                    return Wire.Success(new { hz });
                case "cancel":
                    return Wire.Error("already_done");
            }
        }
        await DisposeAsync().ConfigureAwait(false);
        return Wire.Success();
    }

    public IAsyncEnumerable<SignalFrame> ReadAsync(CancellationToken ct) => signals.ReadAsync(ct);

    private async Task GenerateAsync(CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        long sequence = 0;
        long due = 0;
        int previousRate = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Publish on the synthetic sample timeline. Coarse timer wakeups can
                // deliver several samples together. Bound catch-up after a long pause.
                int rate = Volatile.Read(ref hz);
                long step = TimeSpan.TicksPerSecond / rate;
                long now = clock.Elapsed.Ticks;
                if (rate != previousRate || now - due > 3 * step) due = now;
                previousRate = rate;
                if (due > now)
                {
                    int delay = (int)Math.Ceiling((due - now) / (double)TimeSpan.TicksPerMillisecond);
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                    continue;
                }
                var time = TimeSpan.FromTicks(due);
                due += step;
                var amplitude = 0.5 + 0.2 * Math.Sin(2 * time.TotalSeconds);
                signals.Publish(new(Session, sequence++, time.Ticks / 10,
                    [new("sim-a", "sim-b", amplitude, null, -55, 0.02, 1),
                     new("sim-b", "sim-a", 1 - amplitude, null, -57, 0.03, 1)],
                    null, "synthetic", null));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (!stopped)
            {
                stopped = true;
                lifetime.Cancel();
                lifetime.Dispose();
                signals.Close();
            }
        }
        if (pump != null) await pump.ConfigureAwait(false);
    }
}
