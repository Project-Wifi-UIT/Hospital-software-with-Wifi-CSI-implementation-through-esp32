using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class ForgotPasswordForm : AppForm
{
    private IOtpAuthService? service;
    private string? recoveryToken;
    private bool busy;
    public ForgotPasswordForm()
    {
        InitializeComponent();
        btnNhanMa.Click += async (_, _) => await RequestAsync();
        btnDoiMatKhau.Click += async (_, _) => await ResetAsync();
        btnHuy.Click += (_, _) => Close();
        FormClosing += (_, e) => e.Cancel = busy;
    }
    public ForgotPasswordForm(IOtpAuthService auth, string identifier) : this() { service = auth; txtTaiKhoan.Text = identifier; }
    private void SetBusy(bool value)
    {
        busy = value; btnHuy.Enabled = btnNhanMa.Enabled = !value;
        txtTaiKhoan.Enabled = !value && recoveryToken is null;
        btnDoiMatKhau.Enabled = txtMatKhauMoi.Enabled = txtXacNhan.Enabled = !value && recoveryToken is not null;
        AcceptButton = recoveryToken is null ? btnNhanMa : btnDoiMatKhau;
    }
    private async Task RequestAsync()
    {
        if (busy || service is null) return;
        recoveryToken = null; SetBusy(true);
        var result = await service.BeginRecoveryAsync(txtTaiKhoan.Text);
        if (result.DeliveryTicket is not null || result.ChallengeId is not null) result = OtpForm.Complete(this, service, result);
        recoveryToken = result.RecoveryToken;
        lblThongBao.Text = result.Message; SetBusy(false);
        if (recoveryToken is not null) txtMatKhauMoi.Focus();
    }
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
