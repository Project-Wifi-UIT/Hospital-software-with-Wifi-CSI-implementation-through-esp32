using Csi.Research;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

var clock = Stopwatch.StartNew();
int passed = 0;
void Check(bool ok, string title)
{
    if (!ok) throw new Exception($"Failed {title}");
    Console.WriteLine($"PASS {title} {clock.ElapsedMilliseconds} ms");
    passed++;
}

var temp = Directory.CreateTempSubdirectory("csi-journal-");
try
{
    var options = new BridgeOptions(args[0], Path.GetFullPath("src/CSI/Bridge/bridge.py"), temp.FullName);
    foreach (string scenario in new[] { "success", "failed", "timeout", "dispose" })
    {
        var directory = temp.CreateSubdirectory(scenario).FullName;
        bool Seen(string marker) => File.Exists(Path.Combine(directory, marker));
        using var budget = new CancellationTokenSource(8000);
        async Task WaitFor(string marker)
        {
            while (!Seen(marker)) await Task.Delay(10, budget.Token);
        }
        var peer = new PipeBackend(new(args[0], Path.GetFullPath("tests/CSI/Collector/late_start.py"),
            directory), ResearchMode.Live);
        string outcome = "ok";
        var elapsed = new Stopwatch();
        try
        {
            await peer.StartAsync(budget.Token);
            using var token = new CancellationTokenSource();
            var request = peer.StartRecordingAsync(directory, "none", true, true, token.Token);
            await WaitFor("received");
            elapsed.Start();
            token.Cancel();
            try { await request; throw new Exception("Caller cancellation was lost"); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            await WaitFor("cancelled");
            if (scenario != "dispose") await WaitFor("stopping");
        }
        finally
        {
            try { await peer.DisposeAsync(); }
            catch (BackendException e) { outcome = e.Code; }
        }
        Check(Seen("stopping") && Seen("flushed") == (scenario != "timeout"),
            $"late start {scenario} received stop and drained");
        Check(outcome == (scenario switch { "timeout" => "timeout", "failed" => "unavailable", _ => "ok" }),
            $"late start {scenario} cleanup result");
        if (scenario == "timeout")
            Check(elapsed.ElapsedMilliseconds is >= 1800 and < 3200, "late start watchdog");
        await using var drained = peer.ReadAsync(budget.Token).GetAsyncEnumerator();
        Check(!await drained.MoveNextAsync(), $"late start {scenario} no stale event");
    }
    var fixture = new ProcessStartInfo(args[0])
    {
        UseShellExecute = false, CreateNoWindow = true,
        ArgumentList = { "-I", "-B", "tests/CSI/Collector/fixture.py", args[1], temp.FullName, "--replay-cases" }
    };
    using (var child = Process.Start(fixture)!)
    {
        await child.WaitForExitAsync();
        Check(child.ExitCode == 0, "disposable approved journal");
    }
    var root = Path.Combine(temp.FullName, "recordings", "pilot");
    var created = Path.Combine(root, "created");
    var train = Path.Combine(root, "train.json");
    string Inventory() => string.Join("|", Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Order().Select(p => Path.GetRelativePath(root, p) + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))));
    var before = Inventory();
    await using var pipe = new PipeBackend(options);
    await pipe.StartAsync(default);
    Task<BackendReply> Start(string model = "none", CancellationToken ct = default) =>
        pipe.StartJournalAsync(root, "train", model, true, ct);
    async Task Expect(string code, Task<BackendReply> action, string title)
    {
        var result = await action;
        Check(result.Code == code && result.Ok == (code == "ok") && result.Data == null, title + " " + result.Code);
    }
    await Expect("denied", pipe.StartRecordingAsync(root, "none", true, true, default), "no recording in offline");
    await Expect("denied", pipe.StartJournalAsync(root, "train", "none", false, default), "consent");
    await Expect("invalid_request", pipe.StartJournalAsync("../pilot", "train", "none", true, default), "relative path");
    await Expect("invalid_request", pipe.StartJournalAsync(root, "check-v2", "none", true, default), "invalid split");
    await Expect("invalid_request", Start("v3"), "unknown model");
    await Expect("invalid_request", pipe.SendAsync("journalStart",
        JsonSerializer.SerializeToElement(new { study = root, model = "none", split = "train", consent = true, extra = true }),
        default), "extra key");
    await Expect("invalid_request", pipe.SendAsync("streamStop", JsonSerializer.SerializeToElement(new { }), default), "stop shape");

    await using (var live = new PipeBackend(options, ResearchMode.Live))
    {
        await live.StartAsync(default);
        var health = await live.SendAsync("health", null, default);
        Check(health.Data!.Value.GetProperty("collector").GetString() == "idle", "disconnected live startup");
        await Expect("denied", live.StartRecordingAsync(root, "none", true, false, default), "no opt-in");
        await Expect("denied", live.StartJournalAsync(root, "train", "none", true, default), "no replay in live");
    }

    var marker = File.ReadAllText(created);
    File.WriteAllText(created, "0");
    await Expect("expired", Start(), "retention");
    File.WriteAllText(created, marker);
    var withdrawn = Path.Combine(root, "withdrawn");
    File.WriteAllText(withdrawn, "");
    await Expect("withdrawn", Start(), "interrupted withdrawal");
    File.Delete(withdrawn);
    var reviewed = File.ReadAllText(train);
    File.WriteAllText(train, reviewed.Replace("TRAIN", "OTHER"));
    await Expect("denied", Start(), "rejected approval");
    File.WriteAllText(train, reviewed);
    await Expect("unavailable", Start("v2"), "no implicit fit");
    var packet = Directory.EnumerateFiles(Path.Combine(root, "lan"), "*.bin").First();
    var bytes = File.ReadAllBytes(packet);
    File.WriteAllBytes(packet, [1, 2]);
    await Expect("unavailable", Start(), "payload integrity");
    File.WriteAllBytes(packet, bytes);
    var source = Path.Combine(temp.FullName, "vision_csi", "room_signal.py");
    var original = File.ReadAllBytes(source);
    File.AppendAllText(source, "\n");
    await Expect("unavailable", Start(), "source drift");
    File.WriteAllBytes(source, original);
    using (var locked = File.Open(Path.Combine(temp.FullName, "recordings", ".s3-pilot.lock"),
        FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
    {
        locked.Lock(0, 1);
        await Expect("study_busy", Start(), "external byte lock");
        locked.Unlock(0, 1);
    }

    var gate = typeof(PipeBackend).GetField("gate", BindingFlags.Instance | BindingFlags.NonPublic)!
        .GetValue(pipe)!;
    Task<BackendReply> unsent, barrier, late;
    Task<BackendReply>[] pressure;
    lock (gate)
    {
        // Hold the writer until the whole admission sequence is deterministic.
        unsent = Start();
        pressure = Enumerable.Range(0, 12).Select(_ => pipe.SendAsync("health", null, default)).ToArray();
        barrier = pipe.StopStreamAsync(default);
        late = Start();
    }
    await Expect("cancelled", unsent, "stop removes unsent start");
    await Expect("busy", late, "start rejected during stop");
    await Expect("ok", barrier, "stop admitted under pressure");
    Check((await Task.WhenAll(pressure)).All(r => r.Ok), "pressure drained");

    using var timeout = new CancellationTokenSource(15000);
    await using var frames = pipe.ReadAsync(timeout.Token).GetAsyncEnumerator();
    var first = Start();
    var concurrent = Start();
    await Expect("ok", first, "journal");
    await Expect("busy", concurrent, "concurrent start");
    Check(await frames.MoveNextAsync(), "first event");
    var f = frames.Current;
    Check(f.Sequence == 0 && f.Session == pipe.Session && f.Model == null && f.Threshold == null &&
        f.State == "unavailable" && f.Links is [{ Spread: 0, RssiDbm: -50 }, { Spread: > 0, RssiDbm: -51 }] &&
        f.Links.All(x => x.Packets == 50 && x.Amplitude == null && x.PhaseRad == null), "measured links on unlabeled CSI");
    Check(await frames.MoveNextAsync() && frames.Current.ElapsedUs - f.ElapsedUs is > 700000 and < 1500000,
        "recorded cadence");
    Check(frames.Current.Sequence == 1 && frames.Current.Links.SequenceEqual(f.Links),
        "consecutive unlabeled windows retain measured links");
    Check(await frames.MoveNextAsync() && frames.Current is { Sequence: 2, State: "unavailable", Links.Length: 0 },
        "sorted missing row");
    await Task.Delay(2200);
    await Expect("ok", pipe.StopStreamAsync(default), "stop barrier");
    var next = frames.MoveNextAsync().AsTask();
    await Task.Delay(300);
    Check(!next.IsCompleted, "discard buffered frames");
    await Expect("ok", Start(), "restart after stop");
    Check(await next && frames.Current.Sequence > 2 && frames.Current.ElapsedUs - f.ElapsedUs > 4500000, "sequence across streams");
    await Expect("ok", pipe.StopStreamAsync(default), "restart cleanup");
    Check(Inventory() == before, "byte-identical study inventory");
    await Expect("ok", pipe.SendAsync("stop", null, default), "graceful shutdown");
    Check(!await frames.MoveNextAsync(), "closed stream");

    await using var cancel = new PipeBackend(options);
    await cancel.StartAsync(default);
    using var cts = new CancellationTokenSource(15);
    try
    {
        await cancel.StartJournalAsync(root, "train", "none", true, cts.Token);
        throw new Exception("Cancellation lost");
    }
    catch (OperationCanceledException) { Check(true, "cancel startup"); }
    await Expect("ok", cancel.StopStreamAsync(default), "cancel drained");
    Check(Inventory() == before, "cancel preserved inventory");
    await Expect("ok", cancel.StartJournalAsync(root, "train", "none", true, default), "start after cancellation");
    using var revoked = new CancellationTokenSource(5000);
    await using var revokedFeed = cancel.ReadAsync(revoked.Token).GetAsyncEnumerator();
    Check(await revokedFeed.MoveNextAsync(), "revocation setup");
    File.WriteAllText(withdrawn, "");
    try
    {
        await revokedFeed.MoveNextAsync();
        throw new Exception("No revocation error");
    }
    catch (BackendException error) { Check(error.Code == "unavailable", "revocation invalidates session"); }
    File.Delete(withdrawn);
    Check(Inventory() == before, "revocation preserved inventory");
    Console.WriteLine($"{passed} passed, {clock.ElapsedMilliseconds} ms");
}
finally
{
    temp.Delete(true);
}
