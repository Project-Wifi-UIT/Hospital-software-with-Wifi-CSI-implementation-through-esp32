using System.Net;
using System.Net.Mail;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HospitalApi;

// This is the complete allowlist sent to Mistral and copied verbatim into operations mail.
// Raw log text, clinical payloads, identifiers, exceptions and configuration values never enter the excerpt.
internal sealed record AlertExcerpt(Guid IncidentId, string Environment, string Service, string FailureCode,
    DateTimeOffset FirstFailureUtc, DateTimeOffset LastFailureUtc, int AffectedRequests,
    DateTimeOffset? RecoveredUtc, string Message);

internal sealed class OpsIncident
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Code { get; init; }
    public DateTimeOffset First { get; init; }
    public DateTimeOffset Last { get; set; }
    public HashSet<Guid> Requests { get; init; } = [];
    public int OverflowRequests { get; set; }
    public Dictionary<string, DateTimeOffset> FailedOperations { get; init; } = [];
    public DateTimeOffset? Recovered { get; set; }
    public bool OpeningAccepted { get; set; }
}

internal sealed class OpsNotice
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid Incident { get; init; }
    public required string Kind { get; init; }
    public DateTimeOffset ReviewDeadline { get; init; }
    public DateTimeOffset NextAttempt { get; set; }
    public bool MayHaveBeenSent { get; set; }
    public string? Body { get; set; }
    public int Failures { get; set; }
}

internal sealed class OpsState
{
    public List<OpsIncident> Incidents { get; init; } = [];
    public List<OpsNotice> Notices { get; init; } = [];
}

internal sealed class OpsAlertQueue : IDisposable
{
    private const string Bucket = "operations/evidence";
    private const int MaxTrackedRequests = 4096;
    private readonly IWorkflowStore store;
    private readonly FileStream? owner;
    private volatile bool hasOpenIncidents = true;
    private readonly TimeProvider clock;
    private readonly string environment;

    internal OpsAlertQueue(IWorkflowStore store, string environment, TimeProvider clock)
    {
        if (environment is not ("production" or "staging" or "development" or "test"))
            throw new InvalidOperationException("Invalid operations alert environment label.");
        this.store = store;
        this.environment = environment;
        this.clock = clock;
    }

    public OpsAlertQueue(string path, string environment, TimeProvider clock)
        : this(new FileWorkflowStore(Path.GetFullPath(path)), environment, clock)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // FileWorkflowStore serializes changes within a process. Prevent two processes claiming the same outbox.
        owner = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public Task Observe(string operation, string? failure, Guid request, DateTimeOffset observedAt, CancellationToken token)
    {
        if (failure is not null && !Descriptions.ContainsKey(failure)) throw new ArgumentException("Unknown alert code.");
        if (failure is null && !hasOpenIncidents) return Task.CompletedTask;
        if (failure is not null) hasOpenIncidents = true;
        return ChangeIncident(operation, failure, request, observedAt, token);
    }

    private async Task ChangeIncident(string operation, string? failure, Guid request, DateTimeOffset observedAt,
        CancellationToken token)
    {
        try { await store.ChangeAsync<OpsState, bool>(Bucket, Update, token); }
        catch { hasOpenIncidents = true; throw; }

        (OpsState?, bool) Update(OpsState? current)
        {
            token.ThrowIfCancellationRequested();
            var state = current ?? new();
            if (failure is null)
            {
                var affected = state.Incidents.Where(i => i.Recovered is null &&
                    i.FailedOperations.TryGetValue(operation, out var last) && observedAt >= last).ToArray();
                if (affected.Length == 0)
                {
                    hasOpenIncidents = state.Incidents.Any(i => i.Recovered is null);
                    return (null, false);
                }
                foreach (var incident in affected)
                {
                    incident.FailedOperations.Remove(operation);
                    if (incident.FailedOperations.Count > 0) continue;
                    incident.Recovered = observedAt;
                    var opening = state.Notices.Find(n => n.Incident == incident.Id && n.Kind == "opened");
                    string kind = "recovered";
                    if (!incident.OpeningAccepted && opening is { MayHaveBeenSent: false })
                    {
                        state.Notices.Remove(opening);
                        kind = "combined";
                    }
                    state.Notices.Add(NewNotice(incident.Id, kind, observedAt));
                }
                hasOpenIncidents = state.Incidents.Any(i => i.Recovered is null);
            }
            else
            {
                hasOpenIncidents = true;
                var incident = state.Incidents.Find(i => i.Recovered is null && i.Code == failure);
                if (incident is null)
                {
                    incident = new() { Code = failure, First = observedAt, Last = observedAt };
                    state.Incidents.Add(incident);
                    state.Notices.Add(NewNotice(incident.Id, "opened", observedAt));
                }
                if (observedAt > incident.Last) incident.Last = observedAt;
                if (!incident.Requests.Contains(request))
                {
                    if (incident.Requests.Count < MaxTrackedRequests) incident.Requests.Add(request);
                    else incident.OverflowRequests++;
                }
                if (!incident.FailedOperations.TryGetValue(operation, out var previous) || observedAt > previous)
                    incident.FailedOperations[operation] = observedAt;
            }
            return (state, true);
        }
    }

