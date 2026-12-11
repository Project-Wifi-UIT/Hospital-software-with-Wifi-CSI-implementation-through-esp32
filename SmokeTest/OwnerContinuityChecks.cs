// Kiem thu Ticket 04 (--owner-continuity): bootstrap Owner, chuyen giao co TransferVerifier doc lap,
// khoi phuc 2 nguoi (RecoveryAuthority) va thu hoi nguyen tu phien dac quyen cua Owner cu.
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HospitalApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class OwnerContinuityChecks
{
    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory("hospital-owner-continuity-");
        try
        {
            await RunBootstrapAndTransferAsync(directory.FullName);
            await RunRecoveryAsync(directory.FullName);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task RunBootstrapAndTransferAsync(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        for (int i = 1; i <= 8; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);
        var dayEnd = clock.Now.AddHours(6);
        const string bootstrapSecret = "synthetic-owner-bootstrap-secret-01";
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-boot"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "boot.json"),
            "--ScopedAuthority:Enabled=true",
            "--ScopedAuthority:BootstrapSecret=" + bootstrapSecret
        };
        foreach (var (id, user) in users.Users)
        {
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            if (id != 8) settings.AddRange([prefix + "AccountId=" + id, prefix + (id is 2 or 6 ? "Scopes:0=Imaging" : "Scopes:0=*")]);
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
        string Token(int id) => app.Services.GetRequiredService<SessionStore>().Create(
            users.Users[id].StaffId, AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token;
        var tokens = users.Users.Keys.ToDictionary(id => id, Token);

        int count = 0;
        async Task<JsonElement> Send(HttpMethod method, string path, int id, int expected, object? body = null,
            Guid? appointment = null, string? secret = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new("Bearer", tokens[id]);
            request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (appointment is { } selected) request.Headers.Add("X-Authority-Appointment", selected.ToString());
            if (secret is not null) request.Headers.Add("X-Owner-Bootstrap-Secret", secret);
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request);
            if ((int)response.StatusCode != expected)
                throw new Exception($"{method} {path} as {id}: expected {expected}, got {(int)response.StatusCode}");
            count++;
            return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        // 1. Bootstrap requires valid secret and runs exactly once.
        await Send(HttpMethod.Post, "api/admin/authority/owner/bootstrap", 1, 403,
            new { targetStaffId = "BV-D001", validUntil = dayEnd, evidence = "Initial setup" }, secret: "wrong-secret-123456");
        await Send(HttpMethod.Post, "api/admin/authority/owner/bootstrap", 1, 403,
            new { targetStaffId = "BV-D008", validUntil = dayEnd, evidence = "Missing directory identity" }, secret: bootstrapSecret);
        await Send(HttpMethod.Post, "api/admin/authority/owner/bootstrap", 1, 403,
            new { targetStaffId = "BV-D002", validUntil = dayEnd, evidence = "Unit scope only" }, secret: bootstrapSecret);
        var bootResult = await Send(HttpMethod.Post, "api/admin/authority/owner/bootstrap", 1, 201,
            new { targetStaffId = "BV-D001", validUntil = dayEnd, evidence = "Initial hospital bootstrap" }, secret: bootstrapSecret);
        var owner1Grant = bootResult.GetProperty("id").GetGuid();
        var workflow = app.Services.GetRequiredService<IWorkflowStore>();
        var ledger = await app.Services.GetRequiredService<ScopedAuthority>().ReadAsync(default);
        using var upgraded = new ScopedAuthority(new ConfigurationBuilder().Build(), users, workflow, clock, enabled: true);
        if ((await upgraded.ResolveAsync(owner1Grant, ledger))?.Id != owner1Grant)
            throw new Exception("A verified 0.9.1 bootstrap Owner must remain active without a directory wildcard.");
        await Send(HttpMethod.Post, "api/admin/authority/owner/bootstrap", 1, 409,
            new { targetStaffId = "BV-D001", validUntil = dayEnd, evidence = "Second bootstrap" }, secret: bootstrapSecret);

        // 2. Owner appoints routine Administrator and TransferVerifier.
        var adminGrant = (await Send(HttpMethod.Post, "api/admin/authority/appointments", 1, 201, new
        {
            targetStaffId = "BV-D002", role = "Administrator", capabilities = "AppointOfficer, ManageAccounts",
            delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, owner1Grant)).GetProperty("id").GetGuid();
        await Send(HttpMethod.Post, "api/admin/authority/appointments", 1, 403, new
        {
            targetStaffId = "BV-D002", role = "TransferVerifier", capabilities = "VerifyOwnerTransfer",
            delegable = "None", scope = "*", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, owner1Grant);
        var verifierGrant = (await Send(HttpMethod.Post, "api/admin/authority/appointments", 1, 201, new
        {
            targetStaffId = "BV-D003", role = "TransferVerifier", capabilities = "VerifyOwnerTransfer",
            delegable = "None", scope = "*", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, owner1Grant)).GetProperty("id").GetGuid();

        // 3. Routine admin cannot propose transfer; Owner cannot self-transfer or self-verify.
        await Send(HttpMethod.Post, "api/admin/authority/owner/transfers", 2, 403,
            new { targetStaffId = "BV-D006", validUntil = dayEnd, reason = "Admin attempt" }, adminGrant);
        await Send(HttpMethod.Post, "api/admin/authority/owner/transfers", 1, 403,
            new { targetStaffId = "BV-D001", validUntil = dayEnd, reason = "Self transfer" }, owner1Grant);
        // Transfer targeting verifier himself (user 3) must reject self-verification!
        var conflictTransfer = (await Send(HttpMethod.Post, "api/admin/authority/owner/transfers", 1, 201,
            new { targetStaffId = "BV-D003", validUntil = dayEnd.AddMinutes(-5), reason = "Conflict test" }, owner1Grant)).GetProperty("id").GetGuid();
        await Send(HttpMethod.Post, $"api/admin/authority/owner/transfers/{conflictTransfer}/verify", 3, 403, appointment: verifierGrant);

        var transferId = (await Send(HttpMethod.Post, "api/admin/authority/owner/transfers", 1, 201,
            new { targetStaffId = "BV-D006", validUntil = dayEnd.AddMinutes(-5), reason = "Planned retirement" }, owner1Grant)).GetProperty("id").GetGuid();
        await Send(HttpMethod.Post, $"api/admin/authority/owner/transfers/{transferId}/verify", 1, 403, appointment: owner1Grant);
        await Send(HttpMethod.Post, $"api/admin/authority/owner/transfers/{transferId}/verify", 2, 403, appointment: adminGrant);
        var verified = await Send(HttpMethod.Post, $"api/admin/authority/owner/transfers/{transferId}/verify", 3, 200, appointment: verifierGrant);
        var owner6Grant = verified.GetProperty("appointmentId").GetGuid();

        // 4. Former Owner's privileged sessions are immediately revoked and old appointment cannot act even after re-login.
        await Send(HttpMethod.Get, "api/me", 1, 401);
        tokens[1] = Token(1);
        await Send(HttpMethod.Get, "api/me", 1, 200);
        await Send(HttpMethod.Post, "api/admin/authority/appointments", 1, 403, new
        {
            targetStaffId = "BV-D007", role = "Administrator", capabilities = "ManageAccounts",
            delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-10), kind = "Appointment"
        }, owner1Grant);

        // 5. Replacement Owner exercises authority.
        await Send(HttpMethod.Post, "api/admin/authority/appointments", 6, 201, new
        {
            targetStaffId = "BV-D007", role = "Administrator", capabilities = "ManageAccounts",
            delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-10), kind = "Appointment"
        }, owner6Grant);

        var audit = await app.Services.GetRequiredService<IWorkflowStore>().ReadAuthorityAuditAsync(default);
        if (!audit.Any(e => e.Action == "owner-bootstrap") || !audit.Any(e => e.Action == "owner-transfer-complete") ||
            !users.SecurityAudits.Any(a => a.Action == "owner-transfer-revoke-sessions" && a.TargetStaffId == "BV-D001"))
            throw new Exception("Owner bootstrap/transfer audit evidence missing.");
        Console.WriteLine($"Owner bootstrap & planned transfer checks: {count} HTTP checks passed.");
    }

    private static async Task RunRecoveryAsync(string directory)
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        for (int i = 1; i <= 8; i++)
            users.Users[i] = users.Users[99] with { UserId = i, StaffId = $"BV-D{i:000}", IsAdmin = false };
        var credentials = new MemoryAuthenticators(users);
        foreach (var id in users.Users.Keys) credentials.Records[id] = new("unused", Guid.NewGuid(), 0, null);
        var ownerRoot = Guid.NewGuid();
        var rec1Root = Guid.NewGuid();
        var rec2Root = Guid.NewGuid();
        var dayEnd = clock.Now.AddHours(6);
        var settings = new List<string>
        {
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Logging:LogLevel:Default=None",
            "--Logging:EventLog:LogLevel:Default=None",
            "--Clinical:Enabled=true", "--Clinical:Phase2:Enabled=true",
            "--Clinical:LocalStore=" + Path.Combine(directory, "clinical-rec"),
            "--Workflow:LocalPath=" + Path.Combine(directory, "rec.json"),
            "--ScopedAuthority:Enabled=true"
        };
        foreach (var (id, account, role) in new[]
        {
            (ownerRoot, 1, "Owner"), (rec1Root, 4, "RecoveryAuthority"), (rec2Root, 5, "RecoveryAuthority")
        })
        {
            var prefix = $"--ScopedAuthority:Roots:{id:N}:";
            settings.AddRange([prefix + "AccountId=" + account, prefix + "StaffId=" + users.Users[account].StaffId,
                prefix + "Role=" + role, prefix + "Scope=*",
                prefix + "ValidFrom=" + clock.Now.AddHours(-1).ToString("O"), prefix + "ValidUntil=" + dayEnd.ToString("O")]);
        }
        foreach (var (id, user) in users.Users)
        {
            // The two-person recovery decision establishes Owner authority without a unit entry.
            if (id == 8) continue;
            string prefix = $"--ScopedAuthority:People:{user.StaffId}:";
            settings.AddRange([prefix + "AccountId=" + id, prefix + "Scopes:0=*"]);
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

        var adminGrant = (await Send(HttpMethod.Post, "api/admin/authority/appointments", 1, 201, new
        {
            targetStaffId = "BV-D002", role = "Administrator", capabilities = "ManageAccounts",
            delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-1), kind = "Appointment"
        }, ownerRoot)).GetProperty("id").GetGuid();

        // Routine admin cannot initiate recovery; RecoveryAuthority cannot target self.
        await Send(HttpMethod.Post, "api/admin/authority/owner/recoveries", 2, 403,
            new { targetStaffId = "BV-D008", validUntil = dayEnd, reason = "Admin attempt" }, adminGrant);
        await Send(HttpMethod.Post, "api/admin/authority/owner/recoveries", 4, 403,
            new { targetStaffId = "BV-D004", validUntil = dayEnd, reason = "Self target" }, rec1Root);

        users.Users[1] = users.Users[1] with { ApprovalStatus = "SUSPENDED" };
        var status = await Send(HttpMethod.Get, "api/admin/authority/owner", 4, 200, appointment: rec1Root);
        if (status.GetProperty("activeOwner").ValueKind != JsonValueKind.Null)
            throw new Exception("Suspended root Owner reported active.");

        // Authority #1 proposes recovery -> single authority cannot complete alone!
        var staleRecoveryId = (await Send(HttpMethod.Post, "api/admin/authority/owner/recoveries", 4, 201,
            new { targetStaffId = "BV-D007", validUntil = dayEnd.AddMinutes(-5), reason = "Alternative successor" }, rec1Root))
            .GetProperty("id").GetGuid();
        var recoveryId = (await Send(HttpMethod.Post, "api/admin/authority/owner/recoveries", 4, 201,
            new { targetStaffId = "BV-D008", validUntil = dayEnd.AddMinutes(-5), reason = "Owner lost authenticator device" }, rec1Root))
            .GetProperty("id").GetGuid();
        await Send(HttpMethod.Post, $"api/admin/authority/owner/recoveries/{recoveryId}/approve", 4, 403, appointment: rec1Root);

        // Authority #2 completes 2-person recovery.
        var recovered = await Send(HttpMethod.Post, $"api/admin/authority/owner/recoveries/{recoveryId}/approve", 5, 200, appointment: rec2Root);
        var owner8Grant = recovered.GetProperty("appointmentId").GetGuid();
        await Send(HttpMethod.Post, $"api/admin/authority/owner/recoveries/{staleRecoveryId}/approve", 5, 409, appointment: rec2Root);

        // Restoring account approval cannot revive the former root or its sessions.
        users.Users[1] = users.Users[1] with { ApprovalStatus = "APPROVED" };
        await Send(HttpMethod.Get, "api/me", 1, 401);
        tokens[1] = Token(1);
        await Send(HttpMethod.Get, "api/admin/authority/appointments", 1, 403, appointment: ownerRoot);

        // New Owner operates normally.
        await Send(HttpMethod.Post, "api/admin/authority/appointments", 8, 201, new
        {
            targetStaffId = "BV-D003", role = "Administrator", capabilities = "ManageAccounts",
            delegable = "None", scope = "Imaging", validUntil = dayEnd.AddMinutes(-10), kind = "Appointment"
        }, owner8Grant);

        var store = app.Services.GetRequiredService<IWorkflowStore>();
        var transition = TransitionLedger.Empty();
        transition.PendingAccounts["BV-D008"] = new("BV-D008", 8, ["Identity verification"], true, clock.Now, "BV-D004");
        await store.ChangeAsync<TransitionLedger, bool>(TransitionEndpoints.StateKey, _ => (transition, true), default);
        var pendingStatus = await Send(HttpMethod.Get, "api/admin/authority/owner", 4, 200, appointment: rec1Root);
        if (pendingStatus.GetProperty("activeOwner").ValueKind != JsonValueKind.Null)
            throw new Exception("Pending-verification ledger Owner reported active.");

        var audit = await app.Services.GetRequiredService<IWorkflowStore>().ReadAuthorityAuditAsync(default);
        if (!audit.Any(e => e.Action == "owner-recovery-propose") || !audit.Any(e => e.Action == "owner-recovery-complete") ||
            !users.SecurityAudits.Any(a => a.Action == "owner-recovery-revoke-sessions" && a.TargetStaffId == "BV-D001"))
            throw new Exception("Owner recovery audit evidence missing.");
        Console.WriteLine($"Owner 2-person recovery checks: {count} HTTP checks passed.");
    }
}
