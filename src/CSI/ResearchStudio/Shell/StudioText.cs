using System.Globalization;

namespace Csi.Research.Studio;

// Resource keys for every shell string. Tables live in StudioText.
internal static class StudioKeys
{
    public const string AppTitle = "app.title";
    public const string NavCollapse = "nav.collapse";
    public const string NavExpand = "nav.expand";
    public const string NavFailed = "nav.failed";
    public const string Theme = "theme";
    public const string ThemeDark = "theme.dark";
    public const string ThemeLight = "theme.light";
    public const string Language = "language";
    public const string LanguageEnglish = "language.english";
    public const string LanguageVietnamese = "language.vietnamese";
    public const string ModeSynthetic = "mode.synthetic";
    public const string ModeOffline = "mode.offline";
    public const string ModeLive = "mode.live";
    public const string PageOverview = "page.overview";
    public const string StatusDropped = "status.dropped";
    public const string StateIdle = "state.idle";
    public const string StateStarting = "state.starting";
    public const string StateRunning = "state.running";
    public const string StateUnavailable = "state.unavailable";
    public const string StateDisconnected = "state.disconnected";
    public const string StateFailed = "state.failed";
    public const string StateStopping = "state.stopping";
    public const string StateStopped = "state.stopped";
    public const string StateCleanupIncomplete = "state.cleanupIncomplete";
    public const string SectionSession = "section.session";
    public const string SectionSignal = "section.signal";
    public const string FieldState = "field.state";
    public const string FieldMode = "field.mode";
    public const string FieldTheme = "field.theme";
    public const string FieldLanguage = "field.language";
    public const string FieldPages = "field.pages";
    public const string FieldFreshness = "field.freshness";
    public const string FieldSignals = "field.signals";
    public const string FieldDropped = "field.dropped";
    public const string FieldGaps = "field.gaps";
    public const string FieldSequence = "field.sequence";
    public const string FieldElapsed = "field.elapsed";
    public const string FieldLinks = "field.links";
    public const string FieldThreshold = "field.threshold";
    public const string FieldFrameState = "field.frameState";
    public const string FieldModel = "field.model";
    public const string FreshLive = "fresh.live";
    public const string FreshStale = "fresh.stale";
    public const string FreshNone = "fresh.none";
    public const string ValueNotAvailable = "value.na";
    public const string LinkAmplitude = "link.amplitude";
    public const string LinkPhase = "link.phase";
    public const string LinkSpread = "link.spread";
    public const string LinkPackets = "link.packets";
}

internal static class StudioText
{
    private static readonly IReadOnlyDictionary<string, string> English =
        new Dictionary<string, string>
        {
            [StudioKeys.AppTitle] = "CSI Research Studio",
            [StudioKeys.NavCollapse] = "Collapse navigation",
            [StudioKeys.NavExpand] = "Expand navigation",
            [StudioKeys.NavFailed] = "Navigation failed",
            [StudioKeys.Theme] = "Theme",
            [StudioKeys.ThemeDark] = "Dark",
            [StudioKeys.ThemeLight] = "Light",
            [StudioKeys.Language] = "Language",
            [StudioKeys.LanguageEnglish] = "English",
            [StudioKeys.LanguageVietnamese] = "Vietnamese",
            [StudioKeys.ModeSynthetic] = "SYNTHETIC",
            [StudioKeys.ModeOffline] = "OFFLINE",
            [StudioKeys.ModeLive] = "LIVE",
            [StudioKeys.PageOverview] = "Overview",
            [StudioKeys.StatusDropped] = "Dropped: {0}",
            [StudioKeys.StateIdle] = "Idle",
            [StudioKeys.StateStarting] = "Starting",
            [StudioKeys.StateRunning] = "Running",
            [StudioKeys.StateUnavailable] = "Unavailable",
            [StudioKeys.StateDisconnected] = "Disconnected",
            [StudioKeys.StateFailed] = "Session failed",
            [StudioKeys.StateStopping] = "Stopping",
            [StudioKeys.StateStopped] = "Stopped",
            [StudioKeys.StateCleanupIncomplete] = "Cleanup incomplete",
            [StudioKeys.SectionSession] = "Session",
            [StudioKeys.SectionSignal] = "Latest signal",
            [StudioKeys.FieldState] = "State",
            [StudioKeys.FieldMode] = "Mode",
            [StudioKeys.FieldTheme] = "Theme",
            [StudioKeys.FieldLanguage] = "Language",
            [StudioKeys.FieldPages] = "Pages",
            [StudioKeys.FieldFreshness] = "Freshness",
            [StudioKeys.FieldSignals] = "Signals in update",
            [StudioKeys.FieldDropped] = "Dropped (total)",
            [StudioKeys.FieldGaps] = "Sequence gaps",
            [StudioKeys.FieldSequence] = "Last sequence",
            [StudioKeys.FieldElapsed] = "Last elapsed",
            [StudioKeys.FieldThreshold] = "Threshold",
            [StudioKeys.FieldLinks] = "Links",
            [StudioKeys.FieldFrameState] = "Frame state",
            [StudioKeys.FieldModel] = "Model",
            [StudioKeys.FreshLive] = "Live",
            [StudioKeys.FreshStale] = "Stale",
            [StudioKeys.FreshNone] = "No samples",
            [StudioKeys.ValueNotAvailable] = "n/a",
            [StudioKeys.LinkAmplitude] = "amp",
            [StudioKeys.LinkPhase] = "phase",
            [StudioKeys.LinkSpread] = "spread",
            [StudioKeys.LinkPackets] = "pkts",
        };

