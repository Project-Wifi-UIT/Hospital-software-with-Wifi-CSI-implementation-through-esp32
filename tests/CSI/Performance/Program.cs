global using Csi.Research;
global using Csi.Research.Charts;
global using Csi.Research.Studio;
global using Csi.Research.Studio.Charts;
global using System.Diagnostics;
global using System.Reflection;
global using static Performance.Probe;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Performance;

internal static class Probe
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, Private)!.GetValue(owner)!;
    public static T Method<T>(object owner, string name) where T : Delegate =>
        owner.GetType().GetMethod(name, Private)!.CreateDelegate<T>(owner);

    static int passed;
    public static void Require(bool ok, string condition)
    {
        if (!ok) throw new InvalidOperationException(condition);
        passed++;
    }

    public static double Ms(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    [STAThread]
    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int cycles = 3, seconds = 4;
        if (args.Length != 0 && (args.Length != 2 ||
            !int.TryParse(args[0], out cycles) || cycles is < 3 or > 100 ||
            !int.TryParse(args[1], out seconds) || seconds is < 3 or > 300))
        {
            Console.Error.WriteLine("Usage: Performance [cycles (3..100) seconds-per-load (3..300)]");
            return 2;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Control.CheckForIllegalCrossThreadCalls = true;
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        using var loop = new ApplicationContext();
        using var watchdog = new System.Threading.Timer(_ =>
        {
            Console.Error.WriteLine("FAIL timeout");
            Environment.Exit(1);
        }, null, TimeSpan.FromSeconds(120 + cycles * (5 * seconds + 45)), Timeout.InfiniteTimeSpan);
        int result = 1;
        ui.Post(async _ =>
        {
            try
            {
                Console.WriteLine($"Synthetic hidden STA, runtime {Environment.Version}, logical CPUs {Environment.ProcessorCount}");
                await Run(cycles, seconds);
                Console.WriteLine($"PASS {passed} checks, 0 failures");
                result = 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"FAIL after {passed} checks: {e}");
            }
            finally { loop.ExitThread(); }
        }, null);
        Application.Run(loop);
        return result;
    }

    static async Task Run(int cycles, int seconds)
    {
        Resources.NegativeControl();
        Latency.RetentionControl();
        await Workloads.NegativeControls();
        var samples = new List<Resources>();
        // A second complete teardown lets process-wide UI caches settle. Show both
        // readings, then compare each measured run with the last warm teardown.
        for (int i = -1; i <= cycles; ++i)
        {
            Console.WriteLine(i <= 0 ? $"Warm-up {i + 2}/2 (excluded)" : $"Cycle {i}/{cycles}");
            int duration = i <= 0 ? 2 : seconds;
            await Task.Run(Workloads.Backend);
            await Workloads.Chart(duration);
            await Workloads.Host(duration);
            // Let queued teardown callbacks run and compare like-for-like retained usage.
            await Task.Delay(150);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            await Task.Yield();
            var sample = Resources.Read();
            if (i >= 0) samples.Add(sample);
            Console.WriteLine($"After disposal {sample}");
        }
        Resources.Verify(samples);
    }
}

// Each phase has a bounded time window. Retain at most 65536 recent latency samples.
internal sealed class Latency
{
    const int Capacity = 65536;
    readonly List<double> values = [];
    int count;
    public double Maximum { get; private set; }
    public void Add(double ms)
    {
        if (values.Count < Capacity) values.Add(ms);
        else values[count % Capacity] = ms;
        Maximum = Math.Max(Maximum, ms);
        count++;
    }
    public override string ToString()
    {
        if (count == 0) throw new InvalidOperationException("empty latency series");
        var sorted = values.Order().ToArray();
        double P(double p) => sorted[(int)Math.Ceiling(sorted.Length * p) - 1];
        return $"total={count} retained={sorted.Length} ms p50={P(.5):F3} p95={P(.95):F3} " +
            $"retainedMax={sorted[^1]:F3} max={Maximum:F3}";
    }

