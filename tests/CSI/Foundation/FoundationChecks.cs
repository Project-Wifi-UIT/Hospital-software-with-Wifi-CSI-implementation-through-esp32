using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Csi.Research;
using Csi.Research.Studio;

internal static class FoundationChecks
{
    private static int passed;

    [STAThread]
    private static void Main(string[] args)
    {
        var timer = Stopwatch.StartNew();
        var store = new StudioSettingsStore(args.Single());
        Check(store.Load() == new StudioSettings(StudioTheme.Light, StudioLanguage.English), "first launch");
        var dark = new StudioSettings(StudioTheme.Dark);
        Check(store.TrySave(dark) && store.Load() == dark, "saved dark theme preserved");
        var settings = new StudioSettings(StudioTheme.Light, StudioLanguage.Vietnamese);
        Check(store.TrySave(settings) && store.Load() == settings, "preferences round trip");
        var path = Path.Combine(args[0], "settings.json");
        Check(File.ReadAllText(path) == """{"Theme":1,"Language":1}""", "only preferences persisted");
        File.WriteAllText(path, """{"Theme":99}""");
        Check(store.Load() == new StudioSettings(), "undefined enum rejected");
        File.WriteAllText(path, "{");
        Check(store.Load() == new StudioSettings(), "damaged settings recover");

        var ui = new QueuedContext();
        var empty = new StudioFactory();
        var unavailable = empty.CreateSession(ui);
        unavailable.Start();
        Check(!empty.IsAvailable(ResearchMode.Synthetic) && unavailable.State == StudioState.Unavailable,
            "no generated fallback");
        Check(Stop(unavailable), "close without backend");
        ui.Flush();

        var fake = new Fake();
        var factory = new StudioFactory(mode => fake);
        Check(factory.IsAvailable(ResearchMode.Synthetic) && !factory.IsAvailable(ResearchMode.Offline)
            && !factory.IsAvailable(ResearchMode.Live), "synthetic only");
        try { factory.CreateSession(ui, ResearchMode.Live); throw new Exception("Live accepted"); }
        catch (NotSupportedException) { Check(true, "live rejected before creation"); }

        var session = factory.CreateSession(ui);
        StudioSnapshot? view = null;
        session.Updated += snapshot => view = snapshot;
        session.Start();
        Wait(fake.Ready.Task);
        Check(ui.Queue.Count == 1 && view == null && fake.Readers == 1, "one reader and one queued callback");
        ui.Flush();
        Check(view?.State == StudioState.Running && view.Signals.Length == 128 &&
            view.Signals[0].Sequence == 128 && view.Signals[^1].Sequence == 255 &&
            view.Signals[0].Links[0].From == "A" && view.Dropped == 128, "bounded immutable batch");
        var stop = session.StopAsync();
        Check(ReferenceEquals(stop, session.StopAsync()) && Wait(stop) && session.Cancellation.IsCancellationRequested
            && fake.Disposals == 1 && fake.ReaderEnded && session.State == StudioState.Stopped,
            "idempotent shutdown unblocks read by disposal");
        Wait(session.DisposeAsync().AsTask());
        Check(fake.Disposals == 1, "no repeat disposal");

        var starting = new Fake { HoldStart = true };
        var interrupted = new StudioFactory(_ => starting).CreateSession(ui);
        int callbacks = 0;
        interrupted.Updated += _ => callbacks++;
        interrupted.Start();
        Wait(starting.StartEntered.Task);
        Check(Stop(interrupted) && starting.Disposals == 1 && starting.Readers == 0, "cancel during start");
        ui.Flush();
        Check(callbacks == 0, "no stale dispatch");

        var broken = new Fake { FailStart = true };
        var failure = new StudioFactory(_ => broken).CreateSession(ui);
        failure.Start();
        Wait(broken.Disposed.Task);
        Check(failure.State == StudioState.Failed && broken.Disposals == 1 &&
            !JsonSerializer.Serialize(failure.Log).Contains("synthetic-marker"), "failed start redacted and disposed");
        Check(Stop(failure), "shutdown after failure");

        foreach (bool mismatch in new[] { false, true })
        {
            var ended = new Fake { EndStream = true, WrongSession = mismatch };
            var stream = new StudioFactory(_ => ended).CreateSession(ui);
            StudioSnapshot? last = null;
            stream.Updated += snapshot => last = snapshot;
            stream.Start();
            Wait(ended.Disposed.Task);
            ui.Flush();
            var expected = mismatch ? StudioState.Failed : StudioState.Disconnected;
            Check(last?.State == expected && last.Signals.IsEmpty && stream.Cancellation.IsCancellationRequested
                && Stop(stream), $"{expected} clears batch and cancels dependents");
        }

        foreach (var fault in new Exception[] { new EndOfStreamException(), new InvalidOperationException("teardown-marker") })
        {
            var reader = new Fake { ReaderExitFault = fault };
            var stopping = new StudioFactory(_ => reader).CreateSession(ui);
            stopping.Start();
            Wait(reader.Ready.Task);
            bool clean = Stop(stopping);
            Wait(stopping.DisposeAsync().AsTask());
            var expected = fault is EndOfStreamException ? StudioState.Stopped : StudioState.CleanupIncomplete;
            Check(clean == (expected == StudioState.Stopped) && stopping.State == expected &&
                stopping.Log[^1].Code == expected, $"reader teardown {fault.GetType().Name} reports {expected}");
            Check(reader.ReaderEnded && reader.Disposals == 1 &&
                !JsonSerializer.Serialize(stopping.Log).Contains("teardown-marker"),
                $"reader teardown {fault.GetType().Name} redacted and disposed once");
            ui.Flush();
        }

        var delayed = new Fake { HoldDispose = true };
        var stalled = new StudioFactory(_ => delayed).CreateSession(ui);
        stalled.Start();
        Wait(delayed.Ready.Task);
        var deadline = Stopwatch.StartNew();
        var pending = stalled.StopAsync();
        Check(!pending.IsCompleted, "shutdown yields to caller");
        try
        {
            Check(!Wait(pending) && stalled.State == StudioState.CleanupIncomplete,
                "stalled disposal reported at deadline");
            Console.WriteLine($"Stalled shutdown returned in {deadline.ElapsedMilliseconds} ms");
        }
        finally
        {
            delayed.Release.TrySetResult();
            Wait(delayed.Disposed.Task);
        }
        ui.Flush();
        Console.WriteLine($"{passed} passed, 0 failed, 0 skipped in {timer.ElapsedMilliseconds} ms");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        passed++;
        Console.WriteLine($"PASS {name}");
    }

