using Csi.Research;
using Csi.Research.Studio;
using System.Runtime.CompilerServices;

internal static partial class SwitchChecks
{
    static int count;
    static void Check(bool condition, string title)
    {
        if (!condition) throw new InvalidOperationException(title);
        Console.WriteLine($"PASS {++count} {title}");
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        Control.CheckForIllegalCrossThreadCalls = true;
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        var id = Guid.NewGuid();
        var sample = LanViewBackend.Parse("[[3,5,-45,2],[4,6,-42,1]]", id, 0, 100000);
        Check(sample.Links.Length == 2 && sample.Links[0].To == "esp32s3-01" &&
            sample.Links[1].To == "esp32s3-02" && sample.Links[1].Packets == 4, "LAN pair by receiver");
        Check(LanViewBackend.Parse("[null,null]", id, 1, 200000).Links.Length == 0, "LAN gap has no samples");
        foreach (var bad in new[] { "[null,null]", "[[0,2,-40,1],null]", "[null,[1.5,2,-40,1]]" })
        {
            try { LanViewBackend.Parse(bad, id, 0, 100000); throw new InvalidOperationException(); }
            catch (InvalidDataException) { Check(true, "LAN rejects invalid first sample"); }
        }
        CameraProvisioning();
        var run = Run();
        while (!run.IsCompleted) { Application.DoEvents(); Thread.Sleep(1); }
        run.GetAwaiter().GetResult();
        return 0;
    }

