using System.Reflection;
using Csi.Research.Studio;

namespace AccessibilityChecks;

internal static partial class Program
{
    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls.Cast<Control>().OrderBy(c => c.TabIndex))
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static string Name(Control c) => c.GetType().Name + "/" +
        (c.Name.Length != 0 ? c.Name : c.AccessibleName ?? c.Text).Split('\n')[0].TrimEnd();

    private static void Inspect(StudioWindow window, Control page, Button[] buttons, bool collapsed, string id)
    {
        var controls = Descendants(window).Where(c => c.Visible).ToArray();
        bool vi = window.Settings.Language == StudioLanguage.Vietnamese;
        string marker = id switch
        {
            "overview" => vi ? "Tổng quan" : "Overview",
            "monitor" => vi ? "Tín hiệu gần nhất" : "Latest signal",
            "devices" => vi ? "Chi tiết thiết bị" : "Device inspector",
            "map" => vi ? "Vừa" : "Fit",
            "camera" => vi ? "DỪNG KHẨN CẤP" : "EMERGENCY STOP",
            "calibration" => vi ? "Bắt đầu hiệu chuẩn" : "Start calibration",
            "datasets" or "diagnostics" => vi ? "Làm mới" : "Refresh",
            "evaluation" => vi ? "Chạy V1" : "Run V1",
            "replay" => vi ? "Mở bản phát lại" : "Open replay",
            _ => ""
        };
        var copy = controls.Where(c => page.Contains(c)).Select(c => c.Text).ToArray();
        if (marker.Length > 0) Check(copy.Contains(marker), "page language", marker);
        else
        {
            Check(copy.Any(t => !string.IsNullOrWhiteSpace(t)), "page text", id);
            if (PendingCopy.Add(id)) Console.WriteLine($"PENDING translation review for added page {id}");
        }
        bool dark = window.Settings.Theme == StudioTheme.Dark;
        Check(Hook<Control>(window, "ModeBadge").Text == (vi ? "MÔ PHỎNG" : "SYNTHETIC") &&
            Hook<Button>(window, "ThemeButton").Text == (vi ? dark ? "Giao diện: Tối" : "Giao diện: Sáng" :
                dark ? "Theme: Dark" : "Theme: Light") &&
            Hook<Button>(window, "LanguageButton").Text == (vi ? "Ngôn ngữ: Tiếng Việt" : "Language: English"),
            "chrome language", id);
        Check(window.BackColor.ToArgb() == (dark
            ? Color.FromArgb(16, 24, 39) : Color.FromArgb(244, 247, 250)).ToArgb(), "theme", id);

        var rail = Hook<Control>(window, "Rail");
        Check((string?)rail.GetType().GetProperty("SelectedId")!.GetValue(rail) == id, "selected rail entry", id);
        Check(controls.OfType<Button>().Where(Hook<Control>(window, "HeaderPanel").Contains).Take(3)
            .SequenceEqual([Hook<Button>(window, "NavToggleButton"), Hook<Button>(window, "ThemeButton"),
                Hook<Button>(window, "LanguageButton")]), "header tab order", id);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < buttons.Length; index++)
        {
            var button = buttons[index];
            string? localized = window.RegisteredPageIds[index] switch
            {
                "overview" => vi ? "Tổng quan" : "Overview",
                "monitor" => vi ? "Theo dõi" : "Monitor",
                "devices" => vi ? "Thiết bị" : "Devices",
                "map" => vi ? "Sơ đồ phòng" : "Room map",
                "camera" => vi ? "Máy ảnh" : "Camera",
                "calibration" => vi ? "Hiệu chuẩn" : "Calibration",
                "datasets" => vi ? "Bộ dữ liệu" : "Datasets",
                "evaluation" => vi ? "Đánh giá" : "Evaluation",
                "replay" => vi ? "Phát lại" : "Replay",
                "diagnostics" => vi ? "Chẩn đoán" : "Diagnostics",
                _ => null
            };
            if (localized != null) Check(button.AccessibleName == localized, "rail language", Name(button));
            Check(rail.GetType().GetMethod("PageButton", Hidden)!.Invoke(rail, [index]) == button,
                "registration tab order", Name(button));
            Check(button.Visible && button.Enabled && button.TabStop && !string.IsNullOrWhiteSpace(button.AccessibleName)
                && names.Add(button.AccessibleName), "rail name", Name(button));
            Check(collapsed ? button.Text.Length is 1 or 2 && button.Text.All(char.IsAsciiLetterOrDigit) &&
                codes.Add(button.Text) : button.Text == button.AccessibleName, "rail text", Name(button));
        }

        Traverse(window, controls, buttons, true);
        Traverse(window, controls, buttons, false);
        CheckBottomActions(window, controls, buttons.Last());
        Check(Collapsed(window) == collapsed && window.CurrentPageId == id, "rail restored", id);
        foreach (var c in Descendants(window).Where(c => c.Visible).ToArray())
        {
            Check(!c.Text.Contains('\uFFFD') && c.AccessibleName?.Contains('\uFFFD') != true, "encoding", Name(c));
            if (c.Parent is UpDownBase || c.HasChildren && c is not UpDownBase) continue;
            if (c is Label && string.IsNullOrWhiteSpace(c.Text)) continue;
            if (c is not (Label or ButtonBase or TextBoxBase or UpDownBase or ListControl or ListView or TrackBar))
            {
                if (c is not Panel) Check(BoundsOnScreen(c) is { Width: > 0, Height: > 0 }, "empty control", Name(c));
                continue;
            }
            Reveal(c);
            InView(window, c, "scroll");
            if (c is Label or ButtonBase && !string.IsNullOrWhiteSpace(c.Text)) TextFit(c);
            if (c.Enabled)
            {
                double ratio = Contrast(c.ForeColor, c.BackColor);
                double minimum = c.Font.SizeInPoints >= (c.Font.Bold ? 14 : 18) ? 3 : 4.5;
                Check(ratio >= minimum, "contrast", $"{Name(c)} {c.ForeColor.Name}/{c.BackColor.Name} {ratio:F2} < {minimum}");
            }
        }
    }

    private static readonly HashSet<string> PendingCopy = [];

    private static Control Active(Form window)
    {
        Control current = window;
        while (current is ContainerControl { ActiveControl: { } child }) current = child;
        // NumericUpDown delegates editing to a private child. The unit of tab
        // order and the rectangle that must fit include the spinner buttons.
        return current.Parent is UpDownBase spinner ? spinner : current;
    }

    // Dispatch the dialog key from the selected control. This exercises WinForms
    // container traversal without SendKeys, focus theft or a global keyboard hook.
    private static readonly MethodInfo DialogKey = typeof(Control).GetMethod("ProcessDialogKey", Hidden)!;

    private static List<Control> ExpectedStops(IEnumerable<Control> controls)
    {
        static bool Candidate(Control c) => c.Visible && c.Enabled && c.TabStop && c.CanSelect &&
            c.Parent is not UpDownBase;

        // A container with only decorative children can itself take a turn in
        // the cycle. Keep its stop even when a non-tabbable ancestor skips it.
        return controls.Where(Candidate).Where(c => c is not ContainerControl ||
            c is UpDownBase || !Descendants(c).Any(Candidate)).ToList();
    }

    private static void Traverse(StudioWindow window, Control[] controls, Button[] buttons, bool forward)
    {
        string direction = forward ? "Tab" : "Shift-Tab";
        var first = Hook<Button>(window, "NavToggleButton");
        var expected = ExpectedStops(controls);
        foreach (var c in controls.Where(c => c.Enabled && c.Parent is not UpDownBase &&
            c is ButtonBase or ComboBox or UpDownBase or ListBox or ListView or TrackBar or TextBox))
        {
            Check(c.TabStop && c.CanSelect, "missing tab stop", Name(c));
            Check(!string.IsNullOrWhiteSpace(c.AccessibleName) ||
                c is ButtonBase && !string.IsNullOrWhiteSpace(c.Text), "missing accessible name", Name(c));
        }

        first.Select();
        Check(Active(window) == first, "initial selection", direction);
        var seen = new List<Control>();
        for (int i = 0; i <= controls.Length; i++)
        {
            var current = Active(window);
            if (seen.Contains(current)) break;
            seen.Add(current);
            // A parked HWND has no native keyboard focus. Record where managed
            // selection alone lands, then require reachability after actual scrolling.
            if (current == window) break;
            if (Clip(window, current) != null)
            {
                beforeReveal++;
                if (verbose) Console.WriteLine($"OBSERVE {scenario} {direction} outside before reveal {Name(current)}");
            }
            Reveal(current);
            Check(Active(window) == current, "focus after scroll", Name(current));
            InView(window, current, direction);
            var key = forward ? Keys.Tab : Keys.Shift | Keys.Tab;
            bool handled = (bool)DialogKey.Invoke(current, [key])!;
            steps++;
            if (!handled) break;
        }
        Check(Active(window) == first && seen.Count > 1, "tab cycle", $"{direction} ends at {Name(Active(window))}");
        if (!forward) expected.Reverse();
        int start = expected.IndexOf(first);
        var ordered = expected.Skip(start).Concat(expected.Take(start)).ToList();
        var reached = seen.Where(expected.Contains).ToList();
        Check(ordered.SequenceEqual(reached), "tab order", $"{direction} expected={string.Join(",", ordered.Select(Name))} reached={string.Join(",", reached.Select(Name))}");
        foreach (var c in expected.Concat(buttons).Distinct())
            Check(seen.Contains(c), "unreachable", $"{direction} {Name(c)}");
    }

    private static void CheckBottomActions(StudioWindow window, Control[] controls, Button last)
    {
        var toggle = Hook<Button>(window, "NavToggleButton");
        bool original = Collapsed(window);
        void ChangeRail(bool collapsed)
        {
            toggle.PerformClick();
            // A page may post a second layout pass once the scrollbars settle.
            Application.DoEvents();
            Check(Collapsed(window) == collapsed, "rail transition", collapsed.ToString());
        }
        // Check the bottom page action independently even when the tab chain is broken.
        var content = Hook<Panel>(window, "ContentPanel");
        var bottom = controls.OfType<Button>().LastOrDefault(b => content.Contains(b) && b.Enabled);
        if (bottom != null)
        {
            bottom.Select();
            Reveal(bottom);
            Check(Active(window) == bottom, "page bottom focus", Name(bottom));
            InView(window, bottom, "page bottom");
            // Keep a page action selected while its viewport changes width.
            // A compact layout may intentionally replace the whole editor.
            ChangeRail(!original);
            if (bottom.Visible && bottom.Enabled)
            {
                Reveal(bottom);
                Check(Active(window) == bottom, "page focus after rail change", Name(bottom));
                InView(window, bottom, "page rail changed");
            }
            ChangeRail(original);
        }
        last.Select();
        Reveal(last);
        Check(Active(window) == last, "bottom focus", Name(last));
        InView(window, last, "bottom");
        foreach (bool state in new[] { !original, original })
        {
            ChangeRail(state);
            Check(Active(window) == last, "rail lost focus", Name(last));
            InView(window, last, "rail changed");
            Reveal(last);
            Check(Active(window) == last, "rail scroll focus", Name(last));
            InView(window, last, "rail scrolled");
        }
    }

    private static void Reveal(Control control)
    {
        for (var p = control.Parent; p != null; p = p.Parent)
        {
            if (p is not ScrollableControl { AutoScroll: true } scroll) continue;
            var before = scroll.AutoScrollPosition;
            scroll.ScrollControlIntoView(control);
            if (before != scroll.AutoScrollPosition) scrolls++;
        }
    }

    private static bool Contains(Rectangle outer, Rectangle inner) =>
        inner.Width > 0 && inner.Height > 0 && outer.Width > 0 && outer.Height > 0 &&
        inner.X >= outer.X && inner.Y >= outer.Y &&
        (long)inner.X + inner.Width <= (long)outer.X + outer.Width &&
        (long)inner.Y + inner.Height <= (long)outer.Y + outer.Height;

    private static Control? Clip(Control root, Control c)
    {
        var bounds = BoundsOnScreen(c);
        for (var p = c.Parent; p != null; p = p.Parent)
        {
            if (!Contains(ClientOnScreen(p), bounds)) return p;
            if (p == root) return null;
        }
        throw new InvalidOperationException("Disconnected control");
    }

    private static void InView(Control root, Control c, string phase)
    {
        Control? clip = Clip(root, c);
        Check(clip == null, phase + " clipped", clip == null ? "" :
            $"{Name(c)} {BoundsOnScreen(c)} outside {Name(clip)} {ClientOnScreen(clip)}");
    }

    private static void TextFit(Control c)
    {
        var size = ClientOnScreen(c).Size;
        int width = size.Width - c.Padding.Horizontal;
        int height = size.Height - c.Padding.Vertical;
        if (c is CheckBox or RadioButton) width -= (int)Math.Round(16 * c.DeviceDpi / 96d);
        using var surface = c.CreateGraphics();
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
        if (c is Label { UseMnemonic: false } or ButtonBase { UseMnemonic: false }) flags |= TextFormatFlags.NoPrefix;
        var measured = TextRenderer.MeasureText(surface, c.Text, c.Font, new Size(Math.Max(1, width), int.MaxValue), flags);
        bool fits = measured.Width <= width && measured.Height <= height;
        Check(fits, c is Label { AutoEllipsis: true } ? "ellipsis" : "text fit",
            $"{Name(c)} needs={Dimensions(measured)} available={width}x{height}");
    }

    private static double Contrast(Color a, Color b)
    {
        static double Linear(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        static double Y(Color c) => .2126 * Linear(c.R / 255d) + .7152 * Linear(c.G / 255d) + .0722 * Linear(c.B / 255d);
        double left = Y(a), right = Y(b);
        return (Math.Max(left, right) + .05) / (Math.Min(left, right) + .05);
    }

    // Isolate the two regressions from the size matrix and its unrelated findings.
    private static void Probe(bool negative)
    {
        using var parking = new Panel();
        using var window = new StudioWindow(new StudioFactory(), new StudioSettings());
        Park(parking, window);
        Button[] Buttons() => Descendants(Hook<Control>(window, "Rail")).OfType<Button>().ToArray();
        try
        {
            window.ClientSize = new Size(1600, 900);
            Application.DoEvents();
            var overview = Hook<Panel>(window, "ContentPanel").Controls.Cast<Control>().Single();
            if (negative) overview.TabStop = false;
            scenario = $"overview client={Dimensions(ClientOnScreen(window).Size)} TabStop={overview.TabStop}";
            Console.WriteLine($"Probe runtime={Environment.Version} dpi={window.DeviceDpi} {scenario}");
            var controls = Descendants(window).Where(c => c.Visible).ToArray();
            Traverse(window, controls, Buttons(), true);
            Traverse(window, controls, Buttons(), false);
            Console.WriteLine($"Overview tabSteps={steps}");

            var map = new MapPage(window, window.Settings);
            window.RegisterPage(map, "Room map", "Sơ đồ phòng");
            Wait(window.NavigateAsync(map.Id, CancellationToken.None));
            window.ClientSize = new Size(560, 400);
            Application.DoEvents();
            var toggle = (Button)map.Controls["toggle"]!;
            if (negative) toggle.Enabled = false;
            scenario = $"map client={Dimensions(ClientOnScreen(window).Size)} enabled={toggle.Enabled}";
            Check(toggle.Visible, "compact toggle", scenario);
            CheckEditor(window, map, Buttons(), Collapsed(window));
            Console.WriteLine($"{scenario} cases={cases} inspector={map.Controls["inspector"]!.Visible} canvas={map.Controls["canvas"]!.Visible}");
        }
        finally { Shutdown(window, "probe"); }
    }

    private static int Ink(Label label)
    {
        using var image = new Bitmap(label.Width, label.Height);
        label.DrawToBitmap(image, label.ClientRectangle);
        var background = image.GetPixel(0, 0);
        int ink = 0;
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
            if (image.GetPixel(x, y) != background) ink++;
        return ink;
    }

    private static void CheckReadout()
    {
        var type = typeof(StudioWindow).Assembly.GetType("Csi.Research.Studio.ReadoutRow", true)!;
        using var row = (Control)Activator.CreateInstance(type)!;
        row.CreateControl();
        var grid = (TableLayoutPanel)row.Controls[0];
        foreach (int width in new[] { 480, 205, 201, 200, 199, 190, 148, 190, 199, 200, 201, 205, 480 })
        {
            row.Width = width;
            foreach (var caption in new[] { "Signal sequence", "Thời gian đã trôi qua" })
            {
                type.GetMethod("SetCaption")!.Invoke(row, [caption]);
                foreach (var text in new[] { "123,456,789", "9,223,372,036,854,775,807", "18.446.744.073.709.551.615", "18,446,744,073,709,551,615", "1" })
                {
                    type.GetMethod("SetValue")!.Invoke(row, [text, Type.Missing]);
                    var labels = grid.Controls.OfType<Label>().ToArray();
                    Check(row.AccessibleName == $"{caption}: {text}" &&
                        labels[1].AccessibleName == text && (string?)type.GetProperty("ValueText")!.GetValue(row) == text &&
                        labels[1].Text.ReplaceLineEndings("") == text, "readout content", text);
                    using var reference = new Label
                    {
                        Size = new Size(480, 180), Font = labels[1].Font, Text = labels[1].Text,
                        TextAlign = labels[1].TextAlign, BackColor = labels[1].BackColor, ForeColor = labels[1].ForeColor
                    };
                    int actual = Ink(labels[1]);
                    Check(actual > 0 && actual == Ink(reference), "readout pixels", $"{width} {text}");
                    var preferred = labels[1].GetPreferredSize(new Size(labels[1].Width, 0));
                    Check(labels[1].Height >= preferred.Height, "preferred readout height", $"{width} {text}");
                    Check(!labels[0].Bounds.IntersectsWith(labels[1].Bounds), "readout overlap", text);
                    foreach (var label in labels)
                    {
                        var need = TextRenderer.MeasureText(label.Text, label.Font,
                            new Size(label.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                        Check(grid.ClientRectangle.Contains(label.Bounds) && need.Width <= label.Width &&
                            need.Height <= label.Height, "readout fit", $"{width} {label.Text}");
                    }
                }
            }
        }
    }

    private static void SelfTest()
    {
        CheckReadout();
        CheckDisabledCaptions();
        var box = new Rectangle(-10, 15, 80, 40);
        Check(Contains(box, box), "exact", "");
        foreach (var delta in new[] { new Point(-1, 0), new Point(1, 0), new Point(0, -1), new Point(0, 1) })
            Check(!Contains(box, new Rectangle(box.Location + (Size)delta, box.Size)), "one pixel", delta.ToString());
        Check(!Contains(box, new Rectangle(0, 20, 0, 1)), "zero width", "");
        Check(!Contains(box, new Rectangle(0, 20, 1, 0)), "zero height", "");
        Check(!Contains(box, new Rectangle(1, 20, int.MaxValue, 1)), "overflow width", "");
        Check(!Contains(box, new Rectangle(1, 20, 1, int.MaxValue)), "overflow height", "");
        var far = new Rectangle(int.MaxValue - 8, int.MaxValue - 8, 10, 10);
        Check(Contains(far, far) && !Contains(far, far with { Width = 11 }), "overflow outer edges", "");
        using var root = new Panel { Size = new Size(100, 100) };
        var parent = new Panel { Bounds = new Rectangle(1, 0, 100, 100), Parent = root };
        var leaf = new Panel { Bounds = new Rectangle(0, 0, 100, 100), Parent = parent };
        root.CreateControl();
        Check(Clip(root, leaf) == root, "grandparent clip", "");
        parent.Left = 0;
        Check(Clip(root, leaf) == null, "nested exact", "");
        leaf.Width = 0;
        Check(Clip(root, leaf) != null, "nested empty", "");
        leaf.Size = new Size(100, 0);
        Check(Clip(root, leaf) != null, "nested zero height", "");
        Check(Contrast(Color.White, Color.Black) == 21 && Contrast(Color.Gray, Color.Gray) == 1, "contrast reference", "");
        using var form = new Form { TopLevel = false, Parent = root, Visible = true };
        var first = new Button { Parent = form, TabIndex = 0 };
        var group = new UserControl { Parent = form, TabIndex = 1 };
        var number = new NumericUpDown { Parent = group };
        var last = new Button { Parent = form, TabIndex = 2 };
        Check(ExpectedStops(Descendants(form)).SequenceEqual([first, number, last]), "spinner order", "");
        first.Select();
        DialogKey.Invoke(first, [Keys.Tab]);
        Check(Active(form) == number, "nested spinner tab", "");
        DialogKey.Invoke(number, [Keys.Shift | Keys.Tab]);
        Check(Active(form) == first, "nested spinner shift tab", "");
        group.TabStop = false;
        DialogKey.Invoke(first, [Keys.Tab]);
        Check(Active(form) == last, "non-tabbable container skips subtree", "");

        number.Visible = false;
        var row = new UserControl { Parent = group };
        var layout = new Panel { Parent = row };
        layout.Controls.Add(new Label());
        layout.Controls.Add(new Button { Enabled = false });
        Check(ExpectedStops(Descendants(form)).SequenceEqual([first, row, last]), "skipped composite expected", "");
        first.Select();
        DialogKey.Invoke(first, [Keys.Tab]);
        Check(Active(form) == last, "skipped composite forward", "");
        DialogKey.Invoke(last, [Keys.Shift | Keys.Tab]);
        Check(Active(form) == first, "skipped composite reverse", "");
        group.TabStop = true;
        DialogKey.Invoke(first, [Keys.Tab]);
        Check(Active(form) == row, "composite tab", "");
        last.Select();
        DialogKey.Invoke(last, [Keys.Shift | Keys.Tab]);
        Check(Active(form) == row, "composite shift tab", "");
        Check(ExpectedStops(Descendants(form)).SequenceEqual([first, row, last]), "composite order", "");

        var physical = new Size(420, 280);
        form.MinimumSize = new Size(525, 350);
        form.Size = physical;
        Check(Constrain(physical, form.MinimumSize, 96) == physical, "96 DPI exact request", "");
        Check(Constrain(physical, form.MinimumSize, 120) == BoundsOnScreen(form).Size &&
            BoundsOnScreen(form).Size == form.MinimumSize, "native minimum clamp", "");
        Check(Constrain(new Size(600, 280), form.MinimumSize, 120) == new Size(600, 350),
            "one-axis minimum clamp", "");
        TestMapEditor();
    }

    private static void TestMapEditor()
    {
        using var host = new StudioWindow(new StudioFactory(), new StudioSettings());
        using var parking = new Panel { Size = new Size(400, 300) };
        using var map = new MapPage(host, host.Settings) { Parent = parking, Dock = DockStyle.Fill };
        parking.CreateControl();
        if (IsWindowVisible(parking.Handle)) throw new InvalidOperationException();
        Wait(map.ActivateAsync(CancellationToken.None));
        var toggle = (Button)map.Controls["toggle"]!;
        int inspections = 0;
        toggle.Enabled = false;
        Check(InspectEditor(map, () => inspections++) == "open" && inspections == 0,
            "disabled editor toggle", "");
        toggle.Enabled = true;
        Check(InspectEditor(map, () => inspections++) == null && inspections == 1,
            "editor round trip", "");
        Check(InspectEditor(map, () => toggle.Enabled = false) == "restore",
            "disabled plan toggle", "");
        Wait(map.DeactivateAsync());
    }
}
