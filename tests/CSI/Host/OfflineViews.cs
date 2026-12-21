using System.Collections;
using System.Reflection;
using System.Text.Json;
using Csi.Research;
using Csi.Research.Studio;
using Csi.Research.Studio.Datasets;

internal static partial class SwitchChecks
{
    // Run the composed pages and real request/response parsers. Replace only the
    // transport pumps with a manually driven, single-worker synthetic queue.
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private sealed class OfflineQueue(PipeBackend pipe, CancellationToken ct)
    {
        private readonly object gate = typeof(PipeBackend).GetField("gate", Hidden)!.GetValue(pipe)!;
        private readonly IDictionary pending = (IDictionary)typeof(PipeBackend).GetField("pending", Hidden)!.GetValue(pipe)!;
        internal int Count { get { lock (gate) return pending.Count; } }

        internal async Task<(JsonElement Data, Action<BackendReply> Reply)> Next(string expected)
        {
            await Until(() => Count > 0, ct);
            lock (gate)
            {
                var call = pending.Values.Cast<object>().Single();
                object Field(string key) => call.GetType().GetField(key, Hidden)!.GetValue(call)!;
                Check((string)Field("Name") == expected, "single worker receives " + expected);
                var result = (TaskCompletionSource<BackendReply>)Field("Result");
                return ((JsonElement)Field("Data"), reply =>
                {
                    lock (gate)
                    {
                        typeof(PipeBackend).GetMethod("Remove", Hidden)!.Invoke(pipe, [call]);
                        result.SetResult(reply);
                    }
                });
            }
        }
    }

