// Dat vi tri, mau sac, nut bam va o nhap cho man hinh OtpForm theo Design System HospitalUsers.UI.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class OtpForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblTitle = null!;
    private Label lblSubtitle = null!;
    private Label lblOtp = null!;
    private HospitalTextBox boxOtp = null!;
    private TextBox txtOtp = null!;
    private Label lblCountdown = null!;
    private HospitalButton btnXacThuc = null!;
    private HospitalButton btnGuiLai = null!;
    private HospitalButton btnHuy = null!;
    private Label lblThongBao = null!;
    private System.Windows.Forms.Timer timerCountdown = null!;

    // Giai phong container components khi dong form
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timerCountdown?.Stop();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();

        lblTitle = new Label
        {
            Name = "lblTitle",
            Font = UiTheme.PageTitle,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Xác thực OTP",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblTitle);

        lblSubtitle = new Label
        {
            Name = "lblSubtitle",
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Text = "Nhập mã gồm 6 chữ số trong email.\nMã chỉ dùng một lần và không tự cấp quyền quản trị.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblSubtitle);

        lblOtp = new Label
        {
            Name = "lblOtp",
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Mã xác thực *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblOtp);

        boxOtp = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Key,
            IsPassword = true,
            PlaceholderText = "Nhập 6 chữ số OTP",
            MaxLength = 6
        };
        boxOtp.SetInnerName("txtOtp");
        txtOtp = boxOtp.InnerTextBox;
        txtOtp.Font = new Font("Segoe UI", 14F, FontStyle.Bold, GraphicsUnit.Point);
        txtOtp.TabIndex = 0;
        Content.Controls.Add(boxOtp);

        lblCountdown = new Label
        {
            Name = "lblCountdown",
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "Mã có hiệu lực trong 5 phút • Tối đa 5 lần nhập.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblCountdown);

        btnXacThuc = new HospitalButton
        {
            Name = "btnXacThuc",
            Text = "Xác thực",
            LoadingText = "Đang xác thực...",
            Variant = HospitalButtonVariant.Primary,
            IconKind = HospitalIconKind.ShieldCheck,
            TabIndex = 1
        };
        Content.Controls.Add(btnXacThuc);

        btnGuiLai = new HospitalButton
        {
            Name = "btnGuiLai",
            Text = "Gửi lại mã",
            Variant = HospitalButtonVariant.Secondary,
            IconKind = HospitalIconKind.Refresh,
            TabIndex = 2
        };
        Content.Controls.Add(btnGuiLai);

        btnHuy = new HospitalButton
        {
            Name = "btnHuy",
            Text = "Hủy",
            Variant = HospitalButtonVariant.Secondary,
            TabIndex = 3,
            DialogResult = DialogResult.Cancel
        };
        Content.Controls.Add(btnHuy);

        lblThongBao = new Label
        {
            Name = "lblThongBao",
            Font = UiTheme.Body,
            ForeColor = UiTheme.DangerText,
            BackColor = Color.Transparent,
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblThongBao);

        timerCountdown = new System.Windows.Forms.Timer(components) { Interval = 1000 };
        AcceptButton = btnXacThuc;
        CancelButton = btnHuy;
        Name = "OtpForm";
        Text = "Xác thực OTP | Quản lý người dùng";
        ResumeLayout(false);
    }
}
