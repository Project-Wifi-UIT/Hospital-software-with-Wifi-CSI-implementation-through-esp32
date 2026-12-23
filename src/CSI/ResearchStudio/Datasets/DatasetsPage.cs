using System.Globalization;

namespace Csi.Research.Studio.Datasets;

/// <summary>
/// Dataset management page (CSI 23): dataset tables, search, filtering, label
/// distribution charts, recording metadata, session details, quality indicators,
/// dataset comparison and export dialogs, all against an injected
/// <see cref="IDatasetsAdapter"/>. UI-thread only. The host binds the adapter and
/// forwards <see cref="StudioWindow.SettingsChanged"/> through
/// <see cref="ApplySettings"/>; this page never touches a backend, store or file.
///
/// Protocol invariants (Datasets/Protocol.md) enforced here: reads follow explicit
/// user actions, with periodic revalidation while the catalog is displayed;
/// selections carry the exact listed id and version pair; the
/// catalog is a bounded client-side assembly of independent list snapshots; every
/// read is stale-suppressed by an epoch and cancellable; writes require separate
/// scoped confirmations, are never auto-retried, block every other action while in
/// flight, and clear stale details until an explicit refresh.
/// </summary>
public sealed partial class DatasetsPage : UserControl, IStudioPage
{
    public const string PageId = "datasets";
    public static string EnglishName => "Datasets";
    public static string VietnameseName => "Bộ dữ liệu";

    private const int ListLimit = 8;        // Protocol: list limit 1..8.
    private const int DetailsLimit = 4;    // Protocol: details limit 1..4 (all splits).
    private const int MaxStudies = 256;    // Protocol: total counts all studies, bounded.
    private const int MaxListPasses = MaxStudies / ListLimit;  // Bounded enumeration whatever the adapter says.

    public string Id => PageId;
    public Control View => this;

    private IDatasetsAdapter? adapter;
    private StudioSettings settings = new();
    private CancellationToken activation = CancellationToken.None;
    private bool active;
    private int epoch;                        // Stale reply suppression across reads and writes.
    private CancellationTokenSource? work;     // Current read pipeline (catalog or details).
    private CancellationTokenSource? write;   // Current write (export or withdrawal).
    private bool pendingRead, busyWriting, updatingTable;
    private CancellationTokenRegistration cancellation;
    private DatasetInfo? baseline;
    private string searchTerm = "";
    private bool updatingFilters;
    private readonly List<DatasetInfo> catalog = [];
    private bool catalogLoaded;
    private const int CatalogLifetimeMs = 6000;
    private long validUntil;
    private CancellationTokenSource? catalogLease;
    private string stateFilterValue = "all";  // "all" or a protocol state.
    private bool exportableOnlyValue;
    private ConfirmPanel openPanel;
    private int viewPage;
    private DatasetSelection? selected;      // Exact pair captured from the listed row.
    private DatasetInfo? details;            // Verified reply for the selected pair.
    private string status = "idle";

    private bool Available => active && !activation.IsCancellationRequested && adapter != null && !busyWriting &&
        (catalog.Count == 0 || Environment.TickCount64 < validUntil);

    /// <summary>UI-thread notification. Null revokes the previous scope, including on detach.</summary>
    public event EventHandler? SelectionChanged;
    public DatasetInfo? VerifiedSelection => Available && details is { State: "verified" } ? details : null;

    /// <summary>Host revocation. Discard every snapshot and require a new manual list.</summary>
    public void InvalidateSelection()
    {
        status = busyWriting || status == "uncertain" ? "uncertain" : "invalid";
        CancelAll();
        InvalidateCatalog();
        RefreshState();
    }

