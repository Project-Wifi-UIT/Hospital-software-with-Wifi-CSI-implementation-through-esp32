using Csi.Research;
using System.Diagnostics;
using System.Text.Json;

int checks = 0;
var clock = Stopwatch.StartNew();
void Check(bool ok, string title)
{
    if (!ok) throw new Exception(title);
    Console.WriteLine($"PASS {++checks} {title}");
}

var root = Directory.CreateTempSubdirectory("preview-");
var script = Path.GetFullPath("tests/CSI/CameraBackend/synthetic_child.py");
var pixels = new byte[PreviewSession.FrameSize];
try
{
    foreach (var name in new[] { "warm_cancel", "cold_cuda", "no_cuda", "cleanup_overlap_cancel", "cleanup_overlap_stop", "overlap_cancel", "overlap_stop",
                                 "cleanup_cancel", "cleanup", "cleanup_shutdown",
                                 "fallback", "cuda", "pending", "failed", "stall", "silent",
                                 "malformed", "duplicate", "disconnect", "shutdown", "cuda_timeout", "slow" })
    {
        var folder = root.CreateSubdirectory(name);
        foreach (var line in File.ReadLines("src/CSI/Bridge/sources.sha256"))
        {
            var file = line.Split("  ")[1];
            var destination = Path.Combine(folder.FullName, file);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(args[1], file), destination);
        }
        var backend = new PipeBackend(new(args[0], script, folder.FullName)
            { WarmCamera = name is "warm_cancel" or "cold_cuda" or "no_cuda" }, ResearchMode.Live);
        if (name is "cold_cuda" or "cuda")
        {
            var budget = (TimeSpan)typeof(PipeBackend).GetProperty("CalibrationStartup",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(backend)!;
            Check(budget == TimeSpan.FromSeconds(name == "cold_cuda" ? 61 : 45),
                $"{name} calibration allows radio readiness and first frame");
        }
        var camera = backend.Preview;
        using var timeout = new CancellationTokenSource(name == "cold_cuda" ? 45000 : 12000);
        var ct = timeout.Token;
        async Task Until(Func<bool> predicate)
        {
            while (!predicate()) await Task.Delay(10, ct);
        }
        async Task<string?> Health()
        {
            var reply = await backend.SendAsync("health", null, ct);
            return reply.Data?.GetProperty("camera").GetString();
        }
        var gate = typeof(PipeBackend).GetField("gate", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(backend)!;
        Task<BackendReply>? overlappingStop = null;
        ValueTask? disposal = null;
        ValueTask? concurrent = null;
        await backend.StartAsync(ct);
        try
        {
            if (name == "fallback")
            {
                Check(await Health() == "off", "no implicit start");
                Check((await camera.StartAsync(false, ct)).Code == "denied", "consent");
                Check((await backend.SendAsync("previewStart", JsonSerializer.SerializeToElement(
                    new { consent = true, camera = "hp", pipe = $"csi-preview-{Guid.NewGuid():N}" }), ct))
                    .Code == "denied", "caller cannot redirect pipe");
            }
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var start = camera.StartAsync(true, lifetime.Token);
            if (name is "cold_cuda" or "warm_cancel")
                await Until(() => File.Exists(Path.Combine(folder.FullName, "warming")));
            if (name == "cold_cuda")
            {
                Check(await Health() == "unavailable" && !start.IsCompleted, "health served during warmup");
            }
            if (name is "pending" or "warm_cancel")
            {
                if (name == "pending") await Task.Delay(300, ct);
                lifetime.Cancel();
                try { await start; throw new Exception("missing cancellation"); }
                catch (OperationCanceledException) { Check(true, "pending cancellation"); }
                Check((await camera.StopAsync()).Ok && await Health() == "off", "pending drained");
                if (name == "warm_cancel")
                    Check(!File.Exists(Path.Combine(folder.FullName, "unexpected_camera")), "no device launch on warmup cancellation");
                continue;
            }
            var result = await start;
            if (name is "failed" or "malformed")
            {
                Check(!result.Ok && !camera.TryCopyLatest(pixels, out _), $"{name} rejected");
                Check((await camera.StopAsync()).Ok && await Health() == "off", $"{name} drained");
                continue;
            }
            Check(result.Ok, $"{name} started ({result.Code})");
            if (name is "duplicate" or "disconnect" or "stall" or "silent")
            {
                await Until(() => camera.Status.State is "stalled" or "unavailable");
                Check(!camera.TryCopyLatest(pixels, out _), $"{name} stale frame discarded");
                if (name is "silent" or "stall") Check(camera.Status.State == "stalled", "pipe watchdog");
                continue;
            }
            if (name == "cold_cuda")
            {
                Check(camera.Status.Backend == "cuda", "27-second cold CUDA compile plus device startup");
                Check((await camera.StopAsync()).Ok && await Health() == "off", "cold camera released");
                continue;
            }
            if (name == "cuda_timeout")
            {
                Check(camera.Status.Backend == "cpu", "stalled CUDA startup falls back");
                continue;
            }
            if (name == "slow")
            {
                await Until(() => camera.Status.Dropped > 0 && camera.Status.ScoreHz > 0);
                Check(camera.Status.ScoreHz > 7, "backpressure drops preview without delaying scoring");
                continue;
            }
            if (name.Contains("overlap", StringComparison.Ordinal))
            {
                // Keep the writer out until shutdown supersedes previewStop.
                // After cancellation, StopAsync observes the callback's pending task.
                lock (gate)
                {
                    if (name.EndsWith("_cancel", StringComparison.Ordinal)) lifetime.Cancel();
                    overlappingStop = camera.StopAsync();
                    disposal = backend.DisposeAsync();
                    concurrent = backend.DisposeAsync();
                }
                continue;
            }
            if (name is "shutdown" or "cleanup_shutdown") continue;
            if (name == "cleanup")
            {
                Check((await camera.StopAsync()).Code == "unavailable", "cleanup error surfaced");
                continue;
            }
            if (name == "cleanup_cancel")
            {
                lifetime.Cancel();
                // Wait for the automatic stop to finish before the page calls StopAsync.
                await Until(() => camera.Status.State == "unavailable");
                for (int i = 0; i < 2; i++)
                    Check((await camera.StopAsync()).Code == "unavailable" && camera.Status.State == "unavailable",
                        "delayed stop retains cleanup error");
                continue;
            }
            Check((await camera.StartAsync(true, ct)).Code == "busy", "single preview");
            Check(await Health() == "running", "exact health shape");
            await Until(() => camera.Status.PreviewFps > 0 && camera.Status.ScoreHz > 0);
            Check(camera.TryCopyLatest(pixels, out var snapshot) &&
                  snapshot.Backend == (name is "fallback" or "no_cuda" ? "cpu" : "cuda") &&
                  pixels.Length == 691200 && pixels[0] == 17 && pixels[1] == 28 && pixels[^1] == 39,
                  $"{name} RGB24 and actual backend");
            Check(snapshot.ScoreHz is > 7 and <= 12 && snapshot.PreviewFps > 15,
                $"synthetic {snapshot.PreviewFps:F2} fps, {snapshot.ScoreHz:F2} Hz, {snapshot.Dropped} drops");
            lifetime.Cancel();
            Check(!camera.TryCopyLatest(pixels, out _) && (await camera.StopAsync()).Ok, "withdrawal");
            Check(await Health() == "off", "after barrier");
            Check((await camera.StartAsync(true, ct)).Ok, "fresh session");
            Task<BackendReply>[] pressure;
            Task<BackendReply> cameraStop, streamStop;
            lock (gate)
            {
                pressure = Enumerable.Range(0, 12).Select(_ => backend.SendAsync("health", null, ct)).ToArray();
                streamStop = backend.SendAsync("streamStop", null, ct);
                cameraStop = camera.StopAsync();
            }
            Check((await cameraStop).Ok && !camera.TryCopyLatest(pixels, out _), "preview stop under pressure");
            Check((await streamStop).Ok && (await Task.WhenAll(pressure)).All(r => r.Ok),
                "independent stream stop under pressure");
        }
        finally
        {
            bool cleanupFailed = false;
            try { await (disposal ?? backend.DisposeAsync()); }
            catch (BackendException e) when (e.Code == "unavailable") { cleanupFailed = true; }
            Check(!camera.TryCopyLatest(pixels, out _), $"{name} disconnected");
            if (overlappingStop != null)
            {
                bool otherFailed = false;
                try { await concurrent!.Value; }
                catch (BackendException e) when (e.Code == "unavailable") { otherFailed = true; }
                Check(cleanupFailed == otherFailed, $"{name} both disposal waiters agree");
                Check(cleanupFailed == name.StartsWith("cleanup", StringComparison.Ordinal),
                    $"{name} terminal shutdown result");
                string expected = cleanupFailed ? "unavailable" : "ok";
                var original = await overlappingStop.WaitAsync(ct);
                var first = await camera.StopAsync().WaitAsync(ct);
                var second = await camera.StopAsync().WaitAsync(ct);
                Check(original.Code == expected && first.Code == expected && second.Code == expected &&
                    camera.Status.State == (cleanupFailed ? "unavailable" : "off"),
                    $"{name} expected {expected}, got {original.Code}/{first.Code}/{second.Code}, {camera.Status.State}");
            }
            else if (name.StartsWith("cleanup", StringComparison.Ordinal))
            {
                Check(cleanupFailed, "shutdown reports cleanup failure");
                Check((await camera.StopAsync()).Code == "unavailable" && camera.Status.State == "unavailable",
                    "failed stop retained across disconnect");
            }
            else if (name == "disconnect")
            {
                // The fixture exits without a stop reply. Either pipe may fail
                // first, including while DisposeAsync tries graceful shutdown.
                Check(!(await camera.StopAsync()).Ok && camera.Status.State == "unavailable",
                    "abrupt disconnect cannot confirm preview cleanup");
            }
            else if (cleanupFailed) throw new Exception($"Unexpected cleanup failure for {name}");
            else if (name == "shutdown")
                Check((await camera.StopAsync()).Ok && camera.Status.State == "off", "confirmed shutdown");
        }
    }
}
finally { root.Delete(true); }
Console.WriteLine($"{checks} checks in {clock.Elapsed.TotalSeconds:F2}s");
