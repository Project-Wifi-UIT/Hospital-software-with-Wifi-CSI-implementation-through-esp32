namespace Csi.Research.Studio;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var window = CreateConfiguredWindow(StudioSettingsStore.ForCurrentUser(), args);
        if (args is ["--lan"])
        {
            if (!window.LanView)
            {
                MessageBox.Show("LAN view is not configured. Check lan.json.", "Research Studio");
                return;
            }
            window.Shown += async (_, _) =>
            {
                try
                {
                    await window.NavigateAsync("diagnostics", CancellationToken.None);
                    if (await window.SwitchModeAsync(ResearchMode.Live) && !window.IsDisposed)
                        await window.NavigateAsync("monitor", CancellationToken.None);
                }
                catch (Exception) when (window.IsDisposed || window.Disposing) { }
            };
        }
        Application.Run(window);
    }

    internal static StudioWindow CreateWindow(StudioSettingsStore store) =>
        CreateConfiguredWindow(store, []);

    internal static StudioWindow CreateConfiguredWindow(StudioSettingsStore store, string[] args)
    {
        if (args is ["--lan"]) return StudioLauncher.CreateLanView(store);
        BridgeOptions? options = args is ["--python", var python, "--research-root", var root]
            && Path.IsPathFullyQualified(python) && Path.IsPathFullyQualified(root)
            ? new(python, Path.Combine(AppContext.BaseDirectory, "Bridge", "bridge.py"), root) { WarmCamera = true } : null;
        var factory = new StudioFactory(mode => mode == ResearchMode.Synthetic
            ? new SyntheticBackend()
            : new PipeBackend(options ?? throw new NotSupportedException(), mode), options != null);
        return StudioLauncher.Create(store, factory, options?.ResearchRoot);
    }
}
