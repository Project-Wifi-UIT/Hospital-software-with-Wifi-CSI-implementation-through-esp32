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
        ForeColor = palette.ForTone(next);
    }

    public void ApplyPalette(StudioPalette next)
    {
        palette = next;
        BackColor = next.Surface;
        ForeColor = next.ForTone(tone);
    }
}
