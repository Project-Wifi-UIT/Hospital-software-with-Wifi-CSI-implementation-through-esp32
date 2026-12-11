// Kiem thu Ticket 13 (--transition-drill): giu danh tinh & MFA, hang cho PendingVerification, carry-forward ESP32 1 phong,
// chan Classroom:DirectSqlEnabled, cong phien ban client 426, key-only FHIR CSI va dien tap rollback 2 nguon grant cu.
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class TransitionDrillChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-transition-drill-");
        try
        {
            await RunAccountAndDeviceTransitionChecks(directory.FullName);
            await RunClientClassroomAndKeyOnlyChecks(directory.FullName);
            await RunRollbackDrillChecks(directory.FullName);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunAccountAndDeviceTransitionChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:LegacyAdmin, 3:NurseWithManagedRoom, 4:DoctorMissingPeople, 5:UnknownRole, 6:CleanDoctor, 7:DON WardA
        for (int i = 1; i <= 7; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        users.Users[2] = users.Users[2] with { IsAdmin = true };
        users.Users[3] = users.Users[3] with { StaffId = "BV-N003", ApprovedRole = "Nurse", ManagedRoom = "WardA-101" };
        users.Users[5] = users.Users[5] with { ApprovedRole = "UnknownLegacy" };
        users.Users[7] = users.Users[7] with { StaffId = "BV-N007", ApprovedRole = "Nurse" };

        var credentials = new MemoryAuthenticators(users);
        var originalSecrets = new Dictionary<int, (string Secret, Guid Id, long LastStep, DateTimeOffset? LockedUntil)>();
        foreach (var id in users.Users.Keys)
        {
            var credId = Guid.NewGuid();
            var secret = $"MFA-SECRET-{id}";
            credentials.Records[id] = new(secret, credId, id, null);
            originalSecrets[id] = (secret, credId, id, null);
        }

        string keySingle = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyMulti = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyUnknown = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var owner = Guid.NewGuid();
        var donA = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(6);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-trans"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "trans.json"),
            "--ScopedAuthority:Enabled=true",
            "--ScopedAuthority:Rooms:WardA-101=WardA",
            "--ScopedAuthority:Rooms:WardA-102=WardA",
            "--CsiDevices:0:Id=esp-single", "--CsiDevices:0:Key=" + keySingle, "--CsiDevices:0:Rooms=WardA-101",
            "--CsiDevices:1:Id=esp-multi", "--CsiDevices:1:Key=" + keyMulti, "--CsiDevices:1:Rooms=WardA-101,WardA-102",
            "--CsiDevices:2:Id=esp-unknown", "--CsiDevices:2:Key=" + keyUnknown, "--CsiDevices:2:Rooms=UnmappedRoom"
        };
        foreach (var (id, account, role, scope) in new[] { (owner, 1, "Owner", "*"), (donA, 7, "DirectorOfNursing", "WardA") })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=" + scope,
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        // User 4 (BV-D004) intentionally omitted from ScopedAuthority:People!
        foreach (var id in new[] { 1, 2, 3, 5, 6, 7 })
        {
            string prefix = $"--ScopedAuthority:People:{users.Users[id].StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + (id == 1 ? "Scopes:0=*" : "Scopes:0=WardA")]);
        }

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
        async Task SendCsi(string deviceId, string key, string room, long seq, int expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/csi/records");
            request.Headers.Add("X-Device-Id", deviceId);
            request.Headers.Add(DeviceApiKeyValidator.HeaderName, key);
            request.Content = JsonContent.Create(new { schemaVersion = 1, deviceId, sessionId = "tr1", sequence = seq, roomNumber = room, capturedAt = clock.Now, data = "1,2,3" });
            using var response = await http.SendAsync(request);
            if ((int)response.StatusCode != expected)
                throw new Exception($"CSI {deviceId} room {room}: expected {expected}, got {(int)response.StatusCode}");
            count++;
        }

        // Pre-issue WardNurseManager appointment for BV-N003; works for emergency read BEFORE assessment queues BV-N003.
        var nurseAppt = (await Send(HttpMethod.Post, "api/admin/authority/appointments", 7, 201, new
        {
            targetStaffId = "BV-N003", role = "WardNurseManager", capabilities = "EmergencyRead", delegable = "None",
            scope = "WardA", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, donA)).GetProperty("id").GetGuid();
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 3, 201, new
        {
            appointmentId = nurseAppt, targetType = "Room", targetId = "WardA-101", reason = "Pre-transition check", durationMinutes = 20
        });
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 3, 200);

        // Assess transition inventory: flags LegacyIsAdmin (2), LegacyManagedRoom (3), UnverifiedDirectoryScope (4), AmbiguousRole (5),
        // retains MFA credentials, keeps CleanDoctor (6) verified, allows esp-single, blocks esp-multi & esp-unknown.
        var assessed = await Send(HttpMethod.Post, "api/admin/transition/assess", 1, 200,
            new { staffIds = new[] { "BV-D002", "BV-N003", "BV-D004", "BV-D005", "BV-D006" } }, owner);
        if (assessed.GetProperty("pendingAccountCount").GetInt32() != 4 ||
            assessed.GetProperty("pendingDeviceCount").GetInt32() != 2)
            throw new Exception("Transition assessment did not queue expected ambiguous accounts and devices.");

        foreach (var (id, orig) in originalSecrets)
        {
            var cur = credentials.Records[id];
            if (cur.ProtectedSecret != orig.Secret || cur.Id != orig.Id || cur.LastStep != orig.LastStep || cur.LockedUntil != orig.LockedUntil)
                throw new Exception($"MFA identity record modified for account {id} during transition assessment.");
        }

        // Pending user still reaches /api/me cleanly with PendingVerification, while clinical & emergency CSI are blocked!
        var mePending = await Send(HttpMethod.Get, "api/me", 3, 200);
        if (mePending.GetProperty("transitionStatus").GetString() != "PendingVerification")
            throw new Exception("/api/me must report PendingVerification for queued user BV-N003.");
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 3, 403);
        await Send(HttpMethod.Post, "api/clinical/emergency-access", 3, 403, new
        {
            appointmentId = nurseAppt, targetType = "Room", targetId = "WardA-101", reason = "Blocked while queued", durationMinutes = 10
        });

        // Clean user 6 shows Verified; Owner cannot self-verify or verify user without ScopedAuthority:People entry (409).
        var meClean = await Send(HttpMethod.Get, "api/me", 6, 200);
        if (meClean.GetProperty("transitionStatus").GetString() != "Verified")
            throw new Exception("/api/me must report Verified for clean user BV-D006.");
        await Send(HttpMethod.Post, "api/admin/transition/accounts/BV-D001/queue", 1, 403, new { reason = "self" }, owner);
        await Send(HttpMethod.Post, "api/admin/transition/accounts/BV-D004/verify", 1, 409, appointment: owner);

        // Verify BV-N003 after operator resolution -> /api/me becomes Verified and previously held emergency read works again!
        await Send(HttpMethod.Post, "api/admin/transition/accounts/BV-N003/verify", 1, 200, appointment: owner);
        var meVerified = await Send(HttpMethod.Get, "api/me", 3, 200);
        if (meVerified.GetProperty("transitionStatus").GetString() != "Verified")
            throw new Exception("/api/me must report Verified after operator verification.");
        await Send(HttpMethod.Get, "api/csi/rooms/WardA-101", 3, 200);

        // Device carry-forward: multi-room & unknown-room rejected 409; single-room succeeds & preserves key!
        await Send(HttpMethod.Post, "api/admin/transition/devices/esp-multi/carry-forward", 1, 409, appointment: owner);
        await Send(HttpMethod.Post, "api/admin/transition/devices/esp-unknown/carry-forward", 1, 409, appointment: owner);
        var carried = await Send(HttpMethod.Post, "api/admin/transition/devices/esp-single/carry-forward", 1, 201, appointment: owner);
        if (carried.GetProperty("room").GetString() != "WardA-101" || !carried.GetProperty("carriedForward").GetBoolean())
            throw new Exception("Single-room ESP32 carry-forward failed.");

        await SendCsi("esp-single", keySingle, "WardA-101", 1, 201);
        await SendCsi("esp-single", keySingle, "WardA-102", 2, 403);
        await SendCsi("esp-multi", keyMulti, "WardA-101", 1, 401);

        var inv = await Send(HttpMethod.Get, "api/admin/transition/inventory", 1, 200, appointment: owner);
        if (!inv.GetProperty("classroomDirectSqlSeparated").GetBoolean())
            throw new Exception("Transition inventory must report classroom direct SQL separation.");

        Console.WriteLine($"Account, MFA & ESP32 transition checks: {count} HTTP checks passed.");
    }

    private static async Task RunClientClassroomAndKeyOnlyChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:ClinicalLeader, 3:Doctor(Imaging), 4:Officer, 5:ClinicalApprover, 6:SponsorDoc, 7:DeviceTech(WardA)
        for (int i = 1; i <= 7; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        string jwtKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyOk = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyUnverified = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        // 1. Classroom direct SQL mode MUST fail fast at startup when ScopedAuthority is enabled.
        bool classroomRejected = false;
        try
        {
            await using var forbiddenHost = ApiHost.Build([
                "--HOSPITAL_JWT_KEY=" + jwtKey, "--Logging:LogLevel:Default=None",
                "--ScopedAuthority:Enabled=true", "--Classroom:DirectSqlEnabled=true"
            ], users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)));
        }
        catch (InvalidOperationException)
        {
            classroomRejected = true;
        }
        if (!classroomRejected) throw new Exception("Classroom direct SQL mode must fail startup when ScopedAuthority is enabled.");

        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var patient = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(6);
        string workflowPath = Path.Combine(directory, "client-device.json");
        string clinicalPath = Path.Combine(directory, "clinical-client");
        string[] BuildArgs(bool allowKeyOnly)
        {
            var list = new List<string>
            {
                "--HOSPITAL_JWT_KEY=" + jwtKey,
                "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
                "--Logging:EventLog:LogLevel:Default=None",
                "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
                "--Clinical:LocalStore=" + clinicalPath,
                "--Workflow:LocalPath=" + workflowPath,
                "--ScopedAuthority:Enabled=true",
                "--ScopedAuthority:MinimumClientVersion=0.9.0",
                "--ScopedAuthority:AllowLegacyKeyOnlyObservation=" + (allowKeyOnly ? "true" : "false"),
                "--ScopedAuthority:Rooms:WardA-101=WardA",
                "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + patient.ToString("N"),
                "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true",
                "--CsiDevices:0:Id=esp-ok", "--CsiDevices:0:Key=" + keyOk, "--CsiDevices:0:Rooms=WardA-101",
                "--CsiDevices:1:Id=esp-unverified", "--CsiDevices:1:Key=" + keyUnverified, "--CsiDevices:1:Rooms=UnmappedRoom"
            };
            foreach (var (id, account, role, scope) in new[] { (owner, 1, "Owner", "*"), (leader, 2, "ClinicalLeader", "Imaging") })
            {
                var p = $"--ScopedAuthority:Roots:{id:N}:";
                list.AddRange([p + "AccountId=" + account, p + "StaffId=" + users.Users[account].StaffId,
                    p + "Role=" + role, p + "Scope=" + scope,
                    p + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), p + "ValidUntil=" + dayEnd.ToString("O")]);
            }
            foreach (var (id, user) in users.Users)
            {
                var p = $"--ScopedAuthority:People:{user.StaffId}:";
                list.AddRange([p + "AccountId=" + id, p + "Scopes:0=Imaging", p + "Scopes:1=WardA"]);
                if (id == 1) list.Add(p + "Scopes:2=*");
            }
            return [.. list];
        }

        int count = 1; // already verified Classroom direct SQL guard
        async Task<JsonElement> SendHost(HttpClient http, Dictionary<int, string> tokens, HttpMethod method, string path,
            int id, int expected, object? body = null, Guid? appointment = null, string? clientVersion = null)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new("Bearer", tokens[id]);
            req.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (appointment is { } sel) req.Headers.Add("X-Authority-Appointment", sel.ToString());
            if (clientVersion is not null) req.Headers.Add("X-Hospital-Client-Version", clientVersion);
            if (body is not null) req.Content = JsonContent.Create(body);
            using var res = await http.SendAsync(req);
            if ((int)res.StatusCode != expected)
                throw new Exception($"{method} {path} as {id} (client {clientVersion ?? "none"}): expected {expected}, got {(int)res.StatusCode}");
            count++;
            return res.IsSuccessStatusCode && res.Content.Headers.ContentType?.MediaType == "application/json"
                ? await res.Content.ReadFromJsonAsync<JsonElement>() : default;
        }
        async Task SendFhirCsi(HttpClient http, string? deviceId, string key, int expected)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "api/FhirObservation/receive-csi");
            if (!string.IsNullOrEmpty(deviceId)) req.Headers.Add("X-Device-Id", deviceId);
            req.Headers.Add(DeviceApiKeyValidator.HeaderName, key);
            req.Content = JsonContent.Create(new { patientId = "P1", csiAmplitudeString = "10,20,30" });
            using var res = await http.SendAsync(req);
            if ((int)res.StatusCode != expected)
                throw new Exception($"FHIR receive-csi ({deviceId ?? "<key-only>"}): expected {expected}, got {(int)res.StatusCode}");
            count++;
        }

        Guid techAppt;
        await using (var hostA = ApiHost.Build(BuildArgs(allowKeyOnly: false), users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
            }))
        {
            hostA.Urls.Add("http://127.0.0.1:0");
            await hostA.StartAsync();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = new Uri(hostA.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var tokens = users.Users.Keys.ToDictionary(id => id, id => hostA.Services.GetRequiredService<SessionStore>().Create(
                users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token);

            // Old WinForms client (0.8.2 < 0.9.0): /api/me & viewer listing still work (200); legacy admin routes return 426 Upgrade Required!
            await SendHost(http, tokens, HttpMethod.Get, "api/me", 3, 200, clientVersion: "0.8.2");
            await SendHost(http, tokens, HttpMethod.Get, "api/imaging/patients", 3, 200, clientVersion: "0.8.2");
            await SendHost(http, tokens, HttpMethod.Get, "api/admin/pending", 1, 426, clientVersion: "0.8.2");
            await SendHost(http, tokens, HttpMethod.Post, "api/admin/users/3/decision", 1, 426, new { decision = "approve", approvedRole = "Doctor" }, clientVersion: "0.8.2");
            await SendHost(http, tokens, HttpMethod.Put, "api/admin/users/BV-D003/room", 1, 426, new { roomNumber = "WardA-101" }, clientVersion: "0.8.2");
            await SendHost(http, tokens, HttpMethod.Put, "api/admin/clinical/patients/P1/grants/BV-D003", 1, 426, new { expectedRevision = 0, grant = new { readImaging = true } }, clientVersion: "0.8.2");
            await SendHost(http, tokens, HttpMethod.Get, "api/admin/pending", 1, 403, clientVersion: "0.9.0");

            // Carry forward verified WardA device and appoint DeviceTechnician for WardA.
            await SendHost(http, tokens, HttpMethod.Post, "api/admin/transition/devices/esp-ok/carry-forward", 1, 201, appointment: owner);
            techAppt = (await SendHost(http, tokens, HttpMethod.Post, "api/admin/authority/appointments", 1, 201, new
            {
                targetStaffId = "BV-D007", role = "DeviceTechnician", capabilities = "ManageDevices", delegable = "None",
                scope = "WardA", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
            }, owner)).GetProperty("id").GetGuid();

            // Key-only FHIR Observation route: blocked (403) when AllowLegacyKeyOnlyObservation=false; X-Device-Id works ONLY for carried-forward device.
            await SendFhirCsi(http, "esp-ok", keyOk, 200);
            await SendFhirCsi(http, null, keyOk, 403);
            await SendFhirCsi(http, "esp-unverified", keyUnverified, 401);
        }

        // Restart with AllowLegacyKeyOnlyObservation=true on SAME workflow file.
        await using (var hostB = ApiHost.Build(BuildArgs(allowKeyOnly: true), users, clock, credentials,
            new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
            }))
        {
            hostB.Urls.Add("http://127.0.0.1:0");
            await hostB.StartAsync();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = new Uri(hostB.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var tokens = users.Users.Keys.ToDictionary(id => id, id => hostB.Services.GetRequiredService<SessionStore>().Create(
                users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token);

            // Opted-in key-only mode accepts carried-forward verified key, STILL rejects unverified static key, and blocks immediately on retire!
            await SendFhirCsi(http, null, keyOk, 200);
            await SendFhirCsi(http, null, keyUnverified, 401);
            await SendHost(http, tokens, HttpMethod.Post, "api/admin/devices/esp-ok/retire", 7, 200, appointment: techAppt);
            await SendFhirCsi(http, null, keyOk, 401);
        }

        Console.WriteLine($"Client compatibility, classroom guard & key-only CSI checks: {count} checks passed.");
    }

    private static async Task RunRollbackDrillChecks(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        // 1:Owner, 2:ClinicalLeader, 3:ClinicalApprover, 4:Officer, 5:SponsorDoc, 6:DocWithStaticConfigGrant, 7:DocWithPersistedGrant, 8:Admin
        for (int i = 1; i <= 8; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);

        string jwtKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var owner = Guid.NewGuid();
        var leader = Guid.NewGuid();
        var patient = Guid.NewGuid();
        const string studyUid = "1.2.826.0.1.3680043.10.911.77";
        var recordId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"hospital-imaging-study-v1:{patient:N}:{studyUid}")).AsSpan(0, 16));
        var dayEnd = clock.Now.AddHours(6);
        string workflowPath = Path.Combine(directory, "rollback.json");
        string clinicalPath = Path.Combine(directory, "clinical-rollback");
        var protector = new MfaSecretProtector(RandomNumberGenerator.GetBytes(32));

        string[] BuildSettings(bool scopedEnabled, bool phase2Enabled, bool includeStaticGrant)
        {
            var list = new List<string>
            {
                "--HOSPITAL_JWT_KEY=" + jwtKey,
                "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
                "--Logging:EventLog:LogLevel:Default=None",
                "--Clinical:Enabled=true",
                "--Clinical:Phase2:Enabled=" + (phase2Enabled ? "true" : "false"),
                "--ScopedAuthority:Enabled=" + (scopedEnabled ? "true" : "false"),
                "--Clinical:LocalStore=" + clinicalPath,
                "--Workflow:LocalPath=" + workflowPath,
                "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:Scope=" + patient.ToString("N"),
                "--Clinical:Patients:0:OrganizationScope=Imaging", "--Clinical:Patients:0:TreatmentConsent=true"
            };
            if (includeStaticGrant)
            {
                list.AddRange([
                    "--Clinical:Patients:0:Grants:0:StaffId=BV-D006",
                    "--Clinical:Patients:0:Grants:0:ExpiresAt=" + dayEnd.ToString("O"),
                    "--Clinical:Patients:0:Grants:0:ReadImaging=true"
                ]);
            }
            foreach (var (id, account, role, scope) in new[] { (owner, 1, "Owner", "*"), (leader, 2, "ClinicalLeader", "Imaging") })
            {
                var p = $"--ScopedAuthority:Roots:{id:N}:";
                list.AddRange([p + "AccountId=" + account, p + "StaffId=" + users.Users[account].StaffId,
                    p + "Role=" + role, p + "Scope=" + scope,
                    p + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), p + "ValidUntil=" + dayEnd.ToString("O")]);
            }
            foreach (var (id, user) in users.Users)
            {
                var p = $"--ScopedAuthority:People:{user.StaffId}:";
                list.AddRange([p + "AccountId=" + id, p + "Scopes:0=Imaging"]);
                if (id == 1) list.Add(p + "Scopes:1=*");
            }
            return [.. list];
        }

        int count = 0;
        async Task<JsonElement> Send(HttpClient http, Dictionary<int, string> tokens, HttpMethod method, string path,
            int id, int expected, object? body = null, Guid? appointment = null)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new("Bearer", tokens[id]);
            req.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (appointment is { } sel) req.Headers.Add("X-Authority-Appointment", sel.ToString());
            if (body is not null) req.Content = JsonContent.Create(body);
            using var res = await http.SendAsync(req);
            if ((int)res.StatusCode != expected)
                throw new Exception($"{method} {path} as {id}: expected {expected}, got {(int)res.StatusCode}");
            count++;
            return res.IsSuccessStatusCode && res.Content.Headers.ContentType?.MediaType == "application/json"
                ? await res.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        Dictionary<int, string> MakeTokens(WebApplication host) =>
            users.Users.Keys.ToDictionary(id => id, id => host.Services.GetRequiredService<SessionStore>().Create(
                users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token);

        // Host 1 (Scoped): Seed imaging record + persisted grant (BV-D007) alongside static config grant (BV-D006);
        // activate & revoke scoped assignments; verify /rollback-audit catches BOTH legacy sources.
        await using (var host1 = ApiHost.Build(BuildSettings(true, true, includeStaticGrant: true), users, clock, credentials, protector,
            s => { s.AddSingleton<IStartupFilter, PrivateSocketTestFilter>(); s.AddSingleton<IOperationsRepository>(new MemoryOperations(users)); }))
        {
            var wf = host1.Services.GetRequiredService<IWorkflowStore>();
            await wf.ChangeAsync<ClinicalPatientState, bool>(ClinicalAccess.StateKey(patient), state =>
            {
                state ??= ClinicalPatientState.Empty();
                state.Records[recordId] = "imaging";
                state.Grants["BV-D007"] = new ClinicalGrant(dayEnd, ReadImaging: true);
                return (state, true);
            }, default);
            await host1.Services.GetRequiredService<IClinicalStore>().SaveAsync(
                new(new(recordId, patient, "ImagingStudy", [], [], [], []), studyUid),
                JsonNode.Parse(JsonSerializer.Serialize(new
                {
                    resourceType = "ImagingStudy", id = recordId.ToString("N"), status = "available",
                    subject = new { reference = "Patient/P1" },
                    identifier = new[] { new { system = "urn:dicom:uid", value = $"urn:oid:{studyUid}" } },
                    series = new[] { new { uid = studyUid + ".2", instance = new[] { new { uid = studyUid + ".3" } } } }
                }))!.AsObject(), default);

            host1.Urls.Add("http://127.0.0.1:0");
            await host1.StartAsync();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = new Uri(host1.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var tokens = MakeTokens(host1);

            await Send(http, tokens, HttpMethod.Get, "api/imaging/patients/P1/studies", 6, 404);
            await Send(http, tokens, HttpMethod.Get, "api/imaging/patients/P1/studies", 7, 404);

            Guid admin = (await Send(http, tokens, HttpMethod.Post, "api/admin/authority/appointments", 1, 201, new
            { targetStaffId = "BV-D008", role = "Administrator", capabilities = "AppointOfficer", delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment" }, owner)).GetProperty("id").GetGuid();
            Guid officer = (await Send(http, tokens, HttpMethod.Post, "api/admin/authority/appointments", 8, 201, new
            { targetStaffId = "BV-D004", role = "Officer", capabilities = "Activate", delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment" }, admin)).GetProperty("id").GetGuid();
            Guid approver = (await Send(http, tokens, HttpMethod.Post, "api/admin/authority/appointments", 2, 201, new
            { targetStaffId = "BV-D003", role = "ClinicalApprover", capabilities = "ApproveImaging, ApprovePersonnel", delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment" }, leader)).GetProperty("id").GetGuid();

            async Task<Guid> ActivateClinicalDoc(int docId, string caps)
            {
                var g = (await Send(http, tokens, HttpMethod.Post, "api/admin/authority/appointments", 2, 201, new
                { targetStaffId = $"BV-D{docId:000}", role = "AttendingDoctor", capabilities = caps, delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment" }, leader)).GetProperty("id").GetGuid();
                await Send(http, tokens, HttpMethod.Post, $"api/admin/authority/appointments/{g}/approve", 3, 200, appointment: approver);
                await Send(http, tokens, HttpMethod.Post, $"api/admin/authority/appointments/{g}/activate", 4, 200, appointment: officer);
                return g;
            }
            Guid sponsorDoc = await ActivateClinicalDoc(5, "Sponsor");
            Guid doc6 = await ActivateClinicalDoc(6, "None");
            Guid doc7 = await ActivateClinicalDoc(7, "None");

            foreach (var (docId, docAppt) in new[] { (6, doc6), (7, doc7) })
            {
                Guid aId = Guid.NewGuid();
                var terms = new ImagingAssignmentTerms(patient, docId, $"BV-D{docId:000}", "ReadImaging", clock.Now, dayEnd.AddMinutes(-5));
                await Send(http, tokens, HttpMethod.Post, $"api/clinical/patients/P1/imaging-assignments/{aId}/sponsor", 5, 200,
                    new AssignmentRequest(terms, 0, sponsorDoc, docAppt, "Drill"));
                await Send(http, tokens, HttpMethod.Post, $"api/clinical/patients/P1/imaging-assignments/{aId}/approve", 3, 200,
                    new AssignmentRequest(terms, 1, approver, docAppt, null));
                await Send(http, tokens, HttpMethod.Post, $"api/clinical/patients/P1/imaging-assignments/{aId}/activate", 4, 200,
                    new AssignmentRequest(terms, 2, officer, docAppt, null));
                await Send(http, tokens, HttpMethod.Get, "api/imaging/patients/P1/studies", docId, 200);
                await Send(http, tokens, HttpMethod.Post, $"api/admin/authority/appointments/{docAppt}/revoke", 2, 200, appointment: leader);
                await Send(http, tokens, HttpMethod.Get, "api/imaging/patients/P1/studies", docId, 404);
            }

            var audit1 = await Send(http, tokens, HttpMethod.Get, "api/admin/transition/rollback-audit", 1, 200, appointment: owner);
            if (audit1.GetProperty("safeToRollback").GetBoolean() ||
                audit1.GetProperty("persistedRisks").GetInt32() != 1 ||
                audit1.GetProperty("configRisks").GetInt32() != 1)
                throw new Exception("Rollback audit did not detect both persisted and static config resurrection risks.");
        }

        // Host 2 (Naive rollback: flags OFF with BOTH legacy grants still present): BOTH revoked doctors resurrect!
        await using (var host2 = ApiHost.Build(BuildSettings(false, false, includeStaticGrant: true), users, clock, credentials, protector,
            s => { s.AddSingleton<IStartupFilter, PrivateSocketTestFilter>(); s.AddSingleton<IOperationsRepository>(new MemoryOperations(users)); }))
        {
            host2.Urls.Add("http://127.0.0.1:0");
            await host2.StartAsync();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = new Uri(host2.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var tokens = MakeTokens(host2);
            await Send(http, tokens, HttpMethod.Get, "api/imaging/patients/P1/studies", 6, 200);
            await Send(http, tokens, HttpMethod.Get, "api/imaging/patients/P1/studies", 7, 200);
        }

        // Host 3 (Scoped): Remediate persisted grant while reporting remaining static config risk.
        await using (var host3 = ApiHost.Build(BuildSettings(true, true, includeStaticGrant: true), users, clock, credentials, protector,
            s => { s.AddSingleton<IStartupFilter, PrivateSocketTestFilter>(); s.AddSingleton<IOperationsRepository>(new MemoryOperations(users)); }))
        {
            host3.Urls.Add("http://127.0.0.1:0");
            await host3.StartAsync();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = new Uri(host3.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var tokens = MakeTokens(host3);

            var rem = await Send(http, tokens, HttpMethod.Post, "api/admin/transition/rollback-remediate", 1, 200, appointment: owner);
            if (rem.GetProperty("remediatedPersistedCount").GetInt32() != 1 ||
                rem.GetProperty("remainingConfigRisks").GetInt32() != 1 ||
                rem.GetProperty("safeToRollback").GetBoolean())
                throw new Exception("Rollback remediate did not clear persisted grant while flagging config grant.");
        }

        // Host 4 (Clean rollback: flags OFF with static config grant removed too): BOTH doctors stay denied (404)!
        await using (var host4 = ApiHost.Build(BuildSettings(false, false, includeStaticGrant: false), users, clock, credentials, protector,
            s => { s.AddSingleton<IStartupFilter, PrivateSocketTestFilter>(); s.AddSingleton<IOperationsRepository>(new MemoryOperations(users)); }))
        {
            host4.Urls.Add("http://127.0.0.1:0");
            await host4.StartAsync();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = new Uri(host4.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var tokens = MakeTokens(host4);

            foreach (int docId in new[] { 6, 7 })
            {
                var list = await Send(http, tokens, HttpMethod.Get, "api/imaging/patients", docId, 200);
                if (list.GetProperty("patients").GetArrayLength() != 0)
                    throw new Exception($"Revoked doctor {docId} resurrected in patient list after clean rollback.");
                await Send(http, tokens, HttpMethod.Get, "api/imaging/patients/P1/studies", docId, 404);
            }
        }

        // Host 5 (Scoped): Audit after full cleanup reports safeToRollback == true.
        await using (var host5 = ApiHost.Build(BuildSettings(true, true, includeStaticGrant: false), users, clock, credentials, protector,
            s => { s.AddSingleton<IStartupFilter, PrivateSocketTestFilter>(); s.AddSingleton<IOperationsRepository>(new MemoryOperations(users)); }))
        {
            host5.Urls.Add("http://127.0.0.1:0");
            await host5.StartAsync();
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
            { BaseAddress = new Uri(host5.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            var tokens = MakeTokens(host5);

            var clean = await Send(http, tokens, HttpMethod.Get, "api/admin/transition/rollback-audit", 1, 200, appointment: owner);
            if (!clean.GetProperty("safeToRollback").GetBoolean() || clean.GetProperty("totalRisks").GetInt32() != 0)
                throw new Exception("Post-cleanup rollback audit must report zero risks.");
        }

        Console.WriteLine($"Two-source rollback drill checks: {count} HTTP checks passed.");
    }
}
