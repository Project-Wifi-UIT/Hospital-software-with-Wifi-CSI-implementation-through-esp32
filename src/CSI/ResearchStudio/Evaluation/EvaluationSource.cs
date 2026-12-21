namespace Csi.Research.Studio;

/// <summary>Snapshot from the selected datasetDetails page. Cancel Revoked on selection,
/// authorization, expiry or session change, including disconnect. Rebind on the UI thread.</summary>
public sealed record EvaluationAccess(ResearchMode Mode, Guid Session, DatasetInfo Details,
    string Split, CancellationToken Revoked)
{
    internal static bool Digest(string? value) =>
        value is { Length: 64 } && !value.AsSpan().ContainsAnyExcept("0123456789abcdef");

    internal DatasetSplit? Selected => Details.Sessions.Count(s => s.Split == Split) == 1
        ? Details.Sessions.First(s => s.Split == Split) : null;

    public bool Available => Mode == ResearchMode.Offline && Session != Guid.Empty &&
        Revoked.CanBeCanceled && !Revoked.IsCancellationRequested &&
        Details is { State: "verified", DaysLeft: >= 1 and <= 90, Selection: { } selection, Total: >= 2 and <= 4 } &&
        Digest(selection.Id) && Digest(selection.Version) &&
        (Split == "validation" || Split == "test" && Details.Total >= 3 || Split == "check-v2" && Details.Total == 4) &&
        Selected is { Windows: >= 18 and <= 4096 } row &&
        row.Permission == (Split == "check-v2" ? "evaluate" : "train");

    internal bool Allows(string model) => Available && (model == "v2" || model == "v1" && Split != "check-v2");
}

/// <summary>Access is a local snapshot. Return only validated immutable ModelSession responses.</summary>
public interface IEvaluationSource
{
    EvaluationAccess Access { get; }
    Task<ModelEvaluation> EvaluateAsync(EvaluationAccess expected, string model, bool consent, CancellationToken ct);
}

public sealed class OfflineEvaluationSource(PipeBackend backend, DatasetInfo details, string split,
    CancellationToken revoked) : IEvaluationSource
{
    public EvaluationAccess Access { get; } = new(backend.Mode, backend.Session, details, split, revoked);
    internal Func<Task>? PendingCheck { get; init; }

    internal Task VerifyResultsAsync(ModelEvaluation? activity, ModelEvaluation? motion, CancellationToken ct) =>
        AnalysisVisit.CheckAsync(Access.Details, Access.Split,
            token => backend.Datasets.RevalidateAsync(Access.Details.Selection, Access.Split, activity, motion, token), ct);

    public async Task<ModelEvaluation> EvaluateAsync(EvaluationAccess expected, string model, bool consent,
        CancellationToken ct)
    {
        if (!consent || expected != Access || !Access.Allows(model)) throw new BackendException("denied");
        using var lease = CancellationTokenSource.CreateLinkedTokenSource(ct, Access.Revoked);
        // The bridge has one ordinary worker. Finish an already-issued poll
        // before starting a score, including its denial or timeout.
        if (PendingCheck != null) await PendingCheck().WaitAsync(lease.Token);
        lease.Token.ThrowIfCancellationRequested();
        var result = await backend.Models.EvaluateAsync(Access.Details.Selection, model, Access.Split,
            consent, lease.Token).ConfigureAwait(false);
        lease.Token.ThrowIfCancellationRequested();
        return result;
    }
}
