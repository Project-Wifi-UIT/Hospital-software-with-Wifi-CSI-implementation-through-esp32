// Kiem thu Ticket 11 & 12 (--maintenance-devices): cua so bao tri Host/Database tach biet (ItManager, ServerAdministrator,
// DatabaseAdministrator, PrivacyOfficer) va vong doi ESP32 (DeviceTechnician, xoay khoa, doi phong xac nhan doc lap, retire).
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HospitalApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class MaintenanceDeviceChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-maint-devices-");
        try
        {
            await RunMaintenanceChecks(directory.FullName);
            await RunDeviceLifecycleChecks(directory.FullName);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunMaintenanceChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:ItManager, 3:ServerAdmin, 4:DatabaseAdmin, 5:PrivacyOfficer
        for (int i = 1; i <= 5; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(6);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-maint"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "maint.json"),
            "--ScopedAuthority:Enabled=true"
        };
        var prefixOwner = $"--ScopedAuthority:Roots:{owner:N}:";
        settings.AddRange([prefixOwner + "AccountId=1", prefixOwner + "StaffId=BV-D001", prefixOwner + "Role=Owner",
            prefixOwner + "Scope=*", prefixOwner + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefixOwner + "ValidUntil=" + dayEnd.ToString("O")]);
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=*"]);
        }

        await using var app = ApiHost.Build([.. settings], users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
            });
        var workflow = (FileWorkflowStore)app.Services.GetRequiredService<IWorkflowStore>();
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
        Task<Guid> Issue(int target, string role, string caps) =>
            Send(HttpMethod.Post, grants, 1, 201, new
            {
                targetStaffId = users.Users[target].StaffId, role, capabilities = caps, delegable = "None",
                scope = "*", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, owner).ContinueWith(t => t.Result.GetProperty("id").GetGuid());

        var itMgr = await Issue(2, "ItManager", "AuthorizeMaintenance");
        var srvAdmin = await Issue(3, "ServerAdministrator", "MaintainHost");
        var dbAdmin = await Issue(4, "DatabaseAdministrator", "MaintainDatabase");
        var privacy = await Issue(5, "PrivacyOfficer", "AuthorizeInvestigation, ReviewEmergency");

        // 1. IT Manager cannot assign self; Host vs Database credentials strictly separated.
        await Send(HttpMethod.Post, "api/admin/maintenance/windows", 2, 403, new
        {
            targetType = "Host", assigneeStaffId = "BV-D002", namedCredentialId = "maint-host-self",
            scope = "*", purpose = "Self check", dataMode = "MetadataOnly",
            validFrom = clock.Now, validUntil = clock.Now.AddHours(2)
        }, itMgr);

        var winStart = clock.Now.AddMinutes(10);
        var winEnd = clock.Now.AddHours(2);
        var hostWin = (await Send(HttpMethod.Post, "api/admin/maintenance/windows", 2, 201, new
        {
            targetType = "Host", assigneeStaffId = "BV-D003", namedCredentialId = "maint-host-03",
            scope = "*", purpose = "Restart host daemon", dataMode = "SyntheticOrMasked",
            validFrom = winStart, validUntil = winEnd
        }, itMgr)).GetProperty("id").GetGuid();
        var dbWin = (await Send(HttpMethod.Post, "api/admin/maintenance/windows", 2, 201, new
        {
            targetType = "Database", assigneeStaffId = "BV-D004", namedCredentialId = "maint-db-04",
            scope = "*", purpose = "Check SQL index stats", dataMode = "MetadataOnly",
            validFrom = winStart, validUntil = winEnd
        }, itMgr)).GetProperty("id").GetGuid();

        // Before start -> 403.
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{hostWin}/execute", 3, 403,
            new { namedCredentialId = "maint-host-03", operation = "systemctl status" }, srvAdmin);

        clock.Now = winStart.AddMinutes(1);
        // Cross-role execution blocked; wrong credential blocked; matching actor+credential succeeds.
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{hostWin}/execute", 4, 403,
            new { namedCredentialId = "maint-host-03", operation = "db tries host" }, dbAdmin);
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{dbWin}/execute", 3, 403,
            new { namedCredentialId = "maint-db-04", operation = "host tries db" }, srvAdmin);
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{hostWin}/execute", 3, 403,
            new { namedCredentialId = "wrong-cred", operation = "status" }, srvAdmin);
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{hostWin}/execute", 3, 200,
            new { namedCredentialId = "maint-host-03", operation = "systemctl status" }, srvAdmin);
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{dbWin}/execute", 4, 200,
            new { namedCredentialId = "maint-db-04", operation = "index-diagnostics" }, dbAdmin);

        // Default diagnostics exposes zero PII.
        var diag = await Send(HttpMethod.Get, "api/admin/maintenance/diagnostics", 3, 200, appointment: srvAdmin);
        if (diag.GetProperty("piiExposed").GetBoolean())
            throw new Exception("Default maintenance diagnostics must not expose PII.");

        // Identifiable data requires separate independent PrivacyOfficer approval + fail-closed audit.
        await Send(HttpMethod.Get, $"api/admin/maintenance/windows/{dbWin}/identifiable-data", 4, 403, appointment: dbAdmin);
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{dbWin}/data-exposure-approval", 2, 403,
            new { dataScope = "UsersTableSubset", purpose = "IT cannot approve data exposure", validUntil = clock.Now.AddMinutes(20) }, itMgr);
        var expEnd = clock.Now.AddMinutes(20);
        await Send(HttpMethod.Post, $"api/admin/maintenance/windows/{dbWin}/data-exposure-approval", 5, 200,
            new { dataScope = "UsersTableSubset", purpose = "Reproduce constraint issue", validUntil = expEnd }, privacy);

        workflow.FailAuthorityAudit = true;
        await Send(HttpMethod.Get, $"api/admin/maintenance/windows/{dbWin}/identifiable-data", 4, 503, appointment: dbAdmin);
        workflow.FailAuthorityAudit = false;

        await Send(HttpMethod.Get, $"api/admin/maintenance/windows/{dbWin}/identifiable-data", 4, 200, appointment: dbAdmin);
        clock.Now = expEnd;
        await Send(HttpMethod.Get, $"api/admin/maintenance/windows/{dbWin}/identifiable-data", 4, 403, appointment: dbAdmin);

        Console.WriteLine($"Approved maintenance & exposure checks: {count} HTTP checks passed.");
    }

    private static async Task RunDeviceLifecycleChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:TechWardA, 3:WardNurseManagerB, 4:WardNurseManagerA, 5:TechWardB
        for (int i = 1; i <= 5; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        users.Users[3] = users.Users[3] with { StaffId = "BV-N003", ApprovedRole = "Nurse" };
        users.Users[4] = users.Users[4] with { StaffId = "BV-N004", ApprovedRole = "Nurse" };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        var owner = Guid.NewGuid();
        var donA = Guid.NewGuid();
        var donB = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(6);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-dev"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "dev.json"),
            "--ScopedAuthority:Enabled=true",
            "--ScopedAuthority:Rooms:WardA-101=WardA",
            "--ScopedAuthority:Rooms:WardA-102=WardA",
            "--ScopedAuthority:Rooms:WardB-201=WardB"
        };
        foreach (var (id, account, role, scope) in new[]
        {
            (owner, 1, "Owner", "*"), (donA, 4, "DirectorOfNursing", "WardA"), (donB, 3, "DirectorOfNursing", "WardB")
        })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + scope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        settings.AddRange([
            "--ScopedAuthority:People:BV-D001:AccountId=1", "--ScopedAuthority:People:BV-D001:Scopes:0=*",
            "--ScopedAuthority:People:BV-D002:AccountId=2", "--ScopedAuthority:People:BV-D002:Scopes:0=WardA",
            "--ScopedAuthority:People:BV-N003:AccountId=3", "--ScopedAuthority:People:BV-N003:Scopes:0=WardB",
            "--ScopedAuthority:People:BV-N004:AccountId=4", "--ScopedAuthority:People:BV-N004:Scopes:0=WardA",
            "--ScopedAuthority:People:BV-D005:AccountId=5", "--ScopedAuthority:People:BV-D005:Scopes:0=WardB"
        ]);

        var repository = new MemoryOperations(users);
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
        async Task SendDevice(string deviceId, string key, string room, long seq, int expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/csi/records");
            request.Headers.Add("X-Device-Id", deviceId);
            request.Headers.Add(DeviceApiKeyValidator.HeaderName, key);
            request.Content = JsonContent.Create(new { schemaVersion = 1, deviceId, sessionId = "s1", sequence = seq, roomNumber = room, capturedAt = clock.Now, data = "1,2,3" });
            using var response = await http.SendAsync(request);
            if ((int)response.StatusCode != expected)
                throw new Exception($"Device {deviceId} room {room} seq {seq}: expected {expected}, got {(int)response.StatusCode}");
            count++;
        }

        var tech = (await Send(HttpMethod.Post, "api/admin/authority/appointments", 1, 201, new
        {
            targetStaffId = "BV-D002", role = "DeviceTechnician", capabilities = "ManageDevices", delegable = "None",
            scope = "WardA", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, owner)).GetProperty("id").GetGuid();

        // Out-of-scope enrollment blocked; in-scope enrolls WardA-101.
        await Send(HttpMethod.Post, "api/admin/devices", 2, 403, new { deviceId = "esp-b", roomNumber = "WardB-201" }, tech);
        var enrolled = await Send(HttpMethod.Post, "api/admin/devices", 2, 201, new { deviceId = "esp-1", roomNumber = "WardA-101" }, tech);
        string key1 = enrolled.GetProperty("key").GetString()!;

        // Valid upload succeeds; wrong room returns 403 and updates diagnostics errorCount.
        await SendDevice("esp-1", key1, "WardA-101", 1, 201);
        await SendDevice("esp-1", key1, "WardA-102", 2, 403);

        // Rotate key: old key immediately 401; new key succeeds.
        string key2 = (await Send(HttpMethod.Post, "api/admin/devices/esp-1/rotate-key", 2, 200, new { }, tech))
            .GetProperty("key").GetString()!;
        await SendDevice("esp-1", key1, "WardA-101", 3, 401);
        await SendDevice("esp-1", key2, "WardA-101", 3, 201);

        // Propose remap to WardB-201 at effectiveAt = now + 30m. Wrong ward approver -> 403; WardB DON confirms -> 200!
        var effectiveAt = clock.Now.AddMinutes(30);
        var remapId = (await Send(HttpMethod.Post, "api/admin/devices/esp-1/remaps", 2, 201,
            new { destinationRoom = "WardB-201", effectiveAt, reason = "Transfer device to Ward B" }, tech))
            .GetProperty("id").GetGuid();
        await Send(HttpMethod.Post, $"api/admin/devices/esp-1/remaps/{remapId}/confirm", 4, 403, appointment: donA);
        await Send(HttpMethod.Post, $"api/admin/devices/esp-1/remaps/{remapId}/confirm", 3, 200, appointment: donB);

        // Before effectiveAt: WardA-101 still active; WardB-201 blocked.
        await SendDevice("esp-1", key2, "WardA-101", 4, 201);
        await SendDevice("esp-1", key2, "WardB-201", 5, 403);

        // At effectiveAt: WardA-101 blocked; WardB-201 active; historical uploads stay WardA-101!
        clock.Now = effectiveAt;
        await SendDevice("esp-1", key2, "WardA-101", 6, 403);
        await SendDevice("esp-1", key2, "WardB-201", 7, 201);
        if (repository.Rows.Count(r => r.RoomNumber == "WardA-101") != 3 ||
            repository.Rows.Count(r => r.RoomNumber == "WardB-201") != 1)
            throw new Exception("Historical CSI room attribution must remain unchanged across remaps.");

        // Diagnostics allows authorized DeviceTechnician / ItManager only; retirement blocks further uploads.
        await Send(HttpMethod.Get, "api/admin/devices/esp-1/diagnostics", 3, 403, appointment: donB);
        await Send(HttpMethod.Post, "api/admin/devices/esp-1/retire", 3, 403, appointment: donB);
        var techB = (await Send(HttpMethod.Post, "api/admin/authority/appointments", 1, 201, new
        {
            targetStaffId = "BV-D005", role = "DeviceTechnician", capabilities = "ManageDevices", delegable = "None",
            scope = "WardB", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, owner)).GetProperty("id").GetGuid();
        var diagBeforeRetire = await Send(HttpMethod.Get, "api/admin/devices/esp-1/diagnostics", 5, 200, appointment: techB);
        if (diagBeforeRetire.GetProperty("activeRoom").GetString() != "WardB-201")
            throw new Exception("Diagnostics must report active room WardB-201 after remap.");
        await Send(HttpMethod.Post, "api/admin/devices/esp-1/retire", 5, 200, appointment: techB);
        await SendDevice("esp-1", key2, "WardB-201", 8, 401);
        var afterRetire = await Send(HttpMethod.Get, "api/admin/devices/esp-1/diagnostics", 5, 200, appointment: techB);
        if (!afterRetire.GetProperty("retired").GetBoolean() || afterRetire.GetProperty("uploadCount").GetInt64() != 4 ||
            afterRetire.GetProperty("errorCount").GetInt64() < 5)
            throw new Exception("Device diagnostics did not record upload, error, and retirement state.");

        Console.WriteLine($"ESP32 lifecycle & remap checks: {count} HTTP checks passed.");
    }
}
