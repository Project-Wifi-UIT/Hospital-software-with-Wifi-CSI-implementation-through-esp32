namespace Performance;

internal static partial class Workloads
{
    public static async Task Host(int seconds)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4 * seconds + 30));
        var ct = timeout.Token;
        var ownership = new Ownership();
        var first = new Producer(ownership, true);
        var next = new Producer(ownership, false);
        var factory = new StudioFactory(_ => ownership.Starts == 0 ? first : next);
        using var host = new StudioWindow(factory, new()) { ClientSize = new(1280, 720) };
        var monitor = new MonitorPage(host, host.Settings);
        var feed = new CameraFeed();
        var camera = new CameraPage(feed);
        var offline = new OfflineFixtures(ct);
        var evaluation = new EvaluationPage(offline);
        var replay = new ReplayPage(offline);
        IStudioPage[] pages = [monitor, camera, evaluation, replay, new DiagnosticsPage()];
        foreach (var page in pages) host.RegisterPage(page, page.Id, page.Id);
        _ = host.Handle; // OnHandleCreated starts Synthetic. Never show the form.
        var nav = new Latency();
        var transitions = new List<string>();
        string stage = "startup";
        async Task Navigate(string page)
        {
            stage = $"navigate-{page}";
            long start = Stopwatch.GetTimestamp();
            await host.NavigateAsync(page, ct);
            double time = Ms(start);
            nav.Add(time);
            transitions.Add($"{page}={time:F2}");
            Require(host.CurrentPageId == page && !host.Visible, "hidden navigation to " + page);
            await Task.Yield();
            stage = page;
        }

        await first.Ready.Task.WaitAsync(ct);
        await Navigate("diagnostics");
        await PressureAndReplacement(host, first, next, ownership, ct);

        var delivery = new Latency();
        long last = 0, gaps = 0;
        int received = 0, largest = 0;
        long dropped = 0;
        void Observe(StudioSnapshot snapshot)
        {
            largest = Math.Max(largest, snapshot.Signals.Length);
            dropped = snapshot.Dropped;
            foreach (var frame in snapshot.Signals)
            {
                if (frame.Session != next.Session || frame.Sequence <= last)
                    throw new InvalidOperationException("wrong session or sequence");
                gaps += frame.Sequence - last - 1;
                last = frame.Sequence;
                delivery.Add(next.Clock.Elapsed.TotalMilliseconds - frame.ElapsedUs / 1000d);
                received++;
            }
        }
        host.SnapshotReceived += Observe;
        await Navigate(monitor.Id);
        await using var probe = new UiProbe(() => Volatile.Read(ref stage), ct);

        using (new Phase("Monitor"))
        {
            var chart = Field<SignalChart>(monitor, "chart");
            var history = Field<ChartWindow>(chart, "window").Incoming;
            using var render = new Renderer(chart, () => history.Count == 0 ? -1 : history[history.Count - 1].Sequence);
            stage = "monitor-load";
            long start = Stopwatch.GetTimestamp();
            next.Go.SetResult();
            await Task.Delay(seconds * 1000, ct);
            render.Report("Hosted monitor", Ms(start) / 1000);
            Require(history.Count > 0 && history.Session == next.Session, "monitor current session");
        }

        int layouts = 0;
        void CountLayout(object? sender, LayoutEventArgs e) => layouts++;
        var body = Field<TableLayoutPanel>(camera, "body");
        body.Layout += CountLayout;
        await Navigate(camera.Id);
        int navigationLayouts = layouts;
        using (new Phase("Camera"))
        {
            var preview = Field<Control>(camera, "previewBox");
            _ = camera.Handle;
            using var render = new Renderer(preview, () => feed.CopiedSequence, camera);
            Field<CheckBox>(camera, "consent").Checked = true;
            long start = Stopwatch.GetTimestamp();
            await Method<Func<Task>>(camera, "StartPreviewAsync")();
            double startup = Ms(start);
            int startingLayouts = layouts;
            render.ExcludeStartup();
            stage = "preview";
            start = Stopwatch.GetTimestamp();
            await Task.Delay(seconds * 1000, ct);
            double elapsed = Ms(start) / 1000;
            body.Layout -= CountLayout;
            Console.WriteLine($"Camera body layouts navigation={navigationLayouts} " +
                $"setup+start={startingLayouts - navigationLayouts} streaming={layouts - startingLayouts}");
            render.Report("Preview", elapsed);
            Console.WriteLine($"Preview start={startup:F2}ms unique copies={feed.Copies} " +
                $"skipped={feed.Skipped} publish-to-copy {feed.Age}");
            Require(render.Count == feed.Copies && feed.Copies + feed.Skipped == feed.CopiedSequence,
                "distinct preview frames accounted");
        }
        stage = "revoke";
        // A synchronous successful stop can reuse Task.FromResult(true). Hold
        // the acknowledgement to prove ownership of a fresh pending barrier.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        feed.StopGate = release;
        var previousStop = Field<Task<bool>>(camera, "stopping");
        int copies = feed.Copies;
        long cancel = Stopwatch.GetTimestamp();
        Task<bool> barrier;
        try
        {
            Field<CheckBox>(camera, "consent").Checked = false;
            barrier = Field<Task<bool>>(camera, "stopping");
            Require(!barrier.IsCompleted && WithdrawalStarted(camera, feed, previousStop),
                "consent withdrawal immediately stopped and cleared preview");
        }
        finally { release.TrySetResult(); }
        Require(await barrier.WaitAsync(ct) && feed.Status.State == "off", "consent withdrawal confirmed stop");
        Console.WriteLine($"Preview revoke through stop={Ms(cancel):F2}ms");
        Console.WriteLine($"Synthetic RGB24 produced={feed.Produced} rate={feed.Produced / feed.Seconds:F2}Hz " +
            $"independent synthetic differences={feed.Scores} rate={feed.Scores / feed.Seconds:F2}Hz");
        Require(feed.Scores > 0 && feed.Scores <= feed.Produced, "independent sampling ran");
        await Task.Delay(100, ct);
        Require(feed.Stops == 1 && copies == feed.Copies && PreviewCleared(camera), "preview quiet and clear");
        await camera.DeactivateAsync().WaitAsync(ct);
        Require(feed.Stops == 1 && copies == feed.Copies && PreviewCleared(camera), "deactivation preserved stopped preview");

        await Navigate(evaluation.Id);
        Field<CheckBox>(evaluation, "consent").Checked = true;
        var request = Method<Func<string, Task>>(evaluation, "RunAsync")("v1");
        Require(!request.IsCompleted, "pending evaluation");
        stage = "evaluation-pending";
        int before = probe.Count;
        await Task.Delay(seconds * 1000, ct);
        Require(probe.Count > before && !request.IsCompleted, "UI posts during pending evaluation");
        cancel = Stopwatch.GetTimestamp();
        await Navigate(replay.Id);
        await offline.Cancelled.Task.WaitAsync(ct);
        Console.WriteLine($"Evaluation navigate through cancellation observed={Ms(cancel):F2}ms");
        var fresh = new OfflineFixtures(ct);
        evaluation.Bind(fresh);
        offline.Finish.TrySetResult();
        await request.WaitAsync(ct);
        Require(Field<object?>(evaluation, "source") == fresh && Field<string>(evaluation, "status") == "idle",
            "late evaluation error ignored");

        using (new Phase("Replay"))
        {
            layouts = 0;
            var table = replay.Controls.OfType<TableLayoutPanel>().Single();
            table.Layout += CountLayout;
            Field<CheckBox>(replay, "consent").Checked = true;
            long start = Stopwatch.GetTimestamp();
            await Method<Func<Task>>(replay, "OpenAsync")().WaitAsync(ct);
            double open = Ms(start);
            var scrub = Field<TrackBar>(replay, "scrub");
            Require(scrub.Maximum == 4094, "validated 4095 replay windows");
            int openLayouts = layouts;
            await Task.Yield();
            start = Stopwatch.GetTimestamp();
            int from = ReplayStart(scrub.Maximum, seconds);
            scrub.Value = from;
            double seek = Ms(start);
            int seekLayouts = layouts - openLayouts;
            await Task.Yield();
            start = Stopwatch.GetTimestamp();
            Method<Action>(replay, "TogglePlayback")();
            double play = Ms(start);
            table.Layout -= CountLayout;
            before = probe.Count;
            stage = "playback";
            long playback = Stopwatch.GetTimestamp();
            int previous = from;
            // Sample the last two seconds separately, including during warm-up.
            if (seconds > 2)
            {
                await Task.Delay((seconds - 2) * 1000, ct);
                previous = scrub.Value;
            }
            await Task.Delay(2000, ct);
            double elapsed = Ms(playback) / 1000;
            Require(scrub.Value > 4000 && probe.Count > before, "replay timer and UI posts advanced");
            Require(ReplayAdvanced(replay, from, previous, elapsed), "active replay advanced through final interval");
            Console.WriteLine($"Replay fixture generation + validation + open={open:F2}ms seek {from}={seek:F2}ms " +
                $"play={play:F2}ms body layouts consent+open={openLayouts} seek={seekLayouts} " +
                $"playback={elapsed:F2}s positions={from}->{previous}->{scrub.Value}/{scrub.Maximum} active=true");
        }
        await Navigate("overview");
        Require(offline.ReplayLease.IsCancellationRequested && Field<object?>(replay, "timeline") == null,
            "replay cancelled and cleared");
        var pending = Field<Queue<StudioSignal>>(monitor, "pendingSignals");
        Require(pending.Count == 128 && pending.Last().Sequence - pending.First().Sequence == 127,
            "hidden monitor retains last 128");
        await Navigate(monitor.Id);
        Require(pending.Count == 0, "monitor consumed backlog");
        await Task.Delay(120, ct);
        next.Pause.SetResult();
        await next.Paused.Task.WaitAsync(ct);
        while (last < next.Produced) await Task.Delay(5, ct);
        host.SnapshotReceived -= Observe;
        Console.WriteLine($"Host 120Hz requested produced={next.Produced} actual={next.Produced / next.ProductionSeconds:F2}Hz " +
            $"received={received} maxBatch={largest} dropped={dropped} yield-to-host {delivery}");
        await probe.DrainAsync();
        Console.WriteLine($"UI post {probe.Report("monitor-load", "preview", "evaluation-pending", "playback")} " +
            $"navigation {nav} ms {string.Join(" ", transitions)}");
        Require(largest is > 0 and <= 128 && received + dropped == next.Produced && gaps == dropped,
            "host batch bound and paced sequence accounting");
        var session = Field<StudioSession>(host, "session");
        long shutdown = Stopwatch.GetTimestamp();
        host.Close();
        while (!host.IsDisposed) await Task.Delay(5, ct);
        Console.WriteLine($"Form close through disposal={Ms(shutdown):F2}ms");
        Require(pages.All(p => p.View.IsDisposed) && !Field<bool>(monitor, "subscribed") &&
            Field<Delegate?>(host, "SnapshotReceived") == null && Field<Delegate?>(host, "SettingsChanged") == null &&
            session.State == StudioState.Stopped && Field<Delegate?>(session, "Updated") == null, "pages released");
        Require(ownership is { Starts: 2, Active: 0, Overlap: 0 } &&
            new[] { first, next }.All(p => p.Readers == 1 && p.Disposals == 1 && p.Cancelled),
            "one active producer and reader, exactly one release each");
    }

    static bool PreviewCleared(CameraPage camera) =>
        Field<byte[]>(camera, "frame").All(b => b == 0) &&
        Field<Bitmap?>(Field<Control>(camera, "previewBox"), "image") == null;

    static bool WithdrawalStarted(CameraPage camera, CameraFeed feed, Task<bool> previousStop) =>
        Field<Task<bool>>(camera, "stopping") != previousStop && feed.Stops == 1 &&
        Field<object?>(camera, "run") == null && !Field<System.Windows.Forms.Timer>(camera, "timer").Enabled &&
        PreviewCleared(camera);

    // Keep the original seek when possible and reserve five seconds for startup and scheduler jitter.
    static int ReplayStart(int last, int seconds) => Math.Min(4000, last - seconds - 5);

    static bool ReplayAdvanced(ReplayPage replay, int from, int previous, double elapsed)
    {
        var scrub = Field<TrackBar>(replay, "scrub");
        return Field<Stopwatch>(replay, "clock").IsRunning && Field<string>(replay, "status") == "playing" &&
            scrub.Value < scrub.Maximum && scrub.Value > previous &&
            scrub.Value - from >= Math.Floor(elapsed) - 1; // One whole-second tick may still be queued.
    }

    public static async Task NegativeControls()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        var feed = new CameraFeed();
        using (var camera = new CameraPage(feed))
        {
            _ = camera.Handle;
            await camera.ActivateAsync(ct);
            Field<CheckBox>(camera, "consent").Checked = true;
            await Method<Func<Task>>(camera, "StartPreviewAsync")().WaitAsync(ct);
            while (feed.Copies == 0) await Task.Delay(10, ct);
            var prior = Field<Task<bool>>(camera, "stopping");
            // SetConsent suppresses the normal CheckedChanged withdrawal handler.
            Method<Action<bool>>(camera, "SetConsent")(false);
            Require(!Field<CheckBox>(camera, "consent").Checked && feed.Stops == 0 &&
                Field<object?>(camera, "run") != null && !PreviewCleared(camera) &&
                !WithdrawalStarted(camera, feed, prior), "suppressed withdrawal detected");
            await camera.DeactivateAsync().WaitAsync(ct);
            Require(feed.Stops == 1 && PreviewCleared(camera), "deactivation alone would mask missed withdrawal");
            Console.WriteLine("Withdrawal control detected live preview before deactivation");
        }

        // Reproduce completion before the stop call returns. Task identity
        // cannot distinguish successful synchronous calls on this path.
        var fast = new CameraFeed();
        using (var camera = new CameraPage(fast))
        {
            _ = camera.Handle;
            await camera.ActivateAsync(ct);
            Field<CheckBox>(camera, "consent").Checked = true;
            await Method<Func<Task>>(camera, "StartPreviewAsync")().WaitAsync(ct);
            while (fast.Copies == 0) await Task.Delay(10, ct);
            await Field<CancellationTokenSource>(camera, "run").CancelAsync();
            await Field<Task>(fast, "worker").WaitAsync(ct);
            Require(fast.Stops == 0 && !PreviewCleared(camera), "live image before synchronous stop");
            Field<CheckBox>(camera, "consent").Checked = false;
            Require(fast.Stops == 1 && PreviewCleared(camera) && fast.Status.State == "off" &&
                Field<object?>(camera, "run") == null && !Field<System.Windows.Forms.Timer>(camera, "timer").Enabled &&
                await Field<Task<bool>>(camera, "stopping").WaitAsync(ct), "synchronous withdrawal confirmed before leave");
        }

        await using (var probe = new UiProbe(() => "held", ct))
        {
            // Keep the STA occupied until a real callback is pending, then end sampling.
            Require(SpinWait.SpinUntil(() => probe.Posted == 1, 3000), "UI control posted");
            Thread.Sleep(450);
            var drain = probe.DrainAsync();
            Require(!probe.Complete && probe.Count == 0 && !drain.IsCompleted, "pending UI sample blocks report");
            await drain;
            Require(probe.Count == 1 && probe.Maximum >= 400, "final UI stall included");
            Console.WriteLine($"UI drain control {probe.Report("held")}");
        }

        using var replay = new ReplayPage(new OfflineFixtures(ct));
        await replay.ActivateAsync(ct);
        Field<CheckBox>(replay, "consent").Checked = true;
        await Method<Func<Task>>(replay, "OpenAsync")().WaitAsync(ct);
        var scrub = Field<TrackBar>(replay, "scrub");
        var clock = Field<Stopwatch>(replay, "clock");
        var anchor = typeof(ReplayPage).GetField("anchor", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var play = Method<Action>(replay, "TogglePlayback");
        var tick = Method<Action>(replay, "Tick");
        // Advance whole seconds via the anchor. Run the real Tick synchronously, outside measured cycles.
        void Advance(int position)
        {
            anchor.SetValue(replay, position);
            clock.Restart();
            tick();
        }
        scrub.Value = 4000;
        play();
        Advance(4094);
        Require(scrub.Value > 4000 && !clock.IsRunning && !ReplayAdvanced(replay, 4000, 4093, 300),
            "early replay end rejected despite forward progress");
        foreach (int seconds in new[] { 94, 95, 300 })
        {
            int from = ReplayStart(scrub.Maximum, seconds);
            scrub.Value = from;
            play();
            Advance(from + seconds - 2);
            int previous = scrub.Value;
            Require(previous == from + seconds - 2 && clock.IsRunning &&
                !ReplayAdvanced(replay, from, previous, seconds), "stalled replay rejected");
            Advance(from + seconds);
            Require(scrub.Value == from + seconds && scrub.Value > 4000 &&
                ReplayAdvanced(replay, from, previous, seconds), "accelerated replay still advancing");
            Console.WriteLine($"Accelerated replay control {seconds}s positions={from}->{previous}->{scrub.Value} active=true");
        }
        await replay.DeactivateAsync();
    }

    static async Task PressureAndReplacement(StudioWindow host, Producer first, Producer next,
        Ownership ownership, CancellationToken ct)
    {
        var old = Field<StudioSession>(host, "session");
        var stale = Field<Action<StudioSnapshot>>(old, "Updated");
        var batch = new TaskCompletionSource<StudioSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        int unexpected = 0;
        void Witness(StudioSnapshot s)
        {
            if (s.Dropped == 999) unexpected++;
            if (!s.Signals.IsEmpty) batch.TrySetResult(s);
        }
        host.SnapshotReceived += Witness;
        // Positive control before replacement, then invoke the same captured callback after it.
        var marker = new StudioSnapshot(StudioState.Running, [], 999);
        stale(marker);
        Require(unexpected == 1, "stale witness armed");
        first.Go.SetResult();
        Require(first.Full.Task.Wait(TimeSpan.FromSeconds(3)), "producer completed while UI held");
        var delivered = await batch.Task.WaitAsync(ct);
        Require(delivered.Dropped == 384 && delivered.Signals.Length == 128 &&
            delivered.Signals.Select(s => s.Sequence).SequenceEqual(Enumerable.Range(385, 128).Select(i => (long)i)),
            "512 burst drops oldest 384");
        var replace = Method<Func<ResearchMode, Task<bool>>>(host, "SwitchModeAsync");
        var changing = replace(ResearchMode.Synthetic);
        await first.Stopping.Task.WaitAsync(ct);
        try
        {
            Require(!changing.IsCompleted && !await replace(ResearchMode.Synthetic) && ownership.Starts == 1,
                "blocked cleanup excludes duplicate start");
        }
        finally { first.Exit.TrySetResult(); }
        Require(await changing.WaitAsync(ct), "fresh synthetic session");
        await next.Ready.Task.WaitAsync(ct);
        stale(marker);
        Require(unexpected == 1 && old.State == StudioState.Stopped &&
            Field<Action<StudioSnapshot>?>(old, "Updated") == null, "stale session detached and ignored");
        host.SnapshotReceived -= Witness;
        Console.WriteLine("Burst=512 retained=385..512 dropped=384, replacement and stale controls passed");
    }
}

