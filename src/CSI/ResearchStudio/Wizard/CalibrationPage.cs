namespace Csi.Research.Studio;

public sealed partial class CalibrationPage : UserControl, IStudioPage
{
    public const string PageId = "calibration";
    public string Id => PageId;
    public Control View => this;

    private sealed class Round(ICalibrationAdapter owner, bool sound, CancellationToken activation)
    {
        internal readonly Guid Id = Guid.NewGuid();
        internal readonly ICalibrationAdapter Owner = owner;
        internal readonly bool Sound = sound;
        internal readonly CancellationTokenSource Lifetime = CancellationTokenSource.CreateLinkedTokenSource(activation);
        internal CalibrationStatus? Status;
        internal bool Admitted, Reading, Writing;
        internal long Deadline, NextRead;
        internal long Sequence = -1;
    }

    private readonly Action cue;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 32 };
    private readonly byte[] pixels = new byte[PreviewSession.FrameSize];
    private ICalibrationAdapter? adapter;
    private Round? current;
    private readonly HashSet<ICalibrationAdapter> polling = new(ReferenceEqualityComparer.Instance);
    private CancellationToken activation;
    private CancellationTokenRegistration registration;
    private int generation;
    private bool active, disposed, uncertain, resetting;
    private enum StopOutcome { Confirmed, Failed, Indeterminate }
    private Task<StopOutcome> stopping = Task.FromResult(StopOutcome.Confirmed);
    private bool Stopped => stopping.IsCompletedSuccessfully && stopping.Result == StopOutcome.Confirmed;
    private string notice = "idle";

    public CalibrationPage(ICalibrationAdapter? adapter = null, StudioSettings? settings = null, Action? playCue = null)
    {
        this.adapter = adapter;
        cue = playCue ?? (() => System.Media.SystemSounds.Asterisk.Play());
        BuildView();
        ApplySettings(settings ?? new());
        timer.Tick += (_, _) => _ = PollAsync();
    }

    public void Bind(ICalibrationAdapter? value)
    {
        adapter = value;
        Reset("idle");
        LeaveFullScreen();
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ct.ThrowIfCancellationRequested();
        registration.Unregister();
        activation = ct;
        active = true;
        int id = ++generation;
        Reset("idle");
        LeaveFullScreen();
        var context = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        int thread = Environment.CurrentManagedThreadId;
        registration = ct.Register(() =>
        {
            if (Environment.CurrentManagedThreadId == thread) Revoke();
            else context.Post(_ => Revoke(), null);

            void Revoke()
            {
                if (disposed || id != generation) return;
                active = false;
                Reset("cancelled");
                LeaveFullScreen();
            }
        });
        return Task.CompletedTask;
    }

    public async Task DeactivateAsync()
    {
        if (!disposed)
        {
            registration.Unregister();
            generation++;
            active = false;
            Reset("idle");
            LeaveFullScreen();
        }
        if (await stopping.ConfigureAwait(false) != StopOutcome.Confirmed)
            throw new InvalidOperationException("Calibration stop was not confirmed.");
    }

    private bool EnabledForRound => !disposed && active && !activation.IsCancellationRequested &&
        adapter != null && !uncertain && Stopped;

    private bool CanCreate => split.SelectedIndex >= 0 && splits[split.SelectedIndex] == "train";
    private bool CanStart => EnabledForRound && current == null && split.SelectedIndex >= 0 &&
        (creation.SelectedIndex == 0 || creation.SelectedIndex == 1 && CanCreate) &&
        record.Checked && camera.Checked && ValidStudy(study.Text);

    // Only lexical checks here. The bridge owns path confinement, identity and the study lock.
    private static bool ValidStudy(string path)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/'))
            return false;
        var parts = path[3..].Split('\\', '/');
        return parts.Length >= 2 && parts[^2].Equals("recordings", StringComparison.OrdinalIgnoreCase) &&
            parts.All(p => p.Length > 0 && !p.EndsWith('.') && !p.EndsWith(' ') &&
                p.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private bool Current(Round run) => current == run && EnabledForRound && !run.Lifetime.IsCancellationRequested;

    internal async Task StartAsync()
    {
        if (!CanStart) return;
        var request = new CalibrationRequest(study.Text, splits[split.SelectedIndex],
            creation.SelectedIndex == 1, record.Checked, camera.Checked);
        var run = current = new Round(adapter!, sound.Checked, activation);
        Render(true);
        BackendReply reply;
        try { reply = await run.Owner.StartAsync(run.Id, request, run.Lifetime.Token); }
        catch (Exception)
        {
            if (Current(run)) Reset("unavailable");
            return;
        }
        if (!Current(run)) return;
        if (!reply.Ok)
        {
            Reset(reply.Code, alreadyEnded: true);
            return;
        }
        run.Admitted = true;
        run.Deadline = Environment.TickCount64 + 1500;
        timer.Start();
        await PollAsync();
    }

    internal async Task PollAsync()
    {
        if (current is not { Admitted: true, Writing: false } run || !Current(run)) return;
        long now = Environment.TickCount64;
        // An uncooperative read may outlive the cancellation barrier. Do not
        // overlap it with the next round on the same adapter.
        if (polling.Contains(run.Owner))
        {
            if (now >= run.Deadline) Reset("timeout");
            return;
        }
        if (now < run.NextRead) return;
        polling.Add(run.Owner);
        run.Reading = true;
        if (run.Status?.Phase == "review") UpdateActions();
        run.Deadline = now + 1500;
        try
        {
            // Recheck acquisition after copying so review never displays a pending frame.
            var prior = run.Status;
            PreviewStatus frame = new("off");
            bool copied = prior is { CameraReady: true, Phase: not ("review" or "finishing") } &&
                run.Owner.TryCopyLatest(run.Id, pixels, out frame) && frame.State == "running";
            if (!Current(run)) return;
            if (!copied) ClearPreview();
            var (reply, status) = await run.Owner.StatusAsync(run.Id, run.Lifetime.Token);
            if (!Current(run)) return;
            if (Environment.TickCount64 >= run.Deadline) { Reset("timeout"); return; }
            // An admitted round always needs its own confirmed cleanup, even
            // when the status read already started the stop.
            if (!reply.Ok) { Reset(reply.Code); return; }
            if (status == null || status.Round != run.Id || status.Phase == "approved" ||
                prior?.Phase == "review" && status != prior)
            {
                Reset("protocol_error");
                return;
            }

            bool review = status.Phase == "review";
            if (review || status.Phase == "finishing" || !status.CameraReady) ClearPreview();
            else if (copied && frame.Sequence != run.Sequence)
            {
                preview.SetFrame(pixels, PreviewSession.Width, PreviewSession.Height);
                run.Sequence = frame.Sequence;
            }
            if (copied) Array.Clear(pixels);
            run.Status = status;
            if (review) run.NextRead = Environment.TickCount64 + 1000;
            if (status != prior) Render(review);
            if (run.Sound && status.Phase == "countdown" &&
                (prior?.Phase != "countdown" || prior.Step != status.Step) && Current(run))
            {
                try { cue(); }
                catch (Exception) { /* Visual countdown remains authoritative. */ }
            }
        }
        catch (Exception)
        {
            if (Current(run)) Reset("unavailable");
        }
        finally
        {
            polling.Remove(run.Owner);
            run.Reading = false;
            if (Current(run)) UpdateActions();
        }
    }

    private bool CanApprove => EnabledForRound && current is
        { Status.Phase: "review", Reading: false, Writing: false } run &&
        standing.Checked && sitting.Checked && walking.Checked && evaluate.Checked &&
        (!run.Status.TrainRequired || train.Checked);

    internal async Task ApproveAsync()
    {
        if (!CanApprove) return;
        var run = current!;
        var decision = new CalibrationApproval(standing.Checked, sitting.Checked, walking.Checked,
            run.Status!.TrainRequired && train.Checked, evaluate.Checked);
        run.Writing = true;
        timer.Stop();
        Render(true);
        BackendReply reply;
        try { reply = await run.Owner.ApproveAsync(run.Id, decision, run.Lifetime.Token); }
        catch (Exception) { reply = new(false, "indeterminate", null); }
        if (!Current(run)) return;
        run.Writing = false;
        if (reply.Ok)
        {
            current = null; // CalibrationSession completed the approval barrier.
            run.Lifetime.Dispose();
            Reset("approved");
        }
        else
        {
            if (reply.Code is not ("denied" or "withdrawn" or "expired" or "busy" or "study_busy" or "invalid_request"))
                uncertain = true;
            Reset(reply.Code);
        }
    }

    private void ClearPreview()
    {
        Array.Clear(pixels);
        if (preview.HasImage) preview.ClearImage();
        if (current != null) current.Sequence = -1;
    }

    private void Reset(string reason, bool alreadyEnded = false)
    {
        timer.Stop();
        var run = current;
        current = null;
        uncertain |= run?.Writing == true || reason == "indeterminate";
        notice = reason;
        ClearPreview();
        if (run != null)
        {
            stopping = StopAsync(run, alreadyEnded);
            _ = ObserveStopAsync(stopping);
        }
        resetting = true;
        study.Clear();
        study.ClearUndo();
        split.SelectedIndex = -1;
        SetCreationOptions();
        foreach (var box in choices) box.Checked = false;
        resetting = false;
        if (!disposed) Render(true);
    }

    private static async Task<StopOutcome> StopAsync(Round run, bool alreadyEnded)
    {
        // Capture the round-specific barrier before token cancellation can drain it.
        Task<BackendReply>? barrier = null;
        try { barrier = run.Owner.CancelAsync(run.Id); }
        catch (Exception) { /* Still revoke the lifetime. */ }
        bool revoked = false;
        try { await run.Lifetime.CancelAsync().ConfigureAwait(false); revoked = true; }
        catch (Exception) { /* Fail closed and still observe the barrier. */ }
        finally { run.Lifetime.Dispose(); }
        if (barrier == null) return StopOutcome.Failed;
        try
        {
            var reply = await barrier.ConfigureAwait(false);
            if (reply.Code == "indeterminate") return StopOutcome.Indeterminate;
            return revoked && (reply.Ok || alreadyEnded && reply.Code == "already_done")
                ? StopOutcome.Confirmed : StopOutcome.Failed;
        }
        catch (Exception) { return StopOutcome.Failed; }
    }

    private async Task ObserveStopAsync(Task<StopOutcome> barrier)
    {
        if (await barrier == StopOutcome.Indeterminate) uncertain = true;
        if (!disposed && stopping == barrier && current == null) Render(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            registration.Unregister();
            Reset("idle");
            LeaveFullScreen();
            timer.Dispose();
            headingFont.Dispose();
            compactHeadingFont.Dispose();
            bodyFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
