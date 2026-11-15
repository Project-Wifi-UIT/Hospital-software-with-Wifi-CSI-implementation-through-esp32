// Man hinh dang nhap cong thong tin benh nhan va man hinh ho so dieu tri minh hoa.
// Tach biet hoan toan voi luong dang nhap nhan vien SQL Server / JWT.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

// Form dang nhap cho benh nhan bang ma ho so, so dien thoai hoac email.
public partial class PatientLoginForm : AppForm
{
    // SubmitAsync goi service de xac thuc thong tin benh nhan.
    private readonly IPatientAuthService service;
    // SetBusy va SubmitAsync dung busy de ngan gui trung va dong form khi dang xu ly.
    private bool busy;

    public PatientLoginForm() : this(new PatientPortalService()) { }

    // Khoi tao form dang nhap cong benh nhan va gan su kien tuong tac ban phim/nut bam.
    public PatientLoginForm(IPatientAuthService patientService)
    {
        service = patientService;
        InitializeComponent();
        chkHienMatKhau.CheckedChanged += (_, _) => txtMatKhauBenhNhan.UseSystemPasswordChar = !chkHienMatKhau.Checked;
        btnDangNhapBenhNhan.Click += async (_, _) => await SubmitAsync();
        btnQuayLaiNhanVien.Click += (_, _) => Close();
        Content.Resize += (_, _) => AlignInputs();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
        AlignInputs();
    }

    // Can lai do rong cac o nhap theo vung Content sau khi WinForms/AppForm scale theo DPI.
    private void AlignInputs()
    {
        // AlignInputs tinh scale, le va do rong de can giua cac dieu khien theo DPI.
        float scale = Math.Max(1f, DeviceDpi / 96f);
        int sideMargin = (int)Math.Round(48 * scale);
        int maxBox = (int)Math.Round(606 * scale);
        int boxW = Math.Min(maxBox, Math.Max((int)Math.Round(260 * scale), Content.ClientSize.Width - sideMargin * 2));
        int boxX = Math.Max((int)Math.Round(16 * scale), (Content.ClientSize.Width - boxW) / 2);

        // AlignInputs ap dung cung vi tri va do rong cho nhom dieu khien nay.
        Control[] fullWidthControls =
        [
            lblPageTitle, lblPageSubtitle, lblIdentifier, txtMaBenhNhan, lblLoiTaiKhoan,
            lblPassword, txtMatKhauBenhNhan, lblLoiMatKhau, btnDangNhapBenhNhan,
            btnQuayLaiNhanVien, lblHintDemo, lblThongBao
        ];
        foreach (var ctrl in fullWidthControls)
        {
            ctrl.Left = boxX;
            ctrl.Width = boxW;
        }
        chkHienMatKhau.Left = boxX;
    }

    // Kiem tra dau vao va xac thuc dang nhap cong benh nhan.
    private async Task SubmitAsync()
    {
        if (busy) return;
        lblLoiTaiKhoan.Text = lblLoiMatKhau.Text = lblThongBao.Text = "";
        SetBusy(true);

        // result chua ket qua dang nhap de SubmitAsync hien loi hoac mo ho so.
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
            portal.ShowDialog(this);
        await service.LogoutAsync();
        Show();
        txtMatKhauBenhNhan.Focus();
    }

    // Khoa cac o nhap va nut bam trong luc cho xac thuc.
    private void SetBusy(bool value)
    {
        busy = value;
        foreach (Control c in new Control[] { txtMaBenhNhan, txtMatKhauBenhNhan, chkHienMatKhau, btnDangNhapBenhNhan, btnQuayLaiNhanVien })
            c.Enabled = !value;
        btnDangNhapBenhNhan.Text = value ? "Đang xác thực..." : "Đăng nhập cổng bệnh nhân";
        UseWaitCursor = value;
    }
}

// Man hinh hien thi ho so dieu tri danh cho benh nhan sau khi dang nhap thanh cong.
public sealed class PatientPortalForm : AppForm
{
    protected override bool StretchContent => true;

