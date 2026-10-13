using System.Threading.Channels;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace HospitalApi;

public interface IOtpEmailSender
{
    bool IsConfigured { get; }
    Task SendAsync(string recipient, string purpose, string code, CancellationToken cancellationToken);
}

public sealed class SmtpOtpEmailSender(IConfiguration config) : IOtpEmailSender
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(config["SMTP_PASSWORD"]) && !string.IsNullOrWhiteSpace(config["SMTP_USERNAME"])
        && !string.IsNullOrWhiteSpace(config["SMTP_FROM"]);
    public async Task SendAsync(string recipient, string purpose, string code, CancellationToken cancellationToken)
    {
        if (!IsConfigured) throw new InvalidOperationException("SMTP configuration missing.");
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("Hospital account security", config["SMTP_FROM"]!));
        message.To.Add(MailboxAddress.Parse(recipient));
        string action = purpose switch { "login" => "đăng nhập", "registration" => "đăng ký", _ => "khôi phục mật khẩu" };
        message.Subject = "Hospital — mã xác thực " + action;
        message.Body = new TextPart("plain") { Text = $"Mã OTP {action} của bạn: {code}\n\nMã dùng một lần, hết hạn sau 5 phút. Không chia sẻ mã. Nếu bạn không yêu cầu thao tác này, hãy bỏ qua email." };
        using var smtp = new SmtpClient { Timeout = 15000 };
        int port = int.TryParse(config["SMTP_PORT"], out int p) ? p : 587;
        await smtp.ConnectAsync(config["SMTP_HOST"] ?? "smtp.gmail.com", port,
            port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, cancellationToken);
        await smtp.AuthenticateAsync(config["SMTP_USERNAME"]!, config["SMTP_PASSWORD"]!, cancellationToken);
        await smtp.SendAsync(message, cancellationToken);
        await smtp.DisconnectAsync(true, cancellationToken);
    }
}

// Queue delivery so recovery responses do not reveal whether the account exists.
public sealed class OtpMailQueue(IOtpEmailSender sender, OtpStore store, ILogger<OtpMailQueue> logger) : BackgroundService
{
    private readonly Channel<OtpIssue> queue = Channel.CreateBounded<OtpIssue>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.Wait });
    public bool Enqueue(OtpIssue issue) => issue.Payload.Email is null || queue.Writer.TryWrite(issue);
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
        await foreach (var issue in queue.Reader.ReadAllAsync(stoppingToken))
        {
            if (store.Peek(issue.Id) is null) continue;
            try { await sender.SendAsync(issue.Payload.Email!, issue.Payload.Purpose, issue.Code, stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                store.Cancel(issue.Id);
                logger.LogWarning("OTP delivery failed: {ExceptionType}", ex.GetType().Name);
            }
        }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
