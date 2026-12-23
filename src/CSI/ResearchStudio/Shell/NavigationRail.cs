namespace Csi.Research.Studio;

// Reusable collapsible navigation rail. Hosts one button per registered page with
// localized names; the collapsed state shows an ASCII short code plus the full
// localized name as the accessible name.
internal sealed class NavigationRail : UserControl, IStudioThemed
{
    public const int ExpandedWidth = 208;
    public const int CollapsedWidth = 56;

    private readonly FlowLayoutPanel list = new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoScroll = true,
        Padding = Padding.Empty,
        AutoScrollMargin = new Size(0, 4),
    };
    private readonly List<Entry> entries = [];
    // Shared faces: StyleButton runs on every selection, palette and language change,
    // so per-call Font allocations would leak GDI handles without bound.
    private readonly Font regularFont = new("Segoe UI", 10f);
    private readonly Font boldFont = new("Segoe UI", 10f, FontStyle.Bold);
    private bool fontsDisposed;
    private StudioLanguage language = StudioLanguage.English;
    private StudioPalette palette = StudioPalette.Dark;
    private string? selectedId;
    private bool collapsed;

    private sealed class Entry
    {
        public required string Id { get; init; }
        public required string English { get; init; }
        public required string Vietnamese { get; init; }
        public required Button Button { get; init; }
    }

    public event Action<string>? PageSelected;

    public bool Collapsed => collapsed;
    public int PageCount => entries.Count;
    public string? SelectedId => selectedId;

    public NavigationRail()
    {
        Dock = DockStyle.Left;
        Width = ExpandedWidth;
        Margin = Padding.Empty;
        Controls.Add(list);
        // FlowLayoutPanel does not stretch children, so widths are applied explicitly.
        list.Resize += (_, _) => ApplyWidths();
        Resize += (_, _) => ApplyWidths();
        ApplyPalette(palette);
    }

    public void AddPage(string id, string english, string vietnamese)
    {
        var button = new Button
        {
            Height = 34,
            TextAlign = ContentAlignment.MiddleLeft,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 0, 4),
            Padding = new Padding(10, 0, 6, 0),
            Cursor = Cursors.Hand,
            TabStop = true,
        };
        button.Paint += PaintShortCode;
        button.Click += (_, _) => PageSelected?.Invoke(id);
        var entry = new Entry { Id = id, English = english, Vietnamese = vietnamese, Button = button };
        entries.Add(entry);
        list.Controls.Add(button);
        ApplyText(entry);
        StyleButton(entry);
        ApplyWidths();
    }

    public void SetLanguage(StudioLanguage value)
    {
        language = value;
        foreach (var entry in entries) ApplyText(entry);
    }

    public void SetCollapsed(bool value)
    {
        collapsed = value;
        Width = value ? CollapsedWidth : ExpandedWidth;
        foreach (var entry in entries) ApplyText(entry);
        ApplyWidths();
    }

    public void SetSelected(string? id)
    {
        selectedId = id;
        foreach (var entry in entries) StyleButton(entry);
    }

    public string ButtonText(int index) => entries[index].Button.Text;

    public string ButtonAccessibleName(int index) => entries[index].Button.AccessibleName ?? string.Empty;

    internal Button PageButton(int index) => entries[index].Button;

    public void ApplyPalette(StudioPalette next)
    {
        palette = next;
        BackColor = next.Sidebar;
        list.BackColor = next.Sidebar;
        foreach (var entry in entries) StyleButton(entry);
    }

    private void ApplyText(Entry entry)
    {
        var name = language == StudioLanguage.Vietnamese ? entry.Vietnamese : entry.English;
        entry.Button.AccessibleName = name;
        entry.Button.Text = collapsed ? ShortCode(entry.Id) : name;
        entry.Button.TextAlign = collapsed ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft;
        entry.Button.Padding = collapsed ? Padding.Empty : new Padding(10, 0, 6, 0);
    }

    // Flat buttons reserve extra text margins. With a scrollbar the second
    // letter disappears, making Monitor and Map visually indistinguishable.
    private void PaintShortCode(object? sender, PaintEventArgs e)
    {
        if (!collapsed || sender is not Button button || !button.Enabled) return;
        var area = button.ClientRectangle;
        area.Inflate(-1, -1);
        if (area.Width <= 0 || area.Height <= 0) return;
        var fill = button.BackColor;
        if (button.ClientRectangle.Contains(button.PointToClient(MousePosition)))
            fill = button.Capture ? button.FlatAppearance.MouseDownBackColor : button.FlatAppearance.MouseOverBackColor;
        using var brush = new SolidBrush(fill);
        e.Graphics.FillRectangle(brush, area);
        TextRenderer.DrawText(e.Graphics, button.Text, button.Font, area, button.ForeColor,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (button.Focused) ControlPaint.DrawFocusRectangle(e.Graphics, area, button.ForeColor, fill);
    }

    private void ApplyWidths()
    {
        var width = list.ClientSize.Width - list.Padding.Horizontal;
        if (width <= 0) return;
        foreach (var entry in entries)
            entry.Button.Width = width - entry.Button.Margin.Horizontal;
    }

    private void StyleButton(Entry entry)
    {
        var selected = entry.Id == selectedId;
        var button = entry.Button;
        button.BackColor = selected ? palette.SidebarActive : palette.Sidebar;
        button.ForeColor = selected ? (palette == StudioPalette.Light ? Color.White : palette.Accent) : palette.SidebarText;
        button.Font = selected ? boldFont : regularFont;
        button.FlatAppearance.BorderColor = palette == StudioPalette.Light ? palette.SidebarActive : palette.Separator;
        button.FlatAppearance.BorderSize = selected ? 1 : 0;
        button.FlatAppearance.MouseOverBackColor = selected ? palette.SidebarActive : palette.SidebarHover;
        button.FlatAppearance.MouseDownBackColor = palette.SidebarActive;
    }

    internal Font RegularFont => regularFont;
    internal Font BoldFont => boldFont;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && !fontsDisposed)
        {
            fontsDisposed = true;
            regularFont.Dispose();
            boldFont.Dispose();
        }
    }

    private static string ShortCode(string id)
    {
        if (id == "calibration") return "CL";
        var letters = new string(id.Where(char.IsLetterOrDigit).Take(2).ToArray());
        return letters.Length == 0 ? "?" : letters.ToUpperInvariant();
    }
}
