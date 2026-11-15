using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class MainForm : AppForm
{
    private readonly User? currentUser;
    private readonly IAdminService? adminService;
    private readonly IMonitoringService monitoringService;
    private bool breakGlassActive;

    public MainForm()
    {
        monitoringService = new SimulatedMonitoringService();
        InitializeComponent();
        btnDangXuat.Click += (_, _) => Close();
        btnQuanTri.Click += (_, _) => OpenAdmin();
        btnLamMoiSuKien.Click += async (_, _) => await LoadEventsAsync();
        btnXacNhanCanhBao.Click += async (_, _) => await AcknowledgeSelectedAsync();
        btnTruyCapKhanCap.Click += async (_, _) => await ToggleBreakGlassAsync();
        Resize += (_, _) => ApplyResponsiveLayout();
    }

    public MainForm(User user, IAdminService? service = null, IMonitoringService? monitoring = null) : this()
    {
        currentUser = user;
        adminService = service;
        monitoringService = monitoring ?? new SimulatedMonitoringService();

        lblGreeting.Text = "Xin chào, " + user.FullName;
        string requestedRoleLabel = FormatRole(user.RequestedRole);
        string statusText = user.IsAdmin
            ? "Quản trị viên hệ thống"
            : user.ApprovalStatus == "APPROVED"
                ? "Đã duyệt: " + FormatRole(user.ApprovedRole)
                : user.ApprovalStatus == "REJECTED"
                    ? "Đã từ chối phê duyệt"
                    : "Đang chờ admin duyệt";

        Label[] values = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
        string[] data =
        [
            user.StaffId,
            user.Email,
            user.Phone ?? "Chưa cập nhật",
            user.Department ?? "Không thuộc khoa",
            requestedRoleLabel,
            statusText,
            user.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
            user.LastLogin?.ToString("dd/MM/yyyy HH:mm") ?? "Chưa có"
        ];
        for (int i = 0; i < values.Length; i++) values[i].Text = data[i];

        bool authorized = user.IsAdmin || user.ApprovalStatus == "APPROVED";
        lblValue5.ForeColor = authorized ? Color.FromArgb(24, 114, 76) : Color.FromArgb(169, 110, 22);

        lblAccessNotice.Text = user.IsAdmin
            ? "Tài khoản Quản trị viên: Có toàn quyền phê duyệt yêu cầu nhân sự và giám sát cảnh báo toàn viện."
            : user.ApprovalStatus == "APPROVED"
                ? $"Vai trò {FormatRole(user.ApprovedRole)} đã kích hoạt. Phạm vi mặc định: {user.Department ?? "Toàn viện"}."
                : "Quyền truy cập luồng dữ liệu bệnh nhân và cảm biến WiFi CSI chưa được cấp. Vui lòng chờ Admin phê duyệt.";

        btnQuanTri.Visible = user.IsAdmin;
        btnQuanTri.TabStop = user.IsAdmin;

        // Chỉ bật TabStop và tương tác luồng CSI cho tài khoản đã duyệt hoặc Admin (giữ nguyên Tab-order cho PENDING)
        pnlMonitoring.Visible = authorized;
        btnLamMoiSuKien.Enabled = btnLamMoiSuKien.TabStop = authorized;
        btnXacNhanCanhBao.Enabled = btnXacNhanCanhBao.TabStop = authorized;
        bool canBreakGlass = !user.IsAdmin && user.ApprovalStatus == "APPROVED" && user.ApprovedRole is "Doctor" or "Nurse";
        btnTruyCapKhanCap.Visible = canBreakGlass;
        btnTruyCapKhanCap.Enabled = btnTruyCapKhanCap.TabStop = canBreakGlass;

        ApplyResponsiveLayout();
        if (authorized)
            Shown += async (_, _) => await LoadEventsAsync();
    }

    private async Task LoadEventsAsync()
    {
        if (currentUser is null) return;
        btnLamMoiSuKien.Enabled = false;
        var events = await monitoringService.GetLatestEventsAsync(currentUser, breakGlassActive);
        grdSuKienPhong.Rows.Clear();

        int fallCount = 0;
        foreach (var ev in events)
        {
            if (ev.EventType == "possible-fall" && !ev.Acknowledged) fallCount++;
            string typeLabel = ev.EventType switch
            {
                "possible-fall" => "CẢNH BÁO TÉ NGÃ",
                "sensor-offline" => "Mất kết nối cảm biến",
                "normal-motion" => "Chuyển động bình thường",
                _ => ev.EventType
            };
            string stateLabel = ev.Acknowledged ? $"Đã tiếp nhận ({ev.AcknowledgedBy})" : "Chưa xử lý";
            int rowIndex = grdSuKienPhong.Rows.Add(
                ev.EventId,
                ev.RoomId,
                ev.Department,
                typeLabel,
                $"{ev.Confidence:P0}",
                ev.OccurredAt.LocalDateTime.ToString("HH:mm:ss dd/MM"),
                stateLabel);

            if (ev.EventType == "possible-fall" && !ev.Acknowledged)
            {
                grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.BackColor = Color.FromArgb(255, 236, 238);
                grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.ForeColor = Red;
                grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            }
        }

        lblMonitoringSummary.ForeColor = fallCount > 0 ? Red : Color.FromArgb(24, 114, 76);
        lblMonitoringSummary.Text = fallCount > 0
            ? $"Cảnh báo khẩn: Phát hiện {fallCount} sự kiện nghi ngờ té ngã chưa tiếp nhận!"
            : $"Hệ thống ổn định • Đang hiển thị {events.Count} bản ghi cảm biến WiFi CSI.";
        btnLamMoiSuKien.Enabled = true;
    }

    private async Task AcknowledgeSelectedAsync()
    {
        if (currentUser is null || grdSuKienPhong.CurrentRow is null) return;
        string eventId = Convert.ToString(grdSuKienPhong.CurrentRow.Cells["colEventId"].Value) ?? "";
        string roomId = Convert.ToString(grdSuKienPhong.CurrentRow.Cells["colRoomId"].Value) ?? "";
        if (string.IsNullOrEmpty(eventId)) return;

        if (MessageBox.Show(this, $"Xác nhận đã tiếp nhận kiểm tra sự kiện tại {roomId} ({eventId})?",
                "Xác nhận tiếp nhận cảnh báo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (await monitoringService.AcknowledgeEventAsync(eventId, currentUser))
            await LoadEventsAsync();
    }

    private async Task ToggleBreakGlassAsync()
    {
        if (currentUser is null) return;
        if (!breakGlassActive)
        {
            var confirm = MessageBox.Show(this,
                "Kích hoạt chế độ Truy cập khẩn cấp (Break-glass) sẽ mở rộng phạm vi xem cảnh báo sang các khoa khác và ghi nhận vào nhật ký kiểm toán.\n\nBạn có chắc chắn muốn kích hoạt?",
                "Cảnh báo kiểm toán Break-glass", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;
            breakGlassActive = true;
            btnTruyCapKhanCap.Text = "Tắt Break-glass";
            btnTruyCapKhanCap.BackColor = Red;
            btnTruyCapKhanCap.ForeColor = Color.White;
        }
        else
        {
            breakGlassActive = false;
            btnTruyCapKhanCap.Text = "Truy cập khẩn cấp";
            btnTruyCapKhanCap.BackColor = Color.White;
            btnTruyCapKhanCap.ForeColor = Red;
        }
        await LoadEventsAsync();
    }

    private void OpenAdmin()
    {
        if (currentUser is not { IsAdmin: true }) return;
        using var form = new AdminForm(currentUser, adminService ?? new AdminService(new UserRepository(
            () => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "")));
        form.ShowDialog(this);
    }

    private void ApplyResponsiveLayout()
    {
        bool compact = ClientSize.Width < 800;
        pnlSidebar.Visible = !compact;
        Content.Location = compact ? new Point(12, 12) : new Point(340, 24);
        Content.Size = compact
            ? new Size(Math.Max(320, ClientSize.Width - 24), Math.Max(400, ClientSize.Height - 24))
            : new Size(Math.Max(420, ClientSize.Width - 364), Math.Max(400, ClientSize.Height - 48));

        int innerWidth = Math.Max(300, Content.ClientSize.Width - 96);
        lblPageTitle.Width = lblPageSubtitle.Width = lblGreeting.Width = lblAccessNotice.Width = innerWidth;
        pnlMonitoring.Width = innerWidth;
        grdSuKienPhong.Width = Math.Max(280, innerWidth - 24);

        int valueX = compact ? 190 : 362;
        int valueW = Math.Max(140, innerWidth - (valueX - 48));
        Label[] fields = [lblField0, lblField1, lblField2, lblField3, lblField4, lblField5, lblField6, lblField7];
        Label[] values = [lblValue0, lblValue1, lblValue2, lblValue3, lblValue4, lblValue5, lblValue6, lblValue7];
        for (int i = 0; i < fields.Length; i++)
        {
            fields[i].Width = valueX - 56;
            values[i].Location = new Point(valueX, values[i].Top);
            values[i].Width = valueW;
        }
    }

    private static string FormatRole(string? role) => role switch
    {
        "Doctor" => "Bác sĩ",
        "Nurse" => "Điều dưỡng",
        "Edge_Engineer" => "Kỹ sư hệ thống",
        _ => "Chưa chọn"
    };
}