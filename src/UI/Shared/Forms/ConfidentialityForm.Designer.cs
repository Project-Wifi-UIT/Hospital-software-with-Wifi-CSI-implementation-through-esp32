// Dat vi tri, mau sac, nut bam va o nhap cho man hinh ConfidentialityForm theo Design System HospitalUsers.UI.
#nullable enable
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

partial class ConfidentialityForm
{
    private System.ComponentModel.IContainer? components;
    private HospitalCardPanel cardPanel = null!;
    private TextBox txtAgreement = null!;
    private HospitalButton btnClose = null!;

    // Giai phong container components khi dong form
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        cardPanel = new HospitalCardPanel
        {
            Location = new Point(20, 20),
            Size = new Size(720, 514),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            Padding = new Padding(16)
        };
        txtAgreement = new TextBox
        {
            Name = "txtAgreement",
            AccessibleName = "Nội dung thỏa thuận bảo mật bệnh viện",
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.Body,
            Dock = DockStyle.Fill,
            TabIndex = 0
        };
        cardPanel.Controls.Add(txtAgreement);

        btnClose = new HospitalButton
        {
            Name = "btnClose",
            Text = "Quay lại đăng ký",
            Variant = HospitalButtonVariant.Primary,
            IconKind = HospitalIconKind.ArrowLeft,
            Location = new Point(550, 548),
            Size = new Size(190, 42),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            DialogResult = DialogResult.Cancel,
            TabIndex = 1
        };

        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(760, 608);
        MinimumSize = new Size(600, 420);
        StartPosition = FormStartPosition.CenterParent;
        Text = "Thỏa thuận bảo mật bệnh viện — v1.0";
        Name = "ConfidentialityForm";
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = UiTheme.CanvasBg;
        CancelButton = btnClose;
        Controls.Add(cardPanel);
        Controls.Add(btnClose);
        ResumeLayout(false);
        PerformLayout();
    }
}
