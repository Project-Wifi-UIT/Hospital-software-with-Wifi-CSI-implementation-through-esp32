using System.Net.Http.Json;
using System.Security.Cryptography;
using HospitalApi;
using HospitalUsers.Models;

using Microsoft.Extensions.DependencyInjection;

internal static partial class ClinicalChecks
{
    private static async Task CheckAssignmentRuntime(string[] settings, MemoryRepository users, MemoryAuthenticators credentials,
        MutableClock clock, Guid scope, string viewerPath)
    {
        // Khởi động lại trên cùng dữ liệu để kiểm tra cả grant cũ đã lưu lẫn grant cấu hình.
        users.Users[7] = users.Users[1] with { UserId = 7, StaffId = "BV-D007" };
        credentials.Records[7] = new("unused", Guid.NewGuid(), 0, null);
        await using var app = ApiHost.Build([.. settings, "--Clinical:Phase2:Enabled=true",
            "--Clinical:Patients:1:Grants:0:StaffId=BV-D007", "--Clinical:Patients:1:Grants:0:ReadImaging=true"], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
                services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, PrivateSocketTestFilter>());
        var config = app.Configuration;
        string Prefix(Guid id) => $"Clinical:Phase2:Appointments:{id:N}:";
        Guid Seed(int account, AssignmentRole role, AssignmentCapability capability)
        {
            var id = Guid.NewGuid();
            var key = Prefix(id);
            config[key + "AccountId"] = account.ToString();
            config[key + "StaffId"] = users.Users[account].StaffId;
            config[key + "PatientScope"] = scope.ToString("N");
            config[key + "Role"] = role.ToString();
            config[key + "Capabilities"] = capability.ToString();
            config[key + "Verified"] = "true";
            config[key + "Revoked"] = "false";
            config[key + "ValidFrom"] = clock.Now.AddHours(-1).ToString("O");
            config[key + "ValidUntil"] = clock.Now.AddHours(1).ToString("O");
            return id;
        }
        var sponsor = Seed(7, AssignmentRole.AttendingDoctor, AssignmentCapability.Sponsor | AssignmentCapability.Approve);
        var approver = Seed(1, AssignmentRole.DepartmentChief, AssignmentCapability.Approve);
        var recipient = Seed(2, AssignmentRole.ResidentDoctor, AssignmentCapability.None);
        var officer = Seed(3, AssignmentRole.StaffAccessOfficer, AssignmentCapability.Activate);
        await Start(app);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = Address(app) };
        var sessions = app.Services.GetRequiredService<SessionStore>();
        var tokens = new[] { 1, 2, 3, 7, 99 }.ToDictionary(i => i, i => sessions.Create(users.Users[i].StaffId,
            AuthenticatorService.SessionVersion(users.Users[i], credentials.Records[i]))!.Value.Token);
        Guid id = Guid.NewGuid();
        string route = $"api/clinical/patients/P1/imaging-assignments/{id}/";
        const string grantRoute = "api/admin/clinical/patients/P1/grants/BV-D002";
        var terms = new ImagingAssignmentTerms(scope, 2, users.Users[2].StaffId, "ReadImaging", clock.Now.AddMinutes(1), clock.Now.AddMinutes(5));
        var request = new AssignmentRequest(terms, 0, sponsor, recipient, "Synthetic pilot");
        async Task<int> Send(HttpMethod method, string path, int account, object? body = null)
        {
            using var message = new HttpRequestMessage(method, path);
            if (account != 0) message.Headers.Authorization = new("Bearer", tokens[account]);
            message.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (body is not null) message.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(message);
            return (int)response.StatusCode;
        }
        Task<int> Post(string step, int account, AssignmentRequest input) => Send(HttpMethod.Post, route + step, account, input);
        Task<int> Read() => Send(HttpMethod.Get, viewerPath, 2);
        Check(await Read() == 404, "Cutover ignores previously persisted imaging grant");
        Check(await Send(HttpMethod.Get, "api/imaging/patients/P2/studies", 7) == 404, "Cutover ignores configured imaging grant");
        Check(await Send(HttpMethod.Put, grantRoute, 99, new ClinicalGrantUpdate(new(terms.EndsAt, ReadImaging: true), 0)) == 403,
            "Cutover blocks direct admin grants");
        Check(await Post("sponsor", 0, request) == 401 && await Post("sponsor", 2, request) == 403, "Only the authenticated appointment holder may sponsor");
        Check(await Post("sponsor", 7, request with { Terms = terms with { PatientScope = Guid.NewGuid() } }) == 400, "Route binds patient scope");
        users.Users[7] = users.Users[7] with { TokenVersion = users.Users[7].TokenVersion + 1 };
        Check(await Post("sponsor", 7, request) == 401, "Stale sponsor session cannot advance the workflow");
        tokens[7] = sessions.Create(users.Users[7].StaffId, AuthenticatorService.SessionVersion(users.Users[7], credentials.Records[7]))!.Value.Token;
        config[Prefix(recipient) + "Verified"] = "false";
        Check(await Post("sponsor", 7, request) == 403, "Unverified recipient appointment is denied");
        config[Prefix(recipient) + "Verified"] = "true";
        Check(await Post("sponsor", 7, request) == 200, "Verified sponsor records bounded assignment");
        var approval = request with { ExpectedRevision = 1, ActorAppointment = approver, CareNeed = null };
        Check(await Post("approve", 7, approval with { ActorAppointment = sponsor }) == 403, "Sponsor cannot approve the same assignment");
        Check(await Post("approve", 1, approval with { Terms = terms with { EndsAt = terms.EndsAt.AddSeconds(1) } }) == 409,
            "Approval rejects time window substitution");
        Check(await Post("approve", 1, approval with { Terms = terms with { AccountId = 7 } }) == 409,
            "Approval rejects recipient substitution");
        config[Prefix(sponsor) + "Revoked"] = "true";
        Check(await Post("approve", 1, approval) == 403, "Approval rechecks upstream sponsorship");
        config[Prefix(sponsor) + "Revoked"] = "false";
        var concurrent = await Task.WhenAll(Post("approve", 1, approval), Post("approve", 1, approval));
        Check(concurrent.Order().SequenceEqual([200, 409]), "Competing approvals commit exactly one revision");
        var activation = approval with { ExpectedRevision = 2, ActorAppointment = officer };
        Check(await Post("activate", 1, activation) == 403 && await Read() == 404, "Only the appointed officer may activate");
        Check(await Post("activate", 3, activation) == 200 && await Post("activate", 3, activation) == 409, "Activation commits once");
        var state = await app.Services.GetRequiredService<ClinicalAccess>().StateAsync(scope, default);
        var history = state!.Assignments[id].State;
        Check(history is { Revision: 3, Sponsorship.AccountId: 7, Approval.AccountId: 1, Activation.AccountId: 3 },
            "Persisted activation records all three accountable actors");
        Check(await Read() == 404, "Future activation cannot release a DICOM envelope");
        clock.Now = terms.StartsAt;
        Check(await Read() == 200, "Effective assignment releases the protected DICOM on the normal viewer route");
        config["Clinical:Patients:0:DicomPatientId"] = "DEMO-REBOUND";
        Check(await Send(HttpMethod.Get, "api/imaging/patients/DEMO-P1/studies", 2) == 404,
            "Changing the DICOM patient binding invalidates the approved assignment");
        config["Clinical:Patients:0:DicomPatientId"] = "DEMO-DICOM1";
        config[Prefix(sponsor) + "ValidUntil"] = clock.Now.ToString("O");
        Check(await Read() == 404, "Expired upstream appointment blocks the same session");
        config[Prefix(sponsor) + "ValidUntil"] = clock.Now.AddHours(1).ToString("O");
        foreach (var appointment in new[] { sponsor, approver, recipient, officer })
        {
            config[Prefix(appointment) + "Revoked"] = "true";
            Check(await Read() == 404, "Next download rechecks " + config[Prefix(appointment) + "Role"]);
            config[Prefix(appointment) + "Revoked"] = "false";
        }
        users.Users[7] = users.Users[7] with { ApprovalStatus = "SUSPENDED" };
        Check(await Read() == 404, "Suspending the sponsor removes upstream authority");
        users.Users[7] = users.Users[7] with { ApprovalStatus = "APPROVED" };
        clock.Now = terms.EndsAt;
        Check(await Read() == 404, "Exclusive assignment end blocks the same signed-in doctor");
        clock.Now = terms.StartsAt;
        Check(await Send(HttpMethod.Post, grantRoute + "/revoke", 99, new ClinicalRevocation("ReadImaging", false)) == 200 &&
            await Read() == 404 && await Post("activate", 3, activation) == 409, "Administrative revocation is durable and blocks replay");
        await app.StopAsync();
    }
}
