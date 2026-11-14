// Dat vi tri, mau sac, nut bam va o nhap cho man hinh ConfidentialityForm.
// Xu ly khi bam nut nam trong ConfidentialityForm.cs; Dispose don tai nguyen khi dong cua so.
#nullable enable
namespace HospitalUsers.Forms;

partial class ConfidentialityForm
{
    private System.ComponentModel.IContainer? components;
    private TextBox txtAgreement = null!;
    private Button btnClose = null!;

    // Giai phong container components khi dong form
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        txtAgreement = new TextBox();
        btnClose = new Button();
        SuspendLayout();
        // Khung van ban chi doc hien thi noi dung thoa thuan bao mat
        txtAgreement.Name = "txtAgreement";
        txtAgreement.AccessibleName = "Nội dung thỏa thuận bảo mật bệnh viện";
        txtAgreement.Multiline = true;
        txtAgreement.ReadOnly = true;
        txtAgreement.ScrollBars = ScrollBars.Vertical;
        txtAgreement.BackColor = Color.White;
        txtAgreement.Font = new Font("Segoe UI", 11F);
        txtAgreement.Location = new Point(20, 20);
        txtAgreement.Size = new Size(720, 510);
        txtAgreement.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        txtAgreement.TabIndex = 0;
        // Nut quay lai dang ky va thiet lap kich thuoc hop thoai
        btnClose.Name = "btnClose";
        btnClose.Text = "Quay lại đăng ký";
        btnClose.Location = new Point(550, 548);
        btnClose.Size = new Size(190, 40);
        btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        btnClose.DialogResult = DialogResult.Cancel;
        btnClose.TabIndex = 1;
        AutoScaleMode = AutoScaleMode.Font;
        AutoScaleDimensions = new SizeF(7F, 15F);
        ClientSize = new Size(760, 608);
        MinimumSize = new Size(600, 420);
        StartPosition = FormStartPosition.CenterParent;
        Text = "Thỏa thuận bảo mật bệnh viện — v1.0";
        Name = "ConfidentialityForm";
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = Color.FromArgb(240, 247, 255);
        CancelButton = btnClose;
        Controls.Add(txtAgreement);
        Controls.Add(btnClose);
        ResumeLayout(false);
        PerformLayout();
    }
}
