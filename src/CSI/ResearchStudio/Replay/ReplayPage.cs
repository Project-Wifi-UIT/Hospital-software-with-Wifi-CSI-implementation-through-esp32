using System.Diagnostics;
using Csi.Research.Replay;

namespace Csi.Research.Studio;

/// <summary>UI-thread only. Bind the selected scope and forward StudioWindow.SettingsChanged.</summary>
public sealed partial class ReplayPage : UserControl, IStudioPage
{
    public string Id => "replay";
    public Control View => this;

    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private readonly Stopwatch clock = new();
    private int anchor;
    private int plotted;
    private long ordinal;
    private IReplaySource? source;
    private ReplayAccess? access;
    private ReplayTimeline? timeline;
    private CancellationToken activation;
    private CancellationTokenSource? lifetime;
    private bool active, pending, updatingPosition;
    internal bool OwnsLease => lifetime != null;
    private CancellationTokenRegistration revoked;
    private string status = "idle";

    public ReplayPage(IReplaySource? source = null, StudioSettings? settings = null)
    {
        InitializeLayout();
        timer.Tick += (_, _) => Tick();
        open.Click += async (_, _) => await OpenAsync();
        close.Click += (_, _) => Clear("closed");
        consent.CheckedChanged += (_, _) =>
        {
            if (!consent.Checked && lifetime != null) Clear("closed");
            else UpdateCommands();
        };
        play.Click += (_, _) => TogglePlayback();
        rewind.Click += (_, _) => Seek(0);
        previous.Click += (_, _) => Step(-1);
        next.Click += (_, _) => Step(1);
        scrub.ValueChanged += (_, _) =>
        {
            if (!updatingPosition && timeline != null) Seek(scrub.Value);
        };
        ApplySettings(settings ?? new());
        Bind(source);
    }

    public void Bind(IReplaySource? value)
    {
        Clear("idle");
        source = value;
        try { access = value?.Access; }
        catch (Exception)
        {
            source = null;
            access = null;
            status = "failed";
        }
        RefreshState();
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Clear("idle");
        activation = ct;
        active = true;
        timer.Start();
        RefreshState();
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        active = false;
        timer.Stop();
        Clear("idle");
        return Task.CompletedTask;
    }

    private bool Current()
    {
        if (!active || activation.IsCancellationRequested || access is not { Available: true }) return false;
        try { return source?.Access == access; }
        catch (Exception) { return false; }
    }

    private bool CheckAccess()
    {
        if (Current() && lifetime?.IsCancellationRequested != true) return true;
        if (access != null)
        {
            access = null;
            source = null;
            Clear("revoked");
        }
        return false;
    }

    private async Task OpenAsync()
    {
        if (pending || lifetime != null || !consent.Checked || !CheckAccess()) return;
        var selected = access!;
        var owner = source!;
        var lease = CancellationTokenSource.CreateLinkedTokenSource(activation, selected.Revoked);
        var ct = lease.Token;
        lifetime = lease;
        revoked = ct.Register(() =>
        {
            if (!IsHandleCreated) return; // The UI timer also checks detached views.
            try
            {
                if (InvokeRequired) BeginInvoke(InvalidateLease);
                else InvalidateLease();
            }
            catch (InvalidOperationException) { /* Handle destroyed. */ }

            void InvalidateLease()
            {
                if (lifetime == lease) CheckAccess();
            }
        });
        if (lifetime != lease || !CheckAccess()) return;
        pending = true;
        status = "loading";
        RefreshState();
        try
        {
            var snapshot = await owner.OpenAsync(selected, consent: true, ct);
            ct.ThrowIfCancellationRequested();
            var data = await Task.Run(() => ReplayTimeline.Validate(selected, snapshot, ct), ct);
            if (lifetime != lease || !CheckAccess()) return;
            timeline = data;
            scrub.Maximum = data.LastSecond;
            status = "ready";
            ShowSecond(0);
        }
        catch (Exception error)
        {
            if (lifetime != lease) return;
            var reason = error switch
            {
                OperationCanceledException => ct.IsCancellationRequested ? "revoked" : "cancelled",
                BackendException { Code: "expired" or "denied" or "withdrawn" } => "revoked",
                BackendException { Code: "study_busy" or "busy" } => "busy",
                BackendException => "failed",
                InvalidDataException or InvalidOperationException => "invalid",
                _ => "failed"
            };
            if (reason == "revoked")
            {
                access = null;
                source = null;
            }
            Clear(reason);
        }
        finally
        {
            pending = false;
            if (!IsDisposed && !Disposing) RefreshState();
        }
    }

