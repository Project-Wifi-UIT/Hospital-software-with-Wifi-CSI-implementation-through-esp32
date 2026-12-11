// Thiet ke giao dien trang Quan ly, Chan & Xoa tai khoan (AccountManagementForm).
// Dong bo bang mau xanh-trang, font Segoe UI, DataGridView danh sach tai khoan va cum nut xac nhan thao tac.
#nullable enable
namespace HospitalUsers.Forms;

partial class AccountManagementForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Label lblKicker = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblSummary = null!;
    private Button btnQuayLai = null!;
    private TableLayoutPanel tblFilters = null!;
    private TextBox txtTimKiem = null!;
    private ComboBox cboLocTrangThai = null!;
    private Button btnTaiLai = null!;
    private Panel pnlBody = null!;
    private DataGridView grdAccounts = null!;
    private DataGridViewTextBoxColumn colStaffId = null!;
    private DataGridViewTextBoxColumn colFullName = null!;
    private DataGridViewTextBoxColumn colEmail = null!;
    private DataGridViewTextBoxColumn colDepartment = null!;
    private DataGridViewTextBoxColumn colRole = null!;
    private DataGridViewTextBoxColumn colStatus = null!;
    private Panel pnlBottom = null!;
    private Panel pnlSelectedCard = null!;
    private Label lblSelectedInfo = null!;
    private FlowLayoutPanel flpActions = null!;
    private Button btnChanBoChan = null!;
    private Button btnXoaTaiKhoan = null!;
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
        btnQuayLai = new Button();
        lblPageSubtitle = new Label();
        lblSummary = new Label();
        tblFilters = new TableLayoutPanel();
        txtTimKiem = new TextBox();
        cboLocTrangThai = new ComboBox();
        btnTaiLai = new Button();
        pnlBody = new Panel();
        grdAccounts = new DataGridView();
        colStaffId = new DataGridViewTextBoxColumn();
        colFullName = new DataGridViewTextBoxColumn();
        colEmail = new DataGridViewTextBoxColumn();
        colDepartment = new DataGridViewTextBoxColumn();
        colRole = new DataGridViewTextBoxColumn();
        colStatus = new DataGridViewTextBoxColumn();
        pnlBottom = new Panel();
        pnlSelectedCard = new Panel();
        lblSelectedInfo = new Label();
        flpActions = new FlowLayoutPanel();
        btnChanBoChan = new Button();
        btnXoaTaiKhoan = new Button();
        lblThongBao = new Label();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        tblFilters.SuspendLayout();
        pnlBody.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)grdAccounts).BeginInit();
        pnlBottom.SuspendLayout();
        pnlSelectedCard.SuspendLayout();
        flpActions.SuspendLayout();
        SuspendLayout();

        // Phan dau trang: tieu de, nut quay lai, thong ke va bo loc tim kiem.
        pnlHeader.BackColor = Color.White;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 180);

        lblKicker.AutoSize = true;
        lblKicker.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblKicker.ForeColor = Color.FromArgb(14, 98, 214);
        lblKicker.Location = new Point(36, 14);
        lblKicker.Name = "lblKicker";
        lblKicker.TabStop = false;
        lblKicker.Text = "QUẢN TRỊ NGƯỜI DÙNG";

        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = new Font("Segoe UI", 20F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPageTitle.Location = new Point(36, 36);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(600, 40);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Quản lý, Chặn & Xóa tài khoản";

        btnQuayLai.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnQuayLai.BackColor = Color.White;
        btnQuayLai.Cursor = Cursors.Hand;
        btnQuayLai.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnQuayLai.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnQuayLai.FlatStyle = FlatStyle.Flat;
        btnQuayLai.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnQuayLai.ForeColor = Color.FromArgb(60, 74, 94);
        btnQuayLai.Location = new Point(664, 22);
        btnQuayLai.Name = "btnQuayLai";
        btnQuayLai.Size = new Size(140, 40);
        btnQuayLai.TabIndex = 6;
        btnQuayLai.Text = "Quay lại";
        btnQuayLai.UseVisualStyleBackColor = false;

        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        lblPageSubtitle.ForeColor = Color.FromArgb(104, 123, 150);
        lblPageSubtitle.Location = new Point(36, 76);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(768, 22);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Theo dõi trạng thái tài khoản toàn viện, chặn/bỏ chặn truy cập hoặc xóa tài khoản không còn hiệu lực.";

        lblSummary.AutoEllipsis = true;
        lblSummary.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
        lblSummary.ForeColor = Color.FromArgb(0, 108, 239);
        lblSummary.Location = new Point(36, 102);
        lblSummary.Name = "lblSummary";
        lblSummary.Size = new Size(768, 22);
        lblSummary.TabStop = false;
        lblSummary.Text = "Đang tải danh sách tài khoản…";

        tblFilters.ColumnCount = 3;
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        tblFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18F));
        tblFilters.Location = new Point(36, 132);
        tblFilters.Name = "tblFilters";
        tblFilters.RowCount = 1;
        tblFilters.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        tblFilters.Size = new Size(768, 38);

        txtTimKiem.BackColor = Color.FromArgb(250, 252, 255);
        txtTimKiem.BorderStyle = BorderStyle.FixedSingle;
        txtTimKiem.Dock = DockStyle.Fill;
        txtTimKiem.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        txtTimKiem.ForeColor = Color.FromArgb(21, 49, 89);
        txtTimKiem.Margin = new Padding(0, 2, 10, 2);
        txtTimKiem.Name = "txtTimKiem";
        txtTimKiem.PlaceholderText = "Tìm theo Mã NV, Họ tên, Email, Khoa hoặc Vai trò...";
        txtTimKiem.TabIndex = 0;

        cboLocTrangThai.Dock = DockStyle.Fill;
        cboLocTrangThai.DropDownStyle = ComboBoxStyle.DropDownList;
        cboLocTrangThai.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        cboLocTrangThai.ForeColor = Color.FromArgb(21, 49, 89);
        cboLocTrangThai.Items.AddRange(["Tất cả trạng thái", "Hoạt động", "Đã chặn", "Chờ duyệt"]);
        cboLocTrangThai.Margin = new Padding(0, 2, 10, 2);
        cboLocTrangThai.Name = "cboLocTrangThai";
        cboLocTrangThai.SelectedIndex = 0;
        cboLocTrangThai.TabIndex = 1;

        btnTaiLai.BackColor = Color.FromArgb(241, 246, 255);
        btnTaiLai.Cursor = Cursors.Hand;
        btnTaiLai.Dock = DockStyle.Fill;
        btnTaiLai.FlatAppearance.BorderColor = Color.FromArgb(176, 204, 244);
        btnTaiLai.FlatStyle = FlatStyle.Flat;
        btnTaiLai.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnTaiLai.ForeColor = Color.FromArgb(14, 98, 214);
        btnTaiLai.Margin = new Padding(0, 2, 0, 2);
        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.TabIndex = 2;
        btnTaiLai.Text = "Tải lại";
        btnTaiLai.UseVisualStyleBackColor = false;

        tblFilters.Controls.Add(txtTimKiem, 0, 0);
        tblFilters.Controls.Add(cboLocTrangThai, 1, 0);
        tblFilters.Controls.Add(btnTaiLai, 2, 0);

        pnlHeader.Controls.Add(lblKicker);
        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(btnQuayLai);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(lblSummary);
        pnlHeader.Controls.Add(tblFilters);

        // Bang danh sach toan bo tai khoan.
        grdAccounts.AllowUserToAddRows = false;
        grdAccounts.AllowUserToDeleteRows = false;
        grdAccounts.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 255);
        grdAccounts.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdAccounts.BackgroundColor = Color.White;
        grdAccounts.BorderStyle = BorderStyle.FixedSingle;
        grdAccounts.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdAccounts.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        grdAccounts.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdAccounts.ColumnHeadersHeight = 40;
        grdAccounts.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grdAccounts.DefaultCellStyle.SelectionBackColor = Color.FromArgb(221, 237, 255);
        grdAccounts.DefaultCellStyle.SelectionForeColor = Color.FromArgb(21, 49, 89);
        grdAccounts.Dock = DockStyle.Fill;
        grdAccounts.EnableHeadersVisualStyles = false;
        grdAccounts.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        grdAccounts.ForeColor = Color.FromArgb(21, 49, 89);
        grdAccounts.MultiSelect = false;
        grdAccounts.Name = "grdAccounts";
        grdAccounts.ReadOnly = true;
        grdAccounts.RowHeadersVisible = false;
        grdAccounts.RowTemplate.Height = 36;
        grdAccounts.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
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

        pnlBody.BackColor = Color.White;
        pnlBody.Controls.Add(grdAccounts);
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(36, 6, 36, 6);

        // Chan trang: the thong tin dong chon, nut Chan/Bo chan, nut Xoa tai khoan va thong bao ket qua.
        pnlBottom.BackColor = Color.White;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 148);

        pnlSelectedCard.BackColor = Color.FromArgb(245, 249, 255);
        pnlSelectedCard.Location = new Point(36, 8);
        pnlSelectedCard.Name = "pnlSelectedCard";
        pnlSelectedCard.Padding = new Padding(12, 6, 12, 6);
        pnlSelectedCard.Size = new Size(768, 46);
        pnlSelectedCard.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(214, 229, 247));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlSelectedCard.Width - 1, pnlSelectedCard.Height - 1);
        };

        lblSelectedInfo.AutoEllipsis = true;
        lblSelectedInfo.Dock = DockStyle.Fill;
        lblSelectedInfo.Font = new Font("Segoe UI", 9.25F, FontStyle.Regular);
        lblSelectedInfo.ForeColor = Color.FromArgb(21, 49, 89);
        lblSelectedInfo.Name = "lblSelectedInfo";
        lblSelectedInfo.TabStop = false;
        lblSelectedInfo.Text = "Chọn một tài khoản trong danh sách để thao tác.";
        lblSelectedInfo.TextAlign = ContentAlignment.MiddleLeft;
        pnlSelectedCard.Controls.Add(lblSelectedInfo);

        flpActions.FlowDirection = FlowDirection.LeftToRight;
        flpActions.Location = new Point(36, 64);
        flpActions.Name = "flpActions";
        flpActions.Size = new Size(768, 44);
        flpActions.WrapContents = true;

        btnChanBoChan.BackColor = Color.FromArgb(0, 108, 239);
        btnChanBoChan.Cursor = Cursors.Hand;
        btnChanBoChan.Enabled = false;
        btnChanBoChan.FlatAppearance.BorderSize = 0;
        btnChanBoChan.FlatStyle = FlatStyle.Flat;
        btnChanBoChan.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnChanBoChan.ForeColor = Color.White;
        btnChanBoChan.Margin = new Padding(0, 0, 12, 6);
        btnChanBoChan.Name = "btnChanBoChan";
        btnChanBoChan.Size = new Size(204, 40);
        btnChanBoChan.TabIndex = 4;
        btnChanBoChan.Text = "Chặn tài khoản";
        btnChanBoChan.UseVisualStyleBackColor = false;

        btnXoaTaiKhoan.BackColor = Color.White;
        btnXoaTaiKhoan.Cursor = Cursors.Hand;
        btnXoaTaiKhoan.Enabled = false;
        btnXoaTaiKhoan.FlatAppearance.BorderColor = Color.FromArgb(236, 197, 202);
        btnXoaTaiKhoan.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 240, 242);
        btnXoaTaiKhoan.FlatStyle = FlatStyle.Flat;
        btnXoaTaiKhoan.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnXoaTaiKhoan.ForeColor = Color.FromArgb(184, 48, 62);
        btnXoaTaiKhoan.Margin = new Padding(0, 0, 12, 6);
        btnXoaTaiKhoan.Name = "btnXoaTaiKhoan";
        btnXoaTaiKhoan.Size = new Size(184, 40);
        btnXoaTaiKhoan.TabIndex = 5;
        btnXoaTaiKhoan.Text = "Xóa tài khoản";
        btnXoaTaiKhoan.UseVisualStyleBackColor = false;

        flpActions.Controls.Add(btnChanBoChan);
        flpActions.Controls.Add(btnXoaTaiKhoan);

        lblThongBao.AutoEllipsis = true;
        lblThongBao.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(24, 114, 76);
        lblThongBao.Location = new Point(36, 116);
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Size = new Size(768, 24);
        lblThongBao.TabStop = false;
        lblThongBao.Text = "";

        pnlBottom.Controls.Add(pnlSelectedCard);
        pnlBottom.Controls.Add(flpActions);
        pnlBottom.Controls.Add(lblThongBao);

        // Thu tu Add: Fill truoc, sau do Bottom va Top.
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
        pnlBody.ResumeLayout(false);
        tblFilters.ResumeLayout(false);
        tblFilters.PerformLayout();
        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}
