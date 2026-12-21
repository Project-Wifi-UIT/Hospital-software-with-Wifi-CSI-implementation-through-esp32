namespace Csi.Research.Studio;

// Reusable caption + technical value pair. Values use a monospaced face and keep
// their tone color across theme changes.
internal sealed class ReadoutRow : UserControl, IStudioThemed
{
    private readonly Label caption = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
        Font = new Font("Segoe UI", 10f),
    };
    private readonly Label value = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
        Font = new Font("Consolas", 10f),
    };
    private readonly TableLayoutPanel grid;
    private StudioTone tone = StudioTone.Neutral;
    private StudioPalette palette = StudioPalette.Dark;

    public ReadoutRow()
    {
        // The host sizes rows to the viewport; these defaults keep the value column
        // usable before that and prevent it from collapsing to about 1 px.
        MinimumSize = new Size(120, 26);
        Size = new Size(480, 26);
        Margin = new Padding(0, 1, 0, 1);
        grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.Controls.Add(caption, 0, 0);
        grid.Controls.Add(value, 1, 0);
        Controls.Add(grid);
        ApplyPalette(palette);
        SizeChanged += (_, _) => Reflow();
        caption.TextChanged += (_, _) => Reflow();
        value.FontChanged += (_, _) => Reflow();
        caption.FontChanged += (_, _) => Reflow();
        DpiChangedAfterParent += (_, _) => Reflow();
    }

    private string rawValue = "";
    private bool arranging;

    // Break only for presentation. Keep punctuation and complete text elements.
    private string WrapValue(int width)
    {
        var lines = new System.Text.StringBuilder();
        var starts = System.Globalization.StringInfo.ParseCombiningCharacters(rawValue);
        int start = 0, groupEnd = 0, previous = 0;
        foreach (int end in starts.Skip(1).Append(rawValue.Length))
        {
            if (end > start && TextRenderer.MeasureText(rawValue[start..end], value.Font).Width > width)
            {
                if (groupEnd > start)
                {
                    lines.AppendLine(rawValue[start..groupEnd]);
                    start = groupEnd;
                }
                if (TextRenderer.MeasureText(rawValue[start..end], value.Font).Width > width)
                {
                    if (previous > start)
                    {
                        lines.AppendLine(rawValue[start..previous]);
                        start = previous;
                    }
                }
            }
            previous = end;
            if (end > 0 && rawValue[end - 1] is ',' or '.' or ' ') groupEnd = end;
        }
        return lines.Append(rawValue.AsSpan(start)).ToString();
    }
    private void Reflow()
    {
        if (arranging || Width <= 0 || IsDisposed) return;
        arranging = true;
        try
        {
            int column = Math.Min(Math.Min(190, Width * 46 / 100), TextRenderer.MeasureText(caption.Text, caption.Font).Width + 12);
            // Reserve the WinForms ellipsis inset even when every digit should fit.
            int available = Width - value.Margin.Horizontal - LogicalToDeviceUnits(4);
            int needed = TextRenderer.MeasureText(rawValue, value.Font,
                new Size(Math.Max(1, available - column), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Width;
            bool stack = Width < 200 || needed > available - column;
            string display = needed > available ? WrapValue(available) : rawValue;
            if (value.Text != display) value.Text = display;
            if (stack != (grid.GetRow(value) == 1))
            {
                grid.SuspendLayout();
                grid.SetCellPosition(value, stack ? new(0, 1) : new(1, 0));
                grid.SetColumnSpan(caption, stack ? 2 : 1);
                grid.SetColumnSpan(value, stack ? 2 : 1);
                grid.ResumeLayout();
            }
            grid.ColumnStyles[0].Width = column;
            static int HeightOf(Label item, int width) => TextRenderer.MeasureText(item.Text,
                item.Font, new Size(Math.Max(1, width - item.Margin.Horizontal), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            int height = Math.Max(26, 4 + (stack
                ? HeightOf(caption, Width) + HeightOf(value, Width)
                : Math.Max(HeightOf(caption, column), HeightOf(value, Width - column))));
            int captionHeight = HeightOf(caption, stack ? Width : column);
            int valueHeight = value.GetPreferredSize(new Size(Math.Max(1,
                (stack ? Width : Width - column) - value.Margin.Horizontal), 0)).Height;
            height = Math.Max(height, stack ? captionHeight + 2 + valueHeight : valueHeight);
            grid.RowStyles[0].Height = stack ? captionHeight + 2 : height;
            Height = height;
        }
        finally { arranging = false; }
    }

    public void SetCaption(string text)
    {
        caption.Text = text;
        UpdateAccessibleName();
    }

    public string ValueText => rawValue;

    public StudioTone Tone => tone;

    public void SetValue(string text, StudioTone next = StudioTone.Neutral)
    {
        tone = next;
        if (rawValue != text)
        {
            rawValue = text;
            value.AccessibleName = text;
            Reflow();
        }
        value.ForeColor = palette.ForTone(next);
        UpdateAccessibleName();
    }

    internal int ValueWidth => value.Width;
    internal Color ValueForeColor => value.ForeColor;

    public void ApplyPalette(StudioPalette next)
    {
        palette = next;
        BackColor = next.Background;
        grid.BackColor = next.Background;
        caption.ForeColor = next.TextMuted;
        value.ForeColor = next.ForTone(tone);
    }

    private void UpdateAccessibleName() => AccessibleName = $"{caption.Text}: {rawValue}";
}
