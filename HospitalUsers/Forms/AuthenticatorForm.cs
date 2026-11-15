// Hien QR, nhan ma TOTP hoac ma khoi phuc va gui len may chu.
// Ma lien ket va ma khoi phuc la bi mat; khong chup hoac ghi log du lieu that.
using HospitalUsers.Models;
using HospitalUsers.Services;
using QRCoder;

namespace HospitalUsers.Forms;

public sealed class AuthenticatorForm : Form
{
    // Submit dung service de gui ma thiet lap hoac xac minh TOTP den may chu.
    private readonly IAuthenticatorAuthService service;
    // Render va Submit doc challenge hien tai, Submit thay the khi bat dau lien ket.
    private OperationResult challenge;
    private readonly Label title = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 20F, FontStyle.Bold),
        ForeColor = Color.FromArgb(21, 49, 89)
    };
    private readonly Label description = new()
    {
        AutoSize = true,
        ForeColor = Color.FromArgb(72, 95, 126)
    };
    private readonly PictureBox qr = new()
    {
        Size = new Size(240, 240),
        SizeMode = PictureBoxSizeMode.Zoom,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Color.White,
        Visible = false
    };
    private readonly TextBox secret = new()
    {
        ReadOnly = true,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 10.5F),
        BackColor = Color.FromArgb(245, 249, 255),
        Visible = false
    };
    private readonly Label prompt = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
        ForeColor = Color.FromArgb(21, 49, 89)
    };
    private readonly TextBox code = new()
    {
        Dock = DockStyle.Fill,
        MaxLength = 64,
        Font = new Font("Segoe UI", 12F),
        BackColor = Color.FromArgb(250, 252, 255)
    };
    private readonly Label message = new()
    {
        AutoSize = true,
        ForeColor = Color.FromArgb(184, 48, 62)
    };
    private readonly Button submit = new()
    {
        Text = "Xác nhận",
        Size = new Size(170, 44),
        Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
        BackColor = Color.FromArgb(0, 108, 239),
        ForeColor = Color.White,
        FlatStyle = FlatStyle.Flat,
        Cursor = Cursors.Hand
    };
    private readonly Button cancel = new()
    {
        Text = "Hủy",
        Size = new Size(120, 44),
        Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
        BackColor = Color.White,
        ForeColor = Color.FromArgb(0, 108, 239),
        FlatStyle = FlatStyle.Flat,
        Cursor = Cursors.Hand
    };
    // Submit va FormClosing dung busy de ngan thao tac trong khi yeu cau dang chay.
    private bool busy;
    // Submit giu co nay sau phan hoi khoa de ngan nhap va gui ma tiep.
    private bool codeLocked;
    public OperationResult? Result { get; private set; }

    // Tao giao dien nhap ma xac thuc dong (QR, ma TOTP 6 so, ma thiet lap hoac ma khoi phuc) co ho tro DPI.
    public AuthenticatorForm(IAuthenticatorAuthService service, OperationResult challenge)
    {
        this.service = service;
        this.challenge = challenge;
        submit.FlatAppearance.BorderSize = 0;
        cancel.FlatAppearance.BorderColor = Color.FromArgb(211, 226, 247);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Xác thực tài khoản";
        Font = new Font("Segoe UI", 10.5F);
        ClientSize = new Size(640, 680);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        BackColor = Color.White;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(28, 24, 28, 24),
            ColumnCount = 1,
            RowCount = 8,
            AutoScroll = true,
            BackColor = Color.White
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (int i = 0; i < 8; i++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        secret.Dock = DockStyle.None;
        secret.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        code.Dock = DockStyle.None;
        code.Anchor = AnchorStyles.Left | AnchorStyles.Right;

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 6, 0, 12)
        };
        cancel.Margin = new Padding(12, 0, 0, 0);
        buttons.Controls.Add(submit);
        buttons.Controls.Add(cancel);

        foreach (Control control in new Control[] { title, description, qr, secret, prompt, code, buttons, message })
        {
            if (control != buttons)
                control.Margin = new Padding(0, 0, 0, 12);
            layout.Controls.Add(control);
        }

        layout.Resize += (_, _) =>
        {
            int maxTextW = Math.Max(320, layout.ClientSize.Width - layout.Padding.Horizontal - 20);
            description.MaximumSize = new Size(maxTextW, 0);
            message.MaximumSize = new Size(maxTextW, 0);
        };

        Controls.Add(layout);
        AcceptButton = submit;
        CancelButton = cancel;
        submit.Click += async (_, _) => await Submit();
        cancel.Click += (_, _) => Close();
        FormClosing += (_, e) => e.Cancel = busy;
        Shown += (_, _) => code.Select();
        FormClosed += (_, _) =>
        {
            qr.Image?.Dispose();
            secret.Clear();
            code.Clear();
        };
        Render();
    }

    // Can chuan kich thuoc hop thoai xac thuc theo man hinh va ty le DPI hien hanh.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        int targetH = challenge.AuthenticatorSecret is not null ? 720 : 500;
        AppForm.FitToWorkingArea(this, 640, targetH, 480, 380, enlargeOnHiRes: false);
    }

    // Cap nhat tieu de, goi y nhap ma va ve ma QR cuc bo neu may chu tra ve AuthenticatorUri.
    private void Render()
    {
        bool setup = challenge.AuthenticatorSecret is not null;
        bool token = challenge.OtpPurpose == "totp-setup-required";
        title.Text = setup ? "Liên kết ứng dụng xác thực" : token ? "Thiết lập tài khoản" : "Xác thực tài khoản";
        description.Text = challenge.Message;
        code.Clear();
        code.UseSystemPasswordChar = token;
        code.MaxLength = token ? 64 : 35;
        prompt.Text = token
            ? "Mã thiết lập một lần do quản trị viên cấp"
            : challenge.OtpPurpose == "totp-recovery"
                ? "Mã khôi phục đã lưu (không phải mã 6 chữ số)"
                : setup
                    ? "Mã 6 chữ số từ ứng dụng xác thực"
                    : "Mã 6 chữ số hoặc mã khôi phục chưa dùng";
        secret.Visible = qr.Visible = setup;
        secret.Text = challenge.AuthenticatorSecret ?? "";
        if (setup && challenge.AuthenticatorUri is not null)
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(challenge.AuthenticatorUri, QRCodeGenerator.ECCLevel.M);
            using var png = new PngByteQRCode(data);
            using var stream = new MemoryStream(png.GetGraphic(6));
            using var image = Image.FromStream(stream);
            qr.Image?.Dispose();
            qr.Image = new Bitmap(image);
            description.Text += "\nGoogle Authenticator, Microsoft Authenticator hoặc ứng dụng TOTP tương thích. Có thể nhập khóa thủ công bên dưới QR.";
        }
        code.Focus();
    }

    // Gui ma thiet lap de lay QR hoac xac thuc ma TOTP/ma khoi phuc; luu ma khoi phuc neu moi kich hoat.
    private async Task Submit()
    {
        if (busy || codeLocked) return;
        if (string.IsNullOrWhiteSpace(code.Text)) { message.Text = "Vui lòng nhập mã."; return; }
        bool completed = false;
        busy = true;
        submit.Enabled = cancel.Enabled = code.Enabled = false;
        UseWaitCursor = true;
        try
        {
            if (challenge.OtpPurpose == "totp-setup-required")
            {
                var next = await service.BeginAuthenticatorSetupAsync(challenge.ChallengeId!, code.Text.Trim());
                if (next.ChallengeId is null)
                {
                    message.Text = next.Message;
                    codeLocked = next.BlockedUntil.HasValue;
                    code.Clear();
                    return;
                }
                challenge = next;
                message.Text = "";
                Render();
                return;
            }
            Result = await service.VerifyOtpAsync(challenge.ChallengeId!, code.Text.Trim(), challenge.OtpPurpose!);
            message.Text = Result.Message;
            code.Clear();
            codeLocked = Result.BlockedUntil.HasValue;
            if (!Result.Success) return;
            if (Result.RecoveryCodes is { Count: > 0 } codes) ShowRecoveryCodes(codes);
            // Phan hoi thiet lap khong cap phien dang nhap; nguoi dung can dang nhap lai voi ma moi.
            completed = true;
        }
        finally
        {
            busy = false;
            cancel.Enabled = true;
            submit.Enabled = code.Enabled = !codeLocked;
            UseWaitCursor = false;
        }
        if (completed) { DialogResult = DialogResult.OK; Close(); }
    }

    // Hien hop thoai bat buoc xac nhan da luu 10 ma khoi phuc (hoac luu ra tep txt) chi mot lan.
    private void ShowRecoveryCodes(IReadOnlyList<string> codes)
    {
        using var form = new Form
        {
            Text = "Lưu mã khôi phục",
            AutoScaleDimensions = new SizeF(96F, 96F),
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(640, 560),
            StartPosition = FormStartPosition.CenterParent,
            Font = Font,
            ControlBox = false
        };
        var text = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 12F),
            Dock = DockStyle.Fill,
            Text = "Mỗi mã dùng một lần. Lưu riêng khỏi điện thoại.\r\n\r\n" + string.Join("\r\n", codes)
        };
        var saved = new CheckBox
        {
            Text = "Tôi đã lưu các mã khôi phục ở nơi an toàn",
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(8, 0, 8, 0)
        };
        var done = new Button { Text = "Hoàn tất", Dock = DockStyle.Bottom, Height = 44, Enabled = false };
        var save = new Button { Text = "Lưu vào tệp…", Dock = DockStyle.Bottom, Height = 44 };
        saved.CheckedChanged += (_, _) => done.Enabled = saved.Checked;
        done.Click += (_, _) => form.Close();
        save.Click += (_, _) =>
        {
            using var dialog = new SaveFileDialog { Filter = "Text files|*.txt", FileName = "hospital-recovery-codes.txt" };
            if (dialog.ShowDialog(form) == DialogResult.OK)
            {
                try { File.WriteAllLines(dialog.FileName, codes); saved.Checked = true; }
                catch (IOException) { MessageBox.Show(form, "Không thể lưu tệp. Chọn vị trí khác."); }
                catch (UnauthorizedAccessException) { MessageBox.Show(form, "Không có quyền ghi vào vị trí này."); }
            }
        };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 136, Padding = new Padding(12, 4, 12, 8) };
        bottom.Controls.Add(saved);
        bottom.Controls.Add(save);
        bottom.Controls.Add(done);
        form.Controls.Add(text);
        form.Controls.Add(bottom);
        form.Load += (_, _) => AppForm.FitToWorkingArea(form, 640, 560, 480, 400);
        form.ShowDialog(this);
        text.Clear();
    }

    // Mo hop thoai xac thuc dang modal va ep dang nhap lai neu vua hoan tat thiet lap lan dau.
    public static OperationResult Complete(IWin32Window owner, IAuthenticatorAuthService service, OperationResult start)
    {
        using var form = new AuthenticatorForm(service, start);
        if (form.ShowDialog(owner) != DialogResult.OK || form.Result is null) return new(false, "Đã hủy xác thực.");
        if (start.OtpPurpose == "totp-setup-required" && form.Result.Success)
            return new(false, "Đã liên kết ứng dụng xác thực. Hãy đăng nhập lại bằng mã mới.");
        return form.Result;
    }
}