    private static OpsNotice NewNotice(Guid id, string kind, DateTimeOffset now) =>
        new() { Incident = id, Kind = kind, ReviewDeadline = now.AddSeconds(10), NextAttempt = now };

    private static readonly Dictionary<string,string> Descriptions = new()
    {
        ["receipt_timeout"] = "HospitalApi did not receive verified evidence within the deadline.",
        ["receipt_invalid"] = "Receipt verification did not confirm the submitted event.",
        ["evidence_tls_failed"] = "The TLS connection to the evidence service failed.",
        ["evidence_identity_rejected"] = "The evidence service rejected the submitting identity.",
        ["event_id_conflict"] = "The evidence service rejected conflicting event contents.",
        ["evidence_unavailable"] = "The evidence operation could not be completed.",
        ["hospital_journal_unavailable"] = "The hospital audit journal write failed."
    };

    public async Task<(OpsNotice Notice, AlertExcerpt Excerpt)?> Next(CancellationToken token)
    {
        var state = await store.ReadAsync<OpsState>(Bucket, token);
        var notice = state?.Notices.Find(n => n.NextAttempt <= clock.GetUtcNow());
        if (notice is null) return null;
        var incident = state!.Incidents.Single(i => i.Id == notice.Incident);
        return (notice, new(incident.Id, environment, "HospitalApi", incident.Code, incident.First, incident.Last,
            incident.Requests.Count + incident.OverflowRequests, notice.Kind == "opened" ? null : incident.Recovered, Descriptions[incident.Code]));
    }

    public Task<bool> PrepareSend(Guid id, string body, CancellationToken token) =>
        store.ChangeAsync<OpsState, bool>(Bucket, state =>
        {
            var notice = state?.Notices.Find(n => n.Id == id);
            if (notice is null) return (null, false); // Recovered while the AI review was running.
            notice.Body ??= body;
            notice.MayHaveBeenSent = true; // Durable before SMTP, including process crash during send.
            return (state, true);
        }, token);

    public Task Finish(Guid id, bool accepted, bool definitelyUnsent, bool previouslyUncertain, CancellationToken token) =>
        store.ChangeAsync<OpsState, bool>(Bucket, state =>
        {
            var notice = state?.Notices.Find(n => n.Id == id);
            if (state is null || notice is null) return (null, false);
            var incident = state.Incidents.Single(i => i.Id == notice.Incident);
            if (accepted)
            {
                if (notice.Kind == "opened") incident.OpeningAccepted = true;
                state.Notices.Remove(notice);
                if (incident.Recovered.HasValue && !state.Notices.Any(n => n.Incident == incident.Id))
                    state.Incidents.Remove(incident);
            }
            else
            {
                notice.Failures++;
                notice.NextAttempt = clock.GetUtcNow().AddSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Min(6, notice.Failures - 1))));
                notice.MayHaveBeenSent = previouslyUncertain || !definitelyUnsent;
                // Recovery can race an SMTP attempt; combine only when every previous attempt is known unsent.
                if (notice.Kind == "opened" && !notice.MayHaveBeenSent &&
                    incident.Recovered is { } recovery && state.Notices.Find(n => n.Incident == incident.Id && n.Kind == "recovered") is { } later)
                {
                    state.Notices.Remove(notice);
                    state.Notices.Remove(later);
                    state.Notices.Add(NewNotice(incident.Id, "combined", recovery));
                }
            }
            return (state, true);
        }, token);

    public void Dispose() { (store as IDisposable)?.Dispose(); owner?.Dispose(); }
}

internal interface IOperationsReview
{
    Task<string?> Review(AlertExcerpt excerpt, CancellationToken token);
}

internal interface IOperationsMail
{
    Task Send(OpsNotice notice, string body, CancellationToken token);
}

