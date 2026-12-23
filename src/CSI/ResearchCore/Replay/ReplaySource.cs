using System.Collections.Immutable;

namespace Csi.Research.Replay;

/// <summary>One reviewed split per dataset version. Session is the owning Offline backend.
/// Revoked must be cancelled on any change of scope, permission, expiry or disconnect.</summary>
public sealed record ReplayAccess(ResearchMode Mode, Guid Session, DatasetSelection Selection,
    string Split, CancellationToken Revoked)
{
    internal static bool Digest(string? text) =>
        text is { Length: 64 } && !text.AsSpan().ContainsAnyExcept("0123456789abcdef");

    public bool Available => Mode == ResearchMode.Offline && Session != Guid.Empty &&
        Selection != null && Digest(Selection.Id) && Digest(Selection.Version) &&
        Split is "train" or "validation" or "test" or "check-v2" &&
        Revoked.CanBeCanceled && !Revoked.IsCancellationRequested;
}

/// <summary>
/// Inject a source for the user's current selection. Access is a cheap local snapshot.
/// The owner must verify the completed session, consent, hashes and version under the
/// study lock before reading and again before returning. Monitor authorization through
/// cancellation of lifetime, even while paused. Release owned resources on cancellation.
/// Do not start capture, score, or add another backend reader. Supply only existing
/// verified evaluation histories. Return stable snapshots with opaque link aliases.
/// </summary>
public interface IReplaySource
{
    ReplayAccess Access { get; }
    Task<ReplaySnapshot> OpenAsync(ReplayAccess expected, bool consent, CancellationToken lifetime);
}

// Each row is a reviewed one-second window. Times are relative to the first start.
// A missing window in the journal is a time jump, never an inserted placeholder.
public sealed record ReplayWindow(SignalFrame Signal, bool Measured, string? Actual);
public sealed record ReplaySnapshot(ReplayAccess Access, DatasetInfo Details,
    IReadOnlyList<ReplayWindow> Windows, IReadOnlyList<ModelEvaluation> Histories);

public sealed record ReplayPoint(long Sequence, int Second, ImmutableArray<LinkSample> Links,
    double? Threshold, bool Measured, string? Actual);

public sealed record ReplayTrack(string Model, string Version, string Task,
    ImmutableArray<ModelPrediction> History, int Eligible, int Abstained);
