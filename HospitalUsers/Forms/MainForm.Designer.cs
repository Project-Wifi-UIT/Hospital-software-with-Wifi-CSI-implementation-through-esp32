#nullable enable
namespace HospitalUsers.Forms;

partial class MainForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblGreeting = null!;
    private Label lblField0 = null!;
    private Label lblValue0 = null!;
    private Label lblField1 = null!;
    private Label lblValue1 = null!;
    private Label lblField2 = null!;
    private Label lblValue2 = null!;
    private Label lblField3 = null!;
    private Label lblValue3 = null!;
    private Label lblField4 = null!;
    private Label lblValue4 = null!;
    private Label lblField5 = null!;
    private Label lblValue5 = null!;
    private Label lblField6 = null!;
    private Label lblValue6 = null!;
    private Label lblField7 = null!;
    private Label lblValue7 = null!;
    private Label lblAccessNotice = null!;
    private Button btnDangXuat = null!;
    private Button btnQuanTri = null!;
    private Panel pnlMonitoring = null!;
    private Label lblMonitoringTitle = null!;
    private Label lblMonitoringSummary = null!;
    private DataGridView grdSuKienPhong = null!;
    private DataGridViewTextBoxColumn colEventId = null!;
    private DataGridViewTextBoxColumn colRoomId = null!;
    private DataGridViewTextBoxColumn colEventDept = null!;
    private DataGridViewTextBoxColumn colEventType = null!;
    private DataGridViewTextBoxColumn colConfidence = null!;
    private DataGridViewTextBoxColumn colOccurredAt = null!;
    private DataGridViewTextBoxColumn colEventStatus = null!;
    private Button btnLamMoiSuKien = null!;
    private Button btnXacNhanCanhBao = null!;
    private Button btnTruyCapKhanCap = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();

        lblPageTitle = new Label
        {
            Name = "lblPageTitle",
            Location = new Point(48, 28),
            Size = new Size(700, 48),
            Font = new Font("Segoe UI", 24F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Trang chủ & Hồ sơ nhân viên",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPageTitle);

        lblPageSubtitle = new Label
        {
            Name = "lblPageSubtitle",
            Location = new Point(48, 80),
            Size = new Size(700, 28),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(104, 123, 150),
            Text = "Thông tin tài khoản, phân quyền ABAC và giám sát cảnh báo phòng bệnh.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPageSubtitle);

        lblGreeting = new Label
        {
            Name = "lblGreeting",
            Location = new Point(48, 118),
            Size = new Size(710, 44),
            Font = new Font("Segoe UI", 20F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Xin chào",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblGreeting);

        string[] fieldNames =
        [
            "Mã nhân viên", "Email nội bộ", "Số điện thoại", "Khoa / Phòng",
            "Vai trò đề nghị", "Trạng thái phê duyệt", "Ngày tạo (giờ máy chủ)", "Đăng nhập gần nhất"
        ];
        Label[] fieldLabels = new Label[8];
        Label[] valueLabels = new Label[8];

        for (int i = 0; i < 8; i++)
        {
            int y = 172 + i * 36;
            fieldLabels[i] = new Label
            {
                Name = $"lblField{i}",
                Location = new Point(48, y),
                Size = new Size(298, 28),
                Font = new Font("Segoe UI", 10F, FontStyle.Regular),
                ForeColor = Color.FromArgb(104, 123, 150),
                Text = fieldNames[i],
                AutoSize = false,
                TabStop = false
            };
            valueLabels[i] = new Label
            {
                Name = $"lblValue{i}",
                Location = new Point(362, y),
                Size = new Size(396, 28),
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.FromArgb(21, 49, 89),
                Text = "—",
                AutoSize = false,
                TabStop = false
            };
            Content.Controls.Add(fieldLabels[i]);
            Content.Controls.Add(valueLabels[i]);
        }

        lblField0 = fieldLabels[0]; lblValue0 = valueLabels[0];
        lblField1 = fieldLabels[1]; lblValue1 = valueLabels[1];
        lblField2 = fieldLabels[2]; lblValue2 = valueLabels[2];
        lblField3 = fieldLabels[3]; lblValue3 = valueLabels[3];
        lblField4 = fieldLabels[4]; lblValue4 = valueLabels[4];
        lblField5 = fieldLabels[5]; lblValue5 = valueLabels[5];
        lblField6 = fieldLabels[6]; lblValue6 = valueLabels[6];
        lblField7 = fieldLabels[7]; lblValue7 = valueLabels[7];

        lblAccessNotice = new Label
        {
            Name = "lblAccessNotice",
            Location = new Point(48, 468),
            Size = new Size(710, 44),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(104, 123, 150),
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblAccessNotice);

        btnDangXuat = new Button
        {
            Name = "btnDangXuat",
            Location = new Point(48, 520),
            Size = new Size(190, 42),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Đăng xuất",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 108, 239),
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabIndex = 0
        };
        btnDangXuat.FlatAppearance.BorderSize = 0;
        Content.Controls.Add(btnDangXuat);

        btnQuanTri = new Button
        {
            Name = "btnQuanTri",
            Location = new Point(254, 520),
            Size = new Size(230, 42),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Quản trị yêu cầu",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(0, 108, 239),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabIndex = 1,
            Visible = false
        };
        btnQuanTri.FlatAppearance.BorderSize = 1;
        btnQuanTri.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        Content.Controls.Add(btnQuanTri);

        // Khu vực giám sát cảm biến WiFi Sensing (hiển thị cho tài khoản đã duyệt / Admin)
        pnlMonitoring = new Panel
        {
            Name = "pnlMonitoring",
            Location = new Point(48, 578),
            Size = new Size(710, 270),
            BackColor = Color.FromArgb(248, 251, 255),
            BorderStyle = BorderStyle.FixedSingle,
            Visible = false
        };
        Content.Controls.Add(pnlMonitoring);

        lblMonitoringTitle = new Label
        {
            Name = "lblMonitoringTitle",
            Location = new Point(12, 10),
            Size = new Size(420, 26),
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Giám sát sự kiện WiFi Sensing (ESP32 CSI)",
            TabStop = false
        };
        pnlMonitoring.Controls.Add(lblMonitoringTitle);

        lblMonitoringSummary = new Label
        {
            Name = "lblMonitoringSummary",
            Location = new Point(12, 36),
            Size = new Size(680, 22),
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            ForeColor = Color.FromArgb(24, 114, 76),
            Text = "Đang tải dữ liệu giám sát...",
            TabStop = false
        };
        pnlMonitoring.Controls.Add(lblMonitoringSummary);

        grdSuKienPhong = new DataGridView
        {
            Name = "grdSuKienPhong",
            Location = new Point(12, 64),
            Size = new Size(684, 150),
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            EnableHeadersVisualStyles = false,
            TabStop = false
        };
        grdSuKienPhong.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdSuKienPhong.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdSuKienPhong.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        grdSuKienPhong.ColumnHeadersHeight = 32;
        grdSuKienPhong.RowTemplate.Height = 30;
        pnlMonitoring.Controls.Add(grdSuKienPhong);

        colEventId = new DataGridViewTextBoxColumn { Name = "colEventId", HeaderText = "Mã sự kiện", Visible = false };
        colRoomId = new DataGridViewTextBoxColumn { Name = "colRoomId", HeaderText = "Phòng", FillWeight = 70 };
        colEventDept = new DataGridViewTextBoxColumn { Name = "colEventDept", HeaderText = "Khoa", FillWeight = 95 };
        colEventType = new DataGridViewTextBoxColumn { Name = "colEventType", HeaderText = "Sự kiện", FillWeight = 125 };
        colConfidence = new DataGridViewTextBoxColumn { Name = "colConfidence", HeaderText = "Độ tin cậy", FillWeight = 70 };
        colOccurredAt = new DataGridViewTextBoxColumn { Name = "colOccurredAt", HeaderText = "Thời điểm", FillWeight = 95 };
        colEventStatus = new DataGridViewTextBoxColumn { Name = "colEventStatus", HeaderText = "Trạng thái", FillWeight = 115 };
        grdSuKienPhong.Columns.AddRange(colEventId, colRoomId, colEventDept, colEventType, colConfidence, colOccurredAt, colEventStatus);

        btnLamMoiSuKien = new Button
        {
            Name = "btnLamMoiSuKien",
            Location = new Point(12, 222),
            Size = new Size(140, 36),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Text = "Làm mới",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(0, 108, 239),
            Cursor = Cursors.Hand,
            TabIndex = 2,
            TabStop = false
        };
        btnLamMoiSuKien.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        pnlMonitoring.Controls.Add(btnLamMoiSuKien);

        btnXacNhanCanhBao = new Button
        {
            Name = "btnXacNhanCanhBao",
            Location = new Point(164, 222),
            Size = new Size(195, 36),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Text = "Xác nhận tiếp nhận",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 108, 239),
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            TabIndex = 3,
            TabStop = false
        };
        btnXacNhanCanhBao.FlatAppearance.BorderSize = 0;
        pnlMonitoring.Controls.Add(btnXacNhanCanhBao);

        btnTruyCapKhanCap = new Button
        {
            Name = "btnTruyCapKhanCap",
            Location = new Point(516, 222),
            Size = new Size(180, 36),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Text = "Truy cập khẩn cấp",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(184, 48, 62),
            Cursor = Cursors.Hand,
            TabIndex = 4,
            TabStop = false
        };
        btnTruyCapKhanCap.FlatAppearance.BorderColor = Color.FromArgb(184, 48, 62);
        pnlMonitoring.Controls.Add(btnTruyCapKhanCap);

        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(640, 680);
        AcceptButton = btnDangXuat;
        CancelButton = btnDangXuat;
        Text = "Trang chủ | Hệ thống quản lý bệnh viện";
        Name = "MainForm";
        ResumeLayout(false);
    }
}