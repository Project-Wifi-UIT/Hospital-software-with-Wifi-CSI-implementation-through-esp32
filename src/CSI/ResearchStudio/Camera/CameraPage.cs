using System.Globalization;

namespace Csi.Research.Studio;

/// <summary>
/// Camera monitoring page. Renders the live RGB24 preview through an injected
/// <see cref="ICameraPreviewAdapter"/> and reports only measurements the preview
/// contract supports: measured frame rate, scoring rate, GPU/CPU backend,
/// sequence, elapsed time and dropped frames. Nothing starts automatically;
/// every start needs an explicit consent decision and a fresh one is required
/// for the next start. The accessible emergency stop (button or Escape) and
/// consent withdrawal stop the run and clear the single RGB24 buffer and the
/// rendered image; stops and failures that complete late are always observed
/// and applied only while still current. No frame is ever stored: one reusable
/// buffer and one rendered image exist at most.
/// </summary>
public sealed partial class CameraPage : UserControl, IStudioPage
{
    public const string PageId = "camera";

    private readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };
    // One reusable RGB24 copy target (640 x 360 x 3). Cleared on every stop path.
    private readonly byte[] frame = new byte[PreviewSession.FrameSize];

    private ICameraPreviewAdapter? adapter;
    private StudioSettings settings = new();
    private CancellationToken activation;
    private CancellationTokenRegistration revoked;
    private CancellationTokenSource? run;
    private string status = "idle";
    private Task<bool> stopping = Task.FromResult(true);
    private int activationId;
    private long displayedSequence = -1, nextTelemetry;
    private bool active, pending, disposed, suppressConsent, visualsCleared = true;

    public string Id => PageId;
    public Control View => this;

    public CameraPage(ICameraPreviewAdapter? adapter = null, StudioSettings? settings = null)
    {
        InitializeLayout();
        timer.Tick += (_, _) => PollFrame(false);
        start.Click += (_, _) => _ = StartPreviewAsync();
        emergency.Click += (_, _) => _ = EmergencyStopAsync();
        consent.CheckedChanged += (_, _) => OnConsentChanged();
        guide.CheckedChanged += (_, _) =>
        {
            previewBox.ShowGuide = guide.Checked;
            previewBox.Invalidate();
        };
        cameraCombo.SelectedIndexChanged += (_, _) =>
        {
            consent.Checked = false;
            RefreshCameraSelection();
        };
        ApplySettings(settings ?? new());
        Bind(adapter);
    }

    /// <summary>Replace the adapter. Any active preview is stopped and cleared.</summary>
    public void Bind(ICameraPreviewAdapter? value)
    {
        Clear("idle");
        adapter = value;
        RefreshCameraChoices();
        RefreshState();
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(disposed, this);
        revoked.Unregister();
        int id = ++activationId;
        active = true;
        activation = ct;
        Clear("idle");
        revoked = ct.Register(() =>
        {
            if (!IsHandleCreated) return;
            try
            {
                if (InvokeRequired) BeginInvoke(InvalidateLease);
                else InvalidateLease();
            }
            catch (InvalidOperationException) { /* Handle destroyed. */ }

            void InvalidateLease()
            {
                if (active && id == activationId && ct.IsCancellationRequested) DeactivateCore();
            }
        });
        RefreshState();
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        revoked.Unregister();
        DeactivateCore();
        return ConfirmStoppedAsync(stopping);
    }

    private void DeactivateCore()
    {
        active = false;
        timer.Stop();
        // The stop barrier is observed asynchronously; a late result is applied
        // only while it is still current, so deactivation never blocks on it.
        Clear("idle");
    }

    // ---- Start / stop ------------------------------------------------------

    private bool CanStart =>
        active && !pending && run == null && !disposed && StopConfirmed &&
        adapter is { } current && current.Cameras.Count > 0 && SelectedCameraId is not null &&
        consent.Checked && !activation.IsCancellationRequested;

    private async Task StartPreviewAsync()
    {
        if (!CanStart) return;
        var current = adapter!;
        string camera = SelectedCameraId!;
        var lease = CancellationTokenSource.CreateLinkedTokenSource(activation);
        var ct = lease.Token; // A token copy stays readable after the source is released.
        run = lease;
        pending = true;
        // Keep consent checked so withdrawal can stop a pending or active run.
        status = "starting";
        RefreshState();
        BackendReply reply;
        try
        {
            reply = await current.StartAsync(camera, consent: true, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            reply = new BackendReply(false, "cancelled", null);
        }
        catch (Exception)
        {
            // Without a reply, admission may already have succeeded.
            if (run == lease && !disposed) Clear("unavailable");
            return;
        }
        if (run != lease || disposed) return;
        pending = false;
        if (ct.IsCancellationRequested)
        {
            Clear("cancelled");
            return;
        }
        if (!reply.Ok)
        {
            // A failed first frame may resolve before its stop barrier. Join the
            // scoped barrier unless the request was rejected before admission.
            if (reply.Code is "busy" or "invalid_request")
            {
                run = null;
                _ = ReleaseAsync(lease);
            }
            Clear(reply.Code == "unavailable" && current.Status.State == "stalled"
                ? "stalled" : FailureKey(reply.Code));
            return;
        }
        status = "running";
        timer.Start();
        RefreshState();
        Poll();
    }

    private Task EmergencyStopAsync()
    {
        if (!disposed && active && run != null) Clear("stopped");
        return stopping;
    }

    private bool TryHandleEscape()
    {
        if (disposed || !active || !emergency.Enabled) return false;
        _ = EmergencyStopAsync();
        return true;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && TryHandleEscape()) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OnConsentChanged()
    {
        if (suppressConsent)
        {
            UpdateCommands();
            return;
        }
        if (!consent.Checked && run != null)
        {
            // Consent is withdrawn for a live run: stop immediately.
            _ = EmergencyStopAsync();
            return;
        }
        UpdateCommands();
    }

    private void SetConsent(bool value)
    {
        suppressConsent = true;
        try { consent.Checked = value; }
        finally { suppressConsent = false; }
        UpdateCommands();
    }

    /// <summary>Reset the page to a stopped state and release the camera.</summary>
    private void Clear(string reason)
    {
        timer.Stop();
        pending = false;
        var lease = run;
        run = null;
        ClearVisuals();
        status = reason;
        if (lease != null)
        {
            var owner = adapter!;
            stopping = StopOwnedAsync(owner, lease);
            _ = ShowStopOutcomeAsync(stopping);
        }
        SetConsent(false);
        RefreshState();
    }

    private void ClearVisuals()
    {
        Array.Clear(frame);
        previewBox.ClearImage();
        visualsCleared = true;
        displayedSequence = -1;
        nextTelemetry = 0;
        ResetMeasurements();
        ApplyCalibration(null);
    }

    private bool StopConfirmed => stopping.IsCompletedSuccessfully && stopping.Result;

    private static async Task ConfirmStoppedAsync(Task<bool> barrier)
    {
        if (!await barrier.ConfigureAwait(false))
            throw new InvalidOperationException("Camera stop was not confirmed.");
    }

    private static async Task<bool> StopOwnedAsync(ICameraPreviewAdapter owner, CancellationTokenSource lease)
    {
        var cancellation = ReleaseAsync(lease);
        bool ok;
        try { ok = (await owner.StopAsync().ConfigureAwait(false)).Ok; }
        catch (Exception) { ok = false; }
        return await cancellation.ConfigureAwait(false) && ok;
    }

    private async Task ShowStopOutcomeAsync(Task<bool> barrier)
    {
        await barrier.ConfigureAwait(true);
        if (!disposed && barrier == stopping) RefreshState();
    }

    private static async Task<bool> ReleaseAsync(CancellationTokenSource lease)
    {
        try { await lease.CancelAsync().ConfigureAwait(false); return true; }
        catch (Exception) { return false; }
        finally { lease.Dispose(); }
    }

    private static string FailureKey(string code) => code switch
    {
        "denied" => "denied",
        "busy" => "busy",
        "unavailable" => "unavailable",
        "cancelled" => "cancelled",
        _ => "failed",
    };

    // ---- Polling -----------------------------------------------------------

    internal void Poll() => PollFrame(true);

    private void PollFrame(bool force)
    {
        if (!active || run == null || pending || adapter is not { } current) return;
        if (activation.IsCancellationRequested)
        {
            DeactivateCore();
            return;
        }
        try
        {
            // Sample the latest frame without replaying a backlog or copying duplicates.
            long now = Environment.TickCount64;
            if (!force && !visualsCleared && now < nextTelemetry &&
                current.Status is { State: "running" } latest && latest.Sequence == displayedSequence)
                return;
            bool copied = current.TryCopyLatest(frame, out var snapshot);
            if (activation.IsCancellationRequested || run == null)
            {
                Clear("cancelled");
                return;
            }
            if (snapshot.State is not ("running" or "starting"))
            {
                Clear(snapshot.State switch
                {
                    "stalled" => "stalled",
                    "denied" => "denied",
                    "off" => "stopped",
                    _ => "unavailable",
                });
                return;
            }
            if (copied && snapshot.State == "running")
            {
                if (visualsCleared || displayedSequence != snapshot.Sequence)
                {
                    previewBox.SetFrame(frame, PreviewSession.Width, PreviewSession.Height);
                    displayedSequence = snapshot.Sequence;
                    visualsCleared = false;
                }
            }
            else if (!visualsCleared) ClearVisuals();
            if (!force && now < nextTelemetry) return;
            nextTelemetry = now + 100;
            body.SuspendLayout();
            try
            {
                ApplyMeasurements(snapshot);
                ApplyCalibration(current.Calibration);
            }
            finally { body.ResumeLayout(true); }
        }
        catch (Exception) { Clear("failed"); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            active = false;
            timer.Stop();
            timer.Dispose();
            revoked.Unregister();
            var lease = run;
            run = null;
            ClearVisuals();
            if (lease != null) stopping = StopOwnedAsync(adapter!, lease);
        }
        base.Dispose(disposing);
    }
}
