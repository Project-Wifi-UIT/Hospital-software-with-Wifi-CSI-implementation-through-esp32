// Huong dan nhap ma khoi phuc roi dat mat khau moi.
// Chi cho doi mat khau khi may chu da cap quyen khoi phuc ngan han.
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

public partial class ForgotPasswordForm : AppForm
{
    private IOtpAuthService? service;
    private string? recoveryToken;
    private bool busy;
    private string? reviewTicket;
    private readonly HospitalButton email = new() { Text = "Gửi OTP qua email", Variant = HospitalButtonVariant.Secondary, Visible = false };

    private async Task RequestMailAsync()
    {
        if (busy || service is not HospitalApiClient client) return;
        SetBusy(true);
        try
        {
            if (reviewTicket is null)
            {
                var start = await client.BeginMailAsync(txtTaiKhoan.Text.Trim());
                var result = start.ChallengeId == null ? start : OtpForm.Complete(this, client, start);
                reviewTicket = result.DeliveryTicket;
                lblThongBao.Text = result.Message;
                if (reviewTicket != null) email.Text = "Kiểm tra phê duyệt";
            }
            else
            {
                var result = await client.CheckReviewAsync(reviewTicket);
                recoveryToken = result.RecoveryToken;
                lblThongBao.Text = result.Message;
                if (recoveryToken != null)
                {
                    reviewTicket = null;
                    email.Text = "Đã được duyệt";
                }
            }
        }
        finally { SetBusy(false); }
        if (recoveryToken != null) txtMatKhauMoi.Focus();
    }
    // Khoi tao man hinh quen mat khau va gan su kien gui ma khoi phuc, doi mat khau, huy.
    public ForgotPasswordForm()
    {
        InitializeComponent();
        Content.Controls.Add(email);
        email.Click += async (_, _) => await RequestMailAsync();
        btnNhanMa.Click += async (_, _) => await RequestAsync();
        btnDoiMatKhau.Click += async (_, _) => await ResetAsync();
        btnHuy.Click += (_, _) => Close();
        FormClosing += (_, e) => e.Cancel = busy;
    }

