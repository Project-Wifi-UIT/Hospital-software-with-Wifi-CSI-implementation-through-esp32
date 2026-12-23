using System.Reflection;
using Csi.Research;
using Csi.Research.Studio;
using static FakeCalibration;

internal static partial class Program
{
    private static void ReboundReads()
    {
        var blocked = new TaskCompletionSource<(BackendReply, CalibrationStatus?)>();
        var a = new FakeCalibration { Pending = blocked.Task };
        var b = new FakeCalibration();
        using var page = Open(a);
        page.Setup();
        var first = page.StartAsync();
        page.Bind(b);
        page.Setup();
        page.StartAsync().Finish();
        page.Bind(a);
        a.Pending = null;
        page.Setup();
        page.StartAsync().Finish();
        int beforeDrain = a.Reads;
        blocked.SetException(new IOException());
        first.Finish();
        page.PollAsync().Finish();
        Check(beforeDrain == 1 && b.Reads == 1 && a.Reads == 2, $"A reads before drain {beforeDrain}, after {a.Reads}");
    }

    private static void NarrowHeading()
    {
        using var page = Open(new FakeCalibration());
        page.Size = new(196, 120);
        var title = page.Get<Label>("Instruction");
        foreach (var theme in Enum.GetValues<StudioTheme>())
        {
            page.ApplySettings(new(theme, StudioLanguage.English));
            Check(title.PreferredWidth <= title.Width,
                $"Calibration needs {title.PreferredWidth}, available {title.Width}");
        }
    }

    private static void ReplacementFrame()
    {
        using var session = new MemorySession();
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        session.StartAsync(a, new(Study, "train", false, true, true), default).Finish();
        var buffer = new byte[PreviewSession.FrameSize];
        Check(session.Adapter.TryCopyLatest(a, buffer, out _) && buffer[0] == 0x73, "admitted frame");
        var handle = session.Backend.Preview.CreateHandle();
        buffer.AsSpan().Fill(0x42);
        Check(!handle.TryCopyLatest(buffer, out var idle) && idle.State == "off" && buffer.All(x => x == 0x42),
            "unrelated preview handle");
        session.Retire(Ok);
        session.Install(b, 0x75);
        bool copied = session.Adapter.TryCopyLatest(a, buffer, out var snapshot);
        Check(!copied && snapshot.State == "off" && buffer.All(x => x == 0x42),
            $"replacement copied {copied}, byte {buffer[0]}, status {snapshot.State}");
        Check(session.Backend.Calibration.TryCopyLatest(b, buffer, out _) && buffer[0] == 0x75,
            "replacement frame belongs to B");
    }

    private static void RetiredCancellation()
    {
        using var session = new MemorySession(simulateTrial: true);
        using var source = new CancellationTokenSource();
        using var page = Open(session, ct: source.Token);
        page.Setup();
        page.StartAsync().Finish();
        // Hold the STA queue until token cancellation has already drained the round.
        Task.Run(source.Cancel).GetAwaiter().GetResult();
        var barrier = session.Backend.Calibration.CancelAsync(session.Id);
        session.Reply("calibrationCancel", Ok);
        Check(barrier.Wait(2000) && barrier.Result.Ok, "token cancellation confirmed");
        Application.DoEvents();
        var first = page.DeactivateAsync();
        var second = page.DeactivateAsync();
        page.ActivateAsync(default).Finish();
        bool enabled = page.Get<TextBox>("Study").Enabled;
        Check(first.IsCompletedSuccessfully && second.IsCompletedSuccessfully && enabled,
            $"after confirmed cancellation: {first.Status}, {second.Status}, study enabled {enabled}");
        Check(session.CancelAsync(Guid.NewGuid()).Result.Code == "already_done", "no success for an unknown round");
    }

    private static void RetiredApproval()
    {
        using var session = new MemorySession(simulateTrial: true);
        using var page = Open(session);
        page.Setup();
        page.StartAsync().Finish();
        session.Review = true;
        page.PollAsync().Finish();
        foreach (string key in new[] { "Standing", "Sitting", "Walking", "Evaluate", "Train" })
            page.Box(key).Checked = true;

        var pump = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.HoldPump(pump.Task);
        Task approval, deactivation;
        Task<BackendReply> cancellation;
        try
        {
            approval = page.ApproveAsync();
            session.Reply("calibrationApprove", Ok);
            Check(SpinWait.SpinUntil(() => session.Stopping, 2000), "approval reached preview drain");
            Check(session.CancelAsync(Guid.NewGuid()).Result.Code == "already_done", "foreign round during drain");
            cancellation = session.CancelAsync(session.Id);
            deactivation = page.DeactivateAsync();
            Check(!approval.IsCompleted && !cancellation.IsCompleted && !deactivation.IsCompleted,
                "publication, cancellation and deactivation all await preview drain");
        }
        finally { pump.TrySetResult(); }

        approval.Finish();
        cancellation.Finish();
        Task.WhenAny(deactivation).Finish();
        var after = session.CancelAsync(session.Id).Result;
        Check(session.Publication!.Result.Ok, "approval succeeded");
        Check(!after.Ok && after.Code == "already_done", "publication is not cancellation after drain");
        Check(!cancellation.Result.Ok && cancellation.Result.Code == "already_done",
            $"publication during drain returned {cancellation.Result.Code} to cancel, deactivation {deactivation.Status}");
        Check(deactivation.Exception?.InnerException is InvalidOperationException,
            "deactivation must not confirm cancellation of a published round");
        page.ActivateAsync(default).Finish();
        Check(page.Read("Detail").Contains("Do not resubmit") && !page.Get<TextBox>("Study").Enabled,
            "late publication blocks replay");
    }

