using System.Runtime.Versioning;
using System.Text.Json;

namespace Csi.Research;

public sealed record CalibrationRequest(string Study, string Split, bool Create, bool Record, bool Camera);
public sealed record CalibrationApproval(bool StandingAlone, bool SittingAlone, bool WalkingAlone,
    bool Train, bool Evaluate);

/// <summary>Exact calibrationStatus data in camelCase. Phases starting, readiness,
/// countdown, reference, trial, finishing, review, approved. Step 0 is setup,
/// 1–3 are references, 4–6 scored blocks. Play one cue on entry to each countdown.
/// Cue is empty, standing, sitting, walking or null. Difference is the minimum
/// grayscale reference distance, quality is latest valid bidirectional window
/// (1 valid, 0 missing), both null before available. Counts are matching camera
/// candidates out of 12 per action, visible only after acquisition. Always require
/// evaluation permission. Require training permission only when TrainRequired.</summary>
public sealed record CalibrationStatus(Guid Round, string Phase, string? Cue, int RemainingMs, int Step,
    bool CameraReady, bool RadioReady, double? Difference, double? Quality,
    int Standing, int Sitting, int Walking, bool TrainRequired)
{
    internal static CalibrationStatus Parse(JsonElement data)
    {
        Wire.Require(data.GetPropertyCount() == 13);
        var result = new CalibrationStatus(data.GetProperty("round").GetGuid(),
            data.GetProperty("phase").GetString()!, data.GetProperty("cue").GetString(),
            data.GetProperty("remainingMs").GetInt32(), data.GetProperty("step").GetInt32(),
            data.GetProperty("cameraReady").GetBoolean(), data.GetProperty("radioReady").GetBoolean(),
            Unit("difference"), Unit("quality"), Count("standing"), Count("sitting"), Count("walking"),
            data.GetProperty("trainRequired").GetBoolean());
        Wire.Require(result.Phase is "starting" or "readiness" or "countdown" or "reference" or "trial"
            or "finishing" or "review" or "approved" && result.Step is >= 0 and <= 6 &&
            result.Cue is null or "empty" or "standing" or "sitting" or "walking" &&
            result.RemainingMs is >= 0 and <= 15000);
        if (result.Phase is "review" or "approved")
            Wire.Require(!result.CameraReady && !result.RadioReady && result.Cue == null && result.Step == 6);
        else Wire.Require(result.Standing + result.Sitting + result.Walking == 0);
        return result;

        double? Unit(string key)
        {
            var value = data.GetProperty(key);
            if (value.ValueKind == JsonValueKind.Null) return null;
            double number = value.GetDouble();
            Wire.Require(number is >= 0 and <= 1);
            return number;
        }

        int Count(string key)
        {
            int number = data.GetProperty(key).GetInt32();
            Wire.Require(number is >= 0 and <= 12);
            return number;
        }
    }
}

/// <summary>Use TryCopyLatest with the admitted round during acquisition. Start returns admission,
/// then poll StatusAsync one at a time. The start token covers the entire round.
/// Await CancelAsync before retrying with a fresh round and fresh permissions.
/// A retry repeats all references and trials in a new collector session.</summary>
[SupportedOSPlatform("windows")]
public sealed class CalibrationSession
{
    private readonly PipeBackend owner;
    internal CalibrationSession(PipeBackend owner) => this.owner = owner;

    public Task<BackendReply> StartAsync(Guid round, CalibrationRequest request, CancellationToken lifetime) =>
        owner.Preview.BeginAsync(request.Record && request.Camera, round, request, lifetime);

    /// <summary>Check ownership and copy under the same preview gate.</summary>
    public bool TryCopyLatest(Guid round, Span<byte> destination, out PreviewStatus snapshot) =>
        owner.Preview.TryCopyRound(round, destination, out snapshot);

    /// <summary>Join the round's shutdown, including one already started by a terminal status.
    /// Indeterminate means approval may have been published. Never retry automatically.</summary>
    public Task<BackendReply> CancelAsync(Guid round) => owner.Preview.EndRound(round);

    /// <summary>Terminal errors revoke preview immediately. Clear the display on receipt,
    /// then await CancelAsync for the separate cleanup result before leaving or retrying.</summary>
    public async Task<(BackendReply Reply, CalibrationStatus? Status)> StatusAsync(Guid round, CancellationToken ct)
    {
        var reply = await owner.SendCoreAsync("calibrationStatus",
            JsonSerializer.SerializeToElement(new { round }), ct).ConfigureAwait(false);
        if (!reply.Ok && reply.Code != "busy")
        {
            // EndRound clears under the preview gate and retains the barrier for
            // subsequent waiters. Never delay withdrawal behind the remote stop.
            _ = CancelAsync(round);
            return (reply, null);
        }
        var status = reply.Ok ? CalibrationStatus.Parse(reply.Data!.Value) : null;
        if (status?.Phase is "review" or "approved") owner.Preview.EnterReview(round);
        return (reply, status);
    }

    /// <summary>A sent approval whose reply is lost returns indeterminate, including
    /// on caller cancellation. Inspect the study before any new decision.</summary>
    public async Task<BackendReply> ApproveAsync(Guid round, CalibrationApproval approval, CancellationToken ct)
    {
        var data = JsonSerializer.SerializeToElement(new { round, standingAlone = approval.StandingAlone,
            sittingAlone = approval.SittingAlone, walkingAlone = approval.WalkingAlone,
            train = approval.Train, evaluate = approval.Evaluate });
        var reply = await owner.SendCoreAsync("calibrationApprove", data, ct).ConfigureAwait(false);
        if (reply.Ok) await owner.Preview.EndRound(round, approved: true).ConfigureAwait(false);
        return reply;
    }
}
