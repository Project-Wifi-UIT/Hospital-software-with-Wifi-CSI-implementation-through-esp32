using Csi.Research;
using System.Diagnostics;
using System.Text.Json;

int checks = 0;
var timer = Stopwatch.StartNew();
void Check(bool ok, string label)
{
    if (!ok) throw new Exception(label);
    Console.WriteLine($"PASS {++checks} {label}");
}
var root = Directory.CreateTempSubdirectory("calibration-");
try
{
    foreach (var line in File.ReadLines("src/CSI/Bridge/sources.sha256"))
    {
        var file = line.Split("  ")[1];
        var destination = Path.Combine(root.FullName, file);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(Path.Combine(args[1], file), destination);
    }
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
    var ct = timeout.Token;
    // Exercise the unmodified entrypoint with no fixture pre-imports. Expiry
    // must be reported before radio entry, with the same child still responsive.
    var expired = root.CreateSubdirectory("recordings/expired");
    File.WriteAllText(Path.Combine(expired.FullName, "created"), "0");
    await using (var cold = new PipeBackend(new(args[0], Path.GetFullPath("src/CSI/Bridge/bridge.py"),
        root.FullName), ResearchMode.Live))
    {
        await cold.StartAsync(ct);
        var round = Guid.NewGuid();
        var selected = new CalibrationRequest(expired.FullName, "train", false, true, true);
        Check((await cold.Calibration.StartAsync(round, selected, ct)).Ok, "cold calibration admission");
        BackendReply reply;
        do
        {
            await Task.Delay(10, ct);
            reply = (await cold.Calibration.StatusAsync(round, ct)).Reply;
        } while (reply.Ok);
        Check(reply.Code == "expired" && !File.Exists(Path.Combine(expired.FullName, "lan.sqlite3")),
            "verified imports before expiry denial");
        Check((await cold.SendAsync("health", null, ct)).Ok, "cold owner remains responsive");
    }
    var script = Path.GetFullPath("tests/CSI/CalibrationBackend/synthetic_child.py");
    await using var backend = new PipeBackend(new(args[0], script, root.FullName), ResearchMode.Live);
    await backend.StartAsync(ct);
    var api = backend.Calibration;
    var path = Path.Combine(root.FullName, "recordings", "pilot");
    var request = new CalibrationRequest(path, "train", true, true, true);
    var approval = new CalibrationApproval(true, true, true, true, true);
    var pixels = new byte[PreviewSession.FrameSize];
    Check((await api.StartAsync(Guid.NewGuid(), request with { Camera = false }, ct)).Code == "denied", "camera consent");
    Check((await api.StartAsync(Guid.Empty, request, ct)).Code == "invalid_request", "empty round");
    Check(!Directory.Exists(path), "no implicit capture");
    var pending = Guid.NewGuid();
    var slow = request with { Study = Path.Combine(root.FullName, "recordings", "pending") };
    Check((await api.StartAsync(pending, slow, ct)).Ok, "pending admission");
    Check((await api.ApproveAsync(pending, approval, ct)).Code == "already_done", "no early approval");
    Check((await api.CancelAsync(pending)).Ok, "startup cancellation barrier");
    Check(!File.Exists(Path.Combine(slow.Study, "train.json")), "no review on cancellation");

    foreach (var split in new[] { "train", "validation", "test" })
    {
        var id = Guid.NewGuid();
        var start = await api.StartAsync(id, request with { Split = split, Create = split == "train" }, ct);
        Check(start.Ok && start.Data!.Value.GetProperty("round").GetGuid() == id, split + " admission");
        Check((await backend.Preview.StartAsync(true, ct)).Code == "busy", "one camera");
        Check((await backend.StartRecordingAsync(path, "none", true, true, ct)).Code == "busy", "one radio");
        Check((await api.StatusAsync(Guid.NewGuid(), ct)).Reply.Code == "already_done", "stale round");
        bool sawFrame = false, sawMeter = false;
        while (true)
        {
            var (reply, status) = await api.StatusAsync(id, ct);
            if (!reply.Ok) throw new Exception(split + " status " + reply.Code);
            if (backend.Preview.TryCopyLatest(pixels, out _)) sawFrame |= pixels[0] == 10;
            sawMeter |= status!.Difference != null && status.Quality == 1;
            if (status.Phase == "review")
            {
                Check(status is { Standing: 12, Sitting: 12, Walking: 12, CameraReady: false, RadioReady: false },
                      "blind review counts and devices closed");
                break;
            }
            await Task.Delay(10, ct);
        }
        Check(sawFrame && sawMeter, "verified CPV1 and meter");
        Check(!backend.Preview.TryCopyLatest(pixels, out _), "cleared before review");
        Check((await api.ApproveAsync(id, approval with { SittingAlone = false }, ct)).Code == "denied", "each action");
        Check((await api.ApproveAsync(id, approval with { Train = false }, ct)).Code == "denied", "training consent");
        Check(!File.Exists(Path.Combine(path, split + ".json")), "unapproved invisible");
        var saved = await api.ApproveAsync(id, approval, ct);
        Check(saved.Ok, split + " approval " + saved.Code);
        Check((await api.ApproveAsync(id, approval, ct)).Code == "already_done", "write once");
        var data = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(path, split + ".json")));
        var rows = data.GetProperty("rows");
        Check(rows.GetArrayLength() == 36 && rows[0].GetProperty("cue").GetString() ==
              (split == "train" ? "standing" : split == "validation" ? "sitting" : "walking"), "rotated split");
        Check(rows.EnumerateArray().All(r => r.GetProperty("features").GetArrayLength() == 34 &&
            r.GetProperty("session").GetString() == id.ToString() && r.GetProperty("label").ValueEquals(r.GetProperty("cue").GetString())),
            "CSI only and single session");
    }
    using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var last = Guid.NewGuid();
    Check((await api.StartAsync(last, request with { Study = path + "-lifetime" }, lifetime.Token)).Ok, "lifetime start");
    lifetime.Cancel();
    var barrier = await backend.Preview.StopAsync();
    Check(barrier.Ok && !backend.Preview.TryCopyLatest(pixels, out _), "lifetime barrier");
    var shutdown = Guid.NewGuid();
    Check((await api.StartAsync(shutdown, request with { Study = path + "-exit" }, ct)).Ok, "shutdown admission");
    var cancellation = api.CancelAsync(shutdown);
    await backend.DisposeAsync();
    Check((await cancellation).Ok, "shutdown supersedes cancellation");
    Check(!File.Exists(Path.Combine(path + "-exit", "train.json")), "no publication at shutdown");
    var hold = root.CreateSubdirectory("hold-reply");
    foreach (var scenario in new[] { "cancelThenStop", "stopThenCancel", "tokenThenStop" })
    {
        var marker = Path.Combine(hold.FullName, "installed");
        File.Delete(marker);
        await using var peer = new PipeBackend(new(args[0], script, root.FullName), ResearchMode.Live);
        await peer.StartAsync(ct);
        var id = Guid.NewGuid();
        var selected = request with { Study = path + "-" + scenario };
        var client = peer.Calibration;
        Check((await client.StartAsync(id, selected, ct)).Ok, scenario + " admission");
        while ((await client.StatusAsync(id, ct)).Status?.Phase != "review") await Task.Delay(10, ct);
        using var token = new CancellationTokenSource();
        var saving = client.ApproveAsync(id, approval, token.Token);
        while (!File.Exists(marker)) await Task.Delay(10, ct);
        Check(File.Exists(Path.Combine(selected.Study, "train.json")), scenario + " publication proven");
        Task<BackendReply> cancelling;
        ValueTask disposing;
        var gate = typeof(PipeBackend).GetField("gate", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(peer)!;
        lock (gate)
        {
            if (scenario == "tokenThenStop") token.Cancel();
            if (scenario == "stopThenCancel")
            {
                disposing = peer.DisposeAsync();
                cancelling = client.CancelAsync(id);
            }
            else
            {
                cancelling = client.CancelAsync(id);
                disposing = peer.DisposeAsync();
            }
        }
        await disposing;
        var saved = await saving;
        var cancelled = await cancelling;
        Check(saved.Code == "indeterminate" && cancelled.Code == "indeterminate",
            $"{scenario} lost approval and cancellation replies {saved.Code}/{cancelled.Code}");
    }
    Console.WriteLine($"PASS {checks} checks in {timer.ElapsedMilliseconds} ms");
}
finally { root.Delete(true); }
