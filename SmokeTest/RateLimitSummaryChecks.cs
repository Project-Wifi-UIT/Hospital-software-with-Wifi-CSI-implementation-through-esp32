// Scenarios 5-7 for ADR 0004: bounded queue + overflow summaries for rate-limited rejections,
// immediate 429/503 support responses, foreground reads not starved by background delivery,
// restart reconciliation without loss or duplication, and exactly one receipt per closed summary.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

internal static class RateLimitSummaryChecks
{
    public static async Task Run(string work)
    {
        await Scenario5(Path.Combine(work, "rate-limit-5"));
        await Scenario6(Path.Combine(work, "rate-limit-6"));
        await Scenario7(Path.Combine(work, "rate-limit-7"));
    }

    public static Task RunSql(string migrationDirectory) => Task.CompletedTask;

    // ------------------------------------------------------------------
    private static WebApplication BuildApp(string dir, MutableClock clock, Guid scope, MemoryRepository users,
        MemoryAuthenticators credentials, IReceiptService receipts, IAuditJournal journal,
        string spoolPath, int maxDepth, int intervalSeconds, int workerPollMs, ToggleStore? storeToggle)
    {
        var app = ApiHost.Build([
            "--Logging:LogLevel:Default=Warning", "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Clinical:Enabled=true", "--Audit:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(dir, "clinical"),
            "--Workflow:LocalPath=" + Path.Combine(dir, "workflow.json"),
            "--Workflow:ProtectionKeys=" + dir,
            "--Audit:RateLimit:MaxQueueDepth=" + maxDepth,
            "--Audit:RateLimit:SummaryIntervalSeconds=" + intervalSeconds,
            "--Audit:RateLimit:SpoolPath=" + spoolPath,
            "--Audit:RateLimit:WorkerPollMs=" + workerPollMs,
            "--Clinical:Patients:0:PatientId=AUDIT-RL", "--Clinical:Patients:0:Scope=" + scope.ToString("N"),
            "--Clinical:Patients:0:TreatmentConsent=true",
            "--Clinical:Patients:0:Grants:0:StaffId=BV-D001",
            "--Clinical:Patients:0:Grants:0:Read=true", "--Clinical:Patients:0:Grants:0:ReadHistory=true",
            "--Clinical:Patients:0:Grants:0:ExpiresAt=" + clock.Now.AddHours(1).ToString("O"),
        ], users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
        {
            services.AddSingleton<IAuditJournal>(journal);
            services.AddSingleton<IReceiptService>(receipts);
            if (storeToggle is not null)
                services.AddSingleton<IRateLimitAuditStore>(sp =>
                {
                    storeToggle.Inner = new FileRateLimitAuditStore(
                        sp.GetRequiredService<RateLimitAuditOptions>(), sp.GetRequiredService<AuditReplayProof>());
                    return storeToggle;
                });
            // AddRateLimiter's Configure sets RejectionStatusCode/OnRejected; PostConfigure runs after it and
            // replaces only GlobalLimiter so the synthetic burst partition rejects deterministically.
            services.PostConfigure<RateLimiterOptions>(o =>
            {
                o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                {
                    var header = ctx.Request.Headers["X-Rate-Test"].ToString();
                    var key = header.Length > 0 ? header : ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(key, partition => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = partition == "burst" ? 1 : 120,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
                });
            });
        });
        app.Urls.Add("http://127.0.0.1:0");
        return app;
    }

