using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class PatientLoginForm : AppForm
{
    private readonly IPatientAuthService service;
    private bool busy;

    public PatientLoginForm() : this(new PatientPortalService()) { }

    public PatientLoginForm(IPatientAuthService patientService)
    {
        service = patientService;
        InitializeComponent();
        chkHienMatKhau.CheckedChanged += (_, _) => txtMatKhauBenhNhan.UseSystemPasswordChar = !chkHienMatKhau.Checked;
        btnDangNhapBenhNhan.Click += async (_, _) => await SubmitAsync();
        btnQuayLaiNhanVien.Click += (_, _) => Close();
        Resize += (_, _) => ApplyResponsiveLayout();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
        ApplyResponsiveLayout();
    }

    private async Task SubmitAsync()
    {
        if (busy) return;
        lblLoiTaiKhoan.Text = lblLoiMatKhau.Text = lblThongBao.Text = "";
        SetBusy(true);

        var result = await service.LoginAsync(txtMaBenhNhan.Text, txtMatKhauBenhNhan.Text);
        txtMatKhauBenhNhan.Clear();
        SetBusy(false);

        if (!result.Success || result.Patient is null)
        {
            lblThongBao.ForeColor = Red;
            lblThongBao.Text = result.Message;
            if (result.Errors is not null)
            {
                lblLoiTaiKhoan.Text = result.Errors.GetValueOrDefault("Identifier", "");
                lblLoiMatKhau.Text = result.Errors.GetValueOrDefault("Password", "");
            }
            if (lblLoiTaiKhoan.Text.Length > 0) txtMaBenhNhan.Focus();
            else txtMatKhauBenhNhan.Focus();
            return;
        }

        chkHienMatKhau.Checked = false;
        Hide();
        using (var portal = new PatientPortalForm(result.Patient))
            portal.ShowDialog();
        await service.LogoutAsync();
        Show();
        txtMatKhauBenhNhan.Focus();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        foreach (Control c in new Control[] { txtMaBenhNhan, txtMatKhauBenhNhan, chkHienMatKhau, btnDangNhapBenhNhan, btnQuayLaiNhanVien })
            c.Enabled = !value;
        btnDangNhapBenhNhan.Text = value ? "Đang xác thực..." : "Đăng nhập cổng bệnh nhân";
        UseWaitCursor = value;
    }

    private void ApplyResponsiveLayout()
    {
        bool compact = ClientSize.Width < 800;
        pnlSidebar.Visible = !compact;
        Content.Location = compact ? new Point(12, 12) : new Point(340, 24);
        Content.Size = compact
            ? new Size(Math.Max(320, ClientSize.Width - 24), Math.Max(400, ClientSize.Height - 24))
            : new Size(Math.Max(420, ClientSize.Width - 364), Math.Max(400, ClientSize.Height - 48));

        int boxW = Math.Min(606, Math.Max(280, Content.ClientSize.Width - 96));
        int boxX = Math.Max(24, (Content.ClientSize.Width - boxW) / 2);

        lblPageTitle.Location = new Point(boxX, 64); lblPageTitle.Width = boxW;
        lblPageSubtitle.Location = new Point(boxX, 130); lblPageSubtitle.Width = boxW;
        lblIdentifier.Location = new Point(boxX, 210); lblIdentifier.Width = boxW;
        txtMaBenhNhan.Location = new Point(boxX, 244); txtMaBenhNhan.Width = boxW;
        lblLoiTaiKhoan.Location = new Point(boxX, 282); lblLoiTaiKhoan.Width = boxW;
        lblPassword.Location = new Point(boxX, 326); lblPassword.Width = boxW;
        txtMatKhauBenhNhan.Location = new Point(boxX, 360); txtMatKhauBenhNhan.Width = boxW;
        lblLoiMatKhau.Location = new Point(boxX, 398); lblLoiMatKhau.Width = boxW;
        chkHienMatKhau.Location = new Point(boxX, 442);
        btnDangNhapBenhNhan.Location = new Point(boxX, 492); btnDangNhapBenhNhan.Width = boxW;
        btnQuayLaiNhanVien.Location = new Point(boxX, 554); btnQuayLaiNhanVien.Width = boxW;
        lblHintDemo.Location = new Point(boxX, 612); lblHintDemo.Width = boxW;
        lblThongBao.Location = new Point(boxX, 662); lblThongBao.Width = boxW;
    }
}

// Màn hình cổng thông tin sau khi bệnh nhân đăng nhập thành công
public sealed class PatientPortalForm : AppForm
{
    public PatientPortalForm(PatientProfile patient)
    {
        Text = "Cổng thông tin bệnh nhân | Hệ thống quản lý bệnh viện";
        var title = new Label
        {
            Location = new Point(48, 35),
            Size = new Size(710, 50),
            Font = new Font("Segoe UI", 24F, FontStyle.Bold),
            ForeColor = Navy,
            Text = "Hồ sơ điều trị bệnh nhân"
        };
        var greeting = new Label
        {
            Location = new Point(48, 95),
            Size = new Size(710, 36),
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            ForeColor = Blue,
            Text = $"Bệnh nhân: {patient.FullName} ({patient.PatientId})"
        };

        (string Label, string Value)[] rows =
        [
            ("Số điện thoại liên hệ", patient.Phone),
            ("Email nhận thông báo", patient.Email),
            ("Khoa điều trị", patient.Department),
            ("Phòng bệnh & Cảm biến", patient.RoomId),
            ("Bác sĩ phụ trách", patient.AssignedDoctor),
            ("Trạng thái điều trị", patient.AdmissionStatus),
            ("Lịch tái khám dự kiến", patient.NextAppointment.ToString("dd/MM/yyyy HH:mm")),
            ("Ghi chú chăm sóc", patient.CareNotes)
        ];

        for (int i = 0; i < rows.Length; i++)
        {
            int y = 152 + i * 48;
            Content.Controls.Add(new Label
            {
                Location = new Point(48, y),
                Size = new Size(240, 36),
                Font = new Font("Segoe UI", 10F, FontStyle.Regular),
                ForeColor = Muted,
                Text = rows[i].Label
            });
            Content.Controls.Add(new Label
            {
                Location = new Point(300, y),
                Size = new Size(458, 42),
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Navy,
                Text = rows[i].Value
            });
        }

        var btnLogout = new Button
        {
            Location = new Point(48, 565),
            Size = new Size(220, 44),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Đăng xuất cổng bệnh nhân",
            FlatStyle = FlatStyle.Flat,
            BackColor = Blue,
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        btnLogout.FlatAppearance.BorderSize = 0;
        btnLogout.Click += (_, _) => Close();

        Content.Controls.Add(title);
        Content.Controls.Add(greeting);
        Content.Controls.Add(btnLogout);
        AcceptButton = CancelButton = btnLogout;
    }
}