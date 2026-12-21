using Csi.Research;
using Csi.Research.Replay;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.Channels;

int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {++passed} {name}");
}

async Task Reject(Task task, string code, string name)
{
    try { await task; }
    catch (BackendException e) when (e.Code == code) { Check(true, name); return; }
    catch (OperationCanceledException) when (code == "cancelled") { Check(true, name); return; }
    throw new Exception(name);
}

var temp = Directory.CreateTempSubdirectory("replay-");
try
{
    string PathOf(string name) => Path.Combine(temp.FullName, name);
    var script = Path.GetFullPath("tests/CSI/ReplaySource/peer.py");
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
    var ct = timeout.Token;
    using var fixture = Process.Start(new ProcessStartInfo(args[0])
    {
        UseShellExecute = false, CreateNoWindow = true,
        ArgumentList = { "-I", "-B", script, "fixture", temp.FullName, args[1] }
    })!;
    await fixture.WaitForExitAsync(ct);
    Check(fixture.ExitCode == 0, "synthetic journal");
    var options = new BridgeOptions(args[0], script, temp.FullName);
    await using var owner = new PipeBackend(options);
    await owner.StartAsync(ct);
    var selected = (await owner.Datasets.ListAsync(0, 1, ct)).Items.Single().Selection;
    string Inventory() => string.Join("|", Directory.EnumerateFiles(temp.FullName, "*", SearchOption.AllDirectories)
        .Order().Select(p => p + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))));
    var before = Inventory();
    Check(!(await owner.SendAsync("replayWindows", null, ct)).Ok, "untyped bypass denied");
    var clock = new ManualClock();
    using var selection = new CancellationTokenSource();
    using var source = owner.BindReplay(selected, "check-v2", selection.Token, clock);
    await Reject(source.OpenAsync(source.Access, false, ct), "denied", "fresh consent required");
    await Reject(source.OpenAsync(source.Access with { Split = "test" }, true, ct), "denied", "wrong access");
    var snapshot = await source.OpenAsync(source.Access, true, ct);
    var timeline = ReplayTimeline.Validate(source.Access, snapshot, ct);
    Check(timeline.Points.Length == 135 && timeline.LastSecond == 144 && timeline.Find(30) < 0 &&
        timeline.Points[128].Second == 138 && timeline.Tracks.IsEmpty, "two pages, sparse gap, no scoring");
    Check(timeline.Points[0] is { Actual: null, Measured: true } &&
        timeline.Points[2] is { Actual: null, Measured: false, Links.IsEmpty: true } &&
        timeline.Points[0].Links[0] is { From: "b", To: "a", Packets: 50, Amplitude: null, PhaseRad: null },
        "unlabelled versus missing and opaque links");
    selection.Cancel();
    Check(!source.Access.Available, "selection cancellation");

    var activity = await owner.Models.EvaluateAsync(selected, "v1", "test", true, ct);
    // V1 is the only cached history. If the second grant lookup is
    // rejected, the first grant must still be checked against its own bytes.
    string marker = PathOf("change-grant");
    File.WriteAllText(marker, "");
    using var opening = owner.BindReplay(selected, "test", ct, new ManualClock());
    await Reject(opening.OpenAsync(opening.Access, true, ct), "unavailable",
        "rejected V2 lookup cannot release revoked V1 on open");
    Check(!opening.Access.Available, "initial approval drift invalidates binding");
    File.Delete(marker);
    var motion = await owner.Models.EvaluateAsync(selected, "v2", "test", true, ct);
    using var other = owner.BindReplay(selected, "validation", ct, new ManualClock());
    Check((await other.OpenAsync(other.Access, true, ct)).Histories.Count == 0, "no cross-split history");
    clock = new ManualClock();
    using var comparison = owner.BindReplay(selected, "test", ct, clock);
    Check(!other.Access.Available, "binding superseded");
    var combined = await comparison.OpenAsync(comparison.Access, true, ct);
    Check(combined.Histories.Count == 2 &&
        combined.Histories[0].Evaluations[0].History.SequenceEqual(activity.Evaluations[0].History) &&
        combined.Histories[1].Evaluations[0].History.SequenceEqual(motion.Evaluations[0].History),
        "exact verified histories");
    Check(before == Inventory(), "byte-identical pre/post inventory");
    async Task Paused(OfflineReplaySource current, string reason)
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = current.Access.Revoked.Register(() => signal.TrySetResult());
        await clock.Tick(ct);
        await signal.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Check(!current.Access.Available, reason);
    }
    await clock.Tick(ct);
    await clock.WaitForProbe(ct);
    Check(comparison.Access.Available, "valid paused probe rearmed");
    File.WriteAllText(marker, "v2-only");
    await Paused(comparison, "V2-only replacement cannot retain V1 while paused");
    File.Delete(marker);

    clock = new ManualClock();
    using var revoked = owner.BindReplay(selected, "test", ct, clock);
    await revoked.OpenAsync(revoked.Access, true, ct);
    File.WriteAllText(PathOf("revoke"), "");
    await Paused(revoked, "model approval lost while paused");
    File.Delete(PathOf("revoke"));

    await using (var second = new PipeBackend(options))
    {
        await second.StartAsync(ct);
        using var independent = second.BindReplay(selected, "test", ct, new ManualClock());
        Check((await independent.OpenAsync(independent.Access, true, ct)).Histories.Count == 0, "no cross-session history");
        await second.DisposeAsync();
        Check(!independent.Access.Available, "disconnect invalidates paused view");
    }

    File.WriteAllText(PathOf("delay"), "");
    async Task Started()
    {
        while (!File.Exists(PathOf("started"))) await Task.Delay(10, ct);
        File.Delete(PathOf("started"));
    }
    using var interrupted = owner.BindReplay(selected, "check-v2", ct);
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var load = interrupted.OpenAsync(interrupted.Access, true, stop.Token);
    await Started();
    stop.Cancel();
    await Reject(load, "cancelled", "interrupt second page");
    Check((await owner.SendAsync("health", null, ct)).Ok, "late terminal retired");
    using var draining = owner.BindReplay(selected, "check-v2", ct);
    load = draining.OpenAsync(draining.Access, true, ct);
    await Started();
    var withdrawal = owner.Datasets.WithdrawAsync(selected, true, ct);
    Check(!draining.Access.Available, "withdrawal revokes before deletion");
    await Reject(load, "cancelled", "drain running replay");
    Check(!(await withdrawal).Ok && (await owner.SendAsync("health", null, ct)).Ok, "drained, deletion stub denied");
    File.Delete(PathOf("delay"));

    await using (var bad = new PipeBackend(options))
    {
        await bad.StartAsync(ct);
        File.WriteAllText(PathOf("bad"), "");
        using var malformed = bad.BindReplay(selected, "test", ct);
        await Reject(malformed.OpenAsync(malformed.Access, true, ct), "protocol_error", "private alias rejected");
        File.Delete(PathOf("bad"));
    }
    clock = new ManualClock();
    using var paused = owner.BindReplay(selected, "test", ct, clock);
    await paused.OpenAsync(paused.Access, true, ct);
    var path = PathOf("recordings/pilot/test.json");
    File.WriteAllText(path, File.ReadAllText(path).Replace("TRAIN", "REVOKED"));
    await Paused(paused, "permission lost while paused");
    Console.WriteLine($"{passed} checks passed");
}
finally { temp.Delete(true); }

// Advance only the next scheduled probe. The test timeout remains on wall time.
sealed class ManualClock : TimeProvider
{
    private readonly Channel<Action> probes = Channel.CreateUnbounded<Action>();
    public async Task WaitForProbe(CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        await probes.Reader.WaitToReadAsync(budget.Token);
    }
    public async Task Tick(CancellationToken ct) => (await probes.Reader.ReadAsync(ct))();
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan due, TimeSpan period)
    {
        if (due != TimeSpan.FromSeconds(1)) return base.CreateTimer(callback, state, due, period);
        var timer = new Probe();
        probes.Writer.TryWrite(() => { if (!timer.Disposed) callback(state); });
        return timer;
    }

    private sealed class Probe : ITimer
    {
        public volatile bool Disposed;
        public bool Change(TimeSpan due, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => Disposed = true;
        public ValueTask DisposeAsync() { Dispose(); return default; }
    }
}