    private static readonly IReadOnlyDictionary<string, string> Vietnamese =
        new Dictionary<string, string>
        {
            [StudioKeys.AppTitle] = "CSI Research Studio",
            [StudioKeys.NavCollapse] = "Thu gọn điều hướng",
            [StudioKeys.NavExpand] = "Mở rộng điều hướng",
            [StudioKeys.NavFailed] = "Điều hướng thất bại",
            [StudioKeys.Theme] = "Giao diện",
            [StudioKeys.ThemeDark] = "Tối",
            [StudioKeys.ThemeLight] = "Sáng",
            [StudioKeys.Language] = "Ngôn ngữ",
            [StudioKeys.LanguageEnglish] = "Tiếng Anh",
            [StudioKeys.LanguageVietnamese] = "Tiếng Việt",
            [StudioKeys.ModeSynthetic] = "MÔ PHỎNG",
            [StudioKeys.ModeOffline] = "NGOẠI TUYẾN",
            [StudioKeys.ModeLive] = "TRỰC TIẾP",
            [StudioKeys.PageOverview] = "Tổng quan",
            [StudioKeys.StatusDropped] = "Đã rơi: {0}",
            [StudioKeys.StateIdle] = "Chờ",
            [StudioKeys.StateStarting] = "Đang khởi động",
            [StudioKeys.StateRunning] = "Đang chạy",
            [StudioKeys.StateUnavailable] = "Không khả dụng",
            [StudioKeys.StateDisconnected] = "Đã ngắt kết nối",
            [StudioKeys.StateFailed] = "Lỗi phiên",
            [StudioKeys.StateStopping] = "Đang dừng",
            [StudioKeys.StateStopped] = "Đã dừng",
            [StudioKeys.StateCleanupIncomplete] = "Dừng chưa hoàn tất",
            [StudioKeys.SectionSession] = "Phiên",
            [StudioKeys.SectionSignal] = "Tín hiệu gần nhất",
            [StudioKeys.FieldState] = "Trạng thái",
            [StudioKeys.FieldMode] = "Chế độ",
            [StudioKeys.FieldTheme] = "Giao diện",
            [StudioKeys.FieldLanguage] = "Ngôn ngữ",
            [StudioKeys.FieldPages] = "Trang",
            [StudioKeys.FieldFreshness] = "Độ mới",
            [StudioKeys.FieldSignals] = "Tín hiệu trong cập nhật",
            [StudioKeys.FieldDropped] = "Đã rơi (tổng)",
            [StudioKeys.FieldGaps] = "Khoảng trống chuỗi",
            [StudioKeys.FieldSequence] = "Chuỗi cuối",
            [StudioKeys.FieldElapsed] = "Thời gian cuối",
            [StudioKeys.FieldThreshold] = "Ngưỡng",
            [StudioKeys.FieldLinks] = "Liên kết",
            [StudioKeys.FieldFrameState] = "Trạng thái khung",
            [StudioKeys.FieldModel] = "Mô hình",
            [StudioKeys.FreshLive] = "Trực tiếp",
            [StudioKeys.FreshStale] = "Cũ",
            [StudioKeys.FreshNone] = "Chưa có mẫu",
            [StudioKeys.ValueNotAvailable] = "N/A",
            [StudioKeys.LinkAmplitude] = "biên độ",
            [StudioKeys.LinkPhase] = "pha",
            [StudioKeys.LinkSpread] = "spread",
            [StudioKeys.LinkPackets] = "gói",
        };

    public static CultureInfo Culture(StudioLanguage language) =>
        CultureInfo.GetCultureInfo(language == StudioLanguage.Vietnamese ? "vi-VN" : "en-US");

    public static string Get(StudioLanguage language, string key)
    {
        var table = language == StudioLanguage.Vietnamese ? Vietnamese : English;
        return table.TryGetValue(key, out var value) ? value : key;
    }

    public static string Format(StudioLanguage language, string key, params object?[] args) =>
        string.Format(Culture(language), Get(language, key), args);

    public static string State(StudioLanguage language, StudioState state) =>
        Get(language, state switch
        {
            StudioState.Idle => StudioKeys.StateIdle,
            StudioState.Starting => StudioKeys.StateStarting,
            StudioState.Running => StudioKeys.StateRunning,
            StudioState.Unavailable => StudioKeys.StateUnavailable,
            StudioState.Disconnected => StudioKeys.StateDisconnected,
            StudioState.Failed => StudioKeys.StateFailed,
            StudioState.Stopping => StudioKeys.StateStopping,
            StudioState.Stopped => StudioKeys.StateStopped,
            StudioState.CleanupIncomplete => StudioKeys.StateCleanupIncomplete,
            _ => StudioKeys.StateIdle,
        });

    public static string Mode(StudioLanguage language, ResearchMode mode) =>
        Get(language, mode switch
        {
            ResearchMode.Synthetic => StudioKeys.ModeSynthetic,
            ResearchMode.Offline => StudioKeys.ModeOffline,
            ResearchMode.Live => StudioKeys.ModeLive,
            _ => StudioKeys.ModeSynthetic,
        });

    public static string Theme(StudioLanguage language, StudioTheme theme) =>
        Get(language, theme == StudioTheme.Dark ? StudioKeys.ThemeDark : StudioKeys.ThemeLight);

    public static string Language(StudioLanguage language, StudioLanguage value) =>
        Get(language, value == StudioLanguage.Vietnamese
            ? StudioKeys.LanguageVietnamese
            : StudioKeys.LanguageEnglish);
}
