// Dat vi tri, mau sac, nut bam va o nhap cho man hinh OtpDeliveryForm theo Design System HospitalUsers.UI.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class OtpDeliveryForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblTitle = null!;
    private Label lblSubtitle = null!;
    private Label lblEmail = null!;
    private HospitalTextBox boxEmail = null!;
    private TextBox txtEmail = null!;
    private Label lblHint = null!;
    private HospitalButton btnGuiMa = null!;
    private HospitalButton btnHuy = null!;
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

        lblTitle = new Label
        {
            Name = "lblTitle",
            Font = UiTheme.PageTitle,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Nơi nhận mã OTP",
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
            Text = "Nhập email đã đăng ký của tài khoản.\nEmail này dùng để xác thực đăng nhập hoặc khôi phục mật khẩu.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblSubtitle);

        lblEmail = new Label
        {
            Name = "lblEmail",
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Email bệnh viện / email nhận OTP *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblEmail);

        boxEmail = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Mail,
            PlaceholderText = "ten@hospitalX.vn",
            MaxLength = 100
        };
        boxEmail.SetInnerName("txtEmail");
        txtEmail = boxEmail.InnerTextBox;
        txtEmail.TabIndex = 0;
        Content.Controls.Add(boxEmail);

        lblHint = new Label
        {
            Name = "lblHint",
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "Gmail được hỗ trợ trong bản thử nghiệm. Email phải khớp với hồ sơ tài khoản.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblHint);

        btnGuiMa = new HospitalButton
        {
            Name = "btnGuiMa",
            Text = "Gửi mã OTP",
            LoadingText = "Đang gửi mã...",
            Variant = HospitalButtonVariant.Primary,
            IconKind = HospitalIconKind.Mail,
            TabIndex = 1
        };
        Content.Controls.Add(btnGuiMa);

        btnHuy = new HospitalButton
        {
            Name = "btnHuy",
            Text = "Hủy",
            Variant = HospitalButtonVariant.Secondary,
            TabIndex = 2,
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

        AcceptButton = btnGuiMa;
        CancelButton = btnHuy;
        Name = "OtpDeliveryForm";
        Text = "Nơi nhận mã OTP | Quản lý người dùng";
        ResumeLayout(false);
    }
}
