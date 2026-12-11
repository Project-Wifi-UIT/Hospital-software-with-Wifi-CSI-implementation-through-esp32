// Thu JWT, khoa tai khoan, phan phong va gui lai CSI qua API.
// Kho gia chi chung minh cach API xu ly; khong chung minh giao dich SQL that.
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HospitalApi;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Services;
using HospitalUsers.Services.FhirObservation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Thu duong dan that tren may nay, dung tai khoan va thiet bi gia, khong cham du lieu that.
internal static class OperationsChecks
{
    // Kiem tra phat hanh/thu hoi JWT, khoa thiet bi, CSI ingest idempotency va thu hoi phien khi khoa/doi phong
    public static async Task Run()
    {
        int count = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception("FAIL: " + label); count++; Console.WriteLine("PASS: " + label); }
        var clock = new MutableClock();
        byte[] key = RandomNumberGenerator.GetBytes(32);
        var jwt = new JwtTokenManager(key, clock);
        string valid = jwt.Issue("BV-A999", clock.Now.AddHours(8));
        // parts duoc Run dung kiem tra nam phan JWE, nonce va phat hien ciphertext bi sua.
        string[] parts = valid.Split('.');
        Check(parts.Length == 5 && parts[1].Length == 0 && jwt.TryValidate(valid, out var id) && id == "BV-A999", "Encrypted JWT round trip");
        Check(parts[2] != jwt.Issue("BV-A999", clock.Now.AddHours(8)).Split('.')[2], "JWT encryption uses a fresh nonce");
        Check(!new JwtTokenManager(RandomNumberGenerator.GetBytes(32), clock).TryValidate(valid, out _), "Wrong encryption key rejected");
        parts[3] = (parts[3][0] == 'A' ? "B" : "A") + parts[3][1..];
        Check(!jwt.TryValidate(string.Join('.', parts), out _), "Modified JWT ciphertext rejected");
        Check(!jwt.TryValidate(valid + "x", out _) && !jwt.TryValidate(new string('x', 2049), out _), "Tampered and oversized JWT rejected");
        bool missingKey = false;
        try { JwtTokenManager.FromConfiguration(new ConfigurationBuilder().Build(), clock); }
        catch (InvalidOperationException) { missingKey = true; }
        Check(missingKey, "Missing JWT key fails closed");
        var emptyDevices = new DeviceApiKeyValidator(new ConfigurationBuilder().Build());
        Check(!emptyDevices.Verify("esp1", Convert.ToBase64String(key)), "Missing device configuration denies access");
        // Encrypted tao JWT thu nghiem voi claims hoac header tuy chon cho TryValidate.
        string Encrypted(object payload, string? header = null)
        {
            string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            // aad bao ve header; body, iv, ciphertext va tag duoc aes.Encrypt su dung.
            string aad = header ?? parts[0];
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload);
            byte[] iv = RandomNumberGenerator.GetBytes(12), ciphertext = new byte[body.Length], tag = new byte[16];
            using var aes = new AesGcm(key, tag.Length);
            aes.Encrypt(iv, body, ciphertext, tag, Encoding.ASCII.GetBytes(aad));
            return $"{aad}..{B64(iv)}.{B64(ciphertext)}.{B64(tag)}";
        }
        long now = clock.Now.ToUnixTimeSeconds();
        object Payload(long nbf, long exp, string audience = "HospitalUsers") => new { iss = "HospitalApi", aud = audience, sub = "BV-A999", jti = new string('A', 64), iat = nbf, nbf, exp };
        Check(!jwt.TryValidate(Encrypted(Payload(now + 60, now + 120)), out _), "Future JWT rejected");
        Check(!jwt.TryValidate(Encrypted(Payload(now - 60, now)), out _), "Expired JWT rejected at expiry");
        Check(!jwt.TryValidate(Encrypted(Payload(now, now + 60, "OtherApp")), out _), "Wrong audience rejected");
        Check(!jwt.TryValidate(Encrypted(Payload(now, now + 60), "e30"), out _), "Wrong JWT header rejected");
        var standalone = new SessionStore(clock, jwt);
        Check(standalone.Find(valid) is null, "Encrypted but unissued JWT cannot create session");
        var session = standalone.Create("BV-A999")!.Value;
        Check(standalone.Find(session.Token) is not null, "Issued JWT resolves session");
        standalone.Revoke(session.Token);
        Check(standalone.Find(session.Token) is null, "Logout revokes JWT immediately");
        // Khoi tao host API trong bo nho kem tai khoan admin/nurse/doctor/pending va khoa thiet bi gia
        var users = new MemoryRepository();
        users.Users[1] = users.Users[99] with { UserId = 1, StaffId = "BV-N001", IsAdmin = false, ApprovedRole = "Nurse", ManagedRoom = "R1" };
        users.Users[2] = users.Users[99] with { UserId = 2, StaffId = "BV-D001", IsAdmin = false, ApprovedRole = "Doctor" };
        users.Users[3] = users.Users[1] with { UserId = 3, StaffId = "BV-P001", ApprovalStatus = "PENDING", ApprovedRole = null };
        var credentials = new MemoryAuthenticators(users);
        foreach (int userId in users.Users.Keys) credentials.Records[userId] = new("unused", Guid.NewGuid(), 0, null);
        var repo = new MemoryOperations(users);
        string deviceKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var app = ApiHost.Build([
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(key), "--Logging:LogLevel:Default=None", "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--CsiDevices:0:Id=esp1", "--CsiDevices:0:Key=" + deviceKey, "--CsiDevices:0:Rooms=R1,R2"
        ], users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
        {
            services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
            services.AddSingleton<IOperationsRepository>(repo);
        });
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        string Token(int userId) => app.Services.GetRequiredService<SessionStore>().Create(users.Users[userId].StaffId, AuthenticatorService.SessionVersion(users.Users[userId], credentials.Records[userId]))!.Value.Token;
        string admin = Token(99), nurse = Token(1), doctor = Token(2), pending = Token(3);
        async Task<HttpStatusCode> Send(HttpMethod method, string path, object? body = null, string? token = null, bool device = false, bool privatePath = true)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = JsonContent.Create(body);
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (device) { request.Headers.Add("X-Device-Id", "esp1"); request.Headers.Add(DeviceApiKeyValidator.HeaderName, deviceKey); }
            if (privatePath) request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var response = await http.SendAsync(request); return response.StatusCode;
        }
        const string accounts = "/api/admin/users";
        users.Users[4] = users.Users[1] with { UserId = 4, StaffId = "BV-T004" };
        Check(await Send(HttpMethod.Get, accounts, token: admin) == HttpStatusCode.OK, "Admin can list server accounts");
        Check(await Send(HttpMethod.Delete, accounts + "/BV-T004", token: doctor) == HttpStatusCode.Forbidden
            && users.Users.ContainsKey(4), "Staff cannot delete a server account");
        Check(await Send(HttpMethod.Delete, accounts + "/BV-T004", token: admin) == HttpStatusCode.Forbidden
            && users.Users.ContainsKey(4), "Legacy admin cannot delete without scoped authority");
        // Kiem tra xac thuc thiet bi, gioi han byte UTF-8, idempotency va doc du lieu CSI theo phong
        var upload = new CsiUpload(1, "esp1", "capture1", 1, "R1", clock.Now, "1,2,3");
        const string ingest = "/api/csi/records";
        Check(await Send(HttpMethod.Post, ingest, upload) == HttpStatusCode.Unauthorized, "CSI needs device credentials");
        Check(await Send(HttpMethod.Post, ingest, upload, admin) == HttpStatusCode.Unauthorized, "User JWT cannot upload as device");
        Check(await Send(HttpMethod.Post, ingest, upload with { RoomNumber = "R3" }, device: true) == HttpStatusCode.Forbidden, "Device cannot write unassigned room");
        Check(await Send(HttpMethod.Post, ingest, upload with { DeviceId = "esp2" }, device: true) == HttpStatusCode.Forbidden, "Device identity cannot be forged in payload");
        Check(await Send(HttpMethod.Post, ingest, upload with { SchemaVersion = 2 }, device: true) == HttpStatusCode.BadRequest, "Unknown CSI schema rejected");
        Check(await Send(HttpMethod.Post, ingest, upload with { Sequence = -1 }, device: true) == HttpStatusCode.BadRequest, "Negative sequence rejected");
        Check(await Send(HttpMethod.Post, ingest, upload with { Data = new string('界', 3000) }, device: true) == HttpStatusCode.BadRequest, "CSI size measured in UTF8 bytes");
        Check(await Send(HttpMethod.Post, ingest, upload with { Data = new string('x', 70000) }, device: true) == HttpStatusCode.RequestEntityTooLarge, "CSI HTTP body cap enforced");
        using (var request = new HttpRequestMessage(HttpMethod.Post, ingest))
        {
            request.Headers.Add("X-Device-Id", "esp1"); request.Headers.Add(DeviceApiKeyValidator.HeaderName, deviceKey);
            request.Content = new StringContent("{", Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request);
            Check(response.StatusCode == HttpStatusCode.BadRequest, "Malformed CSI JSON rejected");
        }
        Check(repo.Rows.Count == 0, "Rejected uploads never reach storage");
        Check(await Send(HttpMethod.Post, ingest, upload, device: true) == HttpStatusCode.Created, "Valid CSI stored");
        Check(await Send(HttpMethod.Post, ingest, upload, device: true) == HttpStatusCode.OK && repo.Rows.Count == 1, "Retry does not duplicate CSI");
        Check(await Send(HttpMethod.Post, ingest, upload with { Data = "changed" }, device: true) == HttpStatusCode.Conflict && repo.Rows.Count == 1, "Conflicting retry rejected");
        repo.FailWrite = true;
        Check(await Send(HttpMethod.Post, ingest, upload with { Sequence = 2 }, device: true) == HttpStatusCode.ServiceUnavailable && repo.Rows.Count == 1, "Storage failure returns 503");
        repo.FailWrite = false;
        Check(await Send(HttpMethod.Get, "/api/csi/rooms/R1") == HttpStatusCode.Unauthorized, "CSI read requires session");
        Check(await Send(HttpMethod.Get, "/api/csi/rooms/R1", token: pending) == HttpStatusCode.Forbidden, "Pending staff cannot read CSI");
        Check(await Send(HttpMethod.Get, "/api/csi/rooms/R1", token: nurse) == HttpStatusCode.OK, "Nurse reads assigned room");
        Check(await Send(HttpMethod.Get, "/api/csi/rooms/R2", token: nurse) == HttpStatusCode.Forbidden, "Nurse cannot read other room");
        Check(await Send(HttpMethod.Get, "/api/csi/rooms/R2", token: doctor) == HttpStatusCode.OK, "Approved doctor reads another room");
        // Kiem tra tuyen chuyen doi CSI sang chuan FHIR R4 Observation (khong luu SQL Server)
        const string fhirRoute = "/api/FhirObservation/receive-csi";
        var fhirInput = new CsiObservationInputDto("BN-001.A", "12,34,56");
        Check(await Send(HttpMethod.Post, fhirRoute, fhirInput) == HttpStatusCode.Unauthorized, "FHIR CSI conversion requires device key");
        Check(await Send(HttpMethod.Post, fhirRoute, fhirInput, token: doctor) == HttpStatusCode.Unauthorized, "User JWT cannot call FHIR device conversion");
        Check(await Send(HttpMethod.Post, fhirRoute, fhirInput with { PatientId = " " }, device: true) == HttpStatusCode.BadRequest, "Missing patient ID rejected by FHIR endpoint");
        Check(await Send(HttpMethod.Post, fhirRoute, fhirInput with { CsiAmplitudeString = "" }, device: true) == HttpStatusCode.BadRequest, "Missing CSI amplitude rejected by FHIR endpoint");
        Check(await Send(HttpMethod.Post, fhirRoute, fhirInput with { PatientId = "BN_INVALID!" }, device: true) == HttpStatusCode.BadRequest, "Invalid patient ID format rejected by FHIR endpoint");
        Check(await Send(HttpMethod.Post, fhirRoute, fhirInput with { CsiAmplitudeString = new string('x', CsiObservationInputDto.MaxCsiLength + 1) }, device: true) == HttpStatusCode.BadRequest, "Oversized CSI amplitude rejected by FHIR endpoint");
        using (var fhirReq = new HttpRequestMessage(HttpMethod.Post, fhirRoute) { Content = JsonContent.Create(fhirInput) })
        {
            fhirReq.Headers.Add(DeviceApiKeyValidator.HeaderName, deviceKey);
            using var fhirRes = await http.SendAsync(fhirReq);
            var body = await fhirRes.Content.ReadFromJsonAsync<FhirObservationResponseDto>();
            using var fhirDoc = JsonDocument.Parse(body!.Data);
            Check(fhirRes.StatusCode == HttpStatusCode.OK &&
                fhirDoc.RootElement.GetProperty("resourceType").GetString() == "Observation" &&
                fhirDoc.RootElement.GetProperty("subject").GetProperty("reference").GetString() == "Patient/BN-001.A" &&
                fhirDoc.RootElement.GetProperty("valueString").GetString() == "12,34,56" &&
                repo.Rows.Count == 1, "FHIR conversion returns R4 Observation JSON without persisting to storage");
        }
        // Kiem tra thay doi trang thai tai khoan (tam khoa/mo khoa/gan phong/thu hoi phien) va vo hieu JWT cu
        const string suspend = "/api/admin/users/BV-N001/suspend";
        Check(await Send(HttpMethod.Put, suspend, token: admin, privatePath: false) == HttpStatusCode.NotFound, "New admin route concealed on public path");
        Check(await Send(HttpMethod.Put, suspend, token: nurse) == HttpStatusCode.Forbidden, "Staff cannot suspend accounts");
        Check(await Send(HttpMethod.Put, suspend) == HttpStatusCode.Unauthorized, "Admin mutation requires login");
        Check(await Send(HttpMethod.Put, "/api/admin/users/BV-A999/suspend", token: admin) == HttpStatusCode.Conflict, "Administrator cannot be suspended");
        Check(await Send(HttpMethod.Put, suspend, token: admin) == HttpStatusCode.OK, "Admin suspends staff");
        Check(await Send(HttpMethod.Get, "/api/me", token: nurse) == HttpStatusCode.Unauthorized, "Suspension invalidates existing JWT");
        Check(await Send(HttpMethod.Put, "/api/admin/users/BV-N001/unsuspend", token: admin) == HttpStatusCode.OK, "Admin restores suspended staff");
        Check(await Send(HttpMethod.Get, "/api/me", token: nurse) == HttpStatusCode.Unauthorized, "Restoring account does not restore old JWT");
        nurse = Token(1);
        Check(await Send(HttpMethod.Put, "/api/admin/users/BV-N001/room", new RoomAssignment("R2"), admin) == HttpStatusCode.OK, "Admin assigns nurse room");
        Check(await Send(HttpMethod.Get, "/api/me", token: nurse) == HttpStatusCode.Unauthorized, "Room reassignment revokes previous session");
        nurse = Token(1);
        Check(await Send(HttpMethod.Get, "/api/csi/rooms/R1", token: nurse) == HttpStatusCode.Forbidden && await Send(HttpMethod.Get, "/api/csi/rooms/R2", token: nurse) == HttpStatusCode.OK, "Reassigned nurse gets only new room");
        Check(await Send(HttpMethod.Put, "/api/admin/users/BV-N001/revoke-sessions", token: admin) == HttpStatusCode.OK && await Send(HttpMethod.Get, "/api/me", token: nurse) == HttpStatusCode.Unauthorized, "Administrative revoke invalidates JWT");

        // Kiem tra tuyen gui quan sat benh nhan cua Bac si (/api/fhir/observations) theo phan quyen va chuan FHIR R4
        const string doctorObsRoute = "/api/fhir/observations";
        var obsInput = new DoctorObservationInputDto("BN-001", "Mach 80 bpm, SpO2 99%", "Nguyen Van An", "R1", "Vital Signs");
        Check(await Send(HttpMethod.Post, doctorObsRoute, obsInput, privatePath: false) == HttpStatusCode.Unauthorized,
            "Doctor observation route requires login on public path");
        Check(await Send(HttpMethod.Post, doctorObsRoute, obsInput) == HttpStatusCode.Unauthorized,
            "Doctor observation route requires login");
        string activeNurse = Token(1);
        Check(await Send(HttpMethod.Post, doctorObsRoute, obsInput, token: pending) == HttpStatusCode.Forbidden &&
            await Send(HttpMethod.Post, doctorObsRoute, obsInput, token: activeNurse) == HttpStatusCode.Forbidden &&
            await Send(HttpMethod.Post, doctorObsRoute, obsInput, token: admin) == HttpStatusCode.Forbidden,
            "Only approved Doctor can submit patient observation");
        Check(await Send(HttpMethod.Post, doctorObsRoute, obsInput with { PatientId = " " }, token: doctor) == HttpStatusCode.BadRequest &&
            await Send(HttpMethod.Post, doctorObsRoute, obsInput with { ObservationData = new string('x', 65537) }, token: doctor) == HttpStatusCode.BadRequest,
            "Doctor observation rejects blank patientId or oversized payload");
        using (var obsReq = new HttpRequestMessage(HttpMethod.Post, doctorObsRoute) { Content = JsonContent.Create(obsInput) })
        {
            obsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", doctor);
            obsReq.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var obsResp = await http.SendAsync(obsReq);
            Check(obsResp.StatusCode == HttpStatusCode.OK, "Approved Doctor observation returns HTTP 200");
            var obsDto = await obsResp.Content.ReadFromJsonAsync<FhirObservationResponseDto>();
            string? obsJson = obsDto?.Data;
            Check(!string.IsNullOrWhiteSpace(obsJson) && obsJson.Contains("\"Observation\"") &&
                obsJson.Contains("Patient/BN-001") && obsJson.Contains("Practitioner/BV-D001") &&
                obsJson.Contains("Room: R1") && obsJson.Contains("Vital Signs"),
                "Doctor observation converts to FHIR R4 Observation JSON without SQL schema changes");
        }

        // Kiem tra co che tai lai ho so (PENDING -> APPROVED) van giu phien hop le 1 lan, sau do thu hoi binh thuong
        string pendingReloadToken = app.Services.GetRequiredService<SessionStore>()
            .Create(users.Users[3].StaffId, AuthenticatorService.SessionVersion(users.Users[3], credentials.Records[3]), pendingApproval: true)!.Value.Token;
        Check(await Send(HttpMethod.Get, "/api/me", token: pendingReloadToken) == HttpStatusCode.OK,
            "Pending session can poll profile via api/me");
        users.Users[3] = users.Users[3] with { ApprovalStatus = "APPROVED", ApprovedRole = "Doctor", TokenVersion = users.Users[3].TokenVersion + 1 };
        Check(await Send(HttpMethod.Get, "/api/me", token: pendingReloadToken) == HttpStatusCode.OK &&
            await Send(HttpMethod.Post, doctorObsRoute, obsInput, token: pendingReloadToken) == HttpStatusCode.OK,
            "Reload upgrades PENDING session once after admin approves account as Doctor");
        users.Users[3] = users.Users[3] with { TokenVersion = users.Users[3].TokenVersion + 1 };
        Check(await Send(HttpMethod.Get, "/api/me", token: pendingReloadToken) == HttpStatusCode.Unauthorized,
            "Upgraded session is still invalidated by subsequent token version change");

        using var apiClient = new HospitalApiClient(http.BaseAddress!.ToString());
        var verifiedSession = await apiClient.ValidateSessionTokenAsync(doctor);
        Check(verifiedSession.Success && verifiedSession.User?.StaffId == "BV-D001" && verifiedSession.AccessToken == doctor,
            "HospitalApiClient validates active server session via api/me");
        Check(!(await apiClient.ValidateSessionTokenAsync(nurse)).Success && !(await apiClient.ValidateSessionTokenAsync("not-a-token")).Success,
            "HospitalApiClient rejects revoked and invalid session tokens via api/me");
        Console.WriteLine($"{count} JWT/account/CSI checks passed (in-memory storage; not SQL transaction evidence).");
        await app.StopAsync();
    }
}

