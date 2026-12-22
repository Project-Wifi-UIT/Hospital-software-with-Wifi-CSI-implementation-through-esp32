// Dat vi tri, mau sac, bo loc tim kiem, bang yeu cau va nut phe duyet cho man hinh AdminForm theo Design System HospitalUsers.UI.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class AdminForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Panel pnlHeaderDivider = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblTongQuan = null!;
    private TableLayoutPanel tblFilters = null!;
    private HospitalTextBox boxTimKiem = null!;
    private TextBox txtTimKiem = null!;
    private ComboBox cboLocKhoa = null!;
    private ComboBox cboLocVaiTro = null!;
    private HospitalButton btnDangXuat = null!;
    private Panel pnlBody = null!;
    private HospitalCardPanel pnlTableCard = null!;
    private DataGridView grdYeuCauChoDuyet = null!;
    private DataGridViewTextBoxColumn colUserId = null!;
    private DataGridViewTextBoxColumn colStaffId = null!;
    private DataGridViewTextBoxColumn colName = null!;
    private DataGridViewTextBoxColumn colEmail = null!;
    private DataGridViewTextBoxColumn colDepartment = null!;
    private DataGridViewTextBoxColumn colRequestedRole = null!;
    private DataGridViewTextBoxColumn colCreatedAt = null!;
    private Panel pnlBottom = null!;
    private HospitalCardPanel pnlDetailCard = null!;
    private Label lblChiTietHoSo = null!;
    private Label lblRole = null!;
    private ComboBox cboCapVaiTro = null!;
    private HospitalButton btnTaiLai = null!;
    private HospitalButton btnDuyet = null!;
    private HospitalButton btnTuChoi = null!;
    private Label lblThongBao = null!;

    // Giai phong container components khi dong form.
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        pnlHeaderDivider = new Panel();
        lblPageTitle = new Label();
        btnDangXuat = new HospitalButton();
        lblPageSubtitle = new Label();
        lblTongQuan = new Label();
        tblFilters = new TableLayoutPanel();
        boxTimKiem = new HospitalTextBox();
        cboLocKhoa = new ComboBox();
        cboLocVaiTro = new ComboBox();
        pnlBody = new Panel();
        pnlTableCard = new HospitalCardPanel();
        grdYeuCauChoDuyet = new DataGridView();
        colUserId = new DataGridViewTextBoxColumn();
        colStaffId = new DataGridViewTextBoxColumn();
        colName = new DataGridViewTextBoxColumn();
        colEmail = new DataGridViewTextBoxColumn();
        colDepartment = new DataGridViewTextBoxColumn();
        colRequestedRole = new DataGridViewTextBoxColumn();
        colCreatedAt = new DataGridViewTextBoxColumn();
        pnlBottom = new Panel();
        pnlDetailCard = new HospitalCardPanel();
        lblChiTietHoSo = new Label();
        lblRole = new Label();
        cboCapVaiTro = new ComboBox();
        btnTaiLai = new HospitalButton();
        btnDuyet = new HospitalButton();
        btnTuChoi = new HospitalButton();
        lblThongBao = new Label();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        tblFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlTableCard.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grdYeuCauChoDuyet).BeginInit();
        pnlBottom.SuspendLayout();
        pnlDetailCard.SuspendLayout();
        SuspendLayout();

        Content.BackColor = UiTheme.CanvasBg;

        // Phan dau trang: tieu de, nut Quay lai/Dang xuat, tong quan so lieu va thanh loc nhanh.
        pnlHeader.BackColor = UiTheme.CardBg;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 174);

        lblPageTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = UiTheme.PageTitle;
        lblPageTitle.ForeColor = UiTheme.TextPrimary;
        lblPageTitle.BackColor = Color.Transparent;
        lblPageTitle.Location = new Point(32, 18);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(600, 38);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Phê duyệt tài khoản nhân viên";

        btnDangXuat.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Text = "Quay lại";
        btnDangXuat.Variant = HospitalButtonVariant.Secondary;
        btnDangXuat.IconKind = HospitalIconKind.ArrowLeft;
        btnDangXuat.IconSize = 15;
        btnDangXuat.Location = new Point(668, 18);
        btnDangXuat.Size = new Size(140, 38);
        btnDangXuat.TabIndex = 8;

        lblPageSubtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = UiTheme.Body;
        lblPageSubtitle.ForeColor = UiTheme.TextSecondary;
        lblPageSubtitle.BackColor = Color.Transparent;
        lblPageSubtitle.Location = new Point(32, 60);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(776, 22);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Xét duyệt hồ sơ nhân viên y tế theo đúng vai trò đã đăng ký.";

        lblTongQuan.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblTongQuan.AutoEllipsis = true;
        lblTongQuan.Font = UiTheme.LabelBold;
        lblTongQuan.ForeColor = UiTheme.Primary;
        lblTongQuan.BackColor = Color.Transparent;
        lblTongQuan.Location = new Point(32, 88);
        lblTongQuan.Name = "lblTongQuan";
        lblTongQuan.Size = new Size(776, 22);
        lblTongQuan.TabStop = false;
        lblTongQuan.Text = "Tổng chờ duyệt: 0";

        tblFilters.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        tblFilters.BackColor = Color.Transparent;
        tblFilters.ColumnCount = 3;
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        tblFilters.Location = new Point(32, 118);
        tblFilters.Name = "tblFilters";
        tblFilters.RowCount = 1;
        tblFilters.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        tblFilters.Size = new Size(776, 42);

        boxTimKiem.IconKind = HospitalIconKind.Search;
        boxTimKiem.PlaceholderText = "Tìm theo Mã NV, Họ tên hoặc Email...";
        boxTimKiem.Dock = DockStyle.Fill;
        boxTimKiem.Margin = new Padding(0, 2, 10, 2);
        boxTimKiem.SetInnerName("txtTimKiem");
        txtTimKiem = boxTimKiem.InnerTextBox;
        txtTimKiem.TabIndex = 0;

        cboLocKhoa.Dock = DockStyle.Fill;
        cboLocKhoa.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocKhoa.Items.Add("Tất cả khoa/phòng");
        cboLocKhoa.DropDownWidth = 620;
        cboLocKhoa.Margin = new Padding(0, 6, 10, 2);
        cboLocKhoa.Name = "cboLocKhoa";
        cboLocKhoa.SelectedIndex = 0;
        cboLocKhoa.TabIndex = 1;
        UiTheme.StyleComboBox(cboLocKhoa);

        cboLocVaiTro.Dock = DockStyle.Fill;
        cboLocVaiTro.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocVaiTro.Items.Add("Tất cả vai trò");
        cboLocVaiTro.Items.AddRange(HospitalUsers.Services.Validation.Roles);
        cboLocVaiTro.Margin = new Padding(0, 6, 0, 2);
        cboLocVaiTro.Name = "cboLocVaiTro";
        cboLocVaiTro.SelectedIndex = 0;
        cboLocVaiTro.TabIndex = 2;
        UiTheme.StyleComboBox(cboLocVaiTro);

        tblFilters.Controls.Add(boxTimKiem, 0, 0);
        tblFilters.Controls.Add(cboLocKhoa, 1, 0);
        tblFilters.Controls.Add(cboLocVaiTro, 2, 0);

        pnlHeaderDivider.BackColor = UiTheme.BorderSubtle;
        pnlHeaderDivider.Dock = DockStyle.Bottom;
        pnlHeaderDivider.Height = 1;
        pnlHeaderDivider.Name = "pnlHeaderDivider";

        pnlHeader.Controls.Add(pnlHeaderDivider);
        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnDangXuat);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(lblTongQuan);
        pnlHeader.Controls.Add(tblFilters);

        // Bang danh sach yeu cau dat trong HospitalCardPanel tren nen CanvasBg.
        grdYeuCauChoDuyet.AllowUserToAddRows = false;
        grdYeuCauChoDuyet.AllowUserToDeleteRows = false;
        grdYeuCauChoDuyet.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdYeuCauChoDuyet.Dock = DockStyle.Fill;
        grdYeuCauChoDuyet.MultiSelect = false;
        grdYeuCauChoDuyet.Name = "grdYeuCauChoDuyet";
        grdYeuCauChoDuyet.ReadOnly = true;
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
        UiTheme.StyleDataGridView(grdYeuCauChoDuyet);

        pnlTableCard.CornerRadius = 10;
        pnlTableCard.CardBackColor = UiTheme.CardBg;
        pnlTableCard.BorderColor = UiTheme.BorderSubtle;
        pnlTableCard.Dock = DockStyle.Fill;
        pnlTableCard.Padding = new Padding(8);
        pnlTableCard.Controls.Add(grdYeuCauChoDuyet);

        pnlBody.BackColor = UiTheme.CanvasBg;
        pnlBody.Controls.Add(pnlTableCard);
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(32, 14, 32, 14);

        // Phan chan trang: the tom tat ho so, chon vai tro cap va nut hanh dong phan cap ro rang.
        pnlDetailCard.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnlDetailCard.CornerRadius = 8;
        pnlDetailCard.CardBackColor = UiTheme.SurfaceSubtle;
        pnlDetailCard.BorderColor = UiTheme.BorderSubtle;
        pnlDetailCard.Location = new Point(32, 12);
        pnlDetailCard.Name = "pnlDetailCard";
        pnlDetailCard.Padding = new Padding(14, 8, 14, 8);
        pnlDetailCard.Size = new Size(776, 48);

        lblChiTietHoSo.AutoEllipsis = true;
        lblChiTietHoSo.Dock = DockStyle.Fill;
        lblChiTietHoSo.Font = UiTheme.Body;
        lblChiTietHoSo.ForeColor = UiTheme.TextPrimary;
        lblChiTietHoSo.BackColor = Color.Transparent;
        lblChiTietHoSo.Name = "lblChiTietHoSo";
        lblChiTietHoSo.TabStop = false;
        lblChiTietHoSo.Text = "Chọn một dòng trong danh sách để xem chi tiết hồ sơ và cam kết bảo mật.";
        lblChiTietHoSo.TextAlign = ContentAlignment.MiddleLeft;
        pnlDetailCard.Controls.Add(lblChiTietHoSo);

        lblRole.AutoSize = true;
        lblRole.Font = UiTheme.LabelBold;
        lblRole.ForeColor = UiTheme.TextPrimary;
        lblRole.BackColor = Color.Transparent;
        lblRole.Location = new Point(32, 68);
        lblRole.Name = "lblRole";
        lblRole.TabStop = false;
        lblRole.Text = "Cấp vai trò (phải khớp với vai trò đã đề nghị)";

        cboCapVaiTro.DropDownStyle = ComboBoxStyle.DropDownList;
        cboCapVaiTro.Items.AddRange(HospitalUsers.Services.Validation.Roles);
        cboCapVaiTro.Location = new Point(32, 98);
        cboCapVaiTro.Name = "cboCapVaiTro";
        cboCapVaiTro.SelectedIndex = 0;
        cboCapVaiTro.Size = new Size(216, 36);
        cboCapVaiTro.TabIndex = 4;
        UiTheme.StyleComboBox(cboCapVaiTro);

        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Text = "Tải lại";
        btnTaiLai.Variant = HospitalButtonVariant.Secondary;
        btnTaiLai.IconKind = HospitalIconKind.Refresh;
        btnTaiLai.IconSize = 15;
        btnTaiLai.Location = new Point(268, 92);
        btnTaiLai.Size = new Size(136, 40);
        btnTaiLai.TabIndex = 5;

        btnDuyet.Name = "btnDuyet";
        btnDuyet.Text = "Duyệt";
        btnDuyet.LoadingText = "Đang xử lý...";
        btnDuyet.Variant = HospitalButtonVariant.Primary;
        btnDuyet.IconKind = HospitalIconKind.Check;
        btnDuyet.IconSize = 15;
        btnDuyet.Location = new Point(420, 92);
        btnDuyet.Size = new Size(156, 40);
        btnDuyet.TabIndex = 6;

        btnTuChoi.Name = "btnTuChoi";
        btnTuChoi.Text = "Từ chối";
        btnTuChoi.Variant = HospitalButtonVariant.Danger;
        btnTuChoi.IconKind = HospitalIconKind.AlertTriangle;
        btnTuChoi.IconSize = 15;
        btnTuChoi.Location = new Point(592, 92);
        btnTuChoi.Size = new Size(156, 40);
        btnTuChoi.TabIndex = 7;

        lblThongBao.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblThongBao.AutoEllipsis = true;
        lblThongBao.Font = UiTheme.Body;
        lblThongBao.ForeColor = UiTheme.DangerText;
        lblThongBao.BackColor = Color.Transparent;
        lblThongBao.Location = new Point(32, 140);
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Size = new Size(776, 36);
        lblThongBao.TabStop = false;
        lblThongBao.Text = "";

        pnlBottom.BackColor = UiTheme.CardBg;
        pnlBottom.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, 0, pnlBottom.Width, 0);
        };
        pnlBottom.Controls.Add(pnlDetailCard);
        pnlBottom.Controls.Add(lblRole);
        pnlBottom.Controls.Add(cboCapVaiTro);
        pnlBottom.Controls.Add(btnTaiLai);
        pnlBottom.Controls.Add(btnDuyet);
        pnlBottom.Controls.Add(btnTuChoi);
        pnlBottom.Controls.Add(lblThongBao);
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 184);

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
        pnlTableCard.ResumeLayout(false);
        pnlBody.ResumeLayout(false);
        tblFilters.ResumeLayout(false);
        tblFilters.PerformLayout();
        pnlHeader.ResumeLayout(false);
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}