    protected override void OnResponsiveLayoutChanged()
    {
        if (Content is null || lblTitle is null) return;
        int w = Content.ClientSize.Width;
        int padX = ScalePx(IsNarrowWindow ? 20 : 48);
        int innerW = Math.Max(ScalePx(240), w - padX * 2);
        int y = ScalePx(32);

        lblTitle.SetBounds(padX, y, innerW, MeasureTextHeight(lblTitle, innerW, ScalePx(40)));
        y = lblTitle.Bottom + ScalePx(6);
        lblSubtitle.SetBounds(padX, y, innerW, MeasureTextHeight(lblSubtitle, innerW, ScalePx(44), multiLine: true));
        y = lblSubtitle.Bottom + ScalePx(22);

        lblTaiKhoan.SetBounds(padX, y, innerW, ScalePx(22));
        y = lblTaiKhoan.Bottom + ScalePx(4);

        SizeButtonToText(btnNhanMa, 184, 42, horizontalPad96: 24);
        int gap = ScalePx(12);
        if (innerW >= ScalePx(420))
        {
            int inputW = innerW - btnNhanMa.Width - gap;
            boxTaiKhoan.SetBounds(padX, y, inputW, ScalePx(42));
            btnNhanMa.Location = new Point(padX + inputW + gap, y);
            y += ScalePx(42) + ScalePx(24);
        }
        else
        {
            boxTaiKhoan.SetBounds(padX, y, innerW, ScalePx(42));
            y = boxTaiKhoan.Bottom + ScalePx(8);
            btnNhanMa.SetBounds(padX, y, innerW, ScalePx(42));
            y = btnNhanMa.Bottom + ScalePx(20);
        }

        if (service is HospitalApiClient)
        {
            email.SetBounds(padX, y, innerW, ScalePx(42));
            y = email.Bottom + ScalePx(10);
        }

        lblMatKhauMoi.SetBounds(padX, y, innerW, ScalePx(22));
        y = lblMatKhauMoi.Bottom + ScalePx(4);
        boxMatKhauMoi.SetBounds(padX, y, innerW, ScalePx(42));
        y = boxMatKhauMoi.Bottom + ScalePx(16);

        lblXacNhan.SetBounds(padX, y, innerW, ScalePx(22));
        y = lblXacNhan.Bottom + ScalePx(4);
        boxXacNhan.SetBounds(padX, y, innerW, ScalePx(42));
        y = boxXacNhan.Bottom + ScalePx(8);

        lblHint.SetBounds(padX, y, innerW, MeasureTextHeight(lblHint, innerW, ScalePx(26), multiLine: true));
        y = lblHint.Bottom + ScalePx(8);

        lblThongBao.SetBounds(padX, y, innerW, ScalePx(48));
        y = lblThongBao.Bottom + ScalePx(14);

        int cancelW = ScalePx(140);
        int submitW = Math.Min(ScalePx(280), Math.Max(ScalePx(150), innerW - cancelW - gap));
        btnHuy.SetBounds(padX, y, cancelW, ScalePx(42));
        btnDoiMatKhau.SetBounds(padX + innerW - submitW, y, submitW, ScalePx(42));
    }
    public ForgotPasswordForm(IOtpAuthService auth, string identifier) : this() { service = auth; txtTaiKhoan.Text = identifier; email.Visible = auth is HospitalApiClient; OnResponsiveLayoutChanged(); }
    // Bat tat o nhap mat khau moi tuy theo da co recoveryToken hop le tu may chu hay chua.
    private void SetBusy(bool value)
    {
        busy = value; btnHuy.Enabled = btnNhanMa.Enabled = !value;
        txtTaiKhoan.Enabled = !value && recoveryToken is null && reviewTicket is null;
        email.Enabled = !value && recoveryToken is null;
        btnNhanMa.Enabled = !value && recoveryToken is null;
        if (reviewTicket != null) btnNhanMa.Text = "Bắt đầu lại";
        btnDoiMatKhau.Enabled = txtMatKhauMoi.Enabled = txtXacNhan.Enabled = !value && recoveryToken is not null;
        AcceptButton = reviewTicket != null ? email : recoveryToken is null ? btnNhanMa : btnDoiMatKhau;
    }
    // Gui yeu cau khoi phuc va mo hop thoai xac thuc ma khoi phuc de lay recoveryToken tam.
    private async Task RequestAsync()
    {
        if (busy || service is null) return;
        if (reviewTicket != null)
        {
            reviewTicket = null;
            email.Text = "Gửi OTP qua email";
            btnNhanMa.Text = "Authenticator";
            lblThongBao.Text = "";
            SetBusy(false);
            return;
        }
        recoveryToken = null; SetBusy(true);
        var result = await service.BeginRecoveryAsync(txtTaiKhoan.Text);
        if (result.DeliveryTicket is not null || result.ChallengeId is not null) result = OtpForm.Complete(this, service, result);
        recoveryToken = result.RecoveryToken;
        lblThongBao.Text = result.Message; SetBusy(false);
        if (recoveryToken is not null) txtMatKhauMoi.Focus();
    }
    // Gui mat khau moi kem recoveryToken len may chu roi xoa o nhap sau khi hoan tat.
    private async Task ResetAsync()
    {
        if (busy || service is null || recoveryToken is null) return;
        SetBusy(true);
        var result = await service.ResetPasswordAsync(recoveryToken, txtMatKhauMoi.Text, txtXacNhan.Text);
        SetBusy(false); lblThongBao.Text = result.Message;
        if (result.Success)
        {
            txtMatKhauMoi.Clear(); txtXacNhan.Clear(); recoveryToken = null;
            MessageBox.Show(this, result.Message, "Khôi phục mật khẩu", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
    }
}
