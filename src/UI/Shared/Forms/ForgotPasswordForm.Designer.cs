// Dat vi tri, mau sac, nut bam va o nhap cho man hinh ForgotPasswordForm theo Design System HospitalUsers.UI.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class ForgotPasswordForm
{
    private System.ComponentModel.IContainer? components;
    private Label lblTitle = null!;
    private Label lblSubtitle = null!;
    private Label lblTaiKhoan = null!;
    private HospitalTextBox boxTaiKhoan = null!;
    private TextBox txtTaiKhoan = null!;
    private HospitalButton btnNhanMa = null!;
    private Label lblMatKhauMoi = null!;
    private HospitalTextBox boxMatKhauMoi = null!;
    private TextBox txtMatKhauMoi = null!;
    private Label lblXacNhan = null!;
    private HospitalTextBox boxXacNhan = null!;
    private TextBox txtXacNhan = null!;
    private Label lblHint = null!;
    private HospitalButton btnDoiMatKhau = null!;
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
            Location = new Point(48, 36),
            Size = new Size(710, 48),
            Font = UiTheme.PageTitle,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Khôi phục mật khẩu",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblTitle);

        lblSubtitle = new Label
        {
            Name = "lblSubtitle",
            Location = new Point(48, 90),
            Size = new Size(710, 48),
            Font = UiTheme.Body,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Text = "Dùng Authenticator hoặc mã khôi phục để đặt lại ngay. Nếu chọn email, bạn cần quản trị viên duyệt sau khi xác minh.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblSubtitle);

        lblTaiKhoan = new Label
        {
            Name = "lblTaiKhoan",
            Location = new Point(48, 168),
            Size = new Size(710, 24),
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Mã nhân viên hoặc email đã đăng ký *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblTaiKhoan);

        boxTaiKhoan = new HospitalTextBox
        {
            IconKind = HospitalIconKind.User,
            PlaceholderText = "BV-1024 hoặc ten@hospitalX.vn",
            MaxLength = 100,
            Location = new Point(48, 198),
            Size = new Size(476, 42)
        };
        boxTaiKhoan.SetInnerName("txtTaiKhoan");
        txtTaiKhoan = boxTaiKhoan.InnerTextBox;
        txtTaiKhoan.TabIndex = 0;
        Content.Controls.Add(boxTaiKhoan);

        btnNhanMa = new HospitalButton
        {
            Name = "btnNhanMa",
            Text = "Authenticator",
            Variant = HospitalButtonVariant.Primary,
            IconKind = HospitalIconKind.Key,
            Location = new Point(540, 198),
            Size = new Size(218, 42),
            TabIndex = 1
        };
        Content.Controls.Add(btnNhanMa);

        lblMatKhauMoi = new Label
        {
            Name = "lblMatKhauMoi",
            Location = new Point(48, 274),
            Size = new Size(710, 24),
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Mật khẩu mới *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblMatKhauMoi);

        boxMatKhauMoi = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Nhập mật khẩu mới",
            MaxLength = 64,
            Location = new Point(48, 304),
            Size = new Size(710, 42)
        };
        boxMatKhauMoi.SetInnerName("txtMatKhauMoi");
        txtMatKhauMoi = boxMatKhauMoi.InnerTextBox;
        txtMatKhauMoi.Enabled = false;
        txtMatKhauMoi.TabIndex = 2;
        Content.Controls.Add(boxMatKhauMoi);

        lblXacNhan = new Label
        {
            Name = "lblXacNhan",
            Location = new Point(48, 370),
            Size = new Size(710, 24),
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Text = "Nhập lại mật khẩu mới *",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblXacNhan);

        boxXacNhan = new HospitalTextBox
        {
            IconKind = HospitalIconKind.Lock,
            IsPassword = true,
            PlaceholderText = "Xác nhận mật khẩu mới",
            MaxLength = 64,
            Location = new Point(48, 400),
            Size = new Size(710, 42)
        };
        boxXacNhan.SetInnerName("txtXacNhan");
        txtXacNhan = boxXacNhan.InnerTextBox;
        txtXacNhan.Enabled = false;
        txtXacNhan.TabIndex = 3;
        Content.Controls.Add(boxXacNhan);

        lblHint = new Label
        {
            Name = "lblHint",
            Location = new Point(48, 454),
            Size = new Size(710, 36),
            Font = UiTheme.Caption,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "12–64 ký tự, có chữ hoa, chữ thường, số và ký tự đặc biệt; không chứa tên/email.",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblHint);

        lblThongBao = new Label
        {
            Name = "lblThongBao",
            Location = new Point(48, 498),
            Size = new Size(710, 56),
            Font = UiTheme.Body,
            ForeColor = UiTheme.DangerText,
            BackColor = Color.Transparent,
            Text = "",
            AutoSize = false,
            TabStop = false
        };
        Content.Controls.Add(lblThongBao);

        btnHuy = new HospitalButton
        {
            Name = "btnHuy",
            Text = "Hủy",
            Variant = HospitalButtonVariant.Secondary,
            Location = new Point(48, 568),
            Size = new Size(156, 44),
            TabIndex = 5,
            DialogResult = DialogResult.Cancel
        };
        Content.Controls.Add(btnHuy);

        btnDoiMatKhau = new HospitalButton
        {
            Name = "btnDoiMatKhau",
            Text = "Đổi mật khẩu",
            Variant = HospitalButtonVariant.Primary,
            IconKind = HospitalIconKind.Check,
            Location = new Point(448, 568),
            Size = new Size(310, 44),
            Enabled = false,
            TabIndex = 4
        };
        Content.Controls.Add(btnDoiMatKhau);

        AcceptButton = btnNhanMa;
        CancelButton = btnHuy;
        Name = "ForgotPasswordForm";
        Text = "Khôi phục mật khẩu | Quản lý người dùng";
        ResumeLayout(false);
    }
}
