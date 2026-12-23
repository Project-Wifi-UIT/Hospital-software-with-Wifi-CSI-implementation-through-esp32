using Csi.Research;
using Csi.Research.Studio;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class Program
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        // Explicit compatibility run in addition to the normal PerMonitorV2 test.
        if (args is ["--logical-96"])
        {
            Require(Application.SetHighDpiMode(HighDpiMode.DpiUnaware), "Select logical 96 DPI");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using var probe = new Control();
            Require(probe.DeviceDpi == 96, "Logical DPI");
        }

        else ApplicationConfiguration.Initialize();
        try
        {
            foreach (var language in Enum.GetValues<StudioLanguage>())
            foreach (var theme in Enum.GetValues<StudioTheme>())
                Run(new StudioSettings(theme, language));
            Console.WriteLine($"PASS {checks} checks");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void Require(bool ok, string message)
    {
        checks++;
        if (!ok) throw new InvalidOperationException(message);
    }

    private static T Find<T>(Control page, string name) where T : Control =>
        (T)page.Controls.Find(name, true).Single();

    private static T PrivateField<T>(object source, string name) =>
        (T)source.GetType().GetField(name, Private)!.GetValue(source)!;

    private static void Run(StudioSettings settings)
    {
        using var host = new StudioWindow(new StudioFactory(), settings)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(SystemInformation.VirtualScreen.Left - 3000, -3000),
            ShowInTaskbar = false,
            Opacity = 0,
            Size = new Size(420, 280)
        };
        var page = new MapPage(host, settings);
        host.RegisterPage(page, "Map", "Sơ đồ");
        host.Show();
        host.NavigateAsync("map", default).GetAwaiter().GetResult();
        Application.DoEvents();
        Require(host.Opacity == 0 && !host.Bounds.IntersectsWith(SystemInformation.VirtualScreen), "Offscreen");
        var rail = PrivateField<Button>(host, "navToggleButton");
        var canvas = Find<Control>(page, "canvas");
        var inspector = Find<Panel>(page, "inspector");
        var fields = Find<Panel>(page, "fields");
        Button Button(string key) => Find<Button>(page, key);
        NumericUpDown Number(string key) => Find<NumericUpDown>(page, key);
        void Invoke(string key)
        {
            var button = Button(key);
            inspector.ScrollControlIntoView(button);
            Reachable(button);
            Require(button.Enabled, key);
            button.PerformClick();
        }

        var navigation = PrivateField<Control>(host, "rail");
        Require(navigation.Width == (host.ClientSize.Width < 560 ? 56 : 208), "Initial responsive rail");
        // Exercise the breakpoint even when the scaled minimum starts on its narrow side.
        host.Size = new Size(630, 420);
        Application.DoEvents();
        Require(navigation.Width == (host.ClientSize.Width < 560 ? 56 : 208), "Responsive rail after resize");
        host.Size = new Size(420, 280);
        Application.DoEvents();
        Require(navigation.Width == (host.ClientSize.Width < 560 ? 56 : 208), "Responsive rail on return");
        for (int i = 0; i < 3; i++)
        {
            page.Parent!.Padding = Padding.Empty;
            if (i < 2 && navigation.Width != (i == 0 ? 56 : 208)) rail.PerformClick();
            if (i == 2) host.Size = new Size(1510, 920);
            Application.DoEvents();
            Console.WriteLine($"{settings.Language} {settings.Theme} DPI {host.DeviceDpi} host {host.Size} page {page.Size}");
            if (i < 2)
            {
                Require(host.Size == new Size(420 * host.DeviceDpi / 96, 280 * host.DeviceDpi / 96), "Host minimum");
                Require(page.Width == host.ClientSize.Width - (i == 0 ? 56 : 208) && page.Height >= 120, "Rail geometry");
                int targetWidth = i == 0 ? 348 : 196;
                if (host.DeviceDpi == 96) Require(page.Width == targetWidth, "96 DPI rail width");
                page.Parent.Padding = new Padding(0, 0, Math.Max(0, page.Width - targetWidth), page.Height - 120);
                Require(page.Size == new Size(targetWidth, 120), "Constrained rail geometry");
                Console.WriteLine($"Constrained page {page.Size}");
                Reachable(Button("toggle"));
                Require(Button("toggle").Focus(), "Toggle focus");
                Key(Button("toggle"), Keys.Space);
                Require(inspector.Visible && !canvas.Visible, "Open with Space");
            }
            else Require(canvas.Visible && inspector.Visible && !Button("toggle").Visible, "Wide layout");
            foreach (var button in page.Controls.OfType<Button>().Where(b => b.Visible))
            {
                Reachable(button);
                Require(TextRenderer.MeasureText(button.Text, button.Font).Width + 6 <= button.Width, "Toolbar " + button.Text);
            }
            Invoke("level");
            VerifyFields(fields, inspector);
            Invoke("removeLevel");
            Invoke("mezzanine");
            Number("elevation").Value = 215;
            Number("width").Value = 800;
            Number("depth").Value = 500;
            Invoke("device");
            Invoke("device");
            Invoke("link");
            Require(Button("link").Text == (settings.Language == StudioLanguage.English ? "Unlink" : "Bỏ liên kết"), "Directed pair");
            var items = Find<ComboBox>(page, "items");
            items.SelectedIndex = 0;
            Require(Button("link").Text == (settings.Language == StudioLanguage.English ? "Link" : "Liên kết"), "Reverse independent");
            Invoke("link");
            VerifyFields(fields, inspector);
            Invoke("camera");
            Find<TextBox>(page, "label").Text = "Cam A";
            Require(items.Text.EndsWith("Cam A"), "Renamed camera");
            Invoke("obstacle");
            Number("objectWidth").Value = 80;
            Number("objectDepth").Value = 60;
            Number("x").Value = 360;
            Number("y").Value = 220;
            Require(Number("x").Maximum == 720 && Number("y").Maximum == 440, "Obstacle footprint");
            VerifyFields(fields, inspector);
            if (i < 2) Invoke("toggle");
            Reachable(canvas);
            Require(canvas.Focus(), "Canvas focus");
            Key(canvas, Keys.Right);
            Require(Number("x").Value == 370, "Keyboard snap");
            Key(canvas, Keys.Left);
            Key(canvas, Keys.Home);
            var p = new Point(canvas.Width / 2, canvas.Height / 2);
            Pointer(canvas, p, new Point(p.X + 12, p.Y));
            Require(Number("x").Value > 360 && Number("x").Value % 10 == 0, "Drag with snap");
            Key(canvas, Keys.Space);
            Require(items.SelectedIndex == 0, "Cycle by keyboard");
            Key(canvas, Keys.Add);
            Require(PrivateField<float>(canvas, "zoom") > 1, "Keyboard zoom");
            var beforePan = PrivateField<PointF>(canvas, "pan");
            Pointer(canvas, new Point(1, 1), new Point(15, 10), true);
            Require(PrivateField<PointF>(canvas, "pan") == beforePan + new SizeF(14, 9), "Drag background");
            using var image = new Bitmap(canvas.Width, canvas.Height);
            canvas.DrawToBitmap(image, canvas.ClientRectangle);
            Require(image.GetPixel(1, 1).ToArgb() != Color.Transparent.ToArgb(), "Rendered");
            Key(canvas, Keys.Home);
            Require(PrivateField<float>(canvas, "zoom") == 1 && PrivateField<PointF>(canvas, "pan") == PointF.Empty, "Reset view");
            if (i < 2) Invoke("toggle");
            var snap = Find<CheckBox>(page, "snap");
            Require(snap.Focus(), "Snap focus");
            Key(snap, Keys.Space);
            Require(!snap.Checked, "Disable snapping");
            if (i < 2) Invoke("toggle");
            canvas.Focus();
            decimal previousX = Number("x").Value;
            Key(canvas, Keys.Right);
            Require(Number("x").Value == previousX + 1, "Single centimetre when free");
            if (i < 2) Invoke("toggle");
            snap.Checked = true;
            items.SelectedIndex = 0;
            Invoke("remove");
            Require(!Button("link").Enabled, "Removed device");
            var floors = Find<ComboBox>(page, "levels");
            floors.SelectedIndex = 0;
            Require(items.Items.Count == 0, "Separate levels");
            floors.SelectedIndex = floors.Items.Count - 1;
            Require(items.Items.Count == 3 && Number("elevation").Value == 215, "Restored mezzanine");
            if (i < 2) Invoke("toggle");
        }

        void Send(StudioSnapshot snapshot) =>
            PrivateField<Action<StudioSnapshot>>(host, "SnapshotReceived").Invoke(snapshot);
        static StudioSnapshot Sample(string from, string to) =>
            new(StudioState.Running, [new(Guid.NewGuid(), 1, 1,
                [new LinkSample(from, to, null, null, null, null, 1)], null, "", null)], 0);
        var observed = PrivateField<Label>(page, "observed");
        Send(Sample("A", "B"));
        Require(observed.Text == "A → B", "Latest");
        Send(Sample("C", "D"));
        Require(observed.Text == "C → D", "Session replacement");
        Send(new(StudioState.Running, [], 0));
        Require(!observed.Text.Contains('→'), "Empty frame clears");
        Send(Sample("D", "C"));
        Send(new(StudioState.Disconnected, [], 0));
        Require(!observed.Text.Contains('→'), "Disconnect clears");
        host.NavigateAsync("overview", default).GetAwaiter().GetResult();
        int paints = 0;
        canvas.Invalidated += (_, _) => paints++;
        string previous = observed.Text;
        Send(Sample("E", "F"));
        Color original = canvas.BackColor;
        string caption = Button("device").Text;
        PrivateField<Button>(host, "themeButton").PerformClick();
        PrivateField<Button>(host, "languageButton").PerformClick();
        Require(previous == observed.Text && paints == 0, "No hidden updates");
        host.NavigateAsync("map", default).GetAwaiter().GetResult();
        Require(observed.Text == "E → F", "Latest on activation");
        Require(canvas.BackColor != original && Button("device").Text != caption, "Settings on activation");
        host.NavigateAsync("overview", default).GetAwaiter().GetResult();
        page.Dispose();
        foreach (string key in new[] { "SnapshotReceived", "SettingsChanged" })
            Require(PrivateField<Delegate?>(host, key)?.GetInvocationList().All(d => d.Target != page) != false, "Detached " + key);
    }

    private static void VerifyFields(Panel fields, Panel inspector)
    {
        inspector.AutoScrollPosition = new Point(0, int.MaxValue / 2);
        Application.DoEvents();
        Require(fields.Bottom <= inspector.ClientSize.Height, $"Scroll bottom {fields.Bounds} {inspector.ClientSize}");
        inspector.AutoScrollPosition = Point.Empty;
        Require(fields.Top == 0 && !inspector.HorizontalScroll.Visible, "Scroll top and width");
        int bottom = 0;
        foreach (Control control in fields.Controls)
        {
            Require(control.Top >= bottom, "No overlap");
            bottom = control.Bottom;
            if (control is Button or CheckBox)
                Require(TextRenderer.MeasureText(control.Text, control.Font).Width + (control is CheckBox ? 20 : 6) <= control.Width, "Caption " + control.Text);
            if (control is Label)
                Require(TextRenderer.MeasureText(control.Text, control.Font, new Size(control.Width, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height <= control.Height, "Wrap " + control.Text);
            if (!control.Enabled || !control.TabStop) continue;
            inspector.ScrollControlIntoView(control);
            Reachable(control);
        }
        var stops = fields.Controls.Cast<Control>().Where(c => c.TabStop && c.Enabled).ToArray();
        var page = inspector.Parent!;
        var observed = PrivateField<Label>(page, "observed");
        Require(stops[0].Focus(), "Focus level");
        inspector.ScrollControlIntoView(observed);
        int position = fields.Top;
        observed.Text = "B → A";
        Require(Math.Abs(fields.Top - position) <= observed.Height, "Telemetry preserves scroll");
        Require(stops.Last().Name == "frameHeading", "Footer reachable by Tab");
        var before = Find<Control>(page, "canvas").Visible ? Find<Control>(page, "canvas") : Find<Button>(page, "fit");
        Require(before.Focus(), "Focus before fields");
        Key(before, Keys.Tab);
        foreach (var control in stops)
        {
            Require(control.ContainsFocus, "Tab order " + control.Name);
            Reachable(control);
            if (control.Name == "frameHeading")
            {
                Key(control, Keys.End);
                Require(fields.Bottom <= inspector.ClientSize.Height, "End reveals help");
                Key(control, Keys.Home);
                Require(fields.Top == 0, "Home reaches level");
                Key(control, Keys.PageDown);
                Require(fields.Top < 0, "PageDown scrolls");
                Key(control, Keys.PageUp);
                Require(fields.Top == 0, "PageUp returns");
            }
            Key(control, Keys.Tab);
        }
    }

    private static void Reachable(Control control)
    {
        Require(control.Visible && control.Width > 0 && control.Height > 0, "Visible " + control.Name);
        var bounds = control.RectangleToScreen(control.ClientRectangle);
        for (Control child = control; child.Parent is { } parent; child = parent)
        {
            var area = parent.RectangleToScreen(parent.ClientRectangle);
            Require(area.Contains(bounds), $"Clipped {control.Name} by {parent.Name} {bounds} {area}");
            Point point = parent.PointToClient(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
            // A zero-opacity layered top-level window is intentionally transparent to native hit tests.
            Require(parent is Form ? parent.Controls.Cast<Control>().First(c => c.Visible && c.Bounds.Contains(point)) == child :
                parent.GetChildAtPoint(point, GetChildAtPointSkip.Invisible) == child, $"Pointer {control.Name} parent {parent.GetType().Name} at {point} expected {child.GetType().Name}, got {parent.GetChildAtPoint(point, GetChildAtPointSkip.Invisible)?.GetType().Name}, bounds {child.Bounds}, visible {child.Visible}");
        }
    }

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint handle, int message, nint key, nint data);

    [DllImport("user32.dll")]
    private static extern nint GetFocus();

    private static void Key(Control control, Keys key)
    {
        Require(control.ContainsFocus, $"Key {key} focus {control.Name}");
        control = Control.FromHandle(GetFocus()) ?? control;
        var message = Message.Create(control.Handle, 0x100, (int)key, 1);
        if (!control.PreProcessMessage(ref message))
            SendMessage(control.Handle, 0x100, (int)key, 1);
        SendMessage(control.Handle, 0x101, (int)key, 1);
    }

    private static void Pointer(Control control, Point from, Point to, bool middle = false)
    {
        static int Pack(Point p) => (p.Y << 16) | (p.X & 65535);
        int button = middle ? 16 : 1;
        SendMessage(control.Handle, middle ? 0x207 : 0x201, button, Pack(from));
        SendMessage(control.Handle, 0x200, button, Pack(to));
        SendMessage(control.Handle, middle ? 0x208 : 0x202, 0, Pack(to));
    }
}