    private static void CameraProvisioning()
    {
        var dir = Directory.CreateTempSubdirectory("lan-preview-");
        var pins = new List<FileStream>();
        var stub = Path.Combine(dir.FullName, "ffmpeg.exe");
        File.WriteAllText(stub, "synthetic fixture only");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(stub)));
        bool Verify(string expected)
        {
            try { return LanCameraBridge.Verify(dir.FullName, expected, pins); }
            finally { foreach (var file in pins) file.Dispose(); pins.Clear(); }
        }
        try
        {
            Check(!Verify(hash), "incomplete preview installation rejected");
            foreach (var name in new[] { "bridge.py", "protocol.py", "research_sources.py", "camera_preview.py", "sources.sha256" })
            {
                using var source = typeof(StudioWindow).Assembly.GetManifestResourceStream(name)!;
                using var target = File.Create(Path.Combine(dir.FullName, name));
                source.CopyTo(target);
            }
            Check(Verify(hash), "exact camera components accepted without launching");
            Check(!Verify(new string('0', 64)), "unexpected FFmpeg rejected");
            var extra = Path.Combine(dir.FullName, "unexpected.py");
            File.WriteAllText(extra, "");
            Check(!Verify(hash), "extra camera module rejected");
            File.Delete(extra);
            File.AppendAllText(Path.Combine(dir.FullName, "camera_preview.py"), "# changed");
            Check(!Verify(hash), "changed preview code rejected");
        }
        finally { dir.Delete(true); }
    }

    sealed class Catalog(DatasetInfo listed) : Csi.Research.Studio.Datasets.IDatasetsAdapter
    {
        public Task<DatasetPage> ListAsync(int offset, int limit, CancellationToken ct) =>
            Task.FromResult(new DatasetPage(1, [listed]));
        public Task<DatasetInfo> DetailsAsync(DatasetSelection selected, int offset, int limit, CancellationToken ct)
            => Task.FromResult(listed);
        public Task<BackendReply> ExportAsync(DatasetSelection selection, bool confirm, CancellationToken ct)
            => throw new InvalidOperationException();
        public Task<BackendReply> WithdrawAsync(DatasetSelection selection, bool confirm, CancellationToken ct)
            => throw new InvalidOperationException();
    }

    static async Task Picker(DatasetInfo listed, CancellationToken ct)
    {
        using var shell = new Form { StartPosition = FormStartPosition.Manual, Location = new(-32000,-32000),
            ShowInTaskbar = false, ClientSize = new(196,120) };
        using var page = new Csi.Research.Studio.Datasets.DatasetsPage(new Catalog(listed)) { Dock = DockStyle.Fill };
        var opens = new List<(DatasetInfo, string, bool)>();
        page.OpenAnalysis += (info, split, replay) => opens.Add((info, split, replay));
        shell.Controls.Add(page);
        shell.Show();
        foreach (var language in Enum.GetValues<StudioLanguage>())
        foreach (var theme in Enum.GetValues<StudioTheme>())
        {
            page.ApplySettings(new(theme,language));
            await page.ActivateAsync(ct);
            ((Button)page.Controls["load"]!).PerformClick();
            ((ListView)page.Controls["studies"]!).Items[0].Selected = true;
            while (page.StatusKey == "details") await Task.Delay(5,ct);
            var splits = (ComboBox)page.Controls["analysisSplit"]!;
            var evaluate = (Button)page.Controls["evaluate"]!;
            var replay = (Button)page.Controls["replay"]!;
            Check(splits.Items.Count == 2 && !evaluate.Enabled && !replay.Enabled, "explicit selection required");
            splits.SelectedIndex = 0;
            Check(!evaluate.Enabled && replay.Enabled, "training replay only");
            splits.SelectedIndex = 1;
            foreach (Button button in new[]{evaluate,replay})
            {
                button.Focus();
                Check(button.Enabled && page.ClientRectangle.Contains(button.Bounds), "action reachable " + button.Name);
                button.PerformClick();
            }
            Check(opens.SequenceEqual([(listed,"validation",false), (listed,"validation",true)]), "exact split dispatched");
            opens.Clear();
            await page.DeactivateAsync();
            Check(page.VerifiedSelection == null && !evaluate.Enabled && !replay.Enabled, "selection released");
        }
    }

    static async Task Composition(CancellationToken ct)
    {
        var store = new StudioSettingsStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var host = Csi.Research.Studio.Program.CreateWindow(store);
        host.StartPosition = FormStartPosition.Manual;
        host.Location = new Point(-32000,-32000);
        host.ShowInTaskbar = false;
        host.Size = new Size(420,280);
        host.Show();
        while (host.Session?.State != StudioState.Running) await Task.Delay(5,ct);
        Check(host.Session.Mode == ResearchMode.Synthetic && host.RegisteredPageIds.Count == 10, "synthetic only startup");
        host.Rail.SetCollapsed(true);
        Check(Enumerable.Range(0,10).Select(host.Rail.ButtonText).Distinct().Count() == 10, "distinct rail codes");
        foreach (var id in host.RegisteredPageIds)
        {
            await host.NavigateAsync(id, ct);
            Check(host.CurrentPageId == id && host.ContentPanel.Controls.Count == 1, "mounted " + id);
        }
        Check(!await host.SwitchModeAsync(ResearchMode.Live) && !await host.SwitchModeAsync(ResearchMode.Offline),
            "unconfigured modes disabled");
        Check(await host.ShutdownCoreAsync(), "composed shutdown");

        var selection = new DatasetSelection(new string('a',64), new string('b',64));
        DatasetInfo listed = new(selection,"verified",3,false,2,
            [new("train","train",18,18,6,6,6), new("validation","train",18,18,6,6,6)]);
        await CheckLanPortAsync();
        await Picker(listed, ct);
        await ReentrantRelease(listed, ct);
        int clears = 0, binds = 0;
        CancellationToken grant = default;
        using var visit = new AnalysisVisit(new Page(), () => clears++);
        IDisposable? Bind(DatasetInfo info, CancellationToken token)
        {
            grantsCheck(info);
            binds++;
            grant = token;
            return null;
        }
        void grantsCheck(DatasetInfo info) => Check(info == listed, "verified exact version");
        await visit.ActivateAsync(ct);
        foreach (var invalid in new[] {listed with { DaysLeft = 0 }, listed with { State = "withdrawn" },
            listed with { Selection = selection with { Version = new string('c',64) } },
            listed with { Sessions = [listed.Sessions[0], listed.Sessions[1] with { Permission = "denied" }] }})
            await visit.VerifyAsync(listed, "validation", ct, _ => Task.FromResult(invalid), Bind);
        Check(binds == 0 && clears == 4, "invalid scopes blocked");
        var late = new TaskCompletionSource<DatasetInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = visit.VerifyAsync(listed, "validation", ct, _ => late.Task, Bind);
        await visit.DeactivateAsync();
        await visit.ActivateAsync(ct);
        late.SetResult(listed);
        await request.WaitAsync(ct);
        Check(binds == 0 && clears == 5, "late authorization ignored");
        using var stop = new CancellationTokenSource();
        request = visit.VerifyAsync(listed, "validation", stop.Token, _ => Task.FromResult(listed), Bind);
        Check(binds == 1 && !grant.IsCancellationRequested, "admitted fresh grant");
        stop.Cancel();
        Check(grant.IsCancellationRequested, "disconnect cancels immediately");
        await request.WaitAsync(ct);
        bool checking = true;
        int delegatedReads = 0;
        using var scoped = new AnalysisVisit(new Page(), () => { }, () => checking);
        await scoped.ActivateAsync(ct);
        var firstPoll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = scoped.VerifyAsync(listed, "validation", ct, _ =>
        {
            delegatedReads++;
            if (delegatedReads == 2) firstPoll.SetResult();
            return Task.FromResult(listed);
        }, (_, _) => null);
        await Task.Delay(1200, ct);
        Check(delegatedReads == 1, "no competing poll while owner revalidates");
        checking = false;
        await firstPoll.Task.WaitAsync(ct);
        await scoped.DeactivateAsync();
        await running.WaitAsync(ct);
        Check(delegatedReads == 2, "host resumes after release");
        int reads = 0;
        await visit.VerifyAsync(listed, "validation", ct, _ => Task.FromResult(++reads == 1
            ? listed : listed with { State = "withdrawn" }), Bind).WaitAsync(ct);
        Check(reads == 2 && binds == 2 && clears == 7 && grant.IsCancellationRequested, "paused withdrawal");
    }

    static async Task ReentrantRelease(DatasetInfo listed, CancellationToken ct)
    {
        int clears = 0;
        using var visit = new AnalysisVisit(new Page(), () => clears++);
        await visit.ActivateAsync(ct);
        var lease = new Panel();
        await visit.VerifyAsync(listed, "validation", ct, _ => Task.FromResult(listed), (_, token) =>
        {
            visit.Revoke();
            Check(token.IsCancellationRequested, "synchronous revoke cancels grant");
            return lease;
        }).WaitAsync(ct);
        Check(lease.IsDisposed && clears == 1, "reentrant revoke releases returned source");
    }

    static async Task Recording(CancellationToken ct, string[] scenarios)
    {
        foreach (var scenario in scenarios)
        {
            var synthetic = new Producer(ResearchMode.Synthetic);
            var live = new Producer(ResearchMode.Live);
            using var host = new StudioWindow(new StudioFactory(mode =>
                mode == ResearchMode.Synthetic ? synthetic : live, true), new());
            var monitor = new MonitorPage(host, host.Settings);
            host.RegisterPage(monitor, "Monitor", "Theo dõi");
            host.RegisterPage(new Page(), "Diagnostics", "Chẩn đoán");
            host.StartPosition = FormStartPosition.Manual;
            host.Location = new Point(-32000, -32000);
            host.Size = new(420,280);
            host.ShowInTaskbar = false;
            host.Show();
            while (host.Session?.State != StudioState.Running) await Task.Delay(5,ct);
            Check(monitor.Recording.Parent is null, "synthetic monitor excludes recording controls");
            await host.NavigateAsync("diagnostics",ct);
            synthetic.Exit.SetResult(true);
            Check(await host.SwitchModeAsync(ResearchMode.Live), "enter disconnected live");
            while (host.Session?.State != StudioState.Running) await Task.Delay(5,ct);
            await host.NavigateAsync("monitor", ct);
            if (scenario == "stop")
            {
                var publish = (Action<StudioSnapshot>)typeof(StudioSession)
                    .GetField("Updated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(host.Session)!;
                foreach (var terminal in new[] { StudioState.Failed, StudioState.Disconnected,
                    StudioState.Stopping, StudioState.Stopped, StudioState.Unavailable, StudioState.CleanupIncomplete })
                {
                    publish(new(StudioState.Running, [new(live.Session, 1, 1000000, [], null, "walking", "v1")], 0));
                    Check(monitor.HistoryListItem(0).Contains("walking"), "live prediction rendered");
                    if (terminal == StudioState.Disconnected) await host.NavigateAsync("overview", ct);
                    publish(new(terminal, [], 0));
                    Check(monitor.PredictionHistoryCount == 0 && !monitor.HistoryListItem(0).Contains("walking"),
                        $"live history cleared on {terminal}");
                    await host.NavigateAsync("overview", ct);
                    await host.NavigateAsync("monitor", ct);
                    Check(!monitor.HistoryListItem(0).Contains("walking"), "live history stays cleared on return");
                }
                publish(new(StudioState.Running, [], 0));
            }
            var panel = monitor.Recording;
            panel.Study.Text = @"C:\synthetic\only";
            Check(!panel.Start.Enabled && live.Starts == 0 && panel.Visible, "no automatic recording");
            panel.Consent.Checked = true;
            panel.Model.SelectedIndex = 1;
            Check(!panel.Start.Enabled && !panel.Consent.Checked, "model change revokes consent");
            panel.Consent.Checked = true;
            panel.Study.Text += "2";
            Check(!panel.Start.Enabled, "folder change revokes consent");
            panel.Consent.Checked = true;
            var starting = panel.BeginAsync();
            await panel.BeginAsync();
            Check(live.Starts == 1 && !panel.Start.Enabled && panel.Stop.Enabled && !panel.Consent.Checked,
                "one start per confirmation");
            if (scenario != "pending")
                live.Ack.SetResult(new(scenario != "rejected", scenario == "rejected" ? "denied" : "ok", null));
            if (scenario != "pending" && scenario != "rejected") await starting.WaitAsync(ct);
            if (scenario is "failed-close" or "failed-leave")
            {
                var notify = (Action<StudioSnapshot>)typeof(StudioSession)
                    .GetField("Updated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(host.Session)!;
                var plot = (Csi.Research.Charts.ChartWindow)monitor.Chart.GetType()
                    .GetField("window", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(monitor.Chart)!;
                notify(new(StudioState.Running, [new(live.Session, 1, 1000000,
                    [new("a", "b", 1, 0, -50, 1, 2)], null, "walking", "v1")], 0));
                Check(plot.Incoming.Count == 1 && monitor.FrameStateText.Contains("walking") &&
                    monitor.HistoryListItem(0).Contains("walking"), $"{scenario} live data visible");
                plot.TogglePause();
                bool Cleared(StudioState expected) =>
                    monitor.StateLabelText == StudioText.State(host.Settings.Language, expected) &&
                    monitor.StateText == monitor.StateLabelText && !monitor.FrameStateText.Contains("walking") &&
                    monitor.PredictionHistoryCount == 0 && !monitor.HistoryListItem(0).Contains("walking") &&
                    plot.Display.Count == 0 && plot.Incoming.Count == 0;
                long atStop = -1, atFailure = -1;
                host.SnapshotReceived += snapshot =>
                {
                    if (snapshot.State == StudioState.Stopping) atStop = snapshot.Dropped;
                    if (snapshot.State == StudioState.CleanupIncomplete) atFailure = snapshot.Dropped;
                };
                // Keep the UI thread occupied until the burst fills the pending queue.
                live.Burst.SetResult();
                Check(live.BurstDone.Task.Wait(TimeSpan.FromSeconds(3)), $"{scenario} pending burst");
                Task? navigation = null;
                if (scenario == "failed-close")
                    host.RaiseFormClosingForTest(new FormClosingEventArgs(CloseReason.UserClosing, false));
                else navigation = host.NavigateAsync("overview", ct);
                await live.Stopping.Task.WaitAsync(ct);
                bool clearedAtStop = Cleared(StudioState.Stopping);
                live.Exit.SetResult(false);
                if (navigation != null)
                {
                    try { await navigation.WaitAsync(ct); throw new Exception("Unexpected navigation success"); }
                    catch (InvalidOperationException ex) when (ex.Message == "Capture cleanup incomplete.") { }
                }
                else await Until(() => host.StateLabel.Text == StudioText.State(host.Settings.Language,
                    StudioState.CleanupIncomplete), ct);
                Check(host.CurrentPageId == "monitor" && monitor.Visible && live.Disposals == 1 &&
                    host.Session.State == StudioState.CleanupIncomplete, $"{scenario} failure retains monitor");
                Check(host.Session.Log[^1].Dropped == 384 && atStop == 384 && atFailure == 384 &&
                    host.DroppedLabel.Text.Contains("384"),
                    $"{scenario} frozen drops log={host.Session.Log[^1].Dropped}, stopping={atStop}, failure={atFailure}");
                Check(clearedAtStop && Cleared(StudioState.CleanupIncomplete),
                    $"{scenario} cleared at stop={clearedAtStop}, final={monitor.StateText}, plot={plot.Display.Count}");
                continue;
            }

            Task? leaving = scenario == "leave" ? host.NavigateAsync("overview", ct) : null;
            if (scenario == "rejected" || leaving != null) await live.Stopping.Task.WaitAsync(ct);
            if (scenario is "pending" or "stop")
            {
                var escape = typeof(MonitorPage).GetMethod("ProcessCmdKey",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                bool SendKey(Keys key) => (bool)escape.Invoke(monitor, [new Message(), key])!;
                Check(SendKey(Keys.Escape), "Escape stops capture from any monitor scroll position");
                await live.Stopping.Task.WaitAsync(ct);
            }
            Task<bool> stop = panel.StopAsync();
            await live.Stopping.Task.WaitAsync(ct);
            Check(!stop.IsCompleted && panel.StopAsync() == stop && !panel.Start.Enabled, "joined stop barrier");
            if (scenario == "pending") live.Ack.SetResult(new(true,"ok",null));
            live.Exit.SetResult(scenario != "cleanup");
            Check(await stop.WaitAsync(ct) == (scenario != "cleanup"), "owner cleanup result");
            await starting.WaitAsync(ct);
            if (leaving != null) await leaving.WaitAsync(ct);
            Check(live.Disposals == 1 && !panel.Start.Enabled && !panel.Stop.Enabled &&
                host.Session.RunningBackend == null, "one release and no late restart");
            Check(await host.ShutdownCoreAsync() == (scenario != "cleanup"), "shutdown preserves outcome");
        }
    }

    static async Task DiagnosticDestination(CancellationToken ct)
    {
        var sandbox = Directory.CreateTempSubdirectory("host-diagnostics-");
        try
        {
            string root = sandbox.CreateSubdirectory("research source").FullName;
            string study = Directory.CreateDirectory(Path.Combine(root, "recordings", "fixture")).FullName;
            string existing = Path.Combine(study, "result.json");
            string output = Path.Combine(sandbox.FullName, "diagnostics.json");
            File.WriteAllText(existing, "original");
            async Task<bool> Save(string path, string? configured)
            {
                try { return await StudioPages.SaveDiagnosticsAsync(path, configured, "{}"u8.ToArray(), ct); }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
            var replaced = await Save(existing, root);
            var created = await Save(Path.Combine(study, "diagnostics.json"), root);
            Check(!replaced && !created && File.ReadAllText(existing) == "original" &&
                Directory.GetFiles(study).SequenceEqual([existing]), "diagnostics cannot replace or add study files");
            Check(!await Save(Path.Combine(root, "diagnostics.json"), root) &&
                !await Save(Path.Combine(sandbox.FullName, "unused", "..", "research source", "report.json"), root) &&
                !await Save(Path.Combine(study.ToUpperInvariant(), "other.json"), root),
                "protected tree and path aliases refused");
            Check(!await Save(output, null) && !await Save(output, Path.Combine(root, "missing")) &&
                !File.Exists(output), "unavailable research root fails closed");
            Check(!await Save(@"\\?\" + Path.Combine(study, "device.json"), root) &&
                !await Save(existing + ":stream.json", root) && !await Save(output, @"\\?\" + root),
                "device and stream aliases rejected");
            var alias = Path.Combine(sandbox.FullName, "alias");
            try { Directory.CreateSymbolicLink(alias, root); }
            catch (UnauthorizedAccessException) { Console.WriteLine("SKIP symlink privilege unavailable"); }
            catch (IOException e) when ((e.HResult & 0xffff) == 1314)
            { Console.WriteLine("SKIP symlink privilege unavailable"); }
            if (Directory.Exists(alias))
            {
                Check(!await Save(Path.Combine(alias, "recordings", "fixture", "alias.json"), root) &&
                    !await Save(output, alias) && Directory.GetFiles(study).SequenceEqual([existing]),
                    "directory aliases refused for both destination and configured root");
                Directory.Delete(alias);
            }
            Check(await Save(output, root) && File.ReadAllText(output) == "{}", "new external diagnostics");
            File.WriteAllText(output, "preserve");
            Check(!await Save(output, root) && File.ReadAllText(output) == "preserve" &&
                Directory.GetFiles(sandbox.FullName).SequenceEqual([output]), "never replace even an external file");

            foreach (bool configured in new[] { false, true })
            {
                using var host = Csi.Research.Studio.Program.CreateConfiguredWindow(
                    new StudioSettingsStore(Path.Combine(sandbox.FullName, "settings")),
                    configured ? ["--python", Path.Combine(sandbox.FullName, "unused.exe"), "--research-root", root] : []);
                host.StartPosition = FormStartPosition.Manual;
                host.Location = new(-32000, -32000);
                host.ShowInTaskbar = false;
                host.Show();
                await Until(() => host.Session?.State == StudioState.Running, ct);
                await host.NavigateAsync("diagnostics", ct);
                var page = host.ContentPanel.Controls[0];
                var refresh = (Button)page.Controls.Find("refresh", true).Single();
                await Until(() => refresh.Enabled, ct);
                refresh.PerformClick();
                await Until(() => refresh.Enabled, ct);
                Check(host.Session!.Mode == ResearchMode.Synthetic &&
                    page.Controls.Find("export", true).Single().Enabled == configured,
                    "synthetic diagnostics require configured research boundary " + configured);
                await host.ShutdownCoreAsync();
            }
        }
        finally { sandbox.Delete(recursive: true); }
    }

    // Model a message loop that can deliver callbacks faster than producer writes.
    // Even without any backlog at the dispatcher, a burst must not post per frame.
    sealed class ImmediateContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    static async Task CheckBatching()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var source = new Producer(ResearchMode.Synthetic);
        source.Exit.SetResult(true);
        await using var session = new StudioFactory(_ => source).CreateSession(new ImmediateContext());
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batches = new System.Collections.Concurrent.ConcurrentQueue<StudioSnapshot>();
        session.Updated += snapshot =>
        {
            if (snapshot.State != StudioState.Running) return;
            if (snapshot.Signals.IsDefaultOrEmpty) { ready.TrySetResult(); return; }
            batches.Enqueue(snapshot);
            if (snapshot.Signals[^1].Sequence == 512) done.TrySetResult();
        };
        session.Start();
        await ready.Task.WaitAsync(timeout.Token);
        source.Burst.SetResult();
        await done.Task.WaitAsync(timeout.Token);
        Check(await session.StopAsync().WaitAsync(timeout.Token), "batch producer drained");
        var frames = batches.SelectMany(x => x.Signals).ToArray();
        Check(batches.Count < 512 && batches.All(x => x.Signals.Length <= 128),
            $"burst coalesced into {batches.Count} bounded callbacks");
        Check(frames.Length + batches.Last().Dropped == 512 && frames[^1].Sequence == 512 &&
            frames.Zip(frames.Skip(1)).All(pair => pair.First.Sequence < pair.Second.Sequence),
            "last frame delivered with ordered samples and exact drops");
    }


    static async Task Run()
    {
        await CheckBatching();
        using (var stopDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            await Recording(stopDeadline.Token, ["failed-leave", "failed-close"]);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = deadline.Token;
        await Recording(ct, ["stop", "pending", "leave", "rejected", "cleanup"]);
        await OfflineViews(ct);
        await DiagnosticDestination(ct);
        await Composition(ct);
        foreach (var scenario in new[] { "offline", "live", "stop-failed", "shutdown", "dispose", "reentrant" })
        {
            var created = new List<Producer>();
            var factory = new StudioFactory(mode =>
            {
                var producer = new Producer(mode);
                lock (created) created.Add(producer);
                return producer;
            }, true);
            using var host = new StudioWindow(factory, new());
            var page = new Page(); host.RegisterPage(page, "Diagnostics", "Chẩn đoán");
            host.StartPosition = FormStartPosition.Manual;
            host.Location = new Point(-32000,-32000);
            host.ShowInTaskbar = false;
            host.Show();
            while (host.Session?.State != StudioState.Running) await Task.Delay(5,ct);
            var old = host.Session;
            Check(old.Mode == ResearchMode.Synthetic && !await host.SwitchModeAsync(ResearchMode.Live),
                "synthetic startup, no switch from overview");
            await host.NavigateAsync("diagnostics",ct);
            var mode = scenario == "live" ? ResearchMode.Live : ResearchMode.Offline;
            var oldDispatch = (Action<StudioSnapshot>)typeof(StudioSession)
                .GetField("Updated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(old)!;
            oldDispatch(new(StudioState.Running, [new(old.RunningBackend!.Session, 5, 1, [], null, "running", "a")], 0));
            Task<bool>? nested = null;
            if (scenario == "reentrant")
                host.SnapshotReceived += snapshot =>
                {
                    if (snapshot.State == StudioState.Starting) nested = host.ShutdownCoreAsync();
                };
            var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            host.SnapshotReceived += snapshot => { if (snapshot.State == StudioState.Running) running.TrySetResult(); };
            long observed = -1;
            host.SnapshotReceived += snapshot => observed = snapshot.Dropped;
            created[0].Burst.SetResult();
            // Keep the UI from dispatching until the bounded queue has overflowed.
            Check(created[0].BurstDone.Task.Wait(TimeSpan.FromSeconds(3)), "burst completed");
            var change = host.SwitchModeAsync(mode);
            await created[0].Stopping.Task.WaitAsync(ct);
            Check(created.Count == 1 && !change.IsCompleted && !await host.SwitchModeAsync(mode),
                "single producer until cleanup");
            Check(observed == 384 && old.Log[^1].Dropped == 384, "stop preserves pending drops");
            Task<bool>? closing = scenario == "shutdown" ? host.ShutdownCoreAsync() : null;
            if (scenario == "dispose") host.Dispose();
            created[0].Exit.SetResult(scenario != "stop-failed");
            bool switched = await change.WaitAsync(ct);
            if (scenario == "dispose")
                Check(!switched && page.IsDisposed && host.Overview.IsDisposed, "dispose after blocked stop");
            else if (scenario == "reentrant")
                Check(!switched && nested != null && await nested.WaitAsync(ct) && created.Count == 1, "shutdown during Starting");
            else if (closing != null)
                Check(!switched && await closing.WaitAsync(ct) && created.Count == 1, "shutdown wins");
            else if (scenario == "stop-failed")
                Check(observed == 384 && !switched && old.State == StudioState.CleanupIncomplete && created.Count == 1 &&
                    !await host.SwitchModeAsync(mode) && !await host.ShutdownCoreAsync(), "failed cleanup blocks restart");
            else
            {
                await running.Task.WaitAsync(ct);
                Check(observed == 0 && switched && host.Session != old && host.Session.Mode == mode && created.Count == 2 &&
                    old.RunningBackend == null && host.Session.RunningBackend == created[1], "fresh session " + mode);
                int stale = 0;
                host.SnapshotReceived += s => { if (s.Dropped == 999) stale++; };
                oldDispatch(new StudioSnapshot(StudioState.Disconnected, [], 999));
                Check(stale == 0, "late terminal ignored");
                await host.NavigateAsync("overview",ct);
                Check(host.Overview.FreshnessText == StudioText.Get(host.Settings.Language, StudioKeys.FreshNone),
                    "freshness reset");
                await host.NavigateAsync("diagnostics",ct);
                var publish = (Action<StudioSnapshot>)typeof(StudioSession)
                    .GetField("Updated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(host.Session)!;
                publish(new(StudioState.Running, [new(created[1].Session, 9, 1, [], null, "running", "b")], 0));
                await host.NavigateAsync("overview",ct);
                Check(host.Overview.SequenceText == "9" && !host.Overview.SamplesCleared, "hidden new sample");
                created[1].Exit.SetResult(true);
                Check(await host.ShutdownCoreAsync(), "shutdown");
            }
            host.Dispose();
            Check(!await host.SwitchModeAsync(mode), "disposed switch declined");
            Check(created.All(p => p.Disposals == 1), "exactly one release");
        }
    }

    sealed class Page : Panel, IStudioPage
    {
        public string Id => "diagnostics";
        public Control View => this;
        public Task ActivateAsync(CancellationToken ct) => Task.CompletedTask;
        public Task DeactivateAsync() => Task.CompletedTask;
    }

    sealed class Producer(ResearchMode mode) : IResearchBackend
    {
        public Guid Session { get; } = Guid.NewGuid();
        public ResearchMode Mode => mode;
        public int Starts;
        public readonly TaskCompletionSource<BackendReply> Ack = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Disposals;
        public readonly TaskCompletionSource Burst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource BurstDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Stopping = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> Exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<BackendReply> SendAsync(string command, System.Text.Json.JsonElement? payload, CancellationToken ct)
        {
            if (command != "recordingStart" || Mode != ResearchMode.Live || payload is not { } data ||
                !data.GetProperty("consent").GetBoolean() || !data.GetProperty("record").GetBoolean() ||
                data.GetProperty("model").GetString() != "v1" ||
                data.GetProperty("study").GetString() != @"C:\synthetic\only2") throw new InvalidOperationException();
            Starts++;
            return Ack.Task;
        }
        public async IAsyncEnumerable<SignalFrame> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            await Burst.Task.WaitAsync(ct);
            for (int i = 1; i <= 512; ++i)
                yield return new(Session, i, i, [], null, "running", null);
            BurstDone.SetResult();
            await Task.Delay(Timeout.Infinite,ct);
            yield break;
        }
        public async ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposals);
            Stopping.TrySetResult();
            if (!await Exit.Task) throw new IOException();
        }
    }
}
