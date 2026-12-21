using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Wizard")]

namespace Csi.Research.Studio;

/// <summary>One wizard, one backend. Composition owns the session and binds only in Live mode.</summary>
public interface ICalibrationAdapter
{
    Task<BackendReply> StartAsync(Guid round, CalibrationRequest request, CancellationToken lifetime);
    Task<(BackendReply Reply, CalibrationStatus? Status)> StatusAsync(Guid round, CancellationToken ct);
    bool TryCopyLatest(Guid round, Span<byte> destination, out PreviewStatus snapshot);
    Task<BackendReply> ApproveAsync(Guid round, CalibrationApproval approval, CancellationToken ct);
    Task<BackendReply> CancelAsync(Guid round);
}

public sealed class CalibrationAdapter : ICalibrationAdapter
{
    private readonly PipeBackend backend;
    private Guid? admitted;
    private CancellationToken lifetime;

    public CalibrationAdapter(PipeBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (backend.Mode != ResearchMode.Live) throw new ArgumentException(nameof(backend));
        this.backend = backend;
    }

    public async Task<BackendReply> StartAsync(Guid round, CalibrationRequest request, CancellationToken lifetime)
    {
        var reply = await backend.Calibration.StartAsync(round, request, lifetime);
        if (reply.Ok && !lifetime.IsCancellationRequested)
        {
            admitted = round;
            this.lifetime = lifetime;
        }
        return reply;
    }

    public Task<(BackendReply Reply, CalibrationStatus? Status)> StatusAsync(Guid round, CancellationToken ct) =>
        backend.Calibration.StatusAsync(round, ct);

    public bool TryCopyLatest(Guid round, Span<byte> destination, out PreviewStatus snapshot)
    {
        snapshot = new("off");
        return admitted == round && !lifetime.IsCancellationRequested &&
            backend.Calibration.TryCopyLatest(round, destination, out snapshot);
    }

    public Task<BackendReply> ApproveAsync(Guid round, CalibrationApproval approval, CancellationToken ct)
    {
        if (admitted == round) admitted = null;
        return backend.Calibration.ApproveAsync(round, approval, ct);
    }

    public Task<BackendReply> CancelAsync(Guid round)
    {
        if (admitted == round) admitted = null;
        return backend.Calibration.CancelAsync(round);
    }
}
