using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Csi.Research;

public sealed record PreviewStatus(string State, string Backend = "none", long Sequence = 0,
    long ElapsedUs = -1, long Dropped = 0, double ScoreHz = 0, double PreviewFps = 0);

/// <summary>One Live preview per bridge. Start only on explicit consent. The token
/// remains active after startup. Cancel or await StopAsync on withdrawal or page exit.</summary>
[SupportedOSPlatform("windows")]
public sealed class PreviewSession
{
    public const int Width = 640, Height = 360, FrameSize = Width * Height * 3;

    private sealed class Run(NamedPipeServerStream pipe)
    {
        internal readonly NamedPipeServerStream Pipe = pipe;
        internal readonly CancellationTokenSource Lifetime = new();
        internal readonly TaskCompletionSource<bool> First = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationTokenRegistration Registration;
        internal Task Pump = Task.CompletedTask;
        internal Task<BackendReply>? Stop;
        internal Guid? Round;
        internal PreviewHandle? Handle;
        internal bool Reviewing, Published;
        internal byte[]? Latest;
    }

    private readonly PipeBackend owner;
    private readonly object gate;
    private Run? current;
    // Cleanup failure closes this backend. No subsequent idle stop or
    // disconnect can turn an unconfirmed release into a success.
    private BackendReply? stopFailure;
    private (Guid Id, BackendReply Result)? lastRound;
    private PreviewStatus status = new("off");
    internal Task Drained { get; private set; } = Task.CompletedTask;
    internal bool NeedsStopSlot => current != null;

    internal PreviewSession(PipeBackend owner, object gate)
    {
        this.owner = owner;
        this.gate = gate;
    }

    public PreviewStatus Status { get { lock (gate) return status; } }

    /// <summary>Each consumer keeps its own handle. A drained preview grants no
    /// access to a subsequent calibration or a different consumer.</summary>
    public PreviewHandle CreateHandle() => new(this);

    public sealed class PreviewHandle
    {
        private readonly PreviewSession session;
        // Accessed only under session.gate. Never retain pixels or metrics.
        internal PreviewStatus Terminal = new("off");
        internal PreviewHandle(PreviewSession session) => this.session = session;

        public Task<BackendReply> StartAsync(bool consent, CancellationToken ct) =>
            session.BeginAsync(consent, null, null, ct, this);

        public PreviewStatus Status
        {
            get
            {
                lock (session.gate)
                    return session.current?.Handle == this ? session.status : Terminal;
            }
        }

        public bool TryCopyLatest(Span<byte> destination, out PreviewStatus snapshot)
        {
            lock (session.gate)
            {
                if (session.current?.Handle == this)
                    return session.TryCopyLatest(destination, out snapshot);
                snapshot = Terminal;
                return false;
            }
        }

        public Task<BackendReply> StopAsync()
        {
            lock (session.gate)
            {
                if (session.stopFailure != null) return Task.FromResult(session.stopFailure);
                return session.current is { } run && run.Handle == this
                    ? session.End(run, "off") : Task.FromResult(Wire.Success());
            }
        }
    }

    /// <summary>Copy into a reusable RGB24 buffer. Clear the caller's display and
    /// buffer on false and on deactivation. No image is retained by the status.</summary>
    public bool TryCopyLatest(Span<byte> destination, out PreviewStatus snapshot)
    {
        lock (gate)
        {
            snapshot = status;
            if (current?.Latest is not { } pixels || status.State != "running") return false;
            pixels.CopyTo(destination);
            return true;
        }
    }

    internal bool TryCopyRound(Guid round, Span<byte> destination, out PreviewStatus snapshot)
    {
        lock (gate)
        {
            if (current is { Stop: null, Reviewing: false } run && run.Round == round)
                return TryCopyLatest(destination, out snapshot);
            snapshot = new("off");
            return false;
        }
    }

    public Task<BackendReply> StartAsync(bool consent, CancellationToken ct) =>
        BeginAsync(consent, null, null, ct);

