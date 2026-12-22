using Csi.Research.Replay;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading.Channels;

namespace Csi.Research;

[SupportedOSPlatform("windows")]
public sealed class PipeBackend : IResearchBackend
{
    private sealed class Call(long id, string name, JsonElement? data)
    {
        internal readonly long Id = id;
        internal readonly string Name = name;
        internal readonly JsonElement? Data = data;
        internal readonly TaskCompletionSource<BackendReply> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Sent;
        internal bool CancelRequested;
        internal Timer? Timeout;
    }

    private readonly BridgeOptions options;
    private readonly string mode;
    private readonly object gate = new();
    private readonly SignalFeed signals = new();
    private readonly Dictionary<long, Call> pending = [];
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource<BackendReply> stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? startup;
    private Task reader = Task.CompletedTask, writer = Task.CompletedTask;
    private OwnedChild? child;
    private long lastId, discardThrough = -1;
    private bool ready, closing, streaming, abandonedStream;
    private bool withdrawing;
    private Guid? publishedRound;
    private string? failure;
    private Call? stop;
    // Only first-frame startup may wait for cold CUDA kernel compilation.
    // Stop requests and a stalled running stream retain their short deadlines.
    internal TimeSpan PreviewStartup => options.WarmCamera ? TimeSpan.FromSeconds(41) : Deadline;
    // A calibration round waits for radio readiness before starting the preview.
    internal TimeSpan CalibrationStartup => options.WarmCamera ? TimeSpan.FromSeconds(20) + PreviewStartup : TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    public PipeBackend(BridgeOptions options) : this(options, ResearchMode.Offline) { }

    public PipeBackend(BridgeOptions options, ResearchMode mode)
    {
        this.options = options;
        Preview = new(this, gate);
        Calibration = new(this);
        Datasets = new(this);
        Models = new(this);
        Mode = mode;
        this.mode = mode switch
        {
            ResearchMode.Synthetic => "synthetic",
            ResearchMode.Live => "live",
            ResearchMode.Offline => "offline",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    public Guid Session { get; } = Guid.NewGuid();
    public CalibrationSession Calibration { get; }
    public DatasetSession Datasets { get; }
    public ModelSession Models { get; }
    public PreviewSession Preview { get; }

    // At most five immutable histories (two validation, two test, one check)
    // for the latest explicitly evaluated selection, only in this session.
    private readonly List<ModelEvaluation> evaluations = [];
    private OfflineReplaySource? replay;

    private void ClearReplay()
    {
        replay?.Revoke();
        replay = null;
        evaluations.Clear();
    }

    public OfflineReplaySource BindReplay(DatasetSelection selection, string split,
        CancellationToken selectionChanged, TimeProvider? clock = null)
    {
        lock (gate)
        {
            if (!ready || closing || withdrawing || pending.Values.Any(c => c.Name == "datasetWithdraw") ||
                Mode != ResearchMode.Offline || !selectionChanged.CanBeCanceled || selectionChanged.IsCancellationRequested)
                throw new BackendException("denied");
            var source = new OfflineReplaySource(this, selection, split, selectionChanged, clock ?? TimeProvider.System);
            replay?.Revoke();
            return replay = source;
        }
    }

    internal ModelEvaluation[] ReplayHistories(OfflineReplaySource source)
    {
        lock (gate)
        {
            if (source != replay || !source.Access.Available) throw new BackendException("denied");
            return evaluations.Where(e => e.Selection == source.Access.Selection && e.Split == source.Access.Split)
                .OrderBy(e => e.Model, StringComparer.Ordinal).ToArray();
        }
    }

    internal Microsoft.Win32.SafeHandles.SafePipeHandle? ControlHandle =>
        ready && !closing ? child?.Pipe.SafePipeHandle : null;
    public ResearchMode Mode { get; }
    public async IAsyncEnumerable<SignalFrame> ReadAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var frame in signals.ReadAsync(ct).ConfigureAwait(false))
            if (frame.Sequence > Volatile.Read(ref discardThrough)) yield return frame;
    }

