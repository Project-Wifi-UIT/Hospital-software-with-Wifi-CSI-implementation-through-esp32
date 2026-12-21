// Thiet ke giao dien trang Quan ly, Chan & Xoa tai khoan (AccountManagementForm) theo Design System HospitalUsers.UI.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class AccountManagementForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Label lblKicker = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblSummary = null!;
    private HospitalButton btnQuayLai = null!;
    private TableLayoutPanel tblFilters = null!;
    private HospitalTextBox boxTimKiem = null!;
    private TextBox txtTimKiem = null!;
    private ComboBox cboLocTrangThai = null!;
    private HospitalButton btnTaiLai = null!;
    private Panel pnlBody = null!;
    private HospitalCardPanel pnlTableCard = null!;
    private DataGridView grdAccounts = null!;
    private DataGridViewTextBoxColumn colStaffId = null!;
    private DataGridViewTextBoxColumn colFullName = null!;
    private DataGridViewTextBoxColumn colEmail = null!;
    private DataGridViewTextBoxColumn colDepartment = null!;
    private DataGridViewTextBoxColumn colRole = null!;
    private DataGridViewTextBoxColumn colStatus = null!;
    private Panel pnlBottom = null!;
    private HospitalCardPanel pnlSelectedCard = null!;
    private Label lblSelectedInfo = null!;
    private FlowLayoutPanel flpActions = null!;
    private HospitalButton btnChanBoChan = null!;
    private HospitalButton btnXoaTaiKhoan = null!;
    private Label lblThongBao = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            boldRowFont.Dispose();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        lblKicker = new Label();
        lblPageTitle = new Label();
        btnQuayLai = new HospitalButton();
        lblPageSubtitle = new Label();
        lblSummary = new Label();
        tblFilters = new TableLayoutPanel();
        boxTimKiem = new HospitalTextBox();
        cboLocTrangThai = new ComboBox();
        btnTaiLai = new HospitalButton();
        pnlBody = new Panel();
        pnlTableCard = new HospitalCardPanel();
        grdAccounts = new DataGridView();
        colStaffId = new DataGridViewTextBoxColumn();
        colFullName = new DataGridViewTextBoxColumn();
        colEmail = new DataGridViewTextBoxColumn();
        colDepartment = new DataGridViewTextBoxColumn();
        colRole = new DataGridViewTextBoxColumn();
        colStatus = new DataGridViewTextBoxColumn();
        pnlBottom = new Panel();
        pnlSelectedCard = new HospitalCardPanel();
        lblSelectedInfo = new Label();
        flpActions = new FlowLayoutPanel();
        btnChanBoChan = new HospitalButton();
        btnXoaTaiKhoan = new HospitalButton();
        lblThongBao = new Label();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        tblFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlTableCard.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grdAccounts).BeginInit();
        pnlBottom.SuspendLayout();
        pnlSelectedCard.SuspendLayout();
        flpActions.SuspendLayout();
        SuspendLayout();

        Content.BackColor = UiTheme.CanvasBg;

        // Phan dau trang: tieu de, nut quay lai, thong ke va bo loc tim kiem.
        pnlHeader.BackColor = UiTheme.CardBg;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 184);
        pnlHeader.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, pnlHeader.Height - 1, pnlHeader.Width, pnlHeader.Height - 1);
        };

        lblKicker.AutoSize = true;
        lblKicker.Font = new Font("Segoe UI", 8.75F, FontStyle.Bold, GraphicsUnit.Point);
        lblKicker.ForeColor = UiTheme.TealAccent;
        lblKicker.BackColor = Color.Transparent;
        lblKicker.Location = new Point(36, 14);
        lblKicker.Name = "lblKicker";
        lblKicker.TabStop = false;
        lblKicker.Text = "QUẢN TRỊ NGƯỜI DÙNG";

        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = UiTheme.PageTitle;
        lblPageTitle.ForeColor = UiTheme.TextPrimary;
        lblPageTitle.BackColor = Color.Transparent;
        lblPageTitle.Location = new Point(36, 36);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(600, 40);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Quản lý, Chặn & Xóa tài khoản";

        btnQuayLai.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnQuayLai.Name = "btnQuayLai";
        btnQuayLai.Text = "Quay lại";
        btnQuayLai.Variant = HospitalButtonVariant.Secondary;
        btnQuayLai.IconKind = HospitalIconKind.ArrowLeft;
        btnQuayLai.IconSize = 15;
        btnQuayLai.Location = new Point(664, 22);
        btnQuayLai.Size = new Size(140, 40);
        btnQuayLai.TabIndex = 6;

        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = UiTheme.Body;
        lblPageSubtitle.ForeColor = UiTheme.TextSecondary;
        lblPageSubtitle.BackColor = Color.Transparent;
        lblPageSubtitle.Location = new Point(36, 76);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(768, 22);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Theo dõi trạng thái tài khoản toàn viện, chặn/bỏ chặn truy cập hoặc xóa tài khoản không còn hiệu lực.";

        lblSummary.AutoEllipsis = true;
        lblSummary.Font = UiTheme.LabelBold;
        lblSummary.ForeColor = UiTheme.Primary;
        lblSummary.BackColor = Color.Transparent;
        lblSummary.Location = new Point(36, 102);
        lblSummary.Name = "lblSummary";
        lblSummary.Size = new Size(768, 22);
        lblSummary.TabStop = false;
        lblSummary.Text = "Đang tải danh sách tài khoản…";

        tblFilters.BackColor = Color.Transparent;
        tblFilters.ColumnCount = 3;
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18F));
        tblFilters.Location = new Point(36, 132);
        tblFilters.Name = "tblFilters";
        tblFilters.RowCount = 1;
        tblFilters.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        tblFilters.Size = new Size(768, 42);

        boxTimKiem.IconKind = HospitalIconKind.Search;
        boxTimKiem.PlaceholderText = "Tìm theo Mã NV, Họ tên, Email, Khoa hoặc Vai trò...";
        boxTimKiem.Height = 38;
        boxTimKiem.Margin = new Padding(0, 2, 10, 2);
        boxTimKiem.SetInnerName("txtTimKiem");
        txtTimKiem = boxTimKiem.InnerTextBox;
        txtTimKiem.TabIndex = 0;

        cboLocTrangThai.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocTrangThai.Items.AddRange(["Tất cả trạng thái", "Hoạt động", "Đã chặn", "Chờ duyệt"]);
        cboLocTrangThai.Margin = new Padding(0, 2, 10, 2);
        cboLocTrangThai.Name = "cboLocTrangThai";
        cboLocTrangThai.SelectedIndex = 0;
        cboLocTrangThai.TabIndex = 1;
        UiTheme.StyleComboBox(cboLocTrangThai);

        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Text = "Tải lại";
        btnTaiLai.Variant = HospitalButtonVariant.Secondary;
        btnTaiLai.IconKind = HospitalIconKind.Refresh;
        btnTaiLai.IconSize = 15;
        btnTaiLai.Margin = new Padding(0, 2, 0, 2);
        btnTaiLai.TabIndex = 2;

        tblFilters.Controls.Add(boxTimKiem, 0, 0);
        tblFilters.Controls.Add(cboLocTrangThai, 1, 0);
        tblFilters.Controls.Add(btnTaiLai, 2, 0);

        pnlHeader.Controls.Add(lblKicker);
        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnQuayLai);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(lblSummary);
        pnlHeader.Controls.Add(tblFilters);

        // Bang danh sach toan bo tai khoan dat trong HospitalCardPanel.
        grdAccounts.AllowUserToAddRows = false;
        grdAccounts.AllowUserToDeleteRows = false;
        grdAccounts.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdAccounts.Dock = DockStyle.Fill;
        grdAccounts.MultiSelect = false;
        grdAccounts.Name = "grdAccounts";
        grdAccounts.ReadOnly = true;
        grdAccounts.TabIndex = 3;

        colStaffId.Name = "colStaffId";
        colStaffId.HeaderText = "Mã NV";
        colStaffId.FillWeight = 78;
        colFullName.Name = "colFullName";
        colFullName.HeaderText = "Họ tên";
        colFullName.FillWeight = 128;
        colEmail.Name = "colEmail";
        colEmail.HeaderText = "Email";
        colEmail.FillWeight = 140;
        colDepartment.Name = "colDepartment";
        colDepartment.HeaderText = "Khoa";
        colDepartment.FillWeight = 96;
        colRole.Name = "colRole";
        colRole.HeaderText = "Vai trò";
        colRole.FillWeight = 82;
        colStatus.Name = "colStatus";
        colStatus.HeaderText = "Trạng thái";
        colStatus.FillWeight = 86;
        grdAccounts.Columns.AddRange(colStaffId, colFullName, colEmail, colDepartment, colRole, colStatus);
        UiTheme.StyleDataGridView(grdAccounts);

        pnlTableCard.CornerRadius = 10;
        pnlTableCard.CardBackColor = UiTheme.CardBg;
        pnlTableCard.BorderColor = UiTheme.BorderSubtle;
        pnlTableCard.Dock = DockStyle.Fill;
        pnlTableCard.Padding = new Padding(8);
        pnlTableCard.Controls.Add(grdAccounts);

        pnlBody.BackColor = UiTheme.CanvasBg;
        pnlBody.Controls.Add(pnlTableCard);
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(36, 14, 36, 14);

        // Chan trang: the thong tin dong chon, nut Chan/Bo chan (giu BackColor theo UiWorkflowTest), nut Xoa tai khoan.
        pnlBottom.BackColor = UiTheme.CardBg;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 148);
        pnlBottom.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, 0, pnlBottom.Width, 0);
        };

        pnlSelectedCard.CornerRadius = 8;
        pnlSelectedCard.CardBackColor = UiTheme.SurfaceSubtle;
        pnlSelectedCard.BorderColor = UiTheme.BorderSubtle;
        pnlSelectedCard.Location = new Point(36, 8);
        pnlSelectedCard.Name = "pnlSelectedCard";
        pnlSelectedCard.Padding = new Padding(12, 6, 12, 6);
        pnlSelectedCard.Size = new Size(768, 46);

        lblSelectedInfo.AutoEllipsis = true;
        lblSelectedInfo.Dock = DockStyle.Fill;
        lblSelectedInfo.Font = UiTheme.Body;
        lblSelectedInfo.ForeColor = UiTheme.TextPrimary;
        lblSelectedInfo.BackColor = Color.Transparent;
        lblSelectedInfo.Name = "lblSelectedInfo";
        lblSelectedInfo.TabStop = false;
        lblSelectedInfo.Text = "Chọn một tài khoản trong danh sách để thao tác.";
        lblSelectedInfo.TextAlign = ContentAlignment.MiddleLeft;
        pnlSelectedCard.Controls.Add(lblSelectedInfo);

        flpActions.FlowDirection = FlowDirection.LeftToRight;
        flpActions.BackColor = Color.Transparent;
        flpActions.Location = new Point(36, 64);
        flpActions.Name = "flpActions";
        flpActions.Size = new Size(768, 44);
        flpActions.WrapContents = true;

        btnChanBoChan.Name = "btnChanBoChan";
        btnChanBoChan.Text = "Chặn tài khoản";
        btnChanBoChan.UseCustomBackColor = true;
        btnChanBoChan.BackColor = Color.FromArgb(0, 108, 239);
        btnChanBoChan.Enabled = false;
        btnChanBoChan.Margin = new Padding(0, 0, 12, 6);
        btnChanBoChan.Size = new Size(204, 40);
        btnChanBoChan.TabIndex = 4;

        btnXoaTaiKhoan.Name = "btnXoaTaiKhoan";
        btnXoaTaiKhoan.Text = "Xóa tài khoản";
        btnXoaTaiKhoan.Variant = HospitalButtonVariant.Danger;
        btnXoaTaiKhoan.IconKind = HospitalIconKind.AlertTriangle;
        btnXoaTaiKhoan.IconSize = 15;
        btnXoaTaiKhoan.Enabled = false;
        btnXoaTaiKhoan.Margin = new Padding(0, 0, 12, 6);
        btnXoaTaiKhoan.Size = new Size(184, 40);
        btnXoaTaiKhoan.TabIndex = 5;

        flpActions.Controls.Add(btnChanBoChan);
        flpActions.Controls.Add(btnXoaTaiKhoan);

        lblThongBao.AutoEllipsis = true;
        lblThongBao.Font = UiTheme.Body;
        lblThongBao.ForeColor = UiTheme.SuccessText;
        lblThongBao.BackColor = Color.Transparent;
        lblThongBao.Location = new Point(36, 116);
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Size = new Size(768, 24);
        lblThongBao.TabStop = false;
        lblThongBao.Text = "";

        pnlBottom.Controls.Add(pnlSelectedCard);
        pnlBottom.Controls.Add(flpActions);
        pnlBottom.Controls.Add(lblThongBao);

        Content.Controls.Add(pnlBody);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AcceptButton = btnTaiLai;
        CancelButton = btnQuayLai;
        Name = "AccountManagementForm";
        Text = "Quản lý, Chặn & Xóa tài khoản | Quản trị bệnh viện";

        flpActions.ResumeLayout(false);
        pnlSelectedCard.ResumeLayout(false);
        pnlBottom.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)grdAccounts).EndInit();
        pnlTableCard.ResumeLayout(false);
        pnlBody.ResumeLayout(false);
        tblFilters.ResumeLayout(false);
        tblFilters.PerformLayout();
        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}
