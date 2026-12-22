namespace Csi.Research.Studio;

// Tone vocabulary shared by shell controls: neutral, live, warning, error.
internal enum StudioTone { Neutral, Live, Warning, Error }

internal interface IStudioThemed
{
    void ApplyPalette(StudioPalette palette);
}

// Mirror Hospital 0.9.5 without coupling the standalone studio to the clinical UI.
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
        Background: ColorTranslator.FromHtml("#F4F7FA"),
        Surface: ColorTranslator.FromHtml("#FFFFFF"),
        SurfaceAlt: ColorTranslator.FromHtml("#F1F5F9"),
        Separator: ColorTranslator.FromHtml("#E2E8F0"),
        Text: ColorTranslator.FromHtml("#1E293B"),
        TextMuted: ColorTranslator.FromHtml("#475569"),
        Accent: ColorTranslator.FromHtml("#0F52BA"),
        Link: ColorTranslator.FromHtml("#945208"),
        ToneLive: ColorTranslator.FromHtml("#0D7A72"),
        ToneWarning: ColorTranslator.FromHtml("#945208"),
        ToneError: ColorTranslator.FromHtml("#B91C1C"),
        ButtonBack: ColorTranslator.FromHtml("#FFFFFF"),
        ButtonFore: ColorTranslator.FromHtml("#1E293B"),
        ButtonBorder: ColorTranslator.FromHtml("#E2E8F0"));

    public Color Sidebar => this == Light ? Color.FromArgb(15, 41, 66) : Surface;
    public Color SidebarActive => this == Light ? Color.FromArgb(30, 73, 118) : SurfaceAlt;
    public Color SidebarHover => this == Light ? Color.FromArgb(25, 58, 92) : SurfaceAlt;
    public Color SidebarText => this == Light ? Color.FromArgb(226, 232, 240) : Text;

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
    public const string Primary = "primary";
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
            case StudioRoles.Primary:
            case StudioRoles.Button:
                if (control is Button button)
                {
                    button.FlatStyle = FlatStyle.Flat;
                    button.UseVisualStyleBackColor = false;
                    button.Cursor = Cursors.Hand;
                    bool primary = palette == StudioPalette.Light && control.Tag as string == StudioRoles.Primary;
                    button.BackColor = primary ? palette.Accent : palette.ButtonBack;
                    button.ForeColor = primary ? Color.White : palette.ButtonFore;
                    button.FlatAppearance.BorderColor = primary ? palette.Accent : palette.ButtonBorder;
                    button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(11, 63, 145) : palette.SurfaceAlt;
                    button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(8, 46, 107) : palette.Separator;
                }
                break;
        }
    }
}
