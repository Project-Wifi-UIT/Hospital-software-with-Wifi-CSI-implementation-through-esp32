#nullable enable
namespace HospitalUsers.Forms;

partial class PatientLoginForm
{
    private System.ComponentModel.IContainer? components;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            components?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Name = "PatientLoginForm";
        Text = "Đăng nhập bệnh nhân | Cổng Thông Tin Bệnh Nhân";
        ResumeLayout(false);
    }
}
