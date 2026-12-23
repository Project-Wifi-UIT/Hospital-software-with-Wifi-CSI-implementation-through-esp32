using System.Collections.Immutable;
using System.Globalization;
using Csi.Research.Studio.Charts;

namespace Csi.Research.Studio;

/// <summary>
/// Live CSI monitor page. Renders the host's single snapshot feed through one
/// SignalChart plus honest readouts: missing values stay "n/a", sequence gaps are
/// counted, and no units, phase, activity, packet-rate or quality claims are guessed.
/// Prediction history is bounded and timestamped from actual model output only;
/// live samples clear on terminal states and everything resets on session replacement.
/// Hidden updates are bounded and rendered only on activation. Disposal detaches the feed.
/// </summary>
public sealed class MonitorPage : UserControl, IStudioPage
{
    public const string PageId = "monitor";
    internal const int MaxPredictionHistory = 64;
    private const int MaxPendingSignals = 128; // One StudioSession batch.
    private const int MinSurfaceWidth = 560;

    private readonly StudioWindow host;
    internal readonly RecordingControls Recording;
    private readonly TableLayoutPanel root = new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1,
        RowCount = 3,
        Margin = Padding.Empty,
        Padding = Padding.Empty,
        Tag = StudioRoles.Background,
    };
    private readonly FlowLayoutPanel header = new()
    {
        Dock = DockStyle.Fill,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight,
        WrapContents = true,
        Padding = new Padding(10, 6, 10, 6),
        Margin = Padding.Empty,
        Tag = StudioRoles.Surface,
    };
    private readonly BadgeLabel syntheticBadge = new() { Margin = new Padding(0, 4, 10, 4) };
    private readonly Label stateLabel = new()
    {
        AutoSize = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Margin = new Padding(0, 6, 0, 4),
        Tag = StudioRoles.Text,
    };
    private readonly SignalChart chart = new()
    {
        Width = MinSurfaceWidth,
        Dock = DockStyle.Fill,
        Margin = Padding.Empty,
    };
    private readonly FlowLayoutPanel info = new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(10, 6, 10, 6),
        Margin = Padding.Empty,
        Tag = StudioRoles.Background,
    };
    private readonly Label signalSection = SectionLabel();
    private readonly Label historySection = SectionLabel();
    private readonly ReadoutRow stateRow = new();
    private readonly ReadoutRow sessionRow = new();
    private readonly ReadoutRow signalsRow = new();
    private readonly ReadoutRow droppedRow = new();
    private readonly ReadoutRow gapsRow = new();
    private readonly ReadoutRow sequenceRow = new();
    private readonly ReadoutRow elapsedRow = new();
    private readonly ReadoutRow thresholdRow = new();
    private readonly ReadoutRow frameStateRow = new();
    private readonly ReadoutRow modelRow = new();
    private readonly Label[] linkDetails = [LinkLabel(), LinkLabel()];

    private static Label LinkLabel() => new()
    {
        AutoSize = true,
        Font = new Font("Consolas", 10f),
        Margin = new Padding(0, 2, 0, 6),
        Tag = StudioRoles.Text,
    };
    private readonly ListBox historyList = new()
    {
        Height = 88,
        HorizontalScrollbar = true,
        IntegralHeight = true,
        Font = new Font("Consolas", 9f),
        Margin = new Padding(0, 2, 0, 0),
        TabStop = true,
    };

    private StudioSettings settings;
    private StudioPalette palette;
    private StudioState state = StudioState.Idle;
    private Guid sessionId = Guid.Empty;
    private long dropped;
    private long totalGaps;
    private long lastSequence = -1;
    private int lastCount;
    private StudioSignal? lastSignal;
    private readonly Queue<StudioSignal> pendingSignals = new();
    private bool chartPending;
    private bool resetPending;
    private bool active;
    private bool subscribed;
    private bool disposed;
    private long historyVersion;
    private long renderedHistoryVersion;
    private StudioLanguage? renderedLanguage;
    private Guid renderedSession;
    private readonly List<PredictionEntry> history = [];
    private int resetCount;

    private readonly record struct PredictionEntry(long ElapsedUs, string Model, string FrameState);

    public string Id => PageId;
    public Control View => this;

    public MonitorPage(StudioWindow host, StudioSettings settings)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.Theme) || !Enum.IsDefined(settings.Language))
            throw new ArgumentException("Settings values must be defined enum members.", nameof(settings));
        this.settings = settings;
        palette = StudioPalette.For(settings.Theme);

        Margin = Padding.Empty;
        Tag = StudioRoles.Background;
        AccessibleName = T("Monitor");

        // Scroll the whole surface. A dock-filled table can clip its column
        // before the inner readouts or chart toolbar have any scroll range.
        AutoScroll = true;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        // Leave room for the toolbar, legend, axes and all four signal lanes.
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 420f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        header.Controls.Add(syntheticBadge);
        header.Controls.Add(stateLabel);
        Recording = new(host);
        UpdateRecording();
        root.Controls.Add(header, 0, 0);
        root.Controls.Add(chart, 0, 1);

        info.Controls.Add(signalSection);
        AddRow(stateRow); AddRow(sessionRow); AddRow(signalsRow); AddRow(droppedRow);
        AddRow(gapsRow); AddRow(sequenceRow); AddRow(elapsedRow); AddRow(thresholdRow);
        AddRow(frameStateRow); AddRow(modelRow);
        info.Controls.AddRange(linkDetails);
        info.Controls.Add(historySection);
        info.Controls.Add(historyList);
        root.Controls.Add(info, 0, 2);
        // A wrapped link can move the final list after the outer layout pass.
        void MeasureContent()
        {
            int bottom = info.Top + historyList.Bottom + historyList.Margin.Bottom + info.Padding.Bottom;
            if (bottom > 0 && AutoScrollMinSize.Height != bottom)
                AutoScrollMinSize = new Size(0, bottom);
        }
        info.Layout += (_, _) => MeasureContent();
        info.LocationChanged += (_, _) => MeasureContent();

        // FlowLayoutPanel does not honor Anchor stretching, so rows are sized to the
        // viewport explicitly; otherwise the value column collapses to about 1 px.
        ClientSizeChanged += (_, _) => ApplyRowWidths();
        DpiChangedAfterParent += (_, _) => ApplyRowWidths();

        chart.ApplySettings(settings);
        RenderAll();
        ApplyRowWidths();
        // The host starts on Overview and does not replay snapshots on navigation.
        Subscribe();
    }

    private void UpdateRecording()
    {
        Recording.UpdateState();
        if (!host.LanView && host.Session?.Mode == ResearchMode.Live)
        {
            if (Recording.Parent == null) header.Controls.Add(Recording);
        }
        else if (Recording.Parent != null)
            header.Controls.Remove(Recording);
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(disposed, this);
        active = true;
        UpdateRecording();
        // Apply settings changes deferred while hidden.
        settings = host.Settings;
        palette = StudioPalette.For(settings.Theme);
        chart.ApplySettings(settings);
        ApplyPalette(palette);
        if (chartPending)
        {
            if (resetPending) chart.ResetSeries();
            chart.Append(new StudioSnapshot(state, [.. pendingSignals], dropped));
            pendingSignals.Clear();
            chartPending = resetPending = false;
        }
        RenderAll();
        ApplyRowWidths();
        return Task.CompletedTask;
    }

    public async Task DeactivateAsync()
    {
        active = false;
        if (!await Recording.StopAsync()) throw new InvalidOperationException("Capture cleanup incomplete.");
    }

    private void Subscribe()
    {
        if (subscribed) return;
        host.SnapshotReceived += OnHostSnapshot;
        host.SettingsChanged += OnHostSettings;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed) return;
        host.SnapshotReceived -= OnHostSnapshot;
        host.SettingsChanged -= OnHostSettings;
        subscribed = false;
    }

    private void OnHostSnapshot(StudioSnapshot snapshot) => ApplySnapshot(snapshot);

    private void OnHostSettings(StudioSettings value) => ApplySettings(value);

    internal void ApplySettings(StudioSettings value)
    {
        if (disposed || !active) return;
        ArgumentNullException.ThrowIfNull(value);
        settings = value;
        UpdateRecording();
        palette = StudioPalette.For(value.Theme);
        chart.ApplySettings(value);
        ApplyPalette(palette);
        RenderAll();
        ApplyRowWidths();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && active && Recording.Stop.Enabled)
        {
            _ = Recording.StopAsync();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    internal void ApplySnapshot(StudioSnapshot snapshot)
    {
        if (disposed) return;
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.State == StudioState.Starting && snapshot.Signals.IsDefaultOrEmpty)
            ResetSession(Guid.Empty);
        DetectSessionReplacement(snapshot);

        if (state != snapshot.State && (active || snapshot.State != StudioState.Running))
            UpdateRecording();
        state = snapshot.State;
        dropped = snapshot.Dropped;
        ImmutableArray<StudioSignal> signals = snapshot.Signals;
        lastCount = signals.IsDefaultOrEmpty ? 0 : signals.Length;
        TrackGaps(signals);
        TrackPredictions(signals);
        if (!signals.IsDefaultOrEmpty)
            lastSignal = signals[^1];
        if (IsTerminal(state) || state == StudioState.Stopping && host.Session?.Mode == ResearchMode.Live)
        {
            ClearSamples();
            if (host.Session?.Mode == ResearchMode.Live)
            {
                history.Clear();
                historyVersion++;
                // A failed leave keeps the deactivated view mounted. Drop queued
                // and paused samples now, before waiting for another activation.
                pendingSignals.Clear();
                chartPending = resetPending = false;
                chart.Append(snapshot);
                RenderAll();
                return;
            }
        }

        // Keep observing the one host feed without drawing hidden samples.
        // A truncated backlog starts a fresh plot, never a fabricated gap.
        if (!active)
        {
            chartPending = true;
            if (state != StudioState.Running)
            {
                pendingSignals.Clear();
                resetPending = true;
            }
            else if (!signals.IsDefaultOrEmpty)
            {
                foreach (var signal in signals)
                {
                    if (pendingSignals.Count == MaxPendingSignals)
                    {
                        pendingSignals.Dequeue();
                        resetPending = true;
                    }
                    pendingSignals.Enqueue(signal);
                }
            }
            return;
        }
        chart.Append(snapshot);
        RenderAll();
    }

    // Session replacement resets the chart and every session-scoped accumulator so
    // data from two sessions is never mixed or presented as one continuous feed.
    private void DetectSessionReplacement(StudioSnapshot snapshot)
    {
        if (snapshot.Signals.IsDefaultOrEmpty) return;
        var incoming = snapshot.Signals[0].Session;
        if (incoming == Guid.Empty || incoming == sessionId) return;
        ResetSession(incoming);
    }

    private void ResetSession(Guid incoming)
    {
        if (sessionId == incoming) return;
        sessionId = incoming;
        resetCount++;
        if (active) chart.ResetSeries();
        else resetPending = true;
        totalGaps = 0;
        lastSequence = -1;
        lastSignal = null;
        history.Clear();
        historyVersion = 0;
        pendingSignals.Clear();
    }

    private void TrackGaps(ImmutableArray<StudioSignal> signals)
    {
        if (signals.IsDefaultOrEmpty) return;
        var first = signals[0];
        if (lastSequence >= 0 && first.Sequence > lastSequence + 1)
            totalGaps += first.Sequence - lastSequence - 1;
        for (var i = 1; i < signals.Length; i++)
            if (signals[i].Sequence > signals[i - 1].Sequence + 1)
                totalGaps += signals[i].Sequence - signals[i - 1].Sequence - 1;
        lastSequence = signals[^1].Sequence;
    }

    // Only actual model output enters the history; absent model values are never
    // fabricated. The list is bounded so a long-running session cannot grow memory.
    private void TrackPredictions(ImmutableArray<StudioSignal> signals)
    {
        if (signals.IsDefaultOrEmpty) return;
        foreach (var signal in signals)
        {
            if (string.IsNullOrEmpty(signal.Model)) continue;
            history.Add(new(signal.ElapsedUs, signal.Model, signal.State));
            if (history.Count > MaxPredictionHistory)
                history.RemoveAt(0);
            historyVersion++;
        }
    }

    private void ClearSamples()
    {
        lastSignal = null;
        lastCount = 0;
    }

    private static bool IsTerminal(StudioState value) =>
        value is StudioState.Unavailable or StudioState.Disconnected or StudioState.Failed
            or StudioState.Stopped or StudioState.CleanupIncomplete;

    private void ApplyPalette(StudioPalette next)
    {
        palette = next;
        BackColor = next.Background;
        stateLabel.ForeColor = next.Text;
        signalSection.ForeColor = next.Accent;
        historySection.ForeColor = next.Accent;
        foreach (var label in linkDetails) label.ForeColor = next.Text;
        historyList.BackColor = next.Surface;
        historyList.ForeColor = next.Text;
        syntheticBadge.ApplyPalette(next);
        foreach (var row in Rows()) row.ApplyPalette(next);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            Unsubscribe();
            _ = Recording.StopAsync();
            if (Recording.Parent == null) Recording.Dispose();
            pendingSignals.Clear();
            history.Clear();
        }
        base.Dispose(disposing);
    }

    // Test hooks.
    internal bool IsSubscribed => subscribed;
    internal bool IsActive => active;
    internal int ResetCount => resetCount;
    internal long TotalGaps => totalGaps;
    internal long DroppedTotal => dropped;
    internal int LastCount => lastCount;
    internal bool SamplesCleared => lastSignal is null;
    internal int PredictionHistoryCount => history.Count;
    internal Guid CurrentSessionId => sessionId;
    internal string StateText => stateRow.ValueText;
    internal string SessionText => sessionRow.ValueText;
    internal string SignalsText => signalsRow.ValueText;
    internal string DroppedText => droppedRow.ValueText;
    internal string GapsText => gapsRow.ValueText;
    internal string SequenceText => sequenceRow.ValueText;
    internal string ElapsedText => elapsedRow.ValueText;
    internal string ThresholdText => thresholdRow.ValueText;
    internal string FrameStateText => frameStateRow.ValueText;
    internal string ModelText => modelRow.ValueText;
    internal string LinksDetailText => string.Join(Environment.NewLine,
        linkDetails.Select(label => label.Text).Where(text => text.Length != 0));
    internal string StateLabelText => stateLabel.Text;
    internal string SyntheticBadgeText => syntheticBadge.Text;
    internal string HistorySectionText => historySection.Text;
    internal int HistoryListCount => historyList.Items.Count;
    internal string HistoryListItem(int index) => historyList.Items[index]?.ToString() ?? string.Empty;
    internal SignalChart Chart => chart;
    internal Control InfoPanel => info;
    internal Control HeaderPanel => header;

    private static Label SectionLabel() => new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Margin = new Padding(0, 10, 0, 4),
    };

    private void AddRow(ReadoutRow row)
    {
        row.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        info.Controls.Add(row);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (AutoScroll && DisplayRectangle.Height < AutoScrollMinSize.Height)
            AdjustFormScrollbars(true);
    }

    private void ApplyRowWidths()
    {
        var surfaceWidth = Math.Max(ClientSize.Width, LogicalToDeviceUnits(MinSurfaceWidth));
        root.MinimumSize = new Size(surfaceWidth, 0);
        var width = Math.Max(1, ClientSize.Width - info.Padding.Horizontal);
        foreach (var row in Rows())
            row.Width = width - row.Margin.Horizontal;
        historySection.MaximumSize = signalSection.MaximumSize = new Size(width, 0);
        foreach (var label in linkDetails) label.MaximumSize = new Size(width, 0);
        historyList.Width = width - historyList.Margin.Horizontal;
    }

    private IEnumerable<ReadoutRow> Rows()
    {
        yield return stateRow; yield return sessionRow; yield return signalsRow;
        yield return droppedRow; yield return gapsRow; yield return sequenceRow;
        yield return elapsedRow; yield return thresholdRow; yield return frameStateRow;
        yield return modelRow;
    }

    private CultureInfo Culture => StudioText.Culture(settings.Language);

    private string Na => T("NotAvailable");

    private void RenderAll()
    {
        AccessibleName = T("Monitor");
        var mode = host.Session?.Mode ?? ResearchMode.Synthetic;
        syntheticBadge.AccessibleName = syntheticBadge.Text = mode == ResearchMode.Synthetic
            ? T("Synthetic") : StudioText.Mode(settings.Language, mode);
        syntheticBadge.SetTone(StudioTone.Warning);
        signalSection.Text = T("LatestSignal");
        historySection.Text = T("PredictionHistory");
        historyList.AccessibleName = T("PredictionHistory");
        stateRow.SetCaption(T("State"));
        sessionRow.SetCaption(T("SessionId"));
        signalsRow.SetCaption(T("Signals"));
        droppedRow.SetCaption(T("Dropped"));
        gapsRow.SetCaption(T("Gaps"));
        sequenceRow.SetCaption(T("Sequence"));
        elapsedRow.SetCaption(T("Elapsed"));
        thresholdRow.SetCaption(T("Threshold"));
        frameStateRow.SetCaption(T("FrameState"));
        modelRow.SetCaption(T("Model"));
        RenderState();
        RenderCounts();
        RenderHistory();
        if (lastSignal is not null) RenderLatest(lastSignal);
        else ClearSampleRows();
    }

    private void RenderState()
    {
        var tone = state switch
        {
            StudioState.Running => StudioTone.Live,
            StudioState.Disconnected => StudioTone.Warning,
            StudioState.Unavailable or StudioState.Failed or StudioState.CleanupIncomplete => StudioTone.Error,
            _ => StudioTone.Neutral,
        };
        var text = StudioText.State(settings.Language, state);
        stateLabel.Text = text;
        stateLabel.AccessibleName = text;
        stateLabel.ForeColor = palette.ForTone(tone);
        stateRow.SetValue(text, tone);
        sessionRow.SetValue(sessionId == Guid.Empty
            ? Na
            : sessionId.ToString("N", Culture)[..12] + "…");
    }

    private void RenderCounts()
    {
        signalsRow.SetValue(lastCount.ToString("N0", Culture));
        droppedRow.SetValue(dropped.ToString("N0", Culture),
            dropped > 0 ? StudioTone.Warning : StudioTone.Neutral);
        gapsRow.SetValue(totalGaps.ToString("N0", Culture),
            totalGaps > 0 ? StudioTone.Warning : StudioTone.Neutral);
    }

    private void RenderLatest(StudioSignal signal)
    {
        sequenceRow.SetValue(signal.Sequence.ToString("N0", Culture));
        elapsedRow.SetValue((signal.ElapsedUs / 1_000_000d).ToString("0.000", Culture) + " s");
        // Threshold is shown only when the frame carries a finite value; never derived.
        thresholdRow.SetValue(signal.Threshold.HasValue && double.IsFinite(signal.Threshold.Value)
            ? signal.Threshold.Value.ToString("0.###", Culture)
            : Na);
        frameStateRow.SetValue(signal.State);
        modelRow.SetValue(string.IsNullOrEmpty(signal.Model) ? Na : signal.Model);
        // Each wire direction can be scrolled into view independently.
        for (int index = 0; index < linkDetails.Length; index++)
        {
            var label = linkDetails[index];
            label.Text = !signal.Links.IsDefaultOrEmpty && index < signal.Links.Length
                ? DescribeLink(signal.Links[index]) : index == 0 ? Na : string.Empty;
            label.AccessibleName = label.Text.Length == 0 ? string.Empty : T("Links") + ": " + label.Text;
            label.Visible = label.Text.Length != 0;
        }
    }

    // Only units present in the data contract are shown: rad (PhaseRad), dBm
    // (RssiDbm), seconds (ElapsedUs) and raw packet counts. Amplitude and spread
    // carry no unit claim. Missing values stay "n/a"; nothing is guessed.
    private string DescribeLink(LinkSample link)
    {
        var parts = new List<string>
        {
            $"{link.From} -> {link.To}",
            $"{T("Amplitude")} {Format(link.Amplitude)}",
            link.PhaseRad.HasValue && double.IsFinite(link.PhaseRad.Value)
                ? $"{T("Phase")} {link.PhaseRad.Value.ToString("0.###", Culture)} rad"
                : $"{T("Phase")} {Na}",
            link.RssiDbm.HasValue && double.IsFinite(link.RssiDbm.Value)
                ? $"rssi {link.RssiDbm.Value.ToString("0.###", Culture)} dBm"
                : $"rssi {Na}",
            $"{T("Spread")} {Format(link.Spread)}",
            $"{T("Packets")} {link.Packets.ToString("N0", Culture)}",
        };
        return string.Join("  ", parts);
    }

    private string Format(double? value) => value.HasValue && double.IsFinite(value.Value)
        ? value.Value.ToString("0.###", Culture)
        : Na;

    private void RenderHistory()
    {
        var sameSession = renderedSession == sessionId;
        if (sameSession && renderedHistoryVersion == historyVersion && renderedLanguage == settings.Language)
            return;
        // Newest first. Keep the same records in view unless following the head.
        int added = sameSession ? (int)Math.Min(MaxPredictionHistory, historyVersion - renderedHistoryVersion) : 0;
        int selected = sameSession && renderedHistoryVersion > 0 ? historyList.SelectedIndex : -1;
        int top = sameSession ? historyList.TopIndex : 0;
        renderedSession = sessionId;
        renderedLanguage = settings.Language;
        renderedHistoryVersion = historyVersion;
        historyList.BeginUpdate();
        try
        {
            historyList.Items.Clear();
            // Newest first; the bounded list keeps at most MaxPredictionHistory entries.
            for (var i = history.Count - 1; i >= 0; i--)
            {
                var entry = history[i];
                historyList.Items.Add(string.Format(Culture, "[{0}]  {1}  {2}",
                    (entry.ElapsedUs / 1_000_000d).ToString("0.000", Culture),
                    entry.Model, entry.FrameState));
            }
            if (historyList.Items.Count == 0)
                historyList.Items.Add(T("NoPredictions"));
            if (selected >= 0 && selected + added < history.Count)
                historyList.SelectedIndex = selected + added;
            historyList.TopIndex = top > 0 ? Math.Min(top + added, historyList.Items.Count - 1) : 0;
        }
        finally
        {
            historyList.EndUpdate();
        }
    }

    private void ClearSampleRows()
    {
        sequenceRow.SetValue(Na);
        elapsedRow.SetValue(Na);
        thresholdRow.SetValue(Na);
        frameStateRow.SetValue(Na);
        modelRow.SetValue(Na);
        foreach (var label in linkDetails)
        {
            label.Text = label.AccessibleName = string.Empty;
            label.Visible = false;
        }
    }

    private string T(string key)
    {
        var (en, vi) = key switch
        {
            "Monitor" => ("Monitor", "Giám sát"),
            "Synthetic" => ("SYNTHETIC", "MÔ PHỎNG"),
            "LatestSignal" => ("Latest signal", "Tín hiệu gần nhất"),
            "PredictionHistory" => ("Prediction history (bounded)", "Lịch sử dự đoán (giới hạn)"),
            "State" => ("State", "Trạng thái"),
            "SessionId" => ("Session", "Phiên"),
            "Signals" => ("Signals in update", "Tín hiệu trong cập nhật"),
            "Dropped" => ("Dropped (total)", "Đã rơi (tổng)"),
            "Gaps" => ("Sequence gaps", "Khoảng trống chuỗi"),
            "Sequence" => ("Last sequence", "Chuỗi cuối"),
            "Elapsed" => ("Last elapsed", "Thời gian cuối"),
            "Threshold" => ("Threshold", "Ngưỡng"),
            "FrameState" => ("Frame state", "Trạng thái khung"),
            "Model" => ("Model", "Mô hình"),
            "Links" => ("Links", "Liên kết"),
            "NotAvailable" => ("n/a", "N/A"),
            "NoPredictions" => ("No model output recorded", "Chưa ghi nhận đầu ra mô hình"),
            "Amplitude" => ("amp", "biên độ"),
            "Phase" => ("phase", "pha"),
            "Spread" => ("spread", "độ phân tán"),
            "Packets" => ("pkts", "gói"),
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        return settings.Language == StudioLanguage.Vietnamese ? vi : en;
    }
}
