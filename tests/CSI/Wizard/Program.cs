using System.Diagnostics;
using Csi.Research;
using Csi.Research.Studio;
using static FakeCalibration;

internal static partial class Program
{
    private const string Study = @"T:\synthetic\recordings\pilot";
    private static int passes;

    [STAThread]
    private static int Main(string[] args)
    {
        bool logical = args is ["--logical-96"];
        Check(Application.SetHighDpiMode(logical ? HighDpiMode.DpiUnaware : HighDpiMode.PerMonitorV2), "DPI mode");
        if (logical)
        {
            using var probe = new Control();
            Check(probe.DeviceDpi == 96, "logical DPI");
        }
        try
        {
            ReplacementFrame();
            RetiredCancellation();
            RetiredApproval();
            WithdrawalDuringCleanup();
            CreationBySplit();
            RetiredFailure();
            RetiredUncertainty();
            ReboundReads();
            NarrowHeading();
            ScopeAndCues();
            DelayedOperations();
            Faults();
            Decisions();
            Layout();
            ShellLayout();
            Console.WriteLine($"PASS {passes} assertions, synthetic STA only");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        passes++;
    }

    private static T Get<T>(this Control page, string name) where T : Control =>
        (T)page.Controls.Find(name, true).Single();

    private static Button Button(this Control p, string name) => p.Get<Button>(name);
    private static CheckBox Box(this Control p, string name) => p.Get<CheckBox>(name);
    private static string Read(this Control p, string name) => p.Get<Label>(name).Text;
    private static void Finish(this Task task)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted && clock.ElapsedMilliseconds < 2500) Application.DoEvents();
        if (!task.IsCompleted) throw new TimeoutException();
        task.GetAwaiter().GetResult();
    }

    private static CalibrationPage Open(ICalibrationAdapter? fake, Action? sound = null, CancellationToken ct = default)
    {
        var page = new CalibrationPage(fake, playCue: sound ?? (() => { })) { Size = new(720, 600) };
        page.CreateControl();
        page.ActivateAsync(ct).Finish();
        return page;
    }

    private static void Setup(this Control p, int split = 0, bool create = false, bool audio = false)
    {
        p.Get<TextBox>("Study").Text = Study;
        p.Get<ComboBox>("Split").SelectedIndex = split;
        p.Get<ComboBox>("Create").SelectedIndex = create ? 1 : 0;
        p.Box("Record").Checked = p.Box("Camera").Checked = true;
        p.Box("Sound").Checked = audio;
    }

    private static void Escape(this Control p)
    {
        var surface = p.Get<UserControl>("Wizard");
        var msg = Message.Create(surface.Handle, 0x100, (IntPtr)Keys.Escape, IntPtr.Zero);
        // PreProcessMessage adds modifiers from the user's keyboard to the synthetic key.
        var process = surface.GetType().GetMethod("ProcessCmdKey",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Check(process.Invoke(surface, [msg, Keys.Escape]) is true, "Escape consumed");
    }

    private static void ScopeAndCues()
    {
        int cues = 0;
        var fake = new FakeCalibration();
        using var page = Open(null, () => cues++);
        Check(page.Id == "calibration" && page.View == page && !page.Button("Start").Enabled, "unbound");
        page.Bind(fake);
        Check(fake.Starts.Count + fake.Copies + fake.Reads + cues == 0, "idle");
        foreach (string path in new[] { "relative", @"\\example\recordings\pilot", @"T:\recordings\..\pilot", @"T:\else\pilot" })
        {
            page.Setup();
            page.Get<TextBox>("Study").Text = path;
            Check(!page.Box("Record").Checked && !page.Get<ComboBox>("Create").Enabled, "invalid scope");
        }
        page.Setup();
        page.Get<ComboBox>("Split").SelectedIndex = 3;
        Check(!page.Box("Camera").Checked && page.Get<ComboBox>("Create").SelectedIndex == -1, "change split");
        page.Setup();
        page.Get<ComboBox>("Create").SelectedIndex = 1;
        Check(!page.Box("Record").Checked && !page.Box("Camera").Checked, "change create");
        foreach (string key in new[] { "Record", "Camera" })
        {
            page.Setup();
            page.Box(key).Checked = false;
            page.StartAsync().Finish();
            Check(fake.Starts.Count == 0, key);
        }
        page.Setup(0, true, true);
        page.Button("Start").PerformClick();
        Check(fake.Starts.Single().Request == new CalibrationRequest(Study, "train", true, true, true), "start scope");
        Check(page.Read("Metrics").Count(c => c == '—') == 2 && !page.Get<ProgressBar>("Difference").Visible, "missing");
        fake.Frames = true;
        fake.Status = fake.Status with { Phase = "countdown", Step = 1, Cue = "empty", RemainingMs = 2999,
            CameraReady = true, RadioReady = true, Quality = 0, Difference = 0.25 };
        page.PollAsync().Finish();
        Check(page.Read("Instruction").Contains("3 s") && page.Read("Instruction").Contains("empty"), "countdown");
        Check(page.Get<ProgressBar>("Difference").Value == 250 && page.Read("Metrics").Contains("0.0%"), "units");
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) page.PollAsync().Finish();
        Console.WriteLine($"100 synthetic frame updates in {watch.Elapsed.TotalMilliseconds:F1} ms");
        var preview = page.Get<PreviewBox>("Preview");
        Check(cues == 1 && preview.HasImage && preview.RenderedPixel(1, 1).R == 0x73, "one cue, RGB frame");
        fake.Frames = false;
        page.PollAsync().Finish();
        Check(!preview.HasImage, "no stale frame");
        fake.Frames = true;
        fake.Status = fake.Status with { Phase = "reference" };
        page.PollAsync().Finish();
        fake.Status = fake.Status with { Phase = "countdown", Cue = "standing", Step = 2 };
        page.PollAsync().Finish();
        page.ApplySettings(new(StudioTheme.Light, StudioLanguage.Vietnamese));
        Check(cues == 2 && page.Read("Instruction").Contains("Đứng") && preview.HasImage, "new countdown, Vietnamese");
        page.Escape();
        Check(!preview.HasImage && fake.Stops.Single() == fake.Id && fake.Starts.Single().Token.IsCancellationRequested, "escape clears");
        Check(page.Read("Metrics") == "" && page.Get<TextBox>("Study").Text == "" && !page.Box("Sound").Checked, "reset");
        page.Setup(3);
        page.StartAsync().Finish();
        Check(cues == 2 && fake.Starts.Last().Request.Split == "check-v2", "silent by default");
        fake.Status = fake.Status with { Round = Guid.NewGuid() };
        page.PollAsync().Finish();
        Check(fake.Stops.Count == 2 && !preview.HasImage, "wrong round");
    }

    private static void DelayedOperations()
    {
        var admission = new TaskCompletionSource<BackendReply>();
        var stop = new TaskCompletionSource<BackendReply>();
        var fake = new FakeCalibration { Admission = admission.Task, Barrier = stop.Task };
        using var page = Open(fake);
        page.Setup();
        var pending = page.StartAsync();
        var old = fake.Id;
        page.Escape();
        Check(fake.Stops.Single() == old && !page.Get<TextBox>("Study").Enabled, "pending start cancelled");
        var drain = page.DeactivateAsync();
        Check(!drain.IsCompleted, "deactivation joins stop");
        stop.SetResult(Ok);
        drain.Finish();
        page.ActivateAsync(default).Finish();
        fake.Admission = Task.FromResult(Ok);
        page.Setup();
        page.StartAsync().Finish();
        admission.SetException(new IOException());
        pending.Finish();
        Check(fake.Reads == 1 && fake.Id != old && page.Read("Stage").Length > 0, "late admission fault");
        var blocked = new TaskCompletionSource<(BackendReply, CalibrationStatus?)>();
        fake.Pending = blocked.Task;
        var read = page.PollAsync();
        for (int i = 0; i < 10; i++) page.PollAsync().Finish();
        Check(fake.Reads == 2, "serialized status");
        stop = new();
        fake.Barrier = stop.Task;
        page.Button("Retry").PerformClick();
        page.StartAsync().Finish();
        Check(fake.Stops.Count == 2 && fake.Starts.Count == 2 && !page.Box("Camera").Checked, "retry waits");
        stop.SetResult(Ok);
        Application.DoEvents();
        Check(!page.Button("Start").Enabled && page.Read("Detail").Contains("new permissions"), "fresh permissions");
        fake.Pending = null;
        page.Setup(1);
        page.StartAsync().Finish();
        Check(fake.Starts.Count == 3 && fake.Starts.Select(x => x.Id).Distinct().Count() == 3, "fresh round");
        Check(fake.Reads == 2, "old read still in flight");
        blocked.SetResult((Ok, fake.Status with { Phase = "review", Round = old }));
        read.Finish();
        page.PollAsync().Finish();
        Check(fake.Reads == 3, "new status after drain");
        Check(!page.Button("Approve").Visible && fake.Stops.Count == 2, "late status ignored");
        using var source = new CancellationTokenSource();
        page.ActivateAsync(source.Token).Finish();
        page.Setup();
        page.StartAsync().Finish();
        source.Cancel();
        Check(fake.Stops.Count == 4 && !page.Get<TextBox>("Study").Enabled, "activation cancelled");
        page.ActivateAsync(default).Finish();
        page.Setup();
        page.StartAsync().Finish();
        blocked = new();
        fake.Pending = blocked.Task;
        read = page.PollAsync();
        page.Bind(new FakeCalibration());
        blocked.SetException(new IOException());
        read.Finish();
        Check(fake.Stops.Count == 5 && page.Read("Stage") == "", "rebind and late fault");

        var failed = new FakeCalibration { Barrier = Task.FromResult(new BackendReply(false, "timeout", null)) };
        page.Bind(failed);
        page.Setup();
        page.StartAsync().Finish();
        page.Button("Retry").PerformClick();
        Check(page.Read("Detail").Contains("unconfirmed") && !page.Get<TextBox>("Study").Enabled, "failed retry");
        var failedStop = page.DeactivateAsync();
        Check(failedStop.Exception?.InnerException is InvalidOperationException, "stop failure propagated");
        var other = new FakeCalibration();
        var disposable = Open(other);
        disposable.Setup();
        disposable.StartAsync().Finish();
        blocked = new();
        other.Pending = blocked.Task;
        read = disposable.PollAsync();
        disposable.Dispose();
        blocked.SetException(new IOException());
        read.Finish();
        Check(other.Stops.Single() == other.Id && other.Starts.Single().Token.IsCancellationRequested, "dispose cancels");
    }

    private static void Faults()
    {
        var fake = new FakeCalibration { Admission = Task.FromResult(new BackendReply(false, "denied", null)) };
        using var page = Open(fake);
        page.Setup();
        page.StartAsync().Finish();
        Check(fake.Copies == 0 && fake.Reads == 0 && page.Read("Detail").Contains("denied"), "denied admission");
        fake.Admission = Task.FromResult(Ok);
        fake.Frames = true;
        fake.Status = fake.Status with { Phase = "reference", Cue = "sitting", CameraReady = true };
        using var ct = new CancellationTokenSource();
        page.ActivateAsync(ct.Token).Finish();
        page.Setup();
        page.StartAsync().Finish();
        page.PollAsync().Finish();
        Check(page.Get<PreviewBox>("Preview").HasImage, "before revocation");
        Task.Run(ct.Cancel).Finish();
        Application.DoEvents();
        Check(!page.Get<PreviewBox>("Preview").HasImage && fake.Stops.Count == 2, "off-thread cancellation");
        page.ActivateAsync(default).Finish();
        page.Setup();
        page.StartAsync().Finish();
        page.PollAsync().Finish();
        var blocked = new TaskCompletionSource<(BackendReply, CalibrationStatus?)>();
        fake.Pending = blocked.Task;
        var stale = page.PollAsync();
        var clock = Stopwatch.StartNew();
        while (fake.Stops.Count == 2 && clock.ElapsedMilliseconds < 3000) Application.DoEvents();
        Check(fake.Stops.Count == 3 && page.Read("Detail").Contains("timed out") &&
            !page.Get<PreviewBox>("Preview").HasImage, "stale read cleared");
        blocked.SetException(new IOException());
        stale.Finish();
        fake.Pending = null;
        fake.Barrier = Task.FromResult(new BackendReply(false, "indeterminate", null));
        page.Setup();
        page.StartAsync().Finish();
        page.Escape();
        Check(page.Read("Detail").Contains("Do not resubmit"), "barrier uncertainty");
    }

    private static void Decisions()
    {
        foreach (string scenario in new[] { "train", "validation", "test", "check-v2", "indeterminate", "late", "denied" })
        {
            int split = scenario switch { "train" => 0, "validation" => 1, "test" => 2, _ => 3 };
            bool training = split != 3;
            var write = new TaskCompletionSource<BackendReply>();
            var fake = new FakeCalibration { Publication = write.Task, Frames = true };
            using var page = Open(fake);
            page.Setup(split);
            page.StartAsync().Finish();
            Check(training == (fake.Starts.Single().Request.Split != "check-v2"), "only check-v2 skips training");
            fake.Status = fake.Status with { Phase = "trial", CameraReady = true, Cue = "walking", Step = 6 };
            page.PollAsync().Finish();
            page.PollAsync().Finish();
            Check(page.Get<PreviewBox>("Preview").HasImage, "trial preview");
            fake.Status = fake.Status with { Phase = "review", CameraReady = false, Cue = null,
                Standing = 7, Sitting = 0, Walking = 11 };
            page.PollAsync().Finish();
            Check(!page.Get<PreviewBox>("Preview").HasImage && page.Read("Detail").Contains("7/12") &&
                page.Read("Detail").Contains("0/12") && page.Read("Detail").Contains("11/12"), "blinded review");
            Check(page.Box("Train").Visible == training && !page.Button("Approve").Enabled, "training applies");
            var keys = new List<string> { "Standing", "Sitting", "Walking", "Evaluate" };
            if (training) keys.Add("Train");
            foreach (var key in keys) page.Box(key).Checked = true;
            foreach (var key in keys)
            {
                page.Box(key).Checked = false;
                page.ApproveAsync().Finish();
                Check(fake.Writes.Count == 0, key);
                page.Box(key).Checked = true;
            }
            var approval = page.ApproveAsync();
            page.ApproveAsync().Finish();
            Check(fake.Writes.Single() == new CalibrationApproval(true, true, true, training, true), "one decision");
            if (scenario == "late")
            {
                page.DeactivateAsync().Finish();
                write.SetException(new IOException());
            }
            else write.SetResult(scenario is "indeterminate" or "denied" ? new(false, scenario, null) : Ok);
            approval.Finish();
            if (scenario is "late" or "indeterminate")
            {
                page.Bind(fake);
                page.ActivateAsync(default).Finish();
                Check(page.Read("Detail").Contains("Do not resubmit") && !page.Get<TextBox>("Study").Enabled, "uncertainty preserved");
            }
            else Check(page.Read("Detail").Contains(scenario == "denied" ? "denied" : "saved"), "outcome");
            page.ApproveAsync().Finish();
            Check(fake.Writes.Count == 1 && !page.Box("Evaluate").Checked, "no replay");
        }
    }

    private static void ShellLayout()
    {
        foreach (var language in Enum.GetValues<StudioLanguage>())
        {
            var settings = new StudioSettings(StudioTheme.Dark, language);
            using var shell = new StudioWindow(new StudioFactory(), settings) { Size = new(420, 280) };
            var fake = new FakeCalibration();
            var page = new CalibrationPage(fake, settings, () => { });
            shell.RegisterPage(page, "Calibration", "Hiệu chuẩn");
            shell.NavigateAsync(page.Id, default).Finish();
            _ = shell.Handle;
            foreach (bool collapsed in new[] { false, true })
            {
                shell.Rail.SetCollapsed(collapsed);
                shell.PerformLayout();
                page.PerformLayout();
                var scroll = page.Get<Panel>("Scroll");
                Console.WriteLine($"{language} rail {shell.Rail.Width} at {shell.DeviceDpi} dpi: {page.Size} body {scroll.Size}");
                Check(!shell.Visible && fake.Starts.Count == 0, "hidden idle shell");
                Check(page.Button("Full").Right <= page.Width && scroll.Height >= page.Button("Start").Height, "shell body");
                Check(page.Width == shell.ClientSize.Width - shell.Rail.Width, "actual rail");
                Check(page.Get<Panel>("Content").Controls.Cast<Control>().Where(c => c.TabStop)
                    .All(c => c.Height <= scroll.ClientSize.Height), "shell control height");
            }
        }
    }

    private static void Layout()
    {
        var fake = new FakeCalibration();
        using var page = Open(fake);
        foreach (var theme in Enum.GetValues<StudioTheme>())
        foreach (var language in Enum.GetValues<StudioLanguage>())
        {
            page.ApplySettings(new(theme, language));
            foreach (var size in new Size[] { new(420, 280), new(196, 120), new(348, 120), new(1100, 700) })
            {
                page.Size = size;
                page.PerformLayout();
                var scroll = page.Get<Panel>("Scroll");
                var content = page.Get<Panel>("Content");
                Check(page.Button("Cancel").Bottom <= page.Height && page.Button("Full").Right <= page.Width, "fixed actions");
                Check(content.Width <= scroll.ClientSize.Width, $"width {size} {content.Width}/{scroll.ClientSize.Width}");
                var visible = content.Controls.Cast<Control>().Where(c => c.Visible).OrderBy(c => c.Top).ToArray();
                Check(visible.Zip(visible.Skip(1)).All(pair => pair.First.Bottom <= pair.Second.Top), "no overlap");
                page.Setup();
                foreach (Control c in visible.Where(c => c.TabStop)) Reach(c);
                var start = page.Button("Start");
                scroll.ScrollControlIntoView(start);
                Check(start.Bottom + content.Top <= scroll.ClientSize.Height, $"reachable start {size} {start.Bottom + content.Top}/{scroll.ClientSize.Height}");
                scroll.AutoScrollPosition = Point.Empty;
                fake.Status = fake.Status with { Phase = "trial", Step = 6, Cue = "walking" };
                page.StartAsync().Finish();
                Reach(page.Button("Retry"));
                fake.Status = fake.Status with { Phase = "review", Cue = null, TrainRequired = true };
                page.PollAsync().Finish();
                foreach (string key in new[] { "Standing", "Sitting", "Walking", "Train", "Evaluate" })
                {
                    Reach(page.Box(key));
                    page.Box(key).Checked = true;
                }
                Reach(page.Button("Approve"));
                page.Escape();

                void Reach(Control control)
                {
                    scroll.ScrollControlIntoView(control);
                    Check(control.Visible && control.Enabled && control.Top + content.Top >= 0 &&
                        control.Bottom + content.Top <= scroll.ClientSize.Height,
                        $"reachable {control.Name} at {size} top {control.Top + content.Top} height {control.Height}");
                }
            }
            using var form = page.CreateFullScreen(new Rectangle(0, 0, 1920, 1080));
            Check(form.FormBorderStyle == FormBorderStyle.None && !form.Visible && form.Get<UserControl>("Wizard").Size == form.ClientSize, "hidden fullscreen");
            form.Setup();
            fake.Status = fake.Status with { Phase = "trial", Cue = "sitting", CameraReady = true };
            page.StartAsync().Finish();
            var body = form.Get<Panel>("Content");
            Check(body.Height <= form.Get<Panel>("Scroll").Height && form.Get<PreviewBox>("Preview").Height >= 360,
                "full screen capture fits");
            form.Escape();
            Check(page.Button("Full").Visible && form.IsDisposed && fake.Stops[^1] == fake.Id, "fullscreen escape");
        }
    }
}
