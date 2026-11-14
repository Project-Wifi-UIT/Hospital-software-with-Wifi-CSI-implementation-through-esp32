// Dat vi tri, mau sac, nut bam va o nhap cho man hinh AdminForm.
// Xu ly khi bam nut nam trong AdminForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
namespace HospitalUsers.Forms;

partial class AdminForm
{
    private System.ComponentModel.IContainer? components;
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
        // Vung tieu de va mo ta man hinh quan tri
        lblPageTitle = new Label();
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Location = new Point(48, 35);
        lblPageTitle.Size = new Size(700, 55);
        lblPageTitle.Font = new Font("Segoe UI", 26F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPageTitle.Text = "Quản trị tài khoản";
        lblPageTitle.AutoSize = false;
        lblPageTitle.TabStop = false;
        Content.Controls.Add(lblPageTitle);
        lblPageSubtitle = new Label();
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Location = new Point(48, 99);
        lblPageSubtitle.Size = new Size(700, 36);
        lblPageSubtitle.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        lblPageSubtitle.ForeColor = Color.FromArgb(104, 123, 150);
        lblPageSubtitle.Text = "Xem và xử lý yêu cầu đăng ký của nhân viên.";
        lblPageSubtitle.AutoSize = false;
        lblPageSubtitle.TabStop = false;
        Content.Controls.Add(lblPageSubtitle);
        // Bang danh sach yeu cau dang ky dang cho duyet
        grdYeuCauChoDuyet = new DataGridView();
        grdYeuCauChoDuyet.Name = "grdYeuCauChoDuyet";
        grdYeuCauChoDuyet.Location = new Point(48, 158);
        grdYeuCauChoDuyet.Size = new Size(710, 370);
        grdYeuCauChoDuyet.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        grdYeuCauChoDuyet.ForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.TabIndex = 0;
        grdYeuCauChoDuyet.ReadOnly = true;
        grdYeuCauChoDuyet.AllowUserToAddRows = false;
        grdYeuCauChoDuyet.AllowUserToDeleteRows = false;
        grdYeuCauChoDuyet.MultiSelect = false;
        grdYeuCauChoDuyet.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grdYeuCauChoDuyet.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grdYeuCauChoDuyet.RowHeadersVisible = false;
        grdYeuCauChoDuyet.BackgroundColor = Color.White;
        grdYeuCauChoDuyet.BorderStyle = BorderStyle.None;
        grdYeuCauChoDuyet.EnableHeadersVisualStyles = false;
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 244, 255);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        grdYeuCauChoDuyet.ColumnHeadersHeight = 44;
        grdYeuCauChoDuyet.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grdYeuCauChoDuyet.RowTemplate.Height = 40;
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionBackColor = Color.FromArgb(221, 237, 255);
        grdYeuCauChoDuyet.DefaultCellStyle.SelectionForeColor = Color.FromArgb(21, 49, 89);
        grdYeuCauChoDuyet.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 255);
        Content.Controls.Add(grdYeuCauChoDuyet);
        // Dinh nghia cac cot hien thi thong tin tai khoan cho duyet
        colUserId = new DataGridViewTextBoxColumn();
        colUserId.Name = "UserId";
        colUserId.HeaderText = "ID";
        grdYeuCauChoDuyet.Columns.Add(colUserId);
        colStaffId = new DataGridViewTextBoxColumn();
        colStaffId.Name = "StaffId";
        colStaffId.HeaderText = "Mã nhân viên";
        grdYeuCauChoDuyet.Columns.Add(colStaffId);
        colName = new DataGridViewTextBoxColumn();
        colName.Name = "Name";
        colName.HeaderText = "Họ và tên";
        grdYeuCauChoDuyet.Columns.Add(colName);
        colEmail = new DataGridViewTextBoxColumn();
        colEmail.Name = "Email";
        colEmail.HeaderText = "Email";
        grdYeuCauChoDuyet.Columns.Add(colEmail);
        colDepartment = new DataGridViewTextBoxColumn();
        colDepartment.Name = "Department";
        colDepartment.HeaderText = "Khoa";
        grdYeuCauChoDuyet.Columns.Add(colDepartment);
        colRequestedRole = new DataGridViewTextBoxColumn();
        colRequestedRole.Name = "RequestedRole";
        colRequestedRole.HeaderText = "Vai trò đề nghị";
        grdYeuCauChoDuyet.Columns.Add(colRequestedRole);
        colCreatedAt = new DataGridViewTextBoxColumn();
        colCreatedAt.Name = "CreatedAt";
        colCreatedAt.HeaderText = "Ngày đăng ký";
        grdYeuCauChoDuyet.Columns.Add(colCreatedAt);
        colUserId.Visible = false;
        colCreatedAt.FillWeight = 75;
        // Khu vuc chon vai tro duoc cap va cac nut duyet/tu choi/tai lai
        lblRole = new Label();
        lblRole.Name = "lblRole";
        lblRole.Location = new Point(48, 555);
        lblRole.Size = new Size(710, 28);
        lblRole.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        lblRole.ForeColor = Color.FromArgb(21, 49, 89);
        lblRole.Text = "Cấp vai trò";
        lblRole.AutoSize = false;
        lblRole.TabStop = false;
        Content.Controls.Add(lblRole);
        cboCapVaiTro = new ComboBox();
        cboCapVaiTro.Name = "cboCapVaiTro";
        cboCapVaiTro.Location = new Point(48, 590);
        cboCapVaiTro.Size = new Size(210, 34);
        cboCapVaiTro.Font = new Font("Segoe UI", 11F, FontStyle.Regular);
        cboCapVaiTro.ForeColor = Color.FromArgb(21, 49, 89);
        cboCapVaiTro.TabIndex = 1;
        cboCapVaiTro.DropDownStyle = ComboBoxStyle.DropDownList;
        cboCapVaiTro.Items.AddRange(new object[] { "Doctor", "Nurse" });
        cboCapVaiTro.SelectedIndex = 0;
        Content.Controls.Add(cboCapVaiTro);
        btnTaiLai = new Button();
        btnTaiLai.Name = "btnTaiLai";
        btnTaiLai.Location = new Point(280, 586);
        btnTaiLai.Size = new Size(128, 44);
        btnTaiLai.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnTaiLai.ForeColor = Color.FromArgb(21, 49, 89);
        btnTaiLai.Text = "Tải lại";
        btnTaiLai.FlatStyle = FlatStyle.Flat;
        btnTaiLai.FlatAppearance.BorderSize = 1;
        btnTaiLai.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnTaiLai.BackColor = Color.White;
        btnTaiLai.Cursor = Cursors.Hand;
        btnTaiLai.UseVisualStyleBackColor = false;
        btnTaiLai.TabIndex = 2;
        btnTaiLai.ForeColor = Color.FromArgb(0, 108, 239);
        Content.Controls.Add(btnTaiLai);
        btnDuyet = new Button();
        btnDuyet.Name = "btnDuyet";
        btnDuyet.Location = new Point(426, 586);
        btnDuyet.Size = new Size(155, 44);
        btnDuyet.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDuyet.ForeColor = Color.FromArgb(21, 49, 89);
        btnDuyet.Text = "Duyệt";
        btnDuyet.FlatStyle = FlatStyle.Flat;
        btnDuyet.FlatAppearance.BorderSize = 1;
        btnDuyet.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnDuyet.BackColor = Color.White;
        btnDuyet.Cursor = Cursors.Hand;
        btnDuyet.UseVisualStyleBackColor = false;
        btnDuyet.TabIndex = 3;
        btnDuyet.BackColor = Color.FromArgb(0, 108, 239);
        btnDuyet.ForeColor = Color.White;
        btnDuyet.FlatAppearance.BorderSize = 0;
        Content.Controls.Add(btnDuyet);
        btnTuChoi = new Button();
        btnTuChoi.Name = "btnTuChoi";
        btnTuChoi.Location = new Point(599, 586);
        btnTuChoi.Size = new Size(159, 44);
        btnTuChoi.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnTuChoi.ForeColor = Color.FromArgb(21, 49, 89);
        btnTuChoi.Text = "Từ chối";
        btnTuChoi.FlatStyle = FlatStyle.Flat;
        btnTuChoi.FlatAppearance.BorderSize = 1;
        btnTuChoi.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);
        btnTuChoi.BackColor = Color.White;
        btnTuChoi.Cursor = Cursors.Hand;
        btnTuChoi.UseVisualStyleBackColor = false;
        btnTuChoi.TabIndex = 4;
        btnTuChoi.ForeColor = Color.FromArgb(0, 108, 239);
        Content.Controls.Add(btnTuChoi);
        // Nhan thong bao trang thai va thiet lap thuoc tinh form
        lblThongBao = new Label();
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Location = new Point(48, 646);
        lblThongBao.Size = new Size(710, 60);
        lblThongBao.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
        lblThongBao.ForeColor = Color.FromArgb(184, 48, 62);
        lblThongBao.Text = "";
        lblThongBao.AutoSize = false;
        lblThongBao.TabStop = false;
        Content.Controls.Add(lblThongBao);
        AcceptButton = btnTaiLai;
        Text = "Quản trị phê duyệt | Quản lý người dùng";
        Name = "AdminForm";
        ResumeLayout(false);
    }
}
