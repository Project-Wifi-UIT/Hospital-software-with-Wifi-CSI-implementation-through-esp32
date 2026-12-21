using Csi.Research;
using System.Diagnostics;
using System.Security.Cryptography;

var clock = Stopwatch.StartNew();
int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {++passed} {name} {clock.ElapsedMilliseconds} ms");
}
async Task Reject(Task task, string code, string name)
{
    try { await task; }
    catch (BackendException e) when (e.Code == code) { Check(true, name); return; }
    throw new Exception($"Expected {code} for {name}");
}

var temp = Directory.CreateTempSubdirectory("csi-models-");
try
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
    var ct = timeout.Token;
    var study = temp.CreateSubdirectory("study");
    using var fixture = Process.Start(new ProcessStartInfo(args[0])
    {
        UseShellExecute = false, CreateNoWindow = true,
        ArgumentList = { "-I", "-B", "tests/CSI/Models/synthetic.py", args[1], study.FullName }
    })!;
    await fixture.WaitForExitAsync(ct);
    Check(fixture.ExitCode == 0, "synthetic fixture");
    PipeBackend Peer(string folder) => new(new(args[0], Path.GetFullPath("tests/CSI/Models/peer.py"), folder));
    await using var backend = Peer(study.FullName);
    await backend.StartAsync(ct);
    var item = (await backend.Datasets.ListAsync(0, 1, ct)).Items.Single();
    var details = await backend.Datasets.DetailsAsync(item.Selection, 0, 4, ct);
    Check(details is { State: "verified", Total: 4 }, "reviewed splits");
    var selected = details.Selection;
    string Snapshot() => string.Join("|", Directory.EnumerateFiles(study.FullName, "*", SearchOption.AllDirectories)
        .Order().Select(path => path + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))));
    var before = Snapshot();
    Task<ModelEvaluation> Evaluate(string model, string split, bool consent = true) =>
        backend.Models.EvaluateAsync(selected, model, split, consent, ct);
    Check(!(await backend.SendAsync("modelEvaluate", null, ct)).Ok, "untyped bypass denied");
    await Reject(Evaluate("v1", "test", false), "denied", "explicit consent");
    await Reject(Evaluate("v1", "check-v2"), "invalid_request", "no V1 fresh check");
    await Reject(Evaluate("v2", "train"), "invalid_request", "no training");
    using (var handle = new FileStream(Path.Combine(study.FullName, "recordings/.s3-pilot.lock"),
                                      FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
    {
        handle.Lock(0, 1);
        await Reject(Evaluate("v2", "test"), "study_busy", "external lock");
        handle.Unlock(0, 1);
    }
    var activity = await Evaluate("v1", "test");
    Check((await backend.Datasets.RevalidateAsync(selected, "test", activity, null, ct)).State == "verified",
        "active result still approved");
    await Reject(backend.Datasets.RevalidateAsync(selected, "test", activity with { ModelHash = new string('a',64) }, null, ct),
        "denied", "reject replaced result");
    await Reject(backend.Datasets.RevalidateAsync(selected, "validation", activity, null, ct),
        "denied", "reject result from different split");
    var row = activity.Evaluations.Single();
    Check(activity.Selection == selected && activity.PostureEnabled == null && row.Task == "activity" &&
          row.Excluded == 7 && row.Eligible == 18 && row.Abstained.Sum() == 0 &&
          row.Matrix.Select((r, i) => r[i]).Sum() == 18, "34-feature KNN");
    var motion = await Evaluate("v2", "validation");
    Check(motion.PostureEnabled == false && motion.Evaluations.Single().Task == "motion" &&
          motion.Evaluations[0].History[0].State == "uncertain", "validation and disabled posture");
    var fresh = await Evaluate("v2", "check-v2");
    var history = fresh.Evaluations.Single().History;
    Check(fresh.ModelHash == motion.ModelHash && motion.ModelHash != activity.ModelHash &&
          fresh.Split == "check-v2" && history[0].State == "uncertain" && history[1].State == "moving" &&
          history[2].State == "unavailable" && history[3].State == "uncertain" &&
          history[5].State == "uncertain" && history[6].State == "moving", "fresh state, gaps and boots");
    Check(before == Snapshot(), "byte-identical inventory");

    foreach (string error in new[] { "id", "version", "split", "label", "dimension", "counts", "history" })
    {
        await using var peer = Peer(temp.CreateSubdirectory(error).FullName);
        await peer.StartAsync(ct);
        await Reject(peer.Models.EvaluateAsync(selected, "v1", "test", true, ct), "protocol_error", error);
    }

    var delay = temp.CreateSubdirectory("delay").FullName;
    await using var slow = Peer(delay);
    await slow.StartAsync(ct);
    async Task Started()
    {
        var marker = Path.Combine(delay, "started");
        while (!File.Exists(marker)) await Task.Delay(5, ct);
        File.Delete(marker);
    }
    using var cancel = new CancellationTokenSource();
    var call = slow.Models.EvaluateAsync(selected, "v2", "test", true, cancel.Token);
    await Started();
    cancel.Cancel();
    try { await call; throw new Exception("missing cancellation"); }
    catch (OperationCanceledException) { Check(call.IsCanceled, "caller cancelled"); }
    Check((await slow.SendAsync("health", null, ct)).Ok, "late terminal retired");
    var running = slow.Models.EvaluateAsync(selected, "v2", "test", true, ct);
    await Started();
    var queued = slow.Models.EvaluateAsync(selected, "v2", "test", true, ct);
    var withdraw = slow.Datasets.WithdrawAsync(selected, true, ct);
    await Reject(slow.Models.EvaluateAsync(selected, "v2", "test", true, ct), "busy", "withdrawal admission");
    await Reject(running, "cancelled", "drain running evaluation");
    await Reject(queued, "cancelled", "drain queued evaluation");
    Check(!(await withdraw).Ok && (await slow.SendAsync("health", null, ct)).Ok,
        "no study to delete, session usable");
    Console.WriteLine($"{passed} checks passed");
}
finally
{
    temp.Delete(true);
}
