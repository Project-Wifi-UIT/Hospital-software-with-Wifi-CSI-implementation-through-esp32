using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Csi.Research.Studio;

/// <summary>
/// Devices page: observed endpoints and sensing links derived solely from LinkSample
/// endpoint IDs in session snapshots. No devices, direction, activity, packet quality,
/// online state, health, router telemetry, distance, or spatial position are invented.
/// Router transport is shown as a clearly-labeled conceptual note, never as observed data.
/// Missing values render as n/a; stale endpoints are distinguished from live ones.
/// All state clears on session change or terminal disconnect. Selection survives refresh
/// when the selected endpoint is still present.
/// </summary>
public sealed class DevicesPage : UserControl, IStudioPage, IStudioThemed
{
    public const string PageId = "devices";
    private const int MaxTrackedEndpoints = 64;
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(2);
    private const int NarrowWidth = 560;

    private readonly StudioWindow host;
    private StudioSettings settings;
    private StudioPalette palette;

    // Layout: SplitContainer switches orientation for responsive narrow/large layouts.
    private readonly SplitContainer split = new() { Dock = DockStyle.Fill, TabStop = false };
    private readonly Label listHeader = new()
    {
        Dock = DockStyle.Top,
        Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Padding = new Padding(8, 8, 8, 4),
    };
    private readonly ListBox deviceList = new()
    {
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        HorizontalScrollbar = true,
        DrawMode = DrawMode.OwnerDrawFixed,
    };
    private readonly Label inspectorHeader = new()
    {
        Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Padding = new Padding(8, 8, 8, 4),
    };
    private readonly InspectorViewport scroll = new();
    private readonly Panel inspectorBody = new() { Dock = DockStyle.Top };
    private readonly Label topologyHeader = new()
    {
        Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Padding = new Padding(8, 8, 8, 4),
    };
    private readonly TextBox topologyText = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        WordWrap = true,
        Font = new Font("Consolas", 9.5f),
        TabStop = true,
    };

    // Keep the native list and edit controls for keyboard and accessibility support.
    // The shell's fixed label column is wider than a narrow Devices viewport.
    private sealed class Field(string key)
    {
        public string Key => key;
        public Label Caption { get; } = new() { UseMnemonic = false };
        public Label Value { get; } = new() { UseMnemonic = false, Font = new Font("Consolas", 10f) };

        public void Set(string text)
        {
            if (Value.Text != text) Value.Text = text;
            Value.AccessibleName = $"{Caption.Text}: {text}";
        }
    }

    private sealed class Direction
    {
        public Label Heading { get; } = new() { UseMnemonic = false };
        public Field[] Metrics { get; } = [new(DevicesKeys.FieldAmplitude), new(DevicesKeys.FieldPhase),
            new(DevicesKeys.FieldRssi), new(DevicesKeys.FieldSpread), new(DevicesKeys.FieldPackets)];
    }

    private readonly Field endpointRow = new(DevicesKeys.FieldEndpoint);
    private readonly Field linksRow = new(DevicesKeys.FieldLinks);
    private readonly Field freshnessRow = new(DevicesKeys.FieldFreshness);
    // Wire v1 admits at most two directed links per frame.
    private readonly Direction[] directions = [new(), new()];

    private readonly System.Windows.Forms.Timer freshnessTimer = new() { Interval = 500 };

    // Observed state, keyed by endpoint ID string from LinkSample.From / LinkSample.To.
    private readonly Dictionary<string, EndpointState> endpoints = new(StringComparer.Ordinal);
    private readonly List<string> listOrder = [];
    private string? selectedEndpoint;
    private Guid currentSession = Guid.Empty;
    private StudioState state = StudioState.Idle;
    private long lastSnapshotTick = -1;
    private bool active;
    private bool disposed;
    private bool suppressSelectionEvent;

    // Latest observed links for topology rendering. Bounded: replaced each snapshot.
    private ImmutableArray<LinkSample> latestLinks = [];
    private sealed record EndpointState(long LastSeenTick, LinkSample[] Links);

    public string Id => PageId;
    public Control View => this;

    public DevicesPage(StudioWindow host, StudioSettings settings)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        palette = StudioPalette.For(settings.Theme);

        Margin = Padding.Empty;
        TabStop = true;

        BuildLayout();
        ApplyPaletteCore(palette);
        ApplyLanguage();
        RenderAll();

        freshnessTimer.Tick += (_, _) =>
        {
            if (active) RenderAll();
            UpdateTimer();
        };
        deviceList.SelectedIndexChanged += OnListSelectionChanged;
        Resize += (_, _) => ApplyResponsiveLayout();

        host.SnapshotReceived += HandleSnapshot;
        host.SettingsChanged += HandleSettingsChanged;
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        active = true;
        ApplyPaletteCore(StudioPalette.For(settings.Theme));
        ApplyLanguage();
        RenderAll();
        ApplyResponsiveLayout();
        UpdateTimer();
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        active = false;
        freshnessTimer.Stop();
        return Task.CompletedTask;
    }

    void IStudioThemed.ApplyPalette(StudioPalette next) => ApplyPaletteCore(next);

    internal void ApplyPaletteCore(StudioPalette next)
    {
        palette = next;
        BackColor = next.Background;
        split.BackColor = next.Background;
        listHeader.ForeColor = next.Accent;
        listHeader.BackColor = next.Background;
        inspectorHeader.ForeColor = next.Accent;
        inspectorHeader.BackColor = next.Background;
        topologyHeader.ForeColor = next.Accent;
        topologyHeader.BackColor = next.Background;
        inspectorBody.BackColor = next.Background;
        deviceList.BackColor = next.Surface;
        deviceList.ForeColor = next.Text;
        topologyText.BackColor = next.Surface;
        topologyText.ForeColor = next.Text;
        foreach (var row in InspectorRows())
        {
            row.Caption.ForeColor = next.TextMuted;
            row.Value.ForeColor = next.Text;
        }
        freshnessRow.Value.ForeColor = next.ForTone(FreshnessTone);
        foreach (var direction in directions) direction.Heading.ForeColor = next.Link;
        deviceList.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            host.SnapshotReceived -= HandleSnapshot;
            host.SettingsChanged -= HandleSettingsChanged;
            freshnessTimer.Stop();
            freshnessTimer.Dispose();
            deviceList.SelectedIndexChanged -= OnListSelectionChanged;
        }
        base.Dispose(disposing);
    }

    // ---- Event handlers (UI thread) ----

    private void HandleSnapshot(StudioSnapshot snapshot)
    {
        if (disposed) return;
        ApplySnapshot(snapshot);
    }

    private void HandleSettingsChanged(StudioSettings next)
    {
        if (disposed) return;
        ApplySettings(next);
    }

    // ---- Internal test hooks (assembly-visible) ----

    internal void ApplySnapshot(StudioSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        state = snapshot.State;

        if (state is StudioState.Starting or StudioState.Idle || IsTerminal(state))
            ClearAll();
        else if (state == StudioState.Running && !snapshot.Signals.IsDefaultOrEmpty)
        {
            var latest = snapshot.Signals[^1];
            if (latest.Session != currentSession) ClearAll();
            currentSession = latest.Session;
            lastSnapshotTick = Environment.TickCount64;
            IngestLinks(latest.Links);
        }

        if (active) RenderAll();
        UpdateTimer();
    }

    internal void ApplySettings(StudioSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        settings = value;
        if (active)
        {
            ApplyPaletteCore(StudioPalette.For(value.Theme));
            ApplyLanguage();
            RenderAll();
        }
    }

    // ---- Test-visible state ----

    internal int EndpointCount => endpoints.Count;
    internal string? SelectedEndpoint => selectedEndpoint;
    internal int ListItemCount => deviceList.Items.Count;
    internal string ListAccessibleName => deviceList.AccessibleName ?? string.Empty;
    internal string TopologyText => topologyText.Text;
    internal string TopologyAccessibleName => topologyText.AccessibleName ?? string.Empty;
    internal string EndpointText => endpointRow.Value.Text;
    internal string LinksText => linksRow.Value.Text;
    internal string AmplitudeText => directions[0].Metrics[0].Value.Text;
    internal string PhaseText => directions[0].Metrics[1].Value.Text;
    internal string RssiText => directions[0].Metrics[2].Value.Text;
    internal string SpreadText => directions[0].Metrics[3].Value.Text;
    internal string PacketsText => directions[0].Metrics[4].Value.Text;
    internal string FreshnessText => freshnessRow.Value.Text;
    internal StudioTone FreshnessTone { get; private set; }
    internal string ListHeaderText => listHeader.Text;
    internal string InspectorHeaderText => inspectorHeader.Text;
    internal string TopologyHeaderText => topologyHeader.Text;
    internal Orientation SplitOrientation => split.Orientation;
    internal Color ListBackColor => deviceList.BackColor;
    internal Color TopologyBackColor => topologyText.BackColor;
    internal bool HasEndpoint(string id) => endpoints.ContainsKey(id);
    internal bool IsEndpointStale(string id) =>
        endpoints.TryGetValue(id, out var e) && IsStale(e.LastSeenTick, Environment.TickCount64);

    // ---- Layout ----

    private sealed class InspectorViewport : Panel
    {
        public InspectorViewport()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AutoScroll = true;
            Dock = DockStyle.Fill;
            Tag = StudioRoles.Background;
        }

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End ||
            base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int current = -AutoScrollPosition.Y;
            int max = Math.Max(0, DisplayRectangle.Height - ClientSize.Height);
            // Keep enough overlap for a wrapped heading to appear in full.
            int step = Math.Max(Font.Height, ClientSize.Height - LogicalToDeviceUnits(40));
            int y = e.KeyCode switch
            {
                Keys.Home => 0,
                Keys.End => max,
                Keys.PageUp => current - step,
                Keys.PageDown => current + step,
                Keys.Up => current - Font.Height,
                Keys.Down => current + Font.Height,
                _ => current
            };
            if (y != current)
            {
                AutoScrollPosition = new Point(0, Math.Clamp(y, 0, max));
                Invalidate(true);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }
    }

    private void BuildLayout()
    {
        var left = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Tag = StudioRoles.Background };
        left.Controls.Add(deviceList);
        left.Controls.Add(listHeader);

        scroll.Controls.Add(inspectorBody);
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(scroll);
        Controls.Add(split);

        inspectorBody.Controls.Add(inspectorHeader);
        void AddField(Field field) => inspectorBody.Controls.AddRange([field.Caption, field.Value]);
        AddField(endpointRow);
        AddField(linksRow);
        AddField(freshnessRow);
        foreach (var direction in directions)
        {
            inspectorBody.Controls.Add(direction.Heading);
            foreach (var field in direction.Metrics) AddField(field);
        }
        inspectorBody.Controls.AddRange([topologyHeader, topologyText]);
        topologyText.Enter += (_, _) => scroll.ScrollControlIntoView(topologyText);
        scroll.ClientSizeChanged += (_, _) => LayoutInspector();
        scroll.GotFocus += (_, _) => inspectorBody.Invalidate();
        scroll.LostFocus += (_, _) => inspectorBody.Invalidate();
        scroll.Scroll += (_, _) => inspectorBody.Invalidate();
        inspectorBody.Paint += (_, e) =>
        {
            if (scroll.Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(0, -scroll.AutoScrollPosition.Y,
                    scroll.ClientSize.Width, scroll.ClientSize.Height), palette.Text, palette.Background);
        };
        deviceList.DrawItem += DrawCard;
        left.ClientSizeChanged += (_, _) => SizeList();
        inspectorBody.ClientSizeChanged += (_, _) => LayoutInspector();
        ApplyResponsiveLayout();
    }

    private void SizeList()
    {
        listHeader.Height = listHeader.GetPreferredSize(new Size(Math.Max(1, split.Panel1.ClientSize.Width), 0)).Height;
        deviceList.ItemHeight = Math.Min(255, deviceList.Font.Height * 2 + LogicalToDeviceUnits(10));
    }

    private void DrawCard(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= deviceList.Items.Count) return;
        var lines = deviceList.Items[e.Index]!.ToString()!.Split('\n');
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        var card = Rectangle.Inflate(e.Bounds, -2, -2);
        using var fill = new SolidBrush(selected ? palette.SurfaceAlt : palette.Surface);
        e.Graphics.FillRectangle(fill, card);
        using var edge = new Pen(selected ? palette.Accent : palette.Separator);
        e.Graphics.DrawRectangle(edge, card);
        var bounds = Rectangle.Inflate(card, -5, -2);
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(e.Graphics, lines[0], deviceList.Font, bounds, palette.Text, flags);
        if (lines.Length > 1)
        {
            bounds.Y += deviceList.Font.Height;
            TextRenderer.DrawText(e.Graphics, lines[1], deviceList.Font, bounds, palette.TextMuted, flags);
        }
        e.DrawFocusRectangle();
    }

    private bool arranging;
    private void LayoutInspector()
    {
        if (arranging || disposed) return;
        arranging = true;
        try
        {
            // DockStyle.Top follows the scroll panel's actual client width, including
            // scrollbar changes. Re-measure if changing the height toggles that bar.
            int width;
            do
            {
                width = inspectorBody.ClientSize.Width;
                int gap = LogicalToDeviceUnits(8), y = 0;
                int available = Math.Max(1, width - 2 * gap);
                void Place(Label label)
                {
                    int height = label.GetPreferredSize(new Size(available, 0)).Height;
                    label.SetBounds(gap, y, available, height);
                    y += height;
                }
                void Row(Field field)
                {
                    int column = LogicalToDeviceUnits(150);
                    if (available >= column + gap + field.Value.PreferredWidth && field.Caption.PreferredWidth <= column)
                    {
                        int h = Math.Max(field.Caption.PreferredHeight, field.Value.PreferredHeight);
                        field.Caption.SetBounds(gap, y, column, h);
                        field.Value.SetBounds(column + 2 * gap, y, available - column - gap, h);
                        y += h;
                    }
                    else
                    {
                        Place(field.Caption);
                        Place(field.Value);
                    }
                    y += gap / 2;
                }
                Place(inspectorHeader);
                Row(endpointRow);
                Row(linksRow);
                Row(freshnessRow);
                foreach (var direction in directions)
                {
                    if (direction.Heading.Text.Length == 0) continue;
                    y += gap;
                    Place(direction.Heading);
                    foreach (var field in direction.Metrics) Row(field);
                }
                Place(topologyHeader);
                int topologyHeight = Math.Clamp(scroll.ClientSize.Height - gap, 1, LogicalToDeviceUnits(220));
                topologyText.SetBounds(gap, y, available, topologyHeight);
                inspectorBody.Height = topologyText.Bottom + gap;
            } while (width != inspectorBody.ClientSize.Width);
        }
        finally { arranging = false; }
    }

    private void ApplyResponsiveLayout()
    {
        if (disposed) return;
        var wide = ClientSize.Width >= NarrowWidth;
        var target = wide ? Orientation.Vertical : Orientation.Horizontal;
        bool changed = split.Orientation != target;
        if (changed) split.Orientation = target;
        // Leave room for one complete native list item and its scrollbars.
        int card = deviceList.ItemHeight + SystemInformation.Border3DSize.Height * 2 +
            SystemInformation.HorizontalScrollBarHeight;
        bool compact = ClientSize.Height < listHeader.Height + card +
            (wide ? 0 : split.SplitterWidth + LogicalToDeviceUnits(100));
        listHeader.Visible = !compact;
        if (wide)
        {
            if (changed) split.SplitterDistance = Math.Max(180, ClientSize.Width / 3);
        }
        else
        {
            split.SplitterDistance = compact ? card : Math.Max(listHeader.Height + card, ClientSize.Height / 3);
        }
    }

    private IEnumerable<Field> InspectorRows()
    {
        yield return endpointRow;
        yield return linksRow;
        yield return freshnessRow;
        foreach (var direction in directions)
            foreach (var field in direction.Metrics) yield return field;
    }

    private void IngestLinks(ImmutableArray<LinkSample> links)
    {
        latestLinks = [.. links.Reverse().DistinctBy(l => (l.From, l.To))
            .OrderBy(l => l.From, StringComparer.Ordinal).ThenBy(l => l.To, StringComparer.Ordinal)];
        var current = latestLinks.SelectMany(l => new[] { l.From, l.To })
            .Where(id => !string.IsNullOrEmpty(id)).Distinct().ToArray();
        foreach (var id in current)
        {
            if (!endpoints.ContainsKey(id))
            {
                if (endpoints.Count == MaxTrackedEndpoints)
                {
                    // Protect every current endpoint, even those later in this frame.
                    var victim = listOrder.Where(old => !current.Contains(old) && old != selectedEndpoint)
                        .MinBy(old => endpoints[old].LastSeenTick)!;
                    listOrder.Remove(victim);
                    endpoints.Remove(victim);
                }
                listOrder.Add(id);
            }
            endpoints[id] = new(lastSnapshotTick, [.. latestLinks.Where(l => l.From == id || l.To == id)]);
        }
    }

    private void PruneStaleEndpoints()
    {
        // Remove endpoints not seen for an extended period to bound memory. Stale-but-
        // recent endpoints stay visible with a stale freshness indicator.
        var tick = Environment.TickCount64;
        var expired = listOrder
            .Where(id => endpoints.TryGetValue(id, out var e) && tick - e.LastSeenTick > StaleAfter.TotalMilliseconds * 30)
            .ToArray();
        foreach (var id in expired)
        {
            endpoints.Remove(id);
            listOrder.Remove(id);
        }
        if (selectedEndpoint is not null && !endpoints.ContainsKey(selectedEndpoint))
            selectedEndpoint = null;
    }

    private void ClearAll()
    {
        endpoints.Clear();
        listOrder.Clear();
        latestLinks = [];
        selectedEndpoint = null;
        lastSnapshotTick = -1;
        currentSession = Guid.Empty;
    }

    private static bool IsTerminal(StudioState value) =>
        value is StudioState.Unavailable or StudioState.Disconnected or StudioState.Failed
            or StudioState.Stopped or StudioState.CleanupIncomplete;

    private static bool IsStale(long seen, long now) => now - seen > StaleAfter.TotalMilliseconds;

    // ---- Rendering ----

    private void ApplyLanguage()
    {
        var lang = settings.Language;
        listHeader.Text = DevicesText.Get(lang, DevicesKeys.SectionList);
        listHeader.AccessibleName = listHeader.Text;
        inspectorHeader.Text = DevicesText.Get(lang, DevicesKeys.SectionInspector);
        inspectorHeader.AccessibleName = inspectorHeader.Text;
        topologyHeader.Text = DevicesText.Get(lang, DevicesKeys.SectionTopology);
        topologyHeader.AccessibleName = topologyHeader.Text;
        deviceList.AccessibleName = DevicesText.Get(lang, DevicesKeys.ListAccessible);
        topologyText.AccessibleName = DevicesText.Get(lang, DevicesKeys.TopologyAccessible);
        foreach (var field in InspectorRows()) field.Caption.Text = Tr(field.Key);
        scroll.AccessibleName = Tr(DevicesKeys.InspectorAccessible);
        SizeList();
        ApplyResponsiveLayout();
    }

    private CultureInfo Culture => DevicesText.Culture(settings.Language);

    private string Tr(string key) => DevicesText.Get(settings.Language, key);

    private string Na => Tr(DevicesKeys.ValueNA);

    private string Freshness(long seen, long now) => state != StudioState.Running
        ? Na : Tr(IsStale(seen, now) ? DevicesKeys.FreshStale : DevicesKeys.FreshLive);

    private void RenderAll()
    {
        if (disposed) return;
        PruneStaleEndpoints();
        var now = Environment.TickCount64;
        RenderList(now);
        RenderInspector(now);
        RenderTopology(now);
    }

    private void RenderList(long now)
    {
        var items = listOrder.Select(id =>
        {
            var ep = endpoints[id];
            return $"{id}\n{Freshness(ep.LastSeenTick, now)}  ·  {Tr(DevicesKeys.CardLinks)} {ep.Links.Length}";
        }).ToArray();
        if (items.Length == 0) items = [Tr(DevicesKeys.NoDevices)];
        if (selectedEndpoint == null) selectedEndpoint = listOrder.FirstOrDefault();
        var selected = selectedEndpoint == null ? -1 : listOrder.IndexOf(selectedEndpoint);
        if (deviceList.Items.Cast<string>().SequenceEqual(items) && deviceList.SelectedIndex == selected) return;

        int top = deviceList.TopIndex;
        suppressSelectionEvent = true;
        deviceList.BeginUpdate();
        try
        {
            deviceList.Items.Clear();
            deviceList.Items.AddRange(items);
            deviceList.HorizontalExtent = items.SelectMany(item => item.Split('\n'))
                .Max(line => TextRenderer.MeasureText(line, deviceList.Font, Size.Empty,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width) + 16;
            deviceList.SelectedIndex = selected;
            if (top >= 0) deviceList.TopIndex = Math.Min(top, items.Length - 1);
        }
        finally
        {
            deviceList.EndUpdate();
            suppressSelectionEvent = false;
        }
    }

    private void OnListSelectionChanged(object? sender, EventArgs e)
    {
        if (suppressSelectionEvent || disposed || !active) return;
        var idx = deviceList.SelectedIndex;
        selectedEndpoint = idx >= 0 && idx < listOrder.Count ? listOrder[idx] : null;
        RenderInspector(Environment.TickCount64);
    }

    private void RenderInspector(long now)
    {
        var ep = selectedEndpoint == null ? null : endpoints[selectedEndpoint];
        endpointRow.Set(selectedEndpoint ?? Tr(DevicesKeys.NoSelection));
        linksRow.Set(ep?.Links.Length.ToString(Culture) ?? Na);
        freshnessRow.Set(ep == null ? Na : Freshness(ep.LastSeenTick, now));
        FreshnessTone = ep == null || state != StudioState.Running ? StudioTone.Neutral :
            IsStale(ep.LastSeenTick, now) ? StudioTone.Warning : StudioTone.Live;
        freshnessRow.Value.ForeColor = palette.ForTone(FreshnessTone);

        for (int i = 0; i < directions.Length; i++)
        {
            var direction = directions[i];
            var link = ep?.Links.ElementAtOrDefault(i);
            direction.Heading.Text = link == null ? "" :
                DevicesText.Format(settings.Language, DevicesKeys.LinkDirection, link.From, link.To);
            direction.Heading.Visible = link != null;
            foreach (var field in direction.Metrics)
            {
                field.Caption.Visible = link != null;
                field.Value.Visible = link != null;
                field.Set(link == null ? Na : field.Key switch
                {
                    DevicesKeys.FieldAmplitude => Format(link.Amplitude),
                    DevicesKeys.FieldPhase => link.PhaseRad.HasValue ? Format(link.PhaseRad) + " rad" : Na,
                    DevicesKeys.FieldRssi => link.RssiDbm.HasValue ? Format(link.RssiDbm) + " dBm" : Na,
                    DevicesKeys.FieldSpread => Format(link.Spread),
                    DevicesKeys.FieldPackets => link.Packets.ToString("N0", Culture),
                    _ => Na,
                });
            }
        }
        LayoutInspector();
    }

    private void RenderTopology(long now)
    {
        if (IsTerminal(state))
        {
            SetTopology(Tr(DevicesKeys.ClearedDisconnect));
            return;
        }
        var sb = new StringBuilder(Tr(DevicesKeys.TopologyObserved));
        if (!latestLinks.IsDefaultOrEmpty) sb.Append("  [").Append(Freshness(lastSnapshotTick, now)).Append(']');
        sb.AppendLine();
        if (latestLinks.IsDefaultOrEmpty)
        {
            sb.AppendLine("  " + Tr(DevicesKeys.TopologyEmpty));
        }
        else
        {
            foreach (var link in latestLinks)
            {
                sb.Append("  ");
                sb.Append(DevicesText.Format(settings.Language, DevicesKeys.LinkDirection, link.From, link.To));
                sb.Append("  ");
                sb.Append(Tr(DevicesKeys.FieldAmplitude)).Append('=').Append(Format(link.Amplitude));
                sb.Append(", ").Append(Tr(DevicesKeys.FieldRssi)).Append('=').Append(Format(link.RssiDbm));
                sb.Append(", ").Append(Tr(DevicesKeys.FieldSpread)).Append('=').Append(Format(link.Spread));
                sb.Append(", ").Append(Tr(DevicesKeys.FieldPackets)).Append('=').Append(link.Packets.ToString("N0", Culture));
                sb.Append(", ").Append(Tr(DevicesKeys.FieldPhase)).Append('=').Append(Format(link.PhaseRad));
                sb.AppendLine();
            }
        }
        sb.AppendLine();
        sb.AppendLine(Tr(DevicesKeys.TopologyRouter));
        sb.AppendLine("  " + Tr(DevicesKeys.TopologyRouterNote));
        SetTopology(sb.ToString());
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint handle, int message, nint wParam, nint lParam);

    private void SetTopology(string text)
    {
        if (topologyText.Text == text) return;
        if (!topologyText.IsHandleCreated)
        {
            topologyText.Text = text;
            return;
        }
        const int EM_GETFIRSTVISIBLELINE = 0xce, EM_LINESCROLL = 0xb6;
        var handle = topologyText.Handle;
        var first = SendMessage(handle, EM_GETFIRSTVISIBLELINE, 0, 0);
        bool atEnd = first > 0 && topologyText.GetPositionFromCharIndex(topologyText.TextLength - 1).Y
            + topologyText.Font.Height <= topologyText.ClientSize.Height;
        int start = topologyText.SelectionStart, length = topologyText.SelectionLength;
        topologyText.Text = text;
        topologyText.Select(Math.Min(start, text.Length), Math.Min(length, Math.Max(0, text.Length - start)));
        var target = atEnd ? text.Length : first;
        SendMessage(handle, EM_LINESCROLL, 0, target - SendMessage(handle, EM_GETFIRSTVISIBLELINE, 0, 0));
    }

    private string Format(double? value) => value.HasValue
        ? value.Value.ToString("0.###", Culture)
        : Na;

    private void UpdateTimer()
    {
        if (disposed) return;
        if (active && state == StudioState.Running && (endpoints.Count > 0 || !latestLinks.IsDefaultOrEmpty))
        {
            if (!freshnessTimer.Enabled) freshnessTimer.Start();
        }
        else if (freshnessTimer.Enabled)
        {
            freshnessTimer.Stop();
        }
    }
}
