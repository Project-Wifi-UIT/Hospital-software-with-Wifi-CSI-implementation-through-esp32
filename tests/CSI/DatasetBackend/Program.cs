using Csi.Research;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

var clock = Stopwatch.StartNew();
int passed = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new Exception($"Failed {label}");
    Console.WriteLine($"PASS {label} {clock.ElapsedMilliseconds} ms");
    passed++;
}
async Task Reject(Task task, string code, string label)
{
    try { await task; }
    catch (BackendException e) when (e.Code == code) { Check(true, label); return; }
    throw new Exception($"Expected {code}");
}

var temp = Directory.CreateTempSubdirectory("csi-datasets-");
try
{
    var fixture = new ProcessStartInfo(args[0])
    {
        UseShellExecute = false, CreateNoWindow = true,
        ArgumentList = { "-I", "-B", "tests/CSI/Collector/fixture.py", args[1], temp.FullName }
    };
    using (var child = Process.Start(fixture)!)
    {
        await child.WaitForExitAsync();
        Check(child.ExitCode == 0, "synthetic fixture");
    }
    var bridge = temp.CreateSubdirectory("bridge");
    foreach (var path in Directory.GetFiles("src/CSI/Bridge", "*.py").Append("src/CSI/Bridge/sources.sha256"))
        File.Copy(path, Path.Combine(bridge.FullName, Path.GetFileName(path)));
    string grant = Path.Combine(bridge.FullName, "dataset-export-grants.json");
    string parent = Path.Combine(temp.FullName, "recordings"), root = Path.Combine(parent, "pilot");
    string summary = Path.Combine(root, "summary-v1.json");
    string Inventory() => string.Join("|", Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Order().Select(p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))));
    var before = Inventory();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var ct = timeout.Token;
    var options = new BridgeOptions(args[0], Path.Combine(bridge.FullName, "bridge.py"), temp.FullName);
    await using var backend = new PipeBackend(options);
    await backend.StartAsync(ct);
    var api = backend.Datasets;
    var lockPath = Path.Combine(parent, ".s3-pilot.lock");
    Check(!File.Exists(lockPath), "no startup inventory");
    using (var handle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
    {
        handle.Lock(0, 1);
        await Reject(api.ListAsync(0, 1, ct), "study_busy", "external lock contention");
        handle.Unlock(0, 1);
    }
    await Reject(api.ListAsync(0, 9, ct), "invalid_request", "page bound");
    var page = await api.ListAsync(0, 1, ct);
    var item = page.Items.Single();
    Check(page.Total == 1 && item.State == "verified" && item.DaysLeft == 90 && !item.Export, "retention and permission");
    var selection = item.Selection;
    var details = await api.DetailsAsync(selection, 0, 4, ct);
    Check(details.Sessions.Single() is { Split: "train", Standing: 6, Sitting: 6, Walking: 6,
        Windows: 19, Labelled: 18, Unlabelled: 1, Measured: 18 }, "quality and labels");
    Check((await api.DetailsAsync(selection, 1, 1, ct)) is { Total: 1, Sessions.Count: 0 }, "session pagination");
    Check((await api.ListAsync(1, 1, ct)).Items.Count == 0, "inventory pagination");
    Check(Inventory() == before, "read-only snapshot");
    await Reject(api.DetailsAsync(selection with { Id = "../pilot" }, 0, 1, ct), "invalid_request", "traversal");
    Check(!(await backend.SendAsync("datasetWithdraw", null, ct)).Ok, "untyped bypass");
    Check(!(await api.WithdrawAsync(selection, false, ct)).Ok, "withdrawal confirmation");
    Check(!(await api.ExportAsync(selection, true, ct)).Ok && !File.Exists(summary), "TRAIN cannot export");
    File.WriteAllText(grant, JsonSerializer.Serialize(new[] { new { id = selection.Id, version = selection.Version, export = true } }));
    Check((await api.DetailsAsync(selection, 0, 1, ct)).Export, "independent grant");
    Check(!(await api.ExportAsync(selection, false, ct)).Ok && !File.Exists(summary), "export confirmation");
    Check((await api.ExportAsync(selection, true, ct)).Ok, "export");
    var text = File.ReadAllText(summary);
    using (var document = JsonDocument.Parse(text))
    {
        var obj = document.RootElement;
        Check(obj.GetPropertyCount() == 2 && obj.GetProperty("v").GetInt32() == 1 &&
            obj.GetProperty("sessions")[0].GetPropertyCount() == 7 &&
            !new[] { "pilot", "demo", "features", "esp32", selection.Id, selection.Version }.Any(text.Contains),
            "redacted summary");
    }
    Check((await api.ExportAsync(selection, true, ct)).Code == "already_done" &&
        File.ReadAllText(summary) == text, "no overwrite");
    File.AppendAllText(Path.Combine(root, "train.json"), " ");
    Check(!(await api.WithdrawAsync(selection, true, ct)).Ok && File.Exists(summary), "stale confirmation");
    var current = (await api.ListAsync(0, 1, ct)).Items.Single();
    Check(!current.Export && current.Selection != selection, "version-bound grant");
    Check((await backend.StartJournalAsync(root, "train", "none", true, ct)).Ok, "offline replay started");
    Check((await api.WithdrawAsync(current.Selection, true, ct)).Ok && !Directory.Exists(root), "scoped deletion");
    Check((await api.ListAsync(0, 1, ct)).Total == 0 && File.Exists(lockPath), "empty inventory and preserved lock");
    var script = Path.GetFullPath("tests/CSI/DatasetBackend/delayed_ack.py");
    foreach (string scenario in new[] { "normal", "cancel", "error", "disconnect" })
    {
        var folder = temp.CreateSubdirectory(scenario).FullName;
        await using var peer = new PipeBackend(new(args[0], script, folder));
        await peer.StartAsync(ct);
        bool Seen(string name) => File.Exists(Path.Combine(folder, name));
        void Signal(string name) => File.WriteAllText(Path.Combine(folder, name), "");
        async Task Until(string name)
        {
            while (!Seen(name)) await Task.Delay(5, ct);
        }
        using var first = new CancellationTokenSource();
        var listing = peer.Datasets.ListAsync(0, 1, first.Token);
        var exporting = peer.Datasets.ExportAsync(selection, true, ct);
        await Until("sent");
        first.Cancel();
        try { await listing; throw new Exception("missing caller cancellation"); }
        catch (OperationCanceledException) when (first.IsCancellationRequested) { }
        await Until("ack-held");
        using var decision = new CancellationTokenSource();
        var withdrawal = peer.Datasets.WithdrawAsync(selection, true, decision.Token);
        try
        {
            await Until("draining");
            if (scenario != "normal")
            {
                decision.Cancel();
                try
                {
                    await withdrawal.WaitAsync(TimeSpan.FromMilliseconds(750));
                    throw new Exception("withdrawal returned a result after cancellation");
                }
                catch (OperationCanceledException e) when (e.CancellationToken == decision.Token)
                {
                    Check(withdrawal.IsCanceled && !Seen("release"), $"{scenario} prompt withdrawal cancellation");
                }
                Check((await peer.Datasets.WithdrawAsync(selection, true, ct)).Code == "busy",
                    $"{scenario} second withdrawal blocked");
            }
            await Reject(peer.Datasets.ListAsync(0, 1, ct), "busy", $"{scenario} withdrawal blocks admission");
            Signal("release");
            await Until("drain-held");
            Check((await exporting).Code == "cancelled" && !Seen("runnable") && !Seen("ran"),
                $"{scenario} delayed ACK cannot leave sent export runnable");
            await Reject(peer.Datasets.ListAsync(0, 1, ct), "busy", $"{scenario} blocked until drain retirement");
        }
        finally
        {
            Signal("release");
            Signal("finish");
        }
        if (scenario == "normal")
        {
            Check((await withdrawal).Ok && Seen("delete-request"), "normal withdrawal after drain");
            continue;
        }
        while (true)
        {
            try
            {
                var next = await peer.Datasets.ListAsync(0, 1, ct);
                Check(scenario != "disconnect" && next.Total == 0, $"{scenario} admission restored after retirement");
                break;
            }
            catch (BackendException e) when (e.Code == "busy") { await Task.Delay(5, ct); }
            catch (BackendException e) when (scenario == "disconnect" && e.Code == "unavailable")
            {
                Check(true, "disconnect closes admission");
                break;
            }
        }
        Check(withdrawal.IsCanceled && !Seen("delete-request"), $"{scenario} no deletion after cancellation");
    }
    Console.WriteLine($"{passed} checks passed");
}
finally
{
    temp.Delete(true);
}
