using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Csi.Research;
using Csi.Research.Studio.Datasets;
using Csi.Research.Studio;

namespace AccessibilityChecks;

internal static partial class Program
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly Dictionary<string, int> Failures = [];
    private static bool verbose;
    private static bool logical96;
    private static string scenario = "self-test";
    private static int checks, cases, steps, scrolls, adjusted, minimumClamps, beforeReveal;

    [STAThread]
    private static int Main(string[] args)
    {
        verbose = args.Contains("--verbose");
        logical96 = args.Contains("--logical-96");
        try
        {
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            SelfTest();
            Console.WriteLine($"Self-test {checks} checks, {Failures.Values.Sum()} failures");
            if (Failures.Count != 0) return 2;
            if (args.Contains("--self-test")) return 0;

            if (args.Contains("--probe") || args.Contains("--negative-probe"))
                Probe(args.Contains("--negative-probe"));
            else
            {
                foreach (var language in Enum.GetValues<StudioLanguage>())
                foreach (var theme in Enum.GetValues<StudioTheme>())
                {
                    var settings = new StudioSettings(theme, language);
                    Run(settings, startup: true);
                    Run(settings, startup: false);
                }
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"INCOMPLETE {scenario} {error.GetBaseException().GetType().Name}");
            foreach (var frame in new StackTrace(error.GetBaseException(), false).GetFrames())
                Console.Error.WriteLine(frame.GetMethod()?.Name);
            return 2;
        }

        foreach (var (kind, count) in Failures) Console.WriteLine($"{kind} failures={count}");
        int failed = Failures.Values.Sum();
        Console.WriteLine($"cases={cases} tabSteps={steps} scrollChanges={scrolls} outsideBeforeReveal={beforeReveal} adjustedSizes={adjusted} minimumClamps={minimumClamps} passed={checks - failed} failed={failed} elapsed={Clock.Elapsed}");
        Console.WriteLine("Pending: other DPI, monitor changes, maximize, native focus, screen reader and rendered pixels.");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string kind, string detail)
    {
        checks++;
        if (ok) return;
        int count = Failures[kind] = Failures.GetValueOrDefault(kind) + 1;
        if (verbose || count <= 3) Console.WriteLine($"FAIL {scenario} {kind} {detail}");
    }

    // Invoke the real composition seam without running Main or granting another friend assembly.
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T Hook<T>(StudioWindow window, string name) =>
        (T)typeof(StudioWindow).GetProperty(name, Hidden)!.GetValue(window)!;

    private static StudioWindow Startup(StudioSettings settings)
    {
        var scratch = Directory.CreateTempSubdirectory("studio-accessibility-");
        try
        {
            var store = new StudioSettingsStore(scratch.FullName);
            if (!store.TrySave(settings)) throw new IOException();
            var entry = typeof(StudioWindow).Assembly.GetType("Csi.Research.Studio.Program", true)!;
            var factory = entry.GetMethod("CreateWindow", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                [typeof(StudioSettingsStore)])!;
            return (StudioWindow)factory.Invoke(null, [store])!;
        }
        finally
        {
            // No settings buttons are invoked in the startup host.
            File.Delete(Path.Combine(scratch.FullName, "settings.json"));
            scratch.Delete();
        }
    }

    private static StudioWindow Supplemental(StudioSettings settings)
    {
        var window = new StudioWindow(new StudioFactory(_ => new SyntheticBackend()), settings);
        window.RegisterPage(new CameraPage(new TestPreview(), settings), "Camera", "Máy ảnh");
        window.RegisterPage(new DatasetsPage(initial: settings), DatasetsPage.EnglishName, DatasetsPage.VietnameseName);
        window.RegisterPage(new EvaluationPage(settings: settings), "Evaluation", "Đánh giá");
        window.RegisterPage(new ReplayPage(settings: settings), "Replay", "Phát lại");
        // Make the bottom actions reachable without connecting any mode or saving settings.
        window.RegisterPage(new DiagnosticsPage(settings: settings, requestSettings: _ => { },
            requestMode: _ => { }, available: mode => mode == ResearchMode.Synthetic), "Diagnostics", "Chẩn đoán");
        return window;
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(IntPtr handle, int index);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr handle, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
        internal readonly Size Size => new(checked(Right - Left), checked(Bottom - Top));
    }

    private static Rectangle BoundsOnScreen(Control c)
    {
        if (!GetWindowRect(c.Handle, out var bounds)) throw new InvalidOperationException("GetWindowRect");
        return new Rectangle(new Point(bounds.Left, bounds.Top), bounds.Size);
    }

    private static Rectangle ClientOnScreen(Control c)
    {
        if (!GetClientRect(c.Handle, out var client)) throw new InvalidOperationException("GetClientRect");
        return new Rectangle(c.PointToScreen(Point.Empty), client.Size);
    }

    private static void Park(Panel parking, StudioWindow window)
    {
        // An unparented child Panel lives under WinForms' hidden parking window. Managed
        // visibility enables real layout and selection without a visible top-level form.
        parking.Size = new Size(5000, 3200);
        parking.CreateControl();
        if (IsWindowVisible(parking.Handle)) throw new InvalidOperationException();
        window.TopLevel = false;
        window.StartPosition = FormStartPosition.Manual;
        parking.Controls.Add(window);
        window.Visible = true;
        if (IsWindowVisible(window.Handle) || !window.Visible) throw new InvalidOperationException();
    }

    private static void Shutdown(StudioWindow window, string host)
    {
        var shutdown = (Task<bool>)typeof(StudioWindow).GetMethod("ShutdownCoreAsync", Hidden)!.Invoke(window, null)!;
        Wait(shutdown);
        Check(shutdown.Result, "shutdown", host);
    }

    private static void Run(StudioSettings settings, bool startup)
    {
        string host = $"{(startup ? "startup" : "supplemental")} {settings.Language} {settings.Theme}";
        scenario = host;
        using var parking = new Panel();
        using var window = startup ? Startup(settings) : Supplemental(settings);
        Park(parking, window);
        try
        {
            var ids = window.RegisteredPageIds;
            Console.WriteLine($"{host} dpi={window.DeviceDpi} minimum={Dimensions(window.MinimumSize)} pages={string.Join(",", ids)}");
            Check(window.Settings == settings && window.AutoScaleMode == AutoScaleMode.Dpi &&
                (logical96 ? Application.HighDpiMode == HighDpiMode.DpiUnaware && window.DeviceDpi == 96
                           : Application.HighDpiMode == HighDpiMode.PerMonitorV2), "settings/DPI", host);
            if (Hook<StudioSession>(window, "Session").Mode != ResearchMode.Synthetic)
                throw new InvalidOperationException("Unexpected session mode");
            var sample = new TaskCompletionSource();
            void OnSample(StudioSnapshot snapshot)
            {
                if (snapshot.State == StudioState.Running && !snapshot.Signals.IsDefaultOrEmpty)
                    sample.TrySetResult();
            }
            window.SnapshotReceived += OnSample;
            try { Wait(sample.Task); }
            finally { window.SnapshotReceived -= OnSample; }
            foreach (int width in new[] { 559, 560 })
            {
                window.ClientSize = new Size(width, 400);
                var achieved = ClientOnScreen(window).Size;
                if (achieved.Width == width)
                    Check(Collapsed(window) == (width < 560), "automatic rail", Dimensions(achieved));
                else Console.WriteLine($"PENDING {host} automatic rail width={width} actual={Dimensions(achieved)}");
            }
            if (startup)
                foreach (string id in new[] { "overview", "monitor", "devices", "map", "camera", "calibration",
                    "datasets", "evaluation", "replay", "diagnostics" })
                    Check(ids.Contains(id), "registration", id);

            foreach (string id in startup ? ids : ids.Where(id => id != "overview"))
            {
                scenario = $"{host} {id}";
                Wait(window.NavigateAsync(id, CancellationToken.None));
                var page = Hook<Panel>(window, "ContentPanel").Controls.Cast<Control>().Single();
                Check(window.CurrentPageId == id && page.Visible, "navigation", id);
                if (!startup && page is CameraPage) StartTestPreview(page);
                Exercise(window, page, scenario, id);
                if (!startup && page is CameraPage) StopTestPreview(page);
            }
        }
        finally { Shutdown(window, host); }
    }

    private static void Wait(Task task)
    {
        var limit = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (limit.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException();
            Application.DoEvents();
            Thread.Sleep(1);
        }
        task.GetAwaiter().GetResult();
        Application.DoEvents();
    }

    private static string Dimensions(Size size) => $"{size.Width}x{size.Height}";

    private static Size Constrain(Size request, Size minimum, int dpi) => dpi == 96 ? request :
        new Size(Math.Max(request.Width, minimum.Width), Math.Max(request.Height, minimum.Height));

    private static bool Collapsed(StudioWindow window)
    {
        var rail = Hook<Control>(window, "Rail");
        return (bool)rail.GetType().GetProperty("Collapsed")!.GetValue(rail)!;
    }

    private static void Exercise(StudioWindow window, Control page, string prefix, string id)
    {
        var rail = Hook<Control>(window, "Rail");
        var toggle = Hook<Button>(window, "NavToggleButton");
        var buttons = Descendants(rail).OfType<Button>().ToArray();
        Check(buttons.Length == window.RegisteredPageIds.Count, "rail count", id);
        int Logical(int x) => window.LogicalToDeviceUnits(x);
        var physical = new Size(420, 280);
        var logical = new Size(Logical(420), Logical(280));
        (string Request, Size Size)[] sizes = [
            ("outer", physical), ("client", physical), ("outer", logical),
            ("client", new(559, 400)), ("client", new(560, 400)),
            ("client", new(Logical(779), 600)), ("client", new(Logical(780), 600)),
            ("client", new(Logical(799), 600)), ("client", new(Logical(800), 600)),
            ("client", new(1024, 640)), ("client", new(1600, 900)),
            ("outer", new(1920, 1080)), ("client", new(1920, 1080)), ("client", new(3840, 2160))];
        foreach (var (request, size) in sizes.Distinct())
        {
            // Setting Form.ClientSize can cache an impossible size when Windows caps the
            // outer bounds. Request the equivalent outer size and read both HWND rectangles.
            var frame = BoundsOnScreen(window).Size - ClientOnScreen(window).Size;
            var requestedOuter = request == "outer" ? size : size + frame;
            window.Size = requestedOuter;
            foreach (bool collapsed in new[] { false, true })
            {
                if (Collapsed(window) != collapsed) toggle.PerformClick();
                window.PerformLayout();
                Application.DoEvents();
                var outer = BoundsOnScreen(window).Size;
                var client = ClientOnScreen(window).Size;
                var minimum = window.MinimumSize;
                scenario = $"{prefix} {request}={Dimensions(size)} actual={Dimensions(outer)} client={Dimensions(client)} minimum={Dimensions(minimum)} page={Dimensions(ClientOnScreen(page).Size)} dpi={page.DeviceDpi} {(collapsed ? "collapsed" : "expanded")}";
                Console.WriteLine($"CASE {scenario}");
                var achieved = request == "outer" ? outer : client;
                var expected = Constrain(requestedOuter, minimum, window.DeviceDpi);
                if (size == physical || size == logical)
                    Check(outer == expected && client == expected - frame, "minimum size",
                        $"expected outer={Dimensions(expected)} client={Dimensions(expected - frame)}");
                if (achieved != size)
                {
                    adjusted++;
                    bool clamped = expected != requestedOuter && outer == expected && client == expected - frame;
                    if (clamped) minimumClamps++;
                    Console.WriteLine($"PENDING {(clamped ? "clamped to declared minimum" : "requested size unavailable")}, inspecting actual size only {scenario}");
                }
                Check(outer == window.Size && client == window.ClientSize && !IsWindowVisible(window.Handle),
                    "native bounds/visibility", id);
                Check(page.DeviceDpi == window.DeviceDpi && page.DeviceDpi > 0, "page/DPI", id);
                InView(window, page, "page");
                Check(Collapsed(window) == collapsed, "rail state", id);
                Inspect(window, page, buttons, collapsed, id);
                cases++;

                // The compact plan hides the editor, including its last actions.
                if (page is MapPage map) CheckEditor(window, map, buttons, collapsed);
            }
        }
    }

    private static void CheckEditor(StudioWindow window, MapPage map, Button[] buttons, bool collapsed)
    {
        if (!map.Controls["toggle"]!.Visible && map.Controls["inspector"]!.Visible &&
            map.Controls["canvas"]!.Visible) return;
        scenario += " editor";
        string? failure = InspectEditor(map, () => Inspect(window, map, buttons, collapsed, map.Id));
        Check(failure == null, "map editor transition", failure ?? "");
        if (failure == null) cases++;
    }

    private static string? InspectEditor(MapPage map, Action inspect)
    {
        var toggle = (Button)map.Controls["toggle"]!;
        var inspector = map.Controls["inspector"]!;
        var canvas = map.Controls["canvas"]!;

        // IsWindowVisible is always false under the parking window. Check each
        // direct child's own WS_VISIBLE bit and the active pane's native bounds.
        const int GwlStyle = -16, WsVisible = 0x10000000;
        static bool Shown(Control c) => c.IsHandleCreated && (GetWindowLongW(c.Handle, GwlStyle) & WsVisible) != 0;
        bool View(Control active, Control hidden) =>
            toggle.Visible && Shown(toggle) && active.Visible && Shown(active) &&
            !hidden.Visible && !Shown(hidden) && Contains(ClientOnScreen(map), BoundsOnScreen(active));

        if (!View(canvas, inspector)) return "initial plan";
        try
        {
            toggle.PerformClick();
            Application.DoEvents();
            if (!View(inspector, canvas)) return "open";
            inspect();
            if (!View(inspector, canvas)) return "editor lost";
        }
        finally
        {
            if (inspector.Visible)
            {
                toggle.PerformClick();
                Application.DoEvents();
            }
        }
        return View(canvas, inspector) ? null : "restore";
    }
}