    public DatasetsPage(IDatasetsAdapter? datasetsAdapter = null, StudioSettings? initial = null)
    {
        InitializeLayout();
        load.Click += async (_, _) => await LoadCatalogAsync();
        cancel.Click += (_, _) =>
        {
            InvalidateSelection();
            if (status != "uncertain") status = "cancelled";
            RefreshState();
        };
        compare.Click += (_, _) =>
        {
            baseline = baseline == null ? VerifiedSelection : null;
            RenderDetails();
            RefreshState();
        };
        searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplySearch(); }
        };
        applySearch.Click += (_, _) => ApplySearch();
        stateFilterBox.SelectedIndexChanged += (_, _) =>
        {
            if (updatingFilters) return;
            stateFilterValue = FilterKey(stateFilterBox.SelectedIndex);
            OnFilterChanged();
        };
        exportableBox.CheckedChanged += (_, _) =>
        {
            exportableOnlyValue = exportableBox.Checked;
            OnFilterChanged();
        };
        studies.SelectedIndexChanged += (_, _) => OnStudyPicked();
        prevPage.Click += (_, _) => TurnPage(-1);
        nextPage.Click += (_, _) => TurnPage(1);
        closeDetails.Click += (_, _) => { ClearSelection(true); RefreshState(); };
        openExport.Click += (_, _) => TogglePanel(ConfirmPanel.Export);
        openWithdraw.Click += (_, _) => TogglePanel(ConfirmPanel.Withdraw);
        exportNow.Click += async (_, _) => await RunWriteAsync(ConfirmPanel.Export);
        withdrawNow.Click += async (_, _) => await RunWriteAsync(ConfirmPanel.Withdraw);
        dismiss.Click += (_, _) => TogglePanel(ConfirmPanel.None);
        exportConfirm.CheckedChanged += (_, _) => RefreshCommands();
        withdrawConfirm.CheckedChanged += (_, _) => RefreshCommands();
        Bind(datasetsAdapter);
        ApplySettings(initial ?? new());
    }

    /// <summary>Host wiring point: replaces the adapter and resets all page state.</summary>
    public void Bind(IDatasetsAdapter? value)
    {
        adapter = value;
        InvalidateSelection();
        if (status != "uncertain") status = "idle";
        RefreshState();
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (active) Deactivate();
        activation = ct;
        active = true;
        // Marshal cancellation to this page even when no read is in progress.
        if (ct.CanBeCanceled)
        {
            _ = Handle;
            cancellation = ct.Register(() =>
            {
                try
                {
                    BeginInvoke(() =>
                    {
                        if (!IsDisposed && active && activation == ct) InvalidateSelection();
                    });
                }
                catch (InvalidOperationException) { } // Handle already destroyed.
            });
        }
        RefreshState();
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        Deactivate();
        return Task.CompletedTask;
    }

    private void Deactivate()
    {
        active = false;
        cancellation.Dispose();
        InvalidateSelection();
        if (status != "uncertain") status = "idle";
        RefreshState();
    }

    public void ApplySettings(StudioSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        settings = value;
        ResetConfirmation();
        ApplyTexts();
        RefreshTable();
        RenderDetails();
        RefreshState();
    }

    /// <summary>Current status key (translated onto the message line). Test surface.</summary>
    public string StatusKey => status;
    /// <summary>Studies currently held from the last completed enumeration. Test surface.</summary>
    public int CatalogCount => catalog.Count;

    private CultureInfo Culture => CultureInfo.GetCultureInfo(
        settings.Language == StudioLanguage.Vietnamese ? "vi-VN" : "en-US");

    // ----- reads: catalog enumeration and details -----

    private async Task LoadCatalogAsync()
    {
        if (!Available || pendingRead) return;
        var (op, source) = BeginRead();
        pendingRead = true;
        status = "loading";
        InvalidateCatalog();
        RefreshState();
        validUntil = Environment.TickCount64 + CatalogLifetimeMs;
        source.CancelAfter(CatalogLifetimeMs);
        var fetched = new List<DatasetInfo>();
        int? expected = null;
        try
        {
            int offset = 0;
            for (int pass = 0; pass < MaxListPasses; pass++)
            {
                source.Token.ThrowIfCancellationRequested();
                var page = await adapter!.ListAsync(offset, ListLimit, source.Token).WaitAsync(source.Token);
                if (op != epoch) return;
                source.Token.ThrowIfCancellationRequested();
                expected ??= page.Total;
                // Pages are independent snapshots. Reject visible drift, never merge duplicates.
                if (page.Total is < 0 or > MaxStudies || page.Total != expected ||
                    page.Items.Count != Math.Min(ListLimit, page.Total - offset))
                    throw new BackendException("protocol_error");
                foreach (var item in page.Items)
                {
                    if (fetched.Count > 0 && string.CompareOrdinal(fetched[^1].Selection.Id, item.Selection.Id) >= 0)
                        throw new BackendException("protocol_error");
                    fetched.Add(item);
                }
                offset += page.Items.Count;
                if (offset == expected) break;
            }
            if (Environment.TickCount64 >= validUntil) throw new TimeoutException();
            catalog.AddRange(fetched);
            catalogLoaded = true;
            if (catalog.Count > 0)
                _ = WatchCatalogAsync(adapter!, catalogLease = CancellationTokenSource.CreateLinkedTokenSource(activation));
            viewPage = 0;
            status = catalog.Count == 0 ? "empty" : "ready";
            RefreshTable();
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            if (op != epoch) return;
            status = active ? "cancelled" : "idle";
            InvalidateCatalog();
        }
        catch (BackendException error)
        {
            if (op != epoch) return;
            status = MapReadReply(error.Code);
            InvalidateCatalog();
        }
        catch (Exception)
        {
            if (op != epoch) return;
            status = "failed";
            InvalidateCatalog();
        }
        finally
        {
            if (work == source) { work = null; pendingRead = false; }
            source.Dispose();
            if (op == epoch) RefreshState();
        }
    }

    private static bool SameStudy(DatasetInfo current, DatasetInfo listed) =>
        current.Selection == listed.Selection && current.State == listed.State &&
        current.Export == listed.Export && current.DaysLeft == listed.DaysLeft &&
        current.Total == listed.Total && current.Sessions.SequenceEqual(listed.Sessions);

    // A list includes every split, permission and count shown in details and
    // comparison. Renew only after checking every page, including hidden rows.
    // Selection, filters and slow responses never extend the previous deadline.
    private async Task WatchCatalogAsync(IDatasetsAdapter owner, CancellationTokenSource lease)
    {
        try
        {
            while (catalogLease == lease)
            {
                long remaining = validUntil - Environment.TickCount64;
                if (remaining <= 0) return;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lease.Token);
                deadline.CancelAfter(TimeSpan.FromMilliseconds(remaining));
                var ct = deadline.Token;
                await Task.Delay(2000, ct);
                long started = Environment.TickCount64;
                for (int offset = 0; offset < catalog.Count; offset += ListLimit)
                {
                    ct.ThrowIfCancellationRequested();
                    var page = await owner.ListAsync(offset, ListLimit, ct).WaitAsync(ct);
                    if (catalogLease != lease || ct.IsCancellationRequested || Environment.TickCount64 >= validUntil ||
                        page.Total != catalog.Count || page.Items.Count != Math.Min(ListLimit, catalog.Count - offset))
                        return;
                    for (int i = 0; i < page.Items.Count; i++)
                        if (!SameStudy(page.Items[i], catalog[offset + i])) return;
                }
                validUntil = started + CatalogLifetimeMs;
            }
        }
        catch (Exception) { /* No partial renewals or retries after failed verification. */ }
        finally
        {
            if (catalogLease == lease)
            {
                catalogLease = null;
                InvalidateSelection();
                status = "expired";
                RefreshState();
            }
            lease.Dispose();
        }
    }

    private void StopWatching()
    {
        var previous = catalogLease;
        catalogLease = null;
        previous?.Cancel();
    }

    private void InvalidateCatalog()
    {
        StopWatching();
        baseline = null;
        catalog.Clear();
        catalogLoaded = false;
        viewPage = 0;
        ClearSelection(false);
        RefreshTable();
    }

    private void ApplySearch()
    {
        searchTerm = searchBox.Text.Trim();
        OnFilterChanged();
    }

    private void OnFilterChanged()
    {
        if (busyWriting || pendingRead) return;
        ++epoch;
        CancelRead();
        if (catalogLoaded) status = "ready";
        viewPage = 0;
        ClearSelection(false);
        RefreshTable();
        RefreshState();
    }

    private void TurnPage(int delta)
    {
        int next = Math.Clamp(viewPage + delta, 0, LastViewPage());
        if (next == viewPage) return;
        ++epoch;
        CancelRead();
        status = "ready";
        viewPage = next;
        ClearSelection(false);
        RefreshTable();
        RefreshState();
    }

    private void OnStudyPicked()
    {
        if (updatingTable || !Available || pendingRead) return;
        if (studies.SelectedItems.Count == 0)
        {
            ++epoch;
            CancelRead();
            ClearSelection(false);
            status = "ready";
            RefreshState();
            return;
        }
        if (studies.SelectedItems[0].Tag is not DatasetInfo listed) return;
        if (selected == listed.Selection && details != null) return;
        _ = LoadDetailsAsync(listed);
    }

    private async Task LoadDetailsAsync(DatasetInfo listed)
    {
        if (!Available) return;
        var (op, source) = BeginRead();
        // The exact listed pair is the verified selection version for every later call.
        ClearSelection(false);
        selected = listed.Selection;
        status = "details";
        RefreshState();
        try
        {
            // A synchronous rejection can clear the table. Leave the native
            // selection notification before removing the selected ListViewItem.
            await Task.Yield();
            if (op != epoch) return;
            source.Token.ThrowIfCancellationRequested();
            var info = await adapter!.DetailsAsync(listed.Selection, 0, DetailsLimit, source.Token);
            if (op != epoch) return;
            source.Token.ThrowIfCancellationRequested();
            if (!Available || !SameStudy(info, listed))
                throw new BackendException("protocol_error");
            details = info;
            status = "ready";
            RenderDetails();
            if (VerifiedSelection != null) SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error)
        {
            if (op != epoch) return;
            status = error switch
            {
                BackendException backend => MapReadReply(backend.Code),
                OperationCanceledException => "cancelled",
                _ => "failed"
            };
            InvalidateCatalog();
        }
        finally
        {
            if (work == source) work = null;
            source.Dispose();
            if (op == epoch) RefreshState();
        }
    }

    private async Task RunWriteAsync(ConfirmPanel panel)
    {
        bool withdraw = panel == ConfirmPanel.Withdraw;
        if (!Available || work != null || panel != openPanel || details == null ||
            selected != details.Selection || !(withdraw ? withdrawConfirm.Checked :
                exportConfirm.Checked && VerifiedSelection is { Export: true })) return;

        var target = selected;
        var owner = adapter!;
        var op = ++epoch;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(activation);
        write = source;
        busyWriting = true;
        status = "writing";
        // Revoke derived access and consume consent before dispatch, including synchronous failures.
        InvalidateCatalog();
        RefreshState();
        ScrollControlIntoView(message);
        try
        {
            if (op != epoch) return;
            source.Token.ThrowIfCancellationRequested();
            var reply = withdraw
                ? await owner.WithdrawAsync(target, confirmEntireStudy: true, source.Token)
                : await owner.ExportAsync(target, confirmSummary: true, source.Token);
            if (op != epoch) return;
            status = source.IsCancellationRequested ? "uncertain" :
                reply.Ok ? (withdraw ? "withdrawn" : "exported") : MapWriteReply(reply.Code);
        }
        catch (Exception)
        {
            if (op == epoch) status = "uncertain";
        }
        finally
        {
            if (write == source)
            {
                write = null;
                busyWriting = false;
                RefreshState();
                ScrollControlIntoView(message);
            }
        }
    }

    private static string MapWriteReply(string code) => code switch
    {
        "denied" => "denied",
        "busy" or "study_busy" => "busy",
        "expired" or "withdrawn" => "revoked",
        "invalid_request" => "invalid",
        _ => "uncertain"
    };

    private static string MapReadReply(string code) => code switch
    {
        "study_busy" or "busy" => "busy",
        "expired" or "withdrawn" or "denied" => "revoked",
        "invalid_request" or "protocol_error" => "invalid",
        "cancelled" => "cancelled",
        _ => "failed"
    };

    private static string FilterKey(int index) => index switch
    {
        1 => "verified", 2 => "unreviewed", 3 => "denied", 4 => "expired", 5 => "withdrawn",
        _ => "all"
    };

    // ----- shared plumbing -----

    private (int Op, CancellationTokenSource Source) BeginRead()
    {
        var op = ++epoch;
        CancelRead();
        var source = CancellationTokenSource.CreateLinkedTokenSource(activation);
        work = source;
        return (op, source);
    }

    private void CancelRead()
    {
        work?.Cancel();
        work = null;
        pendingRead = false;
    }

    private void CancelAll()
    {
        ++epoch;
        CancelRead();
        write?.Cancel();
        write = null;
        busyWriting = false;
        pendingRead = false;
    }

    private void ClearSelection(bool clearTable)
    {
        bool notify = details is { State: "verified" };
        selected = null;
        details = null;
        ResetConfirmation();
        if (clearTable && studies.SelectedItems.Count > 0)
        {
            updatingTable = true;
            try { studies.SelectedItems.Clear(); }
            finally { updatingTable = false; }
        }
        RenderDetails();
        if (notify) SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ResetConfirmation()
    {
        openPanel = ConfirmPanel.None;
        exportConfirm.Checked = withdrawConfirm.Checked = false;
    }

    private void TogglePanel(ConfirmPanel panel)
    {
        if (!Available || details == null || work != null) return;
        if (panel == ConfirmPanel.Export && VerifiedSelection is not { Export: true }) return;
        var next = panel == openPanel ? ConfirmPanel.None : panel;
        ResetConfirmation();
        openPanel = next;
        RefreshState();
        if (next == ConfirmPanel.None) (openExport.Enabled ? openExport : openWithdraw).Select();
        else scope.Select();
    }

    private enum ConfirmPanel { None, Export, Withdraw }

    // ----- view data -----

    private bool Matches(DatasetInfo info)
    {
        if (stateFilterValue != "all" && info.State != stateFilterValue) return false;
        if (exportableOnlyValue && !(info.State == "verified" && info.Export)) return false;
        return searchTerm.Length == 0 ||
            info.Selection.Id.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ||
            info.Selection.Version.Contains(searchTerm, StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<DatasetInfo> VisibleStudies()
    {
        if (!catalogLoaded) return [];
        return catalog.Where(Matches).ToList();
    }

    private int LastViewPage()
    {
        int count = VisibleStudies().Count;
        return Math.Max(0, (count + ListLimit - 1) / ListLimit - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            active = false;
            cancellation.Dispose();
            StopWatching();
            CancelAll();
            if (details is { State: "verified" })
            {
                details = null;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        base.Dispose(disposing);
    }
}
