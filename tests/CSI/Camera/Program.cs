using Csi.Research;
using Csi.Research.Studio;

sealed class Fake : ICameraPreviewAdapter
{
    public static readonly BackendReply Ok = new(true, "ok", null);
    public PreviewStatus Status { get; set; } = new("off");
    public IReadOnlyList<CameraChoice> Cameras { get; set; } = [new("one", "One"), new("two", "Two")];
    public CalibrationStatus? Calibration { get; set; }
    public Task<BackendReply> StartResult = Task.FromResult(Ok), StopResult = Task.FromResult(Ok);
    public bool Missing, ThrowOnCopy;
    public int Starts, Stops, Copies;
    public CancellationToken Token;
    public string Camera = "";
    public Task<BackendReply> StartAsync(string camera, bool consent, CancellationToken ct)
    {
        if (!consent || ct.IsCancellationRequested) throw new InvalidOperationException();
        Camera = camera;
        Token = ct;
        Starts++;
        Status = new("running", "cuda", 31, 1500000, 4, 12, 15);
        return StartResult;
    }
    public Task<BackendReply> StopAsync()
    {
        Stops++;
        return StopResult; // Stale adapter status deliberately remains running.
    }
    public bool TryCopyLatest(Span<byte> target, out PreviewStatus snapshot)
    {
        Copies++;
        snapshot = Status;
        if (ThrowOnCopy) throw new IOException();
        if (Missing) return false;
        target.Clear();
        target[0] = 255;
        target[1] = (byte)snapshot.Sequence;
        target[^1] = 255;
        return true;
    }
}

static class Program
{
    static int total, failures;
    static void Check(bool ok, string label)
    {
        total++;
        if (!ok) { failures++; Console.WriteLine("FAIL " + label); }
    }

    static void Pump(Func<bool> done)
    {
        long limit = Environment.TickCount64 + 3000;
        while (!done())
        {
            if (Environment.TickCount64 > limit) throw new TimeoutException();
            Application.DoEvents();
            Thread.Sleep(1);
        }
    }

