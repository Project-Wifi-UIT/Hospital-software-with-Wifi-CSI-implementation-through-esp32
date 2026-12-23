using Csi.Research;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;

if (args.Length < 1) throw new ArgumentException("Supply the absolute Python executable path.");
var python = args[0];
var bridge = Path.GetFullPath("src/CSI/Bridge/bridge.py");
var peer = Path.GetFullPath("tests/CSI/Transport/peer.py");
if (args.Length == 2)
{
    await using var host = new PipeBackend(new(python, args[1] + "/peer.py", args[1]), ResearchMode.Synthetic);
    await host.StartAsync(default);
    File.Create(args[1] + "/ready").Dispose();
    await Task.Delay(30000);
    return;
}

var temp = Directory.CreateTempSubdirectory("transport-");
var elapsed = Stopwatch.StartNew();
int passed = 0, failed = 0;
var hz = JsonSerializer.SerializeToElement(new { hz = 120 });

static void Check(bool ok, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
{
    if (!ok) throw new Exception($"Check failed at line {line}");
}

async Task Test(string title, Func<Task> test)
{
    var clock = Stopwatch.StartNew();
    try
    {
        await test().WaitAsync(TimeSpan.FromSeconds(15));
        passed++;
        Console.WriteLine($"PASS {title} {clock.ElapsedMilliseconds} ms");
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"FAIL {title} {e}");
    }
}

string Fixture(string name)
{
    var dir = temp.CreateSubdirectory(name).FullName;
    File.Copy(peer, dir + "/peer.py");
    File.Copy(Path.Combine(Path.GetDirectoryName(bridge)!, "protocol.py"), dir + "/protocol.py");
    return dir;
}

PipeBackend Fake(string name)
{
    var dir = Fixture(name);
    return new(new(python, dir + "/peer.py", dir), ResearchMode.Synthetic);
}

async Task Marker(string folder, string name)
{
    using var timeout = new CancellationTokenSource(5000);
    while (!File.Exists(Path.Combine(temp.FullName, folder, name))) await Task.Delay(10, timeout.Token);
}

async Task Gone(string folder)
{
    foreach (var file in new[] { "pid", "descendant" })
    {
        int pid = int.Parse(File.ReadAllText(Path.Combine(temp.FullName, folder, file)));
        try
        {
            using var p = Process.GetProcessById(pid);
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException) { }
    }
}

static async Task Cancelled(Task task)
{
    try { await task.WaitAsync(TimeSpan.FromSeconds(1)); }
    catch (OperationCanceledException) { return; }
    throw new Exception("Expected cancellation");
}

static Task<BackendReply> Health(IResearchBackend backend, CancellationToken ct = default) =>
    backend.SendAsync("health", null, ct);

async Task Samples(IResearchBackend backend)
{
    await using (backend)
    {
        await backend.StartAsync(default);
        Check((await Health(backend)).Ok);
        Check((await backend.SendAsync("capture", null, default)).Code == "unsupported");
        Check((await backend.SendAsync("syntheticStart", JsonSerializer.SerializeToElement(new { hz = 121 }), default)).Code == "invalid_request");
        Check((await backend.SendAsync("syntheticStart", hz, default)).Ok);
        using var timeout = new CancellationTokenSource(6000);
        long dropped;
        do
        {
            await Task.Delay(100, timeout.Token);
            dropped = (await Health(backend)).Data!.Value.GetProperty("dropped").GetInt64();
        } while (dropped == 0);
        Console.WriteLine($"dropped {dropped}");
        await using var stream = backend.ReadAsync(timeout.Token).GetAsyncEnumerator();
        Check(await stream.MoveNextAsync());
        var sample = stream.Current;
        Check(sample.Session == backend.Session && sample.Sequence > 0 && sample.Links.Length == 2 &&
              sample.Links.All(l => l.PhaseRad == null));
        Check(await stream.MoveNextAsync() && stream.Current.Sequence > sample.Sequence);
        Check((await backend.SendAsync("stop", null, default)).Ok);
        Check(!await stream.MoveNextAsync());
        Check(!(await Health(backend)).Ok);
    }
}

