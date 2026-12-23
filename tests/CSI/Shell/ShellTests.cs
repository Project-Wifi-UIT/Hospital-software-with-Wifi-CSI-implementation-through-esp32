using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using Csi.Research;
using Csi.Research.Studio;

namespace Csi.Research.ShellChecks;

// Focused regression coverage for the CSI 10 shell. Everything runs offscreen on the
// STA main thread with in-process synthetic backends only.
internal static class ShellTests
{
    private const int DarkBackground = unchecked((int)0xFF101827);
    private const int DarkSurface = unchecked((int)0xFF182439);
    private const int DarkWarning = unchecked((int)0xFFFFCA72);
    private const int DarkError = unchecked((int)0xFFFF8A80);
    private const int LightBackground = unchecked((int)0xFFF4F7FA);

    public static IReadOnlyList<(string Name, Action<string> Run)> All() =>
    [
        (nameof(Construction_DarkEnglishDefaults), Construction_DarkEnglishDefaults),
        (nameof(Construction_LightVietnamese), Construction_LightVietnamese),
        (nameof(Construction_InvalidArguments), Construction_InvalidArguments),
        (nameof(RegisterPage_AddsLocalizedNavigation), RegisterPage_AddsLocalizedNavigation),
        (nameof(RegisterPage_RejectsInvalidInput), RegisterPage_RejectsInvalidInput),
        (nameof(NavigateAsync_UnknownPageThrows), NavigateAsync_UnknownPageThrows),
        (nameof(NavigateAsync_LifecycleAndHosting), NavigateAsync_LifecycleAndHosting),
        (nameof(NavigateAsync_ActivationFailureRollsBack), NavigateAsync_ActivationFailureRollsBack),
        (nameof(NavigateAsync_UnwindsFailedTargetBeforeRollback), NavigateAsync_UnwindsFailedTargetBeforeRollback),
        (nameof(NavigateAsync_HonorsCancellation), NavigateAsync_HonorsCancellation),
        (nameof(NavigateAsync_RefusedDuringShutdown), NavigateAsync_RefusedDuringShutdown),
        (nameof(Session_SnapshotsRaiseEventOnUiThread), Session_SnapshotsRaiseEventOnUiThread),
        (nameof(Session_UnavailableWithoutBackend), Session_UnavailableWithoutBackend),
        (nameof(Session_FailedStartShowsErrorState), Session_FailedStartShowsErrorState),
        (nameof(DroppedFrames_SurfaceInStatusAndOverview), DroppedFrames_SurfaceInStatusAndOverview),
        (nameof(SequenceGaps_CountedExplicitly), SequenceGaps_CountedExplicitly),
        (nameof(TerminalState_ClearsSamplesKeepsDropped), TerminalState_ClearsSamplesKeepsDropped),
        (nameof(SettingsToggle_RecolorsAndRaisesChange), SettingsToggle_RecolorsAndRaisesChange),
        (nameof(Shell_NeverReferencesProfileStore), Shell_NeverReferencesProfileStore),
        (nameof(Shutdown_BoundedStopDeactivatesPage), Shutdown_BoundedStopDeactivatesPage),
        (nameof(Shutdown_StopStartsBeforePageTeardown), Shutdown_StopStartsBeforePageTeardown),
        (nameof(Shutdown_StalledBackendShowsCleanupIncomplete), Shutdown_StalledBackendShowsCleanupIncomplete),
        (nameof(Shutdown_SecondCloseAfterIncompleteCleanupExits), Shutdown_SecondCloseAfterIncompleteCleanupExits),
        (nameof(Shutdown_CancelsQueuedNavigationWhenGateHeld), Shutdown_CancelsQueuedNavigationWhenGateHeld),
        (nameof(FormClosing_CleanStopClosesWindow), FormClosing_CleanStopClosesWindow),
        (nameof(FormClosing_WithoutSessionClosesImmediately), FormClosing_WithoutSessionClosesImmediately),
        (nameof(Dispose_DisposesPagesAndStopsSession), Dispose_DisposesPagesAndStopsSession),
        (nameof(Dispose_DefersPageDisposalUntilNavigationUnwinds), Dispose_DefersPageDisposalUntilNavigationUnwinds),
        (nameof(Shutdown_BlockedDeactivationRaceDoesNotCommitNavigation), Shutdown_BlockedDeactivationRaceDoesNotCommitNavigation),
        (nameof(Shutdown_TerminalStateRendersOnDeactivatedHostedOverview), Shutdown_TerminalStateRendersOnDeactivatedHostedOverview),
        (nameof(OffscreenRender_ThemesAndSizes), OffscreenRender_ThemesAndSizes),
        (nameof(Overview_RowsSizeToViewport), Overview_RowsSizeToViewport),
        (nameof(Overview_ReappliesPaletteOnAttach), Overview_ReappliesPaletteOnAttach),
        (nameof(Overview_CachesWhileInactiveAndClearsAccessibleData), Overview_CachesWhileInactiveAndClearsAccessibleData),
        (nameof(StaleFreshness_PausesWhenDeactivated), StaleFreshness_PausesWhenDeactivated),
        (nameof(PhaseAndCultureFormatting), PhaseAndCultureFormatting),
        (nameof(NavRail_CollapseToggle), NavRail_CollapseToggle),
        (nameof(NavRail_ReusesCachedFonts), NavRail_ReusesCachedFonts),
        (nameof(ModeBadge_PersistentAcrossNavigationAndLanguage), ModeBadge_PersistentAcrossNavigationAndLanguage),
        // R3 regressions run last so the reviewed order of every prior test is unchanged.
        (nameof(NavigateAsync_BusyPageRetriedAfterTimeoutIsNotReactivated), NavigateAsync_BusyPageRetriedAfterTimeoutIsNotReactivated),
        (nameof(Shutdown_BusyPageDisposalDeferredUntilLifecycleCompletes), Shutdown_BusyPageDisposalDeferredUntilLifecycleCompletes),
        // R4 regressions run last so the reviewed order of every prior test is unchanged.
        (nameof(NavigateAsync_CompletedRetentionConsumedExactlyOnceBeforeReuse), NavigateAsync_CompletedRetentionConsumedExactlyOnceBeforeReuse),
        (nameof(NavigateAsync_PendingRestoreRefusesLeaveUntilResolved), NavigateAsync_PendingRestoreRefusesLeaveUntilResolved),
        (nameof(Shutdown_PendingRestoreReportsIncompleteNotCleanExit), Shutdown_PendingRestoreReportsIncompleteNotCleanExit),
        // R5 regressions run last so the reviewed order of every prior test is unchanged.
        (nameof(Shutdown_RetainedNonCurrentWorkPreventsCleanExit), Shutdown_RetainedNonCurrentWorkPreventsCleanExit),
        (nameof(Shutdown_LateRestoreDeactivationIsBoundedAndRetained), Shutdown_LateRestoreDeactivationIsBoundedAndRetained),
        (nameof(Shutdown_LateRestoreAfterDisposalDeactivatesBeforeDisposal), Shutdown_LateRestoreAfterDisposalDeactivatesBeforeDisposal),
        (nameof(Shutdown_CompletedRestoreAtExitRaceIsFinalized), Shutdown_CompletedRestoreAtExitRaceIsFinalized),
        (nameof(Shutdown_LateRestoreFailureDisposesWithoutDeactivation), Shutdown_LateRestoreFailureDisposesWithoutDeactivation),
        (nameof(Shutdown_LateDeactivationFailureIsNotRetried), Shutdown_LateDeactivationFailureIsNotRetried),
        ("RailClose_ActivationFault", _ => RailCloseDuringActivation(new InvalidOperationException())),
        ("RailClose_ActivationCancelled", _ => RailCloseDuringActivation(new OperationCanceledException())),
        ("RailClose_ActivationSucceeded", _ => RailCloseDuringActivation(null)),
        (nameof(Shutdown_OrdinaryLateActivationIsFinalizedBeforeDisposal), Shutdown_OrdinaryLateActivationIsFinalizedBeforeDisposal),
        (nameof(Shutdown_InFlightDeactivationFaultIsNotRetried), Shutdown_InFlightDeactivationFaultIsNotRetried),
        (nameof(Dispose_RollbackRestoreCompletedAfterExitIsFinalized), Dispose_RollbackRestoreCompletedAfterExitIsFinalized),
        (nameof(Shutdown_RollbackUnwindFaultIsNotRetried), Shutdown_RollbackUnwindFaultIsNotRetried),
    ];

    private static StudioWindow NewWindow(StudioFactory? factory = null, StudioSettings? settings = null) =>
        new(factory ?? new StudioFactory(), settings ?? new StudioSettings());

    private static (StudioWindow Window, ScriptedBackend Backend, List<StudioSnapshot> Received) RunningWindow()
    {
        var backend = new ScriptedBackend();
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
        return (window, backend, received);
    }