    static Form Show(CameraPage page, int width = 816, int height = 480)
    {
        var host = new Form { ClientSize = new Size(width, height), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000) };
        page.Dock = DockStyle.Fill;
        host.Controls.Add(page);
        host.Show();
        Application.DoEvents();
        return host;
    }

    static void Start(CameraPage p)
    {
        p.Consent.Checked = true;
        p.Start.PerformClick();
    }

    static bool Blank(CameraPage p) => p.FrameBufferIsClear && !p.PreviewHasImage;

    static void Pixels()
    {
        using var box = new PreviewBox { Size = new Size(200, 200) };
        box.SetFrame([255,0,0, 0,255,0, 0,0,255, 255,255,255], 2, 2);
        Check(box.RenderedPixel(0,0).R == 255 && box.RenderedPixel(0,0).B == 0 &&
            box.RenderedPixel(1,0).G == 255 && box.RenderedPixel(0,1).B == 255 &&
            box.RenderedPixel(1,1).ToArgb() == Color.White.ToArgb(), "RGB order, orientation and aligned rows");
        box.SetFrame([255,0,0, 255,0,0], 2, 1);
        using var canvas = new Bitmap(200,200);
        box.DrawToBitmap(canvas, box.ClientRectangle);
        Check(canvas.GetPixel(100,100).R == 255 && canvas.GetPixel(100,10).R != 255, "aspect fit");
        box.ShowGuide = true;
        box.DrawToBitmap(canvas, box.ClientRectangle);
        Check(canvas.GetPixel(66,100).ToArgb() != Color.Red.ToArgb(), "framing guide");
        box.ClearImage();
        Check(!box.HasImage, "render release");
    }

    static void Lifecycle()
    {
        var fake = new Fake { Status = new("running") };
        using var page = new CameraPage(fake);
        using var host = Show(page);
        using var activation = new CancellationTokenSource();
        page.ActivateAsync(activation.Token).GetAwaiter().GetResult();
        page.Poll();
        Check(!page.Start.Enabled && fake.Starts == 0 && fake.Copies == 0 && Blank(page), "no unconsented frames");
        fake.Status = new("off");
        page.Consent.Checked = true;
        page.CameraCombo.SelectedIndex = 1;
        Check(!page.Consent.Checked, "consent bound to selection");
        Start(page);
        Check(fake.Camera == "two" && fake.Starts == 1 && !page.Start.Enabled, "explicit selection and consent");
        Check(page.PreviewHasImage && page.RenderedPixel(0,0).R == 255 &&
            page.RenderedPixel(639,359).B == 255, "preview pixels");
        Check(page.BackendBadgeText == "GPU" && page.FpsText.Contains("15") &&
            page.RateText.Contains("12") && page.SequenceText == "31" && page.DroppedText == "4", "measurements");
        fake.Calibration = new(Guid.NewGuid(), "trial", "walking", 0, 4, true, true, 0.5, 1, 0, 0, 0, false);
        fake.Status = fake.Status with { Backend = "cpu" };
        page.Poll();
        Check(page.BackendBadgeText == "CPU" && page.CalibrationRowsVisible &&
            page.CalibCueText.Length > 0 && page.CalibQualityText == "1", "feedback");
        fake.Missing = true;
        page.Poll();
        Check(Blank(page), "copy miss clears stale frame");
        fake.Missing = false;
        page.Poll();
        Check(page.EscapeStopsPreview(), "Escape handled");
        page.Poll();
        Check(Blank(page) && !page.Consent.Checked && fake.Stops == 1 && fake.Token.IsCancellationRequested &&
            !page.CalibrationRowsVisible, "stop cannot repaint stale adapter data");
        fake.Status = new("off");
        Start(page);
        fake.Status = new("stalled");
        page.Poll();
        Check(Blank(page) && !page.HasRun && !page.Consent.Checked && fake.Stops == 2, "stall releases preview");
        fake.Status = new("off");
        Start(page);
        activation.Cancel();
        page.Poll();
        Check(Blank(page) && !page.IsActive && fake.Stops == 3, "activation cancellation");
    }

    static void Races()
    {
        var start = new TaskCompletionSource<BackendReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stop = new TaskCompletionSource<BackendReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new Fake { StartResult = start.Task, StopResult = stop.Task };
        using var page = new CameraPage(fake);
        using var host = Show(page);
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Start(page);
        page.Poll();
        Check(fake.Copies == 0 && Blank(page), "no frame before start acknowledgement");
        page.Emergency.PerformClick();
        Check(!page.Consent.Enabled && !page.Start.Enabled && fake.Token.IsCancellationRequested, "restart blocked during stop");
        var leaving = page.DeactivateAsync();
        Check(!leaving.IsCompleted && Blank(page), "deactivation observes stop barrier");
        start.SetResult(Fake.Ok);
        stop.SetResult(Fake.Ok);
        Pump(() => leaving.IsCompleted);
        leaving.GetAwaiter().GetResult();
        Application.DoEvents();
        Check(!page.HasRun && Blank(page) && fake.Stops == 1, "late start ignored and one stop");
        page.ActivateAsync(default).GetAwaiter().GetResult();
        fake.Status = new("off");
        fake.StartResult = Task.FromResult(new BackendReply(false, "denied", null));
        Start(page);
        page.Poll();
        Check(Blank(page) && !page.HasRun && !page.Start.Enabled, "denial leaves no image");
        fake.Status = new("off");
        fake.StartResult = Task.FromResult(Fake.Ok);
        Start(page);
        fake.ThrowOnCopy = true;
        try { page.Poll(); Check(!page.HasRun && Blank(page), "copy exception cleared"); }
        catch (IOException) { Check(false, "copy exception escaped"); }
        host.Controls.Remove(page);
        page.Dispose();
        Check(Blank(page), "dispose releases pixels");
    }

    static void Ownership()
    {
        var fake = new Fake { StartResult = Task.FromException<BackendReply>(new IOException()) };
        using var page = new CameraPage(fake);
        using var host = Show(page);
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Start(page);
        Check(fake.Stops == 1 && Blank(page) && !page.Consent.Checked, "ambiguous start drains");
        fake.StartResult = Task.FromResult(new BackendReply(false, "busy", null));
        Start(page);
        Check(fake.Stops == 1 && Blank(page), "busy does not stop another run");

        // Simulate a replacement calibration without starting a process or opening a pipe.
        var session = new PipeBackend(new BridgeOptions("", "", ""), ResearchMode.Live).Preview;
        var adapter = new PreviewSessionCameraAdapter(session);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance;
        var field = typeof(PreviewSession).GetField("current", flags)!;
        var replacement = Activator.CreateInstance(field.FieldType, flags | System.Reflection.BindingFlags.Public,
            null, new object?[] { null }, null)!;
        var pixels = new byte[PreviewSession.FrameSize];
        pixels[0] = 99;
        field.FieldType.GetField("Latest",flags)!.SetValue(replacement,pixels);
        field.FieldType.GetField("Round",flags)!.SetValue(replacement,Guid.NewGuid());
        var sentinel = Task.FromResult(new BackendReply(false,"busy",null));
        field.FieldType.GetField("Stop",flags)!.SetValue(replacement,sentinel);
        field.SetValue(session,replacement);
        typeof(PreviewSession).GetField("status",flags)!.SetValue(session,new PreviewStatus("running"));
        var buffer = new byte[pixels.Length];
        Check(!adapter.TryCopyLatest(buffer,out var status) && status.State == "off" && buffer[0] == 0 &&
            adapter.Status.State == "off", "no access to replacement calibration");
        Check(adapter.StopAsync().GetAwaiter().GetResult().Ok && session.Status.State == "running",
            "stop cannot join replacement barrier");
        var handle = typeof(PreviewSessionCameraAdapter).GetField("session", flags)!.GetValue(adapter);
        var other = new PreviewSessionCameraAdapter(session);
        field.FieldType.GetField("Round",flags)!.SetValue(replacement,null);
        field.FieldType.GetField("Handle",flags)!.SetValue(replacement,handle);
        typeof(PreviewSession).GetMethod("Clear",flags)!.Invoke(session,[replacement, "stalled"]);
        field.SetValue(session,null);
        Check(adapter.Status.State == "stalled" && !adapter.TryCopyLatest(buffer,out status) &&
            status.State == "stalled" && other.Status.State == "off", "terminal state only for owner");
        var disconnected = adapter.StartAsync("hp", true, default).GetAwaiter().GetResult();
        Check(disconnected.Code == "unavailable" && adapter.Status.State != "stalled",
            "restart before admission cannot inherit stall");

        var finish = typeof(PreviewSession).GetMethod("FinishRejectedStartAsync", flags)!;
        var busy = new BackendReply(false, "busy", null);
        var failed = new BackendReply(false, "unavailable", null);
        var pending = new TaskCompletionSource<BackendReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        field.FieldType.GetField("Stop",flags)!.SetValue(replacement,pending.Task);
        var rejected = (Task<BackendReply>)finish.Invoke(session,[replacement,busy])!;
        Check(!rejected.IsCompleted, "remote busy waits for owned stop");
        pending.SetResult(failed);
        Pump(() => rejected.IsCompleted);
        Check(rejected.Result.Code == "cleanup_failed", "remote busy cannot mask failed stop");
        fake.StartResult = rejected;
        fake.StopResult = Task.FromResult(failed);
        Start(page);
        var leave = page.DeactivateAsync();
        Pump(() => leave.IsCompleted);
        Check(leave.Exception?.InnerException is InvalidOperationException && fake.Stops == 2,
            "remote busy cleanup failure prevents clean exit");
        field.FieldType.GetField("Stop",flags)!.SetValue(replacement,Task.FromResult(Fake.Ok));
        var clean = (Task<BackendReply>)finish.Invoke(session,[replacement,busy])!;
        Check(clean.GetAwaiter().GetResult().Code == "busy", "confirmed cleanup preserves rejection");
    }

    static void FailedAdmission()
    {
        var barrier = new TaskCompletionSource<BackendReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new Fake { StartResult = Task.FromResult(new BackendReply(false,"unavailable",null)),
            StopResult = barrier.Task };
        using var page = new CameraPage(fake);
        using var host = Show(page);
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Start(page);
        Check(fake.Stops == 1 && !page.Consent.Enabled && Blank(page), "failed first frame drains");
        var left = page.DeactivateAsync();
        Check(!left.IsCompleted, "failed admission keeps barrier");
        barrier.SetResult(new BackendReply(false,"unavailable",null));
        Pump(() => left.IsCompleted);
        Check(left.Exception?.InnerException is InvalidOperationException, "failed admission surfaces cleanup loss");
    }

    static void StopCases()
    {
        var fake = new Fake();
        using var page = new CameraPage(fake);
        using var host = Show(page);
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Start(page);
        page.Consent.Checked = false;
        Check(Blank(page) && fake.Stops == 1 && !page.HasRun, "withdraw during preview");
        Start(page);
        var replacement = new Fake();
        page.Bind(replacement);
        Check(Blank(page) && fake.Stops == 2 && replacement.Starts == 0 && !page.Consent.Checked,
            "rebind stops only original and requires consent");
        Start(page);
        var stop = new TaskCompletionSource<BackendReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        replacement.StopResult = stop.Task;
        page.Emergency.PerformClick();
        var leave = page.DeactivateAsync();
        stop.SetException(new IOException());
        Pump(() => leave.IsCompleted && page.MessageText.Contains("Stop failed"));
        Application.DoEvents();
        Check(leave.Exception?.InnerException is InvalidOperationException && Blank(page) &&
            replacement.Stops == 1 && !page.Start.Enabled && page.MessageText.Contains("Stop failed"),
            "late failure reported to caller and page without retry");
    }

    static void Cadence()
    {
        var fake = new Fake();
        using var page = new CameraPage(fake);
        int layouts = 0;
        var body = page.Controls.Find("body", true).Single();
        body.Layout += (_, _) => layouts++;
        using var host = Show(page, 816, 640);
        int mountLayouts = layouts;
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Start(page);
        page.ScrollControlIntoView(page.Preview);
        using var surface = new Bitmap(page.Preview.Width, page.Preview.Height);
        int paints = 0, previous = -1;
        page.Preview.Paint += (_, _) =>
        {
            if (!page.PreviewHasImage) return;
            int sample = page.RenderedPixel(0,0).G;
            if (sample != previous) paints++;
            previous = sample;
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int beforeStream = layouts;
        PumpFor(3000);
        Console.WriteLine($"Body layouts on mount {mountLayouts}, while streaming {layouts - beforeStream}");
        Check(mountLayouts < 24, "mount batches changes instead of laying out each row separately");
        Check(layouts - beforeStream <= 60, "telemetry updates batch layout at 10 Hz");
        Console.WriteLine($"Preview distinct frames painted: {paints} in {watch.ElapsedMilliseconds} ms");
        Check(paints >= 72 && paints <= 92, "30 Hz source paints near 30 fps");
        page.Emergency.PerformClick();
        int copies = fake.Copies;
        PumpFor(150);
        Check(Blank(page) && fake.Copies == copies, "preview timer quiet after stop");

        void PumpFor(int duration)
        {
            long end = watch.ElapsedMilliseconds + duration;
            while (watch.ElapsedMilliseconds < end)
            {
                long sample = 40 + watch.ElapsedMilliseconds * 30 / 1000;
                if (fake.Status.Sequence != sample)
                    fake.Status = fake.Status with { Sequence = sample, PreviewFps = 30 };
                Application.DoEvents();
                // Offscreen windows can have their native paint requests suppressed.
                if (page.PreviewHasImage && previous != page.RenderedPixel(0,0).G)
                    page.Preview.DrawToBitmap(surface, page.Preview.ClientRectangle);
                Thread.Sleep(2);
            }
        }
    }

    static void Layout()
    {
        foreach (var lang in Enum.GetValues<StudioLanguage>())
        foreach (var theme in Enum.GetValues<StudioTheme>())
        {
            using var page = new CameraPage(new Fake(), new(theme, lang));
            using var host = Show(page);
            page.ActivateAsync(default).GetAwaiter().GetResult();
            var help = page.Controls.Find("help", true).Single();
            foreach (int width in new[] { 299, 451, 299, 451 })
            {
                host.ClientSize = new Size(width, 180);
                Application.DoEvents();
                page.ScrollControlIntoView(help);
                var bounds = page.RectangleToClient(help.RectangleToScreen(help.ClientRectangle));
                Check(page.ClientRectangle.Contains(bounds),
                    $"{lang} {theme} help after resize to {width}: {bounds} in {page.ClientRectangle}");
            }
            foreach (var size in new[] { new Size(348,120), new Size(196,120), new Size(1024,620) })
            {
                host.ClientSize = size;
                Application.DoEvents();
                page.Consent.Checked = true;
                foreach (Control item in new Control[] { page.Consent, page.CameraCombo, page.Start, page.Emergency, page.Guide })
                {
                    if (item == page.Emergency) page.Start.PerformClick();
                    bool focused = item.Focus();
                    Application.DoEvents();
                    if (item is CheckBox)
                    {
                        var needed = TextRenderer.MeasureText(item.Text, item.Font, new Size(item.Width - 24, int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                        Check(needed.Height <= item.Height, "wrapped " + item.Name);
                    }
                    var bounds = item.RectangleToScreen(item.ClientRectangle);
                    var clip = bounds;
                    for (var parent = item.Parent; parent != null; parent = parent.Parent)
                        clip = Rectangle.Intersect(clip, parent.RectangleToScreen(parent.ClientRectangle));
                    Check(focused && item.TabStop && !string.IsNullOrEmpty(item.AccessibleName) &&
                        bounds.Width > 0 && clip == bounds, $"{lang} {theme} {size} {item.Name} {bounds.Size} visible {clip.Size}");
                }
                Check(page.Controls["body"]!.Controls.Cast<Control>().Where(c => c.Visible)
                    .All(c => c.Right <= page.ClientSize.Width), $"all rows fit {size}");
                page.Emergency.PerformClick();
                Check(Blank(page) && !page.HasRun, "visible stop clears preview");
            }
        }
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        Control.CheckForIllegalCrossThreadCalls = true;
        using var loop = new ApplicationContext();
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        ui.Post(_ =>
        {
            try
            {
                Pixels();
                Lifecycle();
                Races();
                Ownership();
                FailedAdmission();
                StopCases();
                Cadence();
                Layout();
            }
            catch (Exception error)
            {
                Console.WriteLine(error);
                failures++;
            }
            finally { loop.ExitThread(); }
        }, null);
        Application.Run(loop);
        Console.WriteLine($"TOTAL {total} FAILED {failures}");
        return failures;
    }
}