    public static void RetentionControl()
    {
        var series = new Latency();
        series.Add(999);
        for (int i = 0; i < Capacity; ++i) series.Add(1);
        var report = series.ToString();
        Require(report == "total=65537 retained=65536 ms p50=1.000 p95=1.000 retainedMax=1.000 max=999.000",
            "latency window excludes evicted spike but preserves overall maximum");
        Console.WriteLine($"Latency control {report}");
    }
}

internal sealed record Resources(int Gdi, int Threads, int Handles, long Managed, long Private, long Working)
{
    [DllImport("user32.dll")] static extern int GetGuiResources(nint process, uint flag);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    public static Resources Read()
    {
        using var p = Process.GetCurrentProcess();
        return new(GetGuiResources(p.Handle, 0), p.Threads.Count, p.HandleCount,
            GC.GetTotalMemory(false), p.PrivateMemorySize64, p.WorkingSet64);
    }
    public override string ToString() =>
        $"GDI={Gdi} threads={Threads} handles={Handles} MiB managed={Managed / 1048576d:F2} private={Private / 1048576d:F2} working={Working / 1048576d:F2}";

    static bool RetainedGdi(Resources start, Resources end) => end.Gdi > start.Gdi + 3;

    public static void NegativeControl()
    {
        // Use memory DCs. The process brush count can remain high after DeleteObject.
        var contexts = new nint[16];
        var start = Read();
        int held, released = 0;
        try
        {
            for (int i = 0; i < contexts.Length; ++i) contexts[i] = CreateCompatibleDC(0);
            var peak = Read();
            held = peak.Gdi;
            Require(contexts.All(dc => dc != 0) && RetainedGdi(start, peak), "GDI detector insensitive");
        }
        finally
        {
            foreach (var dc in contexts)
                if (dc != 0 && DeleteDC(dc)) released++;
        }
        var end = Read();
        Console.WriteLine($"GDI control baseline={start.Gdi} held={held} freed={released} after={end.Gdi}");
        Require(released == contexts.Length && !RetainedGdi(start, end), "memory DC cleanup");
    }

    public static void Verify(List<Resources> samples)
    {
        var first = samples[0];
        var last = samples[^1];
        Console.WriteLine($"Post-GC ranges GDI={samples.Min(s => s.Gdi)}..{samples.Max(s => s.Gdi)} " +
            $"threads={samples.Min(s => s.Threads)}..{samples.Max(s => s.Threads)} " +
            $"handles={samples.Min(s => s.Handles)}..{samples.Max(s => s.Handles)} " +
            $"MiB managed={samples.Min(s => s.Managed) / 1048576d:F2}..{samples.Max(s => s.Managed) / 1048576d:F2} " +
            $"private={samples.Min(s => s.Private) / 1048576d:F2}..{samples.Max(s => s.Private) / 1048576d:F2}");
        bool rising = samples.Zip(samples.Skip(1)).All(p => p.Second.Gdi > p.First.Gdi);
        Require(samples.All(s => s.Gdi > 0) && !rising && !RetainedGdi(first, last), "GDI retention after disposal");
        Require(last.Managed - first.Managed < 16 * 1024 * 1024, "managed retention over 16 MiB");
    }
}

internal sealed class Phase(string label) : IDisposable
{
    readonly Resources start = Resources.Read();
    readonly Process process = Process.GetCurrentProcess();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly long allocated = GC.GetTotalAllocatedBytes();
    readonly TimeSpan cpu = CpuNow();

    static TimeSpan CpuNow()
    {
        using var p = Process.GetCurrentProcess();
        return p.TotalProcessorTime;
    }

    public void Dispose()
    {
        var used = process.TotalProcessorTime - cpu;
        process.Dispose();
        double seconds = clock.Elapsed.TotalSeconds;
        Console.WriteLine($"{label} wall={seconds:F2}s CPU={used.TotalSeconds:F2}s cores={used.TotalSeconds / seconds:F2} " +
            $"allocated={(GC.GetTotalAllocatedBytes() - allocated) / 1048576d:F2}MiB start {start} end {Resources.Read()}");
    }
}
