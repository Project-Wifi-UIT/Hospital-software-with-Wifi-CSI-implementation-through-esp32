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
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Threading.RateLimiting;
using HospitalApi;
using AuditEventFactory = HospitalApi.AuditEventFactory;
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
        await OpenSummaryIntegrity(Path.Combine(work, "summary-integrity"));
        await OpenSummaryRollback(Path.Combine(work, "summary-rollback"));
        await LegacySpoolMigration(Path.Combine(work, "legacy-spool"));
        await MalformedSpoolRow(Path.Combine(work, "malformed-spool"));
        await OutcomeRetry(Path.Combine(work, "outcome-retry"));
        await DeliveryCheckpoints(Path.Combine(work, "checkpoints"));
        await CommitBoundary(Path.Combine(work, "commit"));
        await ResponseOutcomes(Path.Combine(work, "outcomes"));
        await SharedTransport(Path.Combine(work, "transport"), foregroundFirst: true);
        await SharedTransport(Path.Combine(work, "transport-slot"), foregroundFirst: false);
        await PathCollisions(Path.Combine(work, "path-collisions"));
    }

    // ------------------------------------------------------------------
    private static WebApplication BuildApp(string dir, MutableClock clock, Guid scope, MemoryRepository users,
        MemoryAuthenticators credentials, IReceiptService receipts, IAuditJournal journal,
        string spoolPath, int maxDepth, int intervalSeconds, int workerPollMs, ToggleStore? storeToggle,
        Action<IServiceCollection>? configure = null, params string[] settings)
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
            .. settings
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
            configure?.Invoke(services);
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
                var snapshot = doc.RootElement.GetProperty("rate-limit-audit-v2");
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
            var snapshot = doc.RootElement.GetProperty("rate-limit-audit-v2");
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
            var snapshot = doc.RootElement.GetProperty("rate-limit-audit-v2");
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
    private sealed class Fixture(string dir)
    {
        public readonly MutableClock Clock = new() { Now = new DateTimeOffset(2026, 1, 1, 12, 0, 5, TimeSpan.Zero) };
        public readonly Guid Scope = Guid.NewGuid();
        public readonly RateLimitProbe Probe = new();
        public readonly StubJournal Journal = new();
        public readonly (MemoryRepository Users, MemoryAuthenticators Credentials) Accounts = RateLimitSummaryChecks.Accounts();
        public string Spool => Path.Combine(dir, "rate-limit.json");

        public WebApplication Host(Action<IServiceCollection>? configure = null, params string[] settings)
        {
            Directory.CreateDirectory(dir);
            return BuildApp(dir, Clock, Scope, Accounts.Users, Accounts.Credentials, Probe, Journal, Spool,
                1, 60, 60000, null, configure, settings);
        }

        public async Task<WebApplication> Start()
        {
            var app = Host();
            await app.StartAsync();
            return app;
        }

        public void Delivered(Guid id) => Check(Journal.Acknowledged.ContainsKey(id) && Journal.Items.ContainsKey(id) &&
            Probe.Confirmed.Count(e => e.EventId == id) == 1, $"Journal and receipt confirmed event {id} once");

        public void Unsubmitted(Guid id) => Check(!Journal.Items.ContainsKey(id) && !Probe.AttemptJsons.ContainsKey(id) &&
            !Probe.Confirmed.Any(e => e.EventId == id), $"Event {id} stayed out of journal and transport");
    }

    private static RateLimitRejectionRequest Rejection(MutableClock clock) =>
        new(Guid.NewGuid(), clock.Now, "read_record", Guid.NewGuid(), null);

    private static async Task<RateLimitCaptureResult> Capture(WebApplication host, MutableClock clock, bool recordOutcome = false)
    {
        var request = Rejection(clock);
        var buffer = host.Services.GetRequiredService<IRateLimitAuditBuffer>();
        var result = await buffer.CaptureAsync(request, default);
        if (recordOutcome)
            await buffer.RecordOutcomeAsync(result.DecisionEventId!.Value,
                AuditEventFactory.CreateRateLimitOutcome(request, Guid.NewGuid(), clock.Now), default);
        return result;
    }

    private static Task Drain(WebApplication host) =>
        host.Services.GetRequiredService<RateLimitAuditWorker>().DrainOnceAsync(default);

    private static IRateLimitAuditStore Store(WebApplication host) => host.Services.GetRequiredService<IRateLimitAuditStore>();

    private static async Task<JsonObject> SpoolDocument(Fixture fixture) =>
        JsonNode.Parse(await File.ReadAllTextAsync(fixture.Spool))!.AsObject();

    private static async Task OpenSummaryIntegrity(string dir)
    {
        var f = new Fixture(dir);
        Guid original, future = Guid.NewGuid();
        await using (var first = await f.Start())
        {
            await Capture(first, f.Clock);
            original = (await Capture(first, f.Clock)).SummaryEventId!.Value;
            Check((await Capture(first, f.Clock)).SummaryEventId == original, "Both overflows use one interval");
            await first.StopAsync();
        }
        var document = await SpoolDocument(f);
        var summaries = document["rate-limit-audit-v2"]!["summaries"]!.AsArray();
        var row = summaries.Single()!;
        var window = row["window"]!;
        Check((long)window["rejectedCount"]! == 2, "Initial window contains two rejections");
        window["rejectedCount"] = 99;
        var other = row.DeepClone();
        other["window"]!["eventId"] = future;
        other["window"]!["rejectedCount"] = 50;
        other["window"]!["intervalEndUtc"] = window["intervalEndUtc"]!.GetValue<DateTimeOffset>().AddDays(10);
        other["openProof"] = null;
        summaries.Add(other);
        await File.WriteAllTextAsync(f.Spool, document.ToJsonString());

        await using var second = await f.Start();
        var authentic = (await Capture(second, f.Clock)).SummaryEventId!.Value;
        f.Clock.Now = f.Clock.Now.AddSeconds(61);
        await Drain(second);
        var remaining = (await SpoolDocument(f))["rate-limit-audit-v2"]!["summaries"]!.AsArray();
        Check(remaining.Count == 2 && remaining.All(s => (string?)s!["status"] == "tampered") &&
            remaining.Select(s => s!["window"]!["eventId"]!.GetValue<Guid>()).ToHashSet().SetEquals([original, future]),
            "Spool quarantines both corrupt windows, including the future interval");
        f.Unsubmitted(original);
        f.Unsubmitted(future);
        f.Delivered(authentic);
        var delivered = f.Probe.Confirmed.Single(e => EventType(e) == "rate_limit_summary");
        Check(delivered.EventId == authentic && JsonSerializer.Deserialize<JsonElement>(delivered.EventJson)
            .GetProperty("rejectedCount").GetInt64() == 1, "Only the new single-rejection summary was delivered");
        await second.StopAsync();
    }

    private static async Task OpenSummaryRollback(string dir)
    {
        var f = new Fixture(dir);
        await using var app = await f.Start();
        await Capture(app, f.Clock, recordOutcome: true);
        var original = (await Capture(app, f.Clock)).SummaryEventId!.Value;
        var snapshot = await File.ReadAllTextAsync(f.Spool);
        await Capture(app, f.Clock);
        await Capture(app, f.Clock);
        Check((await Store(app).ReadSnapshotAsync(default)).Summaries.Single() is { Window.RejectedCount: 3 },
            "Running file store observed three rejections before rollback");
        await File.WriteAllTextAsync(f.Spool, snapshot);
        var fresh = (await Capture(app, f.Clock)).SummaryEventId!.Value;
        f.Clock.Now = f.Clock.Now.AddSeconds(61);
        await Drain(app);
        var quarantined = (await Store(app).ReadSnapshotAsync(default)).Summaries.Single();
        Check(quarantined.Status == "tampered" && quarantined.Window.EventId == original && original != fresh,
            "Running file store quarantines a previously valid lower count");
        f.Unsubmitted(original);
        f.Delivered(fresh);
        Check(JsonDocumentCount(f.Probe.Confirmed.Single(e => e.EventId == fresh)) == 1,
            "Fresh file summary attests exactly one rejection");
        await app.StopAsync();
    }

    private static long JsonDocumentCount(EvidenceSubmission summary) =>
        JsonSerializer.Deserialize<JsonElement>(summary.EventJson).GetProperty("rejectedCount").GetInt64();

    private static async Task LegacySpoolMigration(string dir)
    {
        var f = new Fixture(dir);
        var request = Rejection(f.Clock);
        var decision = AuditEventFactory.CreateRateLimitDecision(request, Guid.NewGuid());
        var outcome = AuditEventFactory.CreateRateLimitOutcome(request, Guid.NewGuid(), request.RecordedAtUtc);
        var window = OverflowSummary.NewWindow(f.Clock.Now, TimeSpan.FromMinutes(1)) with { RejectedCount = 7 };
        string legacy;
        await using (var initial = await f.Start())
        {
            var proof = new AuditReplayProof(initial.Services.GetRequiredService<IDataProtectionProvider>());
            object Entry(EvidenceSubmission submission) =>
                new { submission, proof = proof.Seal(submission), journaled = false, evidenceAcknowledged = false };
            legacy = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["rate-limit-audit"] = new
                {
                    individuals = new[] { new { decision = Entry(decision), outcome = Entry(outcome) } },
                    summaries = new[] { new { window = new { window.EventId, window.IntervalStartUtc,
                        window.IntervalEndUtc, window.RejectedCount }, status = "open" } }
                }
            }, JsonSerializerOptions.Web);
            await initial.StopAsync();
        }
        await File.WriteAllTextAsync(f.Spool, legacy);
        for (int boot = 1; boot <= 2; boot++)
        {
            await using var app = await f.Start();
            if (boot == 1) f.Clock.Now = f.Clock.Now.AddSeconds(61);
            await Drain(app);
            f.Delivered(decision.EventId);
            f.Unsubmitted(outcome.EventId);
            f.Unsubmitted(window.EventId);
            Check(f.Journal.Items.Values.Single() == decision && f.Probe.Confirmed.Single() == decision &&
                f.Probe.Attempts[decision.EventId] == 1, $"Legacy spool boot {boot} delivers only the verified decision once");
            var quarantine = await ((FileRateLimitAuditStore)Store(app)).ReadQuarantinedAsync(default);
            Check(quarantine.Single().GetProperty("kind").GetString() == "legacy_rate_limit_audit",
                "Legacy spool remains in quarantine");
            await app.StopAsync();
        }
    }

    private static async Task MalformedSpoolRow(string dir)
    {
        var f = new Fixture(dir);
        const string depth = "--Audit:RateLimit:MaxQueueDepth=5";
        Guid healthy, healthyOutcome, corrupt;
        await using (var first = f.Host(null, depth))
        {
            await first.StartAsync();
            healthy = (await Capture(first, f.Clock, recordOutcome: true)).DecisionEventId!.Value;
            healthyOutcome = (await Store(first).ReadSnapshotAsync(default)).Individuals.Single().Outcome!.Submission.EventId;
            corrupt = (await Capture(first, f.Clock)).DecisionEventId!.Value;
            await first.StopAsync();
        }
        var document = await SpoolDocument(f);
        var bucket = document["rate-limit-audit-v2"]!;
        var damaged = bucket["individuals"]!.AsArray().Single(row =>
            row!["decision"]!["submission"]!["eventId"]!.GetValue<Guid>() == corrupt)!;
        damaged["decision"]!["proof"] = "###bad-base64###";
        var window = OverflowSummary.NewWindow(f.Clock.Now, TimeSpan.FromMinutes(1));
        bucket["summaries"]!.AsArray().Add(JsonSerializer.SerializeToNode(
            new { window, status = "open", openProof = "!!!not-valid-base64!!!" }, JsonSerializerOptions.Web));
        await File.WriteAllTextAsync(f.Spool, document.ToJsonString());

        await using var second = f.Host(null, depth);
        await second.StartAsync();
        var fresh = await Capture(second, f.Clock, recordOutcome: true);
        Check(fresh.Status == RateLimitCaptureStatus.QueuedIndividual, "Malformed peers do not block individual capture");
        var freshOutcome = (await Store(second).ReadSnapshotAsync(default)).Individuals
            .Single(row => row.Decision.Submission.EventId == fresh.DecisionEventId).Outcome!.Submission.EventId;
        f.Clock.Now = f.Clock.Now.AddSeconds(61);
        await Drain(second);
        foreach (var id in new[] { healthy, healthyOutcome, fresh.DecisionEventId!.Value, freshOutcome }) f.Delivered(id);
        f.Unsubmitted(corrupt);
        f.Unsubmitted(window.EventId);
        var quarantine = await ((FileRateLimitAuditStore)Store(second)).ReadQuarantinedAsync(default);
        Check(quarantine.Count == 2 && quarantine.Any(row => row.TryGetProperty("decision", out var entry) &&
            entry.GetProperty("submission").GetProperty("eventId").GetGuid() == corrupt) &&
            quarantine.Any(row => row.TryGetProperty("window", out var w) && w.GetProperty("eventId").GetGuid() == window.EventId),
            "Both malformed proof rows are individually identifiable in quarantine");
        var remaining = await Store(second).ReadSnapshotAsync(default);
        Check(remaining.Individuals.Count == 0 && remaining.Summaries.Count == 0, "Healthy staging drains despite malformed peers");
        await second.StopAsync();
    }

    private static async Task OutcomeRetry(string dir)
    {
        var f = new Fixture(dir);
        Directory.CreateDirectory(dir);
        var toggle = new ToggleStore { FailOutcome = true };
        var attempted = new TaskCompletionSource<EvidenceSubmission>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = BuildApp(dir, f.Clock, f.Scope, f.Accounts.Users, f.Accounts.Credentials,
            f.Probe, f.Journal, f.Spool, 1, 60, 60000, toggle, services =>
                services.AddSingleton<IRateLimitAuditBuffer>(sp =>
                    new ObservedOutcomeBuffer(sp.GetRequiredService<RateLimitAuditBuffer>(), attempted)));
        await app.StartAsync();
        using var http = Client(app);
        string session = Session(app, f.Accounts.Users, f.Accounts.Credentials);
        using var warm = await Send(http, session, "/health", true);
        warm.EnsureSuccessStatusCode();
        async Task<Guid> Reject()
        {
            using var response = await Send(http, session, "/api/clinical/records/" + Guid.NewGuid().ToString("N"), true);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Check((int)response.StatusCode == 429 && Field(body, "code") == "RATE_LIMITED", "Burst returns RATE_LIMITED");
            return RequestId(response);
        }
        var first = await Reject();
        // Kestrel can finish sending the body before the middleware finishes recording its outcome.
        var failed = await attempted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Reject();
        var state = await Store(app).ReadSnapshotAsync(default);
        var row = state.Individuals.Single();
        Check(row.Decision.Submission.RequestId == first && row.Outcome is null && state.Summaries.Single().Window.RejectedCount == 1,
            "Failed outcome retains its slot and the next rejection overflows");
        toggle.FailOutcome = false;
        await Drain(app);
        f.Delivered(row.Decision.Submission.EventId);
        f.Delivered(failed.EventId);
        var payload = JsonSerializer.Deserialize<JsonElement>(failed.EventJson);
        Check(failed.RequestId == first && Field(payload, "reason") == "error_response_finished" &&
            payload.GetProperty("httpStatus").GetInt32() == 429 && f.Journal.Items[failed.EventId] == failed &&
            f.Probe.Confirmed.Single(e => e.EventId == failed.EventId) == failed &&
            (await Store(app).ReadSnapshotAsync(default)).Individuals.Count == 0,
            "In-process retry acknowledges the exact failed 429 outcome and frees its slot");
        var next = await Reject();
        state = await Store(app).ReadSnapshotAsync(default);
        Check(state.Individuals.Single().Decision.Submission.RequestId == next && state.Summaries.Single().Window.RejectedCount == 1,
            "Same running host reuses the individual slot");
        await app.StopAsync();
    }

    private static async Task DeliveryCheckpoints(string dir)
    {
        var f = new Fixture(dir);
        f.Probe.BackgroundGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid[] ids;
        await using (var first = await f.Start())
        {
            await Capture(first, f.Clock, recordOutcome: true);
            await Capture(first, f.Clock);
            f.Clock.Now = f.Clock.Now.AddSeconds(61);
            await Store(first).CloseElapsedSummariesAsync(f.Clock.Now, default);
            var snapshot = await Store(first).ReadSnapshotAsync(default);
            var individual = snapshot.Individuals.Single();
            ids = [individual.Decision.Submission.EventId, individual.Outcome!.Submission.EventId,
                snapshot.Summaries.Single().Delivery!.Submission.EventId];
            foreach (var id in ids) f.Unsubmitted(id);
            await first.StopAsync();
        }
        var document = await SpoolDocument(f);
        var state = document["rate-limit-audit-v2"]!;
        var row = state["individuals"]![0]!;
        foreach (var part in new[] { row["decision"]!, row["outcome"]!, state["summaries"]![0]!["delivery"]! })
        {
            part["journaled"] = true;
            part["evidenceAcknowledged"] = true;
            part["journaledProof"] = null;
            part["acknowledgedProof"] = Convert.ToBase64String([1, 2, 3, 4]);
        }
        await File.WriteAllTextAsync(f.Spool, document.ToJsonString());
        f.Probe.BackgroundGate = null;
        await using var second = await f.Start();
        await Drain(second);
        foreach (var id in ids) f.Delivered(id);
        var remaining = await Store(second).ReadSnapshotAsync(default);
        Check(remaining.Individuals.Count == 0 && remaining.Summaries.Count == 0,
            "Recovered individual and summary leave staging after verified delivery");
        await second.StopAsync();
    }

    private static async Task ResponseOutcomes(string dir)
    {
        var f = new Fixture(dir);
        Guid orphan, requestId, process;
        void VerifyDecisionOnly()
        {
            f.Delivered(orphan);
            Check(f.Journal.Items.Values.Count(e => e.RequestId == requestId) == 1 &&
                f.Probe.Confirmed.Count(e => e.RequestId == requestId) == 1 &&
                f.Probe.Attempts[orphan] == 1, "Orphan has one decision and no fabricated outcome");
        }
        await using (var first = await f.Start())
        {
            using var aborted = new CancellationTokenSource();
            using var stream = new MemoryStream();
            var ctx = new DefaultHttpContext { RequestServices = first.Services, RequestAborted = aborted.Token };
            ctx.Response.Body = stream;
            ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AuditedRoute("read_record")), "record"));
            ctx.Request.RouteValues["id"] = Guid.NewGuid().ToString("N");
            await ObservationAudit.Invoke(ctx, async context =>
            {
                await (await ObservationAudit.For(context)!.HandleRateLimitedAsync()).ExecuteAsync(context);
                aborted.Cancel();
            });
            await Drain(first);
            var interrupted = f.Probe.Confirmed.Single(e => EventType(e) == "outcome");
            var json = JsonSerializer.Deserialize<JsonElement>(interrupted.EventJson);
            Check(Field(json, "reason") == "response_interrupted" && json.GetProperty("httpStatus").GetInt32() == 429,
                "Client cancellation before completion records an interrupted 429");
            f.Delivered(interrupted.EventId);

            orphan = (await Capture(first, f.Clock)).DecisionEventId!.Value;
            var before = (await Store(first).ReadSnapshotAsync(default)).Individuals.Single();
            requestId = before.Decision.Submission.RequestId;
            process = before.ProcessInstanceId;
            Check(before.Outcome is null, "Unfinished response has no staged outcome");
            await Drain(first);
            VerifyDecisionOnly();
            Check((await Store(first).ReadSnapshotAsync(default)).Individuals.Single().Outcome is null,
                "Current process retains its unfinished response");
            await first.StopAsync();
        }
        await using var second = await f.Start();
        Check(second.Services.GetRequiredService<RateLimitAuditOptions>().ProcessInstanceId != process,
            "Restart creates a new spool owner identity");
        await Drain(second);
        VerifyDecisionOnly();
        Check((await Store(second).ReadSnapshotAsync(default)).Individuals.Count == 0,
            "Restart retires the orphan after its decision was acknowledged");
        await second.StopAsync();
    }

    private static async Task CommitBoundary(string dir)
    {
        foreach (bool slowCommit in new[] { false, true })
        {
            var f = new Fixture(Path.Combine(dir, slowCommit ? "committed" : "cancelled"));
            using var backing = new FileWorkflowStore(f.Spool);
            await using (var app = f.Host(services => services.AddSingleton<IRateLimitAuditStore>(sp =>
            {
                var options = sp.GetRequiredService<RateLimitAuditOptions>();
                var proof = sp.GetRequiredService<AuditReplayProof>();
                if (!slowCommit) return new FileRateLimitAuditStore(options, proof, new SlowWorkflowStore(backing));
                var store = new FileRateLimitAuditStore(options, proof);
                store.BackingFileStore!.OnCommitBoundaryForTests = () => Task.Delay(350);
                return store;
            }), "--Audit:RateLimit:CaptureTimeoutMs=150"))
            {
                await app.StartAsync();
                using var http = Client(app);
                string session = Session(app, f.Accounts.Users, f.Accounts.Credentials);
                using var warm = await Send(http, session, "/health", true);
                warm.EnsureSuccessStatusCode();
                var elapsed = Stopwatch.StartNew();
                using var response = await Send(http, session, "/api/clinical/records/" + Guid.NewGuid().ToString("N"), true);
                var json = await response.Content.ReadFromJsonAsync<JsonElement>();
                Check(slowCommit ? (int)response.StatusCode == 429 && Field(json, "code") == "RATE_LIMITED" &&
                    elapsed.ElapsedMilliseconds >= 350 : (int)response.StatusCode == 503 &&
                    Field(json, "code") == "TEMPORARY_SERVICE_ERROR", "HTTP status agrees with capture commit boundary");
                await app.StopAsync();
                await Task.Delay(200);
                var state = await Store(app).ReadSnapshotAsync(default);
                Check(state.Summaries.Count == 0 && state.Individuals.Count == (slowCommit ? 1 : 0),
                    "Durable record count agrees with the HTTP response");
                if (slowCommit)
                {
                    var item = state.Individuals.Single();
                    var outcome = JsonSerializer.Deserialize<JsonElement>(item.Outcome!.Submission.EventJson);
                    Check(item.Decision.Submission.RequestId == RequestId(response) &&
                        item.Outcome?.Submission.RequestId == RequestId(response) &&
                        Field(outcome, "reason") == "error_response_finished" && outcome.GetProperty("httpStatus").GetInt32() == 429,
                        "Committed 429 has a matching completed response outcome");
                }
            }
            await using var reopened = f.Host();
            Check((await Store(reopened).ReadSnapshotAsync(default)).Individuals.Count == (slowCommit ? 1 : 0),
                "Reopening confirms the committed queue depth");
        }
    }

    private static async Task PathCollisions(string dir)
    {
        var f = new Fixture(dir);
        var alias = Path.Combine(dir, "unused", "..", "WORKFLOW.JSON");
        var workflow = Path.Combine(dir, "workflow.json");
        var alertPath = Path.Combine(dir, "alerts.json");
        foreach (var (workflowPath, rate, alerts) in new[] {
            (workflow, alias, alertPath), (workflow, f.Spool, alias),
            (workflow, f.Spool, Path.Combine(dir, "unused", "..", "RATE-LIMIT.JSON")),
            (f.Spool + ".lock", f.Spool, alertPath), (alertPath + ".lock", f.Spool, alertPath),
            (workflow, alertPath + ".lock", alertPath) })
        {
            try
            {
                await using var host = f.Host(null, "--Workflow:LocalPath=" + workflowPath, "--Audit:RateLimit:SpoolPath=" + rate,
                    "--Audit:Alerts:Enabled=true", "--Audit:Alerts:Environment=fixture", "--Audit:Alerts:SpoolPath=" + alerts);
            }
            catch (InvalidOperationException e) when (e.Message.Contains("separate files", StringComparison.Ordinal))
            {
                Check(true, $"Startup rejects normalized spool collision ({Path.GetFileName(rate)}, {Path.GetFileName(alerts)})");
                continue;
            }
            throw new InvalidOperationException("Startup accepted overlapping audit and workflow paths");
        }
    }

    // Observe contention after each caller has entered the real coordinator.
    private sealed class ObservedTraffic(EvidenceTrafficCoordinator inner) : IEvidenceTrafficCoordinator
    {
        public readonly TaskCompletionSource BothWorkers = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int attempts;
        public IDisposable BeginForegroundRead() => inner.BeginForegroundRead();
        public bool HasForegroundActivity => inner.HasForegroundActivity;
        public Task<IDisposable> AcquireBackgroundSlotAsync(CancellationToken ct)
        {
            var slot = inner.AcquireBackgroundSlotAsync(ct);
            if (Interlocked.Increment(ref attempts) == 2) BothWorkers.TrySetResult();
            return slot;
        }
    }

    private sealed class ConstrainedTransport : IReceiptService, IDisposable
    {
        private readonly SemaphoreSlim capacity = new(2, 2);
        public readonly AsyncLocal<bool> Background = new();
        public readonly TaskCompletionSource ForegroundEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource BackgroundEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ConcurrentQueue<EvidenceSubmission> Confirmed = new();
        public bool HoldForeground;
        private int activeForeground, activeBackground;
        public int MaxBackground, BackgroundDuringForeground;

        public async Task SubmitAndVerifyAsync(EvidenceSubmission item, CancellationToken ct)
        {
            await capacity.WaitAsync(ct);
            bool background = Background.Value;
            try
            {
                if (background)
                {
                    int count = Interlocked.Increment(ref activeBackground);
                    Interlocked.CompareExchange(ref MaxBackground, 1, 0);
                    if (count > 1) Interlocked.Exchange(ref MaxBackground, 2);
                    if (Volatile.Read(ref activeForeground) > 0) Interlocked.Increment(ref BackgroundDuringForeground);
                    if (BackgroundEntered.TrySetResult() && !HoldForeground) await Release.Task.WaitAsync(ct);
                }
                else
                {
                    Interlocked.Increment(ref activeForeground);
                    if (ForegroundEntered.TrySetResult() && HoldForeground) await Release.Task.WaitAsync(ct);
                }
                Confirmed.Enqueue(item);
            }
            finally
            {
                if (background) Interlocked.Decrement(ref activeBackground);
                else Interlocked.Decrement(ref activeForeground);
                capacity.Release();
            }
        }

        public void Dispose() => capacity.Dispose();
    }

    private static async Task SharedTransport(string dir, bool foregroundFirst)
    {
        var f = new Fixture(dir);
        using var transport = new ConstrainedTransport { HoldForeground = foregroundFirst };
        await using var app = f.Host(services =>
        {
            services.AddSingleton<IReceiptService>(transport);
            services.AddSingleton<ObservedTraffic>();
            services.AddSingleton<IEvidenceTrafficCoordinator>(sp => sp.GetRequiredService<ObservedTraffic>());
        }, "--Audit:RateLimit:MaxQueueDepth=2");
        var contended = app.Services.GetRequiredService<ObservedTraffic>().BothWorkers.Task;
        await app.StartAsync();
        using var http = Client(app);
        var cipher = RandomNumberGenerator.GetBytes(64);
        var record = Guid.NewGuid();
        await app.Services.GetRequiredService<IClinicalStore>().SaveAsync(new(new ClinicalEnvelope(record, f.Scope,
            "Observation", cipher, RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16),
            RandomNumberGenerator.GetBytes(64), 0), null, Author: "BV-D001", CreatedAt: f.Clock.Now), null, default);
        for (int i = 0; i < 2; i++)
        {
            await Capture(app, f.Clock, recordOutcome: true);
            await f.Journal.AppendAsync(AuditEventFactory.CreateRateLimitDecision(Rejection(f.Clock), Guid.NewGuid()), default);
        }
        async Task Read()
        {
            using var response = await Send(http, Session(app, f.Accounts.Users, f.Accounts.Credentials),
                "/api/clinical/records/" + record.ToString("N"), false);
            var envelope = await response.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(response.StatusCode == HttpStatusCode.OK && envelope!.Ciphertext.SequenceEqual(cipher),
                "Foreground read used the shared transport and released the expected ciphertext");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!transport.Confirmed.Any(e => e.RequestId == RequestId(response) && EventType(e) == "outcome"))
                await Task.Delay(5, deadline.Token);
            Check(transport.Confirmed.Any(e => e.RequestId == RequestId(response) && EventType(e) == "decision"),
                "Foreground decision and outcome both received transport confirmation");
        }
        async Task Workers()
        {
            transport.Background.Value = true;
            var replay = app.Services.GetRequiredService<AuditReplayWorker>().ReplayOnceAsync(null, default);
            await Task.WhenAll(replay, Drain(app));
        }
        try
        {
            if (foregroundFirst)
            {
                var read = Read();
                await transport.ForegroundEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var workers = Workers();
                await contended.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Delay(375);
                Check(!transport.BackgroundEntered.Task.IsCompleted && !read.IsCompleted,
                    "Both background workers wait throughout a foreground call held beyond 350ms");
                transport.Release.TrySetResult();
                await Task.WhenAll(workers, read);
                Check(transport.BackgroundDuringForeground == 0, "Background submissions respected the foreground lease");
            }
            else
            {
                var workers = Workers();
                await transport.BackgroundEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await contended.WaitAsync(TimeSpan.FromSeconds(5));
                await Read();
                Check(!workers.IsCompleted && transport.MaxBackground == 1,
                    "Foreground read and receipts completed in the second slot while background remained paused");
                transport.Release.TrySetResult();
                await workers;
            }
            Check(transport.MaxBackground == 1 && (await Store(app).ReadSnapshotAsync(default)).Individuals.Count == 0 &&
                f.Journal.Items.Count >= 8 && f.Journal.Items.Keys.All(id => f.Journal.Acknowledged.ContainsKey(id) &&
                    transport.Confirmed.Any(e => e.EventId == id)), "Both workers drained through one shared background slot");
        }
        finally
        {
            transport.Release.TrySetResult();
            await app.StopAsync();
        }
    }

    private static async Task<SqlConnection> ConnectAsHospitalApp(string connection, CancellationToken ct)
    {
        var db = new SqlConnection(connection);
        try
        {
            await db.OpenAsync(ct);
            using var command = new SqlCommand("EXECUTE AS USER = 'hospital_app';", db);
            await command.ExecuteNonQueryAsync(ct);
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    private static async Task<object?> Execute(string connection, string sql, CancellationToken ct, Guid? id = null,
        byte[]? proof = null)
    {
        await using var db = new SqlConnection(connection);
        await db.OpenAsync(ct);
        using var command = new SqlCommand(sql, db);
        if (id.HasValue) command.Parameters.AddWithValue("@id", id.Value);
        if (proof is not null) command.Parameters.Add("@proof", System.Data.SqlDbType.VarBinary, 1024).Value = proof;
        return await command.ExecuteScalarAsync(ct);
    }

    public static async Task RunSql(string migrationDirectory)
    {
        const string localMaster = @"Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=master;Integrated Security=true;Trust Server Certificate=true;Pooling=false";
        var database = "HospitalRateLimitTest_" + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder(localMaster) { InitialCatalog = database }.ConnectionString;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        await Execute(localMaster, $"CREATE DATABASE [{database}]", ct);
        try
        {
            await Execute(connection, "CREATE USER hospital_app WITHOUT LOGIN", ct);
            foreach (var file in new[] { "010-clinical-record-access-events.sql", "011-rate-limit-rejection-audit.sql" })
            {
                var migration = await File.ReadAllTextAsync(Path.Combine(migrationDirectory, file), ct);
                await Execute(connection, migration, ct);
                await Execute(connection, migration, ct);
            }
            await Permissions(connection, "dbo.RateLimitRejectionQueue",
                ["DecisionJson", "DecisionProof", "RequestId", "ProcessInstanceId", "RecordedAtUtc"],
                ["OutcomeEventId", "OutcomeRecordedAtUtc", "OutcomeJson", "OutcomeProof",
                 "DecisionJournaled", "DecisionJournaledProof", "DecisionAcknowledged", "DecisionAcknowledgedProof",
                 "OutcomeJournaled", "OutcomeJournaledProof", "OutcomeAcknowledged", "OutcomeAcknowledgedProof"], ct);
            await Permissions(connection, "dbo.RateLimitOverflowSummaries", ["IntervalStartUtc", "IntervalEndUtc"],
                ["RejectedCount", "OpenProof", "Status", "RecordedAtUtc", "EventJson", "ReplayProof", "Journaled",
                 "JournaledProof", "EvidenceAcknowledged", "AcknowledgedProof"], ct);
            foreach (var table in new[] { "dbo.RateLimitAuditOwners", "dbo.RateLimitCommitSlots" })
                foreach (var permission in new[] { "SELECT", "INSERT", "UPDATE", "DELETE" })
                {
                    int expected = table.EndsWith("CommitSlots", StringComparison.Ordinal) && permission == "DELETE" ? 0 : 1;
                    Check(await Execute(connection, $"EXECUTE AS USER='hospital_app'; SELECT HAS_PERMS_BY_NAME('{table}', 'OBJECT', '{permission}');", ct)
                        is int actual && actual == expected, $"{table} permission {permission} equals {expected}");
                }
            await using (var db = await ConnectAsHospitalApp(connection, ct))
            using (var identity = new SqlCommand("SELECT USER_NAME()", db))
                Check((string?)await identity.ExecuteScalarAsync(ct) == "hospital_app", "Runtime connection executes as hospital_app");
            await SqlQueue(connection, ct);
        }
        finally
        {
            await Execute(localMaster, $"DROP DATABASE [{database}]", CancellationToken.None);
        }
    }

    private static async Task Permissions(string connection, string table, string[] immutable, string[] transitions,
        CancellationToken ct)
    {
        const string asApp = "EXECUTE AS USER = 'hospital_app'; ";
        foreach (var permission in new[] { "SELECT", "INSERT", "DELETE" })
            Check(Convert.ToInt32(await Execute(connection, asApp +
                $"SELECT HAS_PERMS_BY_NAME('{table}', 'OBJECT', '{permission}'); REVERT;", ct)) == 1,
                $"Application has {permission} permission on {table}");
        var updates = (string?)await Execute(connection, asApp + $"""
            SELECT STRING_AGG(subentity_name, ',') FROM sys.fn_my_permissions('{table}', 'OBJECT')
            WHERE permission_name = 'UPDATE'; REVERT;
            """, ct);
        Check(updates is not null && updates.Split(',').ToHashSet().SetEquals(transitions),
            $"Only the expected transition columns allow UPDATE on {table}");
        Check(await Execute(connection, asApp + $"""
            SELECT MAX(HAS_PERMS_BY_NAME('{table}', 'OBJECT', 'UPDATE', name, 'COLUMN'))
            FROM sys.columns WHERE object_id=OBJECT_ID('{table}'); REVERT;
            """, ct) is int update && update == 1, $"Application has effective column UPDATE permission on {table}");
        foreach (var column in immutable)
        {
            try
            {
                await Execute(connection, asApp + $"UPDATE {table} SET {column}={column} WHERE 1=0; REVERT;", ct);
            }
            catch (SqlException ex) when (ex.Number is 229 or 230)
            {
                Check(true, $"Application role cannot update {table}.{column}");
                continue;
            }
            throw new InvalidOperationException($"Immutable column permits UPDATE: {table}.{column}");
        }
    }

    private static async Task SqlQueue(string connection, CancellationToken ct)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["HOSPITAL_DB_CONNECTION"] = connection }).Build();
        var protection = new EphemeralDataProtectionProvider();
        var proof = new AuditReplayProof(protection);
        var clock = new MutableClock();
        var optionsA = new RateLimitAuditOptions(2, TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(5), null, TimeSpan.FromSeconds(15), Guid.NewGuid());
        var optionsB = optionsA with { ProcessInstanceId = Guid.NewGuid() };
        Task<SqlConnection> Connect(CancellationToken token) => ConnectAsHospitalApp(connection, token);
        var storeA = new SqlRateLimitAuditStore(config, optionsA, proof, clock, null, Connect);
        var storeB = new SqlRateLimitAuditStore(config, optionsB, proof, clock, null, Connect);
        var probe = new RateLimitProbe();
        var journal = new SqlAuditJournal(config, protection, NullLogger<SqlAuditJournal>.Instance, Connect);
        var delivery = new AuditDelivery(probe, journal, NullLogger<AuditDelivery>.Instance, clock);
        var bufferA = new RateLimitAuditBuffer(storeA, optionsA, delivery, journal, NullLogger<RateLimitAuditBuffer>.Instance);
        using var traffic = new EvidenceTrafficCoordinator();
        using var worker = new RateLimitAuditWorker(storeB, optionsB, proof, delivery, journal, traffic, clock,
            NullLogger<RateLimitAuditWorker>.Instance);
        async Task<int> Count(string sql, Guid? id = null) => Convert.ToInt32(await Execute(connection, sql, ct, id));
        const string queueCount = "SELECT COUNT(*) FROM dbo.RateLimitRejectionQueue";
        const string summaryCount = "SELECT COUNT(*) FROM dbo.RateLimitOverflowSummaries";
        const string eventCount = "SELECT COUNT(*) FROM dbo.ClinicalRecordAccessEvents WHERE EventId=@id";
        const string acknowledged = "SELECT COUNT(*) FROM dbo.ClinicalRecordAccessEvents WHERE EvidenceAcknowledged=1";
        bool missing = false;
        try { await journal.AcknowledgeAsync(Guid.NewGuid(), ct); }
        catch (InvalidOperationException) { missing = true; }
        Check(missing, "SQL acknowledgment requires an existing journal event");

        var captures = await Task.WhenAll(Enumerable.Range(0, 24).Select(async index =>
        {
            var request = Rejection(clock);
            var result = await (index % 2 == 0 ? storeA : storeB).CaptureAsync(request, ct);
            return (request, result);
        }));
        var queued = captures.Where(c => c.result.Status == RateLimitCaptureStatus.QueuedIndividual).ToArray();
        var state = await storeA.ReadSnapshotAsync(ct);
        var summary = state.Summaries.Single();
        Check(queued.Length == 2 && captures.Count(c => c.result.Status == RateLimitCaptureStatus.AggregatedOverflow &&
            c.result.SummaryEventId == summary.Window.EventId) == 22 && await Count(queueCount) == 2 &&
            summary.Status == "open" && summary.Window.RejectedCount == 22 && proof.MatchesOpenSummary(summary.Window, summary.OpenProof),
            "Concurrent SQL writers respect queue depth two and sign one 22-rejection interval");
        var recorded = clock.Now.AddSeconds(2);
        var ids = new HashSet<Guid> { summary.Window.EventId };
        foreach (var (request, result) in queued)
        {
            var outcome = AuditEventFactory.CreateRateLimitOutcome(request, Guid.NewGuid(), recorded);
            ids.Add(outcome.EventId);
            ids.Add(result.DecisionEventId!.Value);
            await storeA.RecordOutcomeAsync(result.DecisionEventId.Value, outcome, ct);
        }
        state = await storeB.ReadSnapshotAsync(ct);
        Check(state.Individuals.Count == 2 && state.Individuals.All(i => i.Outcome?.Submission.RecordedAtUtc == recorded),
            "Both SQL outcomes retain their own recording time");
        clock.Now = clock.Now.AddSeconds(61);
        await worker.DrainOnceAsync(ct);
        Check(await Count(acknowledged) == 5 && probe.Confirmed.Count == 5 &&
            ids.SetEquals(probe.Confirmed.Select(e => e.EventId)) && await Count(queueCount) == 0 && await Count(summaryCount) == 0,
            "SQL reconciliation acknowledges two decisions, two outcomes and one summary and empties staging");

        async Task<Guid> CaptureComplete()
        {
            var request = Rejection(clock);
            var result = await storeA.CaptureAsync(request, ct);
            var id = result.DecisionEventId!.Value;
            await storeA.RecordOutcomeAsync(id, AuditEventFactory.CreateRateLimitOutcome(request, Guid.NewGuid(), clock.Now), ct);
            return id;
        }
        await CaptureComplete();
        await CaptureComplete();
        var damaged = (await storeA.CaptureAsync(Rejection(clock), ct)).SummaryEventId!.Value;
        await Execute(connection, "UPDATE dbo.RateLimitOverflowSummaries SET RejectedCount=999 WHERE EventId=@id", ct, damaged);
        var fresh = (await storeB.CaptureAsync(Rejection(clock), ct)).SummaryEventId!.Value;
        state = await storeA.ReadSnapshotAsync(ct);
        Check(state.Summaries.Single(s => s.Window.EventId == damaged).Status == "tampered" &&
            state.Summaries.Single(s => s.Window.EventId == fresh) is { Status: "open", Window.RejectedCount: 1 },
            "SQL isolates the damaged interval and opens a clean single-rejection summary");
        clock.Now = clock.Now.AddSeconds(61);
        await worker.DrainOnceAsync(ct);
        Check(await Count(eventCount, damaged) == 0 && !probe.AttemptJsons.ContainsKey(damaged) &&
            await Count(acknowledged + " AND EventId=@id", fresh) == 1 && probe.Confirmed.Count(e => e.EventId == fresh) == 1 &&
            await Count(summaryCount) == 1 && await Count(queueCount) == 0,
            "SQL delivers only the clean summary and retains the quarantine row");

        var checkpoint = await CaptureComplete();
        Check(await Count(eventCount, checkpoint) == 0, "Checkpoint fixture begins before the journal append");
        await Execute(connection, """
            UPDATE dbo.RateLimitRejectionQueue SET DecisionJournaled=1, DecisionJournaledProof=0x0102,
                DecisionAcknowledged=1, DecisionAcknowledgedProof=0x0304 WHERE DecisionEventId=@id
            """, ct, checkpoint);
        await worker.DrainOnceAsync(ct);
        Check(await Count(acknowledged + " AND EventId=@id", checkpoint) == 1 &&
            probe.Confirmed.Count(e => e.EventId == checkpoint) == 1 && await Count(queueCount) == 0,
            "SQL ignores invalid checkpoint proofs and verifies the decision before retiring the row");

        var orphan = Rejection(clock);
        var decision = (await storeA.CaptureAsync(orphan, ct)).DecisionEventId!.Value;
        foreach (int age in new[] { 0, 16 })
        {
            clock.Now = orphan.RecordedAtUtc.AddSeconds(age);
            await worker.DrainOnceAsync(ct);
            Check(await Count(acknowledged + " AND EventId=@id", decision) == 1 &&
                await Count("SELECT COUNT(*) FROM dbo.ClinicalRecordAccessEvents WHERE RequestId=@id", orphan.RequestId) == 1 &&
                probe.Confirmed.Count(e => e.RequestId == orphan.RequestId) == 1 && probe.Attempts[decision] == 1 &&
                await Count(queueCount) == (age == 0 ? 1 : 0), $"SQL orphan at {age}s respects grace without inventing an outcome");
        }

        var splitOutcome = AuditEventFactory.CreateRateLimitOutcome(orphan, Guid.NewGuid(), clock.Now);
        await bufferA.RecordOutcomeAsync(decision, splitOutcome, ct);
        var pending = (await journal.PendingAsync(null, ct)).Items.Single();
        Check(pending == splitOutcome && await Count(eventCount + " AND EvidenceAcknowledged=0", pending.EventId) == 1,
            "Late outcome for retired decision is durably pending");
        using (var deadline = new ReceiptWindow(ct))
            Check(await delivery.SendAsync(pending, deadline), "Replay submits the late outcome");
        await journal.AcknowledgeAsync(pending.EventId, ct);
        Check((await journal.PendingAsync(null, ct)).Items.Count == 0 &&
            await Count(acknowledged + " AND RequestId=@id", orphan.RequestId) == 2 &&
            probe.Confirmed.Count(e => e.EventId == decision) == 1 && probe.Confirmed.Count(e => e == splitOutcome) == 1,
            "Retired decision and late outcome both have acknowledgments");

        var live = Rejection(clock);
        var liveId = (await storeA.CaptureAsync(live, ct)).DecisionEventId!.Value;
        clock.Now = clock.Now.AddSeconds(10);
        await storeA.RenewOwnerLeaseAsync(clock.Now, ct);
        clock.Now = clock.Now.AddSeconds(10);
        await worker.DrainOnceAsync(ct);
        Check(await Count(acknowledged + " AND EventId=@id", liveId) == 1 &&
            await Count("SELECT COUNT(*) FROM dbo.ClinicalRecordAccessEvents WHERE RequestId=@id", live.RequestId) == 1 &&
            probe.Confirmed.Single(e => e.RequestId == live.RequestId).EventId == liveId &&
            await Count(queueCount + " WHERE DecisionEventId=@id AND OutcomeEventId IS NULL", liveId) == 1,
            "Renewed owner lease protects an unfinished response beyond grace");
        var lateLiveOutcome = AuditEventFactory.CreateRateLimitOutcome(live, Guid.NewGuid(), clock.Now);
        await bufferA.RecordOutcomeAsync(liveId, lateLiveOutcome, ct);
        await worker.DrainOnceAsync(ct);
        Check(await Count(acknowledged + " AND EventId=@id", lateLiveOutcome.EventId) == 1 &&
            probe.Confirmed.Count(e => e == lateLiveOutcome) == 1 && probe.Attempts[liveId] == 1 && await Count(queueCount) == 0,
            "Completed live response drains once and releases its slot");

        const string slots = "SELECT COUNT(*) FROM dbo.RateLimitCommitSlots";
        var before = (await Count(queueCount), await Count(summaryCount), await Count(slots));
        var cancelled = await bufferA.CaptureAsync(Rejection(clock), new CancellationToken(canceled: true));
        Check(cancelled.Status == RateLimitCaptureStatus.CaptureFailed &&
            before == (await Count(queueCount), await Count(summaryCount), await Count(slots)),
            "Pre-commit cancellation leaves queue, summary and commit-slot counts unchanged");

        async Task<RateLimitCaptureResult> LoseCommitAck(RateLimitRejectionRequest request)
        {
            bool injected = false;
            storeA.OnAfterCommitForTests = () =>
            {
                injected = true;
                throw new IOException("Simulated lost SQL commit ACK");
            };
            try
            {
                var result = await bufferA.CaptureAsync(request, ct);
                Check(injected, "Post-commit failure hook fired");
                return result;
            }
            finally { storeA.OnAfterCommitForTests = null; }
        }
        var individual = Rejection(clock);
        var reconciled = await LoseCommitAck(individual);
        Check(reconciled.Status == RateLimitCaptureStatus.QueuedIndividual &&
            await Execute(connection, "SELECT DecisionEventId FROM dbo.RateLimitRejectionQueue WHERE RequestId=@id", ct,
                individual.RequestId) is Guid stored && stored == reconciled.DecisionEventId,
            "Lost individual commit acknowledgment reconciles to the durable decision ID");
        await CaptureComplete();
        var original = (await storeA.CaptureAsync(Rejection(clock), ct)).SummaryEventId!.Value;
        const string readCount = "SELECT RejectedCount FROM dbo.RateLimitOverflowSummaries WHERE EventId=@id";
        Check(await Count(readCount, original) == 1, "Rollback fixture begins with one overflow");
        var firstProof = (byte[])(await Execute(connection, "SELECT OpenProof FROM dbo.RateLimitOverflowSummaries WHERE EventId=@id",
            ct, original))!;
        var overflow = Rejection(clock);
        var slotCount = await Count(slots);
        var increment = await LoseCommitAck(overflow);
        Check(increment.Status == RateLimitCaptureStatus.AggregatedOverflow && increment.SummaryEventId == original &&
            await Count(readCount, original) == 2 && await Count(slots) == slotCount + 1,
            "Lost overflow commit acknowledgment reconciles exactly one increment through its commit slot");
        foreach (var table in new[] { "dbo.RateLimitOverflowSummaries", "dbo.RateLimitCommitSlots" })
            Check(await Count($"SELECT CASE WHEN (SELECT * FROM {table} FOR JSON PATH) LIKE '%' + CONVERT(nvarchar(36), @id) + '%' THEN 1 ELSE 0 END",
                overflow.RequestId) == 0, $"Overflow request ID stays out of {table}");
        await storeA.CaptureAsync(Rejection(clock), ct);
        Check(await Count(readCount, original) == 3, "SQL store observed count three before rollback");
        await Execute(connection, "UPDATE dbo.RateLimitOverflowSummaries SET RejectedCount=1, OpenProof=@proof WHERE EventId=@id",
            ct, original, firstProof);
        var replacement = (await storeA.CaptureAsync(Rejection(clock), ct)).SummaryEventId!.Value;
        Check(replacement != original && await Count(summaryCount + " WHERE EventId=@id AND Status='open' AND RejectedCount=1", replacement) == 1,
            "Running SQL store starts a fresh one-rejection window after rollback");
        clock.Now = clock.Now.AddSeconds(61);
        await worker.DrainOnceAsync(ct);
        Check(await Count(summaryCount + " WHERE EventId=@id AND Status='tampered'", original) == 1 &&
            await Count(eventCount, original) == 0 && !probe.Attempts.ContainsKey(original) &&
            await Count(acknowledged + " AND EventId=@id", replacement) == 1 &&
            JsonDocumentCount(probe.Confirmed.Single(e => e.EventId == replacement)) == 1 && await Count(queueCount) == 0,
            "Rolled-back SQL window stays quarantined and only its replacement is attested");
    }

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

    private sealed class SlowWorkflowStore(IWorkflowStore inner) : IWorkflowStore
    {
        public Task<T> SerializeAuthorityAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken) =>
            inner.SerializeAuthorityAsync(action, cancellationToken);
        public Task RecordAuthorityAuditAsync(AuthorityAuditEvent entry, CancellationToken cancellationToken) =>
            inner.RecordAuthorityAuditAsync(entry, cancellationToken);
        public Task<IReadOnlyList<AuthorityAuditEvent>> ReadAuthorityAuditAsync(CancellationToken cancellationToken) =>
            inner.ReadAuthorityAuditAsync(cancellationToken);
        public Task<DicomReleaseDecision> DecideDicomReleaseAsync(int accountId, Guid patientScope, Guid studyRecordId,
            string instanceUid, Func<ClinicalPatientState?, Task<DicomReleaseDecision>> decide, CancellationToken cancellationToken) =>
            inner.DecideDicomReleaseAsync(accountId, patientScope, studyRecordId, instanceUid, decide, cancellationToken);
        public Task<T?> ReadAsync<T>(string key, CancellationToken cancellationToken) where T : class =>
            inner.ReadAsync<T>(key, cancellationToken);
        public Task<IReadOnlyList<string>> KeysAsync(string prefix, CancellationToken cancellationToken) =>
            inner.KeysAsync(prefix, cancellationToken);
        public Task<TResult> ReadLockedAsync<T, TResult>(string key, Func<T?, Task<TResult>> read,
            CancellationToken cancellationToken) where T : class =>
            inner.ReadLockedAsync(key, read, cancellationToken);
        public async Task<TResult> ChangeAndAuditAsync<T, TResult>(string key,
            Func<T?, Task<(T? State, TResult Result, AuthorityAuditEvent? Audit)>> change,
            CancellationToken cancellationToken) where T : class
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return await inner.ChangeAndAuditAsync(key, change, cancellationToken);
        }
    }

    private sealed class ObservedOutcomeBuffer(RateLimitAuditBuffer inner, TaskCompletionSource<EvidenceSubmission> attempted)
        : IRateLimitAuditBuffer
    {
        public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct) =>
            inner.CaptureAsync(rejection, ct);

        public async Task RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct)
        {
            await inner.RecordOutcomeAsync(decisionEventId, outcome, ct);
            attempted.TrySetResult(outcome);
        }
    }

    private sealed class ToggleStore : IRateLimitAuditStore, IDisposable
    {
        public IRateLimitAuditStore? Inner;
        public volatile bool Fail;
        public volatile bool FailOutcome;
        public Task<RateLimitCaptureResult> CaptureAsync(RateLimitRejectionRequest rejection, CancellationToken ct)
        {
            if (Fail || Inner is null) throw new IOException("Synthetic durable capture failure");
            return Inner.CaptureAsync(rejection, ct);
        }
        public Task RenewOwnerLeaseAsync(DateTimeOffset nowUtc, CancellationToken ct) => Inner!.RenewOwnerLeaseAsync(nowUtc, ct);
        public Task<OutcomeRecordStatus> RecordOutcomeAsync(Guid decisionEventId, EvidenceSubmission outcome, CancellationToken ct)
        {
            if (FailOutcome) throw new IOException("Synthetic outcome write failure");
            return Inner!.RecordOutcomeAsync(decisionEventId, outcome, ct);
        }
        public Task CloseElapsedSummariesAsync(DateTimeOffset nowUtc, CancellationToken ct) => Inner!.CloseElapsedSummariesAsync(nowUtc, ct);
        public Task<RateLimitAuditSnapshot> ReadSnapshotAsync(CancellationToken ct) => Inner!.ReadSnapshotAsync(ct);
        public Task MarkAsync(Guid rowId, RateLimitPart part, bool acknowledged, CancellationToken ct) =>
            Inner!.MarkAsync(rowId, part, acknowledged, ct);
        public Task CompleteAsync(Guid rowId, bool summary, CancellationToken ct) => Inner!.CompleteAsync(rowId, summary, ct);
        public void Dispose() => (Inner as IDisposable)?.Dispose();
    }
}
