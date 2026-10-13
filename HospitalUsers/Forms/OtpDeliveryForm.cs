using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class OtpDeliveryForm : AppForm
{
    private IOtpAuthService? service;
    private string ticket = "";
    private bool busy;
    public OperationResult? Result { get; private set; }
    public OtpDeliveryForm()
    {
        InitializeComponent();
        btnGuiMa.Click += async (_, _) => await SendAsync();
        btnHuy.Click += (_, _) => Close();
        FormClosing += (_, e) => e.Cancel = busy;
    }
    public OtpDeliveryForm(IOtpAuthService auth, string deliveryTicket, string email = "") : this()
    { service = auth; ticket = deliveryTicket; txtEmail.Text = email; }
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
