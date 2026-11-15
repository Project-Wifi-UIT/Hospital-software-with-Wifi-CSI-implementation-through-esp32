#nullable enable
namespace HospitalUsers.Forms;

partial class AdminForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblTongQuan = null!;
    private TextBox txtTimKiem = null!;
    private ComboBox cboLocKhoa = null!;
    private ComboBox cboLocVaiTro = null!;
    private DataGridView grdYeuCauChoDuyet = null!;
    private DataGridViewTextBoxColumn colUserId = null!;
    private DataGridViewTextBoxColumn colStaffId = null!;
    private DataGridViewTextBoxColumn colName = null!;
    private DataGridViewTextBoxColumn colEmail = null!;
    private DataGridViewTextBoxColumn colDepartment = null!;
    private DataGridViewTextBoxColumn colRequestedRole = null!;
    private DataGridViewTextBoxColumn colCreatedAt = null!;
    private Label lblChiTietHoSo = null!;
    private Label lblRole = null!;
    private ComboBox cboCapVaiTro = null!;
    private Button btnTaiLai = null!;
    private Button btnDuyet = null!;
    private Button btnTuChoi = null!;
    private Label lblThongBao = null!;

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
            Size = new Size(710, 48),
            Font = new Font("Segoe UI", 24F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Quản trị phê duyệt tài khoản",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPageTitle);

        lblPageSubtitle = new Label
        {
            Name = "lblPageSubtitle",
            Location = new Point(48, 80),
            Size = new Size(710, 26),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(104, 123, 150),
            Text = "Xét duyệt hồ sơ nhân viên y tế và kỹ sư hệ thống theo đúng vai trò đề nghị.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblPageSubtitle);

        lblTongQuan = new Label
        {
            Name = "lblTongQuan",
            Location = new Point(48, 114),
            Size = new Size(710, 26),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(0, 108, 239),
            Text = "Tổng chờ duyệt: 0",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblTongQuan);

        txtTimKiem = new TextBox
        {
            Name = "txtTimKiem",
            Location = new Point(48, 148),
            Size = new Size(310, 32),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(250, 252, 255),
            PlaceholderText = "Tìm theo Mã NV, Họ tên hoặc Email...",
            TabIndex = 5
        };
        Content.Controls.Add(txtTimKiem);

        cboLocKhoa = new ComboBox
        {
            Name = "cboLocKhoa",
            Location = new Point(370, 148),
            Size = new Size(190, 32),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            DropDownStyle = ComboBoxStyle.DropDownList,
            TabIndex = 6
        };
        cboLocKhoa.Items.Add("Tất cả khoa/phòng");
        cboLocKhoa.Items.AddRange(HospitalUsers.Services.Validation.Departments);
        cboLocKhoa.SelectedIndex = 0;
        Content.Controls.Add(cboLocKhoa);

        cboLocVaiTro = new ComboBox
        {
            Name = "cboLocVaiTro",
            Location = new Point(572, 148),
            Size = new Size(186, 32),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            DropDownStyle = ComboBoxStyle.DropDownList,
            TabIndex = 7
        };
        cboLocVaiTro.Items.Add("Tất cả vai trò");
        cboLocVaiTro.Items.AddRange(HospitalUsers.Services.Validation.Roles);
        cboLocVaiTro.SelectedIndex = 0;
        Content.Controls.Add(cboLocVaiTro);

        grdYeuCauChoDuyet = new DataGridView
        {
            Name = "grdYeuCauChoDuyet",
            Location = new Point(48, 192),
            Size = new Size(710, 300),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            TabIndex = 0,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            EnableHeadersVisualStyles = false,
            ColumnHeadersHeight = 40,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        };
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        grdYeuCauChoDuyet.RowTemplate.Height = 36;
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionBackColor = Color.FromArgb(221, 237, 255);
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 255);
        Content.Controls.Add(grdYeuCauChoDuyet);

        colUserId = new DataGridViewTextBoxColumn { Name = "UserId", HeaderText = "ID", Visible = false };
        colStaffId = new DataGridViewTextBoxColumn { Name = "StaffId", HeaderText = "Mã nhân viên" };
        colName = new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Họ và tên" };
        colEmail = new DataGridViewTextBoxColumn { Name = "Email", HeaderText = "Email" };
        colDepartment = new DataGridViewTextBoxColumn { Name = "Department", HeaderText = "Khoa" };
        colRequestedRole = new DataGridViewTextBoxColumn { Name = "RequestedRole", HeaderText = "Vai trò đề nghị" };
        colCreatedAt = new DataGridViewTextBoxColumn { Name = "CreatedAt", HeaderText = "Ngày đăng ký", FillWeight = 75 };
        grdYeuCauChoDuyet.Columns.AddRange(colUserId, colStaffId, colName, colEmail, colDepartment, colRequestedRole, colCreatedAt);

        lblChiTietHoSo = new Label
        {
            Name = "lblChiTietHoSo",
            Location = new Point(48, 502),
            Size = new Size(710, 42),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            BackColor = Color.FromArgb(245, 249, 255),
            Padding = new Padding(8, 4, 8, 4),
            Text = "Chọn một dòng trong danh sách để xem chi tiết hồ sơ.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblChiTietHoSo);

        lblRole = new Label
        {
            Name = "lblRole",
            Location = new Point(48, 554),
            Size = new Size(710, 26),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 49, 89),
            Text = "Cấp vai trò (phải khớp với vai trò nhân viên đã đề nghị)",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblRole);

        cboCapVaiTro = new ComboBox
        {
            Name = "cboCapVaiTro",
            Location = new Point(48, 586),
            Size = new Size(210, 34),
            Font = new Font("Segoe UI", 11F, FontStyle.Regular),
            ForeColor = Color.FromArgb(21, 49, 89),
            TabIndex = 1,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        cboCapVaiTro.Items.AddRange(new object[] { "Doctor", "Nurse", "Edge_Engineer" });
        cboCapVaiTro.SelectedIndex = 0;
        Content.Controls.Add(cboCapVaiTro);

        btnTaiLai = new Button
        {
            Name = "btnTaiLai",
            Location = new Point(280, 582),
            Size = new Size(128, 44),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Tải lại",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(0, 108, 239),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabIndex = 2
        };
        btnTaiLai.FlatAppearance.BorderSize = 1;
        btnTaiLai.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        Content.Controls.Add(btnTaiLai);

        btnDuyet = new Button
        {
            Name = "btnDuyet",
            Location = new Point(426, 582),
            Size = new Size(155, 44),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Duyệt",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 108, 239),
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabIndex = 3
        };
        btnDuyet.FlatAppearance.BorderSize = 0;
        Content.Controls.Add(btnDuyet);

        btnTuChoi = new Button
        {
            Name = "btnTuChoi",
            Location = new Point(599, 582),
            Size = new Size(159, 44),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Từ chối",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(0, 108, 239),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabIndex = 4
        };
        btnTuChoi.FlatAppearance.BorderSize = 1;
        btnTuChoi.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        Content.Controls.Add(btnTuChoi);

        lblThongBao = new Label
        {
            Name = "lblThongBao",
            Location = new Point(48, 640),
            Size = new Size(710, 56),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(184, 48, 62),
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblThongBao);

        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(640, 680);
        AcceptButton = btnTaiLai;
        Text = "Quản trị phê duyệt | Quản lý người dùng";
        Name = "AdminForm";
        ResumeLayout(false);
    }
}   