    private static async Task Until(Func<bool> condition, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(9));
        while (!condition()) await Task.Delay(10, deadline.Token);
    }

    private static BackendReply Ok(object data) => new(true, "ok", JsonSerializer.SerializeToElement(data));

    private static async Task OfflineViews(CancellationToken ct)
    {
        using var host = Csi.Research.Studio.Program.CreateWindow(
            new StudioSettingsStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        host.StartPosition = FormStartPosition.Manual;
        host.Location = new(-32000, -32000);
        host.ShowInTaskbar = false;
        host.Show();
        await Until(() => host.Session?.State == StudioState.Running, ct);
        await using var pipe = new PipeBackend(new("", "", ""), ResearchMode.Offline);
        var ready = typeof(PipeBackend).GetField("ready", Hidden)!;
        ready.SetValue(pipe, true);
        var queue = new OfflineQueue(pipe, ct);
        var session = host.Session!;
        typeof(StudioSession).GetProperty("RunningBackend", Hidden)!.SetValue(session, pipe);
        var publish = (Action<StudioSnapshot>)typeof(StudioSession).GetField("Updated", Hidden)!.GetValue(session)!;
        publish(new(StudioState.Running, [], 0));
        string id = new('a', 64), version = new('b', 64);
        var sessions = new[] { "train", "validation", "test" }.Select(split => new
        {
            split, permission = "train", windows = 18, measured = 18, standing = 6, sitting = 6, walking = 6
        }).ToArray();
        var item = new { id, version, state = "verified", daysLeft = 1, export = true, sessions };
        var details = Ok(new { id, version, item.state, item.daysLeft, item.export, sessions, total = 3 });
        T Find<T>(string name) where T : Control => (T)host.ContentPanel.Controls.Find(name, true).Single();
        Button Button(string name) => Find<Button>(name);

        async Task<DatasetsPage> Select()
        {
            await host.NavigateAsync("datasets", ct);
            var page = (DatasetsPage)host.ContentPanel.Controls[0];
            Button("load").PerformClick();
            (await queue.Next("datasetList")).Reply(Ok(new { total = 1, items = new[] { item } }));
            var table = Find<ListView>("studies");
            await Until(() => table.Items.Count == 1, ct);
            table.Items[0].Selected = true;
            (await queue.Next("datasetDetails")).Reply(details);
            await Until(() => page.VerifiedSelection != null, ct);
            Find<ComboBox>("analysisSplit").SelectedIndex = 2;
            Check(Button("evaluate").Enabled && Button("replay").Enabled, "selected verified test split");
            return page;
        }

        async Task Open()
        {
            await Select();
            Button("evaluate").PerformClick();
            (await queue.Next("datasetDetails")).Reply(details);
            await Until(() => Find<CheckBox>("consent").Enabled, ct);
        }

        async Task<Action<BackendReply>> Score(string model)
        {
            Find<CheckBox>("consent").Checked = true;
            Button(model).PerformClick();
            var score = await queue.Next("modelEvaluate");
            Check(score.Data.GetProperty("model").ValueEquals(model), "explicit " + model);
            return score.Reply;
        }

        bool HiddenResults() => !Find<ComboBox>("section").Enabled && Find<ComboBox>("section").Items.Count == 1 &&
            Find<TextBox>("report").Text == Find<Label>("status").Text && !Find<Label>("status").Text.Contains(id[..8]);

        try
        {
            await Open();
            (await Score("v1"))(ScoreReply(id, version, false));
            // The first score must also pass a fresh check before disclosure.
            await Until(() => queue.Count != 0 || Find<ComboBox>("section").Enabled, ct);
            bool firstGuarded = !Find<ComboBox>("section").Enabled;
            if (firstGuarded)
            {
                var check = await queue.Next("datasetDetails");
                Check(check.Data.GetProperty("models").GetProperty("v1").ValueEquals(new string('c', 64)),
                    "initial validation names the scored artifact");
                check.Reply(details);
            }
            await Until(() => Find<ComboBox>("section").Enabled, ct);
            var finish = await Score("v2");
            bool hidden = HiddenResults();
            ((EvaluationPage)host.ContentPanel.Controls[0]).ApplySettings(new(StudioTheme.Light, StudioLanguage.Vietnamese));
            await Task.Delay(6700, ct);
            Check(queue.Count == 1 && Button("clear").Enabled, "slow V2 neither queues a poll nor loses its grant");
            Check(firstGuarded && hidden && HiddenResults(), "no stale result or scope while scoring");
            finish(ScoreReply(id, version, true));
            var both = await queue.Next("datasetDetails");
            var hashes = both.Data.GetProperty("models");
            Check(HiddenResults() && hashes.GetProperty("v1").ValueEquals(new string('c', 64)) &&
                hashes.GetProperty("v2").ValueEquals(new string('d', 64)), "both artifacts validated before display");
            both.Reply(details);
            await Until(() => Find<ComboBox>("section").Items.Count == 5, ct);
            Check(Find<ComboBox>("section").Enabled, "slow comparison published together");
            (await queue.Next("datasetDetails")).Reply(new(false, "withdrawn", null));
            await Until(() => !Find<CheckBox>("consent").Enabled, ct);
            Check(HiddenResults(), "withdrawal clears both results");

            await Open();
            (await Score("v1"))(ScoreReply(id, version, false));
            (await queue.Next("datasetDetails")).Reply(details);
            await Until(() => Find<ComboBox>("section").Enabled, ct);
            (await Score("v2"))(ScoreReply(id, version, true));
            var denied = await queue.Next("datasetDetails");
            Check(HiddenResults(), "unverified pair never rendered");
            denied.Reply(new(false, "expired", null));
            await Until(() => !Button("clear").Enabled, ct);
            Check(HiddenResults() && !Find<CheckBox>("consent").Enabled, "failed validation drops both results");

            await Open();
            var poll = await queue.Next("datasetDetails");
            Find<CheckBox>("consent").Checked = true;
            Button("v2").PerformClick();
            Check(queue.Count == 1 && HiddenResults(), "score waits for existing check without displaying scope");
            poll.Reply(details);
            (await queue.Next("modelEvaluate")).Reply(ScoreReply(id, version, true));
            var fresh = await queue.Next("datasetDetails");
            Check(fresh.Data.GetProperty("models").EnumerateObject().Single().Name == "v2",
                "new visit does not retain the previous pair");
            fresh.Reply(details);
            await Until(() => Find<ComboBox>("section").Enabled, ct);
            var pending = await queue.Next("datasetDetails");
            Find<CheckBox>("consent").Checked = true;
            Button("v1").PerformClick();
            pending.Reply(new(false, "withdrawn", null));
            await Until(() => !Button("clear").Enabled, ct);
            Check(queue.Count == 0 && HiddenResults() && !Find<CheckBox>("consent").Enabled,
                "withdrawal during an existing check prevents scoring");

            await Open();
            (await Score("v1"))(ScoreReply(id, version, false));
            var invalid = await queue.Next("datasetDetails");
            var changed = sessions.Select(row => row with { windows = 19 }).ToArray();
            invalid.Reply(Ok(new { id, version, item.state, item.daysLeft, item.export, sessions = changed, total = 3 }));
            await Until(() => !Button("clear").Enabled, ct);
            Check(HiddenResults() && !Find<CheckBox>("consent").Enabled, "metadata drift blocks first result");

            var revoked = await Select();
            Button("compare").PerformClick();
            Button("clear").PerformClick();
            Check(revoked.VerifiedSelection == null && Find<TextBox>("comparison").Text.Contains(id),
                "comparison survives closing details while verified");
            (await queue.Next("datasetList")).Reply(Ok(new { total = 1, items = new[] { item } }));
            var refresh = await queue.Next("datasetList");
            Check(revoked.CatalogCount == 1, "matching inventory renews the displayed catalog");
            refresh.Reply(Ok(new { total = 1, items = new[] { item with { export = false } } }));
            await Until(() => revoked.CatalogCount == 0, ct);
            Check(Find<TextBox>("comparison").Text == "" && !Button("compare").Enabled,
                "permission drift clears even a detached comparison");

            var page = await Select();
            Button("compare").PerformClick();
            Check(Find<TextBox>("comparison").Text.Contains(id), "comparison baseline visible");
            Button("openExport").PerformClick();
            Find<CheckBox>("exportConfirm").Checked = true;
            await Task.Delay(6800, ct); // No further replies, including any revalidation.
            Check(page.CatalogCount == 0 && page.VerifiedSelection == null &&
                Find<ListView>("studies").Items.Count == 0 && Find<ComboBox>("analysisSplit").Items.Count == 0 &&
                new[] { "metadata", "comparison", "scope" }.All(key => Find<TextBox>(key).Text == "") &&
                !Find<CheckBox>("exportConfirm").Checked && !Button("exportNow").Enabled &&
                !Button("openWithdraw").Enabled && !Find<Control>("distribution").Visible &&
                !Button("compare").Enabled && Button("load").Enabled &&
                !Button("evaluate").Enabled && !Button("replay").Enabled, "expired catalog clears every view and action");
        }
        finally
        {
            ready.SetValue(pipe, false);
            await host.ShutdownCoreAsync();
        }
    }

    private static BackendReply ScoreReply(string id, string version, bool second)
    {
        string model = second ? "v2" : "v1", split = "test", task = second ? "motion" : "activity";
        string[] labels = second ? ["stationary", "moving"] : ["standing", "sitting", "walking"];
        var matrix = labels.Select(_ => new int[labels.Length]).ToArray();
        var history = Enumerable.Range(0, 18).Select(i =>
        {
            int j = second ? i / 12 : i / 6;
            matrix[j][j]++;
            return new { elapsedUs = i * 1000000, task, model, state = labels[j], actual = labels[j] };
        }).ToArray();
        return Ok(new
        {
            v = 1, id, model, modelVersion = second ? "s3-spread-2.0" : "knn-34-v1",
            modelHash = new string(second ? 'd' : 'c', 64), split, datasetVersion = version, windows = 18,
            postureEnabled = second ? false : (bool?)null,
            evaluations = new[] { new { task, model, split, datasetVersion = version, labels, matrix,
                abstained = new int[labels.Length], excluded = 0, history } }
        });
    }
}
