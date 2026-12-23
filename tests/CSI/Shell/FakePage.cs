using Csi.Research.Studio;

namespace Csi.Research.ShellChecks;

// Test-only page double recording lifecycle calls.
internal sealed class FakePage : IStudioPage
{
    private readonly UserControl view = new();

    public FakePage(string id)
    {
        Id = id;
    }

    public string Id { get; }
    public Control View => view;
    public int ActivateCount { get; private set; }
    public int DeactivateCount { get; private set; }
    public int DisposeCount { get; private set; }
    public bool FailActivate { get; set; }
    public List<string>? EventLog { get; set; }
    public TaskCompletionSource<bool>? ActivateBlock { get; set; }
    public TaskCompletionSource<bool>? DeactivateBlock { get; set; }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ActivateCount++;
        EventLog?.Add(Id + ":activate");
        if (FailActivate) throw new InvalidOperationException("scripted activation failure");
        return ActivateBlock?.Task ?? Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        DeactivateCount++;
        EventLog?.Add(Id + ":deactivate");
        return DeactivateBlock?.Task ?? Task.CompletedTask;
    }

    public void Dispose()
    {
        DisposeCount++;
        view.Dispose();
    }
}
