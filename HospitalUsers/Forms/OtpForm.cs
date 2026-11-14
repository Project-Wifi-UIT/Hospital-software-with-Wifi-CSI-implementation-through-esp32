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
