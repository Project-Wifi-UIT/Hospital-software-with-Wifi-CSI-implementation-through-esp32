// Kiem thu Ticket 05 & 06 (--care-handover-observation): phan cong cham soc doc lap tung quyen,
// ban giao dung gio / chong lan co gioi han, chuyen giuong khong mo ho so, care-teams va ghi FHIR Observation theo phan cong.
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

internal static class CareHandoverObservationChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-care-handover-");
        try
        {
            await RunHandoverChecks(directory.FullName);
            await RunObservationChecks(directory.FullName);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunHandoverChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        for (int i = 1; i <= 10; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        users.Users[11] = users.Users[99] with { UserId = 11, StaffId = "BV-N011", IsAdmin = false, ApprovedRole = "Nurse" };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        const string histStudyUid = "1.2.826.0.1.3680043.10.911.101";
        const string histInstanceUid = histStudyUid + ".1";
        const string curStudyUid = "1.2.826.0.1.3680043.10.911.102";
        const string curInstanceUid = curStudyUid + ".1";
        var histRecordId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"hospital-imaging-study-v1:{p1:N}:{histStudyUid}")).AsSpan(0, 16));
        var curRecordId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"hospital-imaging-study-v1:{p1:N}:{curStudyUid}")).AsSpan(0, 16));

        using var orthanc = new DualStudyOrthanc(p1, "SYN-P1", histStudyUid, histInstanceUid, curStudyUid, curInstanceUid);
        using var upstream = new HttpClient(orthanc) { BaseAddress = new Uri("http://127.0.0.1/") };
        var dayEnd = clock.Now.AddHours(6);

        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-handover"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "handover.json"),
            "--ScopedAuthority:Enabled=true",
            "--ScopedAuthority:MaxHandoverOverlapMinutes=60",
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + p1.ToString("N"),
            "--Clinical:Patients:0:DicomPatientId=SYN-P1",
            "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true",
            "--Clinical:Patients:1:PatientId=P2", "--Clinical:Patients:1:Scope=" + p2.ToString("N"),
            "--Clinical:Patients:1:DicomPatientId=SYN-P2",
            "--Clinical:Patients:1:OrganizationScope=Imaging", "--Clinical:Patients:1:TreatmentConsent=true",
            "--Clinical:CareTeams:TeamA:PatientIds:0=P1"
        };
        foreach (var (id, account, role, scope) in new[] { (owner, 1, "Owner", "*"), (leader, 4, "ClinicalLeader", "Imaging") })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + scope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=Imaging"]);
            if (id == 1) settings.Add(prefix + "Scopes:1=*");
        }

        await using var app = ApiHost.Build([.. settings], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
                services.AddSingleton(new ClinicalOrthanc(upstream));
            });

        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        var store = app.Services.GetRequiredService<IClinicalStore>();
        await workflow.ChangeAsync<ClinicalPatientState, bool>(ClinicalAccess.StateKey(p1), state =>
        {
            state ??= ClinicalPatientState.Empty();
            state.Records[histRecordId] = "imaging";
            state.Records[curRecordId] = "imaging";
            return (state, true);
        }, default);
        foreach (var (rid, suid, iuid, started) in new[]
        {
            (histRecordId, histStudyUid, histInstanceUid, clock.Now.AddDays(-7).ToString("O")),
            (curRecordId, curStudyUid, curInstanceUid, clock.Now.ToString("O"))
        })
        {
            await store.SaveAsync(new(new(rid, p1, "ImagingStudy", [], [], [], []), suid),
                JsonNode.Parse(JsonSerializer.Serialize(new
                {
                    resourceType = "ImagingStudy", id = rid.ToString("N"), status = "available", started,
                    subject = new { reference = "Patient/P1" },
                    identifier = new[] { new { system = "urn:dicom:uid", value = $"urn:oid:{suid}" } },
                    series = new[] { new { uid = suid + ".2", instance = new[] { new { uid = iuid } } } }
                }))!.AsObject(), default);
        }

        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        var tokens = users.Users.Keys.ToDictionary(id => id, id => app.Services.GetRequiredService<SessionStore>().Create(
            users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token);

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
            count++;
            return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        const string grants = "api/admin/authority/appointments";
        Task<Guid> Issue(int actor, Guid parent, int target, string role, string caps, string del = "None") =>
            Send(HttpMethod.Post, grants, actor, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = del,
                scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, parent).ContinueWith(t => t.Result.GetProperty("id").GetGuid());
        async Task ApproveAndActivate(Guid grant, int approverId, Guid approverAppt, int officerId, Guid officerAppt)
        {
            await Send(HttpMethod.Post, $"{grants}/{grant}/approve", approverId, 200, appointment: approverAppt);
            await Send(HttpMethod.Post, $"{grants}/{grant}/activate", officerId, 200, appointment: officerAppt);
        }

        var admin = await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts");
        var officer = await Issue(2, admin, 3, "Officer", "Activate");
        var approver = await Issue(4, leader, 5, "ClinicalApprover", "ApproveImaging, ApprovePersonnel");
        var doc6 = await Issue(4, leader, 6, "AttendingDoctor", "Sponsor, WriteObservation");
        var doc7 = await Issue(4, leader, 7, "AttendingDoctor", "Sponsor, WriteObservation");
        var doc8 = await Issue(4, leader, 8, "ResidentDoctor", "WriteObservation");
        var doc9 = await Issue(4, leader, 9, "ResidentDoctor", "WriteObservation");
        await ApproveAndActivate(doc6, 5, approver, 3, officer);
        await ApproveAndActivate(doc7, 5, approver, 3, officer);
        await ApproveAndActivate(doc8, 5, approver, 3, officer);
        await ApproveAndActivate(doc9, 5, approver, 3, officer);

        // 1. Outgoing assignment for doc6 on P1 [now, now+2h).
        var outgoingId = Guid.NewGuid();
        var outgoingTerms = new ImagingAssignmentTerms(p1, 6, users.Users[6].StaffId, "ReadImaging", clock.Now, clock.Now.AddHours(2));
        var reqOut = new AssignmentRequest(outgoingTerms, 0, leader, doc6, "Initial shift");
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/care-assignments/{outgoingId}/sponsor", 4, 200, reqOut);
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/care-assignments/{outgoingId}/approve", 5, 200,
            reqOut with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/care-assignments/{outgoingId}/activate", 3, 200,
            reqOut with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });

        string histViewer = $"api/imaging/patients/P1/studies/{histRecordId}/images/{histInstanceUid}";
        string curViewer = $"api/imaging/patients/P1/studies/{curRecordId}/images/{curInstanceUid}";
        await Send(HttpMethod.Get, histViewer, 6, 200);
        await Send(HttpMethod.Get, curViewer, 6, 200);
        await Send(HttpMethod.Get, histViewer, 7, 404);
        await Send(HttpMethod.Get, "api/imaging/patients/P2/studies", 6, 404);

        // 2. Unapproved overlap & excessive overlap rejected; exact zero-overlap handover from doc6 to doc7 at T+30m.
        var cutover = clock.Now.AddMinutes(30);
        var incomingTerms = new ImagingAssignmentTerms(p1, 7, users.Users[7].StaffId, "ReadImaging", cutover, cutover.AddHours(2));
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{Guid.NewGuid()}/sponsor", 4, 403,
            new CareHandoverRequest(outgoingId, incomingTerms with { StartsAt = cutover.AddMinutes(-15) }, cutover, null, false, 0, leader, doc7, "Overlap without approval"));
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{Guid.NewGuid()}/sponsor", 4, 400,
            new CareHandoverRequest(outgoingId, incomingTerms with { StartsAt = cutover.AddMinutes(-90) }, cutover, "Too long", true, 0, leader, doc7, "Excessive overlap"));

        var handoverId = Guid.NewGuid();
        var handoverReq = new CareHandoverRequest(outgoingId, incomingTerms, cutover, null, false, 0, leader, doc7, "Shift handover");
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{handoverId}/sponsor", 4, 200, handoverReq);
        // Outgoing doctor 6 CANNOT approve their own handover!
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{handoverId}/approve", 6, 403,
            handoverReq with { ActorAppointment = doc6, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{handoverId}/approve", 5, 200,
            handoverReq with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{handoverId}/activate", 3, 200,
            handoverReq with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });

        // Before cutover: doc6 still has access, doc7 does not.
        await Send(HttpMethod.Get, curViewer, 6, 200);
        await Send(HttpMethod.Get, histViewer, 7, 404);

        // At cutover: doc6 immediately loses BOTH current & historical access (session stays valid on /api/me); doc7 reads BOTH historical & current!
        clock.Now = cutover;
        await Send(HttpMethod.Get, curViewer, 6, 404);
        await Send(HttpMethod.Get, histViewer, 6, 404);
        await Send(HttpMethod.Get, "api/me", 6, 200);
        await Send(HttpMethod.Get, histViewer, 7, 200);
        await Send(HttpMethod.Get, curViewer, 7, 200);

        // 3. Approved bounded overlap handover from doc7 to doc8 (cutover2 = now+40m, doc8 starts at now+25m, 15m overlap).
        var cutover2 = clock.Now.AddMinutes(40);
        var overlapStart = clock.Now.AddMinutes(25);
        var handover2Id = Guid.NewGuid();
        var handover2Terms = new ImagingAssignmentTerms(p1, 8, users.Users[8].StaffId, "ReadImaging", overlapStart, overlapStart.AddMinutes(30));
        var h2Req = new CareHandoverRequest(handoverId, handover2Terms, cutover2, "Complex imaging continuity", true, 0, leader, doc8, "Overlap handover");
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{handover2Id}/sponsor", 4, 200, h2Req);
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{handover2Id}/approve", 5, 200,
            h2Req with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{handover2Id}/activate", 3, 200,
            h2Req with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });

        clock.Now = overlapStart.AddMinutes(5);
        await Send(HttpMethod.Get, curViewer, 7, 200);
        await Send(HttpMethod.Get, histViewer, 8, 200);
        clock.Now = cutover2;
        await Send(HttpMethod.Get, curViewer, 7, 404);
        await Send(HttpMethod.Get, curViewer, 8, 200);
        clock.Now = handover2Terms.EndsAt;
        await Send(HttpMethod.Get, curViewer, 8, 404);
        await Send(HttpMethod.Get, histViewer, 8, 404);

        // 4. Bed transfer never grants chart/imaging access to unassigned clinicians.
        await Send(HttpMethod.Post, "api/clinical/patients/P1/bed-transfer", 4, 200,
            new BedTransferRequest("Room-202", "Moved ward"), appointment: leader);
        await Send(HttpMethod.Get, curViewer, 9, 404);
        await Send(HttpMethod.Get, curViewer, 11, 404);

        // 5. Care team assignment resolves explicitly to configured P1 only, leaving P2 denied.
        var teamBatch = Guid.NewGuid();
        var teamReq = new CareTeamAssignmentRequest(doc9, 9, users.Users[9].StaffId, "ReadImaging", clock.Now, clock.Now.AddMinutes(20), 0, leader, "TeamA rounds");
        await Send(HttpMethod.Post, $"api/clinical/care-teams/TeamA/assignments/{teamBatch}/sponsor", 4, 200, teamReq);
        await Send(HttpMethod.Post, $"api/clinical/care-teams/TeamA/assignments/{teamBatch}/approve", 5, 200,
            teamReq with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/care-teams/TeamA/assignments/{teamBatch}/activate", 3, 200,
            teamReq with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });
        await Send(HttpMethod.Get, curViewer, 9, 200);
        await Send(HttpMethod.Get, "api/imaging/patients/P2/studies", 9, 404);

        Console.WriteLine($"Care handover & historical imaging checks: {count} HTTP checks passed.");
    }

    private static async Task RunObservationChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        for (int i = 1; i <= 9; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", FullName = $"Dr {i}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(6);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-obs"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "obs.json"),
            "--ScopedAuthority:Enabled=true",
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + p1.ToString("N"),
            "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true",
            "--Clinical:Patients:1:PatientId=P2", "--Clinical:Patients:1:Scope=" + p2.ToString("N"),
            "--Clinical:Patients:1:OrganizationScope=Imaging", "--Clinical:Patients:1:TreatmentConsent=true"
        };
        foreach (var (id, account, role, scope) in new[] { (owner, 1, "Owner", "*"), (leader, 4, "ClinicalLeader", "Imaging") })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + scope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=Imaging"]);
            if (id == 1) settings.Add(prefix + "Scopes:1=*");
        }

        await using var app = ApiHost.Build([.. settings], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
            });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        var tokens = users.Users.Keys.ToDictionary(id => id, id => app.Services.GetRequiredService<SessionStore>().Create(
            users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token);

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
            count++;
            return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        const string grants = "api/admin/authority/appointments";
        Task<Guid> Issue(int actor, Guid parent, int target, string role, string caps) =>
            Send(HttpMethod.Post, grants, actor, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = "None",
                scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, parent).ContinueWith(t => t.Result.GetProperty("id").GetGuid());
        async Task Activate(Guid g, int appId, Guid appAppt, int offId, Guid offAppt)
        {
            await Send(HttpMethod.Post, $"{grants}/{g}/approve", appId, 200, appointment: appAppt);
            await Send(HttpMethod.Post, $"{grants}/{g}/activate", offId, 200, appointment: offAppt);
        }

        var admin = await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts");
        var officer = await Issue(2, admin, 3, "Officer", "Activate");
        var approver = await Issue(4, leader, 5, "ClinicalApprover", "ApproveImaging, ApprovePersonnel");
        var doc6 = await Issue(4, leader, 6, "AttendingDoctor", "Sponsor, WriteObservation");
        var doc7 = await Issue(4, leader, 7, "AttendingDoctor", "Sponsor, WriteObservation");
        var doc8 = await Issue(4, leader, 8, "ResidentDoctor", "None");
        await Activate(doc6, 5, approver, 3, officer);
        await Activate(doc7, 5, approver, 3, officer);
        await Activate(doc8, 5, approver, 3, officer);

        // Give doc6 ONLY ReadImaging; give doc7 Write on P1.
        async Task GrantCare(Guid assignId, Guid docAppt, int docId, string perm, DateTimeOffset start, DateTimeOffset end)
        {
            var terms = new ImagingAssignmentTerms(p1, docId, users.Users[docId].StaffId, perm, start, end);
            var req = new AssignmentRequest(terms, 0, leader, docAppt, $"Care {perm}");
            await Send(HttpMethod.Post, $"api/clinical/patients/P1/care-assignments/{assignId}/sponsor", 4, 200, req);
            await Send(HttpMethod.Post, $"api/clinical/patients/P1/care-assignments/{assignId}/approve", 5, 200,
                req with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
            await Send(HttpMethod.Post, $"api/clinical/patients/P1/care-assignments/{assignId}/activate", 3, 200,
                req with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });
        }

        await GrantCare(Guid.NewGuid(), doc6, 6, "ReadImaging", clock.Now, clock.Now.AddHours(1));
        var writeAssignId = Guid.NewGuid();
        await GrantCare(writeAssignId, doc7, 7, "Write", clock.Now, clock.Now.AddHours(2));

        var obsP1 = new DoctorObservationInputDto("P1", "Vitals stable", ObservationType: "Progress Note");
        var obsP2 = new DoctorObservationInputDto("P2", "Wrong patient note");

        // ReadImaging-only doc6 is DENIED from writing observation on both routes.
        await Send(HttpMethod.Post, "api/fhir/observations", 6, 403, obsP1);
        await Send(HttpMethod.Post, "api/clinical/observations", 6, 403, obsP1);

        // Assigned doc7 succeeds and performer matches doc7's own identity; P2 is denied.
        var fhirReply = await Send(HttpMethod.Post, "api/fhir/observations", 7, 200, obsP1);
        var fhirDoc = JsonDocument.Parse(fhirReply.GetProperty("data").GetString()!).RootElement;
        if (fhirDoc.GetProperty("performer")[0].GetProperty("reference").GetString() != "Practitioner/BV-D007")
            throw new Exception("FHIR Observation performer must match authenticated doctor StaffId.");
        await Send(HttpMethod.Post, "api/fhir/observations", 7, 403, obsP2);
        await Send(HttpMethod.Post, "api/clinical/observations", 7, 403, obsP2);

        // Handover Write assignment from doc7 to doc8 at cutover; verify outgoing denied, incoming attributed, then expiry denies.
        var cutover = clock.Now.AddMinutes(30);
        var doc8End = cutover.AddMinutes(30);
        var hId = Guid.NewGuid();
        var hReq = new CareHandoverRequest(writeAssignId,
            new ImagingAssignmentTerms(p1, 8, users.Users[8].StaffId, "Write", cutover, doc8End),
            cutover, null, false, 0, leader, doc8, "Observation handover");
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{hId}/sponsor", 4, 200, hReq);
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{hId}/approve", 5, 200,
            hReq with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/handovers/{hId}/activate", 3, 200,
            hReq with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });

        clock.Now = cutover;
        await Send(HttpMethod.Post, "api/fhir/observations", 7, 403, obsP1);
        var doc8Reply = await Send(HttpMethod.Post, "api/fhir/observations", 8, 200, obsP1);
        var doc8Fhir = JsonDocument.Parse(doc8Reply.GetProperty("data").GetString()!).RootElement;
        if (doc8Fhir.GetProperty("performer")[0].GetProperty("reference").GetString() != "Practitioner/BV-D008")
            throw new Exception("Handed-over FHIR Observation performer must match doc8.");

        clock.Now = doc8End;
        await Send(HttpMethod.Post, "api/fhir/observations", 8, 403, obsP1);

        var audit = await app.Services.GetRequiredService<IWorkflowStore>().ReadAuthorityAuditAsync(default);
        if (audit.Count(e => e.Action == "write-fhir-observation" && e.TargetRef == "P1") != 2)
            throw new Exception("Observation audit events missing.");
        Console.WriteLine($"Assigned observation checks: {count} HTTP checks passed.");
    }

    private sealed class DualStudyOrthanc(Guid patient, string dicomPatient, string s1, string i1, string s2, string i2) : HttpMessageHandler
    {
        private const string Inst1 = "00000001-00000002-00000003-00000004-00000001";
        private const string Inst2 = "00000001-00000002-00000003-00000004-00000002";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            object payload;
            switch (request.RequestUri?.AbsolutePath)
            {
                case "/tools/find":
                {
                    var doc = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
                    var uid = doc.GetProperty("Query").GetProperty("StudyInstanceUID").GetString();
                    payload = uid == s1 ? new[] { Inst1 } : uid == s2 ? new[] { Inst2 } : Array.Empty<string>();
                    break;
                }
                case "/instances/" + Inst1 + "/simplified-tags":
                    payload = new Dictionary<string, string> { ["PatientID"] = dicomPatient, ["StudyInstanceUID"] = s1, ["SOPInstanceUID"] = i1 };
                    break;
                case "/instances/" + Inst2 + "/simplified-tags":
                    payload = new Dictionary<string, string> { ["PatientID"] = dicomPatient, ["StudyInstanceUID"] = s2, ["SOPInstanceUID"] = i2 };
                    break;
                case "/hospital-envelopes/instances/" + Inst1:
                case "/hospital-envelopes/instances/" + Inst2:
                    payload = new ClinicalEnvelope(Guid.NewGuid(), patient, "Dicom", [42], [], [], []);
                    break;
                default:
                    return new(HttpStatusCode.NotFound);
            }
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(payload) };
        }
    }
}
