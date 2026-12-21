using Csi.Research;
using Csi.Research.Studio;

internal sealed class FakeCalibration : ICalibrationAdapter
{
    internal static readonly BackendReply Ok = new(true, "ok", null);
    internal readonly List<(Guid Id, CalibrationRequest Request, CancellationToken Token)> Starts = [];
    internal readonly List<Guid> Stops = [];
    internal readonly List<CalibrationApproval> Writes = [];
    internal Task<BackendReply> Admission = Task.FromResult(Ok);
    internal Task<BackendReply> Barrier = Task.FromResult(Ok);
    internal Task<BackendReply> Publication = Task.FromResult(Ok);
    internal Task<(BackendReply, CalibrationStatus?)>? Pending;
    internal CalibrationStatus Status = new(Guid.Empty, "readiness", null, 0, 0, false, false,
        null, null, 0, 0, 0, false);
    internal bool Frames;
    internal int Reads, Copies;
    internal Guid Id => Starts[^1].Id;

    public Task<BackendReply> StartAsync(Guid round, CalibrationRequest request, CancellationToken lifetime)
    {
        Starts.Add((round, request, lifetime));
        Status = Status with { Round = round, TrainRequired = request.Split != "check-v2" };
        return Admission;
    }

    public Task<(BackendReply Reply, CalibrationStatus? Status)> StatusAsync(Guid round, CancellationToken ct)
    {
        if (round != Id || ct.IsCancellationRequested) throw new InvalidOperationException();
        Reads++;
        return Pending ?? Task.FromResult<(BackendReply, CalibrationStatus?)>((Ok, Status));
    }

    public Task<BackendReply> CancelAsync(Guid round)
    {
        Stops.Add(round);
        return Barrier;
    }

    public Task<BackendReply> ApproveAsync(Guid round, CalibrationApproval approval, CancellationToken ct)
    {
        if (round != Id || ct.IsCancellationRequested) throw new InvalidOperationException();
        Writes.Add(approval);
        return Publication;
    }

    public bool TryCopyLatest(Guid round, Span<byte> destination, out PreviewStatus snapshot)
    {
        if (round != Id || Starts[^1].Token.IsCancellationRequested) throw new InvalidOperationException();
        snapshot = new(Frames ? "running" : "off", Sequence: ++Copies);
        if (Frames) destination.Fill(0x73);
        return Frames;
    }
}