    private static void WithdrawalDuringCleanup()
    {
        foreach (var outcome in new[] { Ok, new BackendReply(false, "unavailable", null),
            new BackendReply(false, "already_done", null) })
        {
            using var session = new MemorySession(simulateTrial: true);
            using var page = Open(session);
            page.Setup();
            page.StartAsync().Finish();
            page.PollAsync().Finish();
            var preview = page.Get<PreviewBox>("Preview");
            Check(preview.HasImage && page.Read("Metrics").Contains("100.0%"), "live trial before withdrawal");
            session.Withdraw = true;
            var poll = page.PollAsync();
            session.Reply("calibrationStatus", new(false, "withdrawn", null));
            Check(SpinWait.SpinUntil(() => session.Backend.Preview.Status.State == "off", 1000),
                "withdrawal reached core");
            // Pump the STA with calibrationCancel unanswered, well below the stale-read timeout.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (preview.HasImage && clock.ElapsedMilliseconds < 500) Application.DoEvents();
            var pixels = (byte[])typeof(CalibrationPage).GetField("pixels",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            bool cleared = !preview.HasImage && pixels.All(b => b == 0) && page.Read("Metrics") == "" &&
                page.Read("Stage") == "" && page.Get<ProgressBar>("Difference").Value == 0 &&
                page.Get<ProgressBar>("Progress").Value == 0 && !page.Read("Detail").Contains("ready") &&
                page.Get<TextBox>("Study").Text == "" && !page.Box("Camera").Checked;
            string evidence = $"image {preview.HasImage}, byte {pixels[0]}, detail {page.Read("Detail")}";
            var drain = page.DeactivateAsync();
            Check(!drain.IsCompleted, "deactivation still joins withdrawn round");
            session.Reply("calibrationCancel", outcome);
            poll.Finish();
            Task.WhenAny(drain).Finish();
            Check(cleared, $"withdrawn content remained while cleanup pending: {evidence}");
            Check(outcome.Ok ? drain.IsCompletedSuccessfully : drain.Exception?.InnerException is InvalidOperationException,
                $"withdrawn cleanup {outcome.Code} propagated");
        }
    }

    private static void CreationBySplit()
    {
        var fake = new FakeCalibration();
        using var page = Open(fake);
        var split = page.Get<ComboBox>("Split");
        var creation = page.Get<ComboBox>("Create");
        foreach (var language in Enum.GetValues<StudioLanguage>())
        {
            page.Setup(create: true);
            page.ApplySettings(new(StudioTheme.Light, language));
            Check(creation.Items.Count == 2 && creation.SelectedIndex == 1 && page.Button("Start").Enabled,
                "explicit Training creation survives localization");
            for (int index = 1; index < 4; index++)
            {
                split.SelectedIndex = index;
                Check(creation.Items.Count == 1 && creation.SelectedIndex == -1 && !page.Button("Start").Enabled,
                    $"{split.Text} must offer only existing studies with no implied permission");
                page.Setup(index);
                page.ApplySettings(new(StudioTheme.Dark, language));
                Check(creation.Items.Count == 1 && creation.SelectedIndex == 0 && page.Button("Start").Enabled,
                    $"existing study available for {split.Text}");
                page.StartAsync().Finish();
                Check(!fake.Starts.Last().Request.Create, "existing study request");
                page.Escape();
                page.Setup(create: true);
            }
        }
    }

    private static void RetiredFailure()
    {
        using var session = new MemorySession();
        using var page = Open(session);
        page.Setup();
        page.StartAsync().Finish();
        var stop = session.CancelAsync(session.Id).GetAwaiter().GetResult();
        bool enabled = page.Get<TextBox>("Study").Enabled;
        var drain = page.DeactivateAsync();
        Check(stop.Code == "unavailable" && !enabled && drain.Exception?.InnerException is InvalidOperationException,
            $"retired cancel {stop.Code}, study enabled {enabled}, deactivation {drain.Status}");
        Check(session.CancelAsync(Guid.NewGuid()).Result.Code == "already_done", "failure isolated to its round");
    }

    private static void RetiredUncertainty()
    {
        using var session = new MemorySession();
        var round = Guid.NewGuid();
        session.Install(round, 0x73);
        session.Retire(new(false, "indeterminate", null));
        var result = session.CancelAsync(round).Result;
        Check(result.Code == "indeterminate", $"indeterminate became {result.Code}");
    }

    // Inject an admitted round without a transport, child, camera or frame pump.
    // Operate disconnected by default, or answer the real command queue in memory.
    private sealed class MemorySession : ICalibrationAdapter, IDisposable
    {
        internal readonly PipeBackend Backend = new(new("", "", ""), ResearchMode.Live);
        internal readonly CalibrationAdapter Adapter;
        internal Guid Id;
        private readonly bool simulateTrial;
        internal bool Withdraw, Review;
        internal Task<BackendReply>? Publication;

        internal void HoldPump(Task pump) => Set(Field(Backend.Preview, "current"), "Pump", pump);

        internal bool Stopping
        {
            get
            {
                lock (Field(Backend, "gate"))
                    return Field(Field(Backend.Preview, "current"), "Stop") != null;
            }
        }

        internal MemorySession(bool simulateTrial = false)
        {
            this.simulateTrial = simulateTrial;
            Adapter = new(Backend);
            if (simulateTrial) Set(Backend, "ready", true);
        }
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        private static object Field(object target, string name) =>
            target.GetType().GetField(name, Hidden)!.GetValue(target)!;
        private static void Set(object target, string name, object value) =>
            target.GetType().GetField(name, Hidden)!.SetValue(target, value);

        internal void Reply(string command, BackendReply reply)
        {
            lock (Field(Backend, "gate"))
            {
                var calls = (System.Collections.IDictionary)Field(Backend, "pending");
                var call = calls.Values.Cast<object>().Single(c => (string)Field(c, "Name") == command);
                typeof(PipeBackend).GetMethod("Remove", Hidden)!.Invoke(Backend, [call]);
                if (command == "calibrationCancel") Set(Backend, "ready", false);
                ((TaskCompletionSource<BackendReply>)Field(call, "Result")).SetResult(reply);
            }
        }

        internal void Retire(BackendReply outcome)
        {
            lock (typeof(PreviewSession).GetField("gate", Hidden)!.GetValue(Backend.Preview)!)
                typeof(PreviewSession).GetMethod("Disconnect", Hidden)!.Invoke(Backend.Preview,
                    [null, Task.FromResult(outcome)]);
            Check(Backend.Preview.Status.State != "running", "retired preview");
        }

        internal void Install(Guid id, byte color)
        {
            var type = typeof(PreviewSession).GetNestedType("Run", BindingFlags.NonPublic)!;
            var run = Activator.CreateInstance(type, Hidden | BindingFlags.Public, null, [null], null)!;
            Set(run, "Round", id);
            var pixels = new byte[PreviewSession.FrameSize];
            pixels.AsSpan().Fill(color);
            Set(run, "Latest", pixels);
            Set(Backend.Preview, "current", run);
            Set(Backend.Preview, "status", new PreviewStatus("running", Sequence: 1));
        }

        public Task<BackendReply> StartAsync(Guid round, CalibrationRequest request, CancellationToken lifetime)
        {
            Id = round;
            Install(round, 0x73);
            Set(Adapter, "admitted", round);
            Set(Adapter, "lifetime", lifetime);
            if (simulateTrial) lifetime.Register(() => Backend.Calibration.CancelAsync(round));
            return Task.FromResult(Ok);
        }
        public Task<(BackendReply Reply, CalibrationStatus? Status)> StatusAsync(Guid round, CancellationToken ct)
        {
            if (Review)
            {
                typeof(PreviewSession).GetMethod("EnterReview", Hidden)!.Invoke(Backend.Preview, [round]);
                return Task.FromResult<(BackendReply, CalibrationStatus?)>((Ok,
                    new(round, "review", null, 0, 6, false, false, null, null, 7, 8, 9, true)));
            }
            if (!simulateTrial || Withdraw) return Adapter.StatusAsync(round, ct);
            return Task.FromResult<(BackendReply, CalibrationStatus?)>((Ok,
                new(round, "trial", "walking", 1000, 6, true, true, 0.5, 1, 0, 0, 0, true)));
        }
        public Task<BackendReply> CancelAsync(Guid round) => Adapter.CancelAsync(round);
        public bool TryCopyLatest(Guid round, Span<byte> destination, out PreviewStatus snapshot) =>
            Adapter.TryCopyLatest(round, destination, out snapshot);
        public Task<BackendReply> ApproveAsync(Guid round, CalibrationApproval approval, CancellationToken ct) =>
            Publication = Adapter.ApproveAsync(round, approval, ct);
        public void Dispose()
        {
            if (simulateTrial) Set(Backend, "ready", false);
            Backend.DisposeAsync().AsTask().Finish();
        }
    }
}
