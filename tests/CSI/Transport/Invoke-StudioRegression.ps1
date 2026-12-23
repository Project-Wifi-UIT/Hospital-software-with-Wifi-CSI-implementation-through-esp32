#Requires -Version 7.4
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$studio = (Resolve-Path "$PSScriptRoot/../../../src/CSI/ResearchStudio/ResearchStudio.csproj").Path
# Keep generated sources beneath obj so Transport.csproj cannot glob another entry point.
$work = Join-Path $PSScriptRoot 'obj/StudioRegression'
[void][IO.Directory]::CreateDirectory($work)
$project = Join-Path $work 'StudioRegression.csproj'
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$([Security.SecurityElement]::Escape($studio))" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project

@'
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Csi.Research;
using Csi.Research.Studio;

sealed class Feed : IResearchBackend
{
    public Guid Session { get; } = Guid.NewGuid();
    public ResearchMode Mode => ResearchMode.Synthetic;
    public readonly Channel<SignalFrame> Frames = Channel.CreateBounded<SignalFrame>(8);
    public int Starts, Reads, Disposals, Consumed;
    public CancellationToken Lifetime;
    public Task StartAsync(CancellationToken token)
    {
        Lifetime = token;
        Interlocked.Increment(ref Starts);
        return Task.CompletedTask;
    }
    public async IAsyncEnumerable<SignalFrame> ReadAsync([EnumeratorCancellation] CancellationToken token)
    {
        ReaderToken = token;
        Interlocked.Increment(ref Reads);
        try
        {
            while (await WaitForFrame(token))
            {
                while (Frames.Reader.TryRead(out var frame))
                {
                    yield return frame;
                    Interlocked.Increment(ref Consumed);
                }
            }
        }
        finally { ReaderExited.TrySetResult(); }
    }

    public CancellationToken ReaderToken;
    public readonly TaskCompletionSource Blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource ReaderExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool ObservedCancellation;
    public const int Burst = 4096;

    private async ValueTask<bool> WaitForFrame(CancellationToken token)
    {
        var pending = Frames.Reader.WaitToReadAsync(token);
        if (Consumed == Burst && !pending.IsCompleted) Blocked.TrySetResult();
        try { return await pending; }
        catch (OperationCanceledException ex) when (token.IsCancellationRequested && ex.CancellationToken == token)
        {
            ObservedCancellation = true;
            throw;
        }
    }
    public Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken token)
        => throw new InvalidOperationException("Unexpected command");
    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref Disposals);
        // Disposal must not release a reader that ignored its cancellation token.
        return ValueTask.CompletedTask;
    }
    public SignalFrame Frame(long sequence) => new(Session, sequence, sequence * 1000,
        [new LinkSample("Node-17", "Node-28", 0.5, null, -55, 0.2, 10)], 0.4, "synthetic", "fixture");
}

