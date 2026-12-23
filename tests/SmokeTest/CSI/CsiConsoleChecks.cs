using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hospital.Csi;
using HospitalApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static HospitalApi.AuthorityRole;

internal static class CsiConsoleChecks
{
    internal static async Task Run()
    {
        var folder = Directory.CreateTempSubdirectory("csi-console-");
        try { await Exercise(folder.FullName); }
        finally { folder.Delete(true); }
    }

    private static async Task Exercise(string folder)
    {
        var clock = new MutableClock { Now = new DateTimeOffset(2026, 12, 17, 0, 1, 0, TimeSpan.Zero) };
        var start = clock.Now;
        var users = new MemoryRepository();
        var credentials = new MemoryAuthenticators(users);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        const string room = "WardA-101";
        const string other = "WardA-102";
        const string device = "esp32s3-01";
        const string access = "api/csi/access";
        const string fleet = "api/admin/devices/fleet";
        const string fleetAccess = "api/admin/devices/access";
        const string command = $"api/admin/devices/{device}/console/";
        const string summary = $"api/csi/rooms/{room}?summary=true";
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None", "--Clinical:Enabled=false",
            "--Workflow:LocalPath=" + Path.Combine(folder, "workflow.json"),
            "--Workflow:ProtectionKeys=" + Path.Combine(folder, "keys"),
            "--ScopedAuthority:Enabled=true", "--ScopedAuthority:Rooms:WardA-101=WardA",
            "--ScopedAuthority:Rooms:WardA-102=WardA", "--ScopedAuthority:Rooms:WardB-201=WardB",
            "--CsiLan:Enabled=true", "--CsiLan:TokenSha256=" + Hash(token)
        };

