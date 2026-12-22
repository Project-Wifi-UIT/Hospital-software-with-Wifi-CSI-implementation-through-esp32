// Chuyen yeu cau TOTP sang man hinh AuthenticatorForm.
// Phan dem gio va gui lai email chi con phuc vu luong cu.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class OtpForm : AppForm
{
    private IOtpAuthService? service;
    private string challengeId = "", purpose = "";
    private bool busy;
    private DateTimeOffset resendAt;
    private DateTimeOffset expiresAt;
    public OperationResult? Result { get; private set; }
    // Khoi tao hop thoai nhap OTP va gan bo dem thoi gian
    public OtpForm()
    {
        InitializeComponent();
        btnXacThuc.Click += async (_, _) => await VerifyAsync();
        btnGuiLai.Click += async (_, _) => await ResendAsync();
        btnHuy.Click += (_, _) => Close();
        timerCountdown.Tick += (_, _) => UpdateCountdown();
        FormClosing += (_, e) => e.Cancel = busy;
    }

    protected override void OnResponsiveLayoutChanged()
    {
        if (Content is null || lblTitle is null) return;
        int w = Content.ClientSize.Width;
        int padX = ScalePx(IsNarrowWindow ? 20 : 48);
        int innerW = Math.Min(ScalePx(500), Math.Max(ScalePx(240), w - padX * 2));
        int left = Math.Max(padX, (w - innerW) / 2);
        int y = ScalePx(48);

        lblTitle.SetBounds(left, y, innerW, MeasureTextHeight(lblTitle, innerW, ScalePx(40)));
        y = lblTitle.Bottom + ScalePx(8);
        lblSubtitle.SetBounds(left, y, innerW, MeasureTextHeight(lblSubtitle, innerW, ScalePx(44), multiLine: true));
        y = lblSubtitle.Bottom + ScalePx(28);

        lblOtp.SetBounds(left, y, innerW, ScalePx(22));
        y = lblOtp.Bottom + ScalePx(6);
        boxOtp.SetBounds(left, y, innerW, ScalePx(46));
        y = boxOtp.Bottom + ScalePx(8);

        lblCountdown.SetBounds(left, y, innerW, MeasureTextHeight(lblCountdown, innerW, ScalePx(24), multiLine: true));
        y = lblCountdown.Bottom + ScalePx(20);

        btnXacThuc.SetBounds(left, y, innerW, ScalePx(44));
        y = btnXacThuc.Bottom + ScalePx(12);

        int gap = ScalePx(12);
        int cancelW = ScalePx(140);
        int resendW = Math.Max(ScalePx(140), innerW - cancelW - gap);
        btnGuiLai.SetBounds(left, y, resendW, ScalePx(42));
        btnHuy.SetBounds(left + resendW + gap, y, innerW - resendW - gap, ScalePx(42));
        y = btnGuiLai.Bottom + ScalePx(18);

        lblThongBao.SetBounds(left, y, innerW, ScalePx(72));
    }
    // Nhan challenge OTP va bat dau dem nguoc hieu luc/thoi gian cho gui lai
    public OtpForm(IOtpAuthService auth, OperationResult challenge) : this()
    {
        service = auth; challengeId = challenge.ChallengeId!; purpose = challenge.OtpPurpose!;
        expiresAt = challenge.ExpiresAt ?? DateTimeOffset.UtcNow.AddMinutes(5);
        resendAt = DateTimeOffset.UtcNow.AddSeconds(60);
        UpdateCountdown(); timerCountdown.Start();
    }
    // Cap nhat dong ho dem nguoc hieu luc ma va thoi gian cho nut gui lai
    private void UpdateCountdown()
    {
        int remain = Math.Max(0, (int)(expiresAt - DateTimeOffset.UtcNow).TotalSeconds);
        lblCountdown.Text = $"Mã còn hiệu lực: {remain / 60:D2}:{remain % 60:D2} • Tối đa 5 lần nhập.";
        int wait = Math.Max(0, (int)Math.Ceiling((resendAt - DateTimeOffset.UtcNow).TotalSeconds));
        btnGuiLai.Text = wait > 0 ? $"Gửi lại ({wait}s)" : "Gửi lại mã";
        btnGuiLai.Enabled = !busy && wait == 0;
    }
    // Khoa tam thoi cac control trong luc dang xac thuc hoac gui lai ma
    private void SetBusy(bool value)
    {
        busy = value; btnXacThuc.Enabled = btnHuy.Enabled = txtOtp.Enabled = !value;
        UpdateCountdown();
    }
    // Kiem tra dinh dang 6 chu so va gui ma OTP len may chu xac thuc
    private async Task VerifyAsync()
    {
        if (busy || service is null) return;
        if (txtOtp.Text.Length != 6 || !txtOtp.Text.All(char.IsAsciiDigit)) { lblThongBao.Text = "Nhập mã gồm 6 chữ số."; return; }
        SetBusy(true);
        Result = await service.VerifyOtpAsync(challengeId, txtOtp.Text, purpose);
        SetBusy(false); lblThongBao.Text = Result.Message;
        txtOtp.Clear();
        if (Result.Success) { DialogResult = DialogResult.OK; Close(); }
    }
    // Yeu cau gui lai ma OTP moi va dat lai moc thoi gian cho
    private async Task ResendAsync()
    {
        if (busy || service is null) return;
        SetBusy(true);
        var result = await service.ResendOtpAsync(challengeId);
        if (result.ChallengeId is not null)
        {
            challengeId = result.ChallengeId; expiresAt = result.ExpiresAt!.Value;
            resendAt = DateTimeOffset.UtcNow.AddSeconds(60); txtOtp.Clear();
        }
        lblThongBao.Text = result.Message; SetBusy(false);
    }
    // Dieu phoi luong xac thuc hai buoc (Authenticator hoac OTP qua email)
    public static OperationResult Complete(IWin32Window owner, IOtpAuthService service, OperationResult start, string email = "")
    {
        if (start.OtpPurpose?.StartsWith("totp-",StringComparison.Ordinal)==true && service is IAuthenticatorAuthService authenticator)
            return AuthenticatorForm.Complete(owner,authenticator,start);
        if (start.DeliveryTicket is not null)
        {
            using var delivery = new OtpDeliveryForm(service, start.DeliveryTicket, email);
            if (delivery.ShowDialog(owner) != DialogResult.OK || delivery.Result is null)
                return new(false, "Đã hủy yêu cầu nhận OTP.");
            start = delivery.Result;
        }
        if (start.ChallengeId is null) return start;
        using var form = new OtpForm(service, start);
        return form.ShowDialog(owner) == DialogResult.OK && form.Result is not null ? form.Result : new(false, "Đã hủy xác thực OTP.");
    }
}
