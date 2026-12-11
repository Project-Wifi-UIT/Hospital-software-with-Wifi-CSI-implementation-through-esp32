// Kiem thu Ticket 09 & 10 (--oversight-reports): dieu tra theo vu viec (PrivacyOfficer/PrivacyAlternate/AccessAuditor),
// phe duyet ho so lam sang rieng (ClinicalApprover) va bao cao/xuat che nhom nho + che bu tru (QualityAnalyst/ExecutiveViewer).
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HospitalApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class OversightReportChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-oversight-reports-");
        try
        {
            await RunInvestigationChecks(directory.FullName);
            await RunReportChecks(directory.FullName);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunInvestigationChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:PrivacyOfficer, 3:Administrator, 4:AccessAuditor, 5:PrivacyAlternate, 6:ClinicalApprover, 7:TargetDoctor, 8:OutOfScopeDoctor
        for (int i = 1; i <= 8; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(10);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-inv"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "inv.json"),
            "--ScopedAuthority:Enabled=true",
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + p1.ToString("N"),
            "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true",
            "--Clinical:Patients:1:PatientId=P2", "--Clinical:Patients:1:Scope=" + p2.ToString("N"),
            "--Clinical:Patients:1:OrganizationScope=Surgery", "--Clinical:Patients:1:TreatmentConsent=true"
        };
        foreach (var (id, account, role, scope) in new[] { (owner, 1, "Owner", "*"), (leader, 7, "ClinicalLeader", "Imaging") })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + scope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=*", prefix + "Scopes:1=Imaging"]);
        }

        await using var app = ApiHost.Build([.. settings], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
            });

        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent("EmergencyAccess", "emergency-read", 7, "BV-D007",
            null, "P1", "Imaging", "Allowed", "{}", clock.Now), default);
        await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent("EmergencyAccess", "emergency-read", 8, "BV-D008",
            null, "P2", "Surgery", "Allowed", "{}", clock.Now), default);

        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        string Token(int id) => app.Services.GetRequiredService<SessionStore>().Create(
            users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token;
        var tokens = users.Users.Keys.ToDictionary(id => id, Token);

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
        Task<Guid> Issue(int actor, Guid parent, int target, string role, string caps, string scope = "*") =>
            Send(HttpMethod.Post, grants, actor, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = "None",
                scope, validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, parent).ContinueWith(t => t.Result.GetProperty("id").GetGuid());

        var po = await Issue(1, owner, 2, "PrivacyOfficer", "AuthorizeInvestigation, ReviewEmergency");
        var alt = await Issue(1, owner, 5, "PrivacyAlternate", "AuthorizeInvestigation, ReviewEmergency");
        var admin = await Issue(1, owner, 3, "Administrator", "ManageAccounts", "Imaging");
        var auditor = await Issue(1, owner, 4, "AccessAuditor", "AuditAccess");
        var clinicalApprover = await Issue(7, leader, 6, "ClinicalApprover", "ApproveImaging, ApprovePersonnel", "Imaging");

        // 1. PrivacyOfficer cannot open a case implicating themselves; PrivacyAlternate handles it!
        await Send(HttpMethod.Post, "api/admin/oversight/cases", 2, 403, new
        {
            purpose = "PO complaint", auditorStaffId = "BV-D004", auditorAppointmentId = auditor,
            scopeStaffIds = new[] { "BV-D002" }, scopePatientIds = Array.Empty<string>(), scopeRooms = Array.Empty<string>(),
            implicatedStaffIds = new[] { "BV-D002" }, validUntil = clock.Now.AddHours(2), allowExport = false
        }, po);
        var altCaseId = (await Send(HttpMethod.Post, "api/admin/oversight/cases", 5, 201, new
        {
            purpose = "PO conflict handled by alternate", auditorStaffId = "BV-D004", auditorAppointmentId = auditor,
            scopeStaffIds = new[] { "BV-D002" }, scopePatientIds = Array.Empty<string>(), scopeRooms = Array.Empty<string>(),
            implicatedStaffIds = new[] { "BV-D002" }, validUntil = clock.Now.AddHours(2), allowExport = false
        }, alt)).GetProperty("id").GetGuid();
        // Implicated PO cannot view or close the case; export disabled -> 403.
        await Send(HttpMethod.Get, $"api/admin/oversight/cases/{altCaseId}", 2, 403, appointment: po);
        await Send(HttpMethod.Post, $"api/admin/oversight/cases/{altCaseId}/close", 2, 403, appointment: po);
        await Send(HttpMethod.Post, $"api/admin/oversight/cases/{altCaseId}/export", 4, 403, appointment: auditor);

        // 2. Case implicating Owner (1) and Admin (3) scoped to BV-D007 & P1.
        var caseExpiry = clock.Now.AddHours(3);
        var caseId = (await Send(HttpMethod.Post, "api/admin/oversight/cases", 2, 201, new
        {
            purpose = "Audit emergency P1 read", auditorStaffId = "BV-D004", auditorAppointmentId = auditor,
            scopeStaffIds = new[] { "BV-D007" }, scopePatientIds = new[] { "P1" }, scopeRooms = Array.Empty<string>(),
            implicatedStaffIds = new[] { "BV-D001", "BV-D003" }, validUntil = caseExpiry, allowExport = true
        }, po)).GetProperty("id").GetGuid();
        await Send(HttpMethod.Get, $"api/admin/oversight/cases/{caseId}", 1, 403, appointment: owner);
        await Send(HttpMethod.Get, $"api/admin/oversight/cases/{caseId}", 3, 403, appointment: admin);

        // Audit read returns ONLY case-scoped events (P1 / BV-D007), never P2 / BV-D008!
        var auditView = await Send(HttpMethod.Get, $"api/admin/oversight/cases/{caseId}/audit", 4, 200, appointment: auditor);
        var auditTargets = auditView.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("targetRef").GetString()).ToArray();
        if (!auditTargets.Contains("P1") || auditTargets.Contains("P2"))
            throw new Exception("Case-scoped audit must include P1 and exclude out-of-scope P2.");

        // Clinical content requires separate ClinicalApprover approval & respects expiry.
        await Send(HttpMethod.Get, $"api/admin/oversight/cases/{caseId}/clinical/P1", 4, 403, appointment: auditor);
        await Send(HttpMethod.Post, $"api/admin/oversight/cases/{caseId}/clinical-approval", 2, 403,
            new { patientIds = new[] { "P1" }, validUntil = clock.Now.AddMinutes(30), reason = "PO cannot approve clinical" }, po);
        var clinExp = clock.Now.AddMinutes(30);
        await Send(HttpMethod.Post, $"api/admin/oversight/cases/{caseId}/clinical-approval", 6, 200,
            new { patientIds = new[] { "P1" }, validUntil = clinExp, reason = "Verify patient chart access" }, clinicalApprover);
        await Send(HttpMethod.Get, $"api/admin/oversight/cases/{caseId}/clinical/P1", 4, 200, appointment: auditor);

        // Export allowed & logged.
        await Send(HttpMethod.Post, $"api/admin/oversight/cases/{caseId}/export", 4, 200, appointment: auditor);

        // Expire clinical approval first, then expire full case.
        clock.Now = clinExp;
        await Send(HttpMethod.Get, $"api/admin/oversight/cases/{caseId}/clinical/P1", 4, 403, appointment: auditor);
        clock.Now = caseExpiry;
        await Send(HttpMethod.Get, $"api/admin/oversight/cases/{caseId}/audit", 4, 403, appointment: auditor);
        await Send(HttpMethod.Post, $"api/admin/oversight/cases/{caseId}/export", 4, 403, appointment: auditor);

        var fullAudit = await workflow.ReadAuthorityAuditAsync(default);
        if (!fullAudit.Any(e => e.Action == "case-open") || !fullAudit.Any(e => e.Action == "case-clinical-read") ||
            !fullAudit.Any(e => e.Action == "case-export"))
            throw new Exception("Oversight case decisions and export audits missing.");
        Console.WriteLine($"Oversight case investigation checks: {count} HTTP checks passed.");
    }

    private static async Task RunReportChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:QualityAnalyst+AttendingDoctor (same identity!), 3:ExecutiveViewer, 4:ClinicalLeader
        for (int i = 1; i <= 4; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(6);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-rep"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "rep.json"),
            "--ScopedAuthority:Enabled=true",
            "--ScopedAuthority:SmallCellThreshold=5"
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
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=*", prefix + "Scopes:1=Imaging", prefix + "Scopes:2=Surgery"]);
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
        async Task<JsonElement> Send(HttpMethod method, string path, int id, int expected, object? body = null,
            Guid? appointment = null, Guid? extraAppointment = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new("Bearer", tokens[id]);
            request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (appointment is { } selected) request.Headers.Add("X-Authority-Appointment", selected.ToString());
            if (extraAppointment is { } extra) request.Headers.Add("X-Authority-Appointment", extra.ToString());
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request);
            if ((int)response.StatusCode != expected)
                throw new Exception($"{method} {path} as {id}: expected {expected}, got {(int)response.StatusCode}");
            count++;
            return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        const string grants = "api/admin/authority/appointments";
        Task<Guid> Issue(int actor, Guid parent, int target, string role, string caps, string scope = "*") =>
            Send(HttpMethod.Post, grants, actor, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = "None",
                scope, validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, parent).ContinueWith(t => t.Result.GetProperty("id").GetGuid());

        // User 2 holds BOTH QualityAnalyst (Imaging only) AND AttendingDoctor; User 3 holds ExecutiveViewer.
        var qa = await Issue(1, owner, 2, "QualityAnalyst", "ViewAggregate", "Imaging");
        var authorAdmin = await Issue(1, owner, 2, "Administrator", "ManageAccounts", "Imaging");
        var admin = await Issue(1, owner, 4, "Administrator", "AppointOfficer, ManageAccounts", "Imaging");
        var officer = await Issue(4, admin, 1, "Officer", "Activate", "Imaging");
        var clinApp = await Issue(4, leader, 3, "ClinicalApprover", "ApprovePersonnel, ApproveImaging", "Imaging");
        var doc = await Issue(4, leader, 2, "AttendingDoctor", "Sponsor", "Imaging");
        await Send(HttpMethod.Post, $"{grants}/{doc}/approve", 3, 200, appointment: clinApp);
        await Send(HttpMethod.Post, $"{grants}/{doc}/activate", 1, 200, appointment: officer);
        var exec = await Issue(1, owner, 3, "ExecutiveViewer", "ViewExecutiveSummary");

        // Seed Surgery with 1 small cell (count=2) + companion smallish cell (count=7) + large cell (count=20) to verify complementary suppression!
        await Send(HttpMethod.Post, "api/admin/reports/metrics", 1, 200, new
        {
            scope = "Imaging",
            buckets = new[]
            {
                new { unit = "Imaging", category = "RareAlert", count = 2 },
                new { unit = "Imaging", category = "RoutineRead", count = 15 }
            }
        }, owner);
        await Send(HttpMethod.Post, "api/admin/reports/metrics", 1, 200, new
        {
            scope = "Surgery",
            buckets = new[] { new { unit = "Surgery", category = "SurgRead", count = 20 } }
        }, owner);

        // ADR 0001 isolation: user 2 using AttendingDoctor appointment or 2 appointments or requesting Surgery -> 403!
        await Send(HttpMethod.Get, "api/admin/reports/quality?unit=Imaging", 2, 403, appointment: doc);
        await Send(HttpMethod.Get, "api/admin/reports/quality?unit=Imaging", 2, 403, appointment: qa, extraAppointment: doc);
        await Send(HttpMethod.Get, "api/admin/reports/quality?unit=Surgery", 2, 403, appointment: qa);
        await Send(HttpMethod.Get, "api/admin/reports/quality?unit=Imaging", 3, 403, appointment: exec);

        // Quality display & export use IDENTICAL small-cell + complementary suppression rules!
        var qaDisplay = await Send(HttpMethod.Get, "api/admin/reports/quality?unit=Imaging", 2, 200, appointment: qa);
        var qaExport = await Send(HttpMethod.Post, "api/admin/reports/quality/export", 2, 200,
            new { unit = "Imaging", format = "csv" }, qa);
        var dispBuckets = qaDisplay.GetProperty("buckets").EnumerateArray().ToArray();
        var expBuckets = qaExport.GetProperty("report").GetProperty("buckets").EnumerateArray().ToArray();
        if (dispBuckets.Length != 2 || !dispBuckets.All(b => b.GetProperty("suppressed").GetBoolean()) ||
            qaDisplay.GetProperty("visibleTotal").GetInt32() != 0 ||
            JsonSerializer.Serialize(dispBuckets) != JsonSerializer.Serialize(expBuckets) ||
            !qaExport.GetProperty("csv").GetString()!.Contains("SUPPRESSED"))
            throw new Exception("Display and export must enforce identical small-cell & complementary suppression.");

        // Executive summary: unapproved draft hidden; self-approval blocked; approved summary applies disclosure!
        var draftId = (await Send(HttpMethod.Post, "api/admin/reports/executive/summaries", 2, 201, new
        {
            title = "Q4 Hospital Summary",
            buckets = new[]
            {
                new { unit = "Imaging", category = "Rare", count = 3 },
                new { unit = "Imaging", category = "Standard", count = 25 },
                new { unit = "Surgery", category = "Rare", count = 1 }
            }
        }, qa)).GetProperty("id").GetGuid();

        var beforeApproval = await Send(HttpMethod.Get, "api/admin/reports/executive", 3, 200, appointment: exec);
        if (beforeApproval.GetProperty("summaries").GetArrayLength() != 0)
            throw new Exception("ExecutiveViewer must NOT see unapproved draft summaries.");

        await Send(HttpMethod.Post, $"api/admin/reports/executive/summaries/{draftId}/approve", 2, 403, appointment: authorAdmin);
        await Send(HttpMethod.Post, $"api/admin/reports/executive/summaries/{draftId}/approve", 1, 200, appointment: owner);

        var execDisplay = await Send(HttpMethod.Get, "api/admin/reports/executive", 3, 200, appointment: exec);
        var execExport = await Send(HttpMethod.Post, "api/admin/reports/executive/export", 3, 200, new { format = "json" }, exec);
        var execSum = execDisplay.GetProperty("summaries")[0].GetProperty("report");
        var expSum = execExport.GetProperty("summaries")[0].GetProperty("report");
        if (execSum.GetProperty("visibleTotal").GetInt32() != 25 ||
            JsonSerializer.Serialize(execSum) != JsonSerializer.Serialize(expSum))
            throw new Exception("Executive display and export must match and suppress small cells.");

        var audit = await app.Services.GetRequiredService<IWorkflowStore>().ReadAuthorityAuditAsync(default);
        if (!audit.Any(e => e.Action == "quality-export") || !audit.Any(e => e.Action == "executive-export"))
            throw new Exception("Report export audit entries missing.");
        Console.WriteLine($"Aggregate reports & disclosure checks: {count} HTTP checks passed.");
    }
}
