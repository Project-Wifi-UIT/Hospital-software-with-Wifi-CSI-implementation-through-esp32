using System.Collections.Immutable;
using System.Reflection;
using Csi.Research;
using Csi.Research.Studio;

namespace Csi.Research.MonitorChecks;

// Offscreen STA checks for MonitorPage. No visible UI, no network, no packages.
// Exercises session isolation, missing values, hidden/reactivation, bounded
// prediction history, terminal clearing, bilingual/theme settings, accessible
// names, keyboard reachability, and narrow layouts at 348 px and 196 px.
internal static class Program
{
    private static int passed;
    private static int failed;
    private static readonly List<string> failures = [];

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetHighDpiMode(args.Contains("--logical-96") ? HighDpiMode.DpiUnaware : HighDpiMode.PerMonitorV2);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        try
        {
            Run("Construction and Id", ConstructionAndId);
            Run("Synthetic badge visible", SyntheticBadgeVisible);
            Run("Session isolation resets chart and state", SessionIsolationResetsChart);
            Run("Missing phase shows n/a", MissingPhaseShowsNotAvailable);
            Run("Missing values show n/a", MissingValuesShowNotAvailable);
            Run("Hidden page does not render; reactivation refreshes", HiddenThenReactivation);
            Run("Settings change updates text EN/VI", SettingsChangeUpdatesText);
            Run("Settings change applies dark/light", SettingsChangeAppliesTheme);
            Run("Prediction history is bounded", PredictionHistoryBounded);
            Run("Terminal state clears stale samples", TerminalStateClearsSamples);
            Run("Gap detection counts missing sequences", GapDetection);
            Run("Dispose detaches event handlers", DisposeDetachesHandlers);
            Run("Activate/Deactivate subscription lifecycle", SubscriptionLifecycle);
            foreach (var state in new[] { StudioState.Unavailable, StudioState.Running, StudioState.Disconnected })
                Run($"First visit after {state} on Overview", () => FirstVisit(state));
            Run("Dispose before first visit", DisposeBeforeVisit);
            Run("Accessible names present", AccessibleNamesPresent);
            Run("Keyboard reachability", KeyboardReachability);
            foreach (var width in new[] { 196, 348, 816, 1200, 1440 })
            foreach (var theme in Enum.GetValues<StudioTheme>())
            foreach (var language in Enum.GetValues<StudioLanguage>())
                Run($"Reachability {width} {theme} {language}", () => Layout(width, theme, language));
            foreach (var state in new[] { StudioState.Disconnected, StudioState.Stopped, StudioState.Running })
                Run($"Hidden host delivery {state}", () => HiddenDelivery(state));
            Run("Hidden replacement", () => HiddenDelivery(StudioState.Running, true));
            Run("Bounded hidden backlog", HiddenBacklog);
            Run("History language", HistoryLanguage);
            Run("History viewport", HistoryViewport);
            Run("Host event wiring via SnapshotReceived", HostEventWiring);
        }
        catch (Exception ex)
        {
            failed++;
            failures.Add($"Unhandled: {ex}");
        }
        Console.WriteLine($"MonitorChecks: {passed} passed, {failed} failed.");
        foreach (var failure in failures)
            Console.WriteLine("  FAIL: " + failure);
        return failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action check)
    {
        try
        {
            check();
            passed++;
            Console.WriteLine($"  PASS {name}");
        }
        catch (Exception ex)
        {
            failed++;
            failures.Add($"{name}: {ex.Message}");
            Console.WriteLine($"  FAIL {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // ---- Helpers ----------------------------------------------------------

    private static StudioWindow CreateHost(StudioSettings? settings = null) =>
        new(new StudioFactory(), settings ?? new StudioSettings());

    private static MonitorPage CreatePage(StudioWindow host, StudioSettings? settings = null) =>
        new(host, settings ?? host.Settings);

    private static LinkSample Link(string from = "sim-a", string to = "sim-b",
        double? amplitude = 0.5, double? phase = null, double? rssi = -55,
        double? spread = 0.02, int packets = 1) =>
        new(from, to, amplitude, phase, rssi, spread, packets);

    private static StudioSignal Signal(Guid session, long sequence, long elapsedUs,
        ImmutableArray<LinkSample> links, double? threshold = null,
        string state = "synthetic", string? model = null) =>
        new(session, sequence, elapsedUs, links, threshold, state, model);

    private static StudioSnapshot Snapshot(StudioState state,
        ImmutableArray<StudioSignal> signals, long dropped = 0) =>
        new(state, signals, dropped);

    private static ImmutableArray<StudioSignal> Signals(params StudioSignal[] signals) =>
        [.. signals];

    // ---- Checks -----------------------------------------------------------

    private static void ConstructionAndId()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        Assert(page.Id == "monitor", $"Expected Id 'monitor', got '{page.Id}'.");
        Assert(page.View is not null, "View must not be null.");
        Assert(ReferenceEquals(page.View, page), "View should be the page itself.");
        Assert(page.Chart is not null, "Chart must exist.");
    }

    private static void SyntheticBadgeVisible()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        Assert(page.SyntheticBadgeText == "SYNTHETIC",
            $"Expected SYNTHETIC badge, got '{page.SyntheticBadgeText}'.");
        // Vietnamese settings produce the Vietnamese badge.
        using var hostVi = CreateHost(new StudioSettings(StudioTheme.Dark, StudioLanguage.Vietnamese));
        using var pageVi = CreatePage(hostVi);
        Assert(pageVi.SyntheticBadgeText == "MÔ PHỎNG",
            $"Expected MÔ PHỎNG badge, got '{pageVi.SyntheticBadgeText}'.");
    }

    private static void SessionIsolationResetsChart()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();

        var sessionA = Guid.NewGuid();
        var sessionB = Guid.NewGuid();
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(sessionA, 0, 0, [Link()]),
            Signal(sessionA, 1, 40_000, [Link()]))));
        Assert(page.CurrentSessionId == sessionA, "Session A should be tracked.");
        Assert(page.ResetCount == 1, $"Expected 1 reset for first session, got {page.ResetCount}.");

        // Gap in session A.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(sessionA, 5, 200_000, [Link()]))));
        Assert(page.TotalGaps == 3, $"Expected 3 gaps in session A, got {page.TotalGaps}.");

        // Session B replaces A: chart resets, gaps and history clear.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(sessionB, 0, 0, [Link()], model: "model-x"))));
        Assert(page.CurrentSessionId == sessionB, "Session B should be tracked.");
        Assert(page.ResetCount == 2, $"Expected 2 resets after replacement, got {page.ResetCount}.");
        Assert(page.TotalGaps == 0, $"Gaps must reset on session change, got {page.TotalGaps}.");
        Assert(page.PredictionHistoryCount <= 1,
            $"History must clear on session change, got {page.PredictionHistoryCount}.");
    }

    private static void MissingPhaseShowsNotAvailable()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        var session = Guid.NewGuid();

        // Phase is null (as the synthetic backend sends): must show n/a, never a guessed value.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 0, 0, [Link(phase: null)]))));
        var detail = page.LinksDetailText;
        Assert(detail.Contains("n/a"), $"Expected n/a for missing phase, got: {detail}");
        Assert(!detail.Contains("phase 0"), "Phase must not be guessed as 0.");

        // When phase IS present, it shows with the rad unit from the data contract.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 1, 40_000, [Link(phase: 1.5)]))));
        detail = page.LinksDetailText;
        Assert(detail.Contains("rad"), $"Expected rad unit for present phase, got: {detail}");
        Assert(detail.Contains("1.5"), $"Expected phase value 1.5, got: {detail}");
    }

    private static void MissingValuesShowNotAvailable()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        var session = Guid.NewGuid();

        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 0, 0,
                [Link(amplitude: null, phase: null, rssi: null, spread: null)],
                threshold: null, model: null))));

        Assert(page.ThresholdText == "n/a", $"Threshold should be n/a, got '{page.ThresholdText}'.");
        Assert(page.ModelText == "n/a", $"Model should be n/a, got '{page.ModelText}'.");
        var detail = page.LinksDetailText;
        Assert(detail.Contains("n/a"), $"Link detail should contain n/a, got: {detail}");
        Assert(!detail.Contains("dBm 0") && !detail.Contains("rssi 0"),
            "RSSI must not be guessed as 0 when missing.");
    }

    private static void HiddenThenReactivation()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        var session = Guid.NewGuid();

        // Page is constructed but never activated and not parented.
        Assert(!page.IsActive, "Page should start inactive.");
        var initialGaps = page.GapsText;

        // Feed snapshots while hidden: state updates but controls do not render.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 0, 0, [Link()]),
            Signal(session, 3, 120_000, [Link()]))));
        Assert(page.TotalGaps == 2, $"State should track gaps while hidden, got {page.TotalGaps}.");
        Assert(page.GapsText == initialGaps,
            $"Hidden page must not render: gaps text changed from '{initialGaps}' to '{page.GapsText}'.");

        // Reactivate: the page renders the cached state.
        page.ActivateAsync(CancellationToken.None).Wait();
        Assert(page.IsActive, "Page should be active after activation.");
        Assert(page.GapsText == "2", $"After reactivation gaps should render '2', got '{page.GapsText}'.");
        Assert(page.SequenceText == "3", $"After reactivation sequence should be '3', got '{page.SequenceText}'.");

        // Deactivate again: rendering stops.
        page.DeactivateAsync().Wait();
        Assert(!page.IsActive, "Page should be inactive after deactivation.");
        var beforeGaps = page.GapsText;
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 7, 280_000, [Link()]))));
        Assert(page.GapsText == beforeGaps,
            "Deactivated page must not re-render controls.");
    }

    private static void SettingsChangeUpdatesText()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();

        Assert(page.HistorySectionText.Contains("Prediction history"),
            $"Expected English history heading, got '{page.HistorySectionText}'.");

        page.ApplySettings(new StudioSettings(StudioTheme.Dark, StudioLanguage.Vietnamese));
        Assert(page.HistorySectionText.Contains("Lịch sử"),
            $"Expected Vietnamese history heading, got '{page.HistorySectionText}'.");
        Assert(page.SyntheticBadgeText == "MÔ PHỎNG",
            $"Expected Vietnamese badge, got '{page.SyntheticBadgeText}'.");

        page.ApplySettings(new StudioSettings(StudioTheme.Dark, StudioLanguage.English));
        Assert(page.HistorySectionText.Contains("Prediction history"),
            $"Expected English again, got '{page.HistorySectionText}'.");
    }

    private static void SettingsChangeAppliesTheme()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();

        var darkBack = page.BackColor;
        page.ApplySettings(new StudioSettings(StudioTheme.Light, StudioLanguage.English));
        var lightBack = page.BackColor;
        Assert(darkBack != lightBack,
            $"Theme change must alter background: dark {darkBack} vs light {lightBack}.");
        page.ApplySettings(new StudioSettings(StudioTheme.Dark, StudioLanguage.English));
        Assert(page.BackColor == darkBack, "Switching back to dark must restore the background.");
    }

    private static void PredictionHistoryBounded()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        var session = Guid.NewGuid();

        // Feed 200 signals each carrying a model value; history must stay bounded.
        for (var batch = 0; batch < 20; batch++)
        {
            var signals = new StudioSignal[10];
            for (var i = 0; i < 10; i++)
            {
                var seq = batch * 10 + i;
                signals[i] = Signal(session, seq, seq * 40_000L, [Link()],
                    model: $"model-{seq % 5}", state: "synthetic");
            }
            page.ApplySnapshot(Snapshot(StudioState.Running, Signals(signals)));
        }
        Assert(page.PredictionHistoryCount <= MonitorPage.MaxPredictionHistory,
            $"History must be bounded at {MonitorPage.MaxPredictionHistory}, got {page.PredictionHistoryCount}.");
        Assert(page.PredictionHistoryCount == MonitorPage.MaxPredictionHistory,
            $"History should fill to the bound, got {page.PredictionHistoryCount}.");
        Assert(page.HistoryListCount <= MonitorPage.MaxPredictionHistory,
            $"History list must be bounded, got {page.HistoryListCount}.");

        // Signals without a model add no history entries (no fake data).
        using var host2 = CreateHost();
        using var page2 = CreatePage(host2);
        page2.ActivateAsync(CancellationToken.None).Wait();
        page2.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(Guid.NewGuid(), 0, 0, [Link()], model: null))));
        Assert(page2.PredictionHistoryCount == 0,
            $"Null model must not create history entries, got {page2.PredictionHistoryCount}.");
    }

    private static void TerminalStateClearsSamples()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        var session = Guid.NewGuid();

        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 0, 0, [Link()], threshold: 0.7, model: "m"))));
        Assert(!page.SamplesCleared, "Samples should be present while running.");
        Assert(page.SequenceText == "0", $"Sequence should show 0, got '{page.SequenceText}'.");

        // Terminal state clears the live sample readouts.
        page.ApplySnapshot(Snapshot(StudioState.Stopped, ImmutableArray<StudioSignal>.Empty));
        Assert(page.SamplesCleared, "Samples must clear on terminal state.");
        Assert(page.SequenceText == "n/a", $"Sequence must clear to n/a, got '{page.SequenceText}'.");
        Assert(page.ElapsedText == "n/a", $"Elapsed must clear to n/a, got '{page.ElapsedText}'.");
        Assert(page.ThresholdText == "n/a", $"Threshold must clear to n/a, got '{page.ThresholdText}'.");
        Assert(page.ModelText == "n/a", $"Model must clear to n/a, got '{page.ModelText}'.");

        // Disconnected also clears.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 1, 40_000, [Link()]))));
        Assert(!page.SamplesCleared, "Samples should be present again when running.");
        page.ApplySnapshot(Snapshot(StudioState.Disconnected, ImmutableArray<StudioSignal>.Empty));
        Assert(page.SamplesCleared, "Samples must clear on disconnect.");
    }

    private static void GapDetection()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        var session = Guid.NewGuid();

        // Sequences 0,1,2 then 5,6: missing 3,4 = 2 gaps. Then 6->9: missing 7,8 = 2 more.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 0, 0, [Link()]),
            Signal(session, 1, 40_000, [Link()]),
            Signal(session, 2, 80_000, [Link()]))));
        Assert(page.TotalGaps == 0, $"No gaps expected yet, got {page.TotalGaps}.");

        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 5, 200_000, [Link()]),
            Signal(session, 6, 240_000, [Link()]))));
        Assert(page.TotalGaps == 2, $"Expected 2 gaps (3,4), got {page.TotalGaps}.");

        // Gap within a single batch.
        page.ApplySnapshot(Snapshot(StudioState.Running, Signals(
            Signal(session, 7, 280_000, [Link()]),
            Signal(session, 10, 400_000, [Link()]))));
        Assert(page.TotalGaps == 4, $"Expected 4 total gaps (3,4,8,9), got {page.TotalGaps}.");
        Assert(page.GapsText == "4", $"Gaps readout should show 4, got '{page.GapsText}'.");
    }

    private static void DisposeDetachesHandlers()
    {
        var host = CreateHost();
        var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        Assert(page.IsSubscribed, "Page should be subscribed after activation.");
        page.Dispose();
        Assert(!page.IsSubscribed, "Page must unsubscribe on dispose.");

        // Raising the host event after disposal must not throw or touch the page.
        RaiseHostSnapshot(host, Snapshot(StudioState.Running, Signals(
            Signal(Guid.NewGuid(), 0, 0, [Link()]))));
        host.Dispose();
    }

    private static void SubscriptionLifecycle()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        Assert(page.IsSubscribed && CountSnapshotSubscribers(host) == 1,
            "Monitor needs one subscription before the first activation.");
        page.ActivateAsync(CancellationToken.None).Wait();
        Assert(page.IsSubscribed, "Activation must keep the subscription.");
        // Double activation must not double-subscribe.
        page.ActivateAsync(CancellationToken.None).Wait();
        Assert(page.IsSubscribed, "Page must remain subscribed.");
        Assert(CountSnapshotSubscribers(host) == 1,
            $"Expected exactly 1 subscriber, got {CountSnapshotSubscribers(host)}.");
        page.DeactivateAsync().Wait();
        Assert(page.IsSubscribed && CountSnapshotSubscribers(host) == 1,
            "Hidden monitor must keep exactly one feed subscription.");
        page.ActivateAsync(CancellationToken.None).Wait();
        Assert(CountSnapshotSubscribers(host) == 1, "Reactivation duplicated the subscription.");
        page.DeactivateAsync().Wait();
        page.Dispose();
        Assert(CountSnapshotSubscribers(host) == 0, "Hidden disposal leaked the subscription.");
    }

    private static void AccessibleNamesPresent()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        Assert(!string.IsNullOrWhiteSpace(page.AccessibleName),
            "Page must have an accessible name.");
        Assert(!string.IsNullOrWhiteSpace(page.Chart.AccessibleName),
            "Chart must have an accessible name.");
        // Every control in the tree that accepts input must have an accessible name;
        // WinForms falls back to Text when AccessibleName is not set explicitly.
        foreach (var control in AllControls(page))
        {
            if (control is Button or ListBox or TextBox or CheckBox or ComboBox)
                Assert(!string.IsNullOrWhiteSpace(control.AccessibleName ?? control.Text),
                    $"Control {control.GetType().Name} must have an accessible name or text.");
        }
    }

    private static void KeyboardReachability()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        // The chart toolbar buttons and the history list must be keyboard reachable.
        var tabStops = AllControls(page).Where(c => c.TabStop && c.CanSelect).ToArray();
        Assert(tabStops.Length > 0, "There must be keyboard-reachable controls.");
        Assert(tabStops.Any(c => c is ListBox), "History list must be keyboard reachable.");
        Assert(tabStops.Any(c => c is Button), "Chart buttons must be keyboard reachable.");
    }

    private static MonitorPage RegisterMonitor(StudioWindow host)
    {
        var page = CreatePage(host);
        host.RegisterPage(page, "Monitor", "Giám sát");
        return page;
    }

    private static MonitorPage OpenMonitor(StudioWindow host)
    {
        var page = RegisterMonitor(host);
        Navigate(host, page.Id);
        return page;
    }

    private static void Navigate(StudioWindow host, string id) =>
        host.NavigateAsync(id, CancellationToken.None).GetAwaiter().GetResult();

    private static T Field<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

    private static void ClickHostButton(StudioWindow host, string field) =>
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(Field<Button>(host, field), [EventArgs.Empty]);

    private static void Send(StudioWindow host, Guid session, int seq, string? model = null) =>
        RaiseHostSnapshot(host, Snapshot(StudioState.Running, Signals(
            Signal(session, seq, seq * 40_000L, [Link(), Link("sim-b", "sim-a")], model: model))));

    private static void CreateOffscreen(StudioWindow host)
    {
        // Create real parent handles for scroll and coordinate checks, without showing the form.
        typeof(Control).GetMethod("CreateControl", BindingFlags.NonPublic | BindingFlags.Instance,
            [typeof(bool)])!.Invoke(host, [true]);
        Assert(host.Created && !host.Visible, "Expected offscreen host creation");
    }

    private static void FirstVisit(StudioState expected)
    {
        using var host = CreateHost();
        var page = RegisterMonitor(host);
        var initialText = page.StateText;
        var chart = Field<Csi.Research.Charts.ChartWindow>(page.Chart, "window");
        CreateOffscreen(host);
        // Drain the empty factory's one posted startup snapshot while still on Overview.
        Application.DoEvents();
        Assert(Field<StudioState>(host, "lastState") == StudioState.Unavailable, "Missing startup state");
        if (expected != StudioState.Unavailable)
            Send(host, Guid.NewGuid(), 5, "early");
        if (expected == StudioState.Disconnected)
            RaiseHostSnapshot(host, Snapshot(expected, []));
        Assert(host.CurrentPageId == "overview" && !page.IsActive && page.StateText == initialText &&
            page.HistoryListCount == 1 && !page.HistoryListItem(0).Contains("early") &&
            Field<StudioState>(page.Chart, "state") == StudioState.Idle && chart.Display.Count == 0,
            "Monitor rendered while still on Overview");
        Navigate(host, page.Id);
        var actual = Field<StudioState>(host, "lastState");
        var chartState = Field<StudioState>(page.Chart, "state");
        Assert(actual == expected && page.StateText == StudioText.State(host.Settings.Language, expected) &&
            chartState == expected, $"Host {actual}, monitor {page.StateText}, chart {chartState}");
        bool running = expected == StudioState.Running;
        Assert(page.SequenceText == (running ? "5" : "n/a") && chart.Display.Count == (running ? 1 : 0) &&
            (!running || chart.Display[0].Sequence == 5), "First visit showed incorrect samples");
        Assert(page.HistoryListItem(0).Contains("early") == (expected != StudioState.Unavailable),
            "First visit lost or invented model history");
        Assert(CountSnapshotSubscribers(host) == 1, "First visit duplicated feed subscription");
    }

    private static void DisposeBeforeVisit()
    {
        using var host = CreateHost();
        var page = RegisterMonitor(host);
        Assert(CountSnapshotSubscribers(host) == 1, "Registered page missed its subscription");
        host.Dispose();
        Assert(page.IsDisposed && CountSnapshotSubscribers(host) == 0, "Unvisited page leaked its subscription");
    }

    private static void HiddenDelivery(StudioState next, bool replace = false)
    {
        using var host = CreateHost();
        var page = OpenMonitor(host);
        var session = Guid.NewGuid();
        Send(host, session, 5, "old");
        var chart = Field<Csi.Research.Charts.ChartWindow>(page.Chart, "window");
        Assert(chart.Display.Count == 1, "Missing baseline sample");
        Navigate(host, "overview");
        if (replace)
            Send(host, Guid.NewGuid(), 0, "new");
        else if (next == StudioState.Running)
            for (int i = 6; i <= 8; i++) Send(host, session, i, $"m{i}");
        else
            RaiseHostSnapshot(host, Snapshot(next, []));
        Assert(page.SequenceText == "5" && chart.Display.Count == 1, "Hidden controls changed");
        Navigate(host, page.Id);
        if (replace)
        {
            Assert(page.CurrentSessionId != session && chart.Display.Session == page.CurrentSessionId &&
                chart.Display.Count == 1 && page.SequenceText == "0" && page.HistoryListCount == 1 &&
                page.HistoryListItem(0).Contains("new"), "Old session survived hidden replacement");
        }
        else if (next == StudioState.Running)
        {
            Send(host, session, 9, "m9");
            Assert(page.TotalGaps == 0, $"Continuous feed reported {page.TotalGaps} missing frames");
            Assert(page.HistoryListCount == 5 && chart.Display.Count > 0 &&
                Enumerable.Range(0, chart.Display.Count).All(i => !chart.Display[i].GapBefore),
                "Continuous feed lost predictions or introduced chart gaps");
        }
        else
            Assert(page.StateText == StudioText.State(host.Settings.Language, next) &&
                page.SequenceText == "n/a" && chart.Display.Count == 0,
                $"Reopened with {page.StateText} {page.SequenceText}, chart count {chart.Display.Count}");
    }

    private static void HiddenBacklog()
    {
        using var host = CreateHost();
        var page = OpenMonitor(host);
        var session = Guid.NewGuid();
        Send(host, session, 0);
        Navigate(host, "overview");
        for (int i = 1; i <= 200; i++) Send(host, session, i, $"m{i}");
        Assert(page.SequenceText == "0", "Hidden backlog changed the readout");
        Navigate(host, page.Id);
        var rows = Field<Csi.Research.Charts.ChartWindow>(page.Chart, "window").Display;
        Assert(rows.Count == 128 && rows[0].Sequence == 73 && !rows[0].GapBefore &&
            rows[127].Sequence == 200 && page.TotalGaps == 0 && page.DroppedTotal == 0 &&
            page.HistoryListCount == MonitorPage.MaxPredictionHistory, "Backlog was unbounded or mislabeled");
        Send(host, session, 203);
        Assert(page.TotalGaps == 2 && rows[128].GapBefore, "Actual gap lost after catch-up");
    }

    private static void HistoryLanguage()
    {
        using var host = CreateHost();
        var page = OpenMonitor(host);
        var session = Guid.NewGuid();
        Send(host, session, 0);
        ClickHostButton(host, "languageButton");
        Assert(page.HistoryListItem(0) == "Chưa ghi nhận đầu ra mô hình", page.HistoryListItem(0));
        Send(host, session, 1, "test");
        Assert(page.HistoryListItem(0).Contains("0,040"), page.HistoryListItem(0));
        Navigate(host, "overview");
        ClickHostButton(host, "languageButton");
        Navigate(host, page.Id);
        Assert(page.HistoryListItem(0).Contains("0.040"), page.HistoryListItem(0));
    }

    private static void HistoryViewport()
    {
        using var host = CreateHost();
        var page = OpenMonitor(host);
        var list = AllControls(page).OfType<ListBox>().Single();
        _ = list.Handle;
        var session = Guid.NewGuid();
        for (int i = 0; i < MonitorPage.MaxPredictionHistory; i++) Send(host, session, i, $"m{i}");
        list.SelectedIndex = 8;
        list.TopIndex = 4;
        var selection = list.SelectedItem;
        var first = list.Items[4];
        Send(host, session, MonitorPage.MaxPredictionHistory, "added");
        Assert(Equals(selection, list.SelectedItem) && Equals(first, list.Items[list.TopIndex]),
            $"After append selected {list.SelectedIndex}, top {list.TopIndex}");
        ClickHostButton(host, "languageButton");
        Assert(list.SelectedIndex == 9 && list.TopIndex == 5, "Translation moved history");
        Send(host, Guid.NewGuid(), 0, "reset");
        Assert(list.SelectedIndex == -1 && list.TopIndex == 0, "Selection crossed sessions");
    }

    private static void Layout(int width, StudioTheme theme, StudioLanguage language)
    {
        using var host = CreateHost(new StudioSettings(theme, language));
        if (width < 400)
        {
            host.ClientSize = new Size(404, 640);
            if ((host.ClientSize.Width < 560) != (width == 348)) ClickHostButton(host, "navToggleButton");
        }
        else if (width >= 1200)
            host.ClientSize = new Size(width + 208, 960);
        var page = OpenMonitor(host);
        CreateOffscreen(host);
        Assert(page.Created && !host.Visible, "Expected offscreen control creation");
        ForceLayout(host);
        // Native handle creation can clamp a large top-level form to the
        // desktop tracking limit. Keep the requested page width on the narrow rail.
        if (width >= 1200 && page.Width < width)
        {
            Assert(host.ClientSize.Width - page.Width == 208, "Expected expanded rail");
            ClickHostButton(host, "navToggleButton");
            host.ClientSize = new Size(width + 56, host.ClientSize.Height);
            ForceLayout(host);
        }
        if (width is 196 or 348 or 1200)
            host.ClientSize = new Size(host.ClientSize.Width, host.ClientSize.Height + 480 - page.Height);
        ForceLayout(host);
        if (width < 400)
        {
            int railWidth = width == 348 ? 56 : 208;
            Assert(page.Width == host.ClientSize.Width - railWidth && page.Height == 480,
                $"Unexpected native monitor layout {page.Size} in {host.ClientSize}");
            if (page.Width != width)
            {
                Assert(host.Width == host.MinimumSize.Width && page.Width > width, "Unexpected width constraint");
                // Keep the real shell and all ancestors while exercising the exact narrow viewport.
                page.Dock = DockStyle.None;
                page.Size = new Size(width, 480);
                ForceLayout(host);
            }
        }
        Assert(page.Width == width && (width is 816 or 1440 || page.Height == 480), $"Achieved {page.Size}");
        var session = Guid.NewGuid();
        for (int i = 0; i < 8; i++) Send(host, session, i, $"m{i}");
        ForceLayout(host);
        var chart = page.Chart;
        Assert(width < 400 || !page.HorizontalScroll.Visible,
            $"Unexpected horizontal scroll at {width}, chart {chart.Size}, viewport {page.ClientSize}");
        page.AutoScrollPosition = new Point(100000, 100000);
        var end = page.AutoScrollPosition;
        Assert(width >= 400 || end.X < 0 && end.Y < 0, $"No scroll travel at {width}: {end}");
        Send(host, session, 8, "m8");
        Assert(page.AutoScrollPosition == end, "Refresh moved the page");
        using var bitmap = new Bitmap(chart.Width, chart.Height);
        chart.DrawToBitmap(bitmap, chart.ClientRectangle);
        var plot = Field<Rectangle>(chart, "plot");
        foreach (var button in AllControls(chart).OfType<Button>())
            Reach(button, button.ClientRectangle);
        Assert(!plot.IsEmpty, $"Empty plot at {chart.Size}");
        Reach(chart, plot);
        Reach(chart, chart.ClientRectangle);
        foreach (var control in AllControls(page.InfoPanel).Concat(AllControls(page.HeaderPanel)))
        {
            if (control is ReadoutRow row) Assert(row.ValueWidth > 40, "Collapsed readout");
            if (control is Label or ListBox) Reach(control, control.ClientRectangle);
        }
    }

    // Move each actual viewport to both extremes, then request the target. Check
    // the achieved position at every ancestor, including the shell and form.
    private static void Reach(Control target, Rectangle area)
    {
        Assert(area.Width > 0 && area.Height > 0, "Empty target");
        foreach (var corner in new[] { area.Location, new Point(area.Right - 1, area.Bottom - 1) })
        {
            var point = corner;
            for (Control child = target; child.Parent is Control parent; child = parent)
            {
                if (parent is ScrollableControl { AutoScroll: true } scroll)
                {
                    scroll.AutoScrollPosition = Point.Empty;
                    var desired = new Point(child.Left + point.X, child.Top + point.Y);
                    scroll.AutoScrollPosition = new Point(100000, 100000);
                    var max = scroll.AutoScrollPosition;
                    scroll.AutoScrollPosition = new Point(Math.Clamp(desired.X, 0, -max.X),
                        Math.Clamp(desired.Y, 0, -max.Y));
                }
                // Account for non-client borders (notably the list box and badge).
                point = parent.PointToClient(child.PointToScreen(point));
                Assert(parent.ClientRectangle.Contains(point),
                    $"{target.GetType().Name} {target.Text} at {point} clipped by {parent.GetType().Name} {parent.ClientSize}");
            }
        }
    }

    // Verifies the page consumes the host's real SnapshotReceived event end to end.
    private static void HostEventWiring()
    {
        using var host = CreateHost();
        using var page = CreatePage(host);
        page.ActivateAsync(CancellationToken.None).Wait();
        var session = Guid.NewGuid();

        RaiseHostSnapshot(host, Snapshot(StudioState.Running, Signals(
            Signal(session, 0, 0, [Link()]),
            Signal(session, 1, 40_000, [Link()]))));

        Assert(page.CurrentSessionId == session,
            "Page must observe snapshots raised through the host event.");
        Assert(page.SequenceText == "1",
            $"Page must render host-raised snapshots, got sequence '{page.SequenceText}'.");

        // After deactivation the feed continues without rendering.
        page.DeactivateAsync().Wait();
        RaiseHostSnapshot(host, Snapshot(StudioState.Running, Signals(
            Signal(session, 5, 200_000, [Link()]))));
        Assert(page.SequenceText == "1",
            $"Deactivated page must not render host events, got '{page.SequenceText}'.");
    }

    // ---- Reflection helpers ------------------------------------------------

    // Raises the host's real SnapshotReceived event through its private dispatcher,
    // exercising the same path a session update takes (OnSessionUpdated).
    private static void RaiseHostSnapshot(StudioWindow host, StudioSnapshot snapshot)
    {
        var method = typeof(StudioWindow).GetMethod("OnSessionUpdated",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("OnSessionUpdated not found on StudioWindow.");
        method.Invoke(host, [snapshot]);
    }

    private static int CountSnapshotSubscribers(StudioWindow host)
    {
        var field = typeof(StudioWindow).GetField("SnapshotReceived",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("SnapshotReceived field not found.");
        return (field.GetValue(host) as Delegate)?.GetInvocationList().Length ?? 0;
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        yield return root;
        foreach (Control child in root.Controls)
            foreach (var descendant in AllControls(child))
                yield return descendant;
    }

    private static void ForceLayout(Control root)
    {
        root.PerformLayout();
        foreach (Control child in root.Controls)
            ForceLayout(child);
    }
}
