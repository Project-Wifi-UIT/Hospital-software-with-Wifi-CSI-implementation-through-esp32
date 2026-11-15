// Dat vi tri, mau sac, nut bam va o nhap cho man hinh AdminForm.
// Xu ly khi bam nut nam trong AdminForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
namespace HospitalUsers.Forms;

partial class AdminForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Panel pnlBottom = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private DataGridView grdYeuCauChoDuyet = null!;
    private DataGridViewTextBoxColumn colUserId = null!;
    private DataGridViewTextBoxColumn colStaffId = null!;
    private DataGridViewTextBoxColumn colName = null!;
    private DataGridViewTextBoxColumn colEmail = null!;
    private DataGridViewTextBoxColumn colDepartment = null!;
    private DataGridViewTextBoxColumn colRequestedRole = null!;
    private DataGridViewTextBoxColumn colCreatedAt = null!;
    private Label lblRole = null!;
    private ComboBox cboCapVaiTro = null!;
    private Button btnTaiLai = null!;
    private Button btnDuyet = null!;
    private Button btnTuChoi = null!;
    private Button btnDangXuat = null!;
    private Label lblThongBao = null!;

    // Giai phong container components khi dong form
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();
        Content.AutoScroll = false;
        Content.Padding = new Padding(40, 28, 40, 24);

        // Vung tieu de, mo ta va nut dang xuat / roi trang quan tri
        pnlHeader = new Panel();
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Size = new Size(710, 108);
        pnlHeader.BackColor = Color.White;

        lblPageTitle = new Label();
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Location = new Point(0, 4);
        lblPageTitle.Size = new Size(540, 52);
        lblPageTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageTitle.Font = new Font("Segoe UI", 26F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPageTitle.Text = "Quản trị tài khoản";
        lblPageTitle.AutoSize = false;
        lblPageTitle.TabStop = false;
        pnlHeader.Controls.Add(lblPageTitle);

        lblPageSubtitle = new Label();
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Location = new Point(0, 62);
        lblPageSubtitle.Size = new Size(540, 34);
        lblPageSubtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblPageSubtitle.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblPageSubtitle.ForeColor = Color.FromArgb(104, 123, 150);
        lblPageSubtitle.Text = "Xem và xử lý yêu cầu đăng ký của nhân viên.";
        lblPageSubtitle.AutoSize = false;
        lblPageSubtitle.TabStop = false;
        pnlHeader.Controls.Add(lblPageSubtitle);

        btnDangXuat = new Button();
        btnDangXuat.Name = "btnDangXuat";
        btnDangXuat.Location = new Point(564, 12);
        btnDangXuat.Size = new Size(146, 42);
        btnDangXuat.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnDangXuat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDangXuat.ForeColor = Color.FromArgb(60, 74, 94);
        btnDangXuat.Text = "Quay lại";
        btnDangXuat.FlatStyle = FlatStyle.Flat;
        btnDangXuat.FlatAppearance.BorderSize = 1;
        btnDangXuat.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnDangXuat.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnDangXuat.BackColor = Color.White;
        btnDangXuat.Cursor = Cursors.Hand;
        btnDangXuat.UseVisualStyleBackColor = false;
        btnDangXuat.TabIndex = 5;
        pnlHeader.Controls.Add(btnDangXuat);

        // Khu vuc chon vai tro duoc cap va cac nut duyet/tu choi/tai lai neo day
        pnlBottom = new Panel();
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Height = 152;
        pnlBottom.BackColor = Color.White;

        lblRole = new Label();
        lblRole.Name = "lblRole";
        lblRole.Location = new Point(0, 14);
        lblRole.Size = new Size(710, 28);
        lblRole.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        lblRole.ForeColor = Color.FromArgb(21, 49, 89);
        lblRole.Text = "Cấp vai trò";
        lblRole.AutoSize = false;
        lblRole.TabStop = false;
        pnlBottom.Controls.Add(lblRole);

        cboCapVaiTro = new ComboBox();
        cboCapVaiTro.Name = "cboCapVaiTro";
        cboCapVaiTro.Location = new Point(0, 48);
        cboCapVaiTro.Size = new Size(210, 34);
        cboCapVaiTro.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        cboCapVaiTro.ForeColor = Color.FromArgb(21, 49, 89);
        cboCapVaiTro.TabIndex = 1;
        cboCapVaiTro.DropDownStyle = ComboBoxStyle.DropDownList;
        cboCapVaiTro.Items.AddRange(new object[] { "Doctor", "Nurse" });
        cboCapVaiTro.SelectedIndex = 0;
        pnlBottom.Controls.Add(cboCapVaiTro);

        btnTaiLai = new Button();
        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Location = new Point(230, 44);
        btnTaiLai.Size = new Size(134, 44);
        btnTaiLai.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnTaiLai.ForeColor = Color.FromArgb(0, 108, 239);
        btnTaiLai.Text = "Tải lại";
        btnTaiLai.FlatStyle = FlatStyle.Flat;
        btnTaiLai.FlatAppearance.BorderSize = 1;
        btnTaiLai.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnTaiLai.BackColor = Color.White;
        btnTaiLai.Cursor = Cursors.Hand;
        btnTaiLai.UseVisualStyleBackColor = false;
        btnTaiLai.TabIndex = 2;
        pnlBottom.Controls.Add(btnTaiLai);

        btnDuyet = new Button();
        btnDuyet.Name = "btnDuyet";
        btnDuyet.Location = new Point(380, 44);
        btnDuyet.Size = new Size(160, 44);
        btnDuyet.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDuyet.Text = "Duyệt";
        btnDuyet.FlatStyle = FlatStyle.Flat;
        btnDuyet.FlatAppearance.BorderSize = 0;
        btnDuyet.BackColor = Color.FromArgb(0, 108, 239);
        btnDuyet.ForeColor = Color.White;
        btnDuyet.Cursor = Cursors.Hand;
        btnDuyet.UseVisualStyleBackColor = false;
        btnDuyet.TabIndex = 3;
        pnlBottom.Controls.Add(btnDuyet);

        btnTuChoi = new Button();
        btnTuChoi.Name = "btnTuChoi";
        btnTuChoi.Location = new Point(556, 44);
        btnTuChoi.Size = new Size(160, 44);
        btnTuChoi.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnTuChoi.ForeColor = Color.FromArgb(184, 48, 62);
        btnTuChoi.Text = "Từ chối";
        btnTuChoi.FlatStyle = FlatStyle.Flat;
        btnTuChoi.FlatAppearance.BorderSize = 1;
        btnTuChoi.FlatAppearance.BorderColor = Color.FromArgb(236, 198, 203);
        btnTuChoi.BackColor = Color.White;
        btnTuChoi.Cursor = Cursors.Hand;
        btnTuChoi.UseVisualStyleBackColor = false;
        btnTuChoi.TabIndex = 4;
        pnlBottom.Controls.Add(btnTuChoi);

        lblThongBao = new Label();
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Location = new Point(0, 100);
        lblThongBao.Size = new Size(710, 46);
        lblThongBao.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblThongBao.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(184, 48, 62);
        lblThongBao.Text = "";
        lblThongBao.AutoSize = false;
        lblThongBao.TabStop = false;
        pnlBottom.Controls.Add(lblThongBao);

        // Bang danh sach yeu cau dang ky dang cho duyet co gian day vung o giua
        grdYeuCauChoDuyet = new DataGridView();
        grdYeuCauChoDuyet.Name = "grdYeuCauChoDuyet";
        grdYeuCauChoDuyet.Dock = DockStyle.Fill;
        grdYeuCauChoDuyet.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        grdYeuCauChoDuyet.ForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.TabIndex = 0;
        grdYeuCauChoDuyet.ReadOnly = true;
        grdYeuCauChoDuyet.AllowUserToAddRows = false;
        grdYeuCauChoDuyet.AllowUserToDeleteRows = false;
        grdYeuCauChoDuyet.AllowUserToResizeRows = false;
        grdYeuCauChoDuyet.MultiSelect = false;
        grdYeuCauChoDuyet.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grdYeuCauChoDuyet.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdYeuCauChoDuyet.RowHeadersVisible = false;
        grdYeuCauChoDuyet.BackgroundColor = Color.White;
        grdYeuCauChoDuyet.BorderStyle = BorderStyle.FixedSingle;
        grdYeuCauChoDuyet.GridColor = Color.FromArgb(228, 238, 250);
        grdYeuCauChoDuyet.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grdYeuCauChoDuyet.EnableHeadersVisualStyles = false;
        grdYeuCauChoDuyet.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grdYeuCauChoDuyet.ColumnHeadersHeight = 48;
        grdYeuCauChoDuyet.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grdYeuCauChoDuyet.RowTemplate.Height = 42;
        grdYeuCauChoDuyet.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionBackColor = Color.FromArgb(221, 237, 255);
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 255);

        colUserId = new DataGridViewTextBoxColumn();
        colUserId.Name = "UserId";
        colUserId.HeaderText = "ID";
        grdYeuCauChoDuyet.Columns.Add(colUserId);
        colStaffId = new DataGridViewTextBoxColumn();
        colStaffId.Name = "StaffId";
        colStaffId.HeaderText = "Mã NV";
        colStaffId.FillWeight = 78;
        grdYeuCauChoDuyet.Columns.Add(colStaffId);
        colName = new DataGridViewTextBoxColumn();
        colName.Name = "Name";
        colName.HeaderText = "Họ và tên";
        colName.FillWeight = 118;
        grdYeuCauChoDuyet.Columns.Add(colName);
        colEmail = new DataGridViewTextBoxColumn();
        colEmail.Name = "Email";
        colEmail.HeaderText = "Email";
        colEmail.FillWeight = 148;
        grdYeuCauChoDuyet.Columns.Add(colEmail);
        colDepartment = new DataGridViewTextBoxColumn();
        colDepartment.Name = "Department";
        colDepartment.HeaderText = "Khoa";
        colDepartment.FillWeight = 85;
        grdYeuCauChoDuyet.Columns.Add(colDepartment);
        colRequestedRole = new DataGridViewTextBoxColumn();
        colRequestedRole.Name = "RequestedRole";
        colRequestedRole.HeaderText = "Vai trò";
        colRequestedRole.FillWeight = 86;
        grdYeuCauChoDuyet.Columns.Add(colRequestedRole);
        colCreatedAt = new DataGridViewTextBoxColumn();
        colCreatedAt.Name = "CreatedAt";
        colCreatedAt.HeaderText = "Ngày ĐK";
        colCreatedAt.FillWeight = 85;
        grdYeuCauChoDuyet.Columns.Add(colCreatedAt);
        colUserId.Visible = false;

        // Thu tu them Fill -> Bottom -> Top de Dock tinh dung khong gian.
        Content.Controls.Add(grdYeuCauChoDuyet);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);

        AcceptButton = btnTaiLai;
        Text = "Quản trị phê duyệt | Quản lý người dùng";
        Name = "AdminForm";
        ResumeLayout(false);
    }
}
