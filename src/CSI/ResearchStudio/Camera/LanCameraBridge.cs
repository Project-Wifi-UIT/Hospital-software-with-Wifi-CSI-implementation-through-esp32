using System.Security.Cryptography;

namespace Csi.Research.Studio;

/// <summary>
/// A separate idle bridge for the LAN viewer. Only the existing consent-bound
/// PreviewSession is exposed. No stream, duplicate UDP bind or recording command.
/// </summary>
internal sealed class LanCameraBridge : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly List<FileStream> pins = [];
    private PipeBackend? backend;
    private Task? shutdown;
    internal PreviewSession? Preview { get; private set; }

    internal async Task ConnectAsync(LanViewOptions options, string hash, CancellationToken ct)
    {
        var directory = Path.Combine(LanViewOptions.DirectoryPath, "CameraBridge");
        var opened = new List<FileStream>();
        try
        {
            if (!Verify(directory, hash, opened)) return;
            var owner = new PipeBackend(new BridgeOptions(options.Python,
                Path.Combine(directory, "bridge.py"), options.ResearchRoot) { WarmCamera = true }, ResearchMode.Live);
            Task startup;
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(shutdown != null, this);
                backend = owner;
                pins.AddRange(opened);
                opened.Clear();
                startup = owner.StartAsync(ct);
            }
            try
            {
                await startup.ConfigureAwait(false);
                lock (gate)
                    if (shutdown == null) Preview = owner.Preview;
            }
            catch (BackendException)
            {
                // An optional preview handshake must not interrupt the radio.
                await DisposeAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Missing or inaccessible local provisioning leaves preview unavailable.
        }
        finally
        {
            foreach (var file in opened) file.Dispose();
        }
    }

    internal static bool Verify(string directory, string hash, List<FileStream> opened)
    {
        string[] names = ["bridge.py", "protocol.py", "research_sources.py", "camera_preview.py",
            "sources.sha256", "ffmpeg.exe"];
        if (!Directory.Exists(directory) || File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint) ||
            Directory.EnumerateFileSystemEntries(directory).Count() != names.Length) return false;
        foreach (var name in names)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return false;
            var file = File.OpenRead(path);
            opened.Add(file);
            if (name == "ffmpeg.exe")
                return Convert.ToHexString(SHA256.HashData(file)).Equals(hash, StringComparison.OrdinalIgnoreCase);
            using var resource = typeof(LanCameraBridge).Assembly.GetManifestResourceStream(name);
            if (resource == null || resource.Length != file.Length ||
                !SHA256.HashData(resource).AsSpan().SequenceEqual(SHA256.HashData(file))) return false;
        }
        return false;
    }

    public ValueTask DisposeAsync()
    {
        lock (gate) return new(shutdown ??= ReleaseAsync());
    }

    private async Task ReleaseAsync()
    {
        Preview = null;
        var owner = backend;
        try
        {
            if (owner != null) await owner.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            foreach (var file in pins) file.Dispose();
        }
    }
}
