namespace Csi.Research.Studio;

// The catalog's grant ends on navigation. Only a versioned request crosses pages.
// Each visit gets a fresh verification and a lease scoped to that visit and session.
internal sealed class AnalysisVisit(IStudioPage page, Action clear, Func<bool>? ownerChecking = null) : IStudioPage
{
    public string Id => page.Id;
    public Control View => page.View;
    private CancellationTokenSource? visit;
    private IDisposable? source;
    private bool active;
    internal Task PendingCheck { get; private set; } = Task.CompletedTask;

    public async Task ActivateAsync(CancellationToken ct)
    {
        await page.ActivateAsync(ct);
        active = true;
    }

    public Task DeactivateAsync()
    {
        active = false;
        Revoke();
        return page.DeactivateAsync();
    }

    public void Dispose()
    {
        active = false;
        Revoke();
        page.Dispose();
    }

    internal void Revoke()
    {
        if (visit == null) return;
        var previous = visit;
        visit = null;
        PendingCheck = Task.CompletedTask;
        var retired = source;
        source = null;
        try { previous.Cancel(); }
        catch (AggregateException) { /* A consumer cannot prevent revocation. */ }
        finally
        {
            previous.Dispose();
            try { retired?.Dispose(); }
            finally { if (visit == null && !View.IsDisposed) clear(); }
        }
    }

    internal async Task VerifyAsync(DatasetInfo listed, string split, CancellationToken stopped,
        Func<CancellationToken, Task<DatasetInfo>> read,
        Func<DatasetInfo, CancellationToken, IDisposable?> bind)
    {
        if (!active || stopped.IsCancellationRequested) return;
        Revoke();
        var current = visit = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        var token = current.Token;
        try
        {
            bool first = true;
            while (visit == current)
            {
                token.ThrowIfCancellationRequested();
                // Replay monitors its own active lease. During scoring the bridge
                // checks each batch and the page validates before publishing.
                if (!first && ownerChecking?.Invoke() == true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token);
                    continue;
                }
                var check = CheckAsync(listed, split, read, token);
                PendingCheck = check;
                var details = await check;
                if (visit != current || token.IsCancellationRequested) return;
                PendingCheck = Task.CompletedTask;
                if (first)
                {
                    var acquired = bind(details, token);
                    // Binding can synchronously trigger navigation or shutdown.
                    if (visit != current || token.IsCancellationRequested)
                    {
                        acquired?.Dispose();
                        return;
                    }
                    source = acquired;
                    first = false;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), token);
            }
        }
        catch (Exception) { /* Any failure ends access. A new request must be explicit. */ }
        finally { if (visit == current) Revoke(); }
    }

    internal static async Task<DatasetInfo> CheckAsync(DatasetInfo listed, string split,
        Func<CancellationToken, Task<DatasetInfo>> read, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var details = await read(deadline.Token).WaitAsync(deadline.Token);
        deadline.Token.ThrowIfCancellationRequested();
        if (details.Selection != listed.Selection || details.State != "verified" ||
            details.DaysLeft is not (> 0 and <= 90) || details.Total != details.Sessions.Count ||
            !details.Sessions.SequenceEqual(listed.Sessions) ||
            details.Sessions.Count(row => row.Split == split) != 1)
            throw new BackendException("denied");
        return details;
    }
}
