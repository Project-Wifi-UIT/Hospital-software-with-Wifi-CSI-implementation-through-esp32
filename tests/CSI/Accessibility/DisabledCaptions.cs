using Csi.Research.Studio;

namespace AccessibilityChecks;

internal static partial class Program
{
    private static void CheckDisabledCaptions()
    {
        (string Page, string[] Disabled)[] pages =
        [
            ("map", ["removeLevel"]),
            ("calibration", ["Record", "Camera", "Sound", "Start", "Split", "Create"]),
            ("camera", ["consent", "start", "emergency"]),
            ("evaluation", ["consent", "v1", "v2", "clear", "section"]),
            ("replay", ["consent", "open", "close", "play", "previous", "next", "rewind"]),
            ("datasets", ["load", "cancel", "search", "exportable", "filter", "previous", "next"]),
            ("diagnostics", ["export", "Offline", "Live"])
        ];
        foreach (var language in Enum.GetValues<StudioLanguage>())
        {
            using var parking = new Panel();
            using var window = Startup(new StudioSettings(StudioTheme.Dark, language));
            Park(parking, window);
            try
            {
                window.ClientSize = new Size(1400, 900);
                foreach (var (page, names) in pages)
                {
                    Wait(window.NavigateAsync(page, CancellationToken.None));
                    Application.DoEvents();
                    var root = Hook<Panel>(window, "ContentPanel");
                    foreach (string name in names)
                    {
                        string id = $"{language}/{page}/{name}";
                        var control = Descendants(root).Single(c => c.Name == name);
                        Check(control.Visible && !control.Enabled && !control.CanSelect, "disabled command", id);
                        var original = State(control);
                        CheckCaptionPixels(control, id);
                        Check(original == State(control), "caption paint changed control", id);
                    }
                }
            }
            finally { Shutdown(window, "disabled captions"); }
        }
    }

    private static (string, string?, AccessibleRole, Size, bool, CheckState?, int?) State(Control control) =>
        (control.Text, control.AccessibleName, control.AccessibleRole, control.Size, control.Enabled,
            (control as CheckBox)?.CheckState, (control as ComboBox)?.SelectedIndex);

    private static void CheckCaptionPixels(Control control, string id)
    {
        using var image = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(image, control.ClientRectangle);
        // Exclude the native check, button border and dropdown arrow. Only high-coverage
        // glyph pixels need to meet the threshold, since antialiased edges blend into the fill.
        int left = control is CheckBox ? control.LogicalToDeviceUnits(20) : 3;
        int right = image.Width - (control is ComboBox ? control.LogicalToDeviceUnits(24) : 3);
        Color fill = image.GetPixel(left, 3);
        int ink = 0;
        for (int y = 3; y < image.Height - 3; y++)
        for (int x = left; x < right; x++)
            if (Contrast(image.GetPixel(x, y), fill) >= 4.5) ink++;
        Check(fill.GetBrightness() < .35, "dark surface", $"{id} {fill}");
        if (control is not ComboBox { SelectedIndex: -1 })
            Check(ink >= 8, "disabled caption contrast", $"{id} ink={ink} fill={fill}");
    }
}
