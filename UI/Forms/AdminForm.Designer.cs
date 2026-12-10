// Dat vi tri, mau sac, bo loc tim kiem, bang yeu cau va nut phe duyet cho man hinh AdminForm.
// Ho tro tu dong co gian theo DPI (PerMonitorV2) va nut Quay lai/Dang xuat o phia tren ben phai.
#nullable enable
namespace HospitalUsers.Forms;

partial class AdminForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    // InitializeComponent tao cac dieu khien loc; ApplyFilter va SyncSelectedUserDetails su dung chung.
    private Label lblTongQuan = null!;
    private TableLayoutPanel tblFilters = null!;
    private TextBox txtTimKiem = null!;
    private ComboBox cboLocKhoa = null!;
    private ComboBox cboLocVaiTro = null!;
    private Button btnDangXuat = null!;
    private Panel pnlBody = null!;
    private DataGridView grdYeuCauChoDuyet = null!;
    private DataGridViewTextBoxColumn colUserId = null!;
    private DataGridViewTextBoxColumn colStaffId = null!;
    private DataGridViewTextBoxColumn colName = null!;
    private DataGridViewTextBoxColumn colEmail = null!;
    private DataGridViewTextBoxColumn colDepartment = null!;
    private DataGridViewTextBoxColumn colRequestedRole = null!;
    private DataGridViewTextBoxColumn colCreatedAt = null!;
    private Panel pnlBottom = null!;
    // InitializeComponent bo tri vung chi tiet, SyncSelectedUserDetails cap nhat noi dung.
    private Panel pnlDetailCard = null!;
    private Label lblChiTietHoSo = null!;
    private Label lblRole = null!;
    private ComboBox cboCapVaiTro = null!;
    private Button btnTaiLai = null!;
    private Button btnDuyet = null!;
    private Button btnTuChoi = null!;
    private Label lblThongBao = null!;

    // Giai phong container components khi dong form.
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    // Khoi tao bo cuc quan tri tai khoan ket hop bo loc, chi tiet ho so va nut dieu khien co gian theo DPI.
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        lblPageTitle = new Label();
        btnDangXuat = new Button();
        lblPageSubtitle = new Label();
        lblTongQuan = new Label();
        tblFilters = new TableLayoutPanel();
        txtTimKiem = new TextBox();
        cboLocKhoa = new ComboBox();
        cboLocVaiTro = new ComboBox();
        pnlBody = new Panel();
        grdYeuCauChoDuyet = new DataGridView();
        colUserId = new DataGridViewTextBoxColumn();
        colStaffId = new DataGridViewTextBoxColumn();
        colName = new DataGridViewTextBoxColumn();
        colEmail = new DataGridViewTextBoxColumn();
        colDepartment = new DataGridViewTextBoxColumn();
        colRequestedRole = new DataGridViewTextBoxColumn();
        colCreatedAt = new DataGridViewTextBoxColumn();
        pnlBottom = new Panel();
        pnlDetailCard = new Panel();
        lblChiTietHoSo = new Label();
        lblRole = new Label();
        cboCapVaiTro = new ComboBox();
        btnTaiLai = new Button();
        btnDuyet = new Button();
        btnTuChoi = new Button();
        lblThongBao = new Label();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        tblFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grdYeuCauChoDuyet).BeginInit();
        pnlBottom.SuspendLayout();
        pnlDetailCard.SuspendLayout();
        SuspendLayout();

        // Phan dau trang: tieu de, nut Quay lai/Dang xuat, tong quan so lieu va thanh loc nhanh.
        pnlHeader.BackColor = Color.White;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Location = new Point(0, 0);
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 166);

        lblPageTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = new Font("Segoe UI", 22F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPageTitle.Location = new Point(40, 18);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(600, 44);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Quản trị tài khoản";

        btnDangXuat.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnDangXuat.BackColor = Color.White;
        btnDangXuat.Cursor = Cursors.Hand;
        btnDangXuat.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnDangXuat.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnDangXuat.FlatStyle = FlatStyle.Flat;
        btnDangXuat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDangXuat.ForeColor = Color.FromArgb(60, 74, 94);
        btnDangXuat.Location = new Point(660, 20);
        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Size = new Size(140, 40);
        btnDangXuat.TabIndex = 8;
        btnDangXuat.Text = "Quay lại";
        btnDangXuat.UseVisualStyleBackColor = false;

        lblPageSubtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = new Font("Segoe UI", 9.75F, FontStyle.Regular);
        lblPageSubtitle.ForeColor = Color.FromArgb(104, 123, 150);
        lblPageSubtitle.Location = new Point(40, 64);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(760, 24);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Xét duyệt hồ sơ nhân viên y tế theo đúng vai trò đã đăng ký.";

        lblTongQuan.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblTongQuan.AutoEllipsis = true;
        lblTongQuan.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblTongQuan.ForeColor = Color.FromArgb(0, 108, 239);
        lblTongQuan.Location = new Point(40, 90);
        lblTongQuan.Name = "lblTongQuan";
        lblTongQuan.Size = new Size(760, 24);
        lblTongQuan.TabStop = false;
        lblTongQuan.Text = "Tổng chờ duyệt: 0";

        tblFilters.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        tblFilters.ColumnCount = 3;
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        tblFilters.Location = new Point(40, 120);
        tblFilters.Name = "tblFilters";
        tblFilters.RowCount = 1;
        tblFilters.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        tblFilters.Size = new Size(760, 36);

        txtTimKiem.BackColor = Color.FromArgb(250, 252, 255);
        txtTimKiem.BorderStyle = BorderStyle.FixedSingle;
        txtTimKiem.Dock = DockStyle.Fill;
        txtTimKiem.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        txtTimKiem.ForeColor = Color.FromArgb(21, 49, 89);
        txtTimKiem.Margin = new Padding(0, 2, 10, 2);
        txtTimKiem.Name = "txtTimKiem";
        txtTimKiem.PlaceholderText = "Tìm theo Mã NV, Họ tên hoặc Email...";
        txtTimKiem.TabIndex = 0;

        cboLocKhoa.Dock = DockStyle.Fill;
        cboLocKhoa.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocKhoa.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        cboLocKhoa.ForeColor = Color.FromArgb(21, 49, 89);
        cboLocKhoa.Items.Add("Tất cả khoa/phòng");
        cboLocKhoa.Items.AddRange(HospitalUsers.Services.Validation.Departments);
        cboLocKhoa.Margin = new Padding(0, 2, 10, 2);
        cboLocKhoa.Name = "cboLocKhoa";
        cboLocKhoa.SelectedIndex = 0;
        cboLocKhoa.TabIndex = 1;

        cboLocVaiTro.Dock = DockStyle.Fill;
        cboLocVaiTro.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocVaiTro.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        cboLocVaiTro.ForeColor = Color.FromArgb(21, 49, 89);
        cboLocVaiTro.Items.Add("Tất cả vai trò");
        cboLocVaiTro.Items.AddRange(HospitalUsers.Services.Validation.Roles);
        cboLocVaiTro.Margin = new Padding(0, 2, 0, 2);
        cboLocVaiTro.Name = "cboLocVaiTro";
        cboLocVaiTro.SelectedIndex = 0;
        cboLocVaiTro.TabIndex = 2;

        tblFilters.Controls.Add(txtTimKiem, 0, 0);
        tblFilters.Controls.Add(cboLocKhoa, 1, 0);
        tblFilters.Controls.Add(cboLocVaiTro, 2, 0);

        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnDangXuat);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(lblTongQuan);
        pnlHeader.Controls.Add(tblFilters);

        // Bang danh sach yeu cau dang cho duyet tu co gian theo kich thuoc vung than.
        grdYeuCauChoDuyet.AllowUserToAddRows = false;
        grdYeuCauChoDuyet.AllowUserToDeleteRows = false;
        grdYeuCauChoDuyet.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 255);
        grdYeuCauChoDuyet.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdYeuCauChoDuyet.BackgroundColor = Color.White;
        grdYeuCauChoDuyet.BorderStyle = BorderStyle.FixedSingle;
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.ColumnHeadersHeight = 40;
        grdYeuCauChoDuyet.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionBackColor = Color.FromArgb(221, 237, 255);
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.Dock = DockStyle.Fill;
        grdYeuCauChoDuyet.EnableHeadersVisualStyles = false;
        grdYeuCauChoDuyet.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        grdYeuCauChoDuyet.ForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.Location = new Point(40, 8);
        grdYeuCauChoDuyet.MultiSelect = false;
        grdYeuCauChoDuyet.Name = "grdYeuCauChoDuyet";
        grdYeuCauChoDuyet.ReadOnly = true;
        grdYeuCauChoDuyet.RowHeadersVisible = false;
        grdYeuCauChoDuyet.RowTemplate.Height = 36;
        grdYeuCauChoDuyet.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grdYeuCauChoDuyet.Size = new Size(760, 350);
        grdYeuCauChoDuyet.TabIndex = 3;

        colUserId.Name = "UserId";
        colUserId.HeaderText = "ID";
        colUserId.Visible = false;
        colStaffId.Name = "StaffId";
        colStaffId.HeaderText = "Mã NV";
        colStaffId.FillWeight = 85;
        colName.Name = "Name";
        colName.HeaderText = "Họ và tên";
        colName.FillWeight = 120;
        colEmail.Name = "Email";
        colEmail.HeaderText = "Email";
        colEmail.FillWeight = 135;
        colDepartment.Name = "Department";
        colDepartment.HeaderText = "Khoa";
        colDepartment.FillWeight = 95;
        colRequestedRole.Name = "RequestedRole";
        colRequestedRole.HeaderText = "Vai trò";
        colRequestedRole.FillWeight = 80;
        colCreatedAt.Name = "CreatedAt";
        colCreatedAt.HeaderText = "Ngày ĐK";
        colCreatedAt.FillWeight = 78;
        grdYeuCauChoDuyet.Columns.AddRange(colUserId, colStaffId, colName, colEmail, colDepartment, colRequestedRole, colCreatedAt);

        pnlBody.BackColor = Color.White;
        pnlBody.Controls.Add(grdYeuCauChoDuyet);
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Location = new Point(0, 166);
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(40, 8, 40, 8);
        pnlBody.Size = new Size(840, 366);

        // Phan chan trang: the tom tat ho so dang chon, chon vai tro cap, cum nut hanh dong va nhan thong bao.
        pnlDetailCard.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnlDetailCard.BackColor = Color.FromArgb(245, 249, 255);
        pnlDetailCard.Location = new Point(40, 6);
        pnlDetailCard.Name = "pnlDetailCard";
        pnlDetailCard.Padding = new Padding(12, 6, 12, 6);
        pnlDetailCard.Size = new Size(760, 48);
        pnlDetailCard.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(214, 229, 247));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlDetailCard.Width - 1, pnlDetailCard.Height - 1);
        };

        lblChiTietHoSo.AutoEllipsis = true;
        lblChiTietHoSo.Dock = DockStyle.Fill;
        lblChiTietHoSo.Font = new Font("Segoe UI", 9.25F, FontStyle.Regular);
        lblChiTietHoSo.ForeColor = Color.FromArgb(21, 49, 89);
        lblChiTietHoSo.Name = "lblChiTietHoSo";
        lblChiTietHoSo.TabStop = false;
        lblChiTietHoSo.Text = "Chọn một dòng trong danh sách để xem chi tiết hồ sơ và cam kết bảo mật.";
        lblChiTietHoSo.TextAlign = ContentAlignment.MiddleLeft;
        pnlDetailCard.Controls.Add(lblChiTietHoSo);

        lblRole.AutoSize = true;
        lblRole.Font = new Font("Segoe UI", 9.75F, FontStyle.Bold);
        lblRole.ForeColor = Color.FromArgb(21, 49, 89);
        lblRole.Location = new Point(40, 62);
        lblRole.Name = "lblRole";
        lblRole.Size = new Size(340, 22);
        lblRole.TabStop = false;
        lblRole.Text = "Cấp vai trò (phải khớp với vai trò đã đề nghị)";

        cboCapVaiTro.DropDownStyle = ComboBoxStyle.DropDownList;
        cboCapVaiTro.Font = new Font("Segoe UI", 10.5F, FontStyle.Regular);
        cboCapVaiTro.ForeColor = Color.FromArgb(21, 49, 89);
        cboCapVaiTro.Items.AddRange(HospitalUsers.Services.Validation.Roles);
        cboCapVaiTro.Location = new Point(40, 92);
        cboCapVaiTro.Name = "cboCapVaiTro";
        cboCapVaiTro.SelectedIndex = 0;
        cboCapVaiTro.Size = new Size(216, 36);
        cboCapVaiTro.TabIndex = 4;

        btnTaiLai.BackColor = Color.White;
        btnTaiLai.Cursor = Cursors.Hand;
        btnTaiLai.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnTaiLai.FlatAppearance.BorderSize = 1;
        btnTaiLai.FlatStyle = FlatStyle.Flat;
        btnTaiLai.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnTaiLai.ForeColor = Color.FromArgb(0, 108, 239);
        btnTaiLai.Location = new Point(276, 88);
        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Size = new Size(134, 42);
        btnTaiLai.TabIndex = 5;
        btnTaiLai.Text = "Tải lại";
        btnTaiLai.UseVisualStyleBackColor = false;

        btnDuyet.BackColor = Color.FromArgb(0, 108, 239);
        btnDuyet.Cursor = Cursors.Hand;
        btnDuyet.FlatAppearance.BorderSize = 0;
        btnDuyet.FlatStyle = FlatStyle.Flat;
        btnDuyet.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDuyet.ForeColor = Color.White;
        btnDuyet.Location = new Point(428, 88);
        btnDuyet.Name = "btnDuyet";
        btnDuyet.Size = new Size(156, 42);
        btnDuyet.TabIndex = 6;
        btnDuyet.Text = "Duyệt";
        btnDuyet.UseVisualStyleBackColor = false;

        btnTuChoi.BackColor = Color.White;
        btnTuChoi.Cursor = Cursors.Hand;
        btnTuChoi.FlatAppearance.BorderColor = Color.FromArgb(236, 197, 202);
        btnTuChoi.FlatAppearance.BorderSize = 1;
        btnTuChoi.FlatStyle = FlatStyle.Flat;
        btnTuChoi.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnTuChoi.ForeColor = Color.FromArgb(184, 48, 62);
        btnTuChoi.Location = new Point(602, 88);
        btnTuChoi.Name = "btnTuChoi";
        btnTuChoi.Size = new Size(156, 42);
        btnTuChoi.TabIndex = 7;
        btnTuChoi.Text = "Từ chối";
        btnTuChoi.UseVisualStyleBackColor = false;

        lblThongBao.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblThongBao.AutoEllipsis = true;
        lblThongBao.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(184, 48, 62);
        lblThongBao.Location = new Point(40, 138);
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Size = new Size(760, 42);
        lblThongBao.TabStop = false;
        lblThongBao.Text = "";

        pnlBottom.BackColor = Color.White;
        pnlBottom.Controls.Add(pnlDetailCard);
        pnlBottom.Controls.Add(lblRole);
        pnlBottom.Controls.Add(cboCapVaiTro);
        pnlBottom.Controls.Add(btnTaiLai);
        pnlBottom.Controls.Add(btnDuyet);
        pnlBottom.Controls.Add(btnTuChoi);
        pnlBottom.Controls.Add(lblThongBao);
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Location = new Point(0, 532);
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 188);

        // Thu tu Add: Fill truoc, sau do Bottom va Top de bo cuc Dock khong de len nhau.
        Content.Controls.Add(pnlBody);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AcceptButton = btnTaiLai;
        CancelButton = btnDangXuat;
        Text = "Quản trị phê duyệt | Quản lý người dùng";
        Name = "AdminForm";

        pnlDetailCard.ResumeLayout(false);
        pnlBottom.ResumeLayout(false);
        pnlBottom.PerformLayout();
        ((System.ComponentModel.ISupportInitialize)grdYeuCauChoDuyet).EndInit();
        pnlBody.ResumeLayout(false);
        tblFilters.ResumeLayout(false);
        tblFilters.PerformLayout();
        pnlHeader.ResumeLayout(false);
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}
