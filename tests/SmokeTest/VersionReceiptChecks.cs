// Seven mandatory regression scenarios for ADR 0003: receipts on every numbered Observation version,
// decision/outcome identity for logical record + resolved clinical version, mid-flight revocation,
// history listing without receipts, and the expired-vs-revoked / ImagingStudy review regressions.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class VersionReceiptChecks
{
    public static async Task Run(string work)
    {
        await RunLegacyScenarios(Path.Combine(work, "version-receipts-legacy"));
        await RunScopedReviewRegressions(Path.Combine(work, "version-receipts-scoped"));
    }

    // ------------------------------------------------------------------
    // Scenarios 1-4 and the ImagingStudy denial consistency regression (legacy grants).
    // ------------------------------------------------------------------
    private static async Task RunLegacyScenarios(string work)
    {
        Directory.CreateDirectory(work);
        Guid scope = Guid.NewGuid(), recordId = Guid.NewGuid(), imagingId = Guid.NewGuid(), missingId = Guid.NewGuid();
        var clock = new MutableClock();
        var users = new MemoryRepository();
        var doctor = users.Users[1] = users.Users[99] with { UserId = 1, StaffId = "BV-D001", IsAdmin = false };
        users.Users[2] = users.Users[99] with { UserId = 2, StaffId = "BV-D002", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        credentials.Records[1] = new("fixture", Guid.NewGuid(), 0, null);
        credentials.Records[2] = new("fixture", Guid.NewGuid(), 0, null);
        var probe = new GateProbe();
        var journal = new StubJournal();
        await using var app = ApiHost.Build([
            "--Logging:LogLevel:Default=Warning", "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Clinical:Enabled=true", "--Audit:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(work, "clinical"),
            "--Workflow:LocalPath=" + Path.Combine(work, "workflow.json"),
            "--Workflow:ProtectionKeys=" + work,
            "--Clinical:Patients:0:PatientId=AUDIT-VER", "--Clinical:Patients:0:Scope=" + scope.ToString("N"),
            "--Clinical:Patients:0:TreatmentConsent=true",
            "--Clinical:Patients:0:Grants:0:StaffId=" + doctor.StaffId,
            "--Clinical:Patients:0:Grants:0:Read=true", "--Clinical:Patients:0:Grants:0:ReadHistory=true",
            "--Clinical:Patients:0:Grants:0:ExpiresAt=" + clock.Now.AddHours(1).ToString("O"),
        ], users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
        {
            services.AddSingleton<IAuditJournal>(journal);
            services.AddSingleton<IReceiptService>(probe);
        });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        var store = app.Services.GetRequiredService<IClinicalStore>();
        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        string Token(int id) => app.Services.GetRequiredService<SessionStore>().Create(
            users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token;
        string session = Token(1), other = Token(2);

        async Task<HttpResponseMessage> Get(string route, string? bearer = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, route);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer ?? session);
            return await http.SendAsync(request);
        }

        async Task<JsonElement[]> Events(HttpResponseMessage message)
        {
            Guid id = RequestId(message);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                var items = probe.Confirmed.Where(item => item.RequestId == id).ToArray();
                if (items.Any(item => EventType(item) == "outcome"))
                    return items.Select(item => JsonSerializer.Deserialize<JsonElement>(item.EventJson)).ToArray();
                await Task.Delay(15, timeout.Token);
            }
        }

        string RecordKey(Guid id) => $"clinical/record/{id:N}";
        var createdAt = clock.Now;
        byte[] cipher1 = RandomNumberGenerator.GetBytes(64), cipher2 = RandomNumberGenerator.GetBytes(64),
            cipher3 = RandomNumberGenerator.GetBytes(64), cipher4 = RandomNumberGenerator.GetBytes(64),
            cipherImaging = RandomNumberGenerator.GetBytes(64);

        ClinicalEnvelope Envelope(Guid id, byte[] cipher) => new(id, scope, "Observation", cipher,
            RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(64), 0);

        // Server-side equivalent of POST /records/{id}/versions (the audit-only run has no CP-ABE tool,
        // so the correction blob is sealed directly into the store exactly as UpdateObservationAsync does).
        async Task<int> SaveCorrectionAsync(int expectedVersion, byte[] cipher)
        {
            var blob = Guid.NewGuid();
            var envelope = Envelope(blob, cipher);
            var savedAt = clock.Now;
            await store.SaveAsync(new(envelope, null, recordId, doctor.StaffId, savedAt), null, default);
            var saved = await workflow.ChangeAsync<TestRecordHistory, int?>(RecordKey(recordId), existing =>
            {
                var history = existing ?? new TestRecordHistory([new(recordId, new(1, doctor.StaffId, createdAt))]);
                if (history.Versions[^1].Description.Number != expectedVersion) return (null, null);
                var version = checked(expectedVersion + 1);
                history.Versions.Add(new(blob, new(version, doctor.StaffId, savedAt)));
                return (history, version);
            }, default);
            return saved ?? -1;
        }

        void SetGrant(bool read, bool readHistory) => workflow.ChangeAsync<ClinicalPatientState, bool>(
            ClinicalAccess.StateKey(scope), state =>
            {
                state ??= ClinicalPatientState.Empty();
                state.Grants[doctor.StaffId] = new(clock.Now.AddHours(1), Read: read, ReadHistory: readHistory);
                state.Audit.Add(new("fixture-admin", doctor.StaffId, "revoke-test", clock.Now));
                return (state, true);
            }, default).GetAwaiter().GetResult();

        void RestoreGrant() => workflow.ChangeAsync<ClinicalPatientState, bool>(
            ClinicalAccess.StateKey(scope), state =>
            {
                state?.Grants.Remove(doctor.StaffId);
                return (state, true);
            }, default).GetAwaiter().GetResult();

        async Task<(HttpResponseMessage Response, string Body)> MidFlight(string route, bool revokeRead)
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.OnDecision = item =>
            {
                var body = JsonSerializer.Deserialize<JsonElement>(item.EventJson);
                return Field(body, "stage") == "initial_read" ? Pause() : Task.CompletedTask;
                async Task Pause() { entered.TrySetResult(); await gate.Task; }
            };
            var pending = Get(route);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            SetGrant(read: !revokeRead, readHistory: revokeRead);
            gate.SetResult();
            var response = await pending;
            probe.OnDecision = null;
            return (response, await response.Content.ReadAsStringAsync());
        }

        string recordPath = "/api/clinical/records/" + recordId.ToString("N");

        // Fixture: Observation v1 as the root record.
        await store.SaveAsync(new(Envelope(recordId, cipher1), null, Author: doctor.StaffId, CreatedAt: createdAt), null, default);

        // ---- Scenario 1: read v1 before correction, then v1+v2 after correction, then receipt failures ----
        using (var v1First = await Get(recordPath + "/versions/1"))
        {
            var envelope = await v1First.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(v1First.StatusCode == HttpStatusCode.OK && envelope!.Ciphertext.SequenceEqual(cipher1),
                "Scenario 1: numbered v1 read before correction returns v1 ciphertext with a recorded receipt");
            var events = await Events(v1First);
            Check(events.Length == 2 && Num(events[0], "requestedVersion") == 1 && Num(events[0], "clinicalVersion") == 1 &&
                Field(events[0], "resourceId") == recordId.ToString() && Num(events[0], "policyVersion") == 0,
                "Scenario 1: v1 decision/outcome carry requestedVersion 1 and resolved clinicalVersion 1");
        }

        Check(await SaveCorrectionAsync(1, cipher2) == 2, "Scenario 1: correction saves version 2 under the same policyVersion 0");

        using (var v1Again = await Get(recordPath + "/versions/1"))
        {
            var envelope = await v1Again.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(v1Again.StatusCode == HttpStatusCode.OK && envelope!.Ciphertext.SequenceEqual(cipher1),
                "Scenario 1: v1 content is unchanged after the correction and its receipt is recorded");
            await Events(v1Again);
        }
        using (var v2 = await Get(recordPath + "/versions/2"))
        {
            var envelope = await v2.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(v2.StatusCode == HttpStatusCode.OK && envelope!.Ciphertext.SequenceEqual(cipher2),
                "Scenario 1: numbered v2 read returns v2 ciphertext with a recorded receipt");
            var events = await Events(v2);
            Check(Num(events[0], "requestedVersion") == 2 && Num(events[0], "clinicalVersion") == 2,
                "Scenario 1: v2 decision records requestedVersion 2 and resolved clinicalVersion 2");
        }

        foreach (var (fault, label) in new[] { (Fault.Timeout, "timeout"), (Fault.Invalid, "invalid receipt"), (Fault.Tls, "TLS failure") })
        {
            probe.Fault = fault;
            using var r1 = await Get(recordPath + "/versions/1");
            using var r2 = await Get(recordPath + "/versions/2");
            probe.Fault = Fault.None;
            foreach (var (response, route) in new[] { (r1, "/versions/1"), (r2, "/versions/2") })
            {
                var body = await response.Content.ReadAsStringAsync();
                Check(response.StatusCode == HttpStatusCode.ServiceUnavailable &&
                    body.Contains("TEMPORARY_SERVICE_ERROR", StringComparison.Ordinal) &&
                    !body.Contains("ciphertext", StringComparison.OrdinalIgnoreCase) &&
                    !body.Contains(Convert.ToBase64String(cipher1), StringComparison.Ordinal) &&
                    !body.Contains(Convert.ToBase64String(cipher2), StringComparison.Ordinal),
                    $"Scenario 1: receipt {label} on {route} returns 503 TEMPORARY_SERVICE_ERROR with zero ciphertext bytes");
            }
        }

        // Mid-flight revocation during the receipt wait, legacy grants.
        var (revokedRead, revokedReadBody) = await MidFlight(recordPath + "/versions/1", revokeRead: true);
        Check(revokedRead.StatusCode == HttpStatusCode.NotFound &&
            revokedReadBody.Contains("ACCESS_UNVERIFIED", StringComparison.Ordinal) &&
            !revokedReadBody.Contains("ciphertext", StringComparison.OrdinalIgnoreCase) &&
            !revokedReadBody.Contains(Convert.ToBase64String(cipher1), StringComparison.Ordinal),
            "Scenario 1: revoking Read during the receipt wait yields 404 ACCESS_UNVERIFIED with zero ciphertext bytes (legacy)");
        {
            var events = await Events(revokedRead);
            Check(events.Count(e => Field(e, "eventType") == "decision") == 2 &&
                Field(events.First(e => Field(e, "stage") == "final_read"), "reason") == "permission_missing",
                "Scenario 1: mid-flight Read revocation records the final_read permission_missing decision (legacy)");
        }
        RestoreGrant();
        var (revokedHistory, revokedHistoryBody) = await MidFlight(recordPath + "/versions/1", revokeRead: false);
        Check(revokedHistory.StatusCode == HttpStatusCode.NotFound &&
            revokedHistoryBody.Contains("ACCESS_UNVERIFIED", StringComparison.Ordinal) &&
            !revokedHistoryBody.Contains("ciphertext", StringComparison.OrdinalIgnoreCase),
            "Scenario 1: revoking ReadHistory during the receipt wait yields 404 ACCESS_UNVERIFIED with zero ciphertext bytes (legacy)");
        {
            var events = await Events(revokedHistory);
            Check(Field(events.First(e => Field(e, "stage") == "final_read"), "reason") == "permission_missing",
                "Scenario 1: mid-flight ReadHistory revocation records the final_read permission_missing decision (legacy)");
        }
        RestoreGrant();

        // ---- Scenario 2: decision/outcome identity for record, head and numbered versions ----
        var expectations = new (string Route, int? Requested, int Resolved)[]
        {
            (recordPath, null, 2), (recordPath + "/head", null, 2),
            (recordPath + "/versions/1", 1, 1), (recordPath + "/versions/2", 2, 2),
        };
        foreach (var (route, requested, resolved) in expectations)
        {
            using var response = await Get(route);
            Check(response.StatusCode == HttpStatusCode.OK, $"Scenario 2: {route} succeeds while sharing policyVersion 0");
            var events = await Events(response);
            var decision = events.First(e => Field(e, "eventType") == "decision");
            var outcome = events.First(e => Field(e, "eventType") == "outcome");
            Check(Field(decision, "resourceId") == recordId.ToString() && Num(decision, "requestedVersion") == requested &&
                Num(decision, "clinicalVersion") == resolved && Num(decision, "policyVersion") == 0 &&
                Num(outcome, "requestedVersion") == requested && Num(outcome, "clinicalVersion") == resolved,
                $"Scenario 2: {route} records logical resourceId, requestedVersion {requested?.ToString() ?? "null"} and resolved clinicalVersion {resolved}");
        }

        var failedLookups = new (string Route, int Requested, Guid Resource)[]
        {
            (recordPath + "/versions/99", 99, recordId),
            (recordPath + "/versions/0", 0, recordId),
            ("/api/clinical/records/" + missingId.ToString("N") + "/versions/1", 1, missingId),
        };
        foreach (var (route, requested, resource) in failedLookups)
        {
            using var response = await Get(route);
            var body = await response.Content.ReadAsStringAsync();
            Check(response.StatusCode == HttpStatusCode.NotFound && body.Contains("ACCESS_UNVERIFIED", StringComparison.Ordinal) &&
                !body.Contains("ciphertext", StringComparison.OrdinalIgnoreCase),
                $"Scenario 2: failed lookup {route} returns 404 ACCESS_UNVERIFIED with zero ciphertext bytes");
            var events = await Events(response);
            Check(events.All(e => Field(e, "resourceId") == resource.ToString() && Num(e, "requestedVersion") == requested &&
                e.GetProperty("clinicalVersion").ValueKind == JsonValueKind.Null),
                $"Scenario 2: failed lookup {route} records requestedVersion {requested} with clinicalVersion absent");
        }

        // ---- Scenario 4: history listing needs no receipt; losing either permission blocks it ----
        probe.Fault = Fault.Timeout;
        int confirmedBefore = probe.Confirmed.Count;
        using (var list = await Get(recordPath + "/versions"))
        {
            Check(list.StatusCode == HttpStatusCode.OK, "Scenario 4: version list succeeds while receipts are unavailable");
            var versions = await list.Content.ReadFromJsonAsync<ClinicalVersion[]>();
            Check(versions is not null && versions.Select(v => v.Number).SequenceEqual([1, 2]),
                "Scenario 4: version list returns metadata [1, 2] without any evidence receipt");
            Check(probe.Confirmed.Count == confirmedBefore,
                "Scenario 4: no receipt is required or attempted for the version list");
        }
        probe.Fault = Fault.None;
        SetGrant(read: false, readHistory: true);
        using (var noRead = await Get(recordPath + "/versions"))
            Check(noRead.StatusCode == HttpStatusCode.NotFound, "Scenario 4: missing Read blocks the version list with 404");
        SetGrant(read: true, readHistory: false);
        using (var noHistory = await Get(recordPath + "/versions"))
            Check(noHistory.StatusCode == HttpStatusCode.NotFound, "Scenario 4: missing ReadHistory blocks the version list with 404");
        RestoreGrant();

        // ---- Scenario 3: correction during a pending receipt ----
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.OnDecision = item =>
            {
                var body = JsonSerializer.Deserialize<JsonElement>(item.EventJson);
                return Field(body, "stage") == "initial_read" ? Pause() : Task.CompletedTask;
                async Task Pause() { entered.TrySetResult(); await gate.Task; }
            };
            var pending = Get(recordPath + "/versions/2");
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Check(await SaveCorrectionAsync(2, cipher3) == 3,
                "Scenario 3: correction version 3 is saved while the version 2 receipt is pending");
            gate.SetResult();
            using var v2Race = await pending;
            probe.OnDecision = null;
            var envelope = await v2Race.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(v2Race.StatusCode == HttpStatusCode.OK && envelope!.Ciphertext.SequenceEqual(cipher2),
                "Scenario 3: numbered v2 read still succeeds with v2 ciphertext after version 3 was saved mid-wait");
            var events = await Events(v2Race);
            Check(Num(events[0], "clinicalVersion") == 2 && Field(events[0], "reason") == "allowed" &&
                Num(events[0], "policyVersion") == 0,
                "Scenario 3: released v2 identity, policy and access checks are recorded in its decision");
        }

        int headVersion = 3;
        foreach (var route in new[] { recordPath, recordPath + "/head" })
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.OnDecision = item =>
            {
                var body = JsonSerializer.Deserialize<JsonElement>(item.EventJson);
                return Field(body, "stage") == "initial_read" ? Pause() : Task.CompletedTask;
                async Task Pause() { entered.TrySetResult(); await gate.Task; }
            };
            var pending = Get(route);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Check(await SaveCorrectionAsync(headVersion, cipher4) == headVersion + 1,
                $"Scenario 3: correction version {headVersion + 1} is saved while the {route} receipt is pending");
            headVersion++;
            gate.SetResult();
            using var raced = await pending;
            probe.OnDecision = null;
            var body = await raced.Content.ReadAsStringAsync();
            Check(raced.StatusCode == HttpStatusCode.ServiceUnavailable &&
                body.Contains("TEMPORARY_SERVICE_ERROR", StringComparison.Ordinal) &&
                !body.Contains("ciphertext", StringComparison.OrdinalIgnoreCase) &&
                !body.Contains(Convert.ToBase64String(cipher3), StringComparison.Ordinal) &&
                !body.Contains(Convert.ToBase64String(cipher4), StringComparison.Ordinal),
                $"Scenario 3: {route} stops with 503 TEMPORARY_SERVICE_ERROR and zero ciphertext when the head changes mid-wait");
            var events = await Events(raced);
            Check(events.Any(e => Field(e, "stage") == "record_or_policy_changed" &&
                Field(e, "reason") == "record_or_policy_changed"),
                $"Scenario 3: {route} records the record_or_policy_changed decision");
        }

        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.OnDecision = async item =>
            {
                if (Field(JsonSerializer.Deserialize<JsonElement>(item.EventJson), "stage") != "initial_read") return;
                entered.TrySetResult();
                await release.Task;
            };
            var pending = Get(recordPath + "/versions/2");
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var history = await workflow.ReadAsync<TestRecordHistory>(RecordKey(recordId), default);
                var blob = history!.Versions.Single(v => v.Description.Number == 2).Blob;
                File.Delete(Path.Combine(work, "clinical", $"{blob:N}.json"));
            }
            finally
            {
                probe.OnDecision = null;
                release.TrySetResult();
            }
            using var response = await pending;
            var body = await response.Content.ReadAsStringAsync();
            var error = JsonSerializer.Deserialize<JsonElement>(body);
            Check(response.StatusCode == HttpStatusCode.NotFound && Field(error, "code") == "ACCESS_UNVERIFIED" &&
                !body.Contains("ciphertext", StringComparison.OrdinalIgnoreCase) &&
                !body.Contains(Convert.ToBase64String(cipher2), StringComparison.Ordinal),
                "A version disappearing during receipt verification returns 404 without ciphertext");
            var events = await Events(response);
            var initial = events.Single(e => Field(e, "stage") == "initial_read");
            var final = events.Single(e => Field(e, "stage") == "final_read");
            var outcomeEvent = events.Single(e => Field(e, "eventType") == "outcome");
            Check(Num(initial, "clinicalVersion") == 2 && Field(final, "reason") == "version_not_found" &&
                final.GetProperty("clinicalVersion").ValueKind == JsonValueKind.Null &&
                outcomeEvent.GetProperty("clinicalVersion").ValueKind == JsonValueKind.Null &&
                Num(outcomeEvent, "requestedVersion") == 2,
                "Final decision and outcome clear the missing clinical version and retain the requested number");
        }

        // ---- Review regression: missing vs inaccessible ImagingStudy deny identically, with zero Observation events ----
        await store.SaveAsync(new(new ClinicalEnvelope(imagingId, scope, "ImagingStudy", cipherImaging,
            RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(64), 0),
            "1.2.826.0.999", ImagingStudyResourceId: "audit-study-1"), null, default);
        string imagingPath = "/api/clinical/records/" + imagingId.ToString("N");
        using var missingObs = await Get("/api/clinical/records/" + missingId.ToString("N"));
        using var deniedObs = await Get(recordPath, other);
        var missingBody = await missingObs.Content.ReadAsStringAsync();
        var deniedBody = await deniedObs.Content.ReadAsStringAsync();
        Check(missingObs.StatusCode == HttpStatusCode.NotFound && deniedObs.StatusCode == HttpStatusCode.NotFound,
            "ImagingStudy regression: missing and denied Observations both return 404");
        foreach (var route in new[] { imagingPath, imagingPath + "/head", imagingPath + "/versions/1" })
        {
            using var response = await Get(route);
            var body = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            Check(response.StatusCode == HttpStatusCode.NotFound &&
                Field(doc.RootElement, "code") == "ACCESS_UNVERIFIED" &&
                Field(doc.RootElement, "message") == Field(JsonDocument.Parse(missingBody).RootElement, "message") &&
                Field(doc.RootElement, "message") == Field(JsonDocument.Parse(deniedBody).RootElement, "message") &&
                !body.Contains("ciphertext", StringComparison.OrdinalIgnoreCase) &&
                !body.Contains(Convert.ToBase64String(cipherImaging), StringComparison.Ordinal),
                $"ImagingStudy regression: inaccessible ImagingStudy {route} matches missing/denied Observation 404 shape with zero ciphertext");
        }
        using (var trigger = await Get(recordPath))
            await Events(trigger); // waits until this request's outcome is confirmed
        Check(!probe.Confirmed.Any(item => Field(JsonSerializer.Deserialize<JsonElement>(item.EventJson), "resourceId") == imagingId.ToString()) &&
            !journal.Items.Values.Any(item => Field(JsonSerializer.Deserialize<JsonElement>(item.EventJson), "resourceId") == imagingId.ToString()),
            "ImagingStudy regression: inaccessible ImagingStudy emits zero Observation audit events");

        await app.StopAsync();
    }

    // ------------------------------------------------------------------
    // Review regressions under ScopedAuthority: mid-flight revocation and expired-vs-revoked assignment.
    // ------------------------------------------------------------------
    private static async Task RunScopedReviewRegressions(string work)
    {
        Directory.CreateDirectory(work);
        string clinicalDir = Path.Combine(work, "clinical");
        Directory.CreateDirectory(clinicalDir);
        var clock = new MutableClock();
        var dayEnd = clock.Now.AddHours(6);
        var users = new MemoryRepository();
        for (int i = 1; i <= 7; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        Guid scope = Guid.NewGuid(), recordId = Guid.NewGuid(), owner = Guid.NewGuid(), leader = Guid.NewGuid();
        var probe = new GateProbe();
        var journal = new StubJournal();
        var settings = new List<string>
        {
            "--Logging:LogLevel:Default=Warning", "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true", "--Audit:Enabled=true",
            "--ScopedAuthority:Enabled=true",
            "--Clinical:LocalStore=" + clinicalDir,
            "--Workflow:LocalPath=" + Path.Combine(work, "workflow.json"),
            "--Workflow:ProtectionKeys=" + work,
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
            services.AddSingleton<IReceiptService>(probe);
        });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();

        var store = app.Services.GetRequiredService<IClinicalStore>();
        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        byte[] cipher1 = RandomNumberGenerator.GetBytes(64);
        await store.SaveAsync(new(new ClinicalEnvelope(recordId, scope, "Observation", cipher1,
            RandomNumberGenerator.GetBytes(12), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(64), 0),
            null, Author: users.Users[6].StaffId, CreatedAt: clock.Now), null, default);

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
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
            Check((int)response.StatusCode == expected,
                $"ScopedAuthority regression setup {method} {path} as {userId} expected {expected}, got {(int)response.StatusCode}");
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

        async Task<Guid> GrantCare(string permission)
        {
            var assignId = Guid.NewGuid();
            var terms = new ImagingAssignmentTerms(scope, 6, users.Users[6].StaffId, permission, clock.Now, clock.Now.AddHours(2));
            var req = new AssignmentRequest(terms, 0, leader, doc6, $"Scoped regression {permission}");
            await SendOk(HttpMethod.Post, $"api/clinical/patients/AUDIT-SCOPED/care-assignments/{assignId}/sponsor", 4, 200, req);
            await SendOk(HttpMethod.Post, $"api/clinical/patients/AUDIT-SCOPED/care-assignments/{assignId}/approve", 5, 200,
                req with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
            await SendOk(HttpMethod.Post, $"api/clinical/patients/AUDIT-SCOPED/care-assignments/{assignId}/activate", 3, 200,
                req with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });
            return assignId;
        }

        var readAssign = await GrantCare("Read");
        var historyAssign = await GrantCare("ReadHistory");

        async Task<JsonElement[]> Events(HttpResponseMessage message)
        {
            Guid id = RequestId(message);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                var items = probe.Confirmed.Where(item => item.RequestId == id).ToArray();
                if (items.Any(item => EventType(item) == "outcome"))
                    return items.Select(item => JsonSerializer.Deserialize<JsonElement>(item.EventJson)).ToArray();
                await Task.Delay(15, timeout.Token);
            }
        }

        void MutateAssignment(Guid assignId, Func<StoredImagingAssignment, StoredImagingAssignment> change) =>
            workflow.ChangeAsync<ClinicalPatientState, bool>(ClinicalAccess.StateKey(scope), state =>
            {
                state!.Assignments[assignId] = change(state.Assignments[assignId]);
                return (state, true);
            }, default).GetAwaiter().GetResult();

        string recordPath = "/api/clinical/records/" + recordId.ToString("N");

        async Task<(HttpResponseMessage Response, string Body)> MidFlightScoped(string route, Guid revokedAssign)
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.OnDecision = item =>
            {
                var body = JsonSerializer.Deserialize<JsonElement>(item.EventJson);
                return Field(body, "stage") == "initial_read" ? Pause() : Task.CompletedTask;
                async Task Pause() { entered.TrySetResult(); await gate.Task; }
            };
            var pending = Send(HttpMethod.Get, route, 6);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            MutateAssignment(revokedAssign, row => row with
            {
                Revoked = new AssignmentRevocation(4, users.Users[4].StaffId, clock.Now, leader)
            });
            gate.SetResult();
            var response = await pending;
            probe.OnDecision = null;
            return (response, await response.Content.ReadAsStringAsync());
        }

        // Mid-flight revocation under ScopedAuthority: revoke Read while ReadHistory remains.
        var (scopedRevokedRead, scopedRevokedReadBody) = await MidFlightScoped(recordPath + "/versions/1", readAssign);
        Check(scopedRevokedRead.StatusCode == HttpStatusCode.NotFound &&
            scopedRevokedReadBody.Contains("ACCESS_UNVERIFIED", StringComparison.Ordinal) &&
            !scopedRevokedReadBody.Contains("ciphertext", StringComparison.OrdinalIgnoreCase) &&
            !scopedRevokedReadBody.Contains(Convert.ToBase64String(cipher1), StringComparison.Ordinal),
            "Scenario 1: revoking the ScopedAuthority Read assignment mid-wait yields 404 with zero ciphertext bytes");
        {
            var events = await Events(scopedRevokedRead);
            Check(Field(events.First(e => Field(e, "stage") == "final_read"), "reason") == "permission_missing",
                "Scenario 1: ScopedAuthority mid-flight Read revocation records final_read permission_missing");
        }
        MutateAssignment(readAssign, row => row with { Revoked = null });

        // Revoke ReadHistory while Read remains.
        var (scopedRevokedHistory, scopedRevokedHistoryBody) = await MidFlightScoped(recordPath + "/versions/1", historyAssign);
        Check(scopedRevokedHistory.StatusCode == HttpStatusCode.NotFound &&
            scopedRevokedHistoryBody.Contains("ACCESS_UNVERIFIED", StringComparison.Ordinal) &&
            !scopedRevokedHistoryBody.Contains("ciphertext", StringComparison.OrdinalIgnoreCase),
            "Scenario 1: revoking the ScopedAuthority ReadHistory assignment mid-wait yields 404 with zero ciphertext bytes");
        {
            var events = await Events(scopedRevokedHistory);
            Check(Field(events.First(e => Field(e, "stage") == "final_read"), "reason") == "permission_missing",
                "Scenario 1: ScopedAuthority mid-flight ReadHistory revocation records final_read permission_missing");
        }
        MutateAssignment(historyAssign, row => row with { Revoked = null });

        // Expired vs revoked ScopedAuthority Read assignment.
        MutateAssignment(readAssign, row => row with { Terms = row.Terms with { EndsAt = clock.Now.AddMinutes(5) } });
        using (var active = await Send(HttpMethod.Get, recordPath, 6))
        {
            var envelope = await active.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            Check(active.StatusCode == HttpStatusCode.OK && envelope!.Ciphertext.SequenceEqual(cipher1),
                "Review regression: activated ScopedAuthority Read assignment with EndsAt now+5m allows the read at now");
            await Events(active);
        }
        clock.Now += TimeSpan.FromMinutes(6);
        using (var expired = await Send(HttpMethod.Get, recordPath, 6))
        {
            var body = await expired.Content.ReadAsStringAsync();
            Check(expired.StatusCode == HttpStatusCode.NotFound && body.Contains("ACCESS_UNVERIFIED", StringComparison.Ordinal) &&
                !body.Contains("ciphertext", StringComparison.OrdinalIgnoreCase),
                "Review regression: read past the assignment EndsAt returns 404 ACCESS_UNVERIFIED with zero ciphertext");
            var events = await Events(expired);
            var decision = events.First(e => Field(e, "eventType") == "decision");
            Check(Field(decision, "reason") == "grant_expired" &&
                Field(decision.GetProperty("checks"), "grant") == "passed" &&
                Field(decision.GetProperty("checks"), "expiry") == "failed",
                "Review regression: expired ScopedAuthority assignment records grant_expired with checks.grant passed and checks.expiry failed");
        }
        MutateAssignment(readAssign, row => row with
        {
            Revoked = new AssignmentRevocation(4, users.Users[4].StaffId, clock.Now, leader)
        });
        using (var revoked = await Send(HttpMethod.Get, recordPath, 6))
        {
            var body = await revoked.Content.ReadAsStringAsync();
            Check(revoked.StatusCode == HttpStatusCode.NotFound && body.Contains("ACCESS_UNVERIFIED", StringComparison.Ordinal) &&
                !body.Contains("ciphertext", StringComparison.OrdinalIgnoreCase),
                "Review regression: revoked ScopedAuthority assignment returns 404 ACCESS_UNVERIFIED with zero ciphertext");
            var events = await Events(revoked);
            var decision = events.First(e => Field(e, "eventType") == "decision");
            Check(Field(decision, "reason") == "permission_missing" &&
                Field(decision.GetProperty("checks"), "grant") == "failed",
                "Review regression: revoked ScopedAuthority assignment records permission_missing (contrast with grant_expired)");
        }

        await app.StopAsync();
    }

    // ------------------------------------------------------------------
    private static Guid RequestId(HttpResponseMessage response) => Guid.Parse(response.Headers.GetValues("X-Request-ID").Single());
    private static string? Field(JsonElement value, string name) => value.GetProperty(name).GetString();
    private static int? Num(JsonElement value, string name) =>
        value.GetProperty(name).ValueKind == JsonValueKind.Null ? null : value.GetProperty(name).GetInt32();
    private static string? EventType(EvidenceSubmission item) => Field(JsonSerializer.Deserialize<JsonElement>(item.EventJson), "eventType");
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        Console.WriteLine("PASS: " + label);
    }

    private enum Fault { None, Transient, Invalid, Tls, Timeout }

    private sealed class GateProbe : IReceiptService
    {
        public Fault Fault;
        public Func<EvidenceSubmission, Task>? OnDecision;
        public readonly ConcurrentQueue<EvidenceSubmission> Confirmed = new();
        public readonly ConcurrentDictionary<Guid, int> Attempts = new();

        public async Task SubmitAndVerifyAsync(EvidenceSubmission item, CancellationToken token)
        {
            var attempt = Attempts.AddOrUpdate(item.EventId, 1, (_, previous) => previous + 1);
            var body = JsonSerializer.Deserialize<JsonElement>(item.EventJson);
            if (Field(body, "eventType") == "decision")
            {
                if (Fault == Fault.Transient && attempt == 1) throw new HttpRequestException(HttpRequestError.ConnectionError);
                if (Fault == Fault.Invalid) throw new InvalidDataException("Synthetic invalid receipt");
                if (Fault == Fault.Tls) throw new HttpRequestException(HttpRequestError.SecureConnectionError);
                if (Fault == Fault.Timeout) await Task.Delay(Timeout.InfiniteTimeSpan, token);
                if (OnDecision is { } hook) await hook(item);
            }
            Confirmed.Enqueue(item);
        }
    }

    // JSON shape mirrors ClinicalEndpoints' private RecordHistory/RecordVersion so the API reads it back identically.
    private sealed record TestRecordVersion(Guid Blob, ClinicalVersion Description);
    private sealed record TestRecordHistory(List<TestRecordVersion> Versions);
}

// Shared in-memory hospital audit journal for the synthetic API hosts in this assembly.
internal sealed class StubJournal : IAuditJournal
{
    public readonly ConcurrentDictionary<Guid, EvidenceSubmission> Items = new();
    public readonly ConcurrentDictionary<Guid, bool> Acknowledged = new();
    public Task AppendAsync(EvidenceSubmission item, CancellationToken token)
    {
        Items.TryAdd(item.EventId, item);
        return Task.CompletedTask;
    }
    public Task AcknowledgeAsync(Guid eventId, CancellationToken token)
    {
        if (!Items.ContainsKey(eventId))
            throw new InvalidOperationException("Missing journal event for acknowledgment.");
        Acknowledged[eventId] = true;
        return Task.CompletedTask;
    }
    public Task<PendingBatch> PendingAsync(Guid? after, CancellationToken token) =>
        Task.FromResult(new PendingBatch(Items.Values.Where(i => !Acknowledged.ContainsKey(i.EventId)).ToList(), null));
}
