using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Csi.Research;
using Csi.Research.Charts;
using Csi.Research.Studio;
using Csi.Research.Studio.Charts;

internal static class ChartChecks
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly LinkSample A = new("a", "b", .2, .3, -50, .1, 4);
    private static readonly LinkSample B = new("b", "a", .7, null, -70, .5, 2);
    private static int passed;

    private static void Check(bool okay, string name)
    {
        if (!okay) throw new InvalidOperationException(name);
        Console.WriteLine($"PASS {++passed} {name}");
    }

    [STAThread]
    private static int Main()
    {
        var watch = Stopwatch.StartNew();
        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            History();
            Viewport();
            Render();
            DenseGaps();
            Benchmark();
            Console.WriteLine($"{passed} passed, 0 failed, 0 skipped in {watch.Elapsed.TotalSeconds:F2}s");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"{passed} passed, failed after {watch.Elapsed.TotalSeconds:F2}s: {e}");
            return 1;
        }
    }

    private static void History()
    {
        var h = new SignalHistory();
        Check(!h.Append(Guid.Empty, 0, 0, [], null) && !h.Append(Id, -1, 0, [], null)
            && !h.Append(Id, 0, -1, [], null), "invalid identity and time");
        Check(!h.Append(Id, 0, 0, [A, A], null) && h.From == null && h.Count == 0,
            "duplicate direction rejected atomically");
        Check(h.Append(Id, 1, 5, [A, B], .4) && h.Append(Id, 2, 5, [B, A], null)
            && h[1].Forward.Amplitude == .2 && h[1].Reverse.RssiDbm == -70 && !h[1].GapBefore,
            "stable directions at equal elapsed time");
        Check(!h.Append(Id, 2, 6, [], null) && !h.Append(Id, 3, 4, [], null)
            && !h.Append(Guid.NewGuid(), 3, 6, [B], null) && h.Count == 2, "stale and foreign frames");
        Check(!h.Append(Id, 3, 6, [null!], null) && !h.Append(Id, 3, 6, [A, B, A], null)
            && !h.Append(Id, 3, 6, [B with { To = "c" }], null), "invalid link set");
        Check(h.Append(Id, 4, 8, [B], double.PositiveInfinity) && h[2].GapBefore &&
            h[2].Forward == default && h[2].Reverse.PhaseRad == null && h[2].Threshold == null,
            "missing direction, phase, sequence and threshold");
        Check(h.Append(Id, 5, 9, [A with { PhaseRad = double.NaN }, B with { Packets = 0 }], null)
            && h[3].Forward.PhaseRad == null && h[3].Forward.Amplitude == .2 && h[3].Reverse == default,
            "nonfinite and zero packet values");
        h.Clear();
        for (int i = 0; i < 3 * SignalHistory.Capacity; ++i) h.Append(Id, i, i, [A], null);
        Check(h.Count == SignalHistory.Capacity && h[0].Sequence == 2 * h.Count &&
            h[h.Count - 1].Sequence == 3 * h.Count - 1 && h.LowerBound(2 * h.Count + 15) == 15,
            "three ring rotations and binary search");
    }

    private static void Viewport()
    {
        var v = new ChartWindow();
        for (int i = 0; i <= 80; ++i) v.Incoming.Append(Id, i, i * 1_000_000, [A], null);
        v.SelectSeconds(30);
        Check(v.StartUs == 50_000_000 && v.EndUs == 80_000_000, "select rolling range");
        v.Zoom(true, .5);
        Check(v.StartUs == 57_500_000 && v.EndUs == 72_500_000 && !v.Following, "cursor anchor");
        for (int i = 0; i < 20; ++i) v.Pan(-1);
        Check(v.StartUs == 0, "left clamp");
        for (int i = 0; i < 20; ++i) v.Pan(1);
        Check(v.Following && v.EndUs == 80_000_000, "right clamp and follow");
        for (int i = 0; i < 20; ++i) v.Zoom(true);
        Check(v.WidthUs == 1_000_000, "minimum zoom");
        for (int i = 0; i < 20; ++i) v.Zoom(false);
        Check(v.WidthUs == 60_000_000, "maximum zoom");
        v.TogglePause();
        for (int i = 81; i <= 10000; ++i) v.Incoming.Append(Id, i, i * 1_000_000L, [B], null);
        Check(v.Display.Count == 81 && v.EndUs == 80_000_000 && v.Incoming.Count == SignalHistory.Capacity,
            "pause survives live ring eviction");
        v.TogglePause();
        Check(v.EndUs == 10_000_000_000, "resume current samples");
        v.Reset();
        v.Incoming.Append(Id, 0, long.MaxValue, [], null);
        v.Zoom(true);
        v.Pan(1);
        Check(v.EndUs == long.MaxValue && v.StartUs >= 0, "long elapsed bounds");
    }

    private static StudioSignal Signal(long n, long us, LinkSample a, double? threshold = .35) =>
        new(Id, n, us, [a, B], threshold, "synthetic", null);

    private static StudioSnapshot Batch(params StudioSignal[] signals) =>
        new(StudioState.Running, [.. signals], 0);

    private static T Field<T>(SignalChart chart, string name) =>
        (T)typeof(SignalChart).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(chart)!;

    private static Bitmap Draw(SignalChart chart)
    {
        var bitmap = new Bitmap(chart.Width, chart.Height);
        chart.DrawToBitmap(bitmap, chart.ClientRectangle);
        return bitmap;
    }

    private static int Pixels(Bitmap image, Rectangle rect, int rgb)
    {
        int count = 0;
        for (int y = rect.Top; y < rect.Bottom; ++y)
            for (int x = rect.Left; x < rect.Right; ++x)
                if ((image.GetPixel(x, y).ToArgb() & 0xffffff) == rgb) count++;
        return count;
    }

    private static void Render()
    {
        using var chart = new SignalChart { Size = new(900, 600) };
        try { chart.Append(null!); Check(false, "null snapshot"); }
        catch (ArgumentNullException) { Check(true, "null snapshot"); }
        try { chart.ApplySettings(null!); Check(false, "null settings"); }
        catch (ArgumentNullException) { Check(true, "null settings"); }
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "signals.json")));
        var frames = fixture.RootElement.GetProperty("signals").Deserialize<StudioSignal[]>(JsonSerializerOptions.Web)!;
        chart.Append(Batch(frames));
        var v = Field<ChartWindow>(chart, "window");
        Check(v.Display.Count == 2 && v.Display[1].GapBefore && v.Display[1].Reverse == default,
            "approved synthetic fixture, dropped sequence and session boundary");
        chart.ResetSeries();
        chart.Append(Batch(Signal(0, 0, A), Signal(1, 2_000_000, A),
            Signal(3, 4_000_000, A), Signal(4, 6_000_000, A with { PhaseRad = null }, null),
            Signal(5, 8_000_000, A), Signal(6, 10_000_000, A)));
        using var image = Draw(chart);
        var plot = Field<Rectangle>(chart, "plot");
        Console.WriteLine($"Offscreen {chart.Size} DPI {chart.DeviceDpi} plot {plot}");
        Check(!plot.IsEmpty && plot.Right <= chart.Width && plot.Bottom <= chart.Height, "plot bounds");
        int line = chart.Font.Height + 4, lane = plot.Height / 4;
        // Inspect only the numeric plot, excluding its title and missing-data strip.
        Rectangle Strip(int index, int percent) => new(plot.Left + plot.Width * percent / 100,
            plot.Top + index * lane + 2 * line, plot.Width / 12, lane - 2 * line);
        const int cyan = 0x50D9EF, amber = 0xFFCA72;
        Check(Pixels(image, Strip(0, 5), cyan) > 0 && Pixels(image, Strip(0, 5), amber) > 0,
            "both directions visible");
        for (int i = 0; i < 4; ++i)
            Check(Pixels(image, Strip(i, 25), cyan) + Pixels(image, Strip(i, 25), amber) == 0,
                $"no line across skipped sequence lane {i}");
        Check(Pixels(image, Strip(1, 50), cyan) == 0 && Pixels(image, Strip(0, 50), cyan) > 0
            && Pixels(image, Strip(1, 5), amber) == 0, "null phase independent of amplitude");
        Check(Pixels(image, Strip(3, 5), 0xEFF6FF) > 0 && Pixels(image, Strip(3, 50), 0xEFF6FF) == 0,
            "interrupted threshold overlay");
        Check(Pixels(image, new(plot.Right, plot.Top, chart.Width - plot.Right, plot.Height), cyan) == 0,
            "right edge clipped");
        var buttons = Field<Button[]>(chart, "commands");
        var ranges = Field<Button[]>(chart, "ranges");
        ranges[3].PerformClick();
        Check(v.WidthUs == 60_000_000 && ranges[3].BackColor != ranges[2].BackColor, "time selection command");
        ranges[1].PerformClick();
        buttons[5].PerformClick();
        chart.Append(Batch(Signal(7, 12_000_000, A)));
        Check(v.Paused && v.Display.Count == 6 && v.Incoming.Count == 7, "pause command keeps ingesting");
        buttons[5].PerformClick();
        buttons[1].PerformClick();
        buttons[2].PerformClick();
        Check(!v.Paused && v.WidthUs == 5_000_000 && v.EndUs == 10_750_000, "resume, zoom and pan commands");
        buttons[4].PerformClick();
        Check(v.Following && v.EndUs == 12_000_000, "latest command");
        chart.ApplySettings(new(StudioTheme.Light, StudioLanguage.Vietnamese));
        chart.Size = new(480, 560);
        using var light = Draw(chart);
        Check(chart.AccessibleName!.Contains("Tín hiệu") && buttons.Concat(ranges).All(b => b.TabStop &&
            b.Right <= b.Parent!.Width && b.Bottom <= b.Parent.Height) &&
            Pixels(light, Field<Rectangle>(chart, "plot"), 0x007062) > 0, "narrow Vietnamese light layout");
        buttons[5].PerformClick();
        chart.Append(new(StudioState.Disconnected, [], 0));
        Check(!v.Paused && v.Display.Count == 0 && v.Incoming.Session == Guid.Empty,
            "disconnect clears paused and live displays");
        chart.Append(Batch(Signal(0, 0, A with { Amplitude = double.MaxValue }),
            Signal(1, 60_000_000, A with { Amplitude = -double.MaxValue })));
        v.Pan(-1);
        using var clipped = Draw(chart);
        Check(Pixels(clipped, Field<Rectangle>(chart, "plot"), 0x007062) > 0, "segment crosses both edges");
        chart.Size = new(140, 120);
        using var tiny = Draw(chart);
        Check(Field<Rectangle>(chart, "plot").IsEmpty, "unusable viewport suppressed");
        chart.ResetSeries();
        chart.Append(Batch(frames[2]));
        Check(v.Display.Count == 1 && v.Display.Session == frames[2].Session && v.Display.From == null,
            "reset accepts next session without carrying directions");
    }

    private static void DenseGaps()
    {
        using var chart = new SignalChart { Size = new(1280, 720) };
        var reverse = B with { PhaseRad = -.4 };
        Bitmap RenderDense(int missing, bool forward = true, bool backward = false, bool threshold = false)
        {
            chart.ResetSeries();
            Field<Button[]>(chart, "ranges")[3].PerformClick();
            for (int begin = 0; begin <= 7200; begin += 120)
            {
                var batch = new StudioSignal[Math.Min(120, 7201 - begin)];
                for (int j = 0; j < batch.Length; j++)
                {
                    int i = begin + j;
                    bool gap = i >= 3600 && i < 3600 + missing;
                    var a = gap && forward ? A with { PhaseRad = null } : A;
                    var b = gap && backward ? B : reverse;
                    batch[j] = new(Id, i, i * 1_000_000L / 120, [a, b],
                        gap && threshold ? null : .35, "synthetic", null);
                }
                chart.Append(Batch(batch));
            }
            return Draw(chart);
        }

        using var complete = RenderDense(0);
        static byte[] Encode(Bitmap picture)
        {
            using var data = new MemoryStream();
            picture.Save(data, System.Drawing.Imaging.ImageFormat.Png);
            return data.ToArray();
        }
        var baseline = Encode(complete);
        using var one = RenderDense(1);
        using var three = RenderDense(3);
        bool singleChanged = !baseline.SequenceEqual(Encode(one));
        bool tripleChanged = !baseline.SequenceEqual(Encode(three));
        Check(singleChanged && tripleChanged,
            $"7201-point phase PNG differs from baseline for one ({singleChanged}) and three ({tripleChanged}) nulls");
        var plot = Field<Rectangle>(chart, "plot");
        int lane = plot.Height / 4, line = chart.Font.Height + 4;
        int center = plot.Left + plot.Width / 2;
        Rectangle Markers(int index) => new(center - 6, plot.Top + index * lane + line, 13, line);
        Rectangle Data(int index) => new(center - 16, plot.Top + index * lane + 2 * line, 33, lane - 2 * line);
        const int cyan = 0x50D9EF, amber = 0xFFCA72, white = 0xEFF6FF;
        Check(!plot.IsEmpty && Field<ChartWindow>(chart, "window").Display.Count == 7201 &&
            Pixels(complete, Markers(1), cyan) + Pixels(complete, Markers(1), amber) == 0,
            "7201 samples over 60 seconds, uninterrupted phase has no missing markers");
        foreach (int length in new[] { 1, 3 })
        {
            var image = length == 1 ? one : three;
            Check(Pixels(image, Markers(1), cyan) >= 5 && Pixels(image, Markers(1), amber) == 0,
                $"visible forward phase gap at 30 seconds for {length} missing samples");
            Check(Pixels(image, Data(1), amber) == Pixels(complete, Data(1), amber) &&
                Pixels(image, Data(1), amber) > 0 && Pixels(image, Markers(0), cyan) == 0 &&
                Pixels(image, Data(0), cyan) == Pixels(complete, Data(0), cyan),
                $"unchanged reverse phase and amplitude for {length} missing samples");
        }
        using var other = RenderDense(1, forward: false, backward: true);
        Check(Pixels(other, Markers(1), amber) >= 5 && Pixels(other, Markers(1), cyan) == 0 &&
            Pixels(other, Data(1), cyan) == Pixels(complete, Data(1), cyan), "isolated reverse phase gap");
        using var both = RenderDense(1, backward: true, threshold: true);
        Check(Pixels(both, Markers(1), cyan) >= 5 && Pixels(both, Markers(1), amber) >= 5 &&
            Pixels(both, Markers(3), white) >= 5, "coincident gaps remain separately visible");
        chart.Height = 360;
        using var compact = Draw(chart);
        plot = Field<Rectangle>(chart, "plot");
        lane = plot.Height / 4;
        Console.WriteLine($"DPI {chart.DeviceDpi} line {line} chart {chart.ClientSize} toolbar {Field<FlowLayoutPanel>(chart,"toolbar").Bottom} plot {plot} lane {lane}");
        Check(!plot.IsEmpty && Pixels(compact, Markers(1), cyan) >= 5 &&
            Pixels(compact, Markers(1), amber) >= 5 && Pixels(compact, Data(0), cyan) > 0,
            "compact chart keeps gap rows separate from measurements");
        chart.Height = Field<FlowLayoutPanel>(chart, "toolbar").Bottom + 13 * line;
        using var tight = Draw(chart);
        plot = Field<Rectangle>(chart, "plot");
        lane = plot.Height / 4;
        Check(!plot.IsEmpty && lane >= 2 * line + Math.Max(8, line / 2) &&
            Pixels(tight, Markers(1), cyan) >= 5 && Pixels(tight, Markers(1), amber) >= 5 &&
            Pixels(tight, Data(0), cyan) > 0, "scaled compact lanes preserve both gaps and data");
    }

    [DllImport("user32.dll")]
    private static extern int GetGuiResources(IntPtr process, int flags);

    private static void Benchmark()
    {
        using var process = Process.GetCurrentProcess();
        using var chart = new SignalChart { Size = new(1280, 720) };
        using var target = new Bitmap(chart.Width, chart.Height);
        var v = Field<ChartWindow>(chart, "window");
        Field<Button[]>(chart, "ranges")[3].PerformClick();
        long n = 0;
        void Feed()
        {
            double wave = Math.Sin(n / 30d);
            var a = A with { Amplitude = .5 + wave / 4, RssiDbm = -55 + wave, PhaseRad = wave, Spread = .2 + wave / 8 };
            var b = B with { Amplitude = .5 - wave / 4, PhaseRad = -wave };
            // Exercise both one- and three-sample missing intervals every second.
            if (n % 120 == 0) a = a with { PhaseRad = null };
            if (n % 120 is >= 60 and < 63) b = b with { PhaseRad = null };
            chart.Append(Batch(Signal(n, n * 1_000_000 / 120, a) with { Links = [a, b] }));
            n++;
        }
        for (int i = 0; i < SignalHistory.Capacity; i++) Feed();
        for (int i = 0; i < 4; ++i) chart.DrawToBitmap(target, chart.ClientRectangle);
        var whole = Stopwatch.StartNew();
        for (int i = 0; i < 20; ++i) chart.DrawToBitmap(target, chart.ClientRectangle);
        Console.WriteLine($"20 DrawToBitmap copies including toolbar, mean {whole.Elapsed.TotalMilliseconds / 20:F2} ms");
        using var graphics = Graphics.FromImage(target);
        using var paint = new PaintEventArgs(graphics, chart.ClientRectangle);
        var draw = typeof(SignalChart).GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Action<PaintEventArgs>>(chart);
        void Frame()
        {
            for (int j = 0; j < 5; ++j) Feed();
            graphics.Clear(chart.BackColor);
            draw(paint);
        }
        for (int i = 0; i < 12; ++i) Frame();
        Check(!Field<Rectangle>(chart, "plot").IsEmpty && v.WidthUs == 60_000_000, "full width benchmark");
        process.Refresh();
        int handles = GetGuiResources(process.Handle, 0), threads = process.Threads.Count;
        long memory = process.PrivateMemorySize64;
        var cpu = process.TotalProcessorTime;
        var samples = new double[120];
        var total = Stopwatch.StartNew();
        for (int i = 0; i < samples.Length; ++i)
        {
            long start = Stopwatch.GetTimestamp();
            Frame();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        total.Stop();
        process.Refresh();
        Array.Sort(samples);
        int after = GetGuiResources(process.Handle, 0);
        Console.WriteLine($"120 unpaced 1280x720 offscreen plot paints, 60s at 120Hz, " +
            $"mean {samples.Average():F2} ms p95 {samples[113]:F2} ms, {120 / total.Elapsed.TotalSeconds:F1} FPS, " +
            $"CPU {(process.TotalProcessorTime - cpu).TotalSeconds:F2}s over {total.Elapsed.TotalSeconds:F2}s, " +
            $"private MiB {memory >> 20} -> {process.PrivateMemorySize64 >> 20}, " +
            $"threads {threads} -> {process.Threads.Count}, GDI {handles} -> {after}");
        Check(after <= handles + 3 && handles > 0, "bounded GDI count after warmup");
        Check(v.Incoming.Count == SignalHistory.Capacity && v.Incoming[v.Incoming.Count - 1].Sequence == n - 1,
            "bounded history and latest frame retained");
        Check(samples.Average() < 50, "mean below 50 ms per offscreen render");

        // Pump the WinForms timer without opening a window. Render once per invalidation,
        // counting any coalescing separately from lost input frames.
        int rendered = 0;
        bool requested = false;
        chart.Invalidated += (_, _) => requested = true;
        long begin = n;
        var elapsed = Stopwatch.StartNew();
        while (elapsed.ElapsedMilliseconds < 3000)
        {
            long due = begin + (long)(elapsed.Elapsed.TotalSeconds * 120);
            while (n < due) Feed();
            Application.DoEvents();
            if (!requested)
            {
                Thread.Sleep(1);
                continue;
            }
            requested = false;
            graphics.Clear(chart.BackColor);
            draw(paint);
            rendered++;
        }
        Console.WriteLine($"Hidden timer, {n - begin} inputs, {rendered} paints, " +
            $"{rendered / elapsed.Elapsed.TotalSeconds:F1} FPS over {elapsed.Elapsed.TotalSeconds:F2}s");
        Check(rendered <= Math.Ceiling(30 * elapsed.Elapsed.TotalSeconds) + 1,
            "chart paint budget remains bounded under continuous input");
        Check(rendered > 0 && rendered < n - begin && v.Incoming[v.Incoming.Count - 1].Sequence == n - 1,
            "timer coalesces paints without dropping inputs");
    }
}
