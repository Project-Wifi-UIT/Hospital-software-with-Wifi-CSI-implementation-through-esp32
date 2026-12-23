using System.Collections.Immutable;
using System.Globalization;

namespace Csi.Research.Studio;

// Built-in overview page. Renders real session snapshots, current settings and page
// registration. Sample readouts clear on terminal states so stale values are never
// presented as live; dropped frames and sequence gaps stay visible as lifetime counts.
internal sealed class OverviewPage : UserControl, IStudioPage, IStudioThemed
{
    public const string PageId = "overview";
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(2);

    private readonly FlowLayoutPanel body = new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoScroll = true,
        Padding = new Padding(8, 0, 8, 0),
        Tag = StudioRoles.Background,
    };
    private readonly Label heading = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 19f, FontStyle.Bold),
        Margin = new Padding(0, 0, 0, 10),
    };
    private readonly Label sessionSection = SectionLabel();
    private readonly Label signalSection = SectionLabel();
    private readonly ReadoutRow stateRow = new();
    private readonly ReadoutRow modeRow = new();
    private readonly ReadoutRow themeRow = new();
    private readonly ReadoutRow languageRow = new();
    private readonly ReadoutRow pagesRow = new();
    private readonly ReadoutRow freshnessRow = new();
    private readonly ReadoutRow signalsRow = new();
    private readonly ReadoutRow droppedRow = new();
    private readonly ReadoutRow gapsRow = new();
    private readonly ReadoutRow sequenceRow = new();
    private readonly ReadoutRow elapsedRow = new();
    private readonly ReadoutRow linksRow = new();
    private readonly ReadoutRow thresholdRow = new();
    private readonly ReadoutRow frameStateRow = new();
    private readonly ReadoutRow modelRow = new();
    private readonly Label[] linkDetails = [LinkLabel(), LinkLabel()];

    private static Label LinkLabel() => new()
    {
        AutoSize = true,
        Font = new Font("Consolas", 10f),
        Margin = new Padding(0, 2, 0, 6),
    };
    private readonly System.Windows.Forms.Timer freshnessTimer = new() { Interval = 500 };

    private StudioPalette palette = StudioPalette.Dark;
    private StudioSettings settings = new();
    private StudioState state = StudioState.Idle;
    private ResearchMode mode = ResearchMode.Synthetic;
    private int pageCount = 1;
    private string pageIds = PageId;
    private long lastSignalTick = -1;
    private long lastSequence = -1;
    private StudioSignal? lastSignal;
    private long totalGaps;
    private long dropped;
    private int lastCount;
    private bool samplesCleared = true;
    private bool active = true; // The window hosts this page at construction.
    private bool disposed;

    public string Id => PageId;
    public Control View => this;
    public bool IsActive => active;

    public OverviewPage()
    {
        Margin = Padding.Empty;
        body.Controls.Add(heading);
        body.Controls.Add(sessionSection);
        AddRow(stateRow); AddRow(modeRow); AddRow(themeRow); AddRow(languageRow);
        AddRow(pagesRow); AddRow(freshnessRow); AddRow(signalsRow); AddRow(droppedRow); AddRow(gapsRow);
        body.Controls.Add(signalSection);
        AddRow(sequenceRow); AddRow(elapsedRow); AddRow(linksRow);
        body.Controls.AddRange(linkDetails);
        AddRow(thresholdRow); AddRow(frameStateRow); AddRow(modelRow);
        Controls.Add(body);
        // FlowLayoutPanel does not honor Anchor stretching, so rows are sized to the
        // viewport explicitly; otherwise the value column collapses to about 1 px.
        body.Resize += (_, _) => ApplyRowWidths();
        body.Layout += (_, _) => ApplyRowWidths();
        freshnessTimer.Tick += (_, _) => RenderFreshness();
        RenderAll();
        ApplyRowWidths();
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        active = true;
        RenderAll();
        ApplyRowWidths();
        UpdateTimer();
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        active = false;
        freshnessTimer.Stop();
        return Task.CompletedTask;
    }

    public void ApplySettings(StudioSettings value, int registeredCount, string registeredIds)
    {
        settings = value;
        pageCount = registeredCount;
        pageIds = registeredIds;
        RenderAll();
    }

    public void SetMode(ResearchMode value)
    {
        ClearSamples();
        lastSignalTick = -1;
        lastSequence = -1;
        totalGaps = 0;
        mode = value;
        RenderState();
    }

    public void ApplySnapshot(StudioSnapshot snapshot)
    {
        if (disposed) return;
        state = snapshot.State;
        dropped = snapshot.Dropped;
        ImmutableArray<StudioSignal> signals = snapshot.Signals;
        lastCount = signals.Length;
        StudioSignal? fresh = null;
        if (signals.Length > 0)
        {
            var first = signals[0];
            if (lastSequence >= 0 && first.Sequence > lastSequence + 1)
                totalGaps += first.Sequence - lastSequence - 1;
            for (var i = 1; i < signals.Length; i++)
                if (signals[i].Sequence > signals[i - 1].Sequence + 1)
                    totalGaps += signals[i].Sequence - signals[i - 1].Sequence - 1;
            var last = signals[^1];
            lastSequence = last.Sequence;
            lastSignal = last;
            samplesCleared = false;
            lastSignalTick = Environment.TickCount64;
            fresh = last;
        }
        if (IsTerminal(state)) ClearSamples();
        // While detached the page only caches state; ActivateAsync re-renders everything,
        // so hidden controls are never updated with samples nobody can see.
        if (!active) return;
        if (fresh is not null && !IsTerminal(state)) RenderLatest(fresh);
        RenderState();
        RenderCounts();
        RenderFreshness();
        UpdateTimer();
    }

    // Window-driven state changes (stopping, cleanup incomplete) that arrive without a snapshot.
    public void ApplyState(StudioState next)
    {
        if (disposed) return;
        state = next;
        if (IsTerminal(next)) ClearSamples();
        // A page that is still hosted remains visible and accessible even while
        // deactivated during shutdown teardown, so terminal state must clear and
        // render there; only a detached page caches and re-renders on activation.
        if (!MustRender) return;
        RenderState();
        RenderFreshness();
        UpdateTimer();
    }

    public void ApplyPalette(StudioPalette next)
    {
        palette = next;
        BackColor = next.Background;
        heading.ForeColor = next.Text;
        sessionSection.ForeColor = next.Accent;
        signalSection.ForeColor = next.Accent;
        foreach (var label in linkDetails) label.ForeColor = next.Text;
        foreach (var row in Rows()) row.ApplyPalette(next);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            freshnessTimer.Stop();
            freshnessTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    // Test hooks.
    internal Control DiagnosticsFirstRow => stateRow;
    internal ReadoutRow FirstRow => stateRow;
    internal Control BodyPanel => body;
    internal Color HeadingForeColor => heading.ForeColor;
    internal string LinksDetailAccessibleName => string.Join(Environment.NewLine,
        linkDetails.Select(label => label.AccessibleName).Where(text => !string.IsNullOrEmpty(text)));
    internal string StateText => stateRow.ValueText;
    internal string ModeText => modeRow.ValueText;
    internal string ThemeText => themeRow.ValueText;
    internal string LanguageText => languageRow.ValueText;
    internal string PagesText => pagesRow.ValueText;
    internal string FreshnessText => freshnessRow.ValueText;
    internal StudioTone FreshnessTone => freshnessRow.Tone;
    internal string SignalsText => signalsRow.ValueText;
    internal string DroppedText => droppedRow.ValueText;
    internal StudioTone DroppedTone => droppedRow.Tone;
    internal string GapsText => gapsRow.ValueText;
    internal StudioTone GapsTone => gapsRow.Tone;
    internal string SequenceText => sequenceRow.ValueText;
    internal string ElapsedText => elapsedRow.ValueText;
    internal string LinksText => linksRow.ValueText;
    internal string LinksDetailText => string.Join(Environment.NewLine,
        linkDetails.Select(label => label.Text).Where(text => text.Length != 0));
    internal string ThresholdText => thresholdRow.ValueText;
    internal string FrameStateText => frameStateRow.ValueText;
    internal string ModelText => modelRow.ValueText;
    internal long TotalGaps => totalGaps;
    internal long DroppedTotal => dropped;
    internal int LastCount => lastCount;
    internal bool SamplesCleared => samplesCleared;

    private static Label SectionLabel() => new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
        Margin = new Padding(0, 10, 0, 4),
    };

    private void AddRow(ReadoutRow row)
    {
        row.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        body.Controls.Add(row);
        ApplyRowWidths();
    }

    // Sizes every readout row to the body viewport (FlowLayoutPanel ignores Anchor
    // stretching, so without this the value column collapses to about 1 px).
    private void ApplyRowWidths()
    {
        var width = body.ClientSize.Width - body.Padding.Horizontal;
        if (width <= 0) return;
        foreach (var label in linkDetails) label.MaximumSize = new Size(width, 0);
        foreach (var row in Rows())
            row.Width = width - row.Margin.Horizontal;
    }

    private IEnumerable<ReadoutRow> Rows()
    {
        yield return stateRow; yield return modeRow; yield return themeRow; yield return languageRow;
        yield return pagesRow; yield return freshnessRow; yield return signalsRow; yield return droppedRow;
        yield return gapsRow; yield return sequenceRow; yield return elapsedRow; yield return linksRow;
        yield return thresholdRow; yield return frameStateRow; yield return modelRow;
    }

    private static bool IsTerminal(StudioState value) =>
        value is StudioState.Unavailable or StudioState.Disconnected or StudioState.Failed
            or StudioState.Stopped or StudioState.CleanupIncomplete;

    private CultureInfo Culture => StudioText.Culture(settings.Language);

    private string Tr(string key) => StudioText.Get(settings.Language, key);

    private string Na => Tr(StudioKeys.ValueNotAvailable);

    private void RenderAll()
    {
        heading.Text = Tr(StudioKeys.PageOverview);
        heading.AccessibleName = heading.Text;
        sessionSection.Text = Tr(StudioKeys.SectionSession);
        signalSection.Text = Tr(StudioKeys.SectionSignal);
        stateRow.SetCaption(Tr(StudioKeys.FieldState));
        modeRow.SetCaption(Tr(StudioKeys.FieldMode));
        themeRow.SetCaption(Tr(StudioKeys.FieldTheme));
        languageRow.SetCaption(Tr(StudioKeys.FieldLanguage));

        freshnessRow.SetCaption(Tr(StudioKeys.FieldFreshness));
        signalsRow.SetCaption(Tr(StudioKeys.FieldSignals));
        droppedRow.SetCaption(Tr(StudioKeys.FieldDropped));
        gapsRow.SetCaption(Tr(StudioKeys.FieldGaps));
        sequenceRow.SetCaption(Tr(StudioKeys.FieldSequence));
        elapsedRow.SetCaption(Tr(StudioKeys.FieldElapsed));
        linksRow.SetCaption(Tr(StudioKeys.FieldLinks));
        thresholdRow.SetCaption(Tr(StudioKeys.FieldThreshold));
        frameStateRow.SetCaption(Tr(StudioKeys.FieldFrameState));
        modelRow.SetCaption(Tr(StudioKeys.FieldModel));
        themeRow.SetValue(StudioText.Theme(settings.Language, settings.Theme));
        languageRow.SetValue(StudioText.Language(settings.Language, settings.Language));
        pagesRow.SetCaption($"{Tr(StudioKeys.FieldPages)} ({pageCount.ToString(Culture)})");
        pagesRow.SetValue(pageIds.Replace(", ", " "));
        RenderState();
        RenderCounts();
        RenderFreshness();
        if (samplesCleared) ClearSampleRows();
        else if (lastSignal is not null) RenderLatest(lastSignal);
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
        stateRow.SetValue(StudioText.State(settings.Language, state), tone);
        modeRow.SetValue(StudioText.Mode(settings.Language, mode));
    }

    private void RenderCounts()
    {
        signalsRow.SetValue(lastCount.ToString("N0", Culture));
        droppedRow.SetValue(dropped.ToString("N0", Culture),
            dropped > 0 ? StudioTone.Warning : StudioTone.Neutral);
        gapsRow.SetValue(totalGaps.ToString("N0", Culture),
            totalGaps > 0 ? StudioTone.Warning : StudioTone.Neutral);
    }

    private void RenderFreshness()
    {
        if (state == StudioState.Running)
        {
            if (lastSignalTick < 0)
                freshnessRow.SetValue(Tr(StudioKeys.FreshNone), StudioTone.Neutral);
            else if (Environment.TickCount64 - lastSignalTick > StaleAfter.TotalMilliseconds)
                freshnessRow.SetValue(Tr(StudioKeys.FreshStale), StudioTone.Warning);
            else
                freshnessRow.SetValue(Tr(StudioKeys.FreshLive), StudioTone.Live);
        }
        else
        {
            freshnessRow.SetValue(Na, StudioTone.Neutral);
        }
    }

    private void RenderLatest(StudioSignal signal)
    {
        samplesCleared = false;
        sequenceRow.SetValue(signal.Sequence.ToString("N0", Culture));
        elapsedRow.SetValue((signal.ElapsedUs / 1_000_000d).ToString("0.000", Culture) + " s");
        linksRow.SetValue(signal.Links.Length.ToString("N0", Culture));
        thresholdRow.SetValue(signal.Threshold.HasValue
            ? signal.Threshold.Value.ToString("0.###", Culture)
            : Na);
        frameStateRow.SetValue(signal.State);
        modelRow.SetValue(signal.Model ?? Na);
        for (int index = 0; index < linkDetails.Length; index++)
        {
            var label = linkDetails[index];
            label.Text = index < signal.Links.Length ? DescribeLink(signal.Links[index]) : string.Empty;
            label.AccessibleName = label.Text.Length == 0 ? string.Empty : Tr(StudioKeys.FieldLinks) + ": " + label.Text;
            label.Visible = label.Text.Length != 0;
        }
    }

    private string DescribeLink(LinkSample link)
    {
        var parts = new List<string>
        {
            $"{link.From} -> {link.To}",
            $"{Tr(StudioKeys.LinkAmplitude)} {Format(link.Amplitude)}",
            $"rssi {Format(link.RssiDbm)} dBm",
            $"{Tr(StudioKeys.LinkSpread)} {Format(link.Spread)}",
        };
        // Phase is shown only when the frame carries a valid value; never derived.
        if (link.PhaseRad.HasValue)
            parts.Add($"{Tr(StudioKeys.LinkPhase)} {link.PhaseRad.Value.ToString("0.###", Culture)} rad");
        else
            parts.Add($"{Tr(StudioKeys.LinkPhase)} {Na}");
        parts.Add($"{Tr(StudioKeys.LinkPackets)} {link.Packets.ToString("N0", Culture)}");
        return string.Join("  ", parts);
    }

    private string Format(double? value) => value.HasValue
        ? value.Value.ToString("0.###", Culture)
        : Na;

    // Rendering reaches the user while the page is active or still hosted; a page
    // detached by navigation is invisible and only caches until the next activation.
    private bool MustRender => active || Parent != null;

    private void ClearSamples()
    {
        samplesCleared = true;
        lastCount = 0;
        lastSignal = null;
        if (!MustRender) return;
        ClearSampleRows();
        RenderCounts();
    }

    private void ClearSampleRows()
    {
        sequenceRow.SetValue(Na);
        elapsedRow.SetValue(Na);
        linksRow.SetValue(Na);
        thresholdRow.SetValue(Na);
        frameStateRow.SetValue(Na);
        modelRow.SetValue(Na);
        foreach (var label in linkDetails)
        {
            label.Text = label.AccessibleName = string.Empty;
            label.Visible = false;
        }
    }

    private void UpdateTimer()
    {
        if (disposed) return;
        if (active && state == StudioState.Running)
        {
            if (!freshnessTimer.Enabled) freshnessTimer.Start();
        }
        else if (freshnessTimer.Enabled)
        {
            freshnessTimer.Stop();
        }
    }
}