static class Regression
{
    static int passed;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
        passed++;
    }

    static void Wait(Func<bool> ready, string label)
    {
        long limit = Environment.TickCount64 + 10000;
        while (!ready())
        {
            if (Environment.TickCount64 >= limit) throw new TimeoutException(label);
            Application.DoEvents();
            Thread.Sleep(2);
        }
    }

    static T Read<T>(object page, string property) =>
        (T)page.GetType().GetProperty(property, BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(page)!;

    static void Show(StudioWindow host)
    {
        host.StartPosition = FormStartPosition.Manual;
        host.Location = new Point(-32000, -32000);
        host.ShowInTaskbar = false;
        host.Show();
    }

    static void Visit(StudioWindow host, string id)
    {
        var pending = host.NavigateAsync(id, CancellationToken.None);
        Wait(() => pending.IsCompleted, "navigate " + id);
        pending.GetAwaiter().GetResult();
        Check(host.CurrentPageId == id, "activated " + id);
    }

    static void Shutdown(StudioWindow host)
    {
        host.Close();
        Wait(() => host.IsDisposed, "close");
    }

    static void ProductionStartup()
    {
        // Load from a nonexistent path in the test output, never the user's profile.
        var store = new StudioSettingsStore(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
        var create = typeof(StudioWindow).Assembly.GetType("Csi.Research.Studio.Program", true)!
            .GetMethod("CreateWindow", BindingFlags.Static | BindingFlags.NonPublic)!;
        using var host = (StudioWindow)create.Invoke(null, [store])!;
        Check(host.RegisteredPageIds.Contains("monitor") && host.RegisteredPageIds.Contains("devices"),
            "startup includes both pages");
        long last = -1;
        host.SnapshotReceived += s => { if (s.Signals.Length > 0) last = s.Signals[^1].Sequence; };
        Show(host);
        foreach (string id in new[] { "monitor", "devices", "overview" })
        {
            Visit(host, id);
            long before = last;
            Wait(() => last > before, "synthetic delivery " + id);
            Check(host.Visible && last > before, "synthetic updates on " + id);
        }
        Shutdown(host);
    }

    static Guid Exercise(string end)
    {
        var feed = new Feed();
        using var host = new StudioWindow(new StudioFactory(_ => feed), new StudioSettings());
        var monitor = new MonitorPage(host, host.Settings);
        var devices = new DevicesPage(host, host.Settings);
        host.RegisterPage(monitor, "Monitor", "Theo dõi");
        host.RegisterPage(devices, "Devices", "Thiết bị");
        StudioSnapshot? last = null;
        int callbacks = 0;
        host.SnapshotReceived += s => { last = s; callbacks++; };
        Show(host);
        Wait(() => last?.State == StudioState.Running && Volatile.Read(ref feed.Reads) == 1, "connect");
        Visit(host, "monitor");
        Check(Read<bool>(monitor, "SamplesCleared") && Read<int>(devices, "EndpointCount") == 0,
            "fresh session has no inherited samples");

        // Stall the dispatcher deliberately. Consumed increments after the session
        // accepted each frame, so the assertions do not depend on the producer rate.
        const int count = Feed.Burst;
        int prior = callbacks;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var writer = Task.Run(async () => {
            for (int i = 1; i <= count; i++)
                await feed.Frames.Writer.WriteAsync(feed.Frame(i), timeout.Token);
        });
        writer.WaitAsync(timeout.Token).GetAwaiter().GetResult();
        while (Volatile.Read(ref feed.Consumed) != count)
        {
            timeout.Token.ThrowIfCancellationRequested();
            Thread.Sleep(1);
        }
        Wait(() => callbacks > prior, "burst");
        Check(callbacks == prior + 1 && last!.Dropped == count - 128 && last.Signals.Length == 128,
            "single bounded delivery with exact drops");
        Check(last!.Signals.Select(s => s.Sequence).SequenceEqual(
            Enumerable.Range(count - 127, 128).Select(i => (long)i)), "latest ordered batch");
        Check(Read<Guid>(monitor, "CurrentSessionId") == feed.Session &&
            Read<long>(monitor, "DroppedTotal") == count - 128 &&
            Read<int>(monitor, "PredictionHistoryCount") == 64, "monitor bounds history and reports drops");
        Visit(host, "devices");
        Check(Read<int>(devices, "ListItemCount") == 2 &&
            Read<string>(devices, "TopologyText").Contains("Node-17") &&
            Read<string>(devices, "TopologyText").Contains("Node-28"), "hidden page renders both endpoints on activation");

        if (end != "cancel")
        {
            if (end == "eof") feed.Frames.Writer.Complete();
            else if (!feed.Frames.Writer.TryWrite(feed.Frame(count))) throw new Exception("duplicate enqueue");
            var expected = end == "eof" ? StudioState.Disconnected : StudioState.Failed;
            Wait(() => last?.State == expected, end);
            Check(last!.Signals.IsEmpty && Read<int>(devices, "EndpointCount") == 0 &&
                Read<int>(devices, "ListItemCount") == 1 && Read<string?>(devices, "SelectedEndpoint") == null,
                end + " clears endpoints and selection, leaving the placeholder");
            Visit(host, "monitor");
            Check(Read<bool>(monitor, "SamplesCleared"), end + " clears hidden monitor");
        }
        if (end == "cancel")
        {
            Wait(() => feed.Blocked.Task.IsCompleted, "blocked channel read");
            Check(feed.ReaderToken.CanBeCanceled && !feed.ReaderToken.IsCancellationRequested &&
                !feed.ReaderExited.Task.IsCompleted, "reader pending before close");
        }
        Shutdown(host);
        if (end == "cancel")
        {
            Check(feed.ReaderExited.Task.IsCompletedSuccessfully && feed.ReaderToken.IsCancellationRequested &&
                feed.ObservedCancellation && !feed.Frames.Reader.Completion.IsCompleted,
                "blocked reader observed cancellation and exited with the channel open");
        }
        Check(feed.Starts == 1 && feed.Reads == 1 && feed.Disposals == 1 &&
            feed.Lifetime.IsCancellationRequested, end + " one owner and cancelled lifetime");
        int after = callbacks;
        Application.DoEvents();
        Check(callbacks == after && monitor.IsDisposed && devices.IsDisposed, end + " no late UI delivery");
        return feed.Session;
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        ProductionStartup();
        var first = Exercise("eof");
        var second = Exercise("duplicate");
        var third = Exercise("cancel");
        Check(new HashSet<Guid> { first, second, third }.Count == 3, "fresh sessions after disconnect and failure");
        Console.WriteLine($"{passed} Studio checks passed");
    }
}
'@ | Set-Content -LiteralPath (Join-Path $work 'Program.cs')
dotnet build $project -c Release -m:1 -nr:false -p:NuGetAudit=false --source "$HOME/.nuget/packages"
if ($LASTEXITCODE) { throw 'Studio regression build failed' }
dotnet (Join-Path $work 'bin/Release/net10.0-windows/StudioRegression.dll')
if ($LASTEXITCODE) { throw "Studio regression failed ($LASTEXITCODE)" }