    private static (MemoryRepository Users, MemoryAuthenticators Credentials) Accounts()
    {
        var users = new MemoryRepository();
        users.Users[1] = users.Users[99] with { UserId = 1, StaffId = "BV-D001", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        credentials.Records[1] = new("fixture", Guid.NewGuid(), 0, null);
        return (users, credentials);
    }

    private static string Session(WebApplication app, MemoryRepository users, MemoryAuthenticators credentials) =>
        app.Services.GetRequiredService<SessionStore>().Create(users.Users[1].StaffId,
            AuthenticatorService.SessionVersion(users.Users[1], credentials.Records[1]))!.Value.Token;

    private static HttpClient Client(WebApplication app) => new(new HttpClientHandler { UseProxy = false })
    { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };

    private static async Task<HttpResponseMessage> Send(HttpClient http, string session, string route, bool burst)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session);
        if (burst) request.Headers.Add("X-Rate-Test", "burst");
        return await http.SendAsync(request);
    }

    // ------------------------------------------------------------------
    // Scenario 5: fill the bounded queue, summarize overflow, fail captures.
    // ------------------------------------------------------------------
    private static async Task Scenario5(string dir)
    {
        Directory.CreateDirectory(dir);
        string spool = Path.Combine(dir, "rate-limit.json");
        var clock = new MutableClock();
        Guid scope = Guid.NewGuid(), recordId = Guid.NewGuid();
        var (users, credentials) = Accounts();
        var probe = new RateLimitProbe { BackgroundGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var journal = new StubJournal();
        var toggle = new ToggleStore();
        var app = BuildApp(dir, clock, scope, users, credentials, probe, journal, spool, 3, 60, 50, toggle);
        await app.StartAsync();
        try
        {
            var options = app.Services.GetRequiredService<IOptions<RateLimiterOptions>>().Value;
            Check(options.RejectionStatusCode == 429 && options.OnRejected is not null && options.GlobalLimiter is not null,
                "Scenario 5: PostConfigure<RateLimiterOptions> replaces GlobalLimiter while preserving OnRejected and 429 from AddRateLimiter");

            using var http = Client(app);
            string session = Session(app, users, credentials);
            var store = app.Services.GetRequiredService<IClinicalStore>();
            byte[] cipher = RandomNumberGenerator.GetBytes(64);
            await store.SaveAsync(new(new ClinicalEnvelope(recordId, scope, "Observation", cipher,
                RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(64), 0),
                null, Author: "BV-D001", CreatedAt: clock.Now), null, default);
            string recordPath = "/api/clinical/records/" + recordId.ToString("N");

            // Consume the single burst permit on a non-audited route so all 7 audited reads are rejected.
            using var warm = await Send(http, session, "/health", burst: true);
            Check(warm.StatusCode == HttpStatusCode.OK, "Scenario 5: burst partition warmed with one permitted request");

            var ids = new List<Guid>();
            for (int i = 0; i < 7; i++)
            {
                var elapsed = Stopwatch.StartNew();
                using var response = await Send(http, session, recordPath, burst: true);
                elapsed.Stop();
                var body = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                var id = RequestId(response);
                ids.Add(id);
                Check((int)response.StatusCode == 429 && elapsed.Elapsed < TimeSpan.FromSeconds(1) &&
                    Field(doc.RootElement, "code") == "RATE_LIMITED" &&
                    response.Headers.GetValues("X-Support-Code").Single() == "RATE_LIMITED" &&
                    doc.RootElement.GetProperty("requestId").GetGuid() == id && id != Guid.Empty,
                    $"Scenario 5: rejection {i + 1} returns 429 RATE_LIMITED immediately (under 1s, no receipt wait) with its own requestId");
            }
            Check(ids.Distinct().Count() == 7, "Scenario 5: all seven 429 responses carry distinct non-empty request IDs");

            var spoolJson = await File.ReadAllTextAsync(spool);
            using (var doc = JsonDocument.Parse(spoolJson))
            {
                var snapshot = doc.RootElement.GetProperty("rate-limit-audit");
                var individuals = snapshot.GetProperty("individuals");
                var summaries = snapshot.GetProperty("summaries");
                Check(individuals.GetArrayLength() == 3,
                    "Scenario 5: spool holds exactly 3 queued individual rejection records (MaxQueueDepth=3)");
                Check(summaries.GetArrayLength() == 1 &&
                    Field(summaries[0], "status") == "open" &&
                    summaries[0].GetProperty("window").GetProperty("rejectedCount").GetInt64() == 4,
                    "Scenario 5: spool holds 1 open overflow summary with RejectedCount == 4");
                foreach (var id in ids.Take(3))
                    Check(spoolJson.Contains(id.ToString(), StringComparison.Ordinal),
                        "Scenario 5: a queued individual requestId is present in the spool");
                foreach (var id in ids.Skip(3))
                    Check(!spoolJson.Contains(id.ToString(), StringComparison.Ordinal),
                        "Scenario 5: an overflow requestId appears nowhere in the spool or summary record");
            }

            toggle.Fail = true;
            using (var failed = await Send(http, session, recordPath, burst: true))
            {
                var body = await failed.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                var id = RequestId(failed);
                Check((int)failed.StatusCode == 503 && Field(doc.RootElement, "code") == "TEMPORARY_SERVICE_ERROR" &&
                    failed.Headers.GetValues("X-Support-Code").Single() == "TEMPORARY_SERVICE_ERROR" &&
                    id != Guid.Empty && !ids.Contains(id),
                    "Scenario 5: durable capture failure returns 503 TEMPORARY_SERVICE_ERROR with its own requestId");
            }
            toggle.Fail = false;
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    // ------------------------------------------------------------------
    // Scenario 6: foreground reads proceed during a rejection outage; restart reconciles 3+4=7.
    // ------------------------------------------------------------------
    private static async Task Scenario6(string dir)
    {
        Directory.CreateDirectory(dir);
        string spool = Path.Combine(dir, "rate-limit.json");
        var clock = new MutableClock();
        Guid scope = Guid.NewGuid(), recordId = Guid.NewGuid();
        var (users, credentials) = Accounts();
        var probe = new RateLimitProbe { BackgroundGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var journal = new StubJournal();
        var app1 = BuildApp(dir, clock, scope, users, credentials, probe, journal, spool, 3, 60, 50, null);
        await app1.StartAsync();
        byte[] cipher = RandomNumberGenerator.GetBytes(64);
        string recordPath;
        try
        {
            using var http = Client(app1);
            string session = Session(app1, users, credentials);
            var store = app1.Services.GetRequiredService<IClinicalStore>();
            await store.SaveAsync(new(new ClinicalEnvelope(recordId, scope, "Observation", cipher,
                RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(64), 0),
                null, Author: "BV-D001", CreatedAt: clock.Now), null, default);
            recordPath = "/api/clinical/records/" + recordId.ToString("N");

            using var warm = await Send(http, session, "/health", burst: true);
            Check(warm.StatusCode == HttpStatusCode.OK, "Scenario 6: burst partition warmed");
            for (int i = 0; i < 7; i++)
            {
                using var response = await Send(http, session, recordPath, burst: true);
                Check((int)response.StatusCode == 429, $"Scenario 6: rejection {i + 1} queued or summarized (429)");
            }

            // Concurrent authorized read while background rejection delivery is blocked.
            var foregroundEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var foregroundGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.ForegroundEntered = foregroundEntered;
            probe.ForegroundGate = foregroundGate;
            var pending = Send(http, session, recordPath, burst: false);
            await foregroundEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var traffic = app1.Services.GetRequiredService<IEvidenceTrafficCoordinator>();
            Check(traffic.HasForegroundActivity,
                "Scenario 6: IEvidenceTrafficCoordinator marks foreground activity so background delivery yields");
            foregroundGate.SetResult();
            using var foreground = await pending;
            var envelope = await foreground.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(foreground.StatusCode == HttpStatusCode.OK && envelope!.Ciphertext.SequenceEqual(cipher),
                "Scenario 6: authorized read still obtains a verified receipt and 200 ciphertext during the rejection outage");
            Guid foregroundRequest = RequestId(foreground);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (probe.Confirmed.Count(item => item.RequestId == foregroundRequest && EventType(item) == "outcome") == 0)
                await Task.Delay(15, timeout.Token);
            Check(probe.Confirmed.Count(item => item.RequestId == foregroundRequest) == 2,
                "Scenario 6: foreground decision and outcome receipts are confirmed despite the blocked background queue");
            probe.ForegroundGate = null;
            probe.ForegroundEntered = null;
        }
        finally
        {
            await app1.StopAsync();
            await app1.DisposeAsync();
        }

        // The outage persists 3 queued individuals + one open summary of 4 rejections in the spool.
        var persisted = await File.ReadAllTextAsync(spool);
        using (var doc = JsonDocument.Parse(persisted))
        {
            var snapshot = doc.RootElement.GetProperty("rate-limit-audit");
            Check(snapshot.GetProperty("individuals").GetArrayLength() == 3 &&
                snapshot.GetProperty("summaries").GetArrayLength() == 1 &&
                Field(snapshot.GetProperty("summaries")[0], "status") == "open" &&
                snapshot.GetProperty("summaries")[0].GetProperty("window").GetProperty("rejectedCount").GetInt64() == 4,
                "Scenario 6: 3 queued individuals plus one open summary of 4 rejections survive the restart mid-outage");
        }

        // Second host on the same spool, protection keys, journal, receipt service and clock.
        probe.BackgroundGate = null;
        var app2 = BuildApp(dir, clock, scope, users, credentials, probe, journal, spool, 3, 60, 60000, null);
        await app2.StartAsync();
        try
        {
            clock.Now += TimeSpan.FromSeconds(61); // past the summary IntervalEndUtc
            var worker = app2.Services.GetRequiredService<RateLimitAuditWorker>();
            await worker.DrainOnceAsync(default);

            bool IsRateLimit(EvidenceSubmission e)
            {
                var json = JsonSerializer.Deserialize<JsonElement>(e.EventJson);
                var eventType = Field(json, "eventType");
                return eventType == "rate_limit_summary" || Field(json, "stage") == "rate_limited" ||
                    (eventType == "outcome" && json.GetProperty("httpStatus").GetInt32() == 429);
            }
            var journalEvents = journal.Items.Values.Where(IsRateLimit).ToArray();
            var decisions = journalEvents.Count(e => EventType(e) == "decision");
            var outcomes = journalEvents.Count(e => EventType(e) == "outcome");
            var summaries = journalEvents.Where(e => EventType(e) == "rate_limit_summary").ToArray();
            Check(decisions == 3 && outcomes == 3 && summaries.Length == 1,
                "Scenario 6: reconciliation delivers 3 individual decisions, 3 outcomes and 1 closed summary to the journal");
            var summary = JsonSerializer.Deserialize<JsonElement>(summaries.Single().EventJson);
            Check(summary.GetProperty("rejectedCount").GetInt64() == 4,
                "Scenario 6: the closed summary still reports RejectedCount == 4");
            Check(journalEvents.All(e => journal.Acknowledged.ContainsKey(e.EventId)),
                "Scenario 6: every captured rejection event is acknowledged in the hospital journal");
            Check(journalEvents.Length == 7 && probe.Confirmed.Count(e => journalEvents.Any(j => j.EventId == e.EventId)) == 7 &&
                journalEvents.All(e => probe.Confirmed.Count(c => c.EventId == e.EventId) == 1),
                "Scenario 6: 3 + 4 == 7 captured rejections each obtain exactly one independent receipt (no loss, no duplication)");
            Check(journalEvents.Select(e => e.EventId).Distinct().Count() == 7,
                "Scenario 6: all 7 delivered events have distinct immutable event IDs");

            var drained = await File.ReadAllTextAsync(spool);
            using var doc = JsonDocument.Parse(drained);
            var snapshot = doc.RootElement.GetProperty("rate-limit-audit");
            Check(snapshot.GetProperty("individuals").GetArrayLength() == 0 &&
                snapshot.GetProperty("summaries").GetArrayLength() == 0,
                "Scenario 6: completed individuals and the acknowledged summary are removed from the spool after reconciliation");
        }
        finally
        {
            await app2.StopAsync();
            await app2.DisposeAsync();
        }
    }

    // ------------------------------------------------------------------
    // Scenario 7: one immutable receipt per closed summary across a transient retry.
    // ------------------------------------------------------------------
    private static async Task Scenario7(string dir)
    {
        Directory.CreateDirectory(dir);
        string spool = Path.Combine(dir, "rate-limit.json");
        var clock = new MutableClock();
        Guid scope = Guid.NewGuid(), recordId = Guid.NewGuid();
        var (users, credentials) = Accounts();
        var probe = new RateLimitProbe();
        var journal = new StubJournal();
        var app = BuildApp(dir, clock, scope, users, credentials, probe, journal, spool, 1, 60, 60000, null);
        await app.StartAsync();
        try
        {
            var buffer = app.Services.GetRequiredService<IRateLimitAuditBuffer>();
            var captureTime = clock.Now;
            var request = new RateLimitRejectionRequest(Guid.NewGuid(), captureTime, "read_record", recordId, null);
            var first = await buffer.CaptureAsync(request, default);
            Guid o = Guid.NewGuid();
            await buffer.RecordOutcomeAsync(first.DecisionEventId!.Value,
                HospitalApi.AuditEventFactory.CreateRateLimitOutcome(request, o, clock.Now), default);
            Check(first.Status == RateLimitCaptureStatus.QueuedIndividual,
                "Scenario 7: first rejection is queued individually (MaxQueueDepth=1)");
            var second = await buffer.CaptureAsync(
                new RateLimitRejectionRequest(Guid.NewGuid(), clock.Now, "read_record", recordId, null), default);
            Check(second.Status == RateLimitCaptureStatus.AggregatedOverflow && second.SummaryEventId is not null,
                "Scenario 7: second rejection overflows into the interval summary");

            clock.Now += TimeSpan.FromSeconds(61);
            probe.SummaryTransient = true; // fail only the first rate_limit_summary submission
            var worker = app.Services.GetRequiredService<RateLimitAuditWorker>();
            await worker.DrainOnceAsync(default);
            Guid summaryId = second.SummaryEventId!.Value;
            Check(probe.Attempts.GetValueOrDefault(summaryId) == 2,
                "Scenario 7: transient failure retries the closed summary exactly once");
            var attemptJson = probe.AttemptJsons[summaryId].ToArray();
            Check(attemptJson.Length == 2 && attemptJson[0] == attemptJson[1],
                "Scenario 7: the retry submits the exact same immutable EventId and EventJson");
            Check(probe.Confirmed.Count(item => item.EventId == summaryId) == 1 &&
                journal.Items.ContainsKey(summaryId) && journal.Acknowledged.ContainsKey(summaryId),
                "Scenario 7: exactly one independent receipt and one journal acknowledgment for the closed summary");

            await worker.DrainOnceAsync(default);
            Check(probe.Attempts.GetValueOrDefault(summaryId) == 2 &&
                probe.Confirmed.Count(item => item.EventId == summaryId) == 1,
                "Scenario 7: a second drain does not resubmit or duplicate the summary receipt");

            var summary = JsonSerializer.Deserialize<JsonElement>(probe.Confirmed.Single(item => item.EventId == summaryId).EventJson);
            long intervalTicks = TimeSpan.FromSeconds(60).Ticks;
            var expectedStart = new DateTimeOffset(captureTime.UtcTicks / intervalTicks * intervalTicks, TimeSpan.Zero);
            Check(Field(summary, "eventType") == "rate_limit_summary" &&
                summary.GetProperty("requestId").GetGuid() == summaryId &&
                summary.GetProperty("intervalStartUtc").GetDateTimeOffset() == expectedStart &&
                summary.GetProperty("intervalEndUtc").GetDateTimeOffset() == expectedStart.AddSeconds(60) &&
                summary.GetProperty("rejectedCount").GetInt64() == 1,
                "Scenario 7: summary payload keeps eventType, requestId == eventId, exact interval and rejectedCount");
            Check(!probe.Confirmed.Any(item => item.RequestId == summaryId && EventType(item) == "outcome") &&
                !journal.Items.Values.Any(item => item.RequestId == summaryId && EventType(item) == "outcome"),
                "Scenario 7: zero outcome events exist for the summary eventId");

            Check(first.DecisionEventId is { } d &&
                journal.Items.ContainsKey(d) && journal.Items.ContainsKey(o) &&
                journal.Acknowledged.ContainsKey(d) && journal.Acknowledged.ContainsKey(o) &&
                probe.Confirmed.Count(item => item.EventId == d) == 1 && probe.Confirmed.Count(item => item.EventId == o) == 1,
                "Scenario 7: the queued individual decision and outcome are also delivered exactly once");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    // ------------------------------------------------------------------
    private static Guid RequestId(HttpResponseMessage response) => Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
    private static string? Field(JsonElement value, string name) => value.GetProperty(name).GetString();
    private static string? EventType(EvidenceSubmission item) => Field(JsonSerializer.Deserialize<JsonElement>(item.EventJson), "eventType");
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        Console.WriteLine("PASS: " + label);
    }

    private sealed class RateLimitProbe : IReceiptService
    {
        public TaskCompletionSource? BackgroundGate;   // blocks background rejection/summary delivery
        public TaskCompletionSource? ForegroundGate;     // blocks foreground submissions when set
        public TaskCompletionSource? ForegroundEntered;
        public bool SummaryTransient;                   // fail the first rate_limit_summary submission
        public readonly ConcurrentQueue<EvidenceSubmission> Confirmed = new();
        public readonly ConcurrentDictionary<Guid, int> Attempts = new();
        public readonly ConcurrentDictionary<Guid, ConcurrentQueue<string>> AttemptJsons = new();

        public async Task SubmitAndVerifyAsync(EvidenceSubmission item, CancellationToken token)
        {
            var attempt = Attempts.AddOrUpdate(item.EventId, 1, (_, previous) => previous + 1);
            AttemptJsons.GetOrAdd(item.EventId, _ => new ConcurrentQueue<string>()).Enqueue(item.EventJson);
            var body = JsonSerializer.Deserialize<JsonElement>(item.EventJson);
            var eventType = Field(body, "eventType")!;
            var stage = body.TryGetProperty("stage", out var s) ? s.GetString() : null;
            bool background = eventType == "rate_limit_summary" || stage == "rate_limited";
            if (background && BackgroundGate is { } gate) await gate.Task.WaitAsync(token);
            if (!background && ForegroundGate is { } foreground)
            {
                ForegroundEntered?.TrySetResult();
                await foreground.Task.WaitAsync(token);
            }
            if (SummaryTransient && eventType == "rate_limit_summary" && attempt == 1)
                throw new HttpRequestException(HttpRequestError.ConnectionError);
            Confirmed.Enqueue(item);
        }
    }

    private sealed class ToggleStore : IRateLimitAuditStore, IDisposable
    {
        public IRateLimitAuditStore? Inner;
        public volatile bool Fail;
        public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct)
        {
            if (Fail || Inner is null) throw new IOException("Synthetic durable capture failure");
            return Inner.CaptureAsync(rejection, ct);
        }
        public Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct) =>
            Inner!.RecordOutcomeAsync(decisionEventId, outcome, ct);
        public Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct) => Inner!.CloseElapsedSummariesAsync(nowUtc, ct);
        public Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct) => Inner!.ReadSnapshotAsync(ct);
        public Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct) =>
            Inner!.MarkAsync(rowId, part, acknowledged, ct);
        public Task CompleteAsync(Guid rowId, bool summary, CancellationToken ct) => Inner!.CompleteAsync(rowId, summary, ct);
        public void Dispose() => (Inner as IDisposable)?.Dispose();
    }
}
