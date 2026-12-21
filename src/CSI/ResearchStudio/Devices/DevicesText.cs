using System.Globalization;

namespace Csi.Research.Studio;

// Localization strings scoped to the devices page. Kept separate from StudioText
// because this page owns its own folder and must not modify shared shell files.
internal static class DevicesKeys
{
    public const string PageDevices = "devices.page";
    public const string SectionList = "devices.list";
    public const string SectionInspector = "devices.inspector";
    public const string SectionTopology = "devices.topology";
    public const string FieldEndpoint = "devices.field.endpoint";
    public const string FieldLinks = "devices.field.links";
    public const string FieldAmplitude = "devices.field.amplitude";
    public const string FieldPhase = "devices.field.phase";
    public const string FieldRssi = "devices.field.rssi";
    public const string FieldSpread = "devices.field.spread";
    public const string FieldPackets = "devices.field.packets";
    public const string FieldFreshness = "devices.field.freshness";
    public const string FreshLive = "devices.fresh.live";
    public const string FreshStale = "devices.fresh.stale";
    public const string FreshNone = "devices.fresh.none";
    public const string ValueNA = "devices.value.na";
    public const string NoDevices = "devices.none";
    public const string NoSelection = "devices.noSelection";
    public const string CardLinks = "devices.card.links";
    public const string TopologyObserved = "devices.topology.observed";
    public const string TopologyRouter = "devices.topology.router";
    public const string TopologyRouterNote = "devices.topology.routerNote";
    public const string TopologyEmpty = "devices.topology.empty";
    public const string ClearedDisconnect = "devices.cleared.disconnect";
    public const string LinkDirection = "devices.link.direction";
    public const string InspectorAccessible = "devices.inspector.accessible";
    public const string ListAccessible = "devices.list.accessible";
    public const string TopologyAccessible = "devices.topology.accessible";
}

internal static class DevicesText
{
    private static readonly IReadOnlyDictionary<string, string> English =
        new Dictionary<string, string>
        {
            [DevicesKeys.PageDevices] = "Devices",
            [DevicesKeys.SectionList] = "Observed endpoints",
            [DevicesKeys.SectionInspector] = "Device inspector",
            [DevicesKeys.SectionTopology] = "Network topology",
            [DevicesKeys.FieldEndpoint] = "Endpoint",
            [DevicesKeys.FieldLinks] = "Observed links",
            [DevicesKeys.FieldAmplitude] = "Amplitude",
            [DevicesKeys.FieldPhase] = "Phase (rad)",
            [DevicesKeys.FieldRssi] = "RSSI (dBm)",
            [DevicesKeys.FieldSpread] = "Spread",
            [DevicesKeys.FieldPackets] = "Packets",
            [DevicesKeys.FieldFreshness] = "Freshness",
            [DevicesKeys.FreshLive] = "Live",
            [DevicesKeys.FreshStale] = "Stale",
            [DevicesKeys.FreshNone] = "No samples",
            [DevicesKeys.ValueNA] = "n/a",
            [DevicesKeys.NoDevices] = "No endpoints observed.",
            [DevicesKeys.NoSelection] = "No endpoint selected.",
            [DevicesKeys.CardLinks] = "Links",
            [DevicesKeys.TopologyObserved] = "Observed sensing links",
            [DevicesKeys.TopologyRouter] = "Conceptual router transport (not observed):",
            [DevicesKeys.TopologyRouterNote] =
                "A router/AP can relay data from devices to a collector. This path is conceptual only. No router telemetry is available.",
            [DevicesKeys.TopologyEmpty] = "No links in the latest snapshot.",
            [DevicesKeys.ClearedDisconnect] = "Session ended. Observed data cleared.",
            [DevicesKeys.LinkDirection] = "{0} -> {1}",
            [DevicesKeys.InspectorAccessible] = "Device inspector. Use arrows, Page Up or Page Down to scroll.",
            [DevicesKeys.ListAccessible] = "Observed endpoints. Use Up or Down to select and inspect.",
            [DevicesKeys.TopologyAccessible] = "Text description of observed sensing links and conceptual router transport.",
        };

    private static readonly IReadOnlyDictionary<string, string> Vietnamese =
        new Dictionary<string, string>
        {
            [DevicesKeys.PageDevices] = "Thiết bị",
            [DevicesKeys.SectionList] = "Điểm cuối quan sát được",
            [DevicesKeys.SectionInspector] = "Chi tiết thiết bị",
            [DevicesKeys.SectionTopology] = "Liên kết mạng",
            [DevicesKeys.FieldEndpoint] = "Điểm cuối",
            [DevicesKeys.FieldLinks] = "Liên kết quan sát",
            [DevicesKeys.FieldAmplitude] = "Biên độ",
            [DevicesKeys.FieldPhase] = "Pha (rad)",
            [DevicesKeys.FieldRssi] = "RSSI (dBm)",
            [DevicesKeys.FieldSpread] = "Độ phân tán",
            [DevicesKeys.FieldPackets] = "Gói",
            [DevicesKeys.FieldFreshness] = "Độ mới",
            [DevicesKeys.FreshLive] = "Trực tiếp",
            [DevicesKeys.FreshStale] = "Cũ",
            [DevicesKeys.FreshNone] = "Chưa có mẫu",
            [DevicesKeys.ValueNA] = "N/A",
            [DevicesKeys.NoDevices] = "Chưa quan sát điểm cuối nào.",
            [DevicesKeys.NoSelection] = "Chưa chọn điểm cuối.",
            [DevicesKeys.CardLinks] = "Liên kết",
            [DevicesKeys.TopologyObserved] = "Liên kết cảm nhận quan sát được",
            [DevicesKeys.TopologyRouter] = "Vai trò của router (minh họa, không đo trực tiếp)",
            [DevicesKeys.TopologyRouterNote] =
                "Router/AP có thể chuyển dữ liệu từ thiết bị đến bộ thu thập. Đây chỉ là mô tả vai trò truyền tải. Không có dữ liệu đo từ router.",
            [DevicesKeys.TopologyEmpty] = "Không có liên kết trong ảnh chụp gần nhất.",
            [DevicesKeys.ClearedDisconnect] = "Phiên đã kết thúc. Dữ liệu quan sát đã được xóa.",
            [DevicesKeys.LinkDirection] = "{0} -> {1}",
            [DevicesKeys.InspectorAccessible] = "Chi tiết thiết bị. Dùng phím mũi tên, Page Up hoặc Page Down để cuộn.",
            [DevicesKeys.ListAccessible] = "Danh sách điểm cuối quan sát được. Dùng phím lên hoặc xuống để chọn và xem chi tiết.",
            [DevicesKeys.TopologyAccessible] = "Mô tả văn bản về liên kết cảm nhận quan sát được và truyền tải router khái niệm.",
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
}
