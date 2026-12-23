namespace Csi.Research.Studio;

/// <summary>UI thread only. Bind the verified split and forward StudioWindow.SettingsChanged.
/// Each model button consumes a fresh confirmation. Only retain results within this exact scope.</summary>
public sealed partial class EvaluationPage : UserControl, IStudioPage
{
    public string Id => "evaluation";
    public Control View => this;

    private IEvaluationSource? source;
    private EvaluationAccess? access;
    private CancellationToken activation;
    private CancellationTokenRegistration revoked, stopped;
    private CancellationTokenSource? request;
    private ModelEvaluation? v1, v2;
    internal Task<DatasetInfo> RevalidateAsync(DatasetSession datasets, DatasetInfo listed,
        string split, CancellationToken ct) =>
        Current() ? datasets.RevalidateAsync(listed.Selection, split, v1, v2, ct)
            : throw new BackendException("denied");
    internal bool Scoring => request != null;
    private bool active;
    private string status = "idle";

    public EvaluationPage(IEvaluationSource? source = null, StudioSettings? settings = null)
    {
        InitializeView();
        ApplySettings(settings ?? new());
        Bind(source);
    }

    public void Bind(IEvaluationSource? value)
    {
        revoked.Unregister();
        access = null;
        source = null;
        Clear("idle");
        if (value == null) return;
        try
        {
            var snapshot = value.Access;
            if (!snapshot.Available) { Clear("revoked"); return; }
            source = value;
            access = snapshot;
            revoked = Watch(snapshot.Revoked);
        }
        catch (Exception) { Forget("revoked"); return; }
        RefreshView();
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        stopped.Unregister();
        activation = ct;
        active = true;
        stopped = Watch(ct);
        Clear("idle");
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        active = false;
        stopped.Unregister();
        Clear("idle");
        return Task.CompletedTask;
    }

    private CancellationTokenRegistration Watch(CancellationToken token) => token.Register(() =>
    {
        void Check()
        {
            if (IsDisposed || Disposing) return;
            if (access?.Revoked.IsCancellationRequested == true) Forget("revoked");
            else if (active && activation.IsCancellationRequested) _ = DeactivateAsync();
        }

        // A detached view has no rendered data. Recheck before activation and handle recreation.
        if (!IsHandleCreated) return;
        try
        {
            if (InvokeRequired) BeginInvoke(Check);
            else Check();
        }
        catch (InvalidOperationException) { /* Handle destroyed during dispatch. */ }
    });

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (active) RefreshView();
    }

    private bool Current()
    {
        try { return active && !activation.IsCancellationRequested &&
            access is { Available: true } && source?.Access == access; }
        catch (Exception) { return false; }
    }

    private void Forget(string reason)
    {
        revoked.Unregister();
        source = null;
        access = null;
        Clear(reason);
    }

    private void Clear(string reason)
    {
        var old = request;
        // A cancelled or failed score may outlive the previous display grant.
        if (old != null && source is OfflineEvaluationSource)
        {
            revoked.Unregister();
            source = null;
            access = null;
        }
        request = null;
        v1 = v2 = null;
        status = reason;
        consent.Checked = false;
        if (old != null) _ = CancelAsync(old);
        RefreshView();
    }

    private static async Task CancelAsync(CancellationTokenSource old)
    {
        try { await old.CancelAsync().ConfigureAwait(false); }
        catch (AggregateException) { /* The request has already been invalidated. */ }
        finally { old.Dispose(); }
    }

    private async Task RunAsync(string model)
    {
        if (request != null || !consent.Checked) return;
        if (!Current() || !access!.Allows(model)) { Forget("revoked"); return; }
        var scope = access;
        var owner = source!;
        var run = CancellationTokenSource.CreateLinkedTokenSource(activation, scope.Revoked);
        request = run;
        consent.Checked = false;
        status = "loading";
        // Keep the comparison candidate private until the owner validates
        // the exact digests together. Settings changes may redraw at any time.
        var activity = model == "v1" ? null : v1;
        var motion = model == "v2" ? null : v2;
        v1 = v2 = null;
        RefreshView();
        try
        {
            if (run != request) return;
            run.Token.ThrowIfCancellationRequested();
            var result = await owner.EvaluateAsync(scope, model, consent: true, run.Token);
            if (request != run) return;
            if (!Current() || run.IsCancellationRequested) { Forget("revoked"); return; }
            ValidateScope(result, scope, model);
            if (model == "v1") activity = result;
            else motion = result;
            if (owner is OfflineEvaluationSource offline)
            {
                await offline.VerifyResultsAsync(activity, motion, run.Token);
                if (request != run) return;
                if (!Current() || run.IsCancellationRequested) { Forget("revoked"); return; }
            }
            v1 = activity;
            v2 = motion;
            request = null;
            run.Dispose();
            status = "ready";
            RefreshView(result.Evaluations[0]);
        }
        catch (Exception error)
        {
            if (request != run) return;
            if (!Current() || error is BackendException { Code: "denied" or "withdrawn" or "expired" })
                Forget("revoked");
            else if (error is BackendException { Code: "busy" or "study_busy" }) Clear("busy");
            else if (error is OperationCanceledException) Clear("cancelled");
            else Forget(error is InvalidDataException or BackendException { Code: "protocol_error" }
                ? "invalid" : "failed");
        }
    }

    // ModelWire already validates the matrix and full history. Check binding at the adapter boundary.
    private static void ValidateScope(ModelEvaluation result, EvaluationAccess scope, string model)
    {
        bool second = model == "v2";
        if (result.Selection != scope.Details.Selection || result.Split != scope.Split || result.Model != model ||
            result.Windows != scope.Selected!.Windows || !EvaluationAccess.Digest(result.ModelHash) ||
            result.ModelVersion != (second ? "s3-spread-2.0" : "knn-34-v1") ||
            result.PostureEnabled.HasValue != second ||
            result.Evaluations.Count != (result.PostureEnabled == true ? 2 : 1))
            throw new InvalidDataException();
        for (int i = 0; i < result.Evaluations.Count; i++)
        {
            var row = result.Evaluations[i];
            string task = !second ? "activity" : i == 0 ? "motion" : "posture";
            string[] labels = task switch
            {
                "activity" => ["standing", "sitting", "walking"],
                "motion" => ["stationary", "moving"],
                _ => ["standing", "sitting"]
            };
            if (row.DatasetVersion != result.Selection.Version || row.Model != model || row.Split != result.Split ||
                row.Task != task || !row.Labels.SequenceEqual(labels) || row.History.Count != result.Windows ||
                row.Matrix.Count != labels.Length || row.Matrix.Any(r => r.Count != labels.Length) ||
                row.Abstained.Count != labels.Length)
                throw new InvalidDataException();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            active = false;
            stopped.Unregister();
            Forget("idle");
        }
        base.Dispose(disposing);
    }
}
