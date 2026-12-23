using System.ComponentModel;
using Hospital.Csi;

namespace HospitalUsers.Forms.CsiControls;

// Thẻ sức khỏe thiết bị: danh tính, độ tươi, phòng, tốc độ liên kết và bộ đếm.
internal sealed class DeviceStatusCard : CsiCard
{
    private readonly Font headingFont = CsiDesign.Heading();
    private readonly Font bodyFont = CsiDesign.Body();
    private readonly Label heading;
    private readonly Label link;
    private readonly Label counters;

    public DeviceStatusCard()
    {
        heading = AddLabel("", headingFont, CsiDesign.Navy);
        Freshness = new StatusIndicator();
        Controls.Add(Freshness);
        link = AddLabel("", bodyFont, CsiDesign.Navy);
        counters = AddLabel("", bodyFont, CsiDesign.Navy);
        Actions = new TransparentFlowPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        Controls.Add(Actions);
        AccessibleName = "Thẻ thiết bị";
    }

    // Tông độ tươi do dashboard fleet quyết định theo ServerUtc; thẻ chỉ hiển thị trạng thái được giao.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public StatusIndicator Freshness { get; }

    // Nơi máy chủ đặt các nút thao tác; Bind không xây dựng lại vùng này nên giữ nguyên focus.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FlowLayoutPanel Actions { get; }

    public void Bind(NodeHealth node)
    {
        ArgumentNullException.ThrowIfNull(node);
        heading.Text = $"{node.Device} · {node.Model}";
        string rate = node.RateHz is double hz ? $"{hz:0.0} Hz" : "Chưa có số đo";
        link.Text = $"{node.Room ?? "Chưa gán phòng"} · Tốc độ liên kết: {rate}";
        string state = node.Retired ? "Đã ngừng"
            : node.Pending ? "Đang chuyển phòng"
            : node.Room is null ? "Chưa đăng ký"
            : "Khóa SHA-256";
        counters.Text = $"Lượt gửi: {node.Uploads} · Lỗi: {node.Errors} · {state}";
        Freshness.SetStatus(node.SeenUtc is DateTimeOffset seen
            ? $"Cập nhật {seen.ToLocalTime():dd/MM HH:mm:ss}"
            : "Chưa có dữ liệu", CsiTone.Neutral);
        AccessibleName = $"{node.Device} · {node.Model}";
        AccessibleDescription = $"{link.Text}. {counters.Text}";
    }

    private bool showingRadio;

    internal void ShowRadio(NodeHealth node, FleetRadio.Receiver? sample)
    {
        if (sample == null)
        {
            if (showingRadio) Bind(node);
            showingRadio = false;
            return;
        }
        showingRadio = true;
        var rate = sample.Rate is double hz ? $"{hz:0.0} gói/s" : "Đang đo";
        var signal = sample.Rssi is double dbm ? $" · {dbm:0.0} dBm" : "";
        link.Text = $"{node.Room} · {rate}{signal}";
        counters.Text = $"Máy chủ: {node.Uploads} lượt gửi · {node.Errors} lỗi";
        AccessibleDescription = $"{link.Text}. {counters.Text}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            headingFont.Dispose();
            bodyFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
