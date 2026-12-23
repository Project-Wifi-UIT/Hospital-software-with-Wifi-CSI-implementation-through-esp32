namespace Csi.Research;
public enum ResearchMode { Synthetic, Offline, Live }
public sealed record BridgeOptions(string PythonExe, string Script, string ResearchRoot)
{
    public bool WarmCamera { get; init; }
}
public sealed record LinkSample(string From, string To, double? Amplitude, double? PhaseRad, double? RssiDbm, double? Spread, int Packets);
public sealed record SignalFrame(Guid Session, long Sequence, long ElapsedUs, LinkSample[] Links, double? Threshold, string State, string? Model);
public sealed record BackendReply(bool Ok, string Code, System.Text.Json.JsonElement? Data);
public interface IResearchBackend : IAsyncDisposable
{
    Guid Session { get; }
    ResearchMode Mode { get; }
    Task StartAsync(CancellationToken ct);
    Task<BackendReply> SendAsync(string command, System.Text.Json.JsonElement? payload, CancellationToken ct);
    IAsyncEnumerable<SignalFrame> ReadAsync(CancellationToken ct);
}
