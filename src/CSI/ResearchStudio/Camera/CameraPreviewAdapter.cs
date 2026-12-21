using System.Runtime.Versioning;

namespace Csi.Research.Studio;

/// <summary>One camera the adapter supports. The label is shown verbatim; the
/// studio never invents camera names beyond the adapter's list.</summary>
public readonly record struct CameraChoice(string Id, string Label);

/// <summary>
/// Injected camera preview contract over <see cref="PreviewSession"/>. The page
/// never touches a live session directly; composition supplies the adapter.
/// Members mirror exactly what the preview protocol supports: status
/// measurements, the latest RGB24 frame, an explicit-consent start and a stop.
/// The adapter is not owned by the page and is never disposed by it; the owning
/// composition ties its lifetime to the research session.
/// </summary>
public interface ICameraPreviewAdapter
{
    /// <summary>Latest preview status snapshot. Measurements come only from here.</summary>
    PreviewStatus Status { get; }

    /// <summary>Cameras the underlying session can select. Empty when no camera
    /// is supported. Exactly one entry means fixed selection with no UI list.</summary>
    IReadOnlyList<CameraChoice> Cameras { get; }

    /// <summary>Latest calibration feedback for the shared camera, or null when
    /// the composition has no calibration source. Never polled by the page; the
    /// composition keeps the value current for the camera it serves.</summary>
    CalibrationStatus? Calibration { get; }

    /// <summary>Copy the latest frame into the caller's reusable RGB24 buffer
    /// (640 x 360 x 3). False when no live frame is available; nothing is copied
    /// and the caller must clear its display on false and on deactivation.</summary>
    bool TryCopyLatest(Span<byte> destination, out PreviewStatus snapshot);

    /// <summary>Start a live preview. The consent flag must be an explicit user
    /// decision for this exact start; the camera id must come from
    /// <see cref="Cameras"/>. The token covers the entire run.</summary>
    Task<BackendReply> StartAsync(string camera, bool consent, CancellationToken ct);

    /// <summary>Stop barrier. Issued on emergency stop, consent withdrawal, page
    /// exit and failure. A stop requested after the run already ended succeeds
    /// without touching any other activity.</summary>
    Task<BackendReply> StopAsync();
}

/// <summary>
/// Default adapter over one <see cref="PreviewSession"/>. The preview protocol
/// admits exactly one camera id, "hp", so selection is fixed. Calibration
/// feedback is unavailable through the preview session alone; composition can
/// provide a joining adapter when calibration status exists.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PreviewSessionCameraAdapter : ICameraPreviewAdapter
{
    private readonly PreviewSession.PreviewHandle session;

    public PreviewSessionCameraAdapter(PreviewSession session) =>
        this.session = session?.CreateHandle() ?? throw new ArgumentNullException(nameof(session));

    // The wire protocol sends a fixed camera id; no other selection exists.
    public IReadOnlyList<CameraChoice> Cameras { get; } = [new("hp", "hp")];

    public PreviewStatus Status => session.Status;

    public CalibrationStatus? Calibration => null;

    public bool TryCopyLatest(Span<byte> destination, out PreviewStatus snapshot) =>
        session.TryCopyLatest(destination, out snapshot);

    public Task<BackendReply> StartAsync(string camera, bool consent, CancellationToken ct) =>
        camera == "hp"
            ? session.StartAsync(consent, ct)
            : Task.FromResult(new BackendReply(false, "invalid_request", null));

    public Task<BackendReply> StopAsync() => session.StopAsync();
}
