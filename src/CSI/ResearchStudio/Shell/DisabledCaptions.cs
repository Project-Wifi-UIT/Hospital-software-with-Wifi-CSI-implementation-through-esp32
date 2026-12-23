namespace Csi.Research.Studio;

internal static class DisabledCaptions
{
    internal static void Apply(Control control, StudioPalette palette)
    {
        if (control is StudioComboBox combo) combo.ApplyTheme(palette);
        if (control is not (Button or CheckBox)) return;
        // The shell can revisit a page many times or change theme while it is attached.
        control.Paint -= PaintCaption;
        if (palette == StudioPalette.Dark) control.Paint += PaintCaption;
    }

    private static void PaintCaption(object? sender, PaintEventArgs e)
    {
        if (sender is not ButtonBase { Enabled: false } button || button.Text.Length == 0) return;

        // Keep WinForms' disabled check glyph and flat button border (including the
        // emergency action's red outline). Only replace the low-contrast system text.
        var area = button.ClientRectangle;
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        if (button is CheckBox)
        {
            int glyph = button.LogicalToDeviceUnits(14);
            area.X += glyph;
            area.Width -= glyph;
        }
        else
        {
            area.Inflate(-button.FlatAppearance.BorderSize, -button.FlatAppearance.BorderSize);
            flags |= TextFormatFlags.HorizontalCenter;
        }
        if (area.Width <= 0 || area.Height <= 0) return;
        using var background = new SolidBrush(button.BackColor);
        e.Graphics.FillRectangle(background, area);
        if (button is CheckBox)
        {
            int gap = button.LogicalToDeviceUnits(4);
            area.X += gap;
            area.Width -= gap;
        }
        if (area.Width <= 0) return;
        var size = TextRenderer.MeasureText(e.Graphics, button.Text, button.Font, area.Size, flags);
        area.Y += Math.Max(0, (area.Height - size.Height) / 2);
        TextRenderer.DrawText(e.Graphics, button.Text, button.Font, area, StudioPalette.Dark.TextMuted, flags);
    }
}

// Disabled DropDownList controls otherwise use the system light fill even on a dark page.
// Keep the native list, selection, accessible object and enabled rendering.
internal sealed class StudioComboBox : ComboBox
{
    private bool dark;

    internal void ApplyTheme(StudioPalette palette)
    {
        dark = palette == StudioPalette.Dark;
        UpdatePainting();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        UpdatePainting();
        base.OnEnabledChanged(e);
    }

    private void UpdatePainting()
    {
        SetStyle(ControlStyles.UserPaint, dark && !Enabled);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!dark || Enabled)
        {
            base.OnPaint(e);
            return;
        }
        var palette = StudioPalette.Dark;
        var g = e.Graphics;
        g.Clear(palette.Surface);
        using var border = new Pen(palette.ButtonBorder);
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        int arrow = LogicalToDeviceUnits(18);
        var caption = new Rectangle(2, 1, Width - arrow - 4, Height - 2);
        if (caption.Width > 0)
            TextRenderer.DrawText(g, Text, Font, caption, palette.TextMuted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        int x = Width - arrow / 2, y = Height / 2, size = LogicalToDeviceUnits(4);
        using var pen = new Pen(palette.TextMuted, LogicalToDeviceUnits(1));
        g.DrawLine(pen, x - size, y - size / 2, x, y + size / 2);
        g.DrawLine(pen, x, y + size / 2, x + size, y - size / 2);
    }
}
