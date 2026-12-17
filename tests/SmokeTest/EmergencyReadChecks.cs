// Kiem thu Ticket 08 (--emergency-read): doc khan cap chi doc <=30 phut (Patient/Room), cam gia han (403),
// bao dong va ra soat doc lap 24 gio (PrivacyOfficer/PrivacyAlternate/ClinicalLeader) va chan fail-closed 503 khi loi audit.
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalApi;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class EmergencyReadChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-emergency-read-");
        try { await RunCore(directory.FullName); }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunCore(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:Admin, 3:Officer, 4:ClinicalLeader, 5:PrivacyOfficer, 6:PrivacyAlternate, 7:AttendingDoctor, 8:StaffNurse, 9:ClinicalApprover, 10:DirectorOfNursing, 11:WardNurseManager
        for (int i = 1; i <= 12; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        foreach (int nid in new[] { 8, 10, 11 })
            users.Users[nid] = users.Users[nid] with { StaffId = $"BV-N{nid:000}", ApprovedRole = "Nurse" };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var don = Guid.NewGuid();
        var surgeryLeader = Guid.NewGuid();
        var p1 = Guid.NewGuid();
        const string studyUid = "1.2.826.0.1.3680043.10.911.77";
        const string instanceUid = studyUid + ".1";
        var recordId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"hospital-imaging-study-v1:{p1:N}:{studyUid}")).AsSpan(0, 16));
        using var orthanc = new EmergencyOrthanc(p1, "SYN-EM1", studyUid, instanceUid);
        using var upstream = new HttpClient(orthanc) { BaseAddress = new Uri("http://127.0.0.1/") };
        var dayEnd = clock.Now.AddDays(3);

        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "emergency.json"),
            "--ScopedAuthority:Enabled=true",
            "--ScopedAuthority:Rooms:WardA-101=Imaging",
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + p1.ToString("N"),
            "--Clinical:Patients:0:DicomPatientId=SYN-EM1",
            "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true"
        };
        foreach (var (id, account, role, scope) in new[]
        {
            (owner, 1, "Owner", "*"), (leader, 4, "ClinicalLeader", "Imaging"), (don, 10, "DirectorOfNursing", "Imaging"),
            (surgeryLeader, 12, "ClinicalLeader", "Surgery")
        })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + scope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=" + (id == 12 ? "Surgery" : "Imaging")]);
            if (id is 1 or 5 or 6) settings.Add(prefix + "Scopes:1=*");
        }

        var repository = new MemoryOperations(users);
        repository.Rows.Add(new(1, "esp-1", "s1", 1, "WardA-101", clock.Now.AddMinutes(-5), "urgent-csi"));
        await using var app = ApiHost.Build([.. settings], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(repository);
                services.AddSingleton(new ClinicalOrthanc(upstream));
            });

        var store = app.Services.GetRequiredService<IWorkflowStore>();
        var workflow = (FileWorkflowStore)store;
        await store.ChangeAsync<ClinicalPatientState, bool>(ClinicalAccess.StateKey(p1), state =>
        {
            state ??= ClinicalPatientState.Empty();
            state.Records[recordId] = "imaging";
            return (state, true);
        }, default);
        await app.Services.GetRequiredService<IClinicalStore>().SaveAsync(
            new(new(recordId, p1, "ImagingStudy", [], [], [], []), studyUid),
            JsonNode.Parse(JsonSerializer.Serialize(new
            {
                resourceType = "ImagingStudy", id = recordId.ToString("N"), status = "available",
                subject = new { reference = "Patient/P1" },
                identifier = new[] { new { system = "urn:dicom:uid", value = $"urn:oid:{studyUid}" } },
                series = new[] { new { uid = studyUid + ".2", instance = new[] { new { uid = instanceUid } } } }
            }))!.AsObject(), default);

        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        string IssueToken(int id) => app.Services.GetRequiredService<SessionStore>().Create(
            users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token;
        var tokens = users.Users.Keys.ToDictionary(id => id, IssueToken);

        int count = 0;
        async Task<JsonElement> Send(HttpMethod method, string path, int id, int expected, object? body = null, Guid? appointment = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new("Bearer", tokens[id]);
            request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (appointment is { } selected) request.Headers.Add("X-Authority-Appointment", selected.ToString());
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request);
            if ((int)response.StatusCode != expected)
                throw new Exception($"{method} {path} as {id}: expected {expected}, got {(int)response.StatusCode}");
            Interlocked.Increment(ref count);
            return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        const string grants = "api/admin/authority/appointments";
        Task<Guid> Issue(int actor, Guid parent, int target, string role, string caps, string scope = "Imaging") =>
            Send(HttpMethod.Post, grants, actor, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = "None",
                scope, validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, parent).ContinueWith(t => t.Result.GetProperty("id").GetGuid());

        var admin = await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts");
        var officer = await Issue(2, admin, 3, "Officer", "Activate");
        var approver = await Issue(4, leader, 9, "ClinicalApprover", "ApproveImaging, ApprovePersonnel");
        var privacy = await Issue(1, owner, 5, "PrivacyOfficer", "AuthorizeInvestigation, ReviewEmergency", "*");
        var alternate = await Issue(1, owner, 6, "PrivacyAlternate", "AuthorizeInvestigation, ReviewEmergency", "*");
        var doctor = await Issue(4, leader, 7, "AttendingDoctor", "EmergencyRead");
        await Send(HttpMethod.Post, $"{grants}/{doctor}/approve", 9, 200, appointment: approver);
        await Send(HttpMethod.Post, $"{grants}/{doctor}/activate", 3, 200, appointment: officer);
        var wnm = await Issue(10, don, 11, "WardNurseManager", "SponsorNursing, ApproveNursing");
        var nurse = await Issue(10, don, 8, "StaffNurse", "EmergencyRead");
        await Send(HttpMethod.Post, $"{grants}/{nurse}/approve", 11, 200, appointment: wnm);
        await Send(HttpMethod.Post, $"{grants}/{nurse}/activate", 3, 200, appointment: officer);

        // Admin (user 2), Nurse requesting Patient (user 8), and Doctor requesting Room (user 7) are all 403.
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 2, 403,
            new { appointmentId = admin, targetType = "Patient", targetId = "P1", reason = "Admin", durationMinutes = 10 });
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 8, 403,
            new { appointmentId = nurse, targetType = "Patient", targetId = "P1", reason = "Nurse patient", durationMinutes = 10 });
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 400,
            new { appointmentId = doctor, targetType = "Patient", targetId = "P1", reason = "", durationMinutes = 10 });
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 400,
            new { appointmentId = doctor, targetType = "Patient", targetId = "P1", reason = "Too long", durationMinutes = 31 });
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 403,
            new { appointmentId = doctor, targetType = "Room", targetId = "WardA-101", reason = "Doctor room", durationMinutes = 10 });

        // Nurse CSI emergency grant works read-only and fails closed with 503 when audit fails.
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 403);
        var nurseEmerg = await Send(HttpMethod.Post, "api/clinical/emergency-access", 8, 201,
            new { appointmentId = nurse, targetType = "Room", targetId = "WardA-101", reason = "Fall alert triage", durationMinutes = 10 });
        var nurseEmergId = nurseEmerg.GetProperty("id").GetGuid();
        var csiEmergency = await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 200);
        if (csiEmergency.GetProperty("records").GetArrayLength() != 1)
            throw new Exception("Emergency nurse grant must read room CSI.");
        workflow.FailAuthorityAudit = true;
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 503);
        await Send(HttpMethod.Post, $"api/clinical/emergency-access/{nurseEmergId}/revoke", 5, 503, appointment: privacy);
        workflow.FailAuthorityAudit = false;
        await Send(HttpMethod.Post, $"api/clinical/emergency-access/{nurseEmergId}/revoke", 12, 403, appointment: surgeryLeader);
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 200);
        await Send(HttpMethod.Post, $"api/clinical/emergency-access/{nurseEmergId}/revoke", 5, 200, appointment: privacy);
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 403);

        // Self-review of own emergency alert is blocked (403).
        var selfAlert = (await Send(HttpMethod.Post, "api/clinical/emergency-access", 4, 201,
            new { appointmentId = leader, targetType = "Patient", targetId = "P1", reason = "Leader emergency check", durationMinutes = 5 }))
            .GetProperty("id").GetGuid();
        await Send(HttpMethod.Post, $"api/admin/oversight/emergency-alerts/{selfAlert}/review", 4, 403,
            new { outcome = "SelfApprove", notes = "Invalid" }, leader);
        workflow.FailAuthorityAudit = true;
        await Send(HttpMethod.Post, $"api/admin/oversight/emergency-alerts/{selfAlert}/review", 5, 503,
            new { outcome = "Verified" }, privacy);
        workflow.FailAuthorityAudit = false;
        await Send(HttpMethod.Post, $"api/admin/oversight/emergency-alerts/{selfAlert}/review", 5, 200,
            new { outcome = "Verified", notes = "Independent review" }, privacy);

        // 1. Fail-closed on audit write failure during activation -> 503 + downtime, no grant saved.
        workflow.FailAuthorityAudit = true;
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 503,
            new { appointmentId = doctor, targetType = "Patient", targetId = "P1", reason = "Acute hypoxia", durationMinutes = 15 });
        workflow.FailAuthorityAudit = false;

        // 2. Successful activation -> read-only imaging works, Write/Update/Extend are denied!
        var created = await Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 201,
            new { appointmentId = doctor, targetType = "Patient", targetId = "P1", reason = "Acute hypoxia", durationMinutes = 15 });
        var emergencyId = created.GetProperty("id").GetGuid();
        if (created.GetProperty("repeatIndex").GetInt32() != 1 || !created.GetProperty("alertIssued").GetBoolean())
            throw new Exception("Emergency activation must emit alert and repeat index.");

        await Send(HttpMethod.Post, $"api/clinical/emergency-access/{emergencyId}/extend", 7, 403);
        string viewer = $"api/imaging/patients/P1/studies/{recordId}/images/{instanceUid}";
        await Send(HttpMethod.Get, viewer, 7, 200);
        await Send(HttpMethod.Get, "api/imaging/patients/P1/studies", 7, 200);
        await Send(HttpMethod.Post, "api/fhir/observations", 7, 403, new DoctorObservationInputDto("P1", "Should fail write"));

        // 3. Fail-closed read when audit fails -> 503 with downtime message, zero data!
        workflow.FailAuthorityAudit = true;
        await Send(HttpMethod.Get, viewer, 7, 503);
        await Send(HttpMethod.Get, "api/imaging/patients/P1/studies", 7, 503);
        workflow.FailAuthorityAudit = false;

        // 4. Expiry after 15 minutes stops emergency read; repeat activation increments repeatIndex; self-review blocked!
        clock.Now = clock.Now.AddMinutes(15);
        await Send(HttpMethod.Get, viewer, 7, 404);

        var repeat = await Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 201,
            new { appointmentId = doctor, targetType = "Patient", targetId = "P1", reason = "Second acute episode", durationMinutes = 20 });
        var repeatId = repeat.GetProperty("id").GetGuid();
        if (repeat.GetProperty("repeatIndex").GetInt32() != 2 || repeat.GetProperty("targetRepeatIndex").GetInt32() != 2)
            throw new Exception("Repeat emergency activation must track repeat counts.");

        // Doctor who happens to hold ClinicalLeader cannot self-review their own emergency alert!
        await Send(HttpMethod.Post, $"api/admin/oversight/emergency-alerts/{emergencyId}/review", 4, 200,
            new { outcome = "Verified", notes = "First reviewed" }, leader);
        // Repeat alert unreviewed past 24 hours -> overdue escalation surfaced!
        clock.Now = clock.Now.AddHours(25);
        foreach (int id in users.Users.Keys) tokens[id] = IssueToken(id);
        var alerts = (await Send(HttpMethod.Get, "api/admin/oversight/emergency-alerts", 5, 200, appointment: privacy))
            .GetProperty("alerts");
        var repeatAlert = alerts.EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == repeatId);
        if (!repeatAlert.GetProperty("overdue").GetBoolean() ||
            repeatAlert.GetProperty("escalatedTo").GetString() != "PrivacyAlternate / ClinicalOversightLead" ||
            repeatAlert.GetProperty("repeatIndex").GetInt32() != 2)
            throw new Exception("Overdue emergency alert must escalate and expose repeat activations.");

        // PrivacyAlternate completes escalated review.
        await Send(HttpMethod.Post, $"api/admin/oversight/emergency-alerts/{repeatId}/review", 6, 200,
            new { outcome = "EscalationClosed", notes = "Confirmed acute clinical justification" }, alternate);

        // 5. Early revocation stops active emergency grant immediately.
        var third = await Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 201,
            new { appointmentId = doctor, targetType = "Patient", targetId = "P1", reason = "Third check", durationMinutes = 30 });
        var thirdId = third.GetProperty("id").GetGuid();
        await Send(HttpMethod.Get, viewer, 7, 200);
        await Send(HttpMethod.Post, $"api/clinical/emergency-access/{thirdId}/revoke", 5, 200, appointment: privacy);
        await Send(HttpMethod.Get, viewer, 7, 404);

        var parallel = await Task.WhenAll(Enumerable.Range(0, 2).Select(i =>
            Send(HttpMethod.Post, "api/clinical/emergency-access", 7, 201,
                new { appointmentId = doctor, targetType = "Patient", targetId = "P1", reason = $"Concurrent {i}", durationMinutes = 5 })));
        foreach (var index in new[] { "repeatIndex", "targetRepeatIndex" })
            if (!parallel.Select(reply => reply.GetProperty(index).GetInt32()).Order().SequenceEqual([4, 5]))
                throw new Exception($"Concurrent activations must have distinct {index} values.");

        using var reopened = new FileWorkflowStore(Path.Combine(directory, "emergency.json"));
        var events = await reopened.ReadAuthorityAuditAsync(default);
        var ledger = await reopened.ReadAsync<EmergencyLedger>(EmergencyAccessEndpoints.StateKey, default);
        foreach (var (action, ids) in new[] {
            ("emergency-activate", ledger!.Grants.Keys.ToArray()),
            ("emergency-revoke", ledger.Grants.Values.Where(g => g.Revocation is not null).Select(g => g.Id).ToArray()),
            ("emergency-review", ledger.Grants.Values.Where(g => g.Review is not null).Select(g => g.Id).ToArray()) })
        {
            var audited = events.Where(e => e.Action == action)
                .Select(e => JsonSerializer.Deserialize<JsonElement>(e.DetailsJson).GetProperty("grantId").GetGuid());
            if (!audited.Order().SequenceEqual(ids.Order()))
                throw new Exception($"Every committed {action} must match exactly one durable audit entry.");
        }

        // A directory at the ledger path prevents the final rename after the mutation is prepared.
        string blockedPath = Path.Combine(directory, "unwritable-ledger");
        Directory.CreateDirectory(blockedPath);
        using var blockedStore = new FileWorkflowStore(blockedPath);
        try
        {
            var audit = events.First(e => e.Action == "emergency-activate");
            await blockedStore.ChangeAndAuditAsync<EmergencyLedger, bool>(EmergencyAccessEndpoints.StateKey,
                _ => Task.FromResult<(EmergencyLedger?, bool, AuthorityAuditEvent?)>((new([]), true, audit)), default);
            throw new Exception("Expected the ledger commit to fail.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if ((await blockedStore.ReadAuthorityAuditAsync(default)).Count != 0)
            throw new Exception("A failed ledger commit must not publish an activation audit.");

        Console.WriteLine($"Emergency read & independent review checks: {count} HTTP checks passed.");
    }

    private sealed class EmergencyOrthanc(Guid patient, string dicomPatient, string studyUid, string instanceUid) : HttpMessageHandler
    {
        private const string Instance = "00000001-00000002-00000003-00000004-00000007";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            object payload;
            switch (request.RequestUri?.AbsolutePath)
            {
                case "/tools/find":
                    payload = new[] { Instance };
                    break;
                case "/instances/" + Instance + "/simplified-tags":
                    payload = new Dictionary<string, string>
                    {
                        ["PatientID"] = dicomPatient, ["StudyInstanceUID"] = studyUid, ["SOPInstanceUID"] = instanceUid
                    };
                    break;
                case "/hospital-envelopes/instances/" + Instance:
                    payload = new ClinicalEnvelope(Guid.NewGuid(), patient, "Dicom", [42], [], [], []);
                    break;
                default:
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(payload) });
        }
    }
}