// One outstanding post, timed from enqueue to callback. No wait for producer cadence.
internal sealed class UiProbe : IAsyncDisposable
{
    readonly CancellationTokenSource stop;
    readonly Task worker;
    readonly Latency samples = new();
    readonly Dictionary<string, int> coverage = new();
    int posted;
    string? at;
    public int Count { get; private set; }
    public int Posted => Volatile.Read(ref posted);
    public double Maximum => samples.Maximum;
    public bool Complete => worker.IsCompletedSuccessfully && Posted == Count;

    public UiProbe(Func<string> stage, CancellationToken timeout)
    {
        var ui = SynchronizationContext.Current!;
        stop = CancellationTokenSource.CreateLinkedTokenSource(timeout);
        var ct = stop.Token;
        worker = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                var ack = Producer.Gate();
                string origin = stage();
                long start = Stopwatch.GetTimestamp();
                ui.Post(_ =>
                {
                    double ms = Ms(start);
                    string current = stage();
                    if (ms > samples.Maximum) at = current;
                    if (current == origin) coverage[current] = coverage.GetValueOrDefault(current) + 1;
                    samples.Add(ms);
                    Count++;
                    ack.SetResult();
                }, null);
                Interlocked.Increment(ref posted);
                // Stopping the cadence must never cancel an already issued sample.
                await ack.Task.WaitAsync(timeout);
                try { await Task.Delay(25, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            }
        });
    }

    public string Report(params string[] phases)
    {
        string counts = $"posted={Posted} completed={Count} missing={Posted - Count}";
        Require(Complete && Count > 0, $"UI post drain incomplete {counts}");
        string loads = string.Join(" ", phases.Select(p => $"{p}={coverage.GetValueOrDefault(p)}"));
        Require(phases.All(coverage.ContainsKey), $"UI phase coverage incomplete {loads}");
        return $"{counts} {loads} {samples} slowest callback during={at}";
    }

    public async Task DrainAsync()
    {
        stop.Cancel();
        try { await worker.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception e)
        {
            throw new InvalidOperationException($"UI probe posted={Posted} completed={Count} missing={Posted - Count}", e);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await DrainAsync(); }
        finally { stop.Dispose(); }
    }
}
