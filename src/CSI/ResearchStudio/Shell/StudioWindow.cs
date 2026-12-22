namespace Csi.Research.Studio;

/// <summary>
/// Main research shell: collapsible localized navigation, header with a persistent mode
/// badge, status bar, dark and light themes, and a synthetic overview fed by real session
/// snapshots. The host owns persistence: settings arrive through the constructor and
/// changes leave through <see cref="SettingsChanged"/>; this window never reads or writes
/// user preference stores, which keeps tests isolated from user profiles.
/// </summary>
public sealed class StudioWindow : Form, IStudioNavigation
{
    private readonly StudioFactory factory;
    private readonly TableLayoutPanel root = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        RowCount = 3,
        Tag = StudioRoles.Background,
    };
    private readonly FlowLayoutPanel header = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        FlowDirection = FlowDirection.LeftToRight,
        WrapContents = true,
        Padding = new Padding(10, 6, 10, 6),
        Margin = Padding.Empty,
        Tag = StudioRoles.Surface,
    };
    private readonly TableLayoutPanel status = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        ColumnCount = 2,
        Padding = new Padding(10, 4, 10, 4),
        Margin = Padding.Empty,
        Tag = StudioRoles.Surface,
    };
    private readonly NavigationRail rail = new();
    private readonly Panel content = new() { Dock = DockStyle.Fill, Margin = Padding.Empty, Tag = StudioRoles.Background };
    private readonly Label titleLabel = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 14f, FontStyle.Bold),
        Tag = StudioRoles.Text,
        Margin = new Padding(0, 4, 0, 4),
    };
    private readonly BadgeLabel modeBadge = new();
    private readonly Button navToggleButton = new() { AutoSize = true, Tag = StudioRoles.Primary, Margin = new Padding(6, 4, 0, 4) };
    private readonly Button themeButton = new() { AutoSize = true, Tag = StudioRoles.Button, Margin = new Padding(6, 4, 0, 4) };
    private readonly Button languageButton = new() { AutoSize = true, Tag = StudioRoles.Button, Margin = new Padding(6, 4, 0, 4) };
    private readonly Label stateLabel = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
        Tag = StudioRoles.Text,
    };
    private readonly Label droppedLabel = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleRight,
        AutoSize = true,
        Tag = StudioRoles.Muted,
    };
    private readonly OverviewPage overview = new();

    private readonly Dictionary<string, RegisteredPage> pages = new(StringComparer.Ordinal);
    private readonly List<RegisteredPage> order = [];
    private readonly SemaphoreSlim navGate = new(1, 1);

    // Lifecycle callbacks whose bounded wait timed out stay owned here until they actually
    // complete: each one is observed, blocks any further lifecycle call on the same page,
    // and defers that page's disposal. Each entry is consumed exactly once - by its posted
    // completion, the next wait on the page, or shutdown/disposal accounting, whichever
    // comes first - and the loser becomes a no-op. Window state is touched on the UI thread;
    // the lock also protects these registries against background completion callbacks.
    private readonly object lifecycleGate = new();
    private readonly Dictionary<IStudioPage, OutstandingLifecycle> outstanding = new();
    private readonly HashSet<IStudioPage> disposedPages = new();
    // Outcome application and late shutdown deactivation are separate disposal barriers.
    // Marking them under lifecycleGate closes the gap between consuming a retained entry
    // and starting any deactivation its successful activation now requires.
    private readonly HashSet<IStudioPage> completionPages = new();
    private readonly HashSet<IStudioPage> finalizingPages = new();
    private readonly HashSet<IStudioPage> shutdownDeactivationStarted = new();
    private readonly SynchronizationContext? uiContext;

    // Cancelled once shutdown begins so queued and in-flight navigation unwind instead
    // of being stranded. Never disposed explicitly: in-flight navigations hold linked
    // registrations on it, and a CancellationTokenSource owns no unmanaged resources
    // unless its wait handle is accessed (it never is here), so the GC reclaims it.
    private readonly CancellationTokenSource shutdownSignal = new();
    private StudioSettings settings;
    private StudioPalette palette;
    private StudioSession? session;
    private Action<StudioSnapshot>? sessionListener;
    private RegisteredPage? current;
    // Lifecycle ownership: true while the current page is activated and not yet left.
    // Navigation serializes its leave through navGate; shutdown claims the pairing and
    // clears the flag before awaiting so completion and explicit exit cannot deactivate twice.
    private bool currentActive;
    private StudioState lastState = StudioState.Idle;
    private long lastDropped;
    private bool sessionStarted;
    private bool closing;
    private bool shutdownRequested;
    private bool cleanupIncomplete;
    private bool lifecycleCleanupFailed;
    private bool drained;
    private bool disposed;
    private bool pagesDisposed;
    private bool railUserToggled;

    private const int AutoCollapseWidth = 560;
    private static readonly TimeSpan PageBound = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StopBound = TimeSpan.FromSeconds(4);

    private sealed record RegisteredPage(IStudioPage Page, string English, string Vietnamese);
    private enum LifecycleKind { Activate, Deactivate }
    private sealed record OutstandingLifecycle(Task Callback, LifecycleKind Kind);

    public event Action<StudioSnapshot>? SnapshotReceived;
    public event Action<StudioSettings>? SettingsChanged;

    public StudioWindow(StudioFactory factory, StudioSettings settings)
    {
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        if (settings is null) throw new ArgumentNullException(nameof(settings));
        if (!Enum.IsDefined(settings.Theme) || !Enum.IsDefined(settings.Language))
            throw new ArgumentException("Settings values must be defined enum members.", nameof(settings));
        this.settings = settings;
        palette = StudioPalette.For(settings.Theme);

        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1024, 640);
        MinimumSize = LogicalToDeviceUnits(new Size(420, 280));
        StartPosition = FormStartPosition.CenterScreen;
        Tag = StudioRoles.Background;

        BuildLayout();
        RegisterPage(overview,
            StudioText.Get(StudioLanguage.English, StudioKeys.PageOverview),
            StudioText.Get(StudioLanguage.Vietnamese, StudioKeys.PageOverview));
        current = pages[OverviewPage.PageId];
        currentActive = true; // The window hosts and activates the overview at construction.
        overview.View.Dock = DockStyle.Fill;
        content.Controls.Add(overview.View);
        rail.SetSelected(overview.Id);
        ApplySettings(settings);
        // Completions of retained lifecycle callbacks marshal their bookkeeping and any
        // deferred page disposal back to this thread; the prime post fixes the context's
        // marshaling target here before any background completion can post through it.
        uiContext = SynchronizationContext.Current;
        uiContext?.Post(static _ => { }, null);
    }

    public StudioSettings Settings => settings;

    public string? CurrentPageId => current?.Page.Id;

    public IReadOnlyList<string> RegisteredPageIds => order.Select(p => p.Page.Id).ToArray();

    public void RegisterPage(IStudioPage page, string english, string vietnamese)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (closing)
            throw new InvalidOperationException("Shutdown is in progress; pages are closed.");
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrWhiteSpace(page.Id))
            throw new ArgumentException("Page id is required.", nameof(page));
        if (page.View is null)
            throw new ArgumentException("Page view is required.", nameof(page));
        if (string.IsNullOrWhiteSpace(english))
            throw new ArgumentException("English name is required.", nameof(english));
        if (string.IsNullOrWhiteSpace(vietnamese))
            throw new ArgumentException("Vietnamese name is required.", nameof(vietnamese));
        if (pages.ContainsKey(page.Id))
            throw new InvalidOperationException($"Page '{page.Id}' is already registered.");
        var registration = new RegisteredPage(page, english, vietnamese);
        pages.Add(page.Id, registration);
        order.Add(registration);
        rail.AddPage(page.Id, english, vietnamese);
        rail.SetLanguage(settings.Language);
        rail.SetSelected(current?.Page.Id);
        overview.ApplySettings(settings, order.Count, string.Join(", ", order.Select(p => p.Page.Id)));
    }

    public async Task NavigateAsync(string pageId, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (closing)
            throw new InvalidOperationException("Shutdown is in progress; navigation is closed.");
        if (string.IsNullOrEmpty(pageId))
            throw new ArgumentException("Page id is required.", nameof(pageId));
        if (!pages.TryGetValue(pageId, out var target))
            throw new InvalidOperationException($"Page '{pageId}' is not registered.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, shutdownSignal.Token);
        var token = linked.Token;
        await navGate.WaitAsync(token).ConfigureAwait(true);
        try
        {
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (closing)
                throw new InvalidOperationException("Shutdown is in progress; navigation is closed.");
            if (current == target) return;
            var previous = current;
            // A page whose earlier lifecycle call is still running is never driven again:
            // wait out the retained callback within the page bound, otherwise refuse
            // before any state changes.
            await WaitIfBusyAsync(target.Page, token).ConfigureAwait(true);
            if (previous != null)
            {
                // Resolve pending current-page work before testing currentActive: a
                // retained restore reactivation may still be running, and only its
                // consumed outcome says whether the page is actually active. A callback
                // that outlives the page bound refuses the navigation before any state
                // changes.
                await WaitIfBusyAsync(previous.Page, token).ConfigureAwait(true);
                if (currentActive)
                {
                    // Claim the activation pairing before awaiting. If shutdown starts
                    // while this deactivation is in flight, it must not issue another one.
                    currentActive = false;
                    try
                    {
                        await previous.Page.DeactivateAsync().ConfigureAwait(true);
                    }
                    catch
                    {
                        if (WindowGoingAway || shutdownRequested)
                        {
                            lock (lifecycleGate) lifecycleCleanupFailed = true;
                        }
                        else
                        {
                            // Outside teardown preserve the existing failed-leave state:
                            // the page is still considered active and a later leave may retry.
                            currentActive = true;
                        }
                        throw;
                    }
                    // Recheck lifetime after the await, before touching controls or
                    // committing the swap: disposal or shutdown may have begun while
                    // the page was busy. A lost race never commits a half navigation.
                    if (WindowGoingAway || token.IsCancellationRequested)
                    {
                        if (!WindowGoingAway)
                        {
                            // The window lives on: restore the page just deactivated.
                            try
                            {
                                if (await TryPageLifecycleAsync(previous.Page, LifecycleKind.Activate,
                                        () => previous.Page.ActivateAsync(CancellationToken.None),
                                        CancellationToken.None).ConfigureAwait(true))
                                    CompleteActivation(previous);
                            }
                            catch
                            {
                                RecordShutdownLifecycleFailure();
                                // Best-effort restore; the cancellation still propagates.
                            }
                        }
                        ThrowIfLifetimeEnded(token);
                    }
                }
                if (previous.Page.View.Parent == content)
                    content.Controls.Remove(previous.Page.View);
            }
            current = target;
            target.Page.View.Dock = DockStyle.Fill;
            content.Controls.Add(target.Page.View);
            // A page detached while the theme changed missed the restyle; reapply on attach.
            StudioStyler.Apply(target.Page.View, palette);
            rail.SetSelected(target.Page.Id);
            bool activated = false;
            try
            {
                await target.Page.ActivateAsync(token).ConfigureAwait(true);
                activated = true;
                CompleteActivation(target);
                // Recheck lifetime after the await before reporting success: the window
                // may have been disposed or closed while the page was activating.
                if (WindowGoingAway || token.IsCancellationRequested)
                    ThrowIfLifetimeEnded(token);
            }
            catch (Exception error)
            {
                if (WindowGoingAway || shutdownRequested)
                {
                    // CompleteActivation already owns successful activations. A failed
                    // start can also own resources, so unwind it before releasing navGate.
                    if (!activated)
                    {
                        if (error is not OperationCanceledException || !token.IsCancellationRequested)
                            RecordShutdownLifecycleFailure();
                        await DeactivateForShutdownAsync(target.Page).ConfigureAwait(true);
                    }
                    throw;
                }
                // Unwind the partially activated target before rolling back.
                try
                {
                    await TryPageLifecycleAsync(target.Page, LifecycleKind.Deactivate,
                        () => target.Page.DeactivateAsync(), CancellationToken.None).ConfigureAwait(true);
                }
                catch
                {
                    RecordShutdownLifecycleFailure();
                    // Best-effort unwind; the original failure still propagates.
                }
                currentActive = false;
                if (WindowGoingAway) throw; // Recheck after the await before touching controls.
                current = previous;
                if (target.Page.View.Parent == content)
                    content.Controls.Remove(target.Page.View);
                if (previous != null)
                {
                    previous.Page.View.Dock = DockStyle.Fill;
                    content.Controls.Add(previous.Page.View);
                    StudioStyler.Apply(previous.Page.View, palette);
                    rail.SetSelected(previous.Page.Id);
                    try
                    {
                        if (await TryPageLifecycleAsync(previous.Page, LifecycleKind.Activate,
                                () => previous.Page.ActivateAsync(CancellationToken.None),
                                CancellationToken.None).ConfigureAwait(true))
                            CompleteActivation(previous);
                    }
                    catch
                    {
                        RecordShutdownLifecycleFailure();
                        // Best-effort restore; the original failure still propagates.
                    }
                }
                throw;
            }
        }
        finally
        {
            navGate.Release();
            TryFinishDisposal();
        }
    }

    // Records every successful activation at one point. During teardown the activation
    // immediately transfers its pairing to the bounded shutdown finalizer, including
    // restores that finish inside the page bound after explicit disposal.
    private void CompleteActivation(RegisteredPage page)
    {
        if (ReferenceEquals(current?.Page, page.Page))
            currentActive = true;
        if (WindowGoingAway || shutdownRequested)
            _ = DeactivateForShutdownAsync(page.Page);
    }

    // Best-effort rollback calls still have to fail closed when teardown owns them.
    // Outside shutdown their original exception remains deliberately best-effort.
    private void RecordShutdownLifecycleFailure()
    {
        if (!WindowGoingAway && !shutdownRequested) return;
        lock (lifecycleGate) lifecycleCleanupFailed = true;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // Responsive rail: narrow windows collapse the rail unless the user chose otherwise.
        if (railUserToggled || disposed) return;
        var shouldCollapse = ClientSize.Width < AutoCollapseWidth;
        if (shouldCollapse == rail.Collapsed) return;
        rail.SetCollapsed(shouldCollapse);
        ApplyChromeText();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (sessionStarted || closing || IsDisposed) return;
        sessionStarted = true;
        StartMode(ResearchMode.Synthetic);
    }

    private void StartMode(ResearchMode mode)
    {
        var ui = SynchronizationContext.Current as WindowsFormsSynchronizationContext
            ?? new WindowsFormsSynchronizationContext();
        session = factory.CreateSession(ui, mode);
        var owner = session;
        sessionListener = snapshot =>
        {
            if (owner == session && sessionListener != null &&
                !shutdownRequested && !closing) OnSessionUpdated(snapshot);
        };
        owner.Updated += sessionListener;
        overview.SetMode(session.Mode);
        ApplyChromeText();
        OnSessionUpdated(new StudioSnapshot(StudioState.Starting, [], 0));
        if (shutdownRequested || closing || disposed || owner != session || owner.State != StudioState.Idle) return;
        owner.Start();
        ApplyChromeState(session.State, 0);
    }

    // The recording belongs to the entire Live session.
    internal async Task<bool> EndRecordingAsync(StudioSession owner)
    {
        if (owner != session || owner.Mode != ResearchMode.Live) return false;
        var stop = owner.StopAsync();
        long dropped = owner.Log[^1].Dropped;
        if (!disposed && !shutdownRequested) OnSessionUpdated(new(StudioState.Stopping, [], dropped));
        bool clean = await stop;
        if (!disposed && !shutdownRequested && session == owner)
            OnSessionUpdated(new(clean ? StudioState.Stopped : StudioState.CleanupIncomplete, [], dropped));
        return clean;
    }

    // Mode controls live on the diagnostics page. Serialize replacement with
    // navigation and shutdown so a late completion cannot reopen the backend.
    internal async Task<bool> SwitchModeAsync(ResearchMode mode)
    {
        if (disposed || closing || shutdownRequested || !factory.IsAvailable(mode) || !navGate.Wait(0)) return false;
        try
        {
            if (closing || shutdownRequested || disposed || session == null ||
                CurrentPageId != "diagnostics" || !currentActive || HasRetainedWork()) return false;
            var previous = session;
            previous.Updated -= sessionListener;
            sessionListener = null;
            var stop = previous.StopAsync();
            // StopAsync freezes the queue under its lock before the final UI dispatch.
            long dropped = previous.Log[^1].Dropped;
            OnSessionUpdated(new StudioSnapshot(StudioState.Stopping, [], dropped));
            bool clean = await stop.ConfigureAwait(true);
            if (closing || shutdownRequested || disposed) return false;
            OnSessionUpdated(new StudioSnapshot(clean ? StudioState.Stopped : StudioState.CleanupIncomplete, [], dropped));
            if (!clean || closing || shutdownRequested || disposed) return false;
            // Release our previous receiver before checking for an exclusive bind.
            if (mode == ResearchMode.Live && factory.LanView)
            {
                if (!await LanPort.EnsureAsync(this, shutdownSignal.Token) ||
                    closing || shutdownRequested || disposed) return false;
            }
            StartMode(mode);
            return !shutdownRequested && !closing && !disposed;
        }
        finally { navGate.Release(); TryFinishDisposal(); }
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (drained || e.Cancel) return;
        if (session == null && !HasRetainedWork())
        {
            drained = true;
            return;
        }
        if (cleanupIncomplete)
        {
            // A previous bounded stop already reported incomplete cleanup; an explicit
            // close request now exits instead of re-running a stop that has finished.
            drained = true;
            return;
        }
        e.Cancel = true;
        if (closing) return;
        closing = true;
        shutdownSignal.Cancel(); // Unwind queued and in-flight navigation.
        ApplyChromeState(StudioState.Stopping, lastDropped);
        overview.ApplyState(StudioState.Stopping);
        bool clean;
        try { clean = await ShutdownCoreAsync().ConfigureAwait(true); }
        catch { clean = false; }
        if (IsDisposed || disposed) return;
        if (clean)
        {
            drained = true;
            Close();
            return;
        }
        // Bounded stop failed: stay open, show the incomplete state. The next explicit
        // close request exits (cleanupIncomplete above); navigation stays closed.
        cleanupIncomplete = true;
        ApplyChromeState(StudioState.CleanupIncomplete, lastDropped);
        overview.ApplyState(StudioState.CleanupIncomplete);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            shutdownSignal.Cancel();
            if (session != null)
            {
                session.Updated -= sessionListener;
                _ = session.StopAsync();
            }
            // Page views belong to the page lifecycle, not to the Form's recursive
            // control disposal: detach them before base.Dispose so a navigation that
            // still holds the gate never finds its hosted view already destroyed.
            DetachProtectedViews();
            // A completed callback can win the race with explicit exit before its posted
            // completion runs. Consume it now, while disposed already routes any successful
            // late activation through the bounded shutdown-deactivation path.
            ConsumeCompletedRetained();
            // Page disposal is serialized with navigation through the gate: while a
            // navigation still holds it, its finally block runs TryFinishDisposal.
            TryFinishDisposal();
        }
        base.Dispose(disposing);
    }

    // Detaches every registered page view from the control tree; the views stay alive
    // until TryFinishDisposal disposes their pages exactly once.
    private void DetachProtectedViews()
    {
        foreach (var registration in order)
        {
            var view = registration.Page.View;
            if (view.Parent != null)
                view.Parent.Controls.Remove(view);
        }
    }

    // Test hook: raises the real closing path without showing the window.
    internal void RaiseFormClosingForTest(FormClosingEventArgs e) => OnFormClosing(e);

    // Test hook: retained lifecycle callbacks still owned by the window.
    internal int RetainedLifecycleCount
    {
        get { lock (lifecycleGate) return outstanding.Count; }
    }

    // Bounded shutdown: the backend stop starts immediately, page deactivation is
    // capped at 2s behind the navigation gate, and the session stop is capped at 4s
    // (the session itself bounds its drain at 3s).
    internal async Task<bool> ShutdownCoreAsync()
    {
        // Also covers direct synthetic callers of this internal hook; production close
        // sets closing before entering here. Late retained outcomes must know teardown
        // owns their activation pairing even when no form close is being pumped.
        bool notifyLive = !shutdownRequested && session?.Mode == ResearchMode.Live;
        shutdownRequested = true;
        // Start the backend stop first; page teardown must never delay it.
        var stop = session?.StopAsync();
        // StopAsync detaches the feed. The mounted page may outlive shutdown
        // if cleanup fails, so publish the transition on the UI thread.
        // The last UI update can predate overflow in the queue frozen by StopAsync.
        long frozenDrops = notifyLive ? session!.Log[^1].Dropped : lastDropped;
        if (notifyLive) OnSessionUpdated(new(StudioState.Stopping, [], frozenDrops));
        var clean = true;
        var gateHeld = false;
        try
        {
            // Serialize teardown with any in-flight navigation, bounded so a page that
            // ignores cancellation cannot strand the close.
            gateHeld = await navGate.WaitAsync(PageBound).ConfigureAwait(true);
            if (!gateHeld)
            {
                clean = false;
            }
            else
            {
                var page = current;
                if (page != null)
                {
                    // Resolve pending current-page work before testing currentActive: a
                    // retained restore reactivation may still be running. A callback that
                    // outlives the page bound reports incomplete cleanup instead of a
                    // clean exit, and the busy page is not driven again.
                    var resolvable = true;
                    try
                    {
                        await WaitIfBusyAsync(page.Page, CancellationToken.None).ConfigureAwait(true);
                    }
                    catch
                    {
                        resolvable = false;
                        clean = false;
                    }
                    // Lifecycle ownership: deactivate only the page this window activated.
                    // The common shutdown path claims the pairing before awaiting, retains a
                    // timed-out callback, and is also used by late completion after disposal.
                    if (resolvable && currentActive)
                    {
                        if (!await DeactivateForShutdownAsync(page.Page).ConfigureAwait(true))
                            clean = false;
                    }
                }
            }
        }
        finally
        {
            if (gateHeld)
            {
                navGate.Release();
                TryFinishDisposal();
            }
        }
        if (stop != null)
        {
            try
            {
                var sessionClean = await stop.WaitAsync(StopBound).ConfigureAwait(true);
                clean = sessionClean && clean;
            }
            catch { clean = false; }
        }
        // A clean result accounts for every registered page, including retained work on
        // pages that are not current and final deactivation started by a late restore.
        if (!AccountForRetainedWork() || currentActive)
            clean = false;
        if (notifyLive)
            OnSessionUpdated(new(clean ? StudioState.Stopped : StudioState.CleanupIncomplete, [], frozenDrops));
        return clean;
    }

    // Disposes registered pages exactly once, and only when no navigation holds the
    // gate; otherwise the last navigation out of the gate finishes the disposal. A page
    // with a retained callback, an outcome being applied, or a late finalization is
    // skipped until those barriers clear, so its view is never destroyed while page code
    // is still executing or its successful activation still owes deactivation.
    private void TryFinishDisposal()
    {
        if (!disposed || pagesDisposed || navGate.CurrentCount != 1) return;
        List<IStudioPage> ready = [];
        var finish = false;
        lock (lifecycleGate)
        {
            if (pagesDisposed) return; // A racing pass already finished the disposal.
            var deferred = false;
            foreach (var registration in order)
            {
                var page = registration.Page;
                if (disposedPages.Contains(page)) continue;
                if (outstanding.ContainsKey(page) || completionPages.Contains(page) || finalizingPages.Contains(page))
                {
                    // Even a finished callback stays a barrier until its outcome is consumed;
                    // a successful late activation may still owe a bounded deactivation.
                    deferred = true;
                    continue;
                }
                disposedPages.Add(page);
                ready.Add(page);
            }
            if (!deferred && order.All(r => disposedPages.Contains(r.Page)))
            {
                pagesDisposed = true;
                finish = true;
            }
        }
        foreach (var page in ready)
            page.Dispose();
        if (finish)
            navGate.Dispose();
    }

    // Waits out retained lifecycle work before the page is driven again or its activation
    // state is tested, so two callbacks never run concurrently on the same page. A finished
    // entry is consumed exactly once on this thread - removal under the lock wins against
    // the posted completion, whose stale copy then becomes a no-op - and its outcome is
    // applied here before any reuse. A callback still running after the page bound refuses
    // the operation instead of being overlapped.
    private async Task WaitIfBusyAsync(IStudioPage page, CancellationToken ct)
    {
        OutstandingLifecycle? entry;
        lock (lifecycleGate)
        {
            outstanding.TryGetValue(page, out entry);
        }
        if (entry is null)
            return;
        var pending = entry.Callback;
        if (!pending.IsCompleted)
        {
            try
            {
                await pending.WaitAsync(PageBound, ct).ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                if (!pending.IsCompleted)
                    throw new InvalidOperationException(
                        $"Page '{page.Id}' is still busy; its previous lifecycle call has not completed.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // The retained callback failed; its outcome is observed on consumption
                // below and the page is idle again, so the new call may proceed.
            }
        }
        ConsumeCompleted(page, entry);
    }

    // Consumes a finished retained entry exactly once: the removal under the lock is the
    // single decision point, so the posted completion holding the same entry instance
    // becomes a no-op afterwards. The outcome is applied on the calling (UI) thread
    // before the page is driven again.
    private void ConsumeCompleted(IStudioPage page, OutstandingLifecycle entry)
    {
        LifecycleKind kind;
        lock (lifecycleGate)
        {
            if (!outstanding.TryGetValue(page, out var pending) || !ReferenceEquals(pending, entry))
                return; // Already consumed by the posted completion, or superseded.
            if (!pending.Callback.IsCompleted)
                return; // Still running; it stays retained.
            // Keep a disposal barrier in place while the outcome is applied. If this is a
            // successful late activation, ApplyLifecycleOutcome replaces this barrier with
            // the finalizing marker before releasing it.
            completionPages.Add(page);
            outstanding.Remove(page);
            kind = pending.Kind;
        }
        ApplyLifecycleOutcome(page, entry.Callback, kind);
    }

    // Runs one page lifecycle callback under the page bound. Returns false when the wait
    // timed out; the still-running callback is then retained (observed, blocking
    // reactivation and deferring disposal) instead of being dropped. A callback that
    // fails within the bound throws its own exception.
    private async Task<bool> TryPageLifecycleAsync(IStudioPage page, LifecycleKind kind,
        Func<Task> call, CancellationToken ct)
    {
        await WaitIfBusyAsync(page, ct).ConfigureAwait(true);
        var task = call();
        try
        {
            await task.WaitAsync(PageBound, ct).ConfigureAwait(true);
            return true;
        }
        catch (TimeoutException)
        {
            if (task.IsCompleted)
            {
                // The callback finished right at the boundary; report its actual outcome.
                await task.ConfigureAwait(true);
                return true;
            }
            RetainOutstanding(page, task, kind);
            return false;
        }
    }

    // Keeps ownership of a callback whose bounded wait timed out: it stays registered
    // until it actually completes, and its completion is marshaled back to the UI thread
    // so the bookkeeping and any deferred disposal run there. The posted completion
    // carries the entry instance as its operation identity, so a copy invalidated by an
    // earlier consumption or a newer retention does nothing.
    private void RetainOutstanding(IStudioPage page, Task task, LifecycleKind kind)
    {
        var entry = new OutstandingLifecycle(task, kind);
        lock (lifecycleGate)
        {
            outstanding[page] = entry;
        }
        _ = task.ContinueWith(_ =>
        {
            try { RunOnUi(() => OnLifecycleCompleted(page, entry)); }
            catch (Exception) { /* Teardown is best-effort; never fault the continuation. */ }
        }, TaskScheduler.Default);
    }

    private void RunOnUi(Action action)
    {
        var context = uiContext;
        if (context is not null)
        {
            try
            {
                context.Post(_ => action(), null);
                return;
            }
            catch (Exception)
            {
                // The UI thread can no longer take posts during teardown; run inline.
            }
        }
        action();
    }

    // Posted completion of a retained callback: consumes the entry exactly once when it
    // is still current - a copy whose entry was already consumed by a wait, or superseded
    // by a newer retention, is stale and does nothing - then applies the outcome on the
    // UI thread and finishes any disposal deferred behind the callback.
    private void OnLifecycleCompleted(IStudioPage page, OutstandingLifecycle entry)
    {
        // Posted and wait-driven consumption share the same identity check and disposal
        // barrier, so only one of them can apply this callback's outcome.
        ConsumeCompleted(page, entry);
    }

    // Applies a consumed callback's outcome exactly once: observes its failure, keeps the
    // activation bookkeeping consistent, routes a successful late activation through one
    // bounded shutdown deactivation, and finishes any disposal deferred behind the callback.
    private void ApplyLifecycleOutcome(IStudioPage page, Task task, LifecycleKind kind)
    {
        _ = task.Exception; // Never let a page failure surface as unobserved.
        var succeeded = !task.IsFaulted && !task.IsCanceled;
        var shutdown = WindowGoingAway || shutdownRequested;
        try
        {
            if (shutdown && !succeeded)
            {
                lock (lifecycleGate) lifecycleCleanupFailed = true;
            }
            if (ReferenceEquals(current?.Page, page))
                currentActive = kind == LifecycleKind.Activate && succeeded;
            if (shutdown && kind == LifecycleKind.Activate && succeeded)
            {
                // The activation completed after teardown took ownership. Pair it with one
                // bounded deactivation before allowing the deferred page/view disposal.
                _ = DeactivateForShutdownAsync(page);
            }
        }
        finally
        {
            lock (lifecycleGate) completionPages.Remove(page);
            TryFinishDisposal();
        }
    }

    // Consumes every already-finished retained entry before shutdown or disposal decides
    // whether any page is ready. Pending entries stay owned by their posted completion.
    private void ConsumeCompletedRetained()
    {
        KeyValuePair<IStudioPage, OutstandingLifecycle>[] completed;
        lock (lifecycleGate)
        {
            completed = outstanding.Where(pair => pair.Value.Callback.IsCompleted).ToArray();
        }
        foreach (var pair in completed)
            ConsumeCompleted(pair.Key, pair.Value);
    }

    private bool HasRetainedWork()
    {
        lock (lifecycleGate)
        {
            return lifecycleCleanupFailed || outstanding.Count != 0 ||
                completionPages.Count != 0 || finalizingPages.Count != 0;
        }
    }

    // Fail closed unless all retained outcomes are consumed, no late finalization is in
    // flight, and no retained/shutdown callback failed. This method never waits for a
    // pending callback, so the explicit-exit bound is not multiplied by the page count.
    private bool AccountForRetainedWork()
    {
        ConsumeCompletedRetained();
        lock (lifecycleGate)
        {
            return !lifecycleCleanupFailed && outstanding.Count == 0 &&
                completionPages.Count == 0 && finalizingPages.Count == 0;
        }
    }

    // Owns one shutdown deactivation per page across direct teardown, late retained
    // activation completion, explicit exit, and post-disposal completion. The finalizing
    // marker covers the await; on timeout the outstanding entry takes over that barrier.
    private async Task<bool> DeactivateForShutdownAsync(IStudioPage page)
    {
        var claimed = false;
        try
        {
            lock (lifecycleGate)
            {
                claimed = shutdownDeactivationStarted.Add(page);
                if (claimed) finalizingPages.Add(page);
            }
            if (ReferenceEquals(current?.Page, page))
                currentActive = false; // Pairing claimed; completion/exit cannot claim it again.
            if (!claimed)
                return false;

            var task = page.DeactivateAsync();
            try
            {
                await task.WaitAsync(PageBound).ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                if (!task.IsCompleted)
                {
                    RetainOutstanding(page, task, LifecycleKind.Deactivate);
                    return false;
                }
                // Finished at the boundary: observe its actual outcome instead of retaining
                // a completed callback or hiding a late fault.
                await task.ConfigureAwait(true);
            }
            return true;
        }
        catch
        {
            lock (lifecycleGate) lifecycleCleanupFailed = true;
            return false;
        }
        finally
        {
            if (claimed)
            {
                lock (lifecycleGate) finalizingPages.Remove(page);
            }
            try { TryFinishDisposal(); }
            catch { lock (lifecycleGate) lifecycleCleanupFailed = true; }
        }
    }

    // True once shutdown or disposal has begun; in-flight navigation must unwind
    // without touching controls or committing further state.
    private bool WindowGoingAway => disposed || IsDisposed || closing;

    // Deterministic outcome for a navigation that lost its lifetime race: cancellation
    // when the shutdown signal fired, otherwise a closed-navigation error.
    private void ThrowIfLifetimeEnded(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (WindowGoingAway)
            throw new InvalidOperationException("Shutdown is in progress; navigation is closed.");
    }

    // Test hooks.
    internal bool LanView => factory.LanView;
    public bool IsLanLive => factory.LanView && session is { Mode: ResearchMode.Live, State: StudioState.Running };
    internal StudioSession? Session => session;
    internal OverviewPage Overview => overview;
    internal NavigationRail Rail => rail;
    internal Panel ContentPanel => content;
    internal Control RootLayout => root;
    internal Control HeaderPanel => header;
    internal Control StatusPanel => status;
    internal Label StateLabel => stateLabel;
    internal Label DroppedLabel => droppedLabel;
    internal BadgeLabel ModeBadge => modeBadge;
    internal Button ThemeButton => themeButton;
    internal Button LanguageButton => languageButton;
    internal Button NavToggleButton => navToggleButton;
    internal Label TitleLabel => titleLabel;

    private void BuildLayout()
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        header.Controls.Add(titleLabel);
        header.Controls.Add(modeBadge);
        header.Controls.Add(navToggleButton);
        header.Controls.Add(themeButton);
        header.Controls.Add(languageButton);
        root.Controls.Add(header, 0, 0);

        var main = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Tag = StudioRoles.Background };
        main.Controls.Add(content);
        main.Controls.Add(rail);
        root.Controls.Add(main, 0, 1);

        status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        status.Controls.Add(stateLabel, 0, 0);
        status.Controls.Add(droppedLabel, 1, 0);
        root.Controls.Add(status, 0, 2);

        navToggleButton.Click += (_, _) =>
        {
            railUserToggled = true;
            rail.SetCollapsed(!rail.Collapsed);
            ApplyChromeText();
        };
        themeButton.Click += (_, _) => UpdateSettings(settings with
        {
            Theme = settings.Theme == StudioTheme.Dark ? StudioTheme.Light : StudioTheme.Dark,
        });
        languageButton.Click += (_, _) => UpdateSettings(settings with
        {
            Language = settings.Language == StudioLanguage.English ? StudioLanguage.Vietnamese : StudioLanguage.English,
        });
        rail.PageSelected += id => _ = NavigateFromUiAsync(id);
    }

    private async Task NavigateFromUiAsync(string pageId)
    {
        try
        {
            await NavigateAsync(pageId, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception)
        {
            if (IsDisposed || disposed || closing) return;
            stateLabel.Text = StudioText.Get(settings.Language, StudioKeys.NavFailed);
            stateLabel.ForeColor = palette.ToneError;
            stateLabel.AccessibleName = stateLabel.Text;
        }
    }

    private void OnSessionUpdated(StudioSnapshot snapshot)
    {
        if (IsDisposed || disposed) return;
        overview.ApplySnapshot(snapshot);
        ApplyChromeState(snapshot.State, snapshot.Dropped);
        SnapshotReceived?.Invoke(snapshot);
    }

    private void ApplyChromeState(StudioState state, long dropped)
    {
        lastState = state;
        lastDropped = dropped;
        var tone = state switch
        {
            StudioState.Running => StudioTone.Live,
            StudioState.Disconnected => StudioTone.Warning,
            StudioState.Unavailable or StudioState.Failed or StudioState.CleanupIncomplete => StudioTone.Error,
            _ => StudioTone.Neutral,
        };
        stateLabel.Text = StudioText.State(settings.Language, state);
        stateLabel.ForeColor = palette.ForTone(tone);
        stateLabel.AccessibleName = stateLabel.Text;
        ApplyDropped(dropped);
        modeBadge.SetTone(state switch
        {
            StudioState.Running => StudioTone.Live,
            StudioState.Unavailable or StudioState.Disconnected => StudioTone.Warning,
            StudioState.Failed or StudioState.CleanupIncomplete => StudioTone.Error,
            _ => StudioTone.Neutral,
        });
    }

    private void ApplyDropped(long dropped)
    {
        droppedLabel.Text = StudioText.Format(settings.Language, StudioKeys.StatusDropped, dropped);
        droppedLabel.ForeColor = dropped > 0 ? palette.ToneWarning : palette.TextMuted;
        droppedLabel.AccessibleName = droppedLabel.Text;
    }

    internal void UpdateSettings(StudioSettings next)
    {
        if (disposed) return;
        settings = next;
        ApplySettings(next);
        SettingsChanged?.Invoke(next);
    }

    private void ApplySettings(StudioSettings value)
    {
        palette = StudioPalette.For(value.Theme);
        StudioStyler.Apply(this, palette);
        Text = StudioText.Get(value.Language, StudioKeys.AppTitle);
        rail.SetLanguage(value.Language);
        overview.ApplySettings(value, order.Count, string.Join(", ", order.Select(p => p.Page.Id)));
        ApplyChromeText();
        ApplyChromeState(lastState, lastDropped);
    }

    private void ApplyChromeText()
    {
        var language = settings.Language;
        titleLabel.Text = StudioText.Get(language, StudioKeys.AppTitle);
        titleLabel.AccessibleName = titleLabel.Text;
        modeBadge.Text = StudioText.Mode(language, session?.Mode ?? ResearchMode.Synthetic);
        modeBadge.AccessibleName = modeBadge.Text;
        navToggleButton.Text = StudioText.Get(language,
            rail.Collapsed ? StudioKeys.NavExpand : StudioKeys.NavCollapse);
        navToggleButton.AccessibleName = navToggleButton.Text;
        themeButton.Text = $"{StudioText.Get(language, StudioKeys.Theme)}: {StudioText.Theme(language, settings.Theme)}";
        themeButton.AccessibleName = themeButton.Text;
        languageButton.Text = $"{StudioText.Get(language, StudioKeys.Language)}: {StudioText.Language(language, settings.Language)}";
        languageButton.AccessibleName = languageButton.Text;
    }
}
