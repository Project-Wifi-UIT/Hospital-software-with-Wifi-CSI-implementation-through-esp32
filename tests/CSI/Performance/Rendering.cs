namespace Performance;

// Hidden HWNDs do not normally receive screen paints. Draw only on actual control
// invalidations, with the production timer running on the STA message loop.
internal sealed class Renderer : IDisposable
{
    readonly Control view;
    readonly Bitmap surface;
    readonly Graphics graphics;
    readonly PaintEventArgs args;
    readonly Action<PaintEventArgs> draw;
    readonly Func<long> sequence;
    readonly System.Windows.Forms.Timer timer;
    readonly Latency paint = new();
    readonly Latency interval = new();
    long lastPaint, lastSequence = -1;
    int events, ticks, beforeFirstTick;
    public int Count { get; private set; }

    public Renderer(Control view, Func<long> sequence, Control? timerOwner = null)
    {
        this.view = view;
        this.sequence = sequence;
        _ = view.Handle;
        surface = new Bitmap(view.Width, view.Height);
        graphics = Graphics.FromImage(surface);
        args = new PaintEventArgs(graphics, view.ClientRectangle);
        draw = Method<Action<PaintEventArgs>>(view, "OnPaint");
        timer = Field<System.Windows.Forms.Timer>(timerOwner ?? view, "timer");
        timer.Tick += Tick;
        view.Paint += Painted;
        view.Invalidated += Requested;
    }

    void Tick(object? sender, EventArgs e) => ticks++;

    // CameraPage polls once synchronously when starting, before any timer tick.
    public void ExcludeStartup() => beforeFirstTick = Count;

    void Painted(object? sender, PaintEventArgs e)
    {
        if (e == args) events++;
    }

    void Requested(object? sender, InvalidateEventArgs e)
    {
        long sample = sequence();
        if (sample < 0 || sample == lastSequence) return;
        lastSequence = sample;
        var begin = Stopwatch.GetTimestamp();
        graphics.Clear(view.BackColor);
        draw(args);
        paint.Add(Ms(begin));
        if (lastPaint != 0) interval.Add(Ms(lastPaint));
        lastPaint = Stopwatch.GetTimestamp();
        Count++;
    }

    public void Report(string label, double elapsed)
    {
        int timed = Count - beforeFirstTick;
        Require(timed > 1 && timed <= ticks && Count == events, label + " completed timer Paint callbacks");
        var plot = view is SignalChart ? Field<Rectangle>(view, "plot") : view.ClientRectangle;
        Console.WriteLine($"{label} {surface.Width}x{surface.Height} dpi={view.DeviceDpi} " +
            $"plot={plot.Width}x{plot.Height} ticks={ticks} completed={timed} startup={beforeFirstTick} " +
            $"fps={timed / elapsed:F2} paint {paint} interval {interval}");
        Require(!plot.IsEmpty, label + " plot was replaced by resize prompt");
        if (view is not SignalChart)
        {
            var pixel = surface.GetPixel(surface.Width / 2, surface.Height / 2);
            Require(pixel.R == (byte)lastSequence && pixel.G == pixel.R && pixel.B == pixel.R,
                "painted pixel matches synthetic sequence");
        }
    }

    public void Dispose()
    {
        timer.Tick -= Tick;
        view.Invalidated -= Requested;
        view.Paint -= Painted;
        args.Dispose();
        graphics.Dispose();
        surface.Dispose();
    }
}

internal static partial class Workloads
{
    internal static LinkSample[] Pair(long n)
    {
        double wave = Math.Sin(n / 30d);
        return [
            new("a", "b", .5 + wave / 4, n % 120 == 0 ? null : wave, -55 + wave, .2 + wave / 8, 1),
            new("b", "a", .5 - wave / 4, n % 120 is >= 60 and < 63 ? null : -wave, -57, .03, 1)
        ];
    }

    public static async Task Chart(int seconds)
    {
        using var chart = new SignalChart { Size = new(1280, 720) };
        _ = chart.Handle;
        var window = Field<ChartWindow>(chart, "window");
        window.SelectSeconds(60);
        var history = window.Incoming;
        var id = Guid.NewGuid();
        long n = 0;
        void Feed()
        {
            chart.Append(new(StudioState.Running,
                [new(id, n, n * 1_000_000 / 120, [.. Pair(n)], .3, "synthetic", null)], 0));
            n++;
        }
        while (n < SignalHistory.Capacity) Feed();
        using var renderer = new Renderer(chart, () => history[history.Count - 1].Sequence);
        using var phase = new Phase("Chart");
        long initial = n;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            long due = initial + (long)(clock.Elapsed.TotalSeconds * 120);
            while (n < due) Feed();
            await Task.Delay(4);
        }
        double elapsed = clock.Elapsed.TotalSeconds;
        renderer.Report($"Chart 60s input={n - initial} rate={(n - initial) / elapsed:F2}Hz", elapsed);
        Require(history.Count == SignalHistory.Capacity && history[history.Count - 1].Sequence == n - 1 &&
            history[0].Sequence == n - history.Count && window.WidthUs == 60_000_000 &&
            !Field<Rectangle>(chart, "plot").IsEmpty, "full plot and bounded history");
    }

    public static async Task Backend()
    {
        await using var backend = new SyntheticBackend();
        await backend.StartAsync(default);
        var health = new Latency();
        for (int i = 0; i < 210; i++)
        {
            long start = Stopwatch.GetTimestamp();
            var reply = await backend.SendAsync("health", null, default);
            if (i >= 10) health.Add(Ms(start));
            if (!reply.Ok) throw new InvalidOperationException("synthetic health");
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var reader = backend.ReadAsync(timeout.Token).GetAsyncEnumerator();
        var reads = new Latency();
        for (int i = 0; i < 13; ++i)
        {
            long start = Stopwatch.GetTimestamp();
            if (!await reader.MoveNextAsync()) throw new InvalidOperationException("synthetic feed ended");
            if (i > 0) reads.Add(Ms(start));
        }
        Console.WriteLine($"SyntheticBackend health {health} read wait incl producer (25Hz requested) {reads}");

        // Stall this one reader. The next retained sequence must account for
        // exactly the real backend channel's drop count at dequeue time.
        long expected = reader.Current.Sequence + 1;
        var command = System.Text.Json.JsonSerializer.SerializeToElement(new { hz = 120 });
        Require((await backend.SendAsync("syntheticStart", command, timeout.Token)).Ok, "backend rate request");
        async Task<long> Drops()
        {
            var reply = await backend.SendAsync("health", null, timeout.Token);
            return reply.Data!.Value.GetProperty("dropped").GetInt64();
        }
        while (await Drops() < 8) await Task.Delay(50, timeout.Token);
        long before = await Drops();
        Require(await reader.MoveNextAsync(), "backend queue after pressure");
        long skipped = reader.Current.Sequence - expected;
        long after = await Drops();
        Require(before <= skipped && skipped <= after, "oldest drops match sequence gap");
        long oldest = reader.Current.Sequence, firstUs = reader.Current.ElapsedUs;
        for (int i = 1; i < 128; ++i)
            if (!await reader.MoveNextAsync() || reader.Current.Sequence != oldest + i)
                throw new InvalidOperationException("backend retained sequence");
        double hz = 127e6 / (reader.Current.ElapsedUs - firstUs);
        Console.WriteLine($"SyntheticBackend pressure gap={skipped} drop bracket={before}..{after} drained=128 " +
            $"requested=120Hz retained producer rate={hz:F2}Hz");
    }
}
