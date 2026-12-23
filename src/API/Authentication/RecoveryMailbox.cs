using System.Net;
using System.Net.Mail;
using System.Threading.Channels;

namespace HospitalApi;

internal interface IRecoveryMail
{
    bool Ready { get; }
    Task Send(string email, string code, bool patient, CancellationToken ct);
}

internal sealed class GmailRecoveryMail(IConfiguration config) : IRecoveryMail
{
    private readonly string? sender = config["Recovery:Gmail:Sender"];
    private readonly string? password = config["Recovery:Gmail:AppPassword"];
    public bool Ready => MailAddress.TryCreate(sender, out _) && !string.IsNullOrWhiteSpace(password);

    public async Task Send(string email, string code, bool patient, CancellationToken ct)
    {
        using var message = new MailMessage(new MailAddress(sender!), new MailAddress(email))
        {
            Subject = "Hospital App – Xác minh yêu cầu đặt lại mật khẩu",
            Body = $"Mã xác minh cho tài khoản {(patient ? "bệnh nhân" : "nhân viên")} là {code}. " +
                "Mã có hiệu lực 5 phút. Không chia sẻ mã với bất kỳ ai, kể cả quản trị viên. " +
                "Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua thư này."
        };
        using var smtp = new SmtpClient("smtp.gmail.com", 587)
        {
            EnableSsl = true, Credentials = new NetworkCredential(sender, password)
        };
        await smtp.SendMailAsync(message, ct);
    }
}

// SMTP runs outside the anonymous request so delivery time cannot reveal a match.
internal sealed class RecoveryMailbox(IRecoveryMail mail, TimeProvider clock, ILogger<RecoveryMailbox> log)
    : BackgroundService
{
    private readonly Channel<OtpIssue> queue = Channel.CreateBounded<OtpIssue>(64);
    public bool Ready => mail.Ready;
    public bool Enqueue(OtpIssue issue) => queue.Writer.TryWrite(issue);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
        {
            if (item.ExpiresAt <= clock.GetUtcNow()) continue;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try { await mail.Send(item.Payload.Email!, item.Code, item.Payload.Purpose == "patient-mail", timeout.Token); }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Recovery email delivery failed.");
            }
        }
    }
}
