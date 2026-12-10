// Kiem thu Ticket 07 (--nursing-shift-csi): phan cong ca truc dieu duong theo phong (DirectorOfNursing, WardNurseManager,
// ChargeNurse routine cover delegation, StaffNurse, Officer), ban giao ca va loc cua so CSI / handoff notes.
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class NursingShiftCsiChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-nursing-csi-");
        try { await RunCore(directory.FullName); }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunCore(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:Admin, 3:Officer, 4:DirectorOfNursing, 5:WardNurseManagerA, 6:ChargeNurseA, 7:StaffNurseA1, 8:StaffNurseA2, 9:StaffNurseB, 10:LegacyNurseManagedRoom, 11:BlanketDoctor
        users.Users[1] = users.Users[99] with { UserId = 1, StaffId = "BV-D001", IsAdmin = false };
        users.Users[2] = users.Users[99] with { UserId = 2, StaffId = "BV-D002", IsAdmin = false };
        users.Users[3] = users.Users[99] with { UserId = 3, StaffId = "BV-D003", IsAdmin = false };
        for (int i = 4; i <= 10; i++)
            users.Users[i] = users.Users[99] with
            {
                UserId = i, StaffId = $"BV-N{i:000}", IsAdmin = false,
                ApprovedRole = "Nurse", ManagedRoom = i == 10 ? "WardA-101" : ""
            };
        users.Users[11] = users.Users[99] with { UserId = 11, StaffId = "BV-D011", IsAdmin = false, ApprovedRole = "Doctor" };

        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var don = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(8);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "nursing.json"),
            "--Workflow:ProtectionKeys=" + Path.Combine(directory, "keys"),
            "--ScopedAuthority:Enabled=true",
            "--ScopedAuthority:Rooms:WardA-101=WardA",
            "--ScopedAuthority:Rooms:WardB-201=WardB"
        };
        foreach (var (id, account, role, scope) in new[] { (owner, 1, "Owner", "*"), (don, 4, "DirectorOfNursing", "WardA") })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + scope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=" + (id == 9 ? "WardB" : "WardA")]);
            if (id == 1) settings.Add(prefix + "Scopes:1=*");
        }

        var repository = new MemoryOperations(users);
        var t0 = clock.Now;
        repository.Rows.Add(new(1, "esp-a", "s1", 1, "WardA-101", t0.AddMinutes(-30), "prior-shift"));
        repository.Rows.Add(new(1, "esp-a", "s1", 2, "WardA-101", t0.AddMinutes(10), "shift-1"));
        repository.Rows.Add(new(1, "esp-a", "s1", 3, "WardA-101", t0.AddHours(2).AddMinutes(10), "shift-2"));
        repository.Rows.Add(new(1, "esp-b", "s2", 1, "WardB-201", t0.AddMinutes(10), "ward-b"));

        await using var app = ApiHost.Build([.. settings], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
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
        Task<Guid> Issue(int actor, Guid parent, int target, string role, string caps, string del = "None",
            string kind = "Appointment", DateTimeOffset? end = null) =>
            Send(HttpMethod.Post, grants, actor, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = del,
                scope = "WardA", validUntil = end ?? dayEnd.AddMinutes(-1), kind
            }, parent).ContinueWith(t => t.Result.GetProperty("id").GetGuid());

        var admin = (await Send(HttpMethod.Post, grants, 1, 201, new
        {
            targetStaffId = users.Users[2].StaffId, role = "Administrator", capabilities = "AppointOfficer, ManageAccounts",
            delegable = "None", scope = "WardA", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, owner)).GetProperty("id").GetGuid();
        var officer = await Issue(2, admin, 3, "Officer", "Activate");
        var wnm = await Issue(4, don, 5, "WardNurseManager", "SponsorNursing, ApproveNursing, EmergencyRead", del: "ApproveNursing");
        var charge = await Issue(4, don, 6, "ChargeNurse", "SponsorNursing");
        await Send(HttpMethod.Post, $"{grants}/{charge}/approve", 5, 200, appointment: wnm);
        await Send(HttpMethod.Post, $"{grants}/{charge}/activate", 3, 200, appointment: officer);
        var nurse1 = await Issue(4, don, 7, "StaffNurse", "EmergencyRead");
        await Send(HttpMethod.Post, $"{grants}/{nurse1}/approve", 5, 200, appointment: wnm);
        await Send(HttpMethod.Post, $"{grants}/{nurse1}/activate", 3, 200, appointment: officer);
        var nurse2 = await Issue(4, don, 8, "StaffNurse", "EmergencyRead");
        await Send(HttpMethod.Post, $"{grants}/{nurse2}/approve", 5, 200, appointment: wnm);
        await Send(HttpMethod.Post, $"{grants}/{nurse2}/activate", 3, 200, appointment: officer);

        // 1. Legacy ManagedRoom nurse and blanket Doctor are denied CSI in scoped mode.
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 10, 403);
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 11, 403);
        await Send(HttpMethod.Get, "api/handoff/rooms/WardA-101", 10, 404);

        // 2. Shift 1 for nurse1 [T0, T0+2h). Non-delegated ChargeNurse CANNOT approve!
        var shift1Id = Guid.NewGuid();
        var shift1Terms = new NursingShiftTerms("WardA-101", 7, users.Users[7].StaffId, "ReadCsi", t0, t0.AddHours(2), RoutineCover: true);
        var shift1Req = new NursingShiftRequest(shift1Terms, 0, don, nurse1, "Morning shift");
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{shift1Id}/sponsor", 4, 200, shift1Req);
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{shift1Id}/approve", 6, 403,
            shift1Req with { ActorAppointment = charge, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{shift1Id}/approve", 5, 200,
            shift1Req with { ActorAppointment = wnm, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{shift1Id}/activate", 3, 200,
            shift1Req with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });

        // Nurse1 reads ONLY shift-1 record (never prior-shift) and is denied WardB-201; handoff note works only for assigned shift.
        var csi1 = await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 7, 200);
        var recs1 = csi1.GetProperty("records");
        if (recs1.GetArrayLength() != 1 || recs1[0].GetProperty("data").GetString() != "shift-1")
            throw new Exception("Nurse shift 1 must see ONLY shift-1 CSI records.");
        await Send(HttpMethod.Get, "api/csi/rooms/WardB-201", 7, 403);
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 403);
        await Send(HttpMethod.Post, "api/handoff/rooms/WardA-101", 7, 201, new { text = "Patient resting" });
        await Send(HttpMethod.Get, "api/handoff/rooms/WardA-101", 8, 404);

        // 3. WardNurseManager delegates ApproveNursing to ChargeNurse for [T0+1h, T0+3h).
        clock.Now = t0.AddHours(1);
        var delCharge = await Issue(5, wnm, 6, "ChargeNurse", "ApproveNursing", kind: "Delegation", end: t0.AddHours(3));
        await Send(HttpMethod.Post, $"{grants}/{delCharge}/approve", 4, 200, appointment: don);
        await Send(HttpMethod.Post, $"{grants}/{delCharge}/activate", 3, 200, appointment: officer);

        // ChargeNurse cannot approve non-routine or out-of-window shift, but CAN approve routine cover inside [T0+2h, T0+3h)!
        var nonRoutineId = Guid.NewGuid();
        var nonRoutineTerms = new NursingShiftTerms("WardA-101", 8, users.Users[8].StaffId, "ReadCsi", t0.AddHours(2), t0.AddHours(3), RoutineCover: false);
        var nrReq = new NursingShiftRequest(nonRoutineTerms, 0, don, nurse2, "Non-routine");
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{nonRoutineId}/sponsor", 4, 200, nrReq);
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{nonRoutineId}/approve", 6, 403,
            nrReq with { ActorAppointment = delCharge, ExpectedRevision = 1, CareNeed = null });

        var outWindowId = Guid.NewGuid();
        var outWindowTerms = new NursingShiftTerms("WardA-101", 8, users.Users[8].StaffId, "ReadCsi", t0.AddHours(2), t0.AddHours(4), RoutineCover: true);
        var owReq = new NursingShiftRequest(outWindowTerms, 0, don, nurse2, "Too long");
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{outWindowId}/sponsor", 4, 200, owReq);
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/shift-assignments/{outWindowId}/approve", 6, 403,
            owReq with { ActorAppointment = delCharge, ExpectedRevision = 1, CareNeed = null });

        // Handover from nurse1 to nurse2 at T0+2h, approved by delegated ChargeNurse!
        var handoverId = Guid.NewGuid();
        var shift2Terms = new NursingShiftTerms("WardA-101", 8, users.Users[8].StaffId, "ReadCsi", t0.AddHours(2), t0.AddHours(3), RoutineCover: true);
        var hReq = new NursingHandoverRequest(shift1Id, shift2Terms, t0.AddHours(2), null, false, 0, don, nurse2, "Routine afternoon cover");
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/handovers/{handoverId}/sponsor", 4, 200, hReq);
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/handovers/{handoverId}/approve", 6, 200,
            hReq with { ActorAppointment = delCharge, ExpectedRevision = 1, CareNeed = null });
        await Send(HttpMethod.Post, $"api/clinical/rooms/WardA-101/handovers/{handoverId}/activate", 3, 200,
            hReq with { ActorAppointment = officer, ExpectedRevision = 2, CareNeed = null });

        // At cutover T0+2h: nurse1 loses CSI and handoff; nurse2 sees ONLY shift-2 (no shift-1 or prior-shift leak!).
        clock.Now = t0.AddHours(2);
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 7, 403);
        await Send(HttpMethod.Get, "api/handoff/rooms/WardA-101", 7, 404);
        var csi2 = await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 200);
        var recs2 = csi2.GetProperty("records");
        if (recs2.GetArrayLength() != 1 || recs2[0].GetProperty("data").GetString() != "shift-2")
            throw new Exception("Nurse shift 2 must see ONLY shift-2 CSI records.");
        await Send(HttpMethod.Get, "api/handoff/rooms/WardA-101", 8, 200);

        // After shift 2 expires at T0+3h: nurse2 loses access.
        clock.Now = t0.AddHours(3);
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 8, 403);
        Console.WriteLine($"Nursing shift CSI & handover checks: {count} HTTP checks passed.");
    }
}
