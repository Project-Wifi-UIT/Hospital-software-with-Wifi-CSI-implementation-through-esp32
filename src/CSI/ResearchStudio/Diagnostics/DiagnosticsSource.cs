using System.Text.Json;

namespace Csi.Research.Studio;

/// <summary>One borrowed session. Stopped must cover disconnect, stop and replacement.
/// Optional getters read only current, already authorized UI snapshots. Packets is the
/// sum for the latest signal, never a rate. No stream or preview ownership transfers.</summary>
public sealed record DiagnosticsSource(ResearchMode Mode, CancellationToken Stopped,
    Func<CancellationToken, Task<BackendReply>> Health,
    Func<PreviewStatus?>? Preview = null, Func<long?>? Packets = null)
{
    public static DiagnosticsSource FromBackend(IResearchBackend backend, CancellationToken stopped) =>
        new(backend.Mode, stopped, ct => backend.SendAsync("health", null, ct));
}

// Construct only from the v1 health allowlist. Never retain a reply, JSON tree,
// exception, camera frame, log entry or link. Storage and device errors have no
// v1 source. In particular, dropped queue entries are not network or device errors.
internal sealed class HealthReport
{
    public string Code { get; }
    public ResearchMode Mode { get; }
    public string? Collector { get; }
    public string? Camera { get; }
    public long? Dropped { get; }
    public string? Compute { get; }
    public long? Packets { get; }

    private HealthReport(ResearchMode mode, string code, string? collector = null,
        string? camera = null, long? dropped = null, string? compute = null, long? packets = null)
    {
        Mode = mode;
        Code = code;
        Collector = collector;
        Camera = camera;
        Dropped = dropped;
        Compute = compute;
        Packets = packets;
    }

    public static HealthReport Failure(ResearchMode mode, string? code) => new(mode, code switch
    {
        "invalid_request" or "unsupported" or "busy" or "denied" or "study_busy" or
        "expired" or "withdrawn" or "unavailable" or "cancelled" or "already_done" or
        "timeout" or "protocol_error" or "internal_error" => code,
        _ => "protocol_error"
    });

    public static HealthReport Parse(DiagnosticsSource source, BackendReply reply)
    {
        var mode = source.Mode;
        var invalid = Failure(mode, "protocol_error");
        if (!reply.Ok) return reply.Data is null ? Failure(mode, reply.Code) : invalid;
        if (reply.Code != "ok" || reply.Data is not { ValueKind: JsonValueKind.Object } data ||
            data.GetPropertyCount() != 4 ||
            !data.TryGetProperty("mode", out var actual) || actual.ValueKind != JsonValueKind.String ||
            !actual.ValueEquals(ModeCode(mode)) ||
            !data.TryGetProperty("collector", out var collector) || collector.ValueKind != JsonValueKind.String ||
            collector.GetString() is not ("idle" or "active" or "unavailable") ||
            !data.TryGetProperty("camera", out var camera) || camera.ValueKind != JsonValueKind.String ||
            camera.GetString() is not ("off" or "running" or "unavailable") ||
            !data.TryGetProperty("dropped", out var count) || count.ValueKind != JsonValueKind.Number ||
            !count.TryGetInt64(out long dropped) || dropped < 0) return invalid;

        string? compute = null;
        long? packets = null;
        try
        {
            if (camera.ValueEquals("running") && source.Preview?.Invoke() is
                { State: "running", Backend: "cpu" or "cuda" } preview)
                compute = preview.Backend;
        }
        catch (Exception) { /* Independent optional snapshot unavailable. */ }
        try { if (source.Packets?.Invoke() is >= 0 and long n) packets = n; }
        catch (Exception) { /* No current network snapshot. */ }
        return new(mode, "ok", collector.GetString(), camera.GetString(), dropped, compute, packets);
    }

    private static string ModeCode(ResearchMode mode) => mode switch
    {
        ResearchMode.Synthetic => "synthetic",
        ResearchMode.Offline => "offline",
        ResearchMode.Live => "live",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    // Deliberately closed projection. Adding UI fields cannot expand the export.
    public byte[] Export() => JsonSerializer.SerializeToUtf8Bytes(new
    {
        v = 1, mode = ModeCode(Mode), code = Code, collector = Collector,
        camera = Camera, dropped = Dropped, compute = Compute, packets = Packets
    });
}
