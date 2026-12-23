namespace Csi.Research.Studio;

// Reusable small status badge with tone coloring, used for the persistent mode badge.
internal sealed class BadgeLabel : Label, IStudioThemed
{
    private StudioTone tone = StudioTone.Neutral;
    private StudioPalette palette = StudioPalette.Dark;

    public BadgeLabel()
    {
        AutoSize = true;
        TextAlign = ContentAlignment.MiddleCenter;
        Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        Padding = new Padding(8, 4, 8, 4);
        Margin = new Padding(10, 4, 0, 4);
        BorderStyle = BorderStyle.FixedSingle;
        ApplyPalette(palette);
    }

    public StudioTone Tone => tone;

    public void SetTone(StudioTone next)
    {
        tone = next;
        BackColor = palette == StudioPalette.Dark ? palette.Surface : next switch
        {
            StudioTone.Live => Color.FromArgb(232, 247, 238),
            StudioTone.Warning => Color.FromArgb(254, 243, 199),
            StudioTone.Error => Color.FromArgb(254, 226, 226),
            _ => Color.FromArgb(235, 243, 255),
        };
        ForeColor = palette.ForTone(next);
    }

    public void ApplyPalette(StudioPalette next)
    {
        palette = next;
        SetTone(tone);
    }
}