    internal async Task<BackendReply> BeginAsync(bool consent, Guid? round, CalibrationRequest? options,
        CancellationToken ct, PreviewHandle? handle = null)
    {
        ct.ThrowIfCancellationRequested();
        Run run;
        Task<BackendReply> request;
        lock (gate)
        {
            // Status belongs to this attempt even when admission fails before pipe creation.
            if (handle != null && current?.Handle != handle) handle.Terminal = new("off");
            if (stopFailure != null) return handle == null ? stopFailure : Wire.Error("cleanup_failed");
            if (current != null) return Wire.Error("busy");
            if (!consent || owner.Mode != ResearchMode.Live)
            {
                status = new("denied");
                return Wire.Error("denied");
            }
            if (owner.ControlHandle is not { } control) return Wire.Error("unavailable");
            string pipe = $"csi-preview-{Guid.NewGuid():N}";
            try { run = new(PreviewPipe.CreateServer(pipe)); }
            catch (IOException) { status = new("unavailable"); return Wire.Error("unavailable"); }
            run.Round = round;
            run.Handle = handle;
            current = run;
            status = new("starting");
            var data = options == null ? JsonSerializer.SerializeToElement(new { consent, camera = "hp", pipe })
                : JsonSerializer.SerializeToElement(new { round, pipe, study = options.Study, split = options.Split,
                    create = options.Create, record = options.Record, camera = options.Camera });
            request = owner.SendCoreAsync(round == null ? "previewStart" : "calibrationStart", data, CancellationToken.None);
            // With the writer excluded by gate, synchronous rejection means
            // no request crossed the pipe and no stop slot is needed.
            if (request.IsCompletedSuccessfully && !request.Result.Ok)
            {
                current = null;
                status = new("off");
                run.Pipe.Dispose();
                run.Lifetime.Dispose();
                return request.Result;
            }
            Drained = run.Pump = Task.Run(() => ReceiveAsync(run, control));
            run.Registration = ct.Register(() => End(run, "off"));
        }
        var result = await request.WaitAsync(ct).ConfigureAwait(false);
        if (!result.Ok)
            return await FinishRejectedStartAsync(run, result).ConfigureAwait(false);
        // Calibration is admitted before device readiness. Frames follow the radio check.
        if (round != null) return result;
        bool ready = await run.First.Task.WaitAsync(ct).ConfigureAwait(false);
        lock (gate)
        {
            if (!ready || current != run || run.Stop != null)
                return Wire.Error(status.State == "off" ? "cancelled" : "unavailable");
            status = status with { State = "running" };
            return result;
        }
    }

    private async Task<BackendReply> FinishRejectedStartAsync(Run run, BackendReply rejection)
    {
        // A peer rejection follows local admission. The owner still needs proof of release.
        var stopped = await End(run, rejection.Code == "denied" ? "denied" : "unavailable").ConfigureAwait(false);
        return stopped.Ok || run.Handle == null ? rejection : Wire.Error("cleanup_failed");
    }

    internal void EnterReview(Guid round)
    {
        lock (gate)
        {
            if (current is not { } run || run.Round != round || run.Stop != null) return;
            run.Reviewing = true;
            status = new("off");
            if (run.Latest != null) Array.Clear(run.Latest);
            run.Latest = null;
        }
    }

    internal Task<BackendReply> EndRound(Guid round, bool approved = false)
    {
        lock (gate)
        {
            // A lifetime callback can finish before the UI joins cancellation.
            // Retain only the last round's result, never a frame or a run.
            if (current is not { } run || run.Round != round)
                return Task.FromResult(lastRound is { } last && last.Id == round
                    ? last.Result : Wire.Error("already_done"));
            if (run.Stop is { } stop)
                return run.Published && !approved ? CancelPublishedAsync(stop) : stop;
            if (!approved) return End(run, "off");
            run.Published = true;
            Clear(run, "off");
            return run.Stop = FinishAsync(run, Task.FromResult(Wire.Success()));
        }
    }

    // Join the same cleanup as approval without reporting publication as cancellation.
    private static async Task<BackendReply> CancelPublishedAsync(Task<BackendReply> stop)
    {
        var reply = await stop.ConfigureAwait(false);
        return reply.Ok ? Wire.Error("already_done") : reply;
    }

    public Task<BackendReply> StopAsync()
    {
        lock (gate)
        {
            if (stopFailure != null) return Task.FromResult(stopFailure);
            if (current != null) return End(current, "off");
            status = new("off");
            return Task.FromResult(Wire.Success());
        }
    }