    public Task StartAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (closing || startup != null) throw new InvalidOperationException();
            startup = Task.Run(() => StartCoreAsync(ct));
            return startup;
        }
    }

    private async Task StartCoreAsync(CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        budget.CancelAfter(Deadline);
        try
        {
            budget.Token.ThrowIfCancellationRequested();
            var owned = new OwnedChild(options);
            lock (gate)
            {
                if (closing) { owned.Dispose(); throw new BackendException("cancelled"); }
                child = owned;
            }
            await owned.ConnectAsync(budget.Token).ConfigureAwait(false);
            Call hello;
            lock (gate)
            {
                if (closing) throw new BackendException("cancelled");
                hello = Add("hello", JsonSerializer.SerializeToElement(new { mode }));
                reader = Task.Run(() => ReadPumpAsync(owned.Pipe, lifetime.Token));
                writer = Task.Run(() => WritePumpAsync(owned.Pipe, lifetime.Token));
            }
            var reply = await hello.Result.Task.WaitAsync(budget.Token).ConfigureAwait(false);
            if (!reply.Ok) throw new BackendException(reply.Code);
            lock (gate)
            {
                if (closing) throw new BackendException(failure ?? "cancelled");
                ready = true;
            }
        }
        catch (Exception e)
        {
            string code;
            lock (gate)
            {
                // A reader fault can cancel the linked handshake token before
                // WaitAsync resumes. Preserve the initiating fault in that race.
                code = failure ?? (e is BackendException error ? error.Code :
                    ct.IsCancellationRequested || lifetime.IsCancellationRequested ? "cancelled" :
                    budget.IsCancellationRequested ? "timeout" : "unavailable");
                if (!closing) BeginClose(code);
            }
            ct.ThrowIfCancellationRequested();
            throw new BackendException(code);
        }
    }

    public Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken ct)
    {
        // Never accept a caller-supplied pipe destination.
        if (command is "modelEvaluate" or "replayWindows" || command.StartsWith("dataset", StringComparison.Ordinal)) return Task.FromResult(Wire.Error("denied"));
        if (command.StartsWith("calibration", StringComparison.Ordinal) || command == "previewStart") return Task.FromResult(Wire.Error("denied"));
        if (command == "previewStop" && Mode == ResearchMode.Live)
            return payload == null || payload.Value.ValueKind == JsonValueKind.Null
                ? Preview.StopAsync() : Task.FromResult(Wire.Error("invalid_request"));
        return SendCoreAsync(command, payload, ct);
    }

    internal async Task<BackendReply> WithdrawAsync(JsonElement request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var error = Wire.ValidateCommand("datasetWithdraw", request, Mode);
        if (error != null) return Wire.Error(error);
        Task<BackendReply> barrier;
        lock (gate)
        {
            if (withdrawing || pending.Values.Any(c => c.Name is "datasetWithdraw" or "streamStop"))
                return Wire.Error("busy");
            withdrawing = true;
            ClearReplay();
            foreach (var call in pending.Values.Where(c => !c.Sent &&
                         c.Name is "datasetList" or "datasetDetails" or "datasetExport" or "modelEvaluate" or "replayWindows").ToArray())
            {
                Remove(call);
                call.Result.TrySetResult(Wire.Error("cancelled"));
            }
            // One ordered request cancels all sent work at the owner, even
            // if the dedicated cancel slot is waiting for an earlier ACK.
            barrier = SendCoreAsync("datasetDrain", null, CancellationToken.None);
        }
        try
        {
            // Cancel only the caller's wait. The owner still owes a terminal
            // reply for this barrier, even if deletion is no longer wanted.
            var drained = await barrier.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (!drained.Ok) return drained;
            return await SendCoreAsync("datasetWithdraw", request, ct).ConfigureAwait(false);
        }
        finally
        {
            // Completes inline for a retired barrier. On early cancellation
            // the observer retains admission without retaining a deletion path.
            _ = RetireWithdrawalAsync(barrier);
        }
    }

    private async Task RetireWithdrawalAsync(Task<BackendReply> barrier)
    {
        try { await barrier.ConfigureAwait(false); }
        catch (Exception) { Fail("unavailable"); }
        finally { lock (gate) withdrawing = false; }
    }

    internal async Task<BackendReply> SendCoreAsync(string command, JsonElement? payload, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var error = Wire.ValidateCommand(command, payload, Mode);
        if (error != null) return Wire.Error(error);
        Call? call = null;
        lock (gate)
        {
            if (!ready || closing && !(abandonedStream && command == "stop"))
                return Wire.Error(failure ?? "unavailable");
            if ((withdrawing || pending.Values.Any(c => c.Name == "datasetWithdraw")) &&
                command is "datasetList" or "datasetDetails" or "datasetExport" or "modelEvaluate" or "replayWindows" or "journalStart" or "streamStop")
                return Wire.Error("busy");
            if (command == "stop")
            {
                if (!closing) BeginClose(null);
            }
            else
            {
                if (command == "cancel")
                {
                    var id = payload!.Value.GetProperty("id").GetInt64();
                    // Next marks a call sent under this same gate. An unsent target
                    // can be withdrawn without either request crossing the pipe.
                    if (pending.TryGetValue(id, out var target) &&
                        target.Name is "datasetDrain" or "previewStop" or "calibrationCancel" or "calibrationStart")
                        return Wire.Error("denied");
                    if (target != null && !target.Sent && target.Name != "cancel")
                    {
                        Remove(target);
                        target.Result.TrySetResult(Wire.Error("cancelled"));
                        return Wire.Success();
                    }
                    if (pending.Values.Any(c => c.Name == "cancel")) return Wire.Error("busy");
                }
                else
                {
                    if (command is "journalStart" or "recordingStart" or "streamStop" &&
                        pending.Values.Any(c => c.Name == "streamStop")) return Wire.Error("busy");
                    if (command is "streamStop" or "datasetDrain")
                    {
                        foreach (var start in pending.Values.Where(c => !c.Sent &&
                                     c.Name is "journalStart" or "recordingStart").ToArray())
                        {
                            Remove(start);
                            start.Result.TrySetResult(Wire.Error("cancelled"));
                        }
                    }
                    if (command == "calibrationCancel")
                    {
                        var start = pending.Values.FirstOrDefault(c => !c.Sent && c.Name == "calibrationStart"
                            && c.Data!.Value.GetProperty("round").GetGuid() == payload!.Value.GetProperty("round").GetGuid());
                        if (start != null)
                        {
                            Remove(start);
                            start.Result.TrySetResult(Wire.Error("cancelled"));
                            return Wire.Success();
                        }
                    }
                    if (command == "previewStop")
                    {
                        var start = pending.Values.FirstOrDefault(c => !c.Sent && c.Name == "previewStart");
                        if (start != null)
                        {
                            Remove(start);
                            start.Result.TrySetResult(Wire.Error("cancelled"));
                        }
                    }
                    // Reserve one slot for each independent stop barrier.
                    int limit = 14;
                    if (Mode != ResearchMode.Synthetic && command is not ("streamStop" or "datasetDrain") &&
                        !pending.Values.Any(c => c.Name is "streamStop" or "datasetDrain")) limit--;
                    if (Preview.NeedsStopSlot && command is not ("previewStop" or "calibrationCancel") &&
                        !pending.Values.Any(c => c.Name is "previewStop" or "calibrationCancel")) limit--;
                    if (pending.Values.Count(c => c.Name != "cancel") >= limit) return Wire.Error("busy");
                }
                // Retain only validated fields, never the caller's backing document.
                var data = command switch
                {
                    "journalStart" or "recordingStart" => StreamCommands.Copy(payload!.Value),
                    "datasetList" or "datasetDetails" or "datasetExport" or "modelEvaluate" or "replayWindows" or "datasetWithdraw" => payload,
                    "previewStart" or "calibrationStart" or "calibrationStatus" or "calibrationCancel" or "calibrationApprove" => payload,
                    "cancel" => JsonSerializer.SerializeToElement(new { id = payload!.Value.GetProperty("id").GetInt64() }),
                    "syntheticStart" => JsonSerializer.SerializeToElement(new { hz = payload!.Value.GetProperty("hz").GetInt32() }),
                    _ => (JsonElement?)null
                };
                call = Add(command, data);
            }
        }
        if (call == null) return await stopped.Task.WaitAsync(ct).ConfigureAwait(false);
        using var registration = ct.Register(() => Cancel(call, ct));
        return await call.Result.Task.ConfigureAwait(false);
    }

    // All transitions and admission decisions run under gate. Pumps never hold it across I/O.
    private Call Add(string name, JsonElement? data)
    {
        var call = new Call(checked(++lastId), name, data);
        pending.Add(call.Id, call);
        if (name != "stop")
            call.Timeout = new Timer(_ =>
            {
                lock (gate)
                    if (!closing && pending.ContainsKey(call.Id)) BeginClose("timeout");
            }, null, name is "datasetList" or "datasetDetails" or "datasetExport" or "modelEvaluate" or "replayWindows" or "datasetWithdraw"
                ? TimeSpan.FromMinutes(2) : name == "previewStart" ? PreviewStartup : Deadline, Timeout.InfiniteTimeSpan);
        wake.Writer.TryWrite(true);
        return call;
    }

    private void Remove(Call call)
    {
        pending.Remove(call.Id);
        call.Timeout?.Dispose();
    }

    private void Cancel(Call call, CancellationToken ct)
    {
        lock (gate)
        {
            // A sent approval may have passed the install gate. A local token
            // cannot establish the outcome of that filesystem transaction.
            bool completed = call.Sent && call.Name == "calibrationApprove"
                ? call.Result.TrySetResult(Wire.Error("indeterminate"))
                : call.Result.TrySetCanceled(ct);
            if (!completed) return;
            if (!call.Sent) Remove(call);
            else if (call.Name != "cancel")
            {
                call.CancelRequested = true;
                call.Timeout?.Change(Deadline, Timeout.InfiniteTimeSpan);
                wake.Writer.TryWrite(true);
            }
        }
    }

    private Call? Next()
    {
        if (closing) return stop is { Sent: false } ? stop : null;
        var cancel = pending.Values.FirstOrDefault(c => c.Name == "cancel");
        if (cancel == null)
        {
            var target = pending.Values.FirstOrDefault(c => c.CancelRequested);
            if (target != null)
            {
                target.CancelRequested = false;
                cancel = Add("cancel", JsonSerializer.SerializeToElement(new { id = target.Id }));
            }
        }
        if (cancel is { Sent: false }) return cancel;
        return pending.Values.Where(c => !c.Sent).MinBy(c => c.Id);
    }

    private async Task WritePumpAsync(Stream pipe, CancellationToken ct)
    {
        try
        {
            while (await wake.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                wake.Reader.TryRead(out _);
                while (true)
                {
                    Call? call;
                    lock (gate)
                    {
                        call = Next();
                        if (call == null) break;
                        call.Sent = true;
                    }
                    await pipe.WriteAsync(Wire.Request(Session, call.Id, call.Name, call.Data), ct).ConfigureAwait(false);
                    if (call.Name == "stop") return;
                }
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (Exception) { Fail("unavailable"); }
    }

    private async Task ReadPumpAsync(Stream pipe, CancellationToken ct)
    {
        long sequence = -1, elapsed = -1;
        string? model = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var message = await Wire.ReceiveAsync(pipe, ct).ConfigureAwait(false);
                var (id, name, data) = Wire.Envelope(message, Session);
                if (id == 0)
                {
                    Wire.Require(streaming);
                    var frame = Wire.Signal(data, Session, sequence, elapsed);
                    if (Mode != ResearchMode.Synthetic)
                    {
                        Wire.Require(frame.Model == model && model switch
                        {
                            "v1" => frame.Threshold == null &&
                                frame.State is "unavailable" or "uncertain" or "standing" or "sitting" or "walking",
                            "v2" => frame.Threshold > 0 &&
                                frame.State is "unavailable" or "uncertain" or "standing" or "sitting" or "moving" or "stationary",
                            _ => frame.Threshold == null && frame.State == "unavailable"
                        });
                        Wire.Require(frame.Links.Length is 0 or 2 &&
                            (frame.Links.Length != 0 || frame.State == "unavailable"));
                        foreach (var link in frame.Links)
                            Wire.Require(link.From is "a" or "b" && link.To is "a" or "b" &&
                                link.From != link.To && link.Packets > 0 && link.Spread >= 0 &&
                                link.RssiDbm is null or >= -128 and <= 127 && link.PhaseRad == null && link.Amplitude == null);
                        if (frame.Links.Length == 2) Wire.Require(frame.Links[0].From != frame.Links[1].From);
                    }
                    sequence = frame.Sequence;
                    elapsed = frame.ElapsedUs;
                    signals.Publish(frame);
                    continue;
                }
                lock (gate)
                {
                    if (!pending.TryGetValue(id, out var call) || !call.Sent || call.Name != name)
                        throw new BackendException("protocol_error");
                    var result = Wire.Reply(message, name, data, call.Data, mode, signals.Dropped, out var evaluation);
                    if (evaluation != null && !closing && !withdrawing && !call.Result.Task.IsCompleted)
                    {
                        if (evaluations.Count > 0 && evaluations[0].Selection != evaluation.Selection)
                            evaluations.Clear();
                        evaluations.RemoveAll(e => e.Split == evaluation.Split && e.Model == evaluation.Model);
                        evaluations.Add(evaluation);
                    }
                    if (result.Ok && name is "calibrationStart" or "previewStart") publishedRound = null;
                    if (result.Ok && name == "calibrationApprove")
                        publishedRound = call.Data!.Value.GetProperty("round").GetGuid();
                    if (name == "syntheticStart" && result.Ok) streaming = true;
                    if (result.Ok && name is "journalStart" or "recordingStart")
                    {
                        model = call.Data!.Value.GetProperty("model").GetString();
                        if (model == "none") model = null;
                        streaming = true;
                        Volatile.Write(ref discardThrough, sequence);
                        // A local cancellation cannot undo a committed start.
                        // Keep draining validated replies and events while the
                        // normal stop watchdog gives the owner time to flush.
                        if (call.Result.Task.IsCanceled && !closing)
                        {
                            abandonedStream = true;
                            BeginClose(null);
                        }
                    }
                    if (name == "datasetDrain" && result.Ok)
                        Wire.Require(!pending.Values.Any(c => c.Name is "datasetList" or "datasetDetails" or "datasetExport" or "modelEvaluate" or "replayWindows"));
                    if (name is "streamStop" or "datasetDrain" && (result.Ok || result.Code == "unavailable"))
                    {
                        streaming = false;
                        Volatile.Write(ref discardThrough, sequence);
                    }
                    Remove(call);
                    // During teardown keep a real preview failure, but don't
                    // let a late success mask a failed shutdown.
                    if (!closing || name is not ("previewStop" or "calibrationCancel") || !result.Ok)
                        call.Result.TrySetResult(result);
                    if (call == stop) return;
                    wake.Writer.TryWrite(true);
                }
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (BackendException e) { Fail(e.Code); }
        catch (IOException) { Fail("unavailable"); }
        catch (Exception) { Fail("protocol_error"); }
    }

    private void Fail(string code)
    {
        lock (gate)
        {
            if (!closing) BeginClose(code);
            else stop?.Result.TrySetResult(Wire.Error(code));
        }
    }

    internal void CloseAfterPreviewFailure()
    {
        lock (gate)
            if (!closing)
            {
                abandonedStream = true;
                BeginClose(null);
            }
    }

    private void BeginClose(string? error)
    {
        var start = Stopwatch.GetTimestamp();
        closing = true;
        ClearReplay();
        // Generic stop certifies teardown only. In particular it cannot stand
        // in for a missing round-specific decision after a possible install.
        var approvals = pending.Values.Where(c => c.Name == "calibrationApprove" && c.Sent)
            .Select(c => c.Data!.Value.GetProperty("round").GetGuid()).ToHashSet();
        if (publishedRound is Guid round) approvals.Add(round);
        var uncertain = approvals.Count == 0 ? null : UnconfirmedAsync(stopped.Task);
        Preview.Disconnect(uncertain == null ? error : null, uncertain ?? stopped.Task);
        failure = error;
        foreach (var call in pending.Values.ToArray())
        {
            if (call.Name == "calibrationApprove" && call.Sent)
                call.Result.TrySetResult(Wire.Error("indeterminate"));
            else if (call.Name == "calibrationCancel" &&
                     approvals.Contains(call.Data!.Value.GetProperty("round").GetGuid()))
                _ = CompletePreviewStopAsync(call, uncertain);
            else if (error == null && call.Name is "previewStop" or "calibrationCancel")
                _ = CompletePreviewStopAsync(call);
            else
                call.Result.TrySetResult(Wire.Error(error ?? "cancelled"));
            call.Timeout?.Dispose();
            if (!call.Sent) Remove(call);
        }
        signals.Close(error);
        if (ready && error == null) stop = Add("stop", null);
        _ = Task.Run(() => ShutdownAsync(start));
    }

    // A graceful stop supersedes pending previewStop requests. Shutdown
    // drains the frame pump independently, so the barrier can await its
    // terminal result without delaying the shutdown watchdog.
    private static async Task<BackendReply> UnconfirmedAsync(Task<BackendReply> shutdown)
    {
        try { await shutdown.ConfigureAwait(false); }
        catch (BackendException) { /* DisposeAsync separately reports teardown failure. */ }
        return Wire.Error("indeterminate");
    }

    private async Task CompletePreviewStopAsync(Call call, Task<BackendReply>? outcome = null)
    {
        try { call.Result.TrySetResult(await (outcome ?? stopped.Task).ConfigureAwait(false)); }
        catch (BackendException error) { call.Result.TrySetResult(Wire.Error(error.Code)); }
    }

    private async Task ShutdownAsync(long start)
    {
        TimeSpan Remaining(int seconds) =>
            TimeSpan.FromTicks(Math.Max(0, (TimeSpan.FromSeconds(seconds) - Stopwatch.GetElapsedTime(start)).Ticks));
        var reply = Wire.Success();
        try
        {
            if (stop != null)
            {
                reply = await stop.Result.Task.WaitAsync(Remaining(2)).ConfigureAwait(false);
                if (reply.Ok) await child!.WaitAsync().WaitAsync(Remaining(2)).ConfigureAwait(false);
            }
        }
        catch (TimeoutException) { reply = Wire.Error("timeout"); }
        catch (Exception) { reply = Wire.Error("unavailable"); }

        OwnedChild? owned;
        lock (gate) owned = child;
        try
        {
            owned?.Terminate();
            lifetime.Cancel();
            owned?.Pipe.Dispose();
            // The caller observes startup failure or cancellation. Only its completion
            // matters for teardown, while pump and process failures must still surface.
            var started = startup?.ContinueWith(static _ => { }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default) ?? Task.CompletedTask;
            await Task.WhenAll(reader, writer, Preview.Drained, owned?.WaitAsync() ?? Task.CompletedTask, started)
                .WaitAsync(Remaining(3)).ConfigureAwait(false);
            owned?.Dispose();
            lifetime.Dispose();
            stopped.TrySetResult(reply);
        }
        catch (Exception)
        {
            owned?.Dispose();
            lifetime.Dispose();
            stopped.TrySetException(new BackendException("cleanup_incomplete"));
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (!closing) BeginClose(null);
        }
        var reply = await stopped.Task.ConfigureAwait(false);
        if (Mode == ResearchMode.Live && !reply.Ok)
            throw new BackendException(reply.Code);
    }
}
