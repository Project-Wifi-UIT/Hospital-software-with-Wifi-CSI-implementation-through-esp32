// Giu man hinh nhan email cua luong OTP cu.
// API hien tai tra 410 cho gui email OTP; dang nhap moi dung AuthenticatorForm.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class OtpDeliveryForm : AppForm
{
    private IOtpAuthService? service;
    private string ticket = "";
    private bool busy;
    public OperationResult? Result { get; private set; }
    // Khoi tao hop thoai xac nhan email nhan ma OTP
    public OtpDeliveryForm()
    {
        InitializeComponent();
        btnGuiMa.Click += async (_, _) => await SendAsync();
        btnHuy.Click += (_, _) => Close();
        FormClosing += (_, e) => e.Cancel = busy;
    }

    protected override void OnResponsiveLayoutChanged()
    {
        if (Content is null || lblTitle is null) return;
        int w = Content.ClientSize.Width;
        int padX = ScalePx(IsNarrowWindow ? 20 : 48);
        int innerW = Math.Min(ScalePx(520), Math.Max(ScalePx(240), w - padX * 2));
        int left = Math.Max(padX, (w - innerW) / 2);
        int y = ScalePx(48);

        lblTitle.SetBounds(left, y, innerW, MeasureTextHeight(lblTitle, innerW, ScalePx(40)));
        y = lblTitle.Bottom + ScalePx(8);
        lblSubtitle.SetBounds(left, y, innerW, MeasureTextHeight(lblSubtitle, innerW, ScalePx(44), multiLine: true));
        y = lblSubtitle.Bottom + ScalePx(28);

        lblEmail.SetBounds(left, y, innerW, ScalePx(22));
        y = lblEmail.Bottom + ScalePx(6);
        boxEmail.SetBounds(left, y, innerW, ScalePx(42));
        y = boxEmail.Bottom + ScalePx(8);

        lblHint.SetBounds(left, y, innerW, MeasureTextHeight(lblHint, innerW, ScalePx(28), multiLine: true));
        y = lblHint.Bottom + ScalePx(24);

        int gap = ScalePx(12);
        int cancelW = ScalePx(140);
        int sendW = Math.Max(ScalePx(150), innerW - cancelW - gap);
        btnGuiMa.SetBounds(left, y, sendW, ScalePx(44));
        btnHuy.SetBounds(left + sendW + gap, y, innerW - sendW - gap, ScalePx(44));
        y = btnGuiMa.Bottom + ScalePx(18);

        lblThongBao.SetBounds(left, y, innerW, ScalePx(72));
    }
    // Gan dich vu OTP, phieu giao ma va email mac dinh
    public OtpDeliveryForm(IOtpAuthService auth, string deliveryTicket, string email = "") : this()
    { service = auth; ticket = deliveryTicket; txtEmail.Text = email; }
    // Gui yeu cau phat ma OTP qua email va dong hop thoai khi co challenge
    private async Task SendAsync()
    {
        if (busy || service is null) return;
        busy = true; btnGuiMa.Enabled = btnHuy.Enabled = txtEmail.Enabled = false;
        lblThongBao.Text = "Đang yêu cầu gửi mã...";
        Result = await service.SendOtpAsync(ticket, txtEmail.Text);
        busy = false; btnGuiMa.Enabled = btnHuy.Enabled = txtEmail.Enabled = true;
        lblThongBao.Text = Result.Message;
        if (Result.ChallengeId is not null) { DialogResult = DialogResult.OK; Close(); }
    }
}
