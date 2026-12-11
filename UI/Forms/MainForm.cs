// Hien thi ho so nhan vien, nut tai lai trang thai duyet, bang giam sat WiFi CSI (ABAC) va chuc nang gui quan sat FHIR cho Bac si.
// v0.9.0 - Admin path API-only: da xoa using HospitalUsers.Data vi khong con su dung UserRepository truc tiep
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class MainForm : AppForm
{
    private User? currentUser;
    private IAdminService? adminService;
    private IAuthService? authService;
    // LoadEventsAsync va AcknowledgeSelectedAsync dung dich vu nay de doc va xac nhan su kien.
    private IMonitoringService monitoringService;
    // ToggleBreakGlassAsync thay doi co nay, LoadEventsAsync truyen no vao truy van.
    private bool breakGlassActive;
    // LoadEventsAsync dung font de danh dau su kien nghi ngo te chua duoc xu ly.
    private Font? fallHighlightFont;

    // Cho phep vung noi dung co gian theo kich thuoc cua so o cac do phan giai khac nhau.
    protected override bool StretchContent => true;

    // Khoi tao form chinh va gan su kien cho cac nut chuc nang.
    private readonly Button handoffs = new() { Text = "Bàn giao ca", Visible = false };

    public MainForm()
    {
        monitoringService = new SimulatedMonitoringService();
        InitializeComponent();
        fallHighlightFont = new Font("Segoe UI", 9F, FontStyle.Bold);
        btnDangXuat.Click += (_, _) => Close();
        btnQuanTri.Click += (_, _) => OpenAdmin();
        btnTaiLai.Click += async (_, _) => await ReloadProfileAsync();
        btnGuiQuanSat.Click += (_, _) => OpenPatientObservation();
        btnImagingStudies.Click += (_, _) => OpenImagingStudies();
        handoffs.Size = btnGuiQuanSat.Size;
        handoffs.Location = btnGuiQuanSat.Location;
        handoffs.Anchor = btnGuiQuanSat.Anchor;
        pnlBottom.Controls.Add(handoffs);
        handoffs.Click += (_, _) =>
        {
            if (authService is not HospitalApiClient api || currentUser is not { ManagedRoom.Length: > 0 } nurse) return;
            using var form = new HandoffForm(api, nurse.ManagedRoom);
            form.ShowDialog(this);
        };
        btnLamMoiSuKien.Click += async (_, _) => await LoadEventsAsync();
        btnXacNhanCanhBao.Click += async (_, _) => await AcknowledgeSelectedAsync();
        btnTruyCapKhanCap.Click += async (_, _) => await ToggleBreakGlassAsync();
    }

    // Khoi tao form chinh voi nguoi dung va cac dich vu quan tri/xac thuc/giam sat tuy chon.
    public MainForm(User user, IAdminService? service = null, IAuthService? authService = null, IMonitoringService? monitoring = null) : this()
    {
        adminService = service;
        this.authService = authService;
        monitoringService = monitoring ?? new SimulatedMonitoringService();
        BindUser(user);
        if (IsAuthorized(user))
            Shown += async (_, _) => await LoadEventsAsync();
    }

    // Can chuan kich thuoc cua so theo vung lam viec hien tai khi mo form.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1240, 880, 860, 620, enlargeOnHiRes: true);
    }

    // Scale chieu cao dong bang su kien WiFi CSI theo DPI hien tai.
    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        ScaleDataGridView(grdSuKienPhong, Math.Max(1f, DeviceDpi / 96f), header96: 34, row96: 32);
    }

    // Xac dinh tai khoan da co quyen truy cap luong du lieu (Admin hoac da duoc duyet).
    private static bool IsAuthorized(User? user) =>
        user is not null && (user.IsAdmin || user.ApprovalStatus == "APPROVED");

    // Xac dinh tai khoan co phai Bac si da duoc duyet hay khong.
    private static bool IsApprovedDoctor(User? user) =>
        user is { IsAdmin: false, ApprovalStatus: "APPROVED", ApprovedRole: "Doctor" };

    // Do du lieu ho so nguoi dung va cap nhat trang thai hien thi cac nut, bang giam sat theo quyen.
    private void BindUser(User user)
    {
        currentUser = user;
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
            string.IsNullOrWhiteSpace(user.Phone) ? "Chưa cập nhật" : user.Phone,
            string.IsNullOrWhiteSpace(user.Department) ? "Không thuộc khoa" : user.Department,
            user.IsAdmin ? "Quản trị viên" : requestedRoleLabel,
            statusText,
            user.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
            user.LastLogin?.ToString("dd/MM/yyyy HH:mm") ?? "Chưa có"
        ];
        for (int i = 0; i < values.Length; i++)
            values[i].Text = data[i];

        bool authorized = IsAuthorized(user);
        lblValue5.ForeColor = authorized
            ? Color.FromArgb(24, 114, 76)
            : user.ApprovalStatus == "REJECTED"
                ? Red
                : Color.FromArgb(169, 110, 22);

        lblAccessNotice.Text = user.IsAdmin
            ? "Tài khoản Quản trị viên: Phê duyệt yêu cầu nhân sự, quản lý phiên và giám sát cảnh báo toàn viện."
            : IsApprovedDoctor(user)
                ? $"Vai trò Bác sĩ đã kích hoạt (Phạm vi mặc định: {user.Department ?? "Toàn viện"}). Có thể gửi quan sát bệnh nhân chuẩn FHIR R4."
                : user.ApprovalStatus == "APPROVED"
                    ? $"Vai trò {FormatRole(user.ApprovedRole)} đã kích hoạt. Phạm vi mặc định: {user.Department ?? "Toàn viện"}" +
                      (string.IsNullOrWhiteSpace(user.ManagedRoom) ? "." : $" • Phòng phụ trách: {user.ManagedRoom}.")
                    : user.ApprovalStatus == "REJECTED"
                        ? "Yêu cầu tài khoản đã bị từ chối. Hãy liên hệ quản trị viên bệnh viện để được hỗ trợ."
                        : "Quyền truy cập luồng dữ liệu bệnh nhân và cảm biến WiFi CSI chưa được cấp. Hãy nhấn \"Tải lại trạng thái\" sau khi Admin duyệt.";

        btnQuanTri.Visible = user.IsAdmin;
        btnQuanTri.TabStop = user.IsAdmin;
        btnGuiQuanSat.Visible = IsApprovedDoctor(user);
        btnGuiQuanSat.TabStop = IsApprovedDoctor(user);
        pnlImagingAction.Visible = btnImagingStudies.TabStop = IsApprovedDoctor(user) && authService is HospitalApiClient;
        handoffs.Visible = authService is HospitalApiClient && user is { IsAdmin: false, ApprovedRole: "Nurse", ApprovalStatus: "APPROVED", ManagedRoom.Length: > 0 };
        handoffs.TabStop = handoffs.Visible;

        // Chi bat TabStop va bang giam sat cho tai khoan da duoc duyet hoac Admin (giu Tab-order khi PENDING).
        pnlMonitoringSpacer.Visible = pnlMonitoring.Visible = authorized;
        btnLamMoiSuKien.Enabled = btnLamMoiSuKien.TabStop = authorized;
        btnXacNhanCanhBao.Enabled = btnXacNhanCanhBao.TabStop = authorized;

        bool canBreakGlass = !user.IsAdmin && user.ApprovalStatus == "APPROVED" && user.ApprovedRole is "Doctor" or "Nurse";
        btnTruyCapKhanCap.Visible = canBreakGlass;
        btnTruyCapKhanCap.Enabled = btnTruyCapKhanCap.TabStop = canBreakGlass;
        if (!canBreakGlass) ResetBreakGlassButton();
        pnlBody.AutoScrollPosition = Point.Empty;
    }

    // Tai danh sach su kien WiFi CSI moi nhat theo khoa cua nguoi dung (hoac toan vien khi bat Break-glass).
    private async Task LoadEventsAsync()
    {
        if (currentUser is null || !IsAuthorized(currentUser)) return;
        btnLamMoiSuKien.Enabled = false;
        try
        {
            // events la danh sach ma LoadEventsAsync dua vao bang va tong ket.
            var events = await monitoringService.GetLatestEventsAsync(currentUser, breakGlassActive);
            grdSuKienPhong.Rows.Clear();

            // fallCount dem cac su kien nghi ngo te chua duoc tiep nhan trong LoadEventsAsync.
            int fallCount = 0;
            foreach (var ev in events)
            {
                if (ev.EventType == "possible-fall" && !ev.Acknowledged) fallCount++;
                // typeLabel va stateLabel la noi dung hien thi cho dong su kien hien tai.
                string typeLabel = ev.EventType switch
                {
                    "possible-fall" => "CẢNH BÁO TÉ NGÃ",
                    "sensor-offline" => "Mất kết nối cảm biến",
                    "normal-motion" => "Chuyển động bình thường",
                    _ => ev.EventType
                };
                string stateLabel = ev.Acknowledged ? $"Đã tiếp nhận ({ev.AcknowledgedBy})" : "Chưa xử lý";
                // rowIndex giup LoadEventsAsync dinh dang dung dong vua them.
                int rowIndex = grdSuKienPhong.Rows.Add(
                    ev.EventId,
                    ev.RoomId,
                    ev.Department,
                    typeLabel,
                    $"{ev.Confidence:P0}",
                    ev.OccurredAt.LocalDateTime.ToString("HH:mm:ss dd/MM"),
                    stateLabel);
                grdSuKienPhong.Rows[rowIndex].Height = grdSuKienPhong.RowTemplate.Height;

                if (ev.EventType == "possible-fall" && !ev.Acknowledged)
                {
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.BackColor = Color.FromArgb(255, 236, 238);
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.ForeColor = Red;
                    grdSuKienPhong.Rows[rowIndex].DefaultCellStyle.Font = fallHighlightFont;
                }
            }

            lblMonitoringSummary.ForeColor = fallCount > 0 ? Red : Green;
            lblMonitoringSummary.Text = fallCount > 0
                ? $"Cảnh báo khẩn: Phát hiện {fallCount} sự kiện nghi ngờ té ngã chưa tiếp nhận!"
                : $"Hệ thống ổn định • Đang hiển thị {events.Count} bản ghi cảm biến WiFi CSI.";
        }
        finally
        {
            btnLamMoiSuKien.Enabled = IsAuthorized(currentUser);
            pnlBody.AutoScrollPosition = Point.Empty;
        }
    }

    // Xac nhan da tiep nhan xu ly su kien dang chon tren bang giam sat.
    private async Task AcknowledgeSelectedAsync()
    {
        if (currentUser is null || grdSuKienPhong.CurrentRow is null) return;
        // AcknowledgeSelectedAsync dung eventId de gui xac nhan va roomId de hoi nguoi dung.
        string eventId = Convert.ToString(grdSuKienPhong.CurrentRow.Cells["colEventId"].Value) ?? "";
        string roomId = Convert.ToString(grdSuKienPhong.CurrentRow.Cells["colRoomId"].Value) ?? "";
        if (string.IsNullOrEmpty(eventId)) return;

        if (MessageBox.Show(this, $"Xác nhận đã tiếp nhận kiểm tra sự kiện tại {roomId} ({eventId})?",
                "Xác nhận tiếp nhận cảnh báo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (await monitoringService.AcknowledgeEventAsync(eventId, currentUser))
            await LoadEventsAsync();
    }

    // Bat/tat che do truy cap khan cap Break-glass de xem canh bao lien khoa (kem canh bao kiem toan).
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
            ResetBreakGlassButton();
        }
        await LoadEventsAsync();
    }

    // Dua nut Break-glass ve trang thai mac dinh.
    private void ResetBreakGlassButton()
    {
        breakGlassActive = false;
        btnTruyCapKhanCap.Text = "Truy cập khẩn cấp";
        btnTruyCapKhanCap.BackColor = Color.White;
        btnTruyCapKhanCap.ForeColor = Red;
    }

    // Tai lai ho so tu API/CSDL de nguoi dung biet ngay khi tai khoan vua duoc admin duyet.
    private async Task ReloadProfileAsync()
    {
        if (currentUser is null) return;
        if (authService is null)
        {
            lblReloadStatus.ForeColor = Color.FromArgb(169, 110, 22);
            lblReloadStatus.Text = "Chế độ ngoại tuyến không thể tải lại từ máy chủ.";
            return;
        }

        btnTaiLai.Enabled = false;
        UseWaitCursor = true;
        lblReloadStatus.ForeColor = Color.FromArgb(88, 102, 122);
        lblReloadStatus.Text = "Đang kiểm tra trạng thái mới nhất...";

        try
        {
            var result = await authService.RefreshProfileAsync(currentUser);
            if (result.Success && result.User is not null)
            {
                BindUser(result.User);
                if (IsAuthorized(result.User))
                    await LoadEventsAsync();

                string summary = IsApprovedDoctor(result.User)
                    ? "Đã duyệt Bác sĩ"
                    : result.User.ApprovalStatus == "APPROVED"
                        ? "Đã duyệt"
                        : result.User.ApprovalStatus == "REJECTED"
                            ? "Đã từ chối"
                            : "Đang chờ duyệt";
                lblReloadStatus.ForeColor = Green;
                lblReloadStatus.Text = $"Đã cập nhật lúc {DateTime.Now:HH:mm:ss} ({summary}).";
            }
            else
            {
                lblReloadStatus.ForeColor = Red;
                lblReloadStatus.Text = result.Message;
            }
        }
        finally
        {
            btnTaiLai.Enabled = true;
            UseWaitCursor = false;
        }
    }

    // Mo cua so quan tri neu nguoi dung hien tai la admin.
    // v0.9.0 - Admin path API-only: khong tao AdminService voi UserRepository truc tiep, chi su dung adminService da inject
    private void OpenAdmin()
    {
        if (currentUser is not { IsAdmin: true }) return;
        if (adminService is null) return;
        using var form = new AdminForm(currentUser, adminService);
        form.ShowDialog(this);
    }

    // Mo cua so gui thong tin va quan sat benh nhan danh cho Bac si da duoc duyet.
    private void OpenPatientObservation()
    {
        if (!IsApprovedDoctor(currentUser)) return;
        var observationService = (authService as IDoctorObservationService)
            ?? (adminService as IDoctorObservationService);
        if (observationService is null) return;

        using var form = new PatientObservationForm(currentUser!, observationService, authService as HospitalApiClient);
        form.ShowDialog(this);
    }

    private void OpenImagingStudies()
    {
        if (!IsApprovedDoctor(currentUser) || authService is not HospitalApiClient api) return;
        using var form = new ImagingStudiesForm(api, ClinicalKeyFile.Choose);
        form.ShowDialog(this);
    }

    // Chuyen ma vai tro noi bo sang ten tieng Viet de hien thi tren giao dien.
    private static string FormatRole(string? role) => role switch
    {
        "Doctor" => "Bác sĩ",
        "Nurse" => "Điều dưỡng",
        _ => "Chưa chọn"
    };
}