    private Task<BackendReply> End(Run run, string state)
    {
        lock (gate)
        {
            if (run.Stop != null) return run.Stop;
            if (current != run) return Task.FromResult(Wire.Success());
            Clear(run, state);
            // A committed start can win a cancellation race. Always issue a
            // separate, non-cancellable barrier, even while start is pending.
            var barrier = run.Round is Guid round
                ? owner.SendCoreAsync("calibrationCancel", JsonSerializer.SerializeToElement(new { round }), CancellationToken.None)
                : owner.SendCoreAsync("previewStop", null, CancellationToken.None);
            return run.Stop = FinishAsync(run, barrier);
        }
    }

    private async Task<BackendReply> FinishAsync(Run run, Task<BackendReply> barrier)
    {
        BackendReply reply;
        try { reply = await barrier.ConfigureAwait(false); }
        catch (BackendException error) { reply = Wire.Error(error.Code); }
        await run.Pump.ConfigureAwait(false);
        lock (gate)
        {
            if (run.Round != null) run.Lifetime.Dispose();
            if (current == run)
            {
                current = null;
                // Successful publication releases the camera but cannot certify cancellation.
                if (run.Round is Guid id) lastRound = run.Published ? null : (id, reply);
                if (!reply.Ok && !(run.Round != null && reply.Code == "already_done"))
                {
                    status = new("unavailable");
                    stopFailure = reply;
                    owner.CloseAfterPreviewFailure();
                }
            }
        }
        return reply;
    }

    internal void Disconnect(string? error, Task<BackendReply> shutdown)
    {
        // Keep a pending preview barrier alive. When shutdown itself owns
        // teardown, its terminal reply is the only confirmation available.
        if (current is not { Stop: null } run) return;
        Clear(run, error == null ? "off" : "unavailable");
        run.Stop = FinishAsync(run, error == null ? shutdown : Task.FromResult(Wire.Error(error)));
    }

    private void Clear(Run run, string state)
    {
        status = new(state);
        if (run.Handle != null) run.Handle.Terminal = status;
        run.Registration.Unregister();
        run.Lifetime.Cancel();
        run.First.TrySetResult(false);
        if (run.Latest != null) Array.Clear(run.Latest);
        run.Latest = null;
    }

    private async Task ReceiveAsync(Run run, SafePipeHandle control)
    {
        var header = new byte[40];
        var pixels = new byte[FrameSize];
        var previous = new PreviewStatus("starting");
        var clock = new Stopwatch();
        int count = 0;
        double fps = 0;
        var token = run.Lifetime.Token;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            deadline.CancelAfter(run.Round == null ? owner.PreviewStartup : owner.CalibrationStartup);
            await run.Pipe.WaitForConnectionAsync(deadline.Token).ConfigureAwait(false);
            PreviewPipe.Verify(control, run.Pipe);
            while (!token.IsCancellationRequested)
            {
                await run.Pipe.ReadExactlyAsync(header, deadline.Token).ConfigureAwait(false);
                var next = PreviewPipe.Parse(header, previous);
                await run.Pipe.ReadExactlyAsync(pixels, deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                // Detect a silent source before the bridge's 1.5 s cutoff.
                deadline.CancelAfter(1200);
                if (!clock.IsRunning) clock.Start();
                else count++;
                if (clock.ElapsedMilliseconds >= 1000)
                {
                    fps = count / clock.Elapsed.TotalSeconds;
                    clock.Restart();
                    count = 0;
                }
                lock (gate)
                {
                    if (current != run || token.IsCancellationRequested || run.Reviewing) return;
                    var spare = run.Latest ?? new byte[FrameSize];
                    run.Latest = pixels;
                    pixels = spare;
                    status = next with { State = run.Round == null ? status.State : "running", PreviewFps = fps };
                    previous = next;
                    run.First.TrySetResult(true);
                }
            }
        }
        catch (EndOfStreamException) when (run.Round != null)
        {
            // Closing the preview before blinded review is expected. Keep
            // the round lifetime and its reserved cancel slot until decision.
            EnterReview(run.Round.Value);
        }
        catch (OperationCanceledException) { _ = End(run, "stalled"); }
        catch (Exception) { _ = End(run, "unavailable"); }
        finally
        {
            Array.Clear(pixels);
            run.Pipe.Dispose();
            lock (gate) if (run.Round == null) run.Lifetime.Dispose();
        }
    }
}
