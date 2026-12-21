namespace Csi.Research.Studio;

// Tone vocabulary shared by shell controls: neutral, live, warning, error.
internal enum StudioTone { Neutral, Live, Warning, Error }

internal interface IStudioThemed
{
    void ApplyPalette(StudioPalette palette);
}

// Dark uses the studio surfaces; light uses the hospital surfaces with dark teal and amber links.
internal sealed record StudioPalette(
    Color Background, Color Surface, Color SurfaceAlt, Color Separator,
    Color Text, Color TextMuted, Color Accent, Color Link,
    Color ToneLive, Color ToneWarning, Color ToneError,
    Color ButtonBack, Color ButtonFore, Color ButtonBorder)
{
    public static readonly StudioPalette Dark = new(
        Background: ColorTranslator.FromHtml("#101827"),
        Surface: ColorTranslator.FromHtml("#182439"),
        SurfaceAlt: ColorTranslator.FromHtml("#22304A"),
        Separator: ColorTranslator.FromHtml("#22304A"),
        Text: ColorTranslator.FromHtml("#EFF6FF"),
        TextMuted: ColorTranslator.FromHtml("#9FB3D1"),
        Accent: ColorTranslator.FromHtml("#50D9EF"),
        Link: ColorTranslator.FromHtml("#FFCA72"),
        ToneLive: ColorTranslator.FromHtml("#50D9EF"),
        ToneWarning: ColorTranslator.FromHtml("#FFCA72"),
        ToneError: ColorTranslator.FromHtml("#FF8A80"),
        ButtonBack: ColorTranslator.FromHtml("#22304A"),
        ButtonFore: ColorTranslator.FromHtml("#EFF6FF"),
        ButtonBorder: ColorTranslator.FromHtml("#3A4E73"));

    public static readonly StudioPalette Light = new(
        Background: ColorTranslator.FromHtml("#F2F7FD"),
        Surface: ColorTranslator.FromHtml("#FFFFFF"),
        SurfaceAlt: ColorTranslator.FromHtml("#D6E5F7"),
        Separator: ColorTranslator.FromHtml("#D6E5F7"),
        Text: ColorTranslator.FromHtml("#153159"),
        TextMuted: ColorTranslator.FromHtml("#4A6285"),
        Accent: ColorTranslator.FromHtml("#0054B4"),
        Link: ColorTranslator.FromHtml("#945208"),
        ToneLive: ColorTranslator.FromHtml("#007062"),
        ToneWarning: ColorTranslator.FromHtml("#945208"),
        ToneError: ColorTranslator.FromHtml("#B8303E"),
        ButtonBack: ColorTranslator.FromHtml("#FFFFFF"),
        ButtonFore: ColorTranslator.FromHtml("#153159"),
        ButtonBorder: ColorTranslator.FromHtml("#D6E5F7"));

    public static StudioPalette For(StudioTheme theme) => theme == StudioTheme.Dark ? Dark : Light;

    public Color ForTone(StudioTone tone) => tone switch
    {
        StudioTone.Live => ToneLive,
        StudioTone.Warning => ToneWarning,
        StudioTone.Error => ToneError,
        _ => Text,
    };
}

// Role tags keep runtime restyling deterministic when the theme or language changes.
internal static class StudioRoles
{
    public const string Background = "background";
    public const string Surface = "surface";
    public const string Text = "text";
    public const string Muted = "muted";
    public const string Button = "button";
}

internal static class StudioStyler
{
    public static void Apply(Control root, StudioPalette palette)
    {
        ApplyOne(root, palette);
        foreach (Control child in root.Controls)
            Apply(child, palette);
    }

    private static void ApplyOne(Control control, StudioPalette palette)
    {
        DisabledCaptions.Apply(control, palette);
        if (control is IStudioThemed themed)
        {
            themed.ApplyPalette(palette);
            return;
        }
        switch (control.Tag as string)
        {
            case StudioRoles.Background:
                control.BackColor = palette.Background;
                control.ForeColor = palette.Text;
                break;
            case StudioRoles.Surface:
                control.BackColor = palette.Surface;
                control.ForeColor = palette.Text;
                break;
            case StudioRoles.Text:
                control.ForeColor = palette.Text;
                break;
            case StudioRoles.Muted:
                control.ForeColor = palette.TextMuted;
                break;
            case StudioRoles.Button:
                if (control is Button button)
                {
                    button.FlatStyle = FlatStyle.Flat;
                    button.BackColor = palette.ButtonBack;
                    button.ForeColor = palette.ButtonFore;
                    button.FlatAppearance.BorderColor = palette.ButtonBorder;
                    button.FlatAppearance.MouseOverBackColor = palette.SurfaceAlt;
                }
                break;
        }
    }
}
