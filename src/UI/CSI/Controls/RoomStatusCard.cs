using System.ComponentModel;
using Hospital.Csi;

namespace HospitalUsers.Forms.CsiControls;

// Thẻ trạng thái phòng: tiêu đề, độ tươi dữ liệu, lời nhắc phạm vi và dòng thời gian.
internal sealed class RoomStatusCard : CsiCard
{
    private readonly Font headingFont = CsiDesign.Heading();
    private readonly Font bodyFont = CsiDesign.Body();
    private readonly Label heading;
    private readonly Label disclaimer;
    private readonly Label shift;
    private readonly ActivityTimeline timeline;

    public RoomStatusCard()
    {
        heading = AddLabel("", headingFont, CsiDesign.Navy);
        Freshness = new StatusIndicator();
        Controls.Add(Freshness);
        disclaimer = AddLabel(CsiDesign.RoomDisclaimer, bodyFont, CsiDesign.Muted);
        shift = AddLabel("", bodyFont, CsiDesign.Teal);
        timeline = new ActivityTimeline();
        Controls.Add(timeline);
        Actions = new TransparentFlowPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        Controls.Add(Actions);
        AccessibleName = "Thẻ phòng";
    }

    // Độ tươi do máy chủ điều khiển khi làm mới; thẻ chỉ hiển thị trạng thái được giao.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public StatusIndicator Freshness { get; }

    // Nơi máy chủ đặt các nút thao tác; Bind không xây dựng lại vùng này nên giữ nguyên focus.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FlowLayoutPanel Actions { get; }

    public void Bind(RoomSummary room)
    {
        ArgumentNullException.ThrowIfNull(room);
        heading.Text = $"Phòng {room.Room}";
        shift.Text = $"Lịch sử ca {room.FromUtc.ToLocalTime():HH:mm} – {room.UntilUtc.ToLocalTime():HH:mm}";
        timeline.SetHistory(room.History);
        var latest = room.History.FirstOrDefault();
        if (latest is null)
        {
            Freshness.SetStatus("Chưa có dữ liệu", CsiTone.Neutral);
        }
        else
        {
            // Thẻ không biết độ trễ vận chuyển nên không tự kết luận dữ liệu còn tươi hay đã cũ;
            // máy chủ biết elapsed sẽ gọi Freshness.SetStatus với SyncStatus.Live sau Bind.
            Freshness.SetStatus($"Mẫu gần nhất {latest.EffectiveUtc.ToLocalTime():dd/MM HH:mm:ss}", CsiTone.Neutral);
        }
        AccessibleName = $"Phòng {room.Room}";
        AccessibleDescription = $"{CsiDesign.StateText(latest?.State)}. {CsiDesign.RoomDisclaimer}";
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