    private static bool Stop(StudioSession session) => Wait(session.StopAsync());
    private static void Wait(Task task) => task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    private static T Wait<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

    private sealed class QueuedContext : SynchronizationContext
    {
        public ConcurrentQueue<Action> Queue { get; } = new();
        public override void Post(SendOrPostCallback d, object? state) => Queue.Enqueue(() => d(state));
        public void Flush() { while (Queue.TryDequeue(out var callback)) callback(); }
    }

    private sealed class Fake : IResearchBackend
    {
        public Guid Session { get; } = Guid.NewGuid();
        public ResearchMode Mode => ResearchMode.Synthetic;
        public bool HoldStart, FailStart, HoldDispose, ReaderEnded, EndStream, WrongSession;
        public Exception? ReaderExitFault;
        public int Readers, Disposals;
        public readonly TaskCompletionSource StartEntered = NewSignal(), Ready = NewSignal(),
            Disposed = NewSignal(), Release = NewSignal();

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task StartAsync(CancellationToken ct)
        {
            StartEntered.SetResult();
            if (FailStart) throw new IOException("synthetic-marker");
            if (HoldStart) await Task.Delay(Timeout.Infinite, ct);
        }

        public async IAsyncEnumerable<SignalFrame> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            Readers++;
            LinkSample[] links = [new("A", "B", null, null, null, null, 0)];
            for (int i = 0; i < 256; i++)
                yield return new(Session, i, i, links, null, "synthetic-marker", null);
            links[0] = links[0] with { From = "changed" };
            Ready.SetResult();
            if (WrongSession) yield return new(Guid.NewGuid(), 256, 256, links, null, "foreign", null);
            if (EndStream) yield break;
            try { await Disposed.Task; }
            finally
            {
                ReaderEnded = true;
                if (ReaderExitFault != null) throw ReaderExitFault;
            }
        }

        public Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken ct) =>
            throw new InvalidOperationException();

        public async ValueTask DisposeAsync()
        {
            Disposals++;
            if (HoldDispose) await Release.Task;
            Disposed.SetResult();
        }
    }
}