    private void Clear(string reason)
    {
        var old = lifetime;
        lifetime = null;
        revoked.Unregister();
        timeline = null;
        clock.Reset();
        anchor = 0;
        plotted = 0;
        status = reason;
        consent.Checked = false;
        scrub.Value = scrub.Maximum = 0;
        chart.ResetSeries();
        RefreshState();
        if (old != null) _ = ReleaseAsync(old);
    }

    private static async Task ReleaseAsync(CancellationTokenSource old)
    {
        try { await old.CancelAsync().ConfigureAwait(false); }
        catch (AggregateException) { /* The view is already invalidated. */ }
        finally { old.Dispose(); }
    }

    private void Tick()
    {
        if (!CheckAccess() || !clock.IsRunning || timeline == null) return;
        long second = anchor + clock.ElapsedMilliseconds / 1000;
        if (second >= timeline.LastSecond)
        {
            clock.Reset();
            status = "ended";
            ShowSecond(timeline.LastSecond);
        }
        else if (second != scrub.Value) ShowSecond((int)second);
    }

    private void TogglePlayback()
    {
        if (!CheckAccess() || timeline == null) return;
        if (clock.IsRunning)
        {
            clock.Stop();
            status = "paused";
        }
        else
        {
            if (scrub.Value == timeline.LastSecond) Seek(0);
            clock.Start();
            status = "playing";
        }
        RefreshState();
    }

    private void Step(int direction)
    {
        if (!CheckAccess() || timeline == null) return;
        int i = timeline.Find(scrub.Value);
        int target = i >= 0 ? i + direction : ~i + (direction < 0 ? -1 : 0);
        if ((uint)target < timeline.Points.Length) Seek(timeline.Points[target].Second);
    }

    private void Seek(int second)
    {
        if (!CheckAccess() || timeline == null) return;
        clock.Reset();
        anchor = second;
        status = "paused";
        ShowSecond(second);
    }

    private void ShowSecond(int second)
    {
        var data = timeline!;
        updatingPosition = true;
        try { scrub.Value = second; }
        finally { updatingPosition = false; }
        int index = data.Find(second);
        if (index < 0 || plotted > index + 1)
        {
            chart.ResetSeries();
            plotted = 0;
        }
        if (index >= plotted)
        {
            // Use plot ordinals with breaks for either skipped sequences or time jumps.
            // No points are inserted. A backward seek rebuilds only the visible past.
            var batch = System.Collections.Immutable.ImmutableArray.CreateBuilder<StudioSignal>(index + 1 - plotted);
            for (; plotted <= index; ++plotted)
            {
                var point = data.Points[plotted];
                if (plotted == 0) ordinal = 0;
                else
                {
                    var prior = data.Points[plotted - 1];
                    ordinal += point.Second - prior.Second == 1 && point.Sequence - prior.Sequence == 1 ? 1 : 2;
                }
                batch.Add(new(access!.Session, ordinal, point.Second * 1_000_000L,
                    point.Links, point.Threshold, "unavailable", null));
            }
            chart.Append(new(StudioState.Running, batch.MoveToImmutable(), 0));
        }
        RefreshState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            active = false;
            timer.Dispose();
            source = null;
            access = null;
            Clear("idle");
        }
        base.Dispose(disposing);
    }
}
