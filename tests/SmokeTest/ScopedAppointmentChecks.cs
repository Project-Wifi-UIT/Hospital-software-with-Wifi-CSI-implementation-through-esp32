// Kiem thu Ticket 03 (--scoped-appointments): bo nhiem theo don vi, uy quyen (Delegation), tam thoi (Acting),
// tach biet nhiem vu (SoD), 403-before-404, thu hoi chuoi cha va kiem tra khong hoi quy khi ScopedAuthority:Enabled=false.
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class ScopedAppointmentChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-authority-");
        try
        {
            await RunMode(false, directory.FullName);
            await RunMode(true, directory.FullName);
            await RunMode(true, Path.Combine(directory.FullName, "accounts"), accountChecksOnly: true);
            await RunActingAndHardeningChecks(directory.FullName);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunMode(bool scoped, string directory, bool accountChecksOnly = false)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        for (int i = 1; i <= 10; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);
        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var patient = Guid.NewGuid();
        var outsiderPatient = Guid.NewGuid();
        const string studyUid = "1.2.826.0.1.3680043.10.911.10";
        const string instanceUid = studyUid + ".1";
        const string dicomPatient = "SYNTHETIC-P1";
        var recordId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"hospital-imaging-study-v1:{patient:N}:{studyUid}")).AsSpan(0, 16));
        string viewer = $"api/imaging/patients/P1/studies/{recordId}/images/{instanceUid}";
        using var orthanc = new SyntheticOrthanc(patient, dicomPatient, studyUid, instanceUid);
        using var upstream = new HttpClient(orthanc) { BaseAddress = new Uri("http://127.0.0.1/") };
        var dayEnd = clock.Now.AddHours(2);
        (Guid Id, int Account, string Role, string Power)[] configured = [(Guid.NewGuid(), 4, "MedicalDirector", "Sponsor"),
            (Guid.NewGuid(), 5, "DepartmentChief", "Approve"), (Guid.NewGuid(), 7, "AttendingDoctor", "None"),
            (Guid.NewGuid(), 3, "StaffAccessOfficer", "Activate")];
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical"),
            "--Workflow:LocalPath=" + Path.Combine(directory, scoped + ".json"),
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + patient.ToString("N"),
            "--Clinical:Patients:0:DicomPatientId=" + dicomPatient,
            "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true",
            "--Clinical:Patients:1:PatientId=P2", "--Clinical:Patients:1:Scope=" + outsiderPatient.ToString("N"),
            "--Clinical:Patients:1:OrganizationScope=Surgery", "--Clinical:Patients:1:TreatmentConsent=true"
        };
        if (scoped) settings.Add("--ScopedAuthority:Enabled=true");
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
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=" + (id == 8 ? "Surgery" : "Imaging")]);
            // A 0.9.1 configured root Owner can have only a named unit in People.
            if (id is 9 or 10) settings.Add(prefix + "Scopes:1=Surgery");
            if (id == 10) settings.Add(prefix + "Scopes:2=DA_LIEU");
        }
        foreach (var (id, account, role, power) in configured)
        {
            var prefix = $"--Clinical:Phase2:Appointments:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "PatientScope=" + patient.ToString("N"), prefix + "Role=" + role, prefix + "Capabilities=" + power,
                prefix + "Verified=true", prefix + "Revoked=false", prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"),
                prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        var repository = new MemoryOperations(users);
        await using var app = ApiHost.Build([.. settings], users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
        {
            services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
            services.AddSingleton<IOperationsRepository>(repository);
            services.AddSingleton(new ClinicalOrthanc(upstream));
        });
        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        await workflow.ChangeAsync<ClinicalPatientState, bool>(ClinicalAccess.StateKey(patient), state =>
        {
            state ??= ClinicalPatientState.Empty();
            state.Records.Add(recordId, "imaging");
            return (state, true);
        }, default);
        await app.Services.GetRequiredService<IClinicalStore>().SaveAsync(
            new(new(recordId, patient, "ImagingStudy", [], [], [], []), studyUid),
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
        string Token(int id) => app.Services.GetRequiredService<SessionStore>().Create(users.Users[id].StaffId,
            AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token;
        var tokens = users.Users.Keys.ToDictionary(id => id, Token);

        int count = 0;
        async Task<JsonElement> Send(HttpMethod method, string path, int id, int expected, object? body = null,
            Guid? appointment = null, bool privateSocket = true, Guid? additionalAppointment = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (id != 0) request.Headers.Authorization = new("Bearer", tokens[id]);
            if (privateSocket) request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (appointment is { } selected) request.Headers.Add("X-Authority-Appointment", selected.ToString());
            if (additionalAppointment is { } extra) request.Headers.Add("X-Authority-Appointment", extra.ToString());
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request);
            if ((int)response.StatusCode != expected)
                throw new Exception($"{method} {path} as {id}: expected {expected}, got {(int)response.StatusCode}");
            count++;
            return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        const string grants = "api/admin/authority/appointments";
        Task<JsonElement> Account(string action, int actor, int target, int expected, Guid? appointment = null) =>
            Send(HttpMethod.Put, $"api/admin/users/{users.Users[target].StaffId}/{action}", actor, expected, appointment: appointment);
        string Imaging(Guid id, string op, int p = 1) => $"api/clinical/patients/P{p}/imaging-assignments/{id}/{op}";
        var configuredAssignment = Guid.NewGuid();
        var configuredRequest = new AssignmentRequest(new(patient, 7, users.Users[7].StaffId, "ReadImaging", clock.Now, dayEnd.AddMinutes(-1)),
            0, configured[0].Id, configured[2].Id, "Synthetic pilot");
        async Task AssertImaging(bool allowed)
        {
            var list = await Send(HttpMethod.Get, "api/imaging/patients", 7, 200);
            if ((list.GetProperty("patients").GetArrayLength() == 1) != allowed)
                throw new Exception("Unexpected patient visibility on the existing imaging route.");
            await Send(HttpMethod.Get, "api/imaging/patients/P1/studies", 7, allowed ? 200 : 404);
            await Send(HttpMethod.Get, viewer, 7, allowed ? 200 : 404);
        }
        if (!scoped)
        {
            await Send(HttpMethod.Get, grants, 99, 404, appointment: owner);
            await Account("suspend", 99, 6, 200);
            await Account("unsuspend", 99, 6, 200);
            await Account("revoke-sessions", 99, 6, 200);
            await Send(HttpMethod.Post, Imaging(configuredAssignment, "sponsor"), 4, 200, configuredRequest);
            await Send(HttpMethod.Post, Imaging(configuredAssignment, "approve"), 5, 200,
                configuredRequest with { ActorAppointment = configured[1].Id, CareNeed = null, ExpectedRevision = 1 });
            await Send(HttpMethod.Post, Imaging(configuredAssignment, "activate"), 3, 200,
                configuredRequest with { ActorAppointment = configured[3].Id, CareNeed = null, ExpectedRevision = 2 });
            await AssertImaging(true);
            Console.WriteLine($"Scoped authority disabled: {count} HTTP checks passed.");
            return;
        }
        foreach (var operation in new[] { "suspend", "unsuspend", "revoke-sessions" })
            await Account(operation, 99, 6, 403);
        await Send(HttpMethod.Get, grants, 0, 401);
        await Send(HttpMethod.Get, grants, 1, 404, appointment: owner, privateSocket: false);
        await Send(HttpMethod.Post, grants, 1, 400, new { targetStaffId = (string?)null }, owner);
        await Send(HttpMethod.Post, grants, 1, 400, new { role = "Officer" }, owner);
        await Send(HttpMethod.Post, Imaging(configuredAssignment, "sponsor"), 4, 403, configuredRequest);
        await AssertImaging(false);

        async Task<Guid> Issue(int actor, Guid parent, int target, string role, string capabilities, string delegable,
            int expected = 201, string scope = "Imaging", DateTimeOffset? end = null, string kind = "Appointment", Guid? reissue = null)
        {
            var result = await Send(HttpMethod.Post, grants, actor, expected, new { targetStaffId = users.Users[target].StaffId, role,
                capabilities, delegable, scope, validUntil = end ?? dayEnd.AddMinutes(-1), kind, reissues = reissue }, parent);
            return expected == 201 ? result.GetProperty("id").GetGuid() : Guid.Empty;
        }
        Task<JsonElement> Decide(Guid grant, string operation, int actor, Guid appointment, int expected) =>
            Send(HttpMethod.Post, $"{grants}/{grant}/{operation}", actor, expected, appointment: appointment);

        if (accountChecksOnly)
        {
            async Task IssueDepartment(string scope, string departmentCode, int status, int actor = 1, int target = 10)
            {
                var result = await Send(HttpMethod.Post, grants, actor, status, new
                {
                    targetStaffId = users.Users[target].StaffId, role = "Administrator", capabilities = "ManageAccounts",
                    delegable = "None", scope, departmentCode, validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
                }, owner);
                if (status == 201 && result.GetProperty("id").GetGuid() == Guid.Empty)
                    throw new Exception("Missing department grant ID.");
            }
            foreach (var code in new[] { "UNKNOWN", "CNTT", "da_lieu", "*", "" })
                await IssueDepartment(code, code, 400);
            await IssueDepartment("DA_LIEU", "TIM_MACH", 400);
            await IssueDepartment("DA_LIEU", "DA_LIEU", 403, actor: 99);
            await IssueDepartment("DA_LIEU", "DA_LIEU", 403, target: 8);
            await IssueDepartment("DA_LIEU", "DA_LIEU", 201);
            await Issue(1, owner, 10, "Administrator", "ManageAccounts", "None", scope: "Surgery");
        }

        await Issue(1, owner, 1, "Administrator", "ManageAccounts", "None", 403);
        await Issue(99, owner, 2, "Administrator", "ManageAccounts", "None", 403);
        var admin = await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts", "None");
        await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts", "None", 409);
        var surgeryAdmin = await Issue(1, owner, 9, "Administrator", "ManageAccounts", "None", scope: "Surgery");
        var imagingAdmin = await Issue(1, owner, 9, "Administrator", "ManageAccounts", "None");
        if (accountChecksOnly)
        {
            var choices = await Send(HttpMethod.Get, "api/admin/account-access", 9, 200);
            if (choices.GetProperty("appointments").GetArrayLength() != 2)
                throw new Exception("Expected both valid management appointments");
            await Send(HttpMethod.Get, "api/admin/users", 2, 403);
            var visible = await Send(HttpMethod.Get, "api/admin/users", 2, 200, appointment: admin);
            if (!visible.EnumerateArray().Any(row => row.GetProperty("userId").GetInt32() == 6) ||
                visible.EnumerateArray().Any(row => row.GetProperty("userId").GetInt32() is 8 or 9 or 10))
                throw new Exception("Account list must respect selected appointment and protected targets");
            await Send(HttpMethod.Delete, "api/admin/users/BV-D002", 1, 403, appointment: owner);
            await Send(HttpMethod.Delete, "api/admin/users/BV-D001", 1, 403, appointment: owner);
            await Send(HttpMethod.Delete, "api/admin/users/BV-D008", 2, 403, appointment: admin);
            await Send(HttpMethod.Delete, "api/admin/users/BV-D006", 2, 200, appointment: admin);
            if (await users.FindAsync("BV-D006") is not null || users.Users[6].ApprovalStatus != "DELETED")
                throw new Exception("Successful deletion must persist on the server");
            await Send(HttpMethod.Delete, "api/admin/users/BV-D006", 2, 403, appointment: admin);
            await Send(HttpMethod.Get, "api/admin/users/activity", 2, 403);
            await Send(HttpMethod.Get, "api/admin/users/activity", 9, 403, appointment: admin);
            var activity = await Send(HttpMethod.Get, "api/admin/users/activity", 2, 200, appointment: admin);
            var deletion = activity.EnumerateArray().Single();
            if (deletion.GetProperty("action").GetString() != "delete")
                throw new Exception("Account activity must include the committed server deletion.");
            var logId = deletion.GetProperty("logId").GetString();
            var detail = await Send(HttpMethod.Get, $"api/admin/users/activity?id={logId}", 2, 200, appointment: admin);
            var other = await Send(HttpMethod.Get, $"api/admin/users/activity?id={logId}", 9, 200, appointment: imagingAdmin);
            if (detail.GetArrayLength() != 1 || other.GetArrayLength() != 0)
                throw new Exception("Account activity details must be limited to their recorded actor and appointment.");
            await Decide(admin, "revoke", 1, owner, 200);
            await Send(HttpMethod.Get, "api/admin/users/activity", 2, 403, appointment: admin);
            await Send(HttpMethod.Delete, "api/admin/users/BV-D002", 1, 200, appointment: owner);
            Console.WriteLine($"Scoped account management: {count} HTTP checks passed.");
            return;
        }
        await Issue(2, admin, 8, "Officer", "Activate", "None", 403, scope: "Surgery");
        await Issue(2, admin, 8, "Officer", "Activate", "None", 403);
        await Issue(2, admin, 3, "Officer", "Activate", "ManageAccounts", 403);
        await Issue(2, admin, 3, "Officer", "Activate", "None", 403, end: dayEnd);
        var officer = await Issue(2, admin, 3, "Officer", "Activate", "None");
        var approver = await Issue(4, leader, 5, "ClinicalApprover", "ApproveImaging, ApprovePersonnel", "None");
        var personal = await Issue(4, leader, 6, "ResidentDoctor", "None", "None");
        await Decide(personal, "activate", 3, officer, 409);
        await Decide(personal, "approve", 6, approver, 403);
        await Decide(personal, "approve", 4, leader, 403);
        await Decide(personal, "approve", 5, approver, 200);
        await Decide(personal, "activate", 3, officer, 200);

        var sponsor = await Issue(4, leader, 7, "AttendingDoctor", "Sponsor", "Sponsor");
        await Decide(sponsor, "approve", 5, approver, 200);
        await Decide(sponsor, "activate", 3, officer, 200);
        await Issue(7, sponsor, 8, "AttendingDoctor", "Sponsor", "None", 403, scope: "Surgery", kind: "Delegation");
        await Issue(7, sponsor, 6, "AttendingDoctor", "Sponsor", "None", 403, end: dayEnd, kind: "Delegation");
        var expiresAt = clock.Now.AddMinutes(3);
        var acting = await Issue(7, sponsor, 6, "AttendingDoctor", "Sponsor", "None", end: expiresAt, kind: "Delegation");
        await Decide(acting, "approve", 5, approver, 200);
        await Decide(acting, "activate", 3, officer, 200);

        var terms = new ImagingAssignmentTerms(patient, 7, users.Users[7].StaffId, "ReadImaging", clock.Now, expiresAt);
        var request = new AssignmentRequest(terms, 0, acting, sponsor, "Synthetic care");
        var imaging = Guid.NewGuid();
        await Send(HttpMethod.Post, Imaging(imaging, "sponsor", 2), 6, 403, request with { Terms = terms with { PatientScope = outsiderPatient } });
        await Send(HttpMethod.Post, Imaging(imaging, "sponsor"), 6, 200, request);
        var approval = request with { ActorAppointment = approver, ExpectedRevision = 1, CareNeed = null };
        await Send(HttpMethod.Post, Imaging(imaging, "approve"), 7, 403, approval);
        await Send(HttpMethod.Post, Imaging(imaging, "approve"), 5, 200, approval);
        await Send(HttpMethod.Post, Imaging(imaging, "activate"), 3, 200, approval with { ActorAppointment = officer, ExpectedRevision = 2 });
        await AssertImaging(true);
        var rowView = await Send(HttpMethod.Get, $"{grants}/{acting}", 5, 200, appointment: approver);
        if (!rowView.GetProperty("effective").GetBoolean() ||
            rowView.GetProperty("grant").GetProperty("issued").GetProperty("appointmentId").GetGuid() != sponsor)
            throw new Exception("Appointment audit does not show the live delegation and its grantor.");
        var cycle = Guid.NewGuid();
        var cycleParent = Guid.NewGuid();
        var forged = Guid.NewGuid();
        await workflow.ChangeAsync<AuthorityLedger, bool>(ScopedAuthority.StateKey, state =>
        {
            var row = state!.Grants[acting];
            state.Grants[cycle] = row with { Id = cycle, Delegable = AuthorityPower.Sponsor,
                Issued = new(cycleParent, 7, users.Users[7].StaffId, row.ValidFrom) };
            state.Grants[cycleParent] = row with { Id = cycleParent, AccountId = 7, StaffId = users.Users[7].StaffId,
                Delegable = AuthorityPower.Sponsor, Issued = new(cycle, 6, users.Users[6].StaffId, row.ValidFrom) };
            state.Grants[forged] = state.Grants[admin] with { Id = forged, AccountId = 8, StaffId = users.Users[8].StaffId };
            return (state, true);
        }, default);
        await Send(HttpMethod.Post, Imaging(Guid.NewGuid(), "sponsor"), 6, 403, request with { ActorAppointment = cycle });
        await Account("revoke-sessions", 8, 7, 403, forged);
        clock.Now = expiresAt;
        await AssertImaging(false);
        await Send(HttpMethod.Get, "api/me", 6, 200);

        await Account("suspend", 2, 8, 403, admin);
        await Account("suspend", 2, 9, 403, admin);
        await Account("suspend", 9, 9, 403, surgeryAdmin);
        await Account("suspend", 9, 10, 403, surgeryAdmin);
        await Account("suspend", 9, 10, 403, imagingAdmin);
        await Send(HttpMethod.Put, "api/admin/users/BV-D010/suspend", 9, 403, appointment: imagingAdmin, additionalAppointment: surgeryAdmin);
        await Send(HttpMethod.Post, "api/admin/clinical/patients/P1/grants/BV-D007/revoke", 99, 403, new ClinicalRevocation("ReadImaging", false));
        await Send(HttpMethod.Post, "api/admin/clinical/patients/P2/grants/BV-D007/revoke", 2, 403, new ClinicalRevocation("ReadImaging", false), admin);
        await Account("suspend", 2, 6, 200, admin);
        await Send(HttpMethod.Get, "api/me", 6, 401);
        await Account("unsuspend", 2, 6, 200, admin);
        await Send(HttpMethod.Get, "api/me", 6, 401);
        tokens[6] = Token(6);
        await Send(HttpMethod.Get, "api/me", 6, 200);
        await Account("revoke-sessions", 2, 6, 200, admin);
        await Send(HttpMethod.Get, "api/me", 6, 401);
        if (users.SecurityAudits.Count != 3 || users.Users[6].TokenVersion != 4 ||
            !repository.ScopedAccountAppointments.SequenceEqual(new[] { admin, admin, admin }))
            throw new Exception("Scoped account changes must audit once and increment TokenVersion.");

        // Phân công thứ hai đang còn hạn khi quyền cha của officer bị thu hồi.
        var activeImaging = Guid.NewGuid();
        var activeRequest = new AssignmentRequest(terms with { StartsAt = clock.Now, EndsAt = clock.Now.AddMinutes(10) },
            0, leader, sponsor, "Synthetic care after acting appointment expired");
        await Send(HttpMethod.Post, Imaging(activeImaging, "sponsor"), 4, 200, activeRequest);
        await Send(HttpMethod.Post, Imaging(activeImaging, "approve"), 5, 200,
            activeRequest with { ActorAppointment = approver, CareNeed = null, ExpectedRevision = 1 });
        await Send(HttpMethod.Post, Imaging(activeImaging, "activate"), 3, 200,
            activeRequest with { ActorAppointment = officer, CareNeed = null, ExpectedRevision = 2 });
        await AssertImaging(true);
        await Account("suspend", 2, 3, 200, admin);
        await Send(HttpMethod.Get, "api/me", 3, 401);
        await AssertImaging(false);
        await Issue(4, leader, 7, "AttendingDoctor", "Sponsor", "Sponsor", 409, reissue: sponsor);
        await Account("unsuspend", 2, 3, 200, admin);
        await Send(HttpMethod.Get, "api/me", 3, 401);
        tokens[3] = Token(3);
        await AssertImaging(true);
        var held = orthanc.PauseAttachment();
        var inFlight = Send(HttpMethod.Get, viewer, 7, 404);
        try
        {
            await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Decide(admin, "revoke", 1, owner, 200);
        }
        finally { held.Release.TrySetResult(); }
        await inFlight;
        await Send(HttpMethod.Get, "api/me", 3, 200);
        await Send(HttpMethod.Get, "api/me", 7, 200);
        await Account("revoke-sessions", 2, 7, 403, admin);
        await Decide(personal, "activate", 3, officer, 403);
        await AssertImaging(false);
        await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts", "None", 409);
        var nextAdmin = await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts", "None", reissue: admin);
        await Account("revoke-sessions", 2, 6, 200, nextAdmin);
        var nextOfficer = await Issue(2, nextAdmin, 3, "Officer", "Activate", "None", reissue: officer);
        var nextPersonal = await Issue(4, leader, 6, "ResidentDoctor", "None", "None", reissue: personal);
        await Decide(nextPersonal, "activate", 3, nextOfficer, 409);
        await Decide(nextPersonal, "approve", 5, approver, 200);
        await Decide(nextPersonal, "activate", 3, nextOfficer, 200);
        await AssertImaging(false);
        var nextRecipient = await Issue(4, leader, 7, "AttendingDoctor", "Sponsor", "Sponsor", reissue: sponsor);
        await Decide(nextRecipient, "approve", 5, approver, 200);
        await Decide(nextRecipient, "activate", 3, nextOfficer, 200);
        var newImaging = Guid.NewGuid();
        var newRequest = activeRequest with { RecipientAppointment = nextRecipient };
        await Send(HttpMethod.Post, Imaging(newImaging, "sponsor"), 4, 200, newRequest);
        await Send(HttpMethod.Post, Imaging(newImaging, "approve"), 5, 200,
            newRequest with { ActorAppointment = approver, CareNeed = null, ExpectedRevision = 1 });
        await Send(HttpMethod.Post, Imaging(newImaging, "activate"), 3, 200,
            newRequest with { ActorAppointment = nextOfficer, CareNeed = null, ExpectedRevision = 2 });
        await AssertImaging(true);
        await Send(HttpMethod.Post, "api/admin/clinical/patients/P1/grants/BV-D007/revoke", 2, 200,
            new ClinicalRevocation("ReadImaging", false), nextAdmin);
        await AssertImaging(false);
        await Send(HttpMethod.Get, "api/me", 7, 200);
        if (nextAdmin == admin || nextOfficer == officer || nextPersonal == personal)
            throw new Exception("Reissue must record a new grant ID.");
        await Send(HttpMethod.Get, grants, 1, 200, appointment: owner);
        var auditDirectory = Path.Combine(directory, scoped + ".json.dicom-release-audit");
        var dicomAudit = Directory.EnumerateFiles(auditDirectory, "*.json")
            .Select(path => JsonSerializer.Deserialize<DicomReleaseEvent>(File.ReadAllText(path), JsonSerializerOptions.Web))
            .Where(entry => entry is { AccountId: 7 } && entry.PatientScope == patient && entry.StudyRecordId == recordId &&
                entry.InstanceUid == instanceUid).Select(entry => entry!.Outcome).ToHashSet();
        if (!dicomAudit.SetEquals(new[] { "Released", "Denied" }))
            throw new Exception("DICOM audit is missing attributable allow or deny decisions.");
        Console.WriteLine($"Scoped authority enabled: {count} HTTP checks plus audit checks passed.");
    }

    private static async Task RunActingAndHardeningChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        for (int i = 1; i <= 10; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);
        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var patient = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(4);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-acting"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "acting.json"),
            "--ScopedAuthority:Enabled=true",
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + patient.ToString("N"),
            "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true"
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
        var repository = new MemoryOperations(users);
        await using var app = ApiHost.Build([.. settings], users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
        {
            services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
            services.AddSingleton<IOperationsRepository>(repository);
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
        Task<Guid> Issue(int actor, Guid parent, int target, string role, string capabilities, string delegable,
            int expected = 201, string kind = "Appointment", DateTimeOffset? validFrom = null, DateTimeOffset? end = null,
            string? reason = null, Guid? reissue = null)
        {
            var body = new { targetStaffId = users.Users[target].StaffId, role, capabilities, delegable,
                scope = "Imaging", validUntil = end ?? dayEnd.AddMinutes(-1), kind, reissues = reissue,
                validFrom, reason };
            return Send(HttpMethod.Post, grants, actor, expected, body, parent)
                .ContinueWith(t => expected == 201 ? t.Result.GetProperty("id").GetGuid() : Guid.Empty);
        }

        // 1. Unauthorized caller receives 403 before 404 on missing patient/staff in ClinicalGrantEndpoints.
        await Send(HttpMethod.Get, "api/admin/clinical/patients/MISSING/grants/BV-D007", 99, 403);
        await Send(HttpMethod.Put, "api/admin/clinical/patients/MISSING/grants/BV-D007", 99, 403, new { });
        await Send(HttpMethod.Post, "api/admin/clinical/patients/MISSING/grants/BV-D007/revoke", 99, 403, new ClinicalRevocation("ReadImaging", false));
        await Send(HttpMethod.Get, "api/admin/clinical/key-plan/BV-D099", 99, 403);

        // 2. Setup admin, officer, approver, and dual-role leader+officer to test issuer-cannot-activate SoD.
        var admin = await Issue(1, owner, 2, "Administrator", "AppointOfficer, ManageAccounts", "None");
        var officer = await Issue(2, admin, 3, "Officer", "Activate", "None");
        var leaderOfficer = await Issue(2, admin, 4, "Officer", "Activate", "None");
        var approver = await Issue(4, leader, 5, "ClinicalApprover", "ApproveImaging, ApprovePersonnel", "None");

        // 3. Acting appointment missing reason -> 400; valid future-start Acting appointment -> approve + activate before start.
        await Issue(4, leader, 6, "AttendingDoctor", "Sponsor", "None", 400, "Acting",
            validFrom: clock.Now.AddMinutes(10), end: clock.Now.AddMinutes(40));
        var actingStart = clock.Now.AddMinutes(10);
        var actingEnd = clock.Now.AddMinutes(40);
        var acting = await Issue(4, leader, 6, "AttendingDoctor", "Sponsor", "None", 201, "Acting",
            validFrom: actingStart, end: actingEnd, reason: "Holiday cover for Dr. 7");
        await Send(HttpMethod.Post, $"{grants}/{acting}/approve", 5, 200, appointment: approver);
        // Issuer (user 4) holding Officer appointment CANNOT activate their own issued grant!
        await Send(HttpMethod.Post, $"{grants}/{acting}/activate", 4, 403, appointment: leaderOfficer);
        await Send(HttpMethod.Post, $"{grants}/{acting}/activate", 3, 200, appointment: officer);

        // Before ValidFrom: acting appointment is NOT yet effective.
        var viewBefore = await Send(HttpMethod.Get, $"{grants}/{acting}", 5, 200, appointment: approver);
        if (viewBefore.GetProperty("effective").GetBoolean())
            throw new Exception("Acting appointment must not be effective before ValidFrom.");
        var dummyImaging = Guid.NewGuid();
        var dummyTerms = new ImagingAssignmentTerms(patient, 7, users.Users[7].StaffId, "ReadImaging", actingStart, actingEnd);
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/imaging-assignments/{dummyImaging}/sponsor", 6, 403,
            new AssignmentRequest(dummyTerms, 0, acting, acting, "Early"));

        // Advance clock into [actingStart, actingEnd): acting appointment becomes effective and can sponsor!
        clock.Now = actingStart.AddMinutes(1);
        var viewDuring = await Send(HttpMethod.Get, $"{grants}/{acting}", 5, 200, appointment: approver);
        if (!viewDuring.GetProperty("effective").GetBoolean())
            throw new Exception("Acting appointment must be effective inside its window.");
        var actingTarget = await Issue(4, leader, 7, "AttendingDoctor", "Sponsor", "None");
        await Send(HttpMethod.Post, $"{grants}/{actingTarget}/approve", 5, 200, appointment: approver);
        await Send(HttpMethod.Post, $"{grants}/{actingTarget}/activate", 3, 200, appointment: officer);
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/imaging-assignments/{dummyImaging}/sponsor", 6, 200,
            new AssignmentRequest(dummyTerms with { StartsAt = clock.Now, EndsAt = actingEnd }, 0, acting, actingTarget, "Covering P1"));

        // At actingEnd: acting appointment automatically expires!
        clock.Now = actingEnd;
        var viewAfter = await Send(HttpMethod.Get, $"{grants}/{acting}", 5, 200, appointment: approver);
        if (viewAfter.GetProperty("effective").GetBoolean())
            throw new Exception("Acting appointment must expire at ValidUntil.");
        await Send(HttpMethod.Post, $"api/clinical/patients/P1/imaging-assignments/{Guid.NewGuid()}/sponsor", 6, 403,
            new AssignmentRequest(dummyTerms with { StartsAt = clock.Now, EndsAt = clock.Now.AddMinutes(10) }, 0, acting, actingTarget, "Expired"));

        // Reissue expired Acting appointment with new window.
        var reissued = await Issue(4, leader, 6, "AttendingDoctor", "Sponsor", "None", 201, "Acting",
            validFrom: clock.Now.AddMinutes(5), end: clock.Now.AddMinutes(30), reason: "Extended cover", reissue: acting);
        if (reissued == acting) throw new Exception("Reissued acting appointment must receive a new ID.");
        Console.WriteLine($"Scoped authority acting & hardening checks: {count} HTTP checks passed.");
    }

    // Máy chủ giả trả attachment không chứa ảnh thật. Có thể tạm dừng giữa lần đọc và quyết định phát hành.
    private sealed class SyntheticOrthanc(Guid patient, string dicomPatient, string studyUid, string instanceUid) : HttpMessageHandler
    {
        private const string Instance = "00000001-00000002-00000003-00000004-00000005";
        private Hold? hold;
        public sealed record Hold(TaskCompletionSource Entered, TaskCompletionSource Release);

        public Hold PauseAttachment()
        {
            var next = new Hold(new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));
            Interlocked.Exchange(ref hold, next);
            return next;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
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
                    if (Interlocked.Exchange(ref hold, null) is { } pending)
                    {
                        pending.Entered.SetResult();
                        await pending.Release.Task.WaitAsync(cancellationToken);
                    }
                    payload = new ClinicalEnvelope(Guid.NewGuid(), patient, "Dicom", [42], [], [], []);
                    break;
                default:
                    return new(HttpStatusCode.NotFound);
            }
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(payload) };
        }
    }
}
