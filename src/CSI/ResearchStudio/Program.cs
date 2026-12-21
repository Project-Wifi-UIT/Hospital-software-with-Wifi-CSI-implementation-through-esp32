namespace Csi.Research.Studio;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var window = CreateConfiguredWindow(StudioSettingsStore.ForCurrentUser(), args);
        Application.Run(window);
    }

    internal static StudioWindow CreateWindow(StudioSettingsStore store) =>
        CreateConfiguredWindow(store, []);

    internal static StudioWindow CreateConfiguredWindow(StudioSettingsStore store, string[] args)
    {
        BridgeOptions? options = args is ["--python", var python, "--research-root", var root]
            && Path.IsPathFullyQualified(python) && Path.IsPathFullyQualified(root)
            ? new(python, Path.Combine(AppContext.BaseDirectory, "Bridge", "bridge.py"), root) : null;
        var factory = new StudioFactory(mode => mode == ResearchMode.Synthetic
            ? new SyntheticBackend()
            : new PipeBackend(options ?? throw new NotSupportedException(), mode), options != null);
        var window = new StudioWindow(factory, store.Load());
        window.RegisterPage(new MonitorPage(window, window.Settings), "Monitor", "Theo dõi");
        window.RegisterPage(new DevicesPage(window, window.Settings), "Devices", "Thiết bị");
        window.RegisterPage(new MapPage(window, window.Settings), "Room map", "Sơ đồ phòng");
        _ = new StudioPages(window, factory, options?.ResearchRoot);
        window.SettingsChanged += settings =>
        {
            if (!store.TrySave(settings))
            {
                string message = settings.Language == StudioLanguage.Vietnamese
                    ? "Không thể lưu cài đặt. Thay đổi chỉ áp dụng cho phiên này."
                    : "Settings could not be saved. Changes apply only to this session.";
                MessageBox.Show(window, message, window.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        return window;
    }
}
