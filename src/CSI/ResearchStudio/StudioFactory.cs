namespace Csi.Research.Studio;

// Each session owns a fresh backend. Composition enables only the modes supplied here.
public sealed class StudioFactory
{
    private readonly Func<ResearchMode, IResearchBackend>? create;

    public StudioFactory() { }

    public StudioFactory(Func<ResearchMode, IResearchBackend> createBackend)
    {
        create = createBackend ?? throw new ArgumentNullException(nameof(createBackend));
    }

    internal bool LanView { get; init; }
    private readonly bool connectedModes;

    internal StudioFactory(Func<ResearchMode, IResearchBackend> createBackend, bool connectedModes)
        : this(createBackend) => this.connectedModes = connectedModes;

    public bool IsAvailable(ResearchMode mode) => create != null &&
        (mode == ResearchMode.Synthetic || LanView && mode == ResearchMode.Live ||
            connectedModes && mode is ResearchMode.Live or ResearchMode.Offline);

    public StudioSession CreateSession(SynchronizationContext ui, ResearchMode mode = ResearchMode.Synthetic)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (mode != ResearchMode.Synthetic && !IsAvailable(mode)) throw new NotSupportedException();
        return new StudioSession(ui, mode, create);
    }
}