        var grants = new Dictionary<Guid, AuthorityGrant>();
        var ids = new Dictionary<int, Guid>();
        string Staff(int id) => $"BV-D{id:000}";
        var from = start.AddHours(-1);
        AuthorityDecision Decision(int id) => new(ids[id], id, Staff(id), from);
        Guid Grant(int id, AuthorityRole role, int issuer = 0, int approver = 0, string scope = "WardA")
        {
            var key = Guid.NewGuid();
            if (ids.TryAdd(id, key))
            {
                users.Users[id] = users.Users[99] with { UserId = id, IsAdmin = false, StaffId = Staff(id),
                    ApprovedRole = id is >= 4 and <= 7 ? "Nurse" : "Doctor" };
                credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);
                string person = "--ScopedAuthority:People:" + Staff(id);
                settings.AddRange([person + ":AccountId=" + id, person + ":Scopes:0=" + scope]);
            }
            var until = start.AddHours(6);
            if (issuer == 0)
            {
                string root = $"--ScopedAuthority:Roots:{key:N}:";
                settings.AddRange([root + "AccountId=" + id, root + "StaffId=" + Staff(id), root + "Role=" + role,
                    root + "Scope=" + scope, root + "ValidFrom=" + from.ToString("O"), root + "ValidUntil=" + until.ToString("O")]);
            }
            else
                grants[key] = new(key, id, Staff(id), role, scope, role == ChargeNurse ? AuthorityPower.SponsorNursing :
                    ScopedAuthority.RolePowers(role), AuthorityPower.None, AuthorityKind.Appointment, from, until,
                    Decision(issuer), approver == 0 ? null : Decision(approver), approver == 0 ? null : Decision(3));
            return key;
        }
        Grant(1, Owner, scope: "*");
        Grant(2, Administrator, 1);
        Grant(3, Officer, 2);
        Grant(4, DirectorOfNursing);
        Grant(5, WardNurseManager, 4);
        Grant(6, ChargeNurse, 4, 5);
        Grant(7, StaffNurse, 4, 5);
        Grant(8, ClinicalLeader);
        Grant(9, ClinicalApprover, 8);
        Grant(10, AttendingDoctor, 8, 9);
        Grant(11, DeviceTechnician, 1);
        Grant(12, ItManager, 1);
        Grant(13, ServerAdministrator, 1);
        Grant(14, DatabaseAdministrator, 1);
        Grant(15, ExecutiveViewer, 1, scope: "*");
        Grant(16, DeviceTechnician, 1, scope: "WardB");
        Grant(17, TransferVerifier, scope: "*");
        Grant(18, RecoveryAuthority, scope: "*");
        Grant(19, ResidentDoctor, 8, 9);
        Grant(20, PrivacyOfficer, 1, scope: "*");
        Grant(21, PrivacyAlternate, 1, scope: "*");
        Grant(22, AccessAuditor, 1, scope: "*");
        Grant(23, QualityAnalyst, 1, scope: "*");
        var restricted = Grant(24, DeviceTechnician, 1);
        grants[restricted] = grants[restricted] with { Powers = AuthorityPower.None };
        var second = Grant(7, StaffNurse, 4, 5);
        var dual = Grant(7, DeviceTechnician, 1);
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
        var sessions = app.Services.GetRequiredService<SessionStore>();
        var tokens = ids.Keys.ToDictionary(id => id, id => sessions.Create(Staff(id),
            AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token);
        var store = app.Services.GetRequiredService<IWorkflowStore>();
        await store.ChangeAsync<AuthorityLedger, bool>(ScopedAuthority.StateKey, _ => (new(grants), true), default);
        AssignmentDecision Step(int id) => new(id, Staff(id), ids[id], from);
        var shifts = NursingRoomState.Empty();
        shifts.Assignments[Guid.NewGuid()] = new(room, new(room, 7, Staff(7), "ReadCsi", start, start.AddHours(1)),
            ids[7], new(3, null, Step(4), Step(5), Step(3)), "WardA", HandoverEndsAt: start.AddMinutes(30));
        await store.ChangeAsync<NursingRoomState, bool>(NursingShiftEndpoints.StateKey(room), _ => (shifts, true), default);

        int count = 0;
        async Task<string> Check(HttpRequestMessage request, int expected)
        {
            using (request)
            using (var response = await http.SendAsync(request))
            {
                if ((int)response.StatusCode != expected)
                    throw new Exception($"CSI {request.RequestUri}: expected {expected}, received {(int)response.StatusCode}");
                Interlocked.Increment(ref count);
                return await response.Content.ReadAsStringAsync();
            }
        }
        Task<string> Call(string path, int id, int expected, object? body = null, Guid? appointment = null, bool privateIp = true)
        {
            var message = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, path);
            if (id != 0)
            {
                message.Headers.Authorization = new("Bearer", tokens[id]);
                if (appointment != Guid.Empty) message.Headers.Add(ScopedAuthority.Header, (appointment ?? ids[id]).ToString());
            }
            if (privateIp) message.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (body != null) message.Content = JsonContent.Create(body);
            return Check(message, expected);
        }

        await Call(fleet, 11, 404, privateIp: false);
        await Call(fleet, 0, 401);
        await Call(summary, 0, 401);
        await Call(summary, 7, 403, appointment: Guid.Empty);
        await Call(summary, 7, 403, appointment: ids[4]);
        await Call(summary, 7, 403, appointment: second);
        await Call(summary, 7, 403, appointment: dual);
        await Call(fleet, 7, 200, appointment: dual);
        await Call(summary.Replace(room, other), 7, 403);
        await Call(summary.Replace(room, "WardB-201"), 4, 403);
        await Call(summary + "&limit=101", 7, 400);
        await Call(summary.Replace("true", "false"), 7, 400);
        await Call(access, 15, 403);
        await Call(fleetAccess, 15, 403);
        await Call(fleet, 15, 403);
        await Call(summary + "&role=StaffNurse", 15, 403);
        foreach (var denied in new[] { 1, 2, 3, 8, 9, 17, 18, 19, 20, 21, 22, 23 })
        {
            await Call(summary, denied, 403, privateIp: false);
            await Call(fleet, denied, 403);
        }
        foreach (int id in new[] { 4, 5, 6, 7, 10 })
        {
            var choices = JsonSerializer.Deserialize<ConsoleAccess[]>(await Call(access, id, 200), JsonSerializerOptions.Web)!;
            if (choices.Length != 1 || choices[0].Rooms.Length != (id == 7 ? 1 : 2) || choices[0].Manage)
                throw new Exception("Incorrect clinical capabilities");
            await Call(summary, id, 200);
            await Call(fleet, id, 403);
            await Call(command + "rotate", id, 403, new { });
        }
        var engineers = JsonSerializer.Deserialize<ConsoleAccess[]>(await Call(fleetAccess, 11, 200), JsonSerializerOptions.Web)!;
        if (engineers.Single() is not { Fleet: true, Manage: true, Role: "DeviceTechnician" } ||
            engineers[0].Appointment != ids[11]) throw new Exception("Incorrect engineer capabilities");
        await Call(fleet, 11, 200);
        await Call(summary, 11, 403);
        await Call(access, 11, 403);
        await Call(fleetAccess, 11, 404, privateIp: false);
        await Call(fleetAccess, 16, 403);
        await Call(fleet, 7, 403, appointment: ids[7]);
        var authority = app.Services.GetRequiredService<ScopedAuthority>();
        // ManageDevices is the only technician power. The ledger must reject a zero-power appointment.
        if (ScopedAuthority.ValidTerms(grants[restricted]) ||
            await authority.ResolveAsync(restricted, await authority.ReadAsync(default)) is not null)
            throw new Exception("A technician appointment without management power must be ineffective");
        foreach (int id in new[] { 12, 13, 14, 24 })
        {
            await Call(fleetAccess, id, 403);
            await Call(fleet, id, 403);
            await Call(fleet, id, 403, appointment: ids[11]);
            await Call(summary, id, 403);
            await Call(access, id, 403);
            await Call(command + "rotate", id, 403, new { });
        }

        using var fixture = new StreamReader(typeof(CsiConsoleChecks).Assembly.GetManifestResourceStream("room-a.json")!);
        var json = await fixture.ReadToEndAsync();
        Task<string> Push(string data, int status, string? key = null, string? bearer = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "api/csi/lan")
                { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(data)) };
            request.Headers.Authorization = new("Bearer", bearer ?? token);
            request.Content.Headers.ContentType = new("application/fhir+json");
            request.Headers.Add("Idempotency-Key", key ?? Hash(data));
            return Check(request, status);
        }
        await Push(json, 401, bearer: tokens[7]);
        await Push(json, 400, "invalid");
        await Push(json.Replace("motion", "other"), 400);
        await Push(json.Replace("esp32s3-01", "esp32-03"), 400);
        await Push(json.Replace("Location/" + room, "Location/" + other), 400);
        await Push(json.Replace("\"final\"", "\"final\",\"patient_id\":\"x\""), 400);
        await Push(json.Replace("\"final\"", "\"final\",\"raw_iq\":[]"), 400);
        await Push(json.Replace("\"final\"", "\"final\",\"status\":\"final\""), 400);
        await Push(json.Replace("00:00:00Z", "00:02:00Z"), 400);
        await Push(json, 204);
        await Push(json, 204);
        await Push(json.Replace("motion", "quiet"), 409);
        string NewId(char c) => json.Replace(new string('a', 32), new string(c, 32));
        await Push(NewId('b').Replace("17T00:00:00Z", "16T23:59:59.123456Z"), 204);
        var onShift = NewId('d').Replace("00:00:00Z", "00:01:00Z");
        await Task.WhenAll(Push(onShift, 204), Push(onShift, 204));
        await Push(NewId('c').Replace(room, other).Replace("esp32s3-01", "esp32-03")
            .Replace("esp32s3-02", "esp32-04").Replace("ESP32-S3", "ESP32"), 204);
        var clinical = await Call(summary, 7, 200);
        if (JsonSerializer.Deserialize<RoomSummary>(clinical, JsonSerializerOptions.Web)!.History.Length != 1 ||
            !clinical.Contains("motion") || new[] { "patient", "device", "raw", "esp32", "subject", "confidence" }
                .Any(x => clinical.Contains(x, StringComparison.OrdinalIgnoreCase))) throw new Exception("Unsafe history");
        if (JsonSerializer.Deserialize<RoomSummary>(await Call(summary, 10, 200), JsonSerializerOptions.Web)!.History.Length != 2)
            throw new Exception("Ward history projection failed");

        var key1 = RandomNumberGenerator.GetBytes(32);
        var key2 = RandomNumberGenerator.GetBytes(32);
        var digest = Convert.ToHexString(SHA256.HashData(key1));
        await Call(command + "assign", 16, 403, new { room, sha256 = digest });
        await Call(command + "assign", 11, 403, new { room = "WardB-201", sha256 = digest });
        await Call(command + "assign", 11, 400, new { room, sha256 = "x" });
        await Call(command + "assign", 11, 204, new { room, sha256 = digest });
        var inventory = await Call(fleet, 11, 200);
        var nodes = JsonSerializer.Deserialize<FleetSummary>(inventory, JsonSerializerOptions.Web)!.Nodes;
        if (nodes.Length != 4 || nodes.Any(n => n.SeenUtc != null || n.RateHz != null) ||
            inventory.Contains(digest) || inventory.Contains("motion")) throw new Exception("Unsafe diagnostics");
        await Call(fleet, 16, 403);
        Task<string> Pulse(byte[] key, string location, double rate, int expected)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "api/csi/health")
            { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new { room = location, atUtc = clock.Now, rateHz = rate })) };
            request.Content.Headers.ContentType = new("application/json");
            request.Headers.Add(DeviceApiKeyValidator.HeaderName, Convert.ToBase64String(key));
            request.Headers.Add("X-Device-Id", device);
            return Check(request, expected);
        }
        await Pulse(key1, other, 22, 403);
        await Pulse(key1, room, -1, 400);
        await Pulse(key1, room, 22, 204);
        await Pulse(key1, room, 22, 409);
        var rotation = new { sha256 = Convert.ToHexString(SHA256.HashData(key2)) };
        var local = (FileWorkflowStore)store;
        local.FailAuthorityAudit = true;
        await Call(summary, 7, 503);
        await Call(command + "rotate", 11, 503, rotation);
        local.FailAuthorityAudit = false;
        await Pulse(key2, room, 21, 401);
        await Call(command + "rotate", 16, 403, rotation);
        await Call(command + "rotate", 11, 204, rotation);
        clock.Now = start.AddSeconds(1);
        await Pulse(key1, room, 21, 401);
        await Pulse(key2, room, 21, 204);
        if (!SyncStatus.Live(clock.Now, clock.Now, TimeSpan.Zero) ||
            SyncStatus.Live(null, clock.Now, TimeSpan.Zero) ||
            SyncStatus.Live(start, clock.Now, TimeSpan.FromSeconds(29))) throw new Exception("Sync badge error");
        await Call(command + "remap", 11, 403, new { room = "WardB-201" });
        var remap = JsonDocument.Parse(await Call(command + "remap", 11, 200, new { room = other })).RootElement.GetProperty("id").GetGuid();
        var confirm = $"api/admin/devices/{device}/remaps/{remap}/confirm";
        await Call(confirm, 11, 403, new { });
        await Call(confirm, 4, 200, new { });
        clock.Now = start.AddMinutes(30);
        await Pulse(key2, room, 25, 403);
        await Pulse(key2, other, 25, 204);
        await Call(summary, 7, 403);
        await Call(access, 7, 403);
        var audit = await store.ReadAuthorityAuditAsync(default);
        if (!audit.Any(x => x.Action == "csi-rotate" && x.AppointmentId == ids[11]) ||
            JsonSerializer.Serialize(audit).Contains(digest)) throw new Exception("Unexpected lifecycle audit");
        Console.WriteLine($"CSI console: {count} HTTP checks passed, plus projection, privacy, audit and sync assertions.");
    }
}