// Kho du lieu gia chi dung trong kiem thu; khong thay the kiem thu giao dich SQL.
internal sealed class MemoryOperations(MemoryRepository users) : IOperationsRepository, IScopedAccountRepository
{
    public readonly List<CsiUpload> Rows = [];
    public bool FailWrite;
    public List<Guid> ScopedAccountAppointments { get; } = [];
    private readonly List<(AdminSystemLogEntry Entry, Guid AppointmentId)> accountActivity = [];

    public Task<IReadOnlyList<AdminSystemLogEntry>> ReadOwnAccountActivity(User actor, Guid? appointmentId, long? id,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AdminSystemLogEntry>>(accountActivity
            .Where(item => item.AppointmentId == appointmentId && item.Entry.ActorStaffId == actor.StaffId &&
                (id is null || item.Entry.LogId == id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .Select(item => item.Entry).ToArray());

    public Task<bool> ChangeScopedAccount(User actor, User target, string action, Guid appointmentId)
    {
        if (actor.UserId == target.UserId || users.Users[actor.UserId] != actor || users.Users[target.UserId] != target ||
            target.TokenVersion == int.MaxValue || appointmentId == Guid.Empty ||
            action == "suspend" && target.ApprovalStatus != "APPROVED" ||
            action == "unsuspend" && target.ApprovalStatus != "SUSPENDED" ||
            action is not ("suspend" or "unsuspend" or "revoke-sessions" or "delete")) return Task.FromResult(false);
        users.Users[target.UserId] = target with { TokenVersion = target.TokenVersion + 1,
            ApprovalStatus = action == "delete" ? "DELETED" : action == "suspend" ? "SUSPENDED" : action == "unsuspend" ? "APPROVED" : target.ApprovalStatus };
        users.SecurityAudits.Add(new(users.SecurityAudits.Count + 1, actor.StaffId, target.StaffId, null, action, "SUCCESS", DateTime.UtcNow));
        ScopedAccountAppointments.Add(appointmentId);
        accountActivity.Add((new(users.SecurityAudits.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.UtcNow, actor.StaffId, actor.FullName, "Admin", action, "INFO", "SUCCESS",
            null, "", target.StaffId, "", ""), appointmentId));
        return Task.FromResult(true);
    }

    public Task<bool> RevokePrivilegedSessions(User actor, User target, string action, Guid appointmentId)
    {
        if (actor.UserId == target.UserId || users.Users[actor.UserId] != actor || users.Users[target.UserId] != target ||
            target.TokenVersion == int.MaxValue || appointmentId == Guid.Empty ||
            action is not ("owner-transfer-revoke-sessions" or "owner-recovery-revoke-sessions"))
            return Task.FromResult(false);
        users.Users[target.UserId] = target with { TokenVersion = target.TokenVersion + 1 };
        users.SecurityAudits.Add(new(users.SecurityAudits.Count + 1, actor.StaffId, target.StaffId, null, action, "SUCCESS", DateTime.UtcNow));
        ScopedAccountAppointments.Add(appointmentId);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<CsiRecord>?> ReadScopedRoom(string actor, string room, DateTimeOffset fromUtc, DateTimeOffset toUtc,
        int limit, Guid? appointmentId)
    {
        var reader = users.Users.Values.SingleOrDefault(x => x.StaffId == actor);
        if (reader is not { ApprovalStatus: "APPROVED", ApprovedRole: "Doctor" or "Nurse" })
            return Task.FromResult<IReadOnlyList<CsiRecord>?>(null);
        users.SecurityAudits.Add(new(users.SecurityAudits.Count + 1, actor, room, null, "csi-read", "SUCCESS", DateTime.UtcNow));
        if (appointmentId is { } id) ScopedAccountAppointments.Add(id);
        lock (Rows)
            return Task.FromResult<IReadOnlyList<CsiRecord>?>(Rows
                .Where(x => x.RoomNumber == room && x.CapturedAt >= fromUtc && x.CapturedAt < toUtc)
                .OrderByDescending(x => x.CapturedAt)
                .Take(Math.Clamp(limit, 1, 100))
                .Select((x, idx) => new CsiRecord(idx + 1, x.DeviceId!, x.SessionId!, x.Sequence, x.RoomNumber!, x.CapturedAt.ToUniversalTime(), x.Data!))
                .ToArray());
    }
    // Mo phong doi trang thai tai khoan va tang TokenVersion
    public Task<bool> ChangeAccount(string actor, string target, string action, string? room)
    {
        var admin = users.Users.Values.SingleOrDefault(x => x.StaffId == actor);
        var user = users.Users.Values.SingleOrDefault(x => x.StaffId == target);
        if (admin is not { IsAdmin: true } || user is null || user.TokenVersion == int.MaxValue) return Task.FromResult(false);
        if (action == "suspend" && (user.IsAdmin || user.ApprovalStatus != "APPROVED") || action == "unsuspend" && (user.IsAdmin || user.ApprovalStatus != "SUSPENDED") || action == "assign-room" && (user.IsAdmin || user.ApprovedRole != "Nurse" || user.ApprovalStatus != "APPROVED")) return Task.FromResult(false);
        if (action == "unassign-room" && (user.IsAdmin || user.ApprovedRole != "Nurse" || user.ApprovalStatus != "APPROVED" || user.ManagedRoom.Length == 0))
            return Task.FromResult(false);
        string roomAfter = action switch { "assign-room" => room!, "unassign-room" => "", _ => user.ManagedRoom };
        users.Users[user.UserId] = user with { TokenVersion = user.TokenVersion + 1, ManagedRoom = roomAfter, ApprovalStatus = action == "suspend" ? "SUSPENDED" : action == "unsuspend" ? "APPROVED" : user.ApprovalStatus };
        return Task.FromResult(true);
    }
    // Mo phong ghi ban ghi CSI voi kiem tra trung lap/xung dot trong bo nho
    public Task<IngestResult> Ingest(CsiUpload input)
    {
        if (FailWrite) throw new IOException("Simulated storage failure");
        lock (Rows)
        {
            var previous = Rows.SingleOrDefault(x => x.DeviceId == input.DeviceId && x.SessionId == input.SessionId && x.Sequence == input.Sequence);
            if (previous is not null) return Task.FromResult(previous == input ? IngestResult.Duplicate : IngestResult.Conflict);
            Rows.Add(input); return Task.FromResult(IngestResult.Created);
        }
    }
    // Mo phong doc danh sach ban ghi CSI theo ma phong
    public Task<IReadOnlyList<CsiRecord>?> ReadRoom(string actor, string room, int limit) => Task.FromResult<IReadOnlyList<CsiRecord>?>(Rows.Where(x => x.RoomNumber == room).Take(limit).Select((x, i) => new CsiRecord(i + 1, x.DeviceId!, x.SessionId!, x.Sequence, room, x.CapturedAt, x.Data!)).ToArray());
}
