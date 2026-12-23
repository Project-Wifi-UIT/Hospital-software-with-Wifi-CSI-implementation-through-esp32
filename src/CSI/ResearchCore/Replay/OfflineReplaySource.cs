using System.Runtime.Versioning;
using System.Text.Json;

namespace Csi.Research.Replay;

/// <summary>One selection on the current Offline pipe. Dispose on selection change.</summary>
[SupportedOSPlatform("windows")]
public sealed class OfflineReplaySource : IReplaySource, IDisposable
{
    private readonly PipeBackend owner;
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource revoked = new();
    private readonly CancellationTokenRegistration changed;
    private int active;

    internal OfflineReplaySource(PipeBackend owner, DatasetSelection selection, string split,
        CancellationToken selectionChanged, TimeProvider clock)
    {
        this.owner = owner;
        this.clock = clock;
        Access = new(owner.Mode, owner.Session, selection, split, revoked.Token);
        if (!Access.Available) throw new BackendException("invalid_request");
        changed = selectionChanged.Register(Revoke);
    }

    public ReplayAccess Access { get; }

    internal void Revoke()
    {
        // The pipe may invalidate the grant under its admission lock. Never run
        // callbacks (including transport cancellation) inline on that thread.
        _ = revoked.CancelAsync();
        changed.Unregister();
    }

    public void Dispose() => Revoke();

    public async Task<ReplaySnapshot> OpenAsync(ReplayAccess expected, bool consent, CancellationToken lifetime)
    {
        lifetime.ThrowIfCancellationRequested();
        if (!consent || !lifetime.CanBeCanceled || expected != Access || !Access.Available)
            throw new BackendException("denied");
        if (Interlocked.Exchange(ref active, 1) != 0) throw new BackendException("busy");

        var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, Access.Revoked);
        var token = linked.Token;
        try
        {
            var histories = owner.ReplayHistories(this);
            var details = await owner.Datasets.DetailsAsync(Access.Selection, 0, 4, token).ConfigureAwait(false);
            var split = details.Sessions.SingleOrDefault(s => s.Split == Access.Split);
            if (details.State != "verified" || split == null) throw new BackendException("denied");

            var windows = new List<ReplayWindow>(split.Windows);
            while (windows.Count < split.Windows)
            {
                var page = await PageAsync(windows.Count, 128, split.Windows, histories, token).ConfigureAwait(false);
                windows.AddRange(page);
            }
            var snapshot = new ReplaySnapshot(Access, details, windows.AsReadOnly(), Array.AsReadOnly(histories));
            ReplayTimeline.Validate(expected, snapshot, token);
            token.ThrowIfCancellationRequested();
            _ = MonitorAsync(linked, split.Windows, histories);
            return snapshot;
        }
        catch
        {
            if (!lifetime.IsCancellationRequested) Revoke();
            linked.Dispose();
            Volatile.Write(ref active, 0);
            throw;
        }
    }

    private async Task<ReplayWindow[]> PageAsync(int offset, int limit, int total,
        ModelEvaluation[] histories, CancellationToken token)
    {
        var request = JsonSerializer.SerializeToElement(new
        {
            id = Access.Selection.Id, version = Access.Selection.Version, split = Access.Split,
            consent = true, offset, limit
        });
        var reply = await owner.SendCoreAsync("replayWindows", request, token).ConfigureAwait(false);
        if (!reply.Ok) throw new BackendException(reply.Code);
        var data = reply.Data!.Value;
        Wire.Require(data.GetProperty("total").GetInt32() == total);
        foreach (var history in histories)
            if (!data.GetProperty("models").TryGetProperty(history.Model, out var hash) ||
                !hash.ValueEquals(history.ModelHash)) throw new BackendException("denied");
        return ReplayWire.Parse(data, request, Access.Session);
    }

    private async Task MonitorAsync(CancellationTokenSource linked, int total, ModelEvaluation[] histories)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), clock, linked.Token).ConfigureAwait(false);
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5), clock);
                using var probe = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, linked.Token);
                // Even a one-row request verifies the entire selection and every payload.
                await PageAsync(0, 1, total, histories, probe.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        catch (Exception) { Revoke(); }
        finally
        {
            linked.Dispose();
            Volatile.Write(ref active, 0);
        }
    }
}