internal sealed class MistralOperationsReview(IHttpClientFactory clients, IConfiguration config) : IOperationsReview
{
    public async Task<string?> Review(AlertExcerpt excerpt, CancellationToken token)
    {
        if (excerpt.Environment != "production") return null;
        var key = config["Audit:Alerts:MistralKey"];
        var model = config["Audit:Alerts:MistralModel"];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(model)) return null;
        using var http = clients.CreateClient("MistralOps");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.mistral.ai/v1/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(new { model, temperature = 0, max_tokens = 120, messages = new[]
        {
            new { role = "system", content = "Briefly assess this sanitized hospital service alert. Suggest one diagnostic check. Distinguish observed facts from possible causes. Plain text only." },
            new { role = "user", content = JsonSerializer.Serialize(excerpt, JsonSerializerOptions.Web) }
        } });
        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        return json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()?.Trim();
    }
}

internal sealed class SmtpOperationsMail(IConfiguration config) : IOperationsMail
{
    public async Task Send(OpsNotice notice, string body, CancellationToken token)
    {
        var options = config.GetSection("Audit:Alerts:Smtp");
        string host = options["Host"] ?? throw new InvalidOperationException("Configure the operations SMTP host.");
        string from = options["From"] ?? throw new InvalidOperationException("Configure the operations SMTP From address.");
        string to = options["To"] ?? throw new InvalidOperationException("Configure the operations SMTP To address.");
        bool testing = config["Audit:Alerts:Environment"] != "production";
        if (testing && !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address)))
            throw new InvalidOperationException("Test SMTP must use a loopback mail sink.");
        using var smtp = new SmtpClient(host, options.GetValue("Port", 587)) { EnableSsl = !testing || options.GetValue("EnableSsl", true) };
        if (options["Username"] is { Length: > 0 } username)
            smtp.Credentials = new NetworkCredential(username, options["Password"]);
        using var message = new MailMessage(new MailAddress(from), new MailAddress(to))
        {
            Subject = $"HospitalApi evidence incident {notice.Kind} [{notice.Incident:D}]",
            Body = body, BodyEncoding = Encoding.UTF8, IsBodyHtml = false
        };
        string domain = options["MessageIdDomain"] is { Length: > 0 } configured ? configured : (testing ? "hospital-evidence.invalid" : host);
        message.Headers.Add("Message-ID", $"<{notice.Id:N}@{domain}>");
        await smtp.SendMailAsync(message, token);
    }
}

internal sealed class OperationsAlertWorker(OpsAlertQueue queue, IOperationsReview reviewer, IOperationsMail mail,
    TimeProvider clock, ILogger<OperationsAlertWorker> logger) : BackgroundService
{
    public async Task<bool> DispatchOne(CancellationToken token)
    {
        var entry = await queue.Next(token);
        if (entry is null) return false;
        var (notice, excerpt) = entry.Value;
        string body;
        if (notice.Body is not null) body = notice.Body;
        else
        {
            string? review = null;
            var remaining = notice.ReviewDeadline - clock.GetUtcNow();
            if (remaining > TimeSpan.Zero)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(remaining);
                try { review = await reviewer.Review(excerpt, timeout.Token).WaitAsync(timeout.Token); }
                catch (Exception ex) when (!token.IsCancellationRequested)
                { logger.LogWarning("Operations AI review unavailable ({Failure})", ex.GetType().Name); }
            }
            if (string.IsNullOrWhiteSpace(review) || review.Length > 1600 || review.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
                review = "AI review unavailable.";
            body = "Original sanitized operational excerpt\n" + JsonSerializer.Serialize(excerpt, JsonSerializerOptions.Web)
                + "\n\nAI assessment and suggested next check\n" + review;
        }
        if (!await queue.PrepareSend(notice.Id, body, token)) return true;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            await mail.Send(notice, body, timeout.Token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("Operations email delivery unconfirmed ({Failure})", ex.GetType().Name);
            await queue.Finish(notice.Id, false, ex is SmtpFailedRecipientException, notice.MayHaveBeenSent, token);
            return true;
        }
        await queue.Finish(notice.Id, true, false, notice.MayHaveBeenSent, token);
        logger.LogInformation("Operations email accepted by mail server for incident {Incident}", notice.Incident);
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await DispatchOne(stoppingToken)) await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError("Operations alert worker unavailable ({Failure})", ex.GetType().Name);
                if (!stoppingToken.IsCancellationRequested) await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