try
{
    var options = new BridgeOptions(python, bridge, temp.FullName);
    await Test("in process", () => Samples(new SyntheticBackend()));
    await Test("in-process synthetic rate follows elapsed time", async () =>
    {
        await using var backend = new SyntheticBackend();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = timeout.Token;
        await backend.StartAsync(ct);
        await using var stream = backend.ReadAsync(ct).GetAsyncEnumerator(ct);
        Check((await backend.SendAsync("syntheticStart", hz, ct)).Ok);
        // Let the initial 25 Hz interval end before timing the requested rate.
        for (int i = 0; i < 6; i++) Check(await stream.MoveNextAsync());
        var first = stream.Current;
        var watch = Stopwatch.StartNew();
        var previous = first;
        for (int i = 0; i < 180; i++)
        {
            Check(await stream.MoveNextAsync());
            var frame = stream.Current;
            Check(frame.ElapsedUs > previous.ElapsedUs && frame.Sequence == previous.Sequence + 1);
            previous = frame;
        }
        double rate = 180 / watch.Elapsed.TotalSeconds;
        Console.WriteLine($"Synthetic delivered {rate:F1} Hz for 120 Hz request");
        Check(rate is >= 96 and <= 144);
        Check(previous.ElapsedUs - first.ElapsedUs is >= 1_250_000 and <= 1_875_000);
    });
    await Test("isolated persistent pipe", () => Samples(new PipeBackend(options, ResearchMode.Synthetic)));
    await Test("fresh offline session", async () =>
    {
        await using var first = new PipeBackend(options);
        await first.StartAsync(default);
        Check((await first.SendAsync("syntheticStart", hz, default)).Code == "denied");
        Check((await first.SendAsync("cancel", JsonSerializer.SerializeToElement(new { id = 1 }), default)).Code == "already_done");
        await first.DisposeAsync();
        await using var next = new PipeBackend(options);
        Check(next.Session != first.Session);
        await next.StartAsync(default);
        using var cts = new CancellationTokenSource(100);
        await using var empty = next.ReadAsync(cts.Token).GetAsyncEnumerator();
        await Cancelled(empty.MoveNextAsync().AsTask());
        Check((await Health(next)).Ok);
    });
    await Test("cancel handshake", async () =>
    {
        await using var backend = Fake("silent");
        using var cts = new CancellationTokenSource(300);
        await Cancelled(backend.StartAsync(cts.Token));
    });
    await Test("wrong hello", async () =>
    {
        for (var i = 0; i < 8; i++)
        {
            await using var backend = Fake("wrongmode" + i);
            try { await backend.StartAsync(default); }
            catch (BackendException e) when (e.Code == "protocol_error") { continue; }
            throw new Exception();
        }
    });
    await Test("reject same-user wrong process before hello", async () =>
    {
        await using var backend = Fake("unexpected");
        var starting = backend.StartAsync(default);
        await Marker("unexpected", "ready");
        var name = File.ReadAllText(Path.Combine(temp.FullName, "unexpected", "pipe"));
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(1000);
        try { await starting; }
        catch (BackendException e) when (e.Code == "unavailable")
        {
            try { Check(await client.ReadAsync(new byte[1]) == 0); }
            catch (IOException) { }
            return;
        }
        throw new Exception();
    });
    await Test("invalid start does not accumulate job handles", async () =>
    {
        async Task InvalidStart(int attempt)
        {
            var invalid = attempt % 2 == 0 ? options with { PythonExe = "relative.exe" }
                : options with { Script = Path.Combine(temp.FullName, "missing.py") };
            await using var backend = new PipeBackend(invalid);
            try { await backend.StartAsync(default); }
            catch (BackendException e) when (e.Code == "unavailable") { return; }
            throw new Exception("Invalid paths accepted");
        }

        for (int i = 0; i < 8; i++) await InvalidStart(i);
        using var process = Process.GetCurrentProcess();
        // Prevent finalization from masking leaked job handles during the sample.
        Check(GC.TryStartNoGCRegion(16 * 1024 * 1024));
        try
        {
            int before = process.HandleCount;
            for (int i = 0; i < 128; i++) await InvalidStart(i);
            process.Refresh();
            int after = process.HandleCount;
            Console.WriteLine($"128 failed starts, handles {before} -> {after}");
            Check(after - before < 8);
        }
        finally { GC.EndNoGCRegion(); }
    });
    await Test("explicit cancel removes unsent syntheticStart", async () =>
    {
        await using var backend = Fake("unsent");
        await backend.StartAsync(default);
        var gate = typeof(PipeBackend).GetField("gate", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(backend)!;
        Task<BackendReply> original, cancel;
        // Reentrant admission holds the writer outside Next until both calls are queued.
        lock (gate)
        {
            original = backend.SendAsync("syntheticStart", hz, default);
            cancel = backend.SendAsync("cancel", JsonSerializer.SerializeToElement(new { id = 2 }), default);
            Check(cancel.IsCompletedSuccessfully);
        }
        Check((await cancel).Ok);
        Check((await original).Code == "cancelled");
        Check((await Health(backend)).Ok);
        Check((await backend.SendAsync("stop", null, default)).Ok);
    });
    await Test("production worker cancellation at capacity", async () =>
    {
        await using var backend = Fake("stalled");
        await backend.StartAsync(default);
        using var cts = new CancellationTokenSource();
        var active = Health(backend, cts.Token);
        await Marker("stalled", "executing");
        var waiting = Enumerable.Range(0, 13).Select(_ => Health(backend)).ToArray();
        Check((await Health(backend)).Code == "busy");
        cts.Cancel();
        await Cancelled(active);
        // A new ordinary slot appears only after the original terminal reply.
        Task<BackendReply> replacement;
        do
        {
            await Task.Delay(10);
            replacement = Health(backend);
        } while (replacement.IsCompletedSuccessfully && replacement.Result.Code == "busy");
        Check((await replacement.WaitAsync(TimeSpan.FromSeconds(2))).Ok);
        Check((await Task.WhenAll(waiting)).All(r => r.Ok));
        Check((await Health(backend)).Ok);
    });
    await Test("persistent pipe cancellation races", async () =>
    {
        await using var backend = new PipeBackend(options, ResearchMode.Synthetic);
        await backend.StartAsync(default);
        var process = Process.GetCurrentProcess();
        var before = process.HandleCount;
        int completed = 0, cancelled = 0;
        for (var n = 0; n < 1000; n++)
        {
            using var cts = new CancellationTokenSource();
            var call = Health(backend, cts.Token);
            if (n % 2 == 0) cts.Cancel();
            try
            {
                Check((await call).Ok);
                completed++;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { cancelled++; }
        }
        process.Refresh();
        Console.WriteLine($"1000 calls, {completed} completed, {cancelled} cancelled, handles {before} -> {process.HandleCount}");
        process.Dispose();
        Check(completed >= 500 && (await Health(backend)).Ok);
    });
    foreach (var name in new[] { "exit", "fragment", "wrongname", "unknown", "stale", "utf8", "bom", "empty", "huge", "json", "duplicatekey", "nan" })
        await Test(name, async () =>
        {
            await using var backend = Fake(name);
            await backend.StartAsync(default);
            Check((await Health(backend)).Code == (name switch
            {
                "exit" => "unavailable", "fragment" => "ok", _ => "protocol_error"
            }));
        });

    foreach (var name in new[] { "gap", "backward", "badphase", "links", "repeat", "staleevent" })
        await Test(name, async () =>
        {
            await using var backend = Fake(name);
            await backend.StartAsync(default);
            Check((await backend.SendAsync("syntheticStart", hz, default)).Ok);
            await using var stream = backend.ReadAsync(default).GetAsyncEnumerator();
            try
            {
                while (await stream.MoveNextAsync())
                    if (stream.Current.Sequence == 4 && name == "gap" && stream.Current.Links[0].PhaseRad == null) return;
            }
            catch (BackendException e) when (name != "gap" && e.Code == "protocol_error") { return; }
            throw new Exception();
        });

    foreach (var name in new[] { "late", "cancelled", "duplicate" })
        await Test(name, async () =>
        {
            await using var backend = Fake(name);
            await backend.StartAsync(default);
            using var cts = new CancellationTokenSource();
            var pending = Health(backend, cts.Token);
            await Marker(name, "sent");
            cts.Cancel();
            await Cancelled(pending);
            using var later = new CancellationTokenSource();
            var reply = await Health(backend, later.Token);
            later.Cancel();
            Check(reply.Code == (name == "duplicate" ? "protocol_error" : "ok"));
            if (name != "duplicate") Check((await Health(backend)).Ok);
        });

    foreach (var name in new[] { "pressure", "timeout" })
        await Test(name, async () =>
        {
            await using var backend = Fake(name);
            await backend.StartAsync(default);
            using var cts = new CancellationTokenSource();
            var first = Health(backend, cts.Token);
            var rest = Enumerable.Range(0, 13).Select(_ => Health(backend)).ToArray();
            await Marker(name, "full");
            Check((await Health(backend)).Code == "busy");
            cts.Cancel();
            await Cancelled(first);
            await Marker(name, "cancel");
            if (name == "pressure")
            {
                Check((await Health(backend)).Code == "busy");
                Check((await backend.SendAsync("stop", null, default)).Ok);
                Check((await Task.WhenAll(rest)).All(r => r.Code == "cancelled"));
            }
            else
            {
                Check((await Task.WhenAll(rest)).All(r => r.Ok));
                await using var stream = backend.ReadAsync(default).GetAsyncEnumerator();
                try { await stream.MoveNextAsync(); }
                catch (BackendException e) when (e.Code == "timeout") { return; }
                throw new Exception();
            }
        });

    await Test("blocked write watchdog", async () =>
    {
        await using var backend = Fake("blocked");
        await backend.StartAsync(default);
        // Saturate the OS buffer on a peer which stopped reading. No production test switches.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var owner = typeof(PipeBackend).GetField("child", flags)!.GetValue(backend)!;
        var pipe = (Stream)owner.GetType().GetProperty("Pipe", flags)!.GetValue(owner)!;
        var blocked = pipe.WriteAsync(new byte[1 << 20]).AsTask();
        await Task.Delay(100);
        Check(!blocked.IsCompleted);
        var active = Health(backend);
        var clock = Stopwatch.StartNew();
        Check((await backend.SendAsync("stop", null, default)).Code == "timeout");
        Check(clock.ElapsedMilliseconds is >= 1800 and < 3100);
        Check((await active).Code == "cancelled");
        try { await blocked; } catch (IOException) { } catch (OperationCanceledException) { }
        await Gone("blocked");
    });

    await Test("host death contains descendants", async () =>
    {
        var dir = Fixture("orphan");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add(python);
        start.ArgumentList.Add(dir);
        using var host = Process.Start(start)!;
        try { await Marker("orphan", "ready"); }
        finally
        {
            if (!host.HasExited) host.Kill();
            await host.WaitForExitAsync();
        }
        await Gone("orphan");
    });
}
finally
{
    temp.Delete(true);
    Console.WriteLine($"{passed} passed, {failed} failed, {elapsed.ElapsedMilliseconds} ms");
}
Environment.ExitCode = failed == 0 ? 0 : 1;
