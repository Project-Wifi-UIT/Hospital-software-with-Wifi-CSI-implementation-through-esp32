namespace Csi.Research.Studio;

/// <summary>Shared page composition for the desktop executable and the hospital console.</summary>
public static class StudioLauncher
{
    // Radio only. The dashboard cannot instantiate the preview or any recording commands.
    public static async Task<StudioSession?> PrepareFleetReceiverAsync(Form owner, CancellationToken ct)
    {
        var options = LanViewOptions.Load();
        if (options == null || !await LanPort.EnsureAsync(owner, true, ct) || ct.IsCancellationRequested)
            return null;
        return new StudioSession(SynchronizationContext.Current!, ResearchMode.Live,
            _ => new LanViewBackend(options with { CameraFfmpegSha256 = null }));
    }

    public static StudioWindow CreateSynthetic(StudioSettingsStore store) =>
        Create(store, new StudioFactory(_ => new SyntheticBackend()), null);

    public static StudioWindow CreateLanView(StudioSettingsStore store)
    {
        var options = LanViewOptions.Load();
        if (options == null) return CreateSynthetic(store);
        return Create(store, new StudioFactory(mode => mode switch
        {
            ResearchMode.Synthetic => new SyntheticBackend(),
            ResearchMode.Live => new LanViewBackend(options),
            _ => throw new NotSupportedException()
        }) { LanView = true }, null);
    }

    internal static StudioWindow Create(StudioSettingsStore store, StudioFactory factory, string? researchRoot)
    {
        var window = new StudioWindow(factory, store.Load());
        window.RegisterPage(new MonitorPage(window, window.Settings), "Monitor", "Theo dõi");
        window.RegisterPage(new DevicesPage(window, window.Settings), "Devices", "Thiết bị");
        window.RegisterPage(new MapPage(window, window.Settings), "Room map", "Sơ đồ phòng");
        _ = new StudioPages(window, factory, researchRoot);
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
