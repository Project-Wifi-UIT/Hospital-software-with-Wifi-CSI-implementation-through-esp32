using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HospitalApi;
using HospitalUsers.Models;
using HospitalUsers.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class ObservationAuditChecks
{
    public static async Task Run(bool live, string? abeTool)
    {
        var signer = new AuditReplayProof(new EphemeralDataProtectionProvider());
        var pending = new EvidenceSubmission(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, "{\"result\":\"denied\"}");
        var proof = signer.Seal(pending);
        Check(signer.Matches(pending, proof) && !signer.Matches(pending with { EventJson = "{\"result\":\"allowed\"}" }, proof) &&
            !signer.Matches(pending with { RequestId = Guid.NewGuid() }, proof),
            "Deferred delivery accepts only locally authenticated event contents and routing");
        var directory = Directory.CreateTempSubdirectory("hospital-audit-fixture-");
        try
        {
            await RunCore(directory.FullName, live, abeTool);
            if (!live)
            {
                await RunScopedAuthorityAuditChecks(directory.FullName);
                await VersionReceiptChecks.Run(directory.FullName);
                await RateLimitSummaryChecks.Run(directory.FullName);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunCore(string work, bool live, string? abeTool)
    {
        Guid scope = Guid.NewGuid(), recordId = Guid.NewGuid();
        var users = new MemoryRepository();
        var doctor = users.Users[1] = users.Users[99] with { UserId = 1, StaffId = "BV-D001", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        credentials.Records[1] = new("fixture", Guid.NewGuid(), 0, null);
        var receipts = new ReceiptProbe();
        var journal = new MemoryJournal();
        await using var app = ApiHost.Build([
            "--Logging:LogLevel:Default=Warning", "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Clinical:Enabled=true", "--Audit:Enabled=true",
            "--Clinical:LocalStore=" + work, "--Workflow:LocalPath=" + Path.Combine(work, "workflow.json"),
            "--Workflow:ProtectionKeys=" + work,
            "--Clinical:Patients:0:PatientId=AUDIT-DEMO", "--Clinical:Patients:0:Scope=" + scope.ToString("N"),
            "--Clinical:Patients:0:TreatmentConsent=true", "--Clinical:Patients:0:Grants:0:StaffId=" + doctor.StaffId,
            "--Clinical:Patients:0:Grants:0:Read=true",
            "--Clinical:Patients:0:Grants:0:ExpiresAt=" + DateTimeOffset.UtcNow.AddHours(1).ToString("O")
        ], users, TimeProvider.System, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
        {
            if (!live) services.AddSingleton<IAuditJournal>(journal);
            services.AddSingleton<IReceiptService>(sp =>
            {
                if (live) receipts.Inner = new ReceiptService(sp.GetRequiredService<IHttpClientFactory>());
                return receipts;
            });
        });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())
        };
        var store = app.Services.GetRequiredService<IClinicalStore>();
        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        var session = app.Services.GetRequiredService<SessionStore>().Create(doctor.StaffId,
            AuthenticatorService.SessionVersion(doctor, credentials.Records[1]))!.Value.Token;
        byte[] plaintext = "{\"resourceType\":\"Observation\",\"id\":\"audit-synthetic\"}"u8.ToArray();
        var fixture = new ClinicalEnvelope(recordId, scope, "Observation", RandomNumberGenerator.GetBytes(64),
            RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(64));
        string publicKey = Path.Combine(work, "public.key"), master = Path.Combine(work, "master.key"), userKey = Path.Combine(work, "doctor.key");
        if (abeTool is not null)
        {
            await Abe(abeTool, "setup", publicKey, master);
            await Abe(abeTool, "issue-doctor", master, userKey, $"observation:{scope:N}");
            fixture = await new ClinicalCryptography(abeTool).SealAsync(publicKey, recordId, scope, "Observation", plaintext, default);
        }
        await store.SaveAsync(new(fixture, null), null, default);

        var path = "/api/clinical/records/" + recordId;
        using (var unauth = await Get(path, authenticated: false))
        {
            Check(unauth.StatusCode == HttpStatusCode.Unauthorized, "Unverified session is denied");
            var events = await Events(unauth);
            Check(events[0].GetProperty("staffId").ValueKind == JsonValueKind.Null &&
                Field(events[0], "resourceType") == "unknown" && Field(events[0], "policyDecision") == "not_evaluated",
                "Anonymous request has unknown actor/resource and skipped clinical checks");
        }
        using (var absent = await Get("/api/clinical/records/" + Guid.NewGuid()))
        {
            Check(absent.StatusCode == HttpStatusCode.NotFound && Field((await Events(absent))[0], "reason") == "record_not_found",
                "Missing resource yields internal lookup reason and opaque public denial");
        }
        foreach (var route in new[] { path, path + "/head" })
        {
            using var response = await Get(route);
            var encrypted = route == path ? await response.Content.ReadFromJsonAsync<ClinicalEnvelope>()
                : (await response.Content.ReadFromJsonAsync<ClinicalRecordHead>())?.Envelope;
            Check(response.IsSuccessStatusCode && encrypted?.Id == recordId && encrypted.Ciphertext.SequenceEqual(fixture.Ciphertext),
                "Current Observation response contains the expected encrypted envelope on " + (route == path ? "record" : "head"));
            if (abeTool is not null)
                Check((await new ClinicalCryptography(abeTool).OpenAsync(encrypted!, await File.ReadAllBytesAsync(userKey), default))
                    .SequenceEqual(plaintext), "A matching synthetic doctor key opens the FHIR payload");
            var events = await Events(response);
            Check(events.Length == 2 && Field(events[0], "policyDecision") == "allowed" &&
                Field(events[1], "reason") == "response_finished", "Decision and completed-write outcome have one request ID");
        }

        if (!live)
        {
            journal.Reject = true;
            using var independentOnly = await Get(path);
            var events = await Events(independentOnly);
            Check(independentOnly.IsSuccessStatusCode && events.Length == 2 &&
                journal.Items.Values.All(item => item.RequestId != RequestId(independentOnly)),
                "A valid independent receipt permits release during a hospital audit journal outage");
            journal.Reject = false;
        }

        // Simulate an administrator changing the grant while the allow receipt is in flight.
        receipts.AfterFirstAllow = async () =>
        {
            await workflow.ChangeAsync<ClinicalPatientState, bool>(ClinicalAccess.StateKey(scope), state =>
            {
                state ??= ClinicalPatientState.Empty();
                state.Grants[doctor.StaffId] = new(DateTimeOffset.UtcNow.AddHours(1), Read: false);
                state.Audit.Add(new("fixture-admin", doctor.StaffId, "revoke-Read", DateTimeOffset.UtcNow));
                return (state, true);
            }, default);
        };
        using (var revoked = await Get(path))
        {
            var body = await revoked.Content.ReadFromJsonAsync<JsonElement>();
            Check(revoked.StatusCode == HttpStatusCode.NotFound && Field(body, "code") == "ACCESS_UNVERIFIED" &&
                !body.TryGetProperty("ciphertext", out _) && !body.TryGetProperty("envelope", out _),
                "Revocation during receipt wait sends no encrypted observation bytes");
            var events = await Events(revoked);
            Check(events.Length == 3 && Field(events[0], "policyDecision") == "allowed" &&
                Field(events[1], "stage") == "final_read" && Field(events[1], "reason") == "permission_missing",
                "Initial allow and final denial are independently recorded under one request ID");
            if (live) Console.WriteLine("AUDIT_LIVE_EVENT_ID=" + Field(events[^1], "eventId"));
        }

        if (!live)
        {
            receipts.Fault = ReceiptFault.Transient;
            using var denied = await Get(path);
            var deniedEvents = await Events(denied);
            Check(denied.StatusCode == HttpStatusCode.NotFound && receipts.Attempts[deniedEvents[0].GetProperty("eventId").GetGuid()] == 2,
                "Transient receipt failure retries the same immutable event ID once");
            receipts.Fault = ReceiptFault.Invalid;
            using var invalid = await Get(path);
            var invalidEvents = await Events(invalid);
            var rejectedId = journal.Items.Values.Single(e => e.RequestId == RequestId(invalid) && EventType(e) == "decision").EventId;
            Check(invalid.StatusCode == HttpStatusCode.ServiceUnavailable && receipts.Attempts[rejectedId] == 1 &&
                invalidEvents.Length == 1 && Field(invalidEvents[0], "reason") == "receipt_invalid",
                "Invalid verification stops immediately without normal denial or release");
            receipts.Fault = ReceiptFault.Tls;
            using var tls = await Get(path);
            var tlsEvents = await Events(tls);
            var tlsId = journal.Items.Values.Single(e => e.RequestId == RequestId(tls) && EventType(e) == "decision").EventId;
            Check(tls.StatusCode == HttpStatusCode.ServiceUnavailable && receipts.Attempts[tlsId] == 1 &&
                Field(tlsEvents.Single(), "reason") == "evidence_tls_failed", "TLS errors stop immediately and use a separate operational code");
            receipts.Fault = ReceiptFault.Timeout;
            var duration = Stopwatch.StartNew();
            using var timeout = await Get(path);
            Check(timeout.StatusCode == HttpStatusCode.ServiceUnavailable && duration.Elapsed < TimeSpan.FromSeconds(3),
                "A receipt timeout returns a temporary error within the two-second budget plus transport overhead");
            var timeoutId = journal.Items.Values.Single(e => e.RequestId == RequestId(timeout) && EventType(e) == "decision").EventId;
            Check(receipts.Attempts[timeoutId] == 2 && !journal.Acknowledged.ContainsKey(timeoutId),
                "Timed-out decisions remain queued with one automatic retry");
            Check(Field((await Events(timeout)).Single(), "reason") == "receipt_timeout",
                "Timeout is recorded separately from the policy decision");
        }
        await app.StopAsync();

        async Task<HttpResponseMessage> Get(string route, bool authenticated = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, route);
            if (authenticated) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session);
            return await http.SendAsync(request);
        }

        async Task<JsonElement[]> Events(HttpResponseMessage message)
        {
            Guid id = RequestId(message);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            while (true)
            {
                var items = receipts.Confirmed.Where(item => item.RequestId == id).ToArray();
                if (items.Any(item => EventType(item) == "outcome"))
                    return items.Select(item => JsonSerializer.Deserialize<JsonElement>(item.EventJson)).ToArray();
                await Task.Delay(15, timeout.Token);
            }
        }
    }

    private static async Task RunScopedAuthorityAuditChecks(string work)
    {
        string scopedWork = Path.Combine(work, "scoped");
        string clinicalDir = Path.Combine(scopedWork, "clinical");
        Directory.CreateDirectory(clinicalDir);

        var clock = new MutableClock();
        var dayEnd = clock.Now.AddHours(6);
        var users = new MemoryRepository();
        for (int i = 1; i <= 7; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        Guid scope = Guid.NewGuid(), recordId = Guid.NewGuid(), owner = Guid.NewGuid(), leader = Guid.NewGuid();
        var receipts = new ReceiptProbe();
        var journal = new MemoryJournal();
        var settings = new List<string>
        {
            "--Logging:LogLevel:Default=Warning", "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true", "--Audit:Enabled=true",
            "--ScopedAuthority:Enabled=true",
            "--Clinical:LocalStore=" + clinicalDir,
            "--Workflow:LocalPath=" + Path.Combine(scopedWork, "workflow.json"),
            "--Workflow:ProtectionKeys=" + scopedWork,
            "--Clinical:Patients:0:PatientId=AUDIT-SCOPED", "--Clinical:Patients:0:Scope=" + scope.ToString("N"),
            "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true"
        };
        foreach (var (id, account, role, orgScope) in new[] { (owner, 1, "Owner", "*"), (leader, 4, "ClinicalLeader", "Imaging") })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + orgScope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=Imaging"]);
        }

        await using var app = ApiHost.Build([.. settings], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
                services.AddSingleton<IAuditJournal>(journal);
                services.AddSingleton<IReceiptService>(receipts);
            });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();

        var store = app.Services.GetRequiredService<IClinicalStore>();
        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        var fixture = new ClinicalEnvelope(recordId, scope, "Observation", RandomNumberGenerator.GetBytes(64),
            RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(64));
        await store.SaveAsync(new(fixture, null), null, default);

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())
        };
        var tokens = users.Users.Keys.ToDictionary(id => id, id => app.Services.GetRequiredService<SessionStore>().Create(
            users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token);

        async Task<HttpResponseMessage> Send(HttpMethod method, string path, int userId, object? body = null, Guid? appointment = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new("Bearer", tokens[userId]);
            request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (appointment is { } selected) request.Headers.Add("X-Authority-Appointment", selected.ToString());
            if (body is not null) request.Content = JsonContent.Create(body);
            return await http.SendAsync(request);
        }

        async Task<JsonElement> SendOk(HttpMethod method, string path, int userId, int expected, object? body = null, Guid? appointment = null)
        {
            using var response = await Send(method, path, userId, body, appointment);
            Check((int)response.StatusCode == expected, $"Scoped audit setup {method} {path} as {userId} expected {expected}, got {(int)response.StatusCode}");
            return response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        async Task<Guid> Issue(int actor, Guid parent, int target, string role, string caps) =>
            (await SendOk(HttpMethod.Post, "api/admin/authority/appointments", actor, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = "None",
                scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, parent)).GetProperty("id").GetGuid();

        var admin = await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts");
        var officer = await Issue(2, admin, 3, "Officer", "Activate");
        var approver = await Issue(4, leader, 5, "ClinicalApprover", "ApproveImaging, ApprovePersonnel");
        var doc6 = await Issue(4, leader, 6, "AttendingDoctor", "Sponsor, WriteObservation");
        await SendOk(HttpMethod.Post, $"api/admin/authority/appointments/{doc6}/approve", 5, 200, appointment: approver);
        await SendOk(HttpMethod.Post, $"api/admin/authority/appointments/{doc6}/activate", 3, 200, appointment: officer);
        var doc7 = await Issue(4, leader, 7, "AttendingDoctor", "EmergencyRead");
        await SendOk(HttpMethod.Post, $"api/admin/authority/appointments/{doc7}/approve", 5, 200, appointment: approver);
        await SendOk(HttpMethod.Post, $"api/admin/authority/appointments/{doc7}/activate", 3, 200, appointment: officer);

        var assignId = Guid.NewGuid();
        var terms = new ImagingAssignmentTerms(scope, 6, users.Users[6].StaffId, "Read", clock.Now, clock.Now.AddHours(2));
        var req = new AssignmentRequest(terms, 0, leader, doc6, "Scoped audit observation read");
        await SendOk(HttpMethod.Post, $"api/clinical/patients/AUDIT-SCOPED/care-assignments/{assignId}/sponsor", 4, 200, req);
        await SendOk(HttpMethod.Post, $"api/clinical/patients/AUDIT-SCOPED/care-assignments/{assignId}/approve", 5, 200,
            req with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
        await SendOk(HttpMethod.Post, $"api/clinical/patients/AUDIT-SCOPED/care-assignments/{assignId}/activate", 3, 200,
            req with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });

        var recordPath = "/api/clinical/records/" + recordId;
        using (var allowed = await Send(HttpMethod.Get, recordPath, 6))
        {
            var envelope = await allowed.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(allowed.IsSuccessStatusCode && envelope?.Ciphertext.SequenceEqual(fixture.Ciphertext) == true,
                "ScopedAuthority assigned doctor reads audited Observation");
            var events = await Events(allowed);
            Check(events.Length == 2 && Field(events[0], "policyDecision") == "allowed" &&
                Field(events[0], "reason") == "allowed" && Field(events[1], "reason") == "response_finished",
                "ScopedAuthority Observation read records decision and outcome under one request ID");
        }

        receipts.AfterFirstAllow = async () =>
        {
            using var revoke = await Send(HttpMethod.Post, $"api/admin/authority/appointments/{doc6}/revoke", 4, appointment: leader);
            Check(revoke.StatusCode == HttpStatusCode.OK,
                "In-flight appointment revocation runs without deadlocking ScopedAuthority");
        };
        using (var revoked = await Send(HttpMethod.Get, recordPath, 6))
        {
            var body = await revoked.Content.ReadFromJsonAsync<JsonElement>();
            Check(revoked.StatusCode == HttpStatusCode.NotFound && Field(body, "code") == "ACCESS_UNVERIFIED" &&
                !body.TryGetProperty("ciphertext", out _) && !body.TryGetProperty("envelope", out _),
                "Mid-flight ScopedAuthority revocation returns 404 ACCESS_UNVERIFIED with zero ciphertext bytes");
            var events = await Events(revoked);
            Check(events.Length == 3 && Field(events[0], "policyDecision") == "allowed" &&
                Field(events[1], "stage") == "final_read" && Field(events[1], "reason") == "permission_missing",
                "ScopedAuthority initial allow and final denial are recorded under one request ID");
        }

        using (var denied = await Send(HttpMethod.Get, recordPath, 7))
        {
            Check(denied.StatusCode == HttpStatusCode.NotFound,
                "Unassigned doctor without emergency grant cannot read audited Observation");
        }
        await SendOk(HttpMethod.Post, "api/clinical/emergency-access", 7, 201,
            new { appointmentId = doc7, targetType = "Patient", targetId = "AUDIT-SCOPED", reason = "Acute audit check", durationMinutes = 10 });
        int beforeAudit = (await workflow.ReadAuthorityAuditAsync(default)).Count(e => e.Action == "emergency-record-read");
        Check(beforeAudit == 0, "No emergency-record-read audit entry before emergency read");

        using (var emergencyRead = await Send(HttpMethod.Get, recordPath, 7))
        {
            var envelope = await emergencyRead.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(emergencyRead.IsSuccessStatusCode && envelope?.Ciphertext.SequenceEqual(fixture.Ciphertext) == true,
                "Emergency-grant doctor reads audited Observation");
            var events = await Events(emergencyRead);
            Check(events.Length == 2 && Field(events[0], "policyDecision") == "allowed" &&
                Field(events[0], "reason") == "emergency_allowed" && Field(events[1], "reason") == "response_finished",
                "Emergency Observation read records emergency_allowed decision and outcome");
            int afterAudit = (await workflow.ReadAuthorityAuditAsync(default)).Count(e => e.Action == "emergency-record-read");
            Check(afterAudit == 1, "Emergency Observation read emits exactly one AuthorityAudit emergency-record-read entry");
        }

        await app.StopAsync();

        async Task<JsonElement[]> Events(HttpResponseMessage message)
        {
            Guid id = RequestId(message);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            while (true)
            {
                var items = receipts.Confirmed.Where(item => item.RequestId == id).ToArray();
                if (items.Any(item => EventType(item) == "outcome"))
                    return items.Select(item => JsonSerializer.Deserialize<JsonElement>(item.EventJson)).ToArray();
                await Task.Delay(15, timeout.Token);
            }
        }
    }

    private static Guid RequestId(HttpResponseMessage response) => Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
    private static string? Field(JsonElement value, string name) => value.GetProperty(name).GetString();
    private static string? EventType(EvidenceSubmission item) => Field(JsonSerializer.Deserialize<JsonElement>(item.EventJson), "eventType");
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        Console.WriteLine("PASS: " + label);
    }

    private static async Task Abe(string executable, params string[] args)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start CP-ABE fixture helper.");
        await process.WaitForExitAsync();
        Check(process.ExitCode == 0, "CP-ABE fixture " + args[0]);
    }

    private enum ReceiptFault { None, Transient, Invalid, Timeout, Tls }

    private sealed class ReceiptProbe : IReceiptService
    {
        public IReceiptService? Inner;
        public Func<Task>? AfterFirstAllow;
        public ReceiptFault Fault;
        public readonly ConcurrentQueue<EvidenceSubmission> Confirmed = new();
        public readonly ConcurrentDictionary<Guid, int> Attempts = new();

        public async Task SubmitAndVerifyAsync(EvidenceSubmission item, CancellationToken token)
        {
            var attempt = Attempts.AddOrUpdate(item.EventId, 1, (_, previous) => previous + 1);
            var body = JsonSerializer.Deserialize<JsonElement>(item.EventJson);
            if (Field(body, "eventType") == "decision")
            {
                if (Fault == ReceiptFault.Transient && attempt == 1) throw new HttpRequestException(HttpRequestError.ConnectionError);
                if (Fault == ReceiptFault.Invalid) throw new InvalidDataException("Synthetic invalid receipt");
                if (Fault == ReceiptFault.Tls) throw new HttpRequestException(HttpRequestError.SecureConnectionError);
                if (Fault == ReceiptFault.Timeout) await Task.Delay(Timeout.InfiniteTimeSpan, token);
                if (Field(body, "policyDecision") == "allowed" && Interlocked.Exchange(ref AfterFirstAllow, null) is { } hook)
                    await hook();
            }
            if (Inner is not null) await Inner.SubmitAndVerifyAsync(item, token);
            Confirmed.Enqueue(item);
        }
    }

    private sealed class MemoryJournal : IAuditJournal
    {
        public bool Reject;
        public readonly ConcurrentDictionary<Guid, EvidenceSubmission> Items = new();
        public readonly ConcurrentDictionary<Guid, bool> Acknowledged = new();
        public Task AppendAsync(EvidenceSubmission item, CancellationToken token)
        {
            if (Reject) throw new IOException("Synthetic journal unavailable");
            Items.TryAdd(item.EventId, item);
            return Task.CompletedTask;
        }
        public Task AcknowledgeAsync(Guid eventId, CancellationToken token)
        {
            Acknowledged[eventId] = true;
            return Task.CompletedTask;
        }
        public Task<PendingBatch> PendingAsync(Guid? after, CancellationToken token) =>
            Task.FromResult(new PendingBatch(Items.Values.Where(i => !Acknowledged.ContainsKey(i.EventId)).ToList(), null));
    }
}
