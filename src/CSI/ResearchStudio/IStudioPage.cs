namespace Csi.Research.Studio;

public interface IStudioPage : IDisposable
{
    string Id { get; }
    Control View { get; }
    Task ActivateAsync(CancellationToken ct);
    Task DeactivateAsync();
}

public interface IStudioNavigation
{
    Task NavigateAsync(string pageId, CancellationToken ct);
}
