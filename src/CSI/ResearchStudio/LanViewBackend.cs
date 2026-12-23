using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Csi.Research.Studio;

// The operator provisions paths on the acquisition PC, never via the hospital API.
internal sealed record LanViewOptions(string Python, string PythonSha256, string ResearchRoot, string? CameraFfmpegSha256 = null)
{
    internal static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Csi", "ResearchStudio");
    internal static LanViewOptions? Load()
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(DirectoryPath, "lan.json"));
            if (file.Length > 4096) return null;
            var options = JsonSerializer.Deserialize<LanViewOptions>(file);
            return options is { PythonSha256.Length: 64 } &&
                Path.IsPathFullyQualified(options.Python) && Path.IsPathFullyQualified(options.ResearchRoot) &&
                File.Exists(options.Python) && File.Exists(Path.Combine(options.ResearchRoot, "secrets", "wssec1.json"))
                ? options : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            return null;
        }
    }
}

// An exclusive, display-only receiver. No camera, recording commands, patient data
// or raw radio samples cross this process boundary.
internal sealed class LanViewBackend(LanViewOptions options) : IResearchBackend
{
    public Guid Session { get; } = Guid.NewGuid();
    public ResearchMode Mode => ResearchMode.Live;
    private readonly object gate = new();
    private Process? receiver;
    private LanCameraBridge? camera;
    internal PreviewSession? Preview => camera?.Preview;
    private bool disposed;
    private volatile bool ready;
    private readonly Stopwatch elapsed = new();
    private SignalFrame? first;
    private long sequence;

    private static string Resource(string name)
    {
        using var input = typeof(LanViewBackend).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException();
        using var reader = new StreamReader(input);
        return reader.ReadToEnd();
    }

    public async Task StartAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var file = File.OpenRead(options.Python);
        if (!Convert.ToHexString(SHA256.HashData(file)).Equals(options.PythonSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        if (options.CameraFfmpegSha256 is { Length: 64 } hash)
        {
            var companion = new LanCameraBridge();
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed || camera != null, this);
                camera = companion;
            }
            await companion.ConnectAsync(options, hash, ct);
        }
        var start = new ProcessStartInfo(options.Python)
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = LanViewOptions.DirectoryPath
        };
        foreach (var arg in new[] { "-I", "-B", "-u", "-c",
            "import sys,json; src,root,ledger,pins=json.loads(sys.stdin.buffer.readline()); " +
            "exec(src); threading.Thread(target=watch_parent,daemon=True).start(); run_view(root,ledger,pins)" })
            start.ArgumentList.Add(arg);
        var payload = JsonSerializer.Serialize(new[] {
            Resource("research_sources.py") + "\n" + Resource("lan_view.py"), options.ResearchRoot,
            Path.Combine(LanViewOptions.DirectoryPath, "lan-replay.sqlite3"), Resource("sources.sha256")
        });
        Process process;
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed || receiver != null, this);
            receiver = process = Process.Start(start) ?? throw new InvalidOperationException();
        }
        try
        {
            process.BeginErrorReadLine(); // Drain without logging local paths or backend errors.
            // Windows may block even an async write to a redirected anonymous pipe.
            // Keep the deadline independent of the writer and kill a stalled helper on disposal.
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
            startup.CancelAfter(TimeSpan.FromSeconds(6));
            var send = Task.Run(() => process.StandardInput.WriteLine(payload), startup.Token);
            _ = send.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            await send.WaitAsync(startup.Token);
            elapsed.Start();
            first = await NextAsync(process, startup.Token);
            ready = true;
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
    }

    private async Task<SignalFrame> NextAsync(Process process, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        string? line;
        try { line = await process.StandardOutput.ReadLineAsync(timeout.Token); }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        ct.ThrowIfCancellationRequested();
        if (line == null || line.Length > 512) throw new InvalidDataException();
        return Parse(line, Session, sequence++, elapsed.Elapsed.Ticks / 10);
    }

    internal static SignalFrame Parse(string line, Guid session, long sequence, long elapsedUs)
    {
        var rows = JsonSerializer.Deserialize<double[]?[]>(line);
        if (rows is not { Length: 2 }) throw new InvalidDataException();
        var links = new List<LinkSample>(2);
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] is not { } sample) continue;
            if (sample is not [>= 1 and <= 65535, > 0 and <= 182, >= -128 and <= 127, >= 0 and <= 182]
                || sample[0] != (int)sample[0]) throw new InvalidDataException();
            links.Add(new(i == 0 ? "esp32s3-02" : "esp32s3-01", i == 0 ? "esp32s3-01" : "esp32s3-02",
                sample[1], null, sample[2], sample[3], (int)sample[0]));
        }
        if (sequence == 0 && links.Count == 0) throw new InvalidDataException();
        return new(session, sequence, elapsedUs, links.ToArray(), null, "CSI", null);
    }

    public async IAsyncEnumerable<SignalFrame> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var process = receiver ?? throw new InvalidOperationException();
        yield return first ?? throw new InvalidOperationException();
        first = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            yield return await NextAsync(process, ct);
        }
    }

    public Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(command == "health" && payload == null
            ? new BackendReply(true, "ok", JsonSerializer.SerializeToElement(
                new { mode = "live", collector = "active", camera = Preview?.Status.State switch
                { "running" => "running", null or "off" => "off", _ => "unavailable" }, dropped = 0 }))
            : new BackendReply(false, "unavailable", null));
    }

    public async ValueTask DisposeAsync()
    {
        Process? process;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            process = receiver;
        }
        var release = camera?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        try { await StopReceiverAsync(process); }
        finally { await release; }
    }

    private async Task StopReceiverAsync(Process? process)
    {
        if (process == null) return;
        using (process)
        {
            if (!process.HasExited)
            {
                try
                {
                    if (ready)
                    {
                        try { process.StandardInput.BaseStream.Close(); }
                        catch (IOException) { }
                        await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(800));
                    }
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            await process.WaitForExitAsync();
        }
    }
}
