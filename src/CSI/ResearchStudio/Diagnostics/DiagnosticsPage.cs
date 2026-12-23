namespace Csi.Research.Studio;

/// <summary>UI-thread page. Bind a fresh source on session replacement. The host
/// applies settings and mode requests and forwards accepted settings to ApplySettings.
/// The export callback chooses the destination and writes only the supplied UTF-8 JSON,
/// returning false on dismissal. It must honor cancellation before committing.</summary>
public sealed partial class DiagnosticsPage : UserControl, IStudioPage
{
    public const string PageId = "diagnostics";
    public string Id => PageId;
    public Control View => this;

    private readonly Action<StudioSettings>? requestSettings;
    private readonly Action<ResearchMode>? requestMode;
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, Task<bool>>? export;
    private readonly Func<ResearchMode, bool>? available;
    private StudioSettings settings = new();
    private DiagnosticsSource? source;
    private HealthReport? report;
    private CancellationToken activation;
    private CancellationTokenRegistration deactivated, stopped;
    private PendingOperation? operation;
    private bool active;
    private string notice = "idle";

    public DiagnosticsPage(DiagnosticsSource? source = null, StudioSettings? settings = null,
        Action<StudioSettings>? requestSettings = null, Action<ResearchMode>? requestMode = null,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task<bool>>? export = null,
        Func<ResearchMode, bool>? available = null)
    {
        this.requestSettings = requestSettings;
        this.requestMode = requestMode;
        this.export = export;
        this.available = available;
        InitializeView();
        ApplySettings(settings ?? new());
        Bind(source);
    }

    public void ApplySettings(StudioSettings value)
    {
        if (!Enum.IsDefined(value.Language) || !Enum.IsDefined(value.Theme))
            throw new ArgumentOutOfRangeException(nameof(value));
        settings = value;
        StudioStyler.Apply(this, StudioPalette.For(value.Theme));
        Render();
    }

    public void Bind(DiagnosticsSource? value)
    {
        stopped.Unregister();
        source = value != null && Enum.IsDefined(value.Mode) ? value : null;
        Reset();
        if (active && source != null) stopped = Watch(source.Stopped);
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        Deactivate();
        ct.ThrowIfCancellationRequested();
        activation = ct;
        active = true;
        deactivated = Watch(ct);
        if (active && source != null) stopped = Watch(source.Stopped);
        Render();
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        Deactivate();
        return Task.CompletedTask;
    }

    private void Deactivate()
    {
        active = false;
        deactivated.Unregister();
        stopped.Unregister();
        Reset();
    }

    private CancellationTokenRegistration Watch(CancellationToken token)
    {
        if (!token.CanBeCanceled) return default;
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        int thread = Environment.CurrentManagedThreadId;
        void Check()
        {
            if (!active || IsDisposed || Disposing) return;
            if (activation.IsCancellationRequested) Deactivate();
            else if (source?.Stopped.IsCancellationRequested == true) Reset();
        }
        return token.Register(() =>
        {
            if (Environment.CurrentManagedThreadId == thread) Check();
            else
            {
                try { ui.Post(_ => Check(), null); }
                catch (InvalidOperationException) { /* UI thread has exited. */ }
            }
        });
    }

    private void Reset()
    {
        var previous = operation;
        operation = null;
        report = null;
        notice = "idle";
        previous?.Cancel();
        if (!Disposing && !IsDisposed) Render();
    }

    // A linked token would run injected callbacks inside the host's Cancel().
    // Signal immediately on either thread, but drain callbacks separately.
    private sealed class PendingOperation : IDisposable
    {
        private CancellationTokenSource? owner;
        public CancellationToken Token { get; }

        public PendingOperation()
        {
            owner = new();
            Token = owner.Token;
        }

        public void Cancel()
        {
            if (Interlocked.Exchange(ref owner, null) is { } source)
                _ = DrainAsync(source);
        }

        private static async Task DrainAsync(CancellationTokenSource source)
        {
            try { await source.CancelAsync().ConfigureAwait(false); }
            catch (AggregateException) { /* Never surface callback failures. */ }
            finally { source.Dispose(); }
        }

        public void Dispose() => Interlocked.Exchange(ref owner, null)?.Dispose();
    }

    private bool Active => active && !activation.IsCancellationRequested && !IsDisposed && !Disposing;
    private bool Connected => Active && source is { Stopped.IsCancellationRequested: false };

    private async Task RunAsync(bool saving)
    {
        if (!Connected || operation != null || source is not { } current ||
            (saving && (report == null || export == null))) return;

        using var pending = operation = new PendingOperation();
        var ct = pending.Token;
        using var cancelActivation = activation.Register(pending.Cancel);
        using var cancelStop = current.Stopped.Register(pending.Cancel);
        bool Current() => operation == pending && Connected && !ct.IsCancellationRequested;
        if (!saving) report = null;
        notice = saving ? "saving" : "loading";
        Render();
        try
        {
            if (!Current()) return;
            if (saving)
            {
                bool saved = await export!(report!.Export(), ct).WaitAsync(ct);
                if (Current()) notice = saved ? "saved" : "cancelled";
            }
            else
            {
                var reply = await current.Health(ct).WaitAsync(ct);
                if (!Current()) return;
                var parsed = HealthReport.Parse(current, reply);
                if (Current()) report = parsed;
            }
        }
        catch (Exception error)
        {
            if (!Current()) return;
            if (saving) notice = error is OperationCanceledException ? "cancelled" : "exportFailed";
            else report = HealthReport.Failure(current.Mode, error switch
            {
                BackendException backend => backend.Code,
                OperationCanceledException => "cancelled",
                TimeoutException => "timeout",
                InvalidOperationException or FormatException => "protocol_error",
                _ => "unavailable"
            });
        }
        finally
        {
            if (operation == pending)
            {
                operation = null;
                if (!Connected) Reset();
                else
                {
                    if (!saving) notice = "snapshot";
                    Render();
                }
            }
        }
    }

    private bool CanRequest(ResearchMode mode)
    {
        try { return Active && requestMode != null && (available?.Invoke(mode) ?? true); }
        catch (Exception) { return false; }
    }

    private void Request(Action callback)
    {
        if (!Active) return;
        try { callback(); }
        catch (Exception)
        {
            if (!Active) return;
            notice = "requestFailed";
            Render();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Deactivate();
            source = null;
        }
        base.Dispose(disposing);
    }
}
