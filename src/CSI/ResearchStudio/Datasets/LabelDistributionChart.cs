using System.Globalization;

namespace Csi.Research.Studio.Datasets;

/// <summary>Localized captions the chart needs. The page owns all translations.</summary>
public sealed record LabelDistributionText(string Title, string Standing, string Sitting,
    string Walking, string Unlabelled, string Windows, IReadOnlyDictionary<string, string> SplitNames)
{
    public static LabelDistributionText Empty { get; } = new("", "", "", "", "", "",
        new Dictionary<string, string>());
}

/// <summary>
/// Label distribution chart for one verified study: one horizontal stacked bar per
/// reviewed split (standing / sitting / walking / unlabelled windows). Pure view: it
/// only renders the splits handed to it and carries their exact counts in the
/// accessible description so keyboard and screen reader users get the same data.
/// </summary>
public sealed class LabelDistributionChart : UserControl
{
    private IReadOnlyList<DatasetSplit> sessions = [];
    private LabelDistributionText text = LabelDistributionText.Empty;
    private StudioPalette palette = StudioPalette.Dark;
    private CultureInfo culture = CultureInfo.InvariantCulture;

    public LabelDistributionChart()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.Chart;
        Size = new Size(400, 120);
        BackColor = palette.Background;
    }

    /// <summary>Replaces the plotted data. Null or empty clears the chart.</summary>
    internal void Update(IReadOnlyList<DatasetSplit>? value, LabelDistributionText captions,
        StudioPalette next, CultureInfo format)
    {
        ArgumentNullException.ThrowIfNull(captions);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(format);
        sessions = value ?? [];
        text = captions;
        palette = next;
        culture = format;
        BackColor = next.Background;
        FitHeight();
        AccessibleName = captions.Title;
        AccessibleDescription = Describe(format);
        Invalidate();
    }

    private const int pad = 4;

    private bool StackLegend => ClientSize.Width < Font.Height * 25;

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (sessions != null) FitHeight();
    }

    private void FitHeight()
    {
        int line = Math.Max(12, Font.Height);
        int height = (StackLegend ? 4 : 1) * line + pad * 2 +
            (line + 1 + Math.Max(4, line - 2) + pad + 1) * sessions.Count + 2;
        if (Height != height) Height = height;
    }

    internal string AccessibleText => AccessibleDescription ?? string.Empty;

    private string Describe(CultureInfo culture)
    {
        if (sessions.Count == 0) return string.Empty;
        var lines = new List<string>();
        foreach (var split in sessions)
        {
            string name = text.SplitNames.TryGetValue(split.Split, out var caption) ? caption : split.Split;
            lines.Add(
                $"{name}: {text.Windows} {split.Windows.ToString(culture)} · {text.Standing} {split.Standing.ToString(culture)} · " +
                $"{text.Sitting} {split.Sitting.ToString(culture)} · {text.Walking} {split.Walking.ToString(culture)} · " +
                $"{text.Unlabelled} {split.Unlabelled.ToString(culture)}");
        }
        return string.Join(" | ", lines);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown || base.IsInputKey(keyData);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int line = Math.Max(12, Font.Height);
        int width = ClientSize.Width - 2 * pad;
        if (width <= 0) return;

        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter
        };
        using var ink = new SolidBrush(palette.Text);
        using var muted = new SolidBrush(palette.TextMuted);
        using var surface = new SolidBrush(palette.Surface);
        using var standing = new SolidBrush(palette.ToneLive == palette.Accent ? Color.MediumSpringGreen : palette.ToneLive);
        using var sitting = new SolidBrush(palette.Accent);
        using var walking = new SolidBrush(palette.Link);
        using var unlabelled = new SolidBrush(palette.TextMuted);
        using var outline = new Pen(palette.Separator);

        int top = pad;
        if (sessions.Count == 0)
        {
            g.DrawString(AccessibleName, Font, muted, new RectangleF(pad, top, width, line), format);
            return;
        }

        // Legend: one colored chip per series followed by its caption.
        (string Caption, Brush Ink, bool Muted)[] series =
        [
            (text.Standing, standing, false), (text.Sitting, sitting, false),
            (text.Walking, walking, false), (text.Unlabelled, unlabelled, true)
        ];
        int chip = Math.Max(6, line - 6);
        int x = pad;
        foreach (var (caption, seriesInk, seriesMuted) in series)
        {
            if (x + chip + 4 > pad + width) break;
            g.FillRectangle(seriesInk, x, top + (line - chip) / 2, chip, chip);
            var captionArea = new RectangleF(x + chip + 4, top,
                Math.Max(1, pad + width - x - chip - 4), line);
            g.DrawString(caption, Font, seriesMuted ? muted : ink, captionArea, format);
            var size = g.MeasureString(caption, Font);
            if (StackLegend) { top += line; continue; }
            x += chip + 6 + (int)Math.Ceiling(size.Width) + 8;
        }
        top += (StackLegend ? 0 : line) + pad;

        int barHeight = Math.Max(4, line - 2);
        foreach (var split in sessions)
        {
            string name = text.SplitNames.TryGetValue(split.Split, out var caption) ? caption : split.Split;
            string header = StackLegend ? name : $"{name} · {text.Windows} {split.Windows.ToString(culture)}";
            g.DrawString(header, Font, ink, new RectangleF(pad, top, width, line), format);
            top += line + 1;

            var area = new Rectangle(pad, top, width, barHeight);
            g.FillRectangle(surface, area);
            // Label counts use windows as the denominator; unlabelled is the remainder.
            int[] counts = [split.Standing, split.Sitting, split.Walking, split.Unlabelled];
            Brush[] brushes = [standing, sitting, walking, unlabelled];
            double total = split.Windows;
            float drawn = area.Left;
            for (int i = 0; i < counts.Length && total > 0; i++)
            {
                if (counts[i] <= 0) continue;
                float w = Math.Min((float)(area.Width * (counts[i] / total)), area.Right - drawn);
                if (w > 0) g.FillRectangle(brushes[i], drawn, area.Top, w, barHeight);
                drawn += w;
            }
            g.DrawRectangle(outline, area);
            top += barHeight + pad + 1;
        }
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, ClientRectangle, palette.Text, palette.Background);
    }
}
