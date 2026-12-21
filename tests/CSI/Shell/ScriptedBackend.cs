using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Csi.Research;

namespace Csi.Research.ShellChecks;

// Test-only deterministic backend double. In-process channel only: no pipes, no
// processes, no network, no hardware.
internal sealed class ScriptedBackend : IResearchBackend
{
    private readonly Channel<SignalFrame> frames = Channel.CreateUnbounded<SignalFrame>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly TaskCompletionSource disposeGate =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int disposeCount;

    public Guid Session { get; } = Guid.NewGuid();
    public ResearchMode Mode => ResearchMode.Synthetic;
    public bool FailStart { get; set; }
    public bool StallDispose { get; set; }
    public int DisposeCount => disposeCount;

    public Task StartAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (FailStart) throw new InvalidOperationException("scripted start failure");
        return Task.CompletedTask;
    }

    public Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken ct) =>
        Task.FromResult(new BackendReply(true, "ok", null));

    public async IAsyncEnumerable<SignalFrame> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        while (await frames.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            while (frames.Reader.TryRead(out var frame))
                yield return frame;
        }
    }

    public void Push(SignalFrame frame) => frames.Writer.TryWrite(frame);

    public void PushFrame(long sequence, long elapsedUs)
    {
        Push(new SignalFrame(Session, sequence, elapsedUs,
            [new LinkSample("sim-a", "sim-b", 0.5, null, -55, 0.02, 1),
             new LinkSample("sim-b", "sim-a", 0.5, null, -57, 0.03, 1)],
            null, "synthetic", null));
    }

    public void Complete() => frames.Writer.TryComplete();

    public void ReleaseDispose() => disposeGate.TrySetResult();

    public async ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref disposeCount);
        if (StallDispose) await disposeGate.Task.ConfigureAwait(false);
        frames.Writer.TryComplete();
    }
}
