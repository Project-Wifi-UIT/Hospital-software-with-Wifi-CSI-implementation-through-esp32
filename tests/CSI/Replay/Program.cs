using System.Diagnostics;
using Csi.Research;
using Csi.Research.Replay;
using Csi.Research.Studio;

internal static class Program
{
    private static int passed;

    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        // Keep one UI context across isolated DoEvents pumps without a visible form.
        WindowsFormsSynchronizationContext.AutoInstall = false;
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        Control.CheckForIllegalCrossThreadCalls = true;
        Validate();
        Playback();
        LateLoad();
        CancelAndReject();
        Console.WriteLine($"PASS {passed} synthetic replay checks");
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        ++passed;
    }

    private static void Validate()
    {
        using var source = new Synthetic();
        var snapshot = source.Snapshot;
        ReplayTimeline Read(ReplaySnapshot value) => ReplayTimeline.Validate(source.Access, value, default);
        void Reject(ReplaySnapshot value, string name)
        {
            try { Read(value); }
            catch (InvalidDataException) { Check(true, name); return; }
            throw new Exception(name);
        }
        var data = Read(snapshot);
        Check(data.Points.Length == 20 && data.Find(2) == ~2 && data.Find(4) == 2, "sparse timeline");
        Check(data.Points[0].Links[0].PhaseRad == null && !data.Points[18].Measured, "nulls preserved");
        var motion = data.Tracks[1];
        var pose = data.Tracks[2];
        foreach (int i in new[] { 0, 2, 19 })
            Check(motion.History[i].State == "uncertain" && pose.History[i].State == "uncertain",
                $"V2 requires two adjacent measurements at window {i}");
        Check(motion.History[6].State == "stationary" && pose.History[6].State == "uncertain" &&
            pose.History[7].State == "sitting", "posture transition");
        Check(motion.History[12].State == "uncertain" && motion.History[13].State == "moving" &&
            pose.History[13].State == "uncertain", "motion transition");
        Check(data.Tracks[0].Abstained == 1 && data.Tracks[0].Eligible == 18 &&
            motion.Abstained == 3 && motion.Eligible == 18 && pose.Abstained == 3 && pose.Eligible == 12,
            "separate denominators");
        Check(Read(snapshot with { Histories = [] }).Tracks.IsEmpty, "no history");
        var first = snapshot.Windows[0];
        var frame = first.Signal;
        ReplaySnapshot Replace(SignalFrame replacement) => snapshot with
        {
            Windows = [first with { Signal = replacement }, .. snapshot.Windows.Skip(1)]
        };
        Reject(Replace(frame with { Session = Guid.NewGuid() }), "wrong session");
        Reject(Replace(frame with { Sequence = 1 }), "duplicate sequence");
        Reject(Replace(frame with { Threshold = double.NaN }), "nonfinite");
        Reject(snapshot with { Details = snapshot.Details with { DaysLeft = 0 } }, "expired");
        Reject(snapshot with { Details = snapshot.Details with { State = "unreviewed" } }, "unreviewed");
        Reject(snapshot with { Windows = new ReplayWindow[4097] }, "oversize");
        var model = snapshot.Histories[0];
        var row = model.Evaluations.Single();
        var other = model.Selection with { Version = new('e', 64) };
        Reject(snapshot with { Histories = [model with { Selection = other }] }, "wrong version");
        Reject(snapshot with { Histories = [model with { Selection = model.Selection with { Id = new('f', 64) } }] }, "wrong id");
        Reject(snapshot with { Histories = [model with { Split = "validation" }] }, "split mismatch");
        Reject(snapshot with { Histories = [model, model] }, "duplicate model");
        void BadRow(TaskEvaluation bad, string name) =>
            Reject(snapshot with { Histories = [model with { Evaluations = [bad] }] }, name);
        BadRow(row with { DatasetVersion = other.Version }, "nested version");
        BadRow(row with { Abstained = [0, 0, 0] }, "wrong counts");
        BadRow(row with { History = [row.History[0] with { ElapsedUs = 1 }, .. row.History.Skip(1)] }, "misaligned");
        BadRow(row with { History = [row.History[0] with { Actual = "sitting" }, .. row.History.Skip(1)] }, "label mismatch");
        frame.Links[0] = frame.Links[0] with { Amplitude = 99 };
        Check(data.Points[0].Links[0].Amplitude == 0, "immutable copy");
        using var full = new Synthetic(4096);
        var watch = Stopwatch.StartNew();
        var large = ReplayTimeline.Validate(full.Access, full.Snapshot, default);
        for (int i = 0; i < 100_000; ++i)
            if (large.Find(large.Points[i % 4096].Second) != i % 4096) throw new Exception("lookup");
        Console.WriteLine($"4096 windows validated and 100000 seeks in {watch.Elapsed.TotalMilliseconds:F1} ms");
    }

    private static void Until(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.ElapsedMilliseconds > 5000) throw new TimeoutException();
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static void Playback()
    {
        using var source = new Synthetic();
        using var page = new ReplayPage(source) { Size = new(800, 620) };
        page.CreateControl();
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Control Get(string name) => page.Controls.Find(name, true).Single();
        void Click(string name) => ((Button)Get(name)).PerformClick();
        var consent = (CheckBox)Get("consent");
        var scrub = (TrackBar)Get("timeline");
        var results = Get("predictions");
        var position = Get("position");
        Check(page.Id == "replay" && page.View == page && !Get("open").Enabled && source.Calls == 0, "idle");
        consent.Checked = true;
        Click("open");
        Until(() => scrub.Enabled);
        Check(source.Calls == 1 && results.Text.Contains("Motion   ·   Uncertain / Stationary") &&
            results.Text.Contains("Posture   ·   Uncertain / Standing") &&
            results.Text.Contains("Abstained 3/18") && results.Text.Contains("Abstained 3/12"), "historical comparison");
        scrub.Value = 1;
        Check(results.Text.Contains("Stationary / Stationary") && results.Text.Contains("Standing / Standing"),
            "confirmation after two seconds");
        scrub.Value = 2;
        Check(position.Text.Contains("Gap") && !results.Text.Contains("Standing"), "no forward fill");
        Click("next");
        Check(scrub.Value == 4 && position.Text.Contains("Gap before") &&
            results.Text.Contains("Motion   ·   Uncertain / Stationary") &&
            results.Text.Contains("Posture   ·   Uncertain / Standing"), "next after gap");
        Click("previous");
        Check(scrub.Value == 1, "previous");
        scrub.Value = 5;
        Check(results.Text.Contains("Posture   ·   Standing / Standing"), "post-gap confirmation");
        scrub.Value = 8;
        Check(results.Text.Contains("Posture   ·   Uncertain / Sitting"), "posture transition replay");
        scrub.Value = 14;
        Check(results.Text.Contains("Motion   ·   Uncertain / Moving"), "motion transition replay");
        scrub.Value = 20;
        Check(position.Text.Contains("Missing CSI") && results.Text.Contains("Unavailable"), "missing sample");
        scrub.Value = 21;
        Check(position.Text.Contains("Unlabelled") && !Get("next").Enabled, "unlabelled");
        Click("play");
        Until(() => scrub.Value == 1);
        Click("play");
        Check(Get("play").Text == "Play", "pause");
        Click("rewind");
        Check(scrub.Value == 0, "rewind");
        scrub.Value = 4;
        foreach (int width in new[] { 348, 196, 420, 1040 })
        foreach (var language in Enum.GetValues<StudioLanguage>())
        foreach (var theme in Enum.GetValues<StudioTheme>())
        {
            page.Size = new(width, 520);
            page.ApplySettings(new(theme, language));
            page.PerformLayout();
            Application.DoEvents();
            Check(!page.HorizontalScroll.Visible, "controls reflow without horizontal page scrolling");
            foreach (var name in new[] { "timeline", "predictions", "position", "scope", "status", "consent",
                "open", "close", "rewind", "previous", "play", "next" })
                CheckReachable(page, Get(name));
            using var bitmap = new Bitmap(page.Width, page.Height);
            page.DrawToBitmap(bitmap, page.ClientRectangle);
            var chart = Get("chart");
            foreach (Control button in chart.Controls[0].Controls)
                CheckReachable(page, button);
            CheckReachable(page, chart);
            using var chartImage = new Bitmap(chart.Width, chart.Height);
            chart.DrawToBitmap(chartImage, chart.ClientRectangle);
            Console.WriteLine($"{language} {theme} {page.ClientSize} DPI {page.DeviceDpi} chart {chart.Size}");
            Check(chart.Height >= 500 && chart.Parent!.Top >= results.Bottom &&
                results.Height >= page.Font.Height * 4 && page.VerticalScroll.Visible, "layout");
            Check(language != StudioLanguage.Vietnamese || results.Text.Contains("Chưa chắc chắn"), "language");
            Check(chart.BackColor == page.BackColor && Get("play").AccessibleName == Get("play").Text, "theme and keyboard");
            CheckTabs(page, ["consent", "close", "rewind", "previous", "play", "next", "timeline", "predictions"]);
            int beforeScroll = page.AutoScrollPosition.Y;
            var down = Message.Create(results.Handle, 0x100, (IntPtr)Keys.PageDown, IntPtr.Zero);
            // Invoke the focused control's key handler with synthetic modifiers.
            // PreProcessMessage merges in the desktop's current keyboard state.
            var handler = results.GetType().GetMethod("ProcessCmdKey",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            bool handled = handler.Invoke(results, [down, Keys.PageDown]) is true;
            Check(handled && page.AutoScrollPosition.Y < beforeScroll,
                $"predictions keyboard scrolling handled={handled}, before={beforeScroll}, after={page.AutoScrollPosition.Y}");
            var plot = (UserControl)chart;
            Control? prior = null;
            foreach (Control button in plot.Controls[0].Controls)
            {
                Check(plot.SelectNextControl(prior, true, true, true, false) && plot.ActiveControl == button,
                    $"Tab to chart {button.Text}");
                CheckKeyboardTarget(page, button);
                prior = button;
            }
            Click("close");
            consent.Checked = true;
            CheckTabs(page, ["consent", "open"]);
            CheckReachable(page, Get("open"));
            Click("open");
            Until(() => scrub.Enabled);
            scrub.Value = 4;
        }
        Task.Run(source.Revocation.Cancel).GetAwaiter().GetResult();
        Until(() => !scrub.Enabled && results.Text == "");
        Check(!consent.Checked && !Get("chart").Visible && source.LastToken.IsCancellationRequested, "paused revocation");
    }

    private static void CheckReachable(ReplayPage page, Control item)
    {
        // Reach both ends of a wrapped readout or slider, even if larger than the viewport.
        Check(item.Visible && item.Width > 0 && item.Height > 0, $"empty {item.Name}");
        if (item is Label or ButtonBase)
            Check(item.Height >= item.GetPreferredSize(new Size(item.Width, 0)).Height, $"clipped text on {item.Name}");
        foreach (Point point in new[] { new Point(1, 1), new Point(item.Width / 2, item.Height / 2),
            new Point(item.Width - 2, item.Height - 2) })
        {
            for (Control? ancestor = item.Parent; ancestor != null; ancestor = ancestor.Parent)
            {
                if (ancestor is not ScrollableControl { AutoScroll: true } viewport) continue;
                Point target = viewport.PointToClient(item.PointToScreen(point));
                viewport.AutoScrollPosition = new Point(
                    ScrollPosition(viewport.HorizontalScroll, target.X - viewport.AutoScrollPosition.X),
                    ScrollPosition(viewport.VerticalScroll, target.Y - viewport.AutoScrollPosition.Y));
            }
            Point screen = item.PointToScreen(point);
            for (Control child = item; child != page; child = child.Parent!)
            {
                var parent = child.Parent!;
                var hit = parent.PointToClient(screen);
                Check(parent.ClientRectangle.Contains(hit) && parent.GetChildAtPoint(hit) == child,
                    $"{item.Name} unreachable at {hit} in {parent.GetType().Name} {parent.ClientSize} scroll {page.AutoScrollPosition}");
            }
        }

        static int ScrollPosition(ScrollProperties bar, int offset) => !bar.Visible ? 0 :
            Math.Clamp(offset - bar.LargeChange / 2, bar.Minimum, bar.Maximum - bar.LargeChange + 1);
    }

    private static void CheckTabs(ReplayPage page, string[] names)
    {
        // Start a fresh traversal even when the last mouse scroll moved the
        // existing active control outside the viewport.
        page.ActiveControl = null;
        Control? prior = null;
        foreach (string name in names)
        {
            var item = page.Controls.Find(name, true).Single();
            Check(page.SelectNextControl(prior, true, true, true, false) && page.ActiveControl == item,
                $"Tab to {name}, reached {page.ActiveControl?.Name}");
            CheckKeyboardTarget(page, item);
            prior = item;
        }
    }

    private static void CheckKeyboardTarget(ReplayPage page, Control item)
    {
        var center = item.PointToScreen(new(item.Width / 2, item.Height / 2));
        for (Control child = item; child != page; child = child.Parent!)
        {
            var parent = child.Parent!;
            var hit = parent.PointToClient(center);
            Check(parent.ClientRectangle.Contains(hit) && parent.GetChildAtPoint(hit) == child,
                $"Tab left {item.Name} {item.Text} clipped at {hit} in {parent.GetType().Name} {parent.ClientSize}");
        }
    }

    private static void LateLoad()
    {
        using var source = new Synthetic { Delayed = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var page = new ReplayPage(source);
        page.CreateControl();
        Control Get(string name) => page.Controls.Find(name, true).Single();
        var consent = (CheckBox)Get("consent");
        void Open()
        {
            consent.Checked = true;
            ((Button)Get("open")).PerformClick();
        }
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Open();
        Check(!Get("open").Enabled && Get("close").Enabled, "single load");
        page.DeactivateAsync().GetAwaiter().GetResult();
        Check(source.LastToken.IsCancellationRequested && !consent.Checked, "deactivate cancels");
        page.ActivateAsync(default).GetAwaiter().GetResult();
        source.Delayed.SetResult(source.Snapshot);
        Until(() => consent.Enabled);
        Check(Get("position").Text == "" && source.Calls == 1, "late completion ignored");
        source.Delayed = null;
        Open();
        Until(() => Get("timeline").Enabled);
        ((Button)Get("play")).PerformClick();
        source.Access = source.Access with { Session = Guid.NewGuid() };
        Until(() => !Get("timeline").Enabled);
        Check(Get("predictions").Text == "" && source.LastToken.IsCancellationRequested, "changed identity");
        source.Access = source.Access with { Mode = ResearchMode.Live };
        page.Bind(source);
        Check(!consent.Enabled && !Get("open").Enabled, "offline only");
    }

    private static void CancelAndReject()
    {
        using var source = new Synthetic();
        using var activation = new CancellationTokenSource();
        using var page = new ReplayPage(source);
        page.CreateControl();
        page.ActivateAsync(activation.Token).GetAwaiter().GetResult();
        Control Get(string name) => page.Controls.Find(name, true).Single();
        var consent = (CheckBox)Get("consent");
        var scrub = (TrackBar)Get("timeline");
        void Open()
        {
            consent.Checked = true;
            ((Button)Get("open")).PerformClick();
        }
        var valid = source.Snapshot;
        source.Snapshot = valid with { Access = valid.Access with { Session = Guid.NewGuid() } };
        Open();
        Until(() => Get("status").Text.StartsWith("Invalid"));
        Check(!consent.Checked && !scrub.Enabled && source.LastToken.IsCancellationRequested, "invalid load cleared");
        source.Snapshot = valid with { Histories = [] };
        Open();
        Until(() => scrub.Enabled);
        Check(Get("predictions").Text.Contains("V2 history unavailable"), "missing evaluations");
        scrub.Value = scrub.Maximum - 1;
        ((Button)Get("play")).PerformClick();
        Until(() => scrub.Value == scrub.Maximum);
        Check(Get("status").Text == "End of session", "end stops");
        consent.Checked = false;
        Check(!scrub.Enabled && Get("position").Text == "" && source.LastToken.IsCancellationRequested, "withdraw consent");
        Open();
        Until(() => scrub.Enabled);
        ((Button)Get("play")).PerformClick();
        activation.Cancel();
        Until(() => !scrub.Enabled);
        Check(!consent.Checked && Get("predictions").Text == "" && source.LastToken.IsCancellationRequested, "activation cancellation");
    }
}