    // Khoi tao bo cuc co gian theo DPI cho man hinh thong tin benh nhan.
    public PatientPortalForm(PatientProfile patient)
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Cổng thông tin bệnh nhân | Hệ thống quản lý bệnh viện";
        Name = "PatientPortalForm";

        var pnlHeader = new Panel { Dock = DockStyle.Top, Height = 120, BackColor = Color.White, Padding = new Padding(40, 20, 40, 8) };
        var lblTitle = new Label
        {
            Location = new Point(40, 18),
            Size = new Size(720, 44),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font("Segoe UI", 22F, FontStyle.Bold),
            ForeColor = Navy,
            Text = "Hồ sơ điều trị bệnh nhân",
            AutoEllipsis = true
        };
        var lblGreeting = new Label
        {
            Location = new Point(40, 68),
            Size = new Size(720, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            ForeColor = Blue,
            Text = $"Bệnh nhân: {patient.FullName} ({patient.PatientId})",
            AutoEllipsis = true
        };
        var pnlDivider = new Panel
        {
            Location = new Point(40, 112),
            Size = new Size(720, 1),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = CardBorder
        };
        pnlHeader.Controls.AddRange([lblTitle, lblGreeting, pnlDivider]);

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

        var tblInfo = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = rows.Length
        };
        tblInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34F));
        tblInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66F));
        tblInfo.CellPaint += (_, e) =>
        {
            if (e.Row >= rows.Length - 1) return;
            using var pen = new Pen(Color.FromArgb(236, 241, 248));
            int y = e.CellBounds.Bottom - 1;
            e.Graphics.DrawLine(pen, e.CellBounds.Left, y, e.CellBounds.Right, y);
        };

        for (int i = 0; i < rows.Length; i++)
        {
            tblInfo.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows.Length));
            tblInfo.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Muted,
                Text = rows[i].Label,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, 0, i);
            tblInfo.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Navy,
                Text = rows[i].Value,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, 1, i);
        }

        var pnlCard = new Panel
        {
            Dock = DockStyle.Top,
            Height = 360,
            BackColor = Color.FromArgb(249, 251, 255),
            Padding = new Padding(22, 10, 22, 10)
        };
        pnlCard.Paint += (_, e) =>
        {
            using var pen = new Pen(CardBorder);
            e.Graphics.DrawRectangle(pen, 0, 0, pnlCard.Width - 1, pnlCard.Height - 1);
        };
        pnlCard.Controls.Add(tblInfo);

        var pnlBody = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Color.White,
            Padding = new Padding(40, 12, 40, 12)
        };
        pnlBody.Controls.Add(pnlCard);

        var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 120, BackColor = Color.White };
        var pnlNote = new Panel
        {
            Location = new Point(40, 6),
            Size = new Size(720, 44),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.FromArgb(242, 247, 255),
            Padding = new Padding(14, 6, 14, 6)
        };
        pnlNote.Paint += (_, e) =>
        {
            using var pen = new Pen(CardBorder);
            e.Graphics.DrawRectangle(pen, 0, 0, pnlNote.Width - 1, pnlNote.Height - 1);
        };
        pnlNote.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(46, 68, 98),
            Text = "Cổng thông tin bệnh nhân (dữ liệu tra cứu minh họa, tách biệt với hệ thống xác thực nhân sự).",
            TextAlign = ContentAlignment.MiddleLeft
        });

        var btnLogout = new Button
        {
            Name = "btnLogoutPatient",
            Location = new Point(40, 62),
            Size = new Size(240, 44),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = "Đăng xuất cổng bệnh nhân",
            FlatStyle = FlatStyle.Flat,
            BackColor = Blue,
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };
        btnLogout.FlatAppearance.BorderSize = 0;
        btnLogout.Click += (_, _) => Close();
        pnlBottom.Controls.AddRange([pnlNote, btnLogout]);

        Content.Controls.Add(pnlBody);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);
        AcceptButton = CancelButton = btnLogout;
    }

    // Can chuan kich thuoc cua so theo man hinh hien tai khi mo cong benh nhan.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1180, 780, 820, 580, enlargeOnHiRes: true);
    }
}