    // Builds the R4/R5 rollback state: alpha is current again, but its restore
    // activation is retained past the page bound after beta's synthetic failure.
    private static (StudioWindow Window, FakePage Alpha, FakePage Beta) PendingRestoreWindow()
    {
        var (window, _, _) = RunningWindow();
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta") { FailActivate = true };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        alpha.ActivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("beta", CancellationToken.None)),
            "scripted beta activation failure");
        Check.Equal("alpha", window.CurrentPageId, "rollback restored alpha");
        Check.Equal(2, alpha.ActivateCount, "alpha restore activation started");
        Check.Equal(1, alpha.DeactivateCount, "alpha deactivated before the failed swap");
        Check.Equal(1, window.RetainedLifecycleCount, "alpha restore retained past the bound");
        return (window, alpha, beta);
    }

    private static void CloseToCleanupIncomplete(StudioWindow window)
    {
        var first = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(first);
        Check.True(first.Cancel, "first close cancelled while stopping");
        Ui.PumpUntil(() => window.IsDisposed || window.StateLabel.Text == "Cleanup incomplete",
            10_000, "cleanup incomplete or a false clean exit");
        Check.True(!window.IsDisposed, "unresolved retained work must not exit cleanly");
        Check.Equal("Cleanup incomplete", window.StateLabel.Text, "incomplete cleanup is visible");
    }

    private static void ReleaseAndDispose(StudioWindow window, FakePage alpha)
    {
        alpha.ActivateBlock?.TrySetResult(true);
        alpha.DeactivateBlock?.TrySetResult(true);
        if (!window.IsDisposed) window.Dispose();
        Ui.PumpFor(300);
    }

    private static void Construction_DarkEnglishDefaults(string output)
    {
        using var window = NewWindow();
        Check.Equal(DarkBackground, window.BackColor.ToArgb(), "dark background");
        Check.Equal("CSI Research Studio", window.TitleLabel.Text, "title label");
        Check.Equal("CSI Research Studio", window.Text, "form text");
        Check.Equal("SYNTHETIC", window.ModeBadge.Text, "mode badge");
        Check.Equal("Theme: Dark", window.ThemeButton.Text, "theme button");
        Check.Equal("Language: English", window.LanguageButton.Text, "language button");
        Check.Equal("Collapse navigation", window.NavToggleButton.Text, "nav toggle");
        Check.Equal("Idle", window.StateLabel.Text, "initial state text");
        Check.Equal("Dropped: 0", window.DroppedLabel.Text, "initial dropped text");
        Check.Equal("overview", window.CurrentPageId, "current page");
        Check.Equal(1, window.RegisteredPageIds.Count, "registered page count");
        Check.Equal(1, window.Rail.PageCount, "rail page count");
        Check.Equal("Overview", window.Rail.ButtonText(0), "rail overview text");
        Check.True(window.ContentPanel.Controls.Contains(window.Overview.View), "overview hosted");
        Check.True(window.Session == null, "session must not start before handle creation");
        Check.Equal("Dark", window.Overview.ThemeText, "overview theme row");
        Check.Equal("English", window.Overview.LanguageText, "overview language row");
        Check.True(window.Overview.PagesText.Contains("overview"), "overview pages row");
    }

    private static void Construction_LightVietnamese(string output)
    {
        using var window = NewWindow(settings: new StudioSettings(StudioTheme.Light, StudioLanguage.Vietnamese));
        Check.Equal(LightBackground, window.BackColor.ToArgb(), "light background");
        Check.Equal(Color.FromArgb(15, 41, 66), window.Rail.BackColor, "hospital sidebar");
        Check.Equal(Color.FromArgb(30, 73, 118), window.Rail.PageButton(0).BackColor, "active overview");
        Check.Equal(Color.FromArgb(15, 82, 186), window.NavToggleButton.BackColor, "primary action");
        Check.Equal("Tổng quan", window.Rail.ButtonText(0), "rail overview VI");
        Check.Equal("Chờ", window.StateLabel.Text, "state VI");
        Check.Equal("Giao diện: Sáng", window.ThemeButton.Text, "theme button VI");
        Check.Equal("Ngôn ngữ: Tiếng Việt", window.LanguageButton.Text, "language button VI");
        Check.Equal("MÔ PHỎNG", window.ModeBadge.Text, "badge VI");
        Check.Equal("Đã rơi: 0", window.DroppedLabel.Text, "dropped VI");
        Check.Equal("Thu gọn điều hướng", window.NavToggleButton.Text, "nav toggle VI");
        Check.Equal("Sáng", window.Overview.ThemeText, "overview theme VI");
        Check.Equal("Tiếng Việt", window.Overview.LanguageText, "overview language VI");
    }

    private static void Construction_InvalidArguments(string output)
    {
        Check.Throws<ArgumentNullException>(() => new StudioWindow(null!, new StudioSettings()), "null factory");
        Check.Throws<ArgumentNullException>(() => new StudioWindow(new StudioFactory(), null!), "null settings");
        Check.Throws<ArgumentException>(
            () => new StudioWindow(new StudioFactory(), new StudioSettings((StudioTheme)99, StudioLanguage.English)),
            "undefined theme");
        Check.Throws<ArgumentException>(
            () => new StudioWindow(new StudioFactory(), new StudioSettings(StudioTheme.Dark, (StudioLanguage)99)),
            "undefined language");
    }

    private static void RegisterPage_AddsLocalizedNavigation(string output)
    {
        using var window = NewWindow();
        var page = new FakePage("monitor");
        window.RegisterPage(page, "Monitor", "Giám sát");
        Check.Equal(2, window.Rail.PageCount, "rail count after register");
        Check.Equal("Monitor", window.Rail.ButtonText(1), "EN name");
        Check.Equal("Monitor", window.Rail.ButtonAccessibleName(1), "EN accessible name");
        Check.True(window.Overview.PagesText.Contains("monitor"), "pages row updated");

        var changes = new List<StudioSettings>();
        window.SettingsChanged += changes.Add;
        Ui.Click(window.LanguageButton);
        Check.Equal(1, changes.Count, "settings changed raised");
        Check.Equal(StudioLanguage.Vietnamese, changes[0].Language, "new language value");
        Check.Equal(StudioLanguage.Vietnamese, window.Settings.Language, "window settings updated");
        Check.Equal("Giám sát", window.Rail.ButtonText(1), "VI name after toggle");
        Check.Equal("Tổng quan", window.Rail.ButtonText(0), "VI overview after toggle");
        Check.Equal("Giám sát", window.Rail.ButtonAccessibleName(1), "VI accessible name");

        Ui.Click(window.LanguageButton);
        Check.Equal("Monitor", window.Rail.ButtonText(1), "back to EN");
        Check.Equal(2, changes.Count, "second change raised");
    }

    private static void RegisterPage_RejectsInvalidInput(string output)
    {
        var window = NewWindow();
        window.RegisterPage(new FakePage("monitor"), "Monitor", "Giám sát");
        Check.Throws<InvalidOperationException>(
            () => window.RegisterPage(new FakePage("monitor"), "M", "G"), "duplicate id");
        Check.Throws<InvalidOperationException>(
            () => window.RegisterPage(new FakePage("overview"), "O", "T"), "duplicate built-in id");
        Check.Throws<ArgumentNullException>(() => window.RegisterPage(null!, "M", "G"), "null page");
        Check.Throws<ArgumentException>(() => window.RegisterPage(new FakePage("x"), "", "G"), "empty english");
        Check.Throws<ArgumentException>(() => window.RegisterPage(new FakePage("x"), "M", " "), "blank vietnamese");
        Check.Throws<ArgumentException>(() => window.RegisterPage(new FakePage(""), "M", "G"), "empty id");
        Check.Equal(2, window.Rail.PageCount, "rejected pages never reach the rail");
        window.Dispose();
        Check.Throws<ObjectDisposedException>(
            () => window.RegisterPage(new FakePage("y"), "Y", "Y"), "register after dispose");
    }

    private static void NavigateAsync_UnknownPageThrows(string output)
    {
        using var window = NewWindow();
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("missing", CancellationToken.None)),
            "unknown page id");
        Check.Equal("overview", window.CurrentPageId, "current page unchanged");
        Check.Equal(1, window.Rail.PageCount, "no fake page added");
        Check.Throws<ArgumentException>(
            () => Ui.RunSync(() => window.NavigateAsync("", CancellationToken.None)), "empty page id");
    }

    private static void NavigateAsync_LifecycleAndHosting(string output)
    {
        using var window = NewWindow();
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta");
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");

        // Full path: rail button click raises PageSelected and navigates.
        Ui.Click(window.Rail.PageButton(1));
        Ui.PumpUntil(() => window.CurrentPageId == "alpha", 5000, "rail click navigation");
        Check.Equal(1, alpha.ActivateCount, "alpha activated");
        Check.True(!window.Overview.IsActive, "overview deactivated");
        Check.True(alpha.View.Parent == window.ContentPanel, "alpha hosted");
        Check.True(window.Overview.View.Parent == null, "overview removed");
        Check.Equal("alpha", window.Rail.SelectedId, "rail selection follows navigation");

        Ui.RunSync(() => window.NavigateAsync("beta", CancellationToken.None));
        Check.Equal(1, alpha.DeactivateCount, "alpha deactivated");
        Check.Equal(1, beta.ActivateCount, "beta activated");
        Check.True(alpha.View.Parent == null, "alpha removed");
        Check.True(beta.View.Parent == window.ContentPanel, "beta hosted");

        Ui.RunSync(() => window.NavigateAsync("beta", CancellationToken.None));
        Check.Equal(1, beta.ActivateCount, "same page navigation is a no-op");

        Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
        Check.True(window.Overview.IsActive, "overview reactivated");
        Check.Equal(1, beta.DeactivateCount, "beta deactivated");
        Check.True(window.Overview.View.Parent == window.ContentPanel, "overview hosted again");
    }

    private static void NavigateAsync_ActivationFailureRollsBack(string output)
    {
        using var window = NewWindow();
        var bad = new FakePage("bad") { FailActivate = true };
        window.RegisterPage(bad, "Bad", "Xấu");
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("bad", CancellationToken.None)),
            "activation failure propagates");
        Check.Equal("overview", window.CurrentPageId, "rolled back to overview");
        Check.True(window.Overview.View.Parent == window.ContentPanel, "overview view restored");
        Check.True(bad.View.Parent == null, "failing view removed");
        Check.True(window.Overview.IsActive, "overview reactivated");
        Check.Equal(1, bad.ActivateCount, "failing activation attempted once");
        Check.Equal(1, bad.DeactivateCount, "partially activated target unwound");
    }

    private static void NavigateAsync_UnwindsFailedTargetBeforeRollback(string output)
    {
        using var window = NewWindow();
        var log = new List<string>();
        var alpha = new FakePage("alpha") { EventLog = log };
        var bad = new FakePage("bad") { EventLog = log, FailActivate = true };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(bad, "Bad", "Xấu");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        log.Clear();

        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("bad", CancellationToken.None)),
            "activation failure propagates");
        Check.Equal("alpha", window.CurrentPageId, "rolled back to alpha");
        Check.True(alpha.View.Parent == window.ContentPanel, "alpha view restored");
        Check.True(bad.View.Parent == null, "failing view removed");
        Check.Equal(1, bad.DeactivateCount, "partially activated target unwound before rollback");
        Check.Equal("alpha:deactivate,bad:activate,bad:deactivate,alpha:activate",
            string.Join(",", log), "unwind happens before the restore re-activation");
    }

    // R3 P1 regression: a bounded wait that times out must not drop ownership of the
    // still-running page callback. The retained deactivation blocks any reactivation of
    // the same page until it actually completes; the retry is refused within the bound
    // and never drives the busy page a second time.
    private static void NavigateAsync_BusyPageRetriedAfterTimeoutIsNotReactivated(string output)
    {
        var window = NewWindow();
        var bad = new FakePage("bad")
        {
            FailActivate = true,
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(bad, "Bad", "Xấu");

        // The activation fails and the unwind deactivation blocks past the page bound.
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("bad", CancellationToken.None)),
            "activation failure propagates");
        Check.Equal(1, bad.ActivateCount, "failing activation attempted once");
        Check.Equal(1, bad.DeactivateCount, "unwind deactivation started once");
        Check.Equal("overview", window.CurrentPageId, "rolled back to overview");
        Check.True(window.Overview.IsActive, "overview restored after the rollback");

        // The unwind deactivation is still running and retained. A retry must wait it
        // out within the bound and then refuse instead of driving the busy page again.
        bad.FailActivate = false;
        var retry = window.NavigateAsync("bad", CancellationToken.None);
        Ui.PumpUntil(() => retry.IsCompleted, 10_000, "busy retry refused within the bound");
        Check.Throws<InvalidOperationException>(() => retry.GetAwaiter().GetResult(),
            "retry refused while the page is busy");
        Check.Equal(1, bad.ActivateCount, "busy page never reactivated");
        Check.Equal(1, bad.DeactivateCount, "busy page never deactivated twice");
        Check.Equal("overview", window.CurrentPageId, "refused retry changed no navigation state");
        Check.True(bad.View.Parent == null, "busy page view never hosted");

        // Once the retained deactivation actually completes, the page is idle again and
        // the same retry navigates normally.
        bad.DeactivateBlock!.SetResult(true);
        Ui.PumpFor(300);
        Ui.RunSync(() => window.NavigateAsync("bad", CancellationToken.None));
        Check.Equal(2, bad.ActivateCount, "page activated once it became idle");
        Check.Equal("bad", window.CurrentPageId, "navigation succeeds after the retained call completed");

        window.Dispose();
        Check.Equal(1, bad.DisposeCount, "page disposed exactly once with the window");
    }

    private static void NavigateAsync_HonorsCancellation(string output)
    {
        using var window = NewWindow();
        var alpha = new FakePage("alpha");
        window.RegisterPage(alpha, "Alpha", "Anpha");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Check.Throws<OperationCanceledException>(
            () => Ui.RunSync(() => window.NavigateAsync("alpha", cts.Token)), "pre-cancelled token");
        Check.Equal("overview", window.CurrentPageId, "no navigation on cancellation");
        Check.Equal(0, alpha.ActivateCount, "page never activated");
    }

    private static void NavigateAsync_RefusedDuringShutdown(string output)
    {
        var backend = new ScriptedBackend { StallDispose = true };
        using var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var page = new FakePage("alpha");
        window.RegisterPage(page, "Alpha", "Anpha");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");

        var args = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(args);
        Check.True(args.Cancel, "close cancelled while the bounded stop runs");

        // While the close flight is in progress, navigation is refused outright.
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None)),
            "navigation refused during shutdown");
        Check.Equal("overview", window.CurrentPageId, "no navigation during shutdown");
        Ui.Click(window.Rail.PageButton(1));
        Ui.PumpFor(200);
        Check.Equal("overview", window.CurrentPageId, "rail click ignored during shutdown");
        Check.True(window.StateLabel.Text != "Navigation failed",
            "shutdown state not overwritten by a navigation failure: " + window.StateLabel.Text);

        Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete", 10_000, "cleanup incomplete state");
        backend.ReleaseDispose();
        Ui.PumpFor(300);
    }

    private static void Session_SnapshotsRaiseEventOnUiThread(string output)
    {
        var (window, backend, received) = RunningWindow();
        using (window)
        {
            var uiThread = Environment.CurrentManagedThreadId;
            var offThread = 0;
            window.SnapshotReceived += _ =>
            {
                if (Environment.CurrentManagedThreadId != uiThread) offThread++;
            };
            backend.PushFrame(0, 1_000_000);
            backend.PushFrame(1, 1_040_000);
            Ui.PumpUntil(() => received.Sum(s => s.Signals.Length) >= 2, 5000, "signal snapshots");
            Check.Equal(0, offThread, "all snapshot callbacks on the UI thread");

            var overview = window.Overview;
            Check.Equal("Running", window.StateLabel.Text, "status running");
            Check.Equal("Running", overview.StateText, "overview state");
            Check.Equal("1", overview.SequenceText, "last sequence");
            Check.Equal("1.040 s", overview.ElapsedText, "elapsed formatted en-US");
            Check.Equal("Live", overview.FreshnessText, "freshness live");
            Check.Equal("0", overview.DroppedText, "no drops yet");
            Check.Equal("SYNTHETIC", overview.ModeText, "mode row");
            Check.Equal("2", overview.LinksText, "link count of last frame");
            Check.True(overview.LinksDetailText.Contains("sim-a -> sim-b"), "link detail rendered");
            Check.Equal(StudioTone.Live, window.ModeBadge.Tone, "badge live tone");
            Check.True(window.Session != null, "session exposed");
            var last = received[^1];
            Check.True(last.Signals.Length >= 1, "snapshot carries signals");
            Check.Equal(backend.Session, last.Signals[0].Session, "snapshot session matches backend");
            // A pending UI post can drain the new frame before its producer
            // calls ScheduleUpdate. Reproduce that trailing scheduling attempt.
            int delivered = received.Count;
            typeof(StudioSession).GetMethod("ScheduleUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window.Session, null);
            Application.DoEvents();
            Check.Equal(delivered, received.Count, "a drained frame cannot publish a second, empty snapshot");
            backend.PushFrame(2, 1_080_000);
            Ui.PumpUntil(() => received.Sum(s => s.Signals.Length) >= 3, 5000, "next frame after late schedule");
            Check.Equal(2L, received[^1].Signals[^1].Sequence, "next delivery is not suppressed");
        }
    }

    private static void Session_UnavailableWithoutBackend(string output)
    {
        using var window = new StudioWindow(new StudioFactory(), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Unavailable), 5000, "unavailable snapshot");
        Check.Equal("Unavailable", window.StateLabel.Text, "status unavailable");
        Check.Equal(DarkError, window.StateLabel.ForeColor.ToArgb(), "unavailable error tone");
        Check.Equal(StudioTone.Warning, window.ModeBadge.Tone, "badge warning tone");
        Check.Equal("Unavailable", window.Overview.StateText, "overview state");
        Check.Equal("n/a", window.Overview.SequenceText, "samples cleared");
        Check.Equal("n/a", window.Overview.FreshnessText, "freshness n/a");
        Check.True(window.Overview.SamplesCleared, "samples cleared flag");
    }

    private static void Session_FailedStartShowsErrorState(string output)
    {
        var backend = new ScriptedBackend { FailStart = true };
        using var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Failed), 5000, "failed snapshot");
        Check.Equal("Session failed", window.StateLabel.Text, "status failed");
        Check.Equal(DarkError, window.StateLabel.ForeColor.ToArgb(), "failed error tone");
        Check.Equal(StudioTone.Error, window.ModeBadge.Tone, "badge error tone");
        Check.Equal("Session failed", window.Overview.StateText, "overview state");
        Check.True(window.Overview.SamplesCleared, "samples cleared on failure");
    }

    private static void DroppedFrames_SurfaceInStatusAndOverview(string output)
    {
        var (window, backend, received) = RunningWindow();
        using (window)
        {
            for (var i = 0; i < 300; i++)
                backend.PushFrame(i, 1_000_000L + i * 40_000);
            Ui.PumpUntil(() => received.Any(s => s.Dropped > 0), 10_000, "dropped snapshot");
            var dropped = received.Where(s => s.Dropped > 0).Max(s => s.Dropped);
            Check.True(dropped > 0, "drops counted by the session");
            Check.True(window.DroppedLabel.Text.StartsWith("Dropped: ", StringComparison.Ordinal),
                "dropped label format: " + window.DroppedLabel.Text);
            Check.Equal(DarkWarning, window.DroppedLabel.ForeColor.ToArgb(), "dropped warning color");
            Check.True(window.Overview.DroppedTotal > 0, "overview dropped total");
            Check.Equal(StudioTone.Warning, window.Overview.DroppedTone, "overview dropped tone");
            Check.True(window.Overview.DroppedText != "0", "overview dropped text updated");
        }
    }

    private static void SequenceGaps_CountedExplicitly(string output)
    {
        var (window, backend, _) = RunningWindow();
        using (window)
        {
            backend.PushFrame(0, 1_000_000);
            Ui.PumpUntil(() => window.Overview.SequenceText == "0", 5000, "sequence 0");
            backend.PushFrame(1, 2_000_000);
            Ui.PumpUntil(() => window.Overview.SequenceText == "1", 5000, "sequence 1");
            Check.Equal(0L, window.Overview.TotalGaps, "no gaps for consecutive sequences");
            backend.PushFrame(5, 6_000_000);
            Ui.PumpUntil(() => window.Overview.SequenceText == "5", 5000, "sequence 5");
            Check.Equal(3L, window.Overview.TotalGaps, "sequences 2,3,4 counted as gaps");
            Check.Equal("3", window.Overview.GapsText, "gaps text");
            Check.Equal(StudioTone.Warning, window.Overview.GapsTone, "gaps warning tone");
        }
    }

    private static void TerminalState_ClearsSamplesKeepsDropped(string output)
    {
        var (window, backend, received) = RunningWindow();
        using (window)
        {
            backend.PushFrame(0, 1_000_000);
            backend.PushFrame(1, 2_000_000);
            Ui.PumpUntil(() => window.Overview.SequenceText == "1", 5000, "samples shown");
            Check.True(!window.Overview.SamplesCleared, "samples present before terminal state");
            backend.Complete();
            Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Disconnected), 5000, "disconnected snapshot");
            Ui.PumpUntil(() => window.Overview.StateText == "Disconnected", 5000, "overview terminal update");
            Check.Equal("Disconnected", window.StateLabel.Text, "status disconnected");
            Check.Equal(DarkWarning, window.StateLabel.ForeColor.ToArgb(), "disconnected warning tone");
            Check.True(window.Overview.SamplesCleared, "samples cleared on terminal state");
            Check.Equal("n/a", window.Overview.SequenceText, "sequence cleared");
            Check.Equal("n/a", window.Overview.ElapsedText, "elapsed cleared");
            Check.Equal("", window.Overview.LinksDetailText, "link detail cleared");
            Check.Equal("n/a", window.Overview.FreshnessText, "freshness cleared");
            Check.True(window.Overview.DroppedText != "n/a", "dropped lifetime count still rendered");
        }
    }

    private static void SettingsToggle_RecolorsAndRaisesChange(string output)
    {
        using var window = NewWindow();
        var changes = new List<StudioSettings>();
        window.SettingsChanged += changes.Add;

        Ui.Click(window.ThemeButton);
        Check.Equal(1, changes.Count, "theme change raised");
        Check.Equal(StudioTheme.Light, changes[0].Theme, "toggled to light");
        Check.Equal(StudioTheme.Light, window.Settings.Theme, "settings updated");
        Check.Equal(LightBackground, window.BackColor.ToArgb(), "recolored light");
        Check.Equal("Theme: Light", window.ThemeButton.Text, "theme button text updated");
        Check.Equal("Light", window.Overview.ThemeText, "overview theme row updated");

        Ui.Click(window.LanguageButton);
        Check.Equal(2, changes.Count, "language change raised");
        Check.Equal(StudioLanguage.Vietnamese, changes[1].Language, "toggled to Vietnamese");
        Check.Equal("Tổng quan", window.Rail.ButtonText(0), "rail localized");
        Check.Equal("Chờ", window.StateLabel.Text, "state localized");
        Check.Equal("Giao diện: Sáng", window.ThemeButton.Text, "theme button localized");

        Ui.Click(window.ThemeButton);
        Check.Equal(DarkBackground, window.BackColor.ToArgb(), "back to dark");
    }

    // The shell must stay isolated from user profile stores: settings arrive through
    // the constructor and leave through SettingsChanged, so no shell type may hold or
    // call a StudioSettingsStore. Verified by reflection over fields and IL call sites
    // so the check itself never reads the real profile.
    private static readonly Type[] ShellTypes =
    [
        typeof(StudioWindow), typeof(OverviewPage), typeof(NavigationRail), typeof(ReadoutRow),
        typeof(BadgeLabel), typeof(StudioPalette), typeof(StudioStyler), typeof(StudioRoles),
        typeof(StudioText), typeof(StudioKeys),
    ];

    // A four-byte window across instructions can coincide with a store method token.
    // Inspect only real method operands, including constructors and method handles.
    private static readonly Dictionary<ushort, OperandType> Operands = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(op => unchecked((ushort)op.Value), op => op.OperandType);

    private static IEnumerable<int> MethodTokens(byte[] il)
    {
        for (int i = 0; i < il.Length;)
        {
            ushort code = il[i++];
            if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
            var operand = Operands[code];
            if (operand is OperandType.InlineMethod or OperandType.InlineTok)
                yield return BitConverter.ToInt32(il, i);
            i += operand switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                _ => 4,
            };
        }
    }

    private static void Shell_NeverReferencesProfileStore(string output)
    {
        var store = typeof(StudioSettingsStore);
        var storeTokens = new HashSet<int>();
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var m in store.GetMethods(all)) storeTokens.Add(m.MetadataToken);
        foreach (var c in store.GetConstructors(all)) storeTokens.Add(c.MetadataToken);

        var sample = BitConverter.GetBytes(storeTokens.First());
        Check.True(!MethodTokens([(byte)OpCodes.Ldc_I4.Value, .. sample]).Any(), "integer is not a method reference");
        Check.True(MethodTokens([(byte)OpCodes.Call.Value, .. sample]).Single() == storeTokens.First(),
            "store call must be detected");

        foreach (var type in ShellTypes.SelectMany(t =>
                     new[] { t }.Concat(t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))))
        {
            foreach (var field in type.GetFields(all))
                Check.True(field.FieldType != store,
                    $"{type.Name}.{field.Name} must not hold a StudioSettingsStore");
            var methods = type.GetMethods(all).Cast<MethodBase>()
                .Concat(type.GetConstructors(all));
            foreach (var method in methods)
            {
                var body = method.GetMethodBody();
                if (body is null) continue;
                var il = body.GetILAsByteArray()!;
                foreach (var token in MethodTokens(il))
                {
                    if (!storeTokens.Contains(token)) continue;
                    MethodBase? resolved = null;
                    try
                    {
                        resolved = type.Module.ResolveMethod(token, type.GetGenericArguments(),
                            method.IsGenericMethod ? method.GetGenericArguments() : null);
                    }
                    catch { /* Not a resolvable token; coincidental bytes. */ }
                    if (resolved is not null && resolved.DeclaringType == store)
                        throw new InvalidOperationException(
                            $"Check failed: {type.Name}.{method.Name} calls StudioSettingsStore.{resolved.Name}; " +
                            "the shell must never touch user profile stores.");
                }
            }
        }
    }

    private static void Shutdown_BoundedStopDeactivatesPage(string output)
    {
        var (window, _, _) = RunningWindow();
        using (window)
        {
            var page = new FakePage("alpha");
            window.RegisterPage(page, "Alpha", "Anpha");
            Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
            Check.Equal(1, page.ActivateCount, "page active before shutdown");

            var sw = Stopwatch.StartNew();
            var clean = Ui.RunSync(() => window.ShutdownCoreAsync());
            sw.Stop();
            Check.True(clean, "clean shutdown result");
            Check.True(sw.Elapsed < TimeSpan.FromSeconds(6), $"bounded shutdown took {sw.Elapsed}");
            Check.Equal(StudioState.Stopped, window.Session!.State, "session stopped");
            Check.Equal(1, page.DeactivateCount, "page deactivated during shutdown");
        }
    }

    private static void Shutdown_StopStartsBeforePageTeardown(string output)
    {
        var backend = new ScriptedBackend();
        using var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var page = new FakePage("alpha")
        {
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(page, "Alpha", "Anpha");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));

        // Fire the shutdown without awaiting: it reaches the blocked page teardown and yields.
        var shutdown = window.ShutdownCoreAsync();
        Check.Equal(1, page.DeactivateCount, "page teardown started");
        Check.True(!shutdown.IsCompleted, "shutdown waits on the blocked page teardown");
        // The backend stop was initiated before the page teardown could finish.
        Check.True(window.Session!.State is StudioState.Stopping or StudioState.Stopped or StudioState.CleanupIncomplete,
            "session stop initiated before page teardown completed, state: " + window.Session!.State);
        Ui.PumpUntil(() => backend.DisposeCount == 1, 1500,
            "backend dispose started while the page teardown is still blocked");
        Check.Equal(1, page.DeactivateCount, "page teardown still blocked");

        page.DeactivateBlock!.SetResult(true);
        var clean = Ui.RunSync(() => shutdown);
        Check.True(clean, "clean shutdown after the page gate is released");
    }

    private static void Shutdown_StalledBackendShowsCleanupIncomplete(string output)
    {
        var backend = new ScriptedBackend { StallDispose = true };
        using var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");

        var args = new FormClosingEventArgs(CloseReason.UserClosing, false);
        var sw = Stopwatch.StartNew();
        window.RaiseFormClosingForTest(args);
        Check.True(args.Cancel, "first close cancelled while stop is in flight");
        Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete", 10_000, "cleanup incomplete state");
        sw.Stop();
        Check.True(sw.Elapsed < TimeSpan.FromSeconds(8), $"incomplete cleanup surfaced within bound ({sw.Elapsed})");
        Check.True(!window.IsDisposed, "window stays open after incomplete cleanup");
        Check.Equal(StudioState.CleanupIncomplete, window.Session!.State, "session cleanup incomplete");
        backend.ReleaseDispose();
        Ui.PumpFor(300);
    }

    private static void Shutdown_SecondCloseAfterIncompleteCleanupExits(string output)
    {
        var backend = new ScriptedBackend { StallDispose = true };
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var page = new FakePage("alpha");
        window.RegisterPage(page, "Alpha", "Anpha");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");

        var first = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(first);
        Check.True(first.Cancel, "first close cancelled while stopping");
        Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete", 10_000, "cleanup incomplete state");
        Check.True(!window.IsDisposed, "window stays open after incomplete cleanup");

        // The backend finishes disposing late; the session already reported incomplete.
        backend.ReleaseDispose();
        Ui.PumpFor(300);

        // An explicit second close must exit instead of re-running the cached failed stop.
        var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(second);
        Check.True(!second.Cancel, "second close permitted after incomplete cleanup");
        window.Close();
        Ui.PumpUntil(() => window.IsDisposed, 5000, "window closed on explicit exit");
        Check.Equal(1, page.DisposeCount, "pages disposed on explicit exit");
        Check.True(window.Overview.IsDisposed, "overview disposed on explicit exit");
    }

    // R3 P1 regression: closing with a blocked active page keeps the explicit exit
    // bounded while deferring that page's disposal until its retained deactivation
    // actually completes; the view is never destroyed while the page callback runs.
    private static void Shutdown_BusyPageDisposalDeferredUntilLifecycleCompletes(string output)
    {
        var backend = new ScriptedBackend();
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var page = new FakePage("alpha")
        {
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(page, "Alpha", "Anpha");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        Check.Equal(1, page.ActivateCount, "page active before shutdown");

        // The bounded teardown times out on the blocked deactivation and reports incomplete.
        var first = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(first);
        Check.True(first.Cancel, "first close cancelled while stopping");
        Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete", 10_000, "cleanup incomplete state");
        Check.Equal(1, page.DeactivateCount, "deactivation started exactly once");
        Check.Equal(0, page.DisposeCount, "page not disposed while its deactivation is pending");
        Check.True(!page.View.IsDisposed, "view alive while the deactivation is pending");

        // The explicit second close exits within the bound without waiting for the page.
        var sw = Stopwatch.StartNew();
        var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(second);
        Check.True(!second.Cancel, "second close permitted after incomplete cleanup");
        window.Close();
        Ui.PumpUntil(() => window.IsDisposed, 5000, "window closed on explicit exit");
        sw.Stop();
        Check.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"explicit exit stayed bounded ({sw.Elapsed})");
        Check.Equal(0, page.DisposeCount, "busy page disposal deferred past the exit");
        Check.True(!page.View.IsDisposed, "view not destroyed while its deactivation is still pending");
        Check.True(window.Overview.IsDisposed, "idle pages still disposed on exit");

        // When the retained deactivation completes, the deferred disposal runs exactly once.
        page.DeactivateBlock!.SetResult(true);
        Ui.PumpUntil(() => page.DisposeCount == 1, 5000, "deferred disposal after the lifecycle completed");
        Check.True(page.View.IsDisposed, "view destroyed by the deferred page disposal");
        Ui.PumpFor(200);
        Check.Equal(1, page.DisposeCount, "page disposed exactly once");
    }

    private static void Shutdown_CancelsQueuedNavigationWhenGateHeld(string output)
    {
        var backend = new ScriptedBackend();
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var slow = new FakePage("slow")
        {
            ActivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var beta = new FakePage("beta");
        window.RegisterPage(slow, "Slow", "Chậm");
        window.RegisterPage(beta, "Beta", "Bêta");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");

        // Navigation A holds the gate inside a page activation that ignores cancellation.
        var navA = window.NavigateAsync("slow", CancellationToken.None);
        Ui.PumpFor(100);
        Check.True(!navA.IsCompleted, "navigation A holds the gate");
        // Navigation B queues behind the held gate.
        var navB = window.NavigateAsync("beta", CancellationToken.None);
        Ui.PumpFor(100);
        Check.True(!navB.IsCompleted, "navigation B queued behind the held gate");

        var args = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(args);
        Check.True(args.Cancel, "close cancelled while the bounded stop runs");

        // The queued waiter is cancelled by the shutdown signal instead of being stranded.
        Ui.PumpUntil(() => navB.IsCompleted, 5000, "queued navigation cancelled by shutdown");
        Check.Throws<OperationCanceledException>(() => navB.GetAwaiter().GetResult(),
            "queued navigation cancelled");

        // The gate holder ignores cancellation, so teardown bounds its wait and reports incomplete.
        Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete", 10_000,
            "bounded teardown reports incomplete");
        Check.True(!navA.IsCompleted, "gate holder still blocked (page ignores cancellation)");

        // Releasing the page lets navigation A unwind; it reports cancellation because
        // shutdown began while it was in flight, and the next explicit close exits.
        slow.ActivateBlock!.SetResult(true);
        Ui.PumpUntil(() => navA.IsCompleted, 5000, "navigation A completes after release");
        Check.Throws<OperationCanceledException>(() => navA.GetAwaiter().GetResult(),
            "in-flight navigation reports cancellation once shutdown began");
        Check.Equal("slow", window.CurrentPageId, "navigation A committed its swap before the unwind");

        var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(second);
        Check.True(!second.Cancel, "explicit exit after incomplete cleanup");
        window.Close();
        Ui.PumpUntil(() => window.IsDisposed, 5000, "window closed");
        Check.Equal(1, slow.DisposeCount, "slow page disposed on exit");
        Check.Equal(1, beta.DisposeCount, "beta page disposed on exit");
    }

    private static void FormClosing_CleanStopClosesWindow(string output)
    {
        var (window, _, received) = RunningWindow();
        var page = new FakePage("alpha");
        window.RegisterPage(page, "Alpha", "Anpha");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));

        var args = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(args);
        Check.True(args.Cancel, "first close cancelled while stopping");
        Ui.PumpUntil(() => window.IsDisposed, 10_000, "window closed after clean stop");
        Check.Equal(StudioState.Stopped, window.Session!.State, "session stopped");
        Check.Equal(1, page.DeactivateCount, "page deactivated during shutdown");
        Check.Equal(1, page.DisposeCount, "page disposed with the window");
        Check.True(window.Overview.IsDisposed, "overview disposed");
        Check.True(received.Count > 0, "snapshots were received before close");
    }

    private static void FormClosing_WithoutSessionClosesImmediately(string output)
    {
        using var window = NewWindow();
        var args = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(args);
        Check.True(!args.Cancel, "close proceeds when no session was started");
    }

    private static void Dispose_DisposesPagesAndStopsSession(string output)
    {
        var backend = new ScriptedBackend();
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var a = new FakePage("a");
        var b = new FakePage("b");
        window.RegisterPage(a, "A", "A");
        window.RegisterPage(b, "B", "B");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
        var countBefore = received.Count;

        window.Dispose();
        Check.Equal(1, a.DisposeCount, "page a disposed once");
        Check.Equal(1, b.DisposeCount, "page b disposed once");
        Check.True(window.Overview.IsDisposed, "overview disposed");
        Ui.PumpUntil(() => window.Session!.State == StudioState.Stopped, 5000, "session stopped after dispose");
        Ui.PumpFor(300);
        Check.Equal(countBefore, received.Count, "no snapshots raised after dispose");

        window.Dispose();
        Check.Equal(1, a.DisposeCount, "second dispose is a no-op");
    }

    // R2 P1 race: Dispose while a navigation is blocked inside the target activation.
    // The Form's recursive base disposal must not destroy the protected page view; the
    // view is detached first and stays alive until the page lifecycle disposes it, and
    // the in-flight navigation must report cancellation, never success.
    private static void Dispose_DefersPageDisposalUntilNavigationUnwinds(string output)
    {
        var backend = new ScriptedBackend();
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var slow = new FakePage("slow")
        {
            ActivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(slow, "Slow", "Chậm");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");

        var nav = window.NavigateAsync("slow", CancellationToken.None);
        Ui.PumpFor(100);
        Check.True(!nav.IsCompleted, "navigation in flight holds the gate");
        Check.True(slow.View.Parent == window.ContentPanel, "target view hosted while activating");

        window.Dispose();
        Check.Equal(0, slow.DisposeCount, "page disposal deferred while navigation holds the gate");
        Check.True(!window.Overview.IsDisposed, "overview disposal deferred too");
        Check.True(!slow.View.IsDisposed, "hosted view survives the recursive form disposal");
        Check.True(slow.View.Parent == null, "protected view detached before base disposal");
        Check.True(window.IsDisposed, "base form disposal ran");

        slow.ActivateBlock!.SetResult(true);
        Ui.PumpUntil(() => nav.IsCompleted, 5000, "in-flight navigation unwinds after dispose");
        Check.Throws<OperationCanceledException>(() => nav.GetAwaiter().GetResult(),
            "navigation reports cancellation, not success, after dispose");
        Ui.PumpUntil(() => slow.DisposeCount == 1, 5000, "deferred page disposal ran");
        Check.True(slow.View.IsDisposed, "view destroyed by page disposal, not by the form");
        Check.True(window.Overview.IsDisposed, "overview disposed after unwind");
        Ui.PumpUntil(() => window.Session!.State == StudioState.Stopped, 5000, "session stopped after dispose");
    }

    // R2 P1 race: closing while a navigation is blocked inside the previous page's
    // deactivation. Releasing the page must unwind the navigation without committing
    // the swap, without touching the target, and without deactivating the previous
    // page twice; the task outcome is cancellation and the views stay alive until the
    // page lifecycle disposes them.
    private static void Shutdown_BlockedDeactivationRaceDoesNotCommitNavigation(string output)
    {
        var backend = new ScriptedBackend();
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta");
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        Check.Equal(1, alpha.ActivateCount, "alpha active before the race");

        alpha.DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var nav = window.NavigateAsync("beta", CancellationToken.None);
        Ui.PumpFor(100);
        Check.True(!nav.IsCompleted, "navigation blocked inside the previous deactivation");
        Check.Equal(1, alpha.DeactivateCount, "previous deactivation started once");

        var args = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(args);
        Check.True(args.Cancel, "close cancelled while the bounded stop runs");
        Check.Equal(0, beta.ActivateCount, "target untouched while the race is in flight");
        Check.Equal(0, beta.DeactivateCount, "target never deactivated without activation");
        Check.True(beta.View.Parent == null, "target view never hosted");

        // Releasing the blocked deactivation must not commit the half navigation.
        alpha.DeactivateBlock!.SetResult(true);
        Ui.PumpUntil(() => nav.IsCompleted, 5000, "navigation unwinds after the race");
        Check.Throws<OperationCanceledException>(() => nav.GetAwaiter().GetResult(),
            "navigation reports cancellation, not success");
        Ui.PumpUntil(() => window.IsDisposed, 10_000, "clean stop closes the window");

        Check.Equal("alpha", window.CurrentPageId, "swap never committed");
        Check.Equal(1, alpha.ActivateCount, "previous activated exactly once");
        Check.Equal(1, alpha.DeactivateCount, "previous deactivated exactly once, not twice");
        Check.Equal(0, beta.ActivateCount, "target never activated");
        Check.Equal(0, beta.DeactivateCount, "target never deactivated");
        Check.Equal(1, alpha.DisposeCount, "alpha disposed once with the window");
        Check.Equal(1, beta.DisposeCount, "beta disposed once with the window");
        Check.True(alpha.View.IsDisposed, "alpha view destroyed by page disposal");
        Check.True(beta.View.IsDisposed, "beta view destroyed by page disposal");
        Check.True(window.Overview.IsDisposed, "overview disposed with the window");
    }

    // R2 P2 regression: the shutdown teardown deactivates the hosted overview, and the
    // terminal state that follows must still clear stale samples and render on that
    // deactivated-but-hosted page; otherwise the visible overview keeps showing the
    // previous state, the last sequence and stale accessible link text.
    private static void Shutdown_TerminalStateRendersOnDeactivatedHostedOverview(string output)
    {
        var backend = new ScriptedBackend { StallDispose = true };
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");

        backend.PushFrame(44, 44_000_000);
        Ui.PumpUntil(() => window.Overview.SequenceText == "44", 5000, "frame 44 rendered");
        var staleAccessibleChars = window.Overview.LinksDetailAccessibleName.Length;
        Check.True(staleAccessibleChars > 0, "accessible link text present before shutdown");
        Check.True(window.Overview.LinksDetailText.Contains("sim-a -> sim-b"), "link detail rendered");

        var args = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(args);
        Check.True(args.Cancel, "close cancelled while the bounded stop runs");
        Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete", 10_000, "cleanup incomplete chrome");

        // The teardown deactivated the overview but left it hosted and visible.
        Check.True(!window.Overview.IsActive, "overview deactivated by the shutdown teardown");
        Check.True(window.Overview.View.Parent == window.ContentPanel, "overview still hosted");
        Ui.PumpUntil(() => window.Overview.StateText == "Cleanup incomplete", 5000,
            "terminal state rendered on the deactivated hosted overview");
        Check.Equal("n/a", window.Overview.SequenceText, "stale sequence cleared");
        Check.Equal("n/a", window.Overview.ElapsedText, "stale elapsed cleared");
        Check.Equal("", window.Overview.LinksDetailText, "stale link detail cleared");
        Check.Equal("", window.Overview.LinksDetailAccessibleName,
            "stale accessible link characters cleared, was " + staleAccessibleChars + " chars");
        Check.True(window.Overview.SamplesCleared, "samples cleared flag set");
        Check.True(window.Overview.DroppedText != "n/a", "dropped lifetime count still rendered");

        backend.ReleaseDispose();
        var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(second);
        Check.True(!second.Cancel, "explicit exit after incomplete cleanup");
        window.Close();
        Ui.PumpUntil(() => window.IsDisposed, 5000, "window closed on explicit exit");
        Check.True(window.Overview.IsDisposed, "overview disposed on exit");
    }

    private static void OffscreenRender_ThemesAndSizes(string output)
    {
        foreach (var theme in new[] { StudioTheme.Dark, StudioTheme.Light })
        foreach (var size in new[] { new Size(480, 320), new Size(1280, 800) })
        {
            var backend = new ScriptedBackend();
            using var window = new StudioWindow(new StudioFactory(_ => backend),
                new StudioSettings(theme, StudioLanguage.English));
            window.ClientSize = size;
            var received = new List<StudioSnapshot>();
            window.SnapshotReceived += received.Add;
            Ui.CreateHandle(window);
            Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
            backend.PushFrame(0, 1_000_000);
            Ui.PumpUntil(() => received.Sum(s => s.Signals.Length) >= 1, 5000, "rendered frame");
            Ui.PumpFor(100);

            var palette = StudioPalette.For(theme);
            var tag = $"{theme} {size.Width}x{size.Height}";
            var root = window.RootLayout;
            var chrome = window.Size - window.ClientSize;
            var minimumClient = window.MinimumSize - chrome;
            Check.Equal(new Size(Math.Max(size.Width, minimumClient.Width), Math.Max(size.Height, minimumClient.Height)),
                window.ClientSize, $"only the DPI-scaled minimum may constrain the requested client {tag}");
            Check.Equal(window.ClientSize, root.Size, $"root fills the client area {tag}");

            // Form.DrawToBitmap includes the non-client window frame, so render the
            // root layout panel, which maps 1:1 to the client area.
            using var bmp = new Bitmap(root.Width, root.Height);
            root.DrawToBitmap(bmp, new Rectangle(Point.Empty, root.Size));
            var file = Path.Combine(output, $"render-{theme}-{size.Width}x{size.Height}.png");
            bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);

            var headerBounds = BoundsRelativeTo(window.HeaderPanel, root);
            var railBounds = BoundsRelativeTo(window.Rail, root);
            var contentBounds = BoundsRelativeTo(window.ContentPanel, root);
            var statusBounds = BoundsRelativeTo(window.StatusPanel, root);
            Check.True(headerBounds.Top == 0 && headerBounds.Width == root.Width, $"header spans the top {tag}");
            Check.True(statusBounds.Bottom == root.Height, $"status bar sits at the bottom {tag}");
            Check.True(railBounds.Left == 0 && railBounds.Top >= headerBounds.Bottom, $"rail docks left below header {tag}");
            Check.True(contentBounds.Left >= railBounds.Right - 1, $"content starts after the rail {tag}");
            Check.True(contentBounds.Right <= root.Width && contentBounds.Bottom <= statusBounds.Top + 1,
                $"content stays inside the main area {tag}");

            // Responsive rail: narrow widths auto-collapse unless the user toggled manually.
            Check.Equal(size.Width < 560, window.Rail.Collapsed, $"auto-collapse matches width {tag}");
            var buttonBounds = BoundsRelativeTo(window.Rail.PageButton(0), root);
            var rowBounds = BoundsRelativeTo(window.Overview.DiagnosticsFirstRow, root);
            Check.True(buttonBounds.Height >= 30 && buttonBounds.Width > 0
                && buttonBounds.Left >= railBounds.Left && buttonBounds.Right <= railBounds.Right + 1
                && buttonBounds.Top >= railBounds.Top && buttonBounds.Bottom <= railBounds.Bottom + 1,
                $"nav button laid out inside the rail {tag}: button={buttonBounds} rail={railBounds} row={rowBounds} content={contentBounds}");

            var headerRegion = new Rectangle(headerBounds.X + 2, headerBounds.Y + 2, 6, Math.Max(4, headerBounds.Height - 4));
            var railRegion = new Rectangle(railBounds.X + 1, railBounds.Y + railBounds.Height / 2, 4, 20);
            var contentRegion = new Rectangle(
                contentBounds.X + contentBounds.Width / 2 - 50,
                contentBounds.Y + 10,
                Math.Min(100, contentBounds.Width - 20),
                Math.Max(10, Math.Min(100, contentBounds.Height - 20)));
            Check.Equal(palette.Surface.ToArgb(), DominantColor(bmp, headerRegion),
                $"header surface dominant {tag}: {DescribeRegion(bmp, headerRegion)}; full: {DescribeRegion(bmp, new Rectangle(0, 0, root.Width, root.Height))}");
            Check.Equal(palette.Sidebar.ToArgb(), DominantColor(bmp, railRegion),
                $"rail surface dominant {tag}: {DescribeRegion(bmp, railRegion)}");
            Check.Equal(palette.Background.ToArgb(), DominantColor(bmp, contentRegion),
                $"content background dominant {tag}: {DescribeRegion(bmp, contentRegion)}");

            var colors = new HashSet<int>();
            for (var x = 0; x < root.Width; x += 7)
            for (var y = 0; y < root.Height; y += 7)
                colors.Add(bmp.GetPixel(x, y).ToArgb());
            Check.True(colors.Count >= 3, $"rendered output is not blank ({colors.Count} sampled colors) {tag}");

            Check.True(new FileInfo(file).Length > 0, $"evidence png written {tag}");

            // Smoke: the full form path (frame included) must also render without throwing.
            using var formBmp = new Bitmap(window.Width, window.Height);
            window.DrawToBitmap(formBmp, new Rectangle(Point.Empty, window.Size));
        }
    }

    private static void Overview_RowsSizeToViewport(string output)
    {
        foreach (var size in new[] { new Size(480, 320), new Size(1280, 800) })
        {
            var backend = new ScriptedBackend();
            using var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
            window.ClientSize = size;
            var received = new List<StudioSnapshot>();
            window.SnapshotReceived += received.Add;
            Ui.CreateHandle(window);
            Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
            Ui.PumpFor(100);
            var tag = $"{size.Width}x{size.Height} achieved {window.ClientSize.Width}x{window.ClientSize.Height}";
            var overview = window.Overview;
            var body = overview.BodyPanel;
            int Expected() => body.ClientSize.Width - body.Padding.Horizontal;

            Check.True(Expected() > 100, $"body viewport is realistic {tag}: {Expected()}");
            // Before any signal data the state row must already span the viewport.
            Check.True(Math.Abs(overview.FirstRow.Width - Expected()) <= 2,
                $"state row sized to viewport before data {tag}: row={overview.FirstRow.Width} expected={Expected()}");
            Check.True(overview.FirstRow.ValueWidth >= 40,
                $"state value column not collapsed before data {tag}: {overview.FirstRow.ValueWidth}");

            backend.PushFrame(0, 1_000_000);
            Ui.PumpUntil(() => overview.SequenceText == "0", 5000, "frame rendered");
            Ui.PumpFor(100);
            Check.True(Math.Abs(overview.FirstRow.Width - Expected()) <= 2,
                $"row still sized with data {tag}: row={overview.FirstRow.Width} expected={Expected()}");
            Check.True(overview.FirstRow.ValueWidth >= 40, $"value column usable with data {tag}");

            backend.Complete();
            Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Disconnected), 5000, "disconnected");
            Ui.PumpFor(100);
            Check.True(Math.Abs(overview.FirstRow.Width - Expected()) <= 2,
                $"row still sized after disconnect {tag}: row={overview.FirstRow.Width} expected={Expected()}");
            Check.True(overview.FirstRow.ValueWidth >= 40, $"value column usable after disconnect {tag}");
            Check.Equal("n/a", overview.SequenceText, $"samples cleared after disconnect {tag}");
        }
    }

    private static void Overview_ReappliesPaletteOnAttach(string output)
    {
        using var window = NewWindow(); // dark by default
        var page = new FakePage("alpha");
        window.RegisterPage(page, "Alpha", "Anpha");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        Check.True(window.Overview.View.Parent == null, "overview detached");

        Ui.Click(window.ThemeButton); // light while the overview is detached
        Check.Equal(StudioTheme.Light, window.Settings.Theme, "theme toggled while detached");
        Check.Equal(LightBackground, window.BackColor.ToArgb(), "window recolored light");

        Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
        Check.True(window.Overview.View.Parent == window.ContentPanel, "overview reattached");
        var light = StudioPalette.Light;
        Check.Equal(light.Background.ToArgb(), window.Overview.BackColor.ToArgb(),
            "overview background reapplied on attach");
        Check.Equal(light.Background.ToArgb(), window.Overview.BodyPanel.BackColor.ToArgb(),
            "overview body reapplied on attach");
        Check.Equal(light.Text.ToArgb(), window.Overview.HeadingForeColor.ToArgb(),
            "overview heading reapplied on attach");
        Check.Equal(light.Surface.ToArgb(), window.Overview.FirstRow.BackColor.ToArgb(),
            "overview rows reapplied on attach");
    }

    private static void Overview_CachesWhileInactiveAndClearsAccessibleData(string output)
    {
        var (window, backend, received) = RunningWindow();
        using (window)
        {
            backend.PushFrame(0, 1_000_000);
            Ui.PumpUntil(() => window.Overview.SequenceText == "0", 5000, "first frame");
            Check.True(window.Overview.LinksDetailAccessibleName.Contains("sim-a -> sim-b"),
                "link accessible name populated while active: " + window.Overview.LinksDetailAccessibleName);

            var page = new FakePage("alpha");
            window.RegisterPage(page, "Alpha", "Anpha");
            Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
            Check.True(!window.Overview.IsActive, "overview deactivated");

            // Frames arriving while detached are cached, not rendered into hidden controls.
            backend.PushFrame(1, 2_000_000);
            backend.PushFrame(5, 6_000_000);
            Ui.PumpUntil(() => received.Sum(s => s.Signals.Length) >= 3, 5000, "frames while away");
            Ui.PumpFor(200);
            Check.Equal("0", window.Overview.SequenceText, "hidden sample rows not rendered while inactive");
            Check.Equal(3L, window.Overview.TotalGaps, "gaps still counted while inactive");

            // Returning re-renders the cached latest sample.
            Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
            Check.Equal("5", window.Overview.SequenceText, "cached latest sample rendered on return");

            // Disconnect clears the sample rows and their accessible data.
            backend.Complete();
            Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Disconnected), 5000, "disconnected");
            Ui.PumpUntil(() => window.Overview.StateText == "Disconnected", 5000, "overview terminal update");
            Check.Equal("", window.Overview.LinksDetailText, "link detail cleared");
            Check.Equal("", window.Overview.LinksDetailAccessibleName, "stale link accessible name cleared");
            Check.Equal("n/a", window.Overview.SequenceText, "sequence cleared");
        }
    }

    private static void StaleFreshness_PausesWhenDeactivated(string output)
    {
        var (window, backend, received) = RunningWindow();
        using (window)
        {
            backend.PushFrame(0, 1_000_000);
            Ui.PumpUntil(() => window.Overview.SequenceText == "0", 5000, "first frame");
            Check.Equal("Live", window.Overview.FreshnessText, "fresh right after a frame");

            Ui.PumpFor(2600);
            Check.Equal("Stale", window.Overview.FreshnessText, "stale after a 2s pause");
            Check.Equal(StudioTone.Warning, window.Overview.FreshnessTone, "stale warning tone");

            var page = new FakePage("alpha");
            window.RegisterPage(page, "Alpha", "Anpha");
            Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
            Check.True(!window.Overview.IsActive, "overview deactivated");
            backend.PushFrame(1, 2_000_000);
            backend.PushFrame(2, 3_000_000);
            Ui.PumpUntil(() => received.Sum(s => s.Signals.Length) >= 3, 5000, "frames while away");
            var frozen = window.Overview.FreshnessText;
            Ui.PumpFor(2600);
            Check.Equal(frozen, window.Overview.FreshnessText, "freshness rendering paused while deactivated");

            Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
            Check.True(window.Overview.IsActive, "overview reactivated");
            backend.PushFrame(3, 4_000_000);
            Ui.PumpUntil(() => window.Overview.SequenceText == "3", 5000, "frame after return");
            Check.Equal("Live", window.Overview.FreshnessText, "live again after a fresh frame");
        }
    }

    private static void PhaseAndCultureFormatting(string output)
    {
        var (window, backend, _) = RunningWindow();
        using (window)
        {
            backend.Push(new SignalFrame(backend.Session, 0, 1_500_000,
                [new LinkSample("sim-a", "sim-b", 0.5, null, -55, 0.02, 1)],
                null, "synthetic", null));
            Ui.PumpUntil(() => window.Overview.SequenceText == "0", 5000, "frame 0");
            var detail = window.Overview.LinksDetailText;
            Check.True(detail.Contains("phase n/a"), "null phase shown as n/a: " + detail);
            Check.True(detail.Contains("amp 0.5"), "amplitude shown: " + detail);
            Check.True(detail.Contains("-55 dBm"), "rssi shown: " + detail);
            Check.Equal("n/a", window.Overview.ThresholdText, "null threshold");
            Check.Equal("n/a", window.Overview.ModelText, "null model");
            Check.Equal("1.500 s", window.Overview.ElapsedText, "en-US elapsed");

            backend.Push(new SignalFrame(backend.Session, 1, 2_500_000,
                [new LinkSample("sim-a", "sim-b", 0.5, 0.25, -55, 0.02, 1)],
                0.7, "synthetic", "v2"));
            Ui.PumpUntil(() => window.Overview.SequenceText == "1", 5000, "frame 1");
            Check.True(window.Overview.LinksDetailText.Contains("phase 0.25 rad"),
                "valid phase shown: " + window.Overview.LinksDetailText);
            Check.Equal("0.7", window.Overview.ThresholdText, "threshold shown");
            Check.Equal("v2", window.Overview.ModelText, "model shown");

            Ui.Click(window.LanguageButton);
            Check.Equal("2,500 s", window.Overview.ElapsedText, "existing values re-rendered with vi-VN culture");

            backend.Push(new SignalFrame(backend.Session, 2, 3_500_000,
                [new LinkSample("sim-a", "sim-b", 0.5, 0.25, -55, 0.02, 1)],
                null, "synthetic", null));
            Ui.PumpUntil(() => window.Overview.SequenceText == "2", 5000, "frame 2");
            Check.Equal("3,500 s", window.Overview.ElapsedText, "vi-VN elapsed uses comma decimal");
            Check.True(window.Overview.LinksDetailText.Contains("pha 0,25 rad"),
                "vi phase label and culture: " + window.Overview.LinksDetailText);
            Check.True(window.Overview.LinksDetailText.Contains("biên độ 0,5"),
                "vi amplitude label and culture: " + window.Overview.LinksDetailText);
        }
    }

    private static void NavRail_CollapseToggle(string output)
    {
        using var window = NewWindow();
        Check.Equal(NavigationRail.ExpandedWidth, window.Rail.Width, "expanded width");
        Ui.Click(window.NavToggleButton);
        Check.True(window.Rail.Collapsed, "rail collapsed");
        Check.Equal(NavigationRail.CollapsedWidth, window.Rail.Width, "collapsed width");
        Check.Equal("OV", window.Rail.ButtonText(0), "ASCII short code when collapsed");
        Check.Equal("Overview", window.Rail.ButtonAccessibleName(0), "accessible name kept");
        Check.Equal("Expand navigation", window.NavToggleButton.Text, "toggle text when collapsed");

        // With the vertical scrollbar at 120 DPI the rail has just 35 pixels.
        // Equal first letters must still produce distinct rendered labels.
        using var compact = new NavigationRail();
        compact.AddPage("monitor", "Monitor", "Theo dõi");
        compact.AddPage("map", "Map", "Sơ đồ");
        compact.SetCollapsed(true);
        using var mo = new Bitmap(35, 34);
        using var ma = new Bitmap(35, 34);
        for (int index = 0; index < 2; index++)
        {
            var button = compact.PageButton(index);
            button.Width = 35;
            button.DrawToBitmap(index == 0 ? mo : ma, button.ClientRectangle);
        }
        Check.True(Enumerable.Range(18, 14).Any(x => Enumerable.Range(6, 22).Any(y =>
            mo.GetPixel(x, y) != ma.GetPixel(x, y))), "second letter of MO and MA must be visible");

        Ui.Click(window.LanguageButton);
        Check.Equal("OV", window.Rail.ButtonText(0), "short code stable across languages");
        Check.Equal("Tổng quan", window.Rail.ButtonAccessibleName(0), "VI accessible name");
        Check.Equal("Mở rộng điều hướng", window.NavToggleButton.Text, "VI toggle text");

        Ui.Click(window.NavToggleButton);
        Check.Equal(NavigationRail.ExpandedWidth, window.Rail.Width, "re-expanded width");
        Check.Equal("Tổng quan", window.Rail.ButtonText(0), "full VI name when expanded");
    }

    private static void NavRail_ReusesCachedFonts(string output)
    {
        var window = NewWindow();
        var rail = window.Rail;
        var page = new FakePage("alpha");
        window.RegisterPage(page, "Alpha", "Anpha");

        var regular = rail.PageButton(1).Font;
        Check.True(ReferenceEquals(regular, rail.RegularFont), "regular face is the cached instance");
        rail.SetSelected("alpha");
        var bold = rail.PageButton(1).Font;
        Check.True(!ReferenceEquals(regular, bold), "selected entry uses the bold face");
        Check.True(ReferenceEquals(bold, rail.BoldFont), "bold face is the cached instance");
        Check.True(ReferenceEquals(regular, rail.PageButton(0).Font), "overview entry keeps the regular face");
        rail.SetSelected("overview");
        Check.True(ReferenceEquals(regular, rail.PageButton(1).Font),
            "unselected entry returns to the cached regular face");
        Check.True(ReferenceEquals(bold, rail.PageButton(0).Font), "selected overview entry uses the bold face");

        // Repeated restyling must reuse the two cached faces instead of allocating new
        // Font objects; every per-call allocation is a GDI handle that is never released.
        for (var i = 0; i < 300; i++)
        {
            rail.SetSelected(i % 2 == 0 ? "alpha" : "overview");
            rail.ApplyPalette(i % 2 == 0 ? StudioPalette.Dark : StudioPalette.Light);
            rail.SetLanguage(i % 2 == 0 ? StudioLanguage.English : StudioLanguage.Vietnamese);
        }
        rail.SetSelected("alpha");
        Check.True(ReferenceEquals(bold, rail.PageButton(1).Font), "bold face still cached after restyling");
        Check.True(ReferenceEquals(regular, rail.PageButton(0).Font), "regular face still cached after restyling");

        // The cached faces are disposed with the rail.
        window.Dispose();
        Check.Throws<ArgumentException>(() => { _ = rail.RegularFont.ToHfont(); },
            "regular face disposed with the rail");
        Check.Throws<ArgumentException>(() => { _ = rail.BoldFont.ToHfont(); },
            "bold face disposed with the rail");
    }

    private static void ModeBadge_PersistentAcrossNavigationAndLanguage(string output)
    {
        using var window = NewWindow();
        var page = new FakePage("alpha");
        window.RegisterPage(page, "Alpha", "Anpha");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        Check.Equal("SYNTHETIC", window.ModeBadge.Text, "badge persists across navigation");
        Check.True(window.ModeBadge.Parent != null, "badge still hosted in the header");
        Ui.Click(window.LanguageButton);
        Check.Equal("MÔ PHỎNG", window.ModeBadge.Text, "badge localized");
        Check.Equal("alpha", window.CurrentPageId, "still on the navigated page");
    }

    // R4 P1 regression: a retained callback that finished while its completion post was
    // still queued must be consumed exactly once, on the UI thread, before the page is
    // driven again. Retrying immediately after the completion - without pumping the
    // posted callback first - must not let the stale post flip the new activation's
    // bookkeeping and skip the paired deactivation on leave.
    private static void NavigateAsync_CompletedRetentionConsumedExactlyOnceBeforeReuse(string output)
    {
        var window = NewWindow();
        var bad = new FakePage("bad")
        {
            FailActivate = true,
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(bad, "Bad", "Xấu");

        // The activation fails and the unwind deactivation blocks past the page bound.
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("bad", CancellationToken.None)),
            "activation failure propagates");
        Check.Equal(1, bad.ActivateCount, "failing activation attempted once");
        Check.Equal(1, bad.DeactivateCount, "unwind deactivation started once");
        Check.Equal("overview", window.CurrentPageId, "rolled back to overview");
        Check.Equal(1, window.RetainedLifecycleCount, "unwind deactivation retained past the bound");

        // Complete the retained deactivation and retry immediately, without pumping the
        // posted completion: the retry itself must consume the finished entry.
        bad.FailActivate = false;
        bad.DeactivateBlock!.SetResult(true);
        Ui.RunSync(() => window.NavigateAsync("bad", CancellationToken.None));
        Check.Equal("bad", window.CurrentPageId, "retry succeeded without the test pump");
        Check.Equal(2, bad.ActivateCount, "retry activated the page once");

        // Flush the posted completion; against the consumed entry it must be a no-op and
        // must not mark the freshly activated page inactive.
        Ui.PumpUntil(() => window.RetainedLifecycleCount == 0, 5000, "retained entry consumed");
        Ui.PumpFor(300);
        Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
        Check.Equal("overview", window.CurrentPageId, "leave succeeded");
        Check.Equal(2, bad.DeactivateCount, "leaving deactivated the retried page exactly once");
        Check.Equal(2, bad.ActivateCount, "no extra activation from the stale post");

        // Further round trips keep the activation/deactivation pairing exact.
        Ui.RunSync(() => window.NavigateAsync("bad", CancellationToken.None));
        Check.Equal(3, bad.ActivateCount, "third activation");
        Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
        Check.Equal(3, bad.DeactivateCount, "third deactivation pairs with it");

        window.Dispose();
        Check.Equal(1, bad.DisposeCount, "page disposed exactly once with the window");
    }

    // R4 P1 regression: a rollback whose restore reactivation outlives the page bound
    // leaves the current page with retained pending work. Leaving must resolve that work
    // before testing the activation state: refuse while it is still running, and pair
    // the late successful restore with exactly one deactivation once it completes.
    private static void NavigateAsync_PendingRestoreRefusesLeaveUntilResolved(string output)
    {
        var window = NewWindow();
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta") { FailActivate = true };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        Check.Equal(1, alpha.ActivateCount, "alpha active before the race");

        // The beta activation fails; the rollback restore of alpha blocks past the bound.
        alpha.ActivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("beta", CancellationToken.None)),
            "activation failure propagates");
        Check.Equal("alpha", window.CurrentPageId, "rolled back to alpha");
        Check.Equal(2, alpha.ActivateCount, "restore reactivation started once");
        Check.Equal(1, alpha.DeactivateCount, "alpha deactivated once during the rollback");
        Check.Equal(1, window.RetainedLifecycleCount, "restore retained past the bound");

        // Leaving while the restore is still running must be refused before any state
        // change, not allowed to strand the pending reactivation.
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None)),
            "leave refused while the restore is pending");
        Check.Equal("alpha", window.CurrentPageId, "refused leave changed no navigation state");
        Check.Equal(2, alpha.ActivateCount, "busy page never driven again");
        Check.Equal(1, alpha.DeactivateCount, "no deactivation while the restore is pending");
        Check.True(alpha.View.Parent == window.ContentPanel, "alpha stays hosted");
        Check.True(!window.Overview.IsActive, "overview never activated by the refused leave");

        // Once the retained restore completes, the leave resolves it, applies its outcome
        // and pairs the successful restore with exactly one deactivation.
        alpha.ActivateBlock!.SetResult(true);
        Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
        Check.Equal("overview", window.CurrentPageId, "leave succeeded after the restore completed");
        Check.Equal(2, alpha.DeactivateCount, "late successful restore paired with one deactivation");
        Check.Equal(2, alpha.ActivateCount, "no extra activation");
        Check.True(window.Overview.IsActive, "overview active after the leave");
        Check.Equal(0, window.RetainedLifecycleCount, "retained entry consumed");

        // The stale posted completion must not corrupt the bookkeeping afterwards.
        Ui.PumpFor(300);
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
        Check.Equal(3, alpha.ActivateCount, "return activates once more");
        Ui.RunSync(() => window.NavigateAsync("overview", CancellationToken.None));
        Check.Equal(3, alpha.DeactivateCount, "pairing stays exact after the stale post");

        window.Dispose();
        Check.Equal(1, alpha.DisposeCount, "alpha disposed exactly once");
        Check.Equal(1, beta.DisposeCount, "beta disposed exactly once");
    }

    // R4 P1 regression: closing while a rollback restore of the current page is still
    // pending must not report a clean exit. The bounded shutdown resolves the pending
    // current-page work first and reports incomplete when it outlives the bound; the
    // explicit exit stays bounded and the deferred disposal still runs exactly once.
    private static void Shutdown_PendingRestoreReportsIncompleteNotCleanExit(string output)
    {
        var backend = new ScriptedBackend();
        var window = new StudioWindow(new StudioFactory(_ => backend), new StudioSettings());
        var received = new List<StudioSnapshot>();
        window.SnapshotReceived += received.Add;
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta") { FailActivate = true };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");
        Ui.CreateHandle(window);
        Ui.PumpUntil(() => received.Any(s => s.State == StudioState.Running), 5000, "running snapshot");
        Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));

        // Failed beta activation; the rollback restore of alpha blocks past the bound.
        alpha.ActivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Check.Throws<InvalidOperationException>(
            () => Ui.RunSync(() => window.NavigateAsync("beta", CancellationToken.None)),
            "activation failure propagates");
        Check.Equal("alpha", window.CurrentPageId, "rolled back to alpha");
        Check.Equal(1, window.RetainedLifecycleCount, "restore retained past the bound");

        // The first close must report incomplete cleanup, not a clean exit, while the
        // restore is still pending.
        var first = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(first);
        Check.True(first.Cancel, "first close cancelled while stopping");
        Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete", 10_000, "cleanup incomplete state");
        Check.True(!window.IsDisposed, "window stays open after incomplete cleanup");
        Check.Equal(1, alpha.DeactivateCount, "shutdown did not deactivate behind the pending restore");
        Check.Equal(0, alpha.DisposeCount, "page not disposed while its restore is pending");
        Check.True(!alpha.View.IsDisposed, "view alive while the restore is pending");

        // The retained restore completes late; its outcome is applied exactly once.
        alpha.ActivateBlock!.SetResult(true);
        Ui.PumpUntil(() => window.RetainedLifecycleCount == 0, 5000, "retained restore consumed");
        Ui.PumpFor(300);
        Check.Equal(2, alpha.ActivateCount, "late restore activated exactly once");
        Check.Equal(2, alpha.DeactivateCount, "late successful restore paired with one shutdown deactivation");

        // The explicit second close exits bounded; the deferred disposal runs exactly once.
        var sw = Stopwatch.StartNew();
        var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
        window.RaiseFormClosingForTest(second);
        Check.True(!second.Cancel, "second close permitted after incomplete cleanup");
        window.Close();
        Ui.PumpUntil(() => window.IsDisposed, 5000, "window closed on explicit exit");
        sw.Stop();
        Check.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"explicit exit stayed bounded ({sw.Elapsed})");
        Ui.PumpUntil(() => alpha.DisposeCount == 1, 5000, "deferred disposal after the restore completed");
        Check.True(alpha.View.IsDisposed, "view destroyed by the deferred page disposal");
        Check.Equal(1, beta.DisposeCount, "beta disposed exactly once");
        Ui.PumpFor(200);
        Check.Equal(1, alpha.DisposeCount, "alpha disposed exactly once");
        Check.Equal(2, alpha.ActivateCount, "exit did not reactivate the restored page");
        Check.Equal(2, alpha.DeactivateCount, "exit did not duplicate the late deactivation");
    }

    // R5 P1 regression: shutdown must account for retained work on every registered
    // page, not only the current page. A failed target's unwind can still be running
    // while overview is current; that unresolved work must prevent a clean exit and
    // keep the target view alive until its callback completes.
    private static void Shutdown_RetainedNonCurrentWorkPreventsCleanExit(string output)
    {
        var (window, _, _) = RunningWindow();
        var alpha = new FakePage("alpha")
        {
            FailActivate = true,
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        try
        {
            Check.Throws<InvalidOperationException>(
                () => Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None)),
                "scripted alpha activation failure");
            Check.Equal("overview", window.CurrentPageId, "overview current after rollback");
            Check.Equal(1, window.RetainedLifecycleCount, "non-current unwind retained");

            CloseToCleanupIncomplete(window);
            Check.Equal(1, window.RetainedLifecycleCount, "unwind still owned at close");
            Check.Equal(0, alpha.DisposeCount, "non-current busy page not disposed");
            Check.True(!alpha.View.IsDisposed, "non-current busy view remains alive");

            alpha.DeactivateBlock!.SetResult(true);
            Ui.PumpUntil(() => window.RetainedLifecycleCount == 0, 5000, "late unwind consumed");
            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit after the retained unwind completed");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "window closed on explicit exit");
            Check.Equal(1, alpha.DeactivateCount, "late unwind not duplicated by exit");
            Check.Equal(1, alpha.DisposeCount, "non-current page disposed exactly once");
            Check.True(alpha.View.IsDisposed, "view disposed after its callback completed");
        }
        finally
        {
            ReleaseAndDispose(window, alpha);
        }
    }

    // A successful late restore during shutdown owns exactly one bounded deactivation.
    // If that deactivation also times out, explicit exit stays bounded and the page/view
    // remain alive after form disposal until the retained deactivation actually finishes.
    private static void Shutdown_LateRestoreDeactivationIsBoundedAndRetained(string output)
    {
        var (window, alpha, beta) = PendingRestoreWindow();
        try
        {
            CloseToCleanupIncomplete(window);
            alpha.DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            alpha.ActivateBlock!.SetResult(true);
            Ui.PumpUntil(() => alpha.DeactivateCount == 2, 5000,
                "late successful restore deactivated exactly once");
            Check.Equal(2, alpha.ActivateCount, "late restore activated exactly once");
            Check.Equal(0, alpha.DisposeCount, "page alive while final deactivation is blocked");
            Check.True(!alpha.View.IsDisposed, "view alive while final deactivation is blocked");

            var sw = Stopwatch.StartNew();
            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "second close permitted after incomplete cleanup");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed during final deactivation");
            sw.Stop();
            Check.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"explicit exit stayed bounded ({sw.Elapsed})");
            Check.Equal(0, alpha.DisposeCount, "form disposal did not destroy the busy page");
            Check.True(!alpha.View.IsDisposed, "form disposal did not destroy the busy view");
            Check.Equal(2, alpha.DeactivateCount, "exit did not duplicate final deactivation");

            Ui.PumpUntil(() => window.RetainedLifecycleCount == 1, 5000,
                "timed-out final deactivation retained through disposal");
            Check.Equal(0, alpha.DisposeCount, "retained final deactivation still defers disposal");
            Check.True(!alpha.View.IsDisposed, "retained final deactivation still defers view disposal");

            alpha.DeactivateBlock!.SetResult(true);
            Ui.PumpUntil(() => alpha.DisposeCount == 1, 5000, "disposal after final deactivation completed");
            Ui.PumpFor(200);
            Check.True(alpha.View.IsDisposed, "view destroyed only after final deactivation");
            Check.Equal(2, alpha.ActivateCount, "no extra activation after late completion");
            Check.Equal(2, alpha.DeactivateCount, "exactly one final deactivation after late completion");
            Check.Equal(1, alpha.DisposeCount, "page disposed exactly once");
            Check.Equal(1, beta.DisposeCount, "idle page disposed exactly once");
            Check.Equal(0, window.RetainedLifecycleCount, "final retained entry consumed");
        }
        finally
        {
            ReleaseAndDispose(window, alpha);
        }
    }

    // The activation can complete after the form itself has disposed. Its successful
    // outcome still needs one deactivation before the deferred page/view disposal.
    private static void Shutdown_LateRestoreAfterDisposalDeactivatesBeforeDisposal(string output)
    {
        var (window, alpha, _) = PendingRestoreWindow();
        try
        {
            CloseToCleanupIncomplete(window);
            alpha.DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var sw = Stopwatch.StartNew();
            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit while restore is still pending");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed before late restore completed");
            sw.Stop();
            Check.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"explicit exit stayed bounded ({sw.Elapsed})");
            Check.Equal(1, window.RetainedLifecycleCount, "pending restore retained through form disposal");
            Check.Equal(0, alpha.DisposeCount, "page disposal deferred past form disposal");
            Check.True(!alpha.View.IsDisposed, "view disposal deferred past form disposal");

            alpha.ActivateBlock!.SetResult(true);
            Ui.PumpUntil(() => alpha.DeactivateCount == 2 || alpha.DisposeCount == 1, 5000,
                "late restore either deactivated or disposed prematurely");
            Check.Equal(2, alpha.DeactivateCount, "post-disposal restore deactivated exactly once");
            Check.Equal(0, alpha.DisposeCount, "post-disposal restore not disposed before deactivation");
            Check.True(!alpha.View.IsDisposed, "post-disposal view alive during deactivation");

            alpha.DeactivateBlock!.SetResult(true);
            Ui.PumpUntil(() => alpha.DisposeCount == 1, 5000, "post-disposal deferred disposal");
            Ui.PumpFor(200);
            Check.True(alpha.View.IsDisposed, "view disposed after post-disposal deactivation");
            Check.Equal(2, alpha.ActivateCount, "no duplicate post-disposal activation");
            Check.Equal(2, alpha.DeactivateCount, "no duplicate post-disposal deactivation");
            Check.Equal(1, alpha.DisposeCount, "post-disposal page disposed exactly once");
            Check.Equal(0, window.RetainedLifecycleCount, "post-disposal retained entry consumed");
        }
        finally
        {
            ReleaseAndDispose(window, alpha);
        }
    }

    // Completing the restore and requesting explicit exit without an intervening pump
    // must not let disposal win the race before the completed outcome is consumed.
    private static void Shutdown_CompletedRestoreAtExitRaceIsFinalized(string output)
    {
        var (window, alpha, _) = PendingRestoreWindow();
        try
        {
            CloseToCleanupIncomplete(window);
            alpha.DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            alpha.ActivateBlock!.SetResult(true);

            // Deliberately no pump between completion and Close: Dispose must consume the
            // finished retained entry itself rather than disposing the still-active page.
            var sw = Stopwatch.StartNew();
            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit races the completed restore post");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed in completion race");
            sw.Stop();
            Check.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"explicit exit stayed bounded ({sw.Elapsed})");
            Check.Equal(2, alpha.DeactivateCount, "completed restore finalized during exit");
            Check.Equal(0, alpha.DisposeCount, "completion race did not dispose before deactivation");
            Check.True(!alpha.View.IsDisposed, "completion race kept the view alive");

            alpha.DeactivateBlock!.SetResult(true);
            Ui.PumpUntil(() => alpha.DisposeCount == 1, 5000, "completion race deferred disposal");
            Ui.PumpFor(200);
            Check.Equal(2, alpha.ActivateCount, "completion race activated exactly once");
            Check.Equal(2, alpha.DeactivateCount, "completion race deactivated exactly once");
            Check.Equal(1, alpha.DisposeCount, "completion race disposed exactly once");
            Check.Equal(0, window.RetainedLifecycleCount, "completion race retained entry consumed");
        }
        finally
        {
            ReleaseAndDispose(window, alpha);
        }
    }

    // A late failed restore never succeeded, so it must not gain a deactivation. Its
    // failure is observed and the already-deferred page disposal still runs exactly once.
    private static void Shutdown_LateRestoreFailureDisposesWithoutDeactivation(string output)
    {
        var (window, alpha, _) = PendingRestoreWindow();
        try
        {
            CloseToCleanupIncomplete(window);
            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit while restore is pending");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed before late failure");
            Check.Equal(0, alpha.DisposeCount, "failed restore page still deferred");
            Check.True(!alpha.View.IsDisposed, "failed restore view still alive");

            alpha.ActivateBlock!.SetException(new InvalidOperationException("synthetic late restore failure"));
            Ui.PumpUntil(() => alpha.DisposeCount == 1, 5000, "disposal after late restore failure");
            Ui.PumpFor(200);
            Check.Equal(2, alpha.ActivateCount, "late failure had one restore attempt");
            Check.Equal(1, alpha.DeactivateCount, "failed restore gained no deactivation");
            Check.Equal(1, alpha.DisposeCount, "late failure disposed exactly once");
            Check.True(alpha.View.IsDisposed, "late failure released the deferred view");
            Check.Equal(0, window.RetainedLifecycleCount, "failed retained entry consumed");
        }
        finally
        {
            ReleaseAndDispose(window, alpha);
        }
    }

    // The late-failure counterpart for deactivation: observe the fault, dispose once,
    // and never issue a second deactivation from the explicit-exit or completion path.
    private static void Shutdown_LateDeactivationFailureIsNotRetried(string output)
    {
        var (window, _, _) = RunningWindow();
        var alpha = new FakePage("alpha")
        {
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        try
        {
            Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
            Check.Equal(1, alpha.ActivateCount, "alpha active before shutdown");
            CloseToCleanupIncomplete(window);
            Check.Equal(1, alpha.DeactivateCount, "shutdown deactivation started once");

            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit while deactivation is pending");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed before late deactivation failure");
            Check.Equal(0, alpha.DisposeCount, "deactivation failure page still deferred");
            Check.True(!alpha.View.IsDisposed, "deactivation failure view still alive");

            alpha.DeactivateBlock!.SetException(new InvalidOperationException("synthetic late deactivation failure"));
            Ui.PumpUntil(() => alpha.DisposeCount == 1, 5000, "disposal after late deactivation failure");
            Ui.PumpFor(200);
            Check.Equal(1, alpha.ActivateCount, "late deactivation failure caused no reactivation");
            Check.Equal(1, alpha.DeactivateCount, "late deactivation failure was not retried");
            Check.Equal(1, alpha.DisposeCount, "late deactivation failure disposed exactly once");
            Check.True(alpha.View.IsDisposed, "late deactivation failure released the view");
            Check.Equal(0, window.RetainedLifecycleCount, "failed deactivation entry consumed");
        }
        finally
        {
            ReleaseAndDispose(window, alpha);
        }
    }

    // R6 P1 regression: an ordinary target activation can finish after the first
    // bounded close and after explicit exit. Its successful activation still owns one
    // bounded deactivation, and the page/view must survive until that deactivation ends.
    private static void RailCloseDuringActivation(Exception? failure)
    {
        var (window, _, _) = RunningWindow();
        var activation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = new FakePage("alpha") { ActivateBlock = activation };
        window.RegisterPage(page, "Alpha", "Anpha");
        try
        {
            Ui.Click(window.Rail.PageButton(1));
            Ui.PumpUntil(() => page.ActivateCount == 1, 5000, "rail activation started");
            window.Close();
            if (failure is OperationCanceledException) activation.SetCanceled();
            else if (failure != null) activation.SetException(failure);
            else activation.SetResult(true);

            Ui.PumpUntil(() => window.IsDisposed || window.StateLabel.Text == "Cleanup incomplete",
                10000, "rail close completed");
            if (failure is InvalidOperationException)
            {
                Check.True(!window.IsDisposed, "activation fault must prevent clean exit");
                Check.Equal("Cleanup incomplete", window.StateLabel.Text, "activation fault reported");
                Check.Equal(1, page.DeactivateCount, "partial page unwound before explicit exit");
                window.Close();
            }
            Check.True(window.IsDisposed, "rail close disposed form");
            Check.Equal(1, page.DeactivateCount, "rail activation unwound once");
            Check.Equal(1, page.DisposeCount, "rail page disposed once");
        }
        finally
        {
            activation.TrySetCanceled();
            if (!window.IsDisposed) window.Dispose();
        }
    }

    private static void Shutdown_OrdinaryLateActivationIsFinalizedBeforeDisposal(string output)
    {
        var (window, _, _) = RunningWindow();
        var page = new FakePage("ordinary")
        {
            ActivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(page, "Ordinary", "Thường");
        try
        {
            var nav = window.NavigateAsync("ordinary", CancellationToken.None);
            Ui.PumpUntil(() => page.ActivateCount == 1, 5000, "ordinary activation started");
            Check.True(!nav.IsCompleted, "ordinary activation is in flight");
            CloseToCleanupIncomplete(window);
            Check.Equal(0, page.DeactivateCount, "no deactivation before activation completes");

            // Explicit exit must not wait for the ignored activation callback. The form
            // can disappear, but the page and its view remain owned by the lifecycle.
            var sw = Stopwatch.StartNew();
            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit after incomplete cleanup");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed before ordinary activation completed");
            sw.Stop();
            Check.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"explicit exit stayed bounded ({sw.Elapsed})");
            Check.Equal(0, page.DisposeCount, "ordinary page disposal deferred past form disposal");
            Check.True(!page.View.IsDisposed, "ordinary view survives form disposal");

            // Complete the activation after disposal. The final deactivation is held
            // open so the test can prove disposal cannot win the race.
            page.ActivateBlock!.SetResult(true);
            Ui.PumpUntil(() => page.DeactivateCount == 1 || page.DisposeCount == 1, 5000,
                "ordinary late activation finalized or disposed prematurely");
            Check.Equal(1, page.ActivateCount, "ordinary activation attempted exactly once");
            Check.Equal(1, page.DeactivateCount, "ordinary late activation paired with one deactivation");
            Check.Equal(0, page.DisposeCount, "ordinary page not disposed during final deactivation");
            Check.True(!page.View.IsDisposed, "ordinary view alive during final deactivation");

            page.DeactivateBlock!.SetResult(true);
            Ui.PumpUntil(() => nav.IsCompleted, 5000, "ordinary navigation unwound after late activation");
            Check.Throws<OperationCanceledException>(() => nav.GetAwaiter().GetResult(),
                "ordinary navigation reports shutdown cancellation");
            Ui.PumpUntil(() => page.DisposeCount == 1, 5000, "ordinary disposal after final deactivation");
            Ui.PumpFor(200);
            Check.Equal(1, page.ActivateCount, "no stale ordinary activation completion");
            Check.Equal(1, page.DeactivateCount, "no duplicate ordinary deactivation");
            Check.Equal(1, page.DisposeCount, "ordinary page disposed exactly once");
            Check.True(page.View.IsDisposed, "ordinary view disposed after final deactivation");
            Check.Equal(0, window.RetainedLifecycleCount, "ordinary retained work consumed");
        }
        finally
        {
            page.ActivateBlock?.TrySetResult(true);
            page.DeactivateBlock?.TrySetResult(true);
            if (!window.IsDisposed) window.Dispose();
            Ui.PumpFor(300);
        }
    }

    // R6 P1 regression: shutdown must claim a navigation deactivation already in
    // flight. If that callback faults just after Close, the failure is reported once
    // and neither shutdown nor explicit exit may issue a second deactivation.
    private static void Shutdown_InFlightDeactivationFaultIsNotRetried(string output)
    {
        var (window, _, _) = RunningWindow();
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta");
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");
        try
        {
            Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
            Check.Equal(1, alpha.ActivateCount, "alpha active before the race");
            alpha.DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var nav = window.NavigateAsync("beta", CancellationToken.None);
            Ui.PumpUntil(() => alpha.DeactivateCount == 1, 5000, "navigation deactivation started");
            Check.True(!nav.IsCompleted, "navigation deactivation is in flight");

            var first = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(first);
            Check.True(first.Cancel, "first close cancelled while navigation unwinds");
            alpha.DeactivateBlock!.SetException(new InvalidOperationException(
                "synthetic in-flight navigation deactivation failure"));
            Ui.PumpUntil(() => nav.IsCompleted, 5000, "faulted navigation deactivation observed");
            Exception? navigationFailure = null;
            try { nav.GetAwaiter().GetResult(); }
            catch (Exception ex) { navigationFailure = ex; }
            Check.True(navigationFailure is InvalidOperationException or OperationCanceledException,
                "navigation reports the fault or shutdown cancellation: " + navigationFailure);
            Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete" || window.IsDisposed,
                10_000, "faulted deactivation prevents a false clean exit");
            Check.True(!window.IsDisposed, "faulted in-flight deactivation is not clean");
            Check.Equal(1, alpha.DeactivateCount, "shutdown did not repeat the claimed deactivation");

            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit after the deactivation fault");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed after deactivation fault");
            Ui.PumpFor(300);
            Check.Equal(1, alpha.ActivateCount, "fault caused no reactivation");
            Check.Equal(1, alpha.DeactivateCount, "explicit exit did not retry the faulted deactivation");
            Check.Equal(1, alpha.DisposeCount, "faulted page disposed exactly once");
            Check.Equal(1, beta.DisposeCount, "untouched target disposed exactly once");
            Check.True(alpha.View.IsDisposed, "faulted page view released after the callback");
            Check.Equal(0, window.RetainedLifecycleCount, "faulted deactivation left no stale retention");
        }
        finally
        {
            alpha.DeactivateBlock?.TrySetResult(true);
            if (!window.IsDisposed) window.Dispose();
            Ui.PumpFor(300);
        }
    }

    // The rollback restore has the same ownership rule as an ordinary target
    // activation, even when it finishes inside the page bound after explicit Dispose.
    private static void Dispose_RollbackRestoreCompletedAfterExitIsFinalized(string output)
    {
        var (window, _, _) = RunningWindow();
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta") { FailActivate = true };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");
        try
        {
            Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
            alpha.ActivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var nav = window.NavigateAsync("beta", CancellationToken.None);
            Ui.PumpUntil(() => alpha.ActivateCount == 2, 5000, "rollback restore started");
            Check.True(!nav.IsCompleted, "rollback restore is in flight");
            alpha.DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            // Dispose directly while the restore is still inside its page bound. The
            // navigation gate defers disposal, but must not lose the activation pairing.
            window.Dispose();
            Check.True(window.IsDisposed, "explicit disposal completed");
            Check.Equal(0, alpha.DisposeCount, "rollback page deferred while restore is pending");
            alpha.ActivateBlock!.SetResult(true);
            Ui.PumpUntil(() => alpha.DeactivateCount == 2 || alpha.DisposeCount == 1, 5000,
                "rollback restore finalized or disposed prematurely");
            Check.Equal(2, alpha.ActivateCount, "rollback restore attempted exactly once");
            Check.Equal(2, alpha.DeactivateCount, "late rollback restore paired with one deactivation");
            Check.Equal(0, alpha.DisposeCount, "rollback page alive during final deactivation");
            Check.True(!alpha.View.IsDisposed, "rollback view alive during final deactivation");

            alpha.DeactivateBlock!.SetResult(true);
            Ui.PumpUntil(() => nav.IsCompleted, 5000, "rollback navigation unwound");
            Check.Throws<InvalidOperationException>(() => nav.GetAwaiter().GetResult(),
                "original rollback failure remains observable");
            Ui.PumpUntil(() => alpha.DisposeCount == 1, 5000, "rollback disposal after final deactivation");
            Ui.PumpFor(200);
            Check.Equal(2, alpha.ActivateCount, "no stale rollback activation");
            Check.Equal(2, alpha.DeactivateCount, "no duplicate rollback deactivation");
            Check.Equal(1, alpha.DisposeCount, "rollback page disposed exactly once");
            Check.Equal(1, beta.DisposeCount, "failed target disposed exactly once");
            Check.Equal(0, window.RetainedLifecycleCount, "rollback completion left no stale retention");
        }
        finally
        {
            alpha.ActivateBlock?.TrySetResult(true);
            alpha.DeactivateBlock?.TrySetResult(true);
            if (!window.IsDisposed) window.Dispose();
            Ui.PumpFor(300);
        }
    }

    // Rollback unwind is also a shutdown-owned deactivation. A fault inside the
    // page bound must be recorded rather than swallowed into a false clean close,
    // and the explicit exit must not issue a replacement deactivation.
    private static void Shutdown_RollbackUnwindFaultIsNotRetried(string output)
    {
        var (window, _, _) = RunningWindow();
        var alpha = new FakePage("alpha");
        var beta = new FakePage("beta")
        {
            FailActivate = true,
            DeactivateBlock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        window.RegisterPage(alpha, "Alpha", "Anpha");
        window.RegisterPage(beta, "Beta", "Bêta");
        try
        {
            Ui.RunSync(() => window.NavigateAsync("alpha", CancellationToken.None));
            var nav = window.NavigateAsync("beta", CancellationToken.None);
            Ui.PumpUntil(() => beta.DeactivateCount == 1, 5000, "rollback unwind started");
            Check.True(!nav.IsCompleted, "rollback unwind is in flight");

            var first = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(first);
            Check.True(first.Cancel, "first close cancelled during rollback unwind");
            beta.DeactivateBlock!.SetException(new InvalidOperationException(
                "synthetic rollback unwind failure"));
            Ui.PumpUntil(() => nav.IsCompleted, 5000, "rollback unwind fault observed");
            Ui.PumpUntil(() => window.StateLabel.Text == "Cleanup incomplete" || window.IsDisposed,
                10_000, "rollback unwind fault prevents a false clean exit");
            Check.True(!window.IsDisposed, "rollback unwind fault is not clean");
            Check.Equal(1, beta.DeactivateCount, "shutdown did not repeat rollback unwind");

            var second = new FormClosingEventArgs(CloseReason.UserClosing, false);
            window.RaiseFormClosingForTest(second);
            Check.True(!second.Cancel, "explicit exit after rollback unwind fault");
            window.Close();
            Ui.PumpUntil(() => window.IsDisposed, 5000, "form disposed after rollback unwind fault");
            Ui.PumpFor(300);
            Check.Equal(1, beta.ActivateCount, "rollback fault caused no activation retry");
            Check.Equal(1, beta.DeactivateCount, "explicit exit did not retry rollback unwind");
            Check.Equal(1, beta.DisposeCount, "rollback target disposed exactly once");
            Check.Equal(1, alpha.DisposeCount, "rollback source disposed exactly once");
            Check.Equal(0, window.RetainedLifecycleCount, "rollback fault left no stale retention");
        }
        finally
        {
            beta.DeactivateBlock?.TrySetResult(true);
            if (!window.IsDisposed) window.Dispose();
            Ui.PumpFor(300);
        }
    }

    private static int DominantColor(Bitmap bmp, Rectangle region)
    {
        var counts = new Dictionary<int, int>();
        for (var x = region.Left; x < region.Right; x++)
        for (var y = region.Top; y < region.Bottom; y++)
        {
            var c = bmp.GetPixel(x, y).ToArgb();
            counts[c] = counts.GetValueOrDefault(c) + 1;
        }
        return counts.OrderByDescending(kv => kv.Value).First().Key;
    }

    private static Rectangle BoundsRelativeTo(Control control, Control ancestor)
    {
        var rect = control.Bounds;
        var parent = control.Parent;
        while (parent != null && !ReferenceEquals(parent, ancestor))
        {
            rect.Offset(parent.Bounds.Location);
            parent = parent.Parent;
        }
        return rect;
    }

    private static string DescribeRegion(Bitmap bmp, Rectangle region)
    {
        var counts = new Dictionary<int, int>();
        for (var x = region.Left; x < region.Right; x++)
        for (var y = region.Top; y < region.Bottom; y++)
        {
            var c = bmp.GetPixel(x, y).ToArgb();
            counts[c] = counts.GetValueOrDefault(c) + 1;
        }
        return string.Join(", ", counts.OrderByDescending(kv => kv.Value).Take(3)
            .Select(kv => $"#{kv.Key:X8}x{kv.Value}"));
    }
}
