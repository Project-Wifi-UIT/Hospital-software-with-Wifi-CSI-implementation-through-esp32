using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HospitalApi;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

var repository = new MemoryRepository();
await using var app = ApiHost.Build(["--Logging:LogLevel:Default=Warning"], repository);
app.Urls.Add("http://127.0.0.1:0");
await app.StartAsync();
var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var http = new HttpClient { BaseAddress = new Uri(address) };
int count = 0;
void Check(bool condition, string description)
{
    if (!condition) throw new Exception("FAIL: " + description);
    Console.WriteLine("PASS: " + description); count++;
}
async Task<(HttpStatusCode Status, string Body, ApiResult? Result)> Post(string path, object body, string? token = null)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
    if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    using var response = await http.SendAsync(request);
    string text = await response.Content.ReadAsStringAsync();
    return (response.StatusCode, text, await response.Content.ReadFromJsonAsync<ApiResult>());
}
async Task<HttpStatusCode> GetStatus(string path, string? token = null)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, path);
    if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    using var response = await http.SendAsync(request);
    return response.StatusCode;
}
Check(await GetStatus("/health") == HttpStatusCode.OK, "Health route responds");
Check(await GetStatus("/api/me") == HttpStatusCode.Unauthorized, "Profile requires a session");
Check(await GetStatus("/api/admin/pending", new string('A', 64)) == HttpStatusCode.Unauthorized, "Forged token is rejected");
var registration = new Registration("BV-T123", "Nguyễn Minh", "tester@hospitalX.vn", "Cấp cứu", "Nurse", "0912345678", "Secure!987654", "Secure!987654", true);
var created = await Post("/api/auth/register", registration);
Check(created.Status == HttpStatusCode.Created && created.Result?.Success == true, "HTTP registration succeeds");
Check(repository.Users[1].PasswordHash != registration.Password && repository.Users[1].Salt.Length > 0, "Server hashes passwords before storing");
Check((await Post("/api/auth/register", registration)).Result?.Success == false, "Duplicate registration is rejected");
var nullInput = await Post("/api/auth/register", new { staffId = (string?)null, fullName = (string?)null, email = (string?)null, phone = (string?)null, password = (string?)null });
Check(nullInput.Status == HttpStatusCode.BadRequest && nullInput.Result?.Errors?.Count > 0, "Null JSON fields become validation errors");
var bad = await Post("/api/auth/login", new LoginRequest("BV-T123", "Wrong!987654"));
var unknown = await Post("/api/auth/login", new LoginRequest("BV-Z999", "Wrong!987654"));
Check(bad.Status == HttpStatusCode.Unauthorized && bad.Body == unknown.Body, "Wrong password and unknown account have identical responses");
var login = await Post("/api/auth/login", new LoginRequest(registration.StaffId, registration.Password));
string token = login.Result!.AccessToken!;
Check(login.Result.Success && token.Length == 64 && login.Result.ExpiresAt > DateTimeOffset.UtcNow, "Login issues an expiring random session token");
Check(!login.Body.Contains("salt", StringComparison.OrdinalIgnoreCase) && !login.Body.Contains("passwordHash", StringComparison.OrdinalIgnoreCase), "Public profile has no salt or password hash properties");
Check(await GetStatus("/api/me", token) == HttpStatusCode.OK, "Session grants access to own profile");
Check(await GetStatus("/api/admin/pending", token) == HttpStatusCode.Forbidden, "Staff cannot read admin queue");
var forgedAdmin = await Post("/api/admin/users/1/decision", new { decision = "APPROVED", approvedRole = "Nurse", isAdmin = true, adminUserId = 99 }, token);
Check(forgedAdmin.Status == HttpStatusCode.Forbidden, "Client cannot forge admin identity in the request body");
var adminLogin = await Post("/api/auth/login", new LoginRequest("BV-A999", MemoryRepository.AdminPassword));
string adminToken = adminLogin.Result!.AccessToken!;
Check(await GetStatus("/api/admin/pending", adminToken) == HttpStatusCode.OK, "Actual database admin can read pending queue");
Check((await Post("/api/admin/users/1/decision", new DecisionRequest("APPROVED", "Admin"), adminToken)).Status == HttpStatusCode.BadRequest, "Admin role cannot be granted through approval endpoint");
Check((await Post("/api/admin/users/1/decision", new DecisionRequest("APPROVED", "Doctor"), adminToken)).Result?.Success == false, "Unrequested role cannot be approved");
Check((await Post("/api/admin/users/1/decision", new DecisionRequest("APPROVED", "Nurse"), adminToken)).Result?.Success == true && repository.Audits == 1, "Requested role is approved with an audit entry");
repository.Users[99] = repository.Users[99] with { IsAdmin = false };
Check(await GetStatus("/api/admin/pending", adminToken) == HttpStatusCode.Forbidden, "Admin revocation takes effect on an existing session");
await Post("/api/auth/logout", new { }, token);
Check(await GetStatus("/api/me", token) == HttpStatusCode.Unauthorized, "Logout revokes the bearer session");
using var client = new HospitalApiClient(address);
Check((await client.LoginAsync(registration.StaffId, registration.Password)).Success, "WinForms API client logs in through actual HTTP server");
Check((await client.GetProfileAsync())?.ApprovalStatus == "APPROVED", "WinForms API client reads live profile");
Check((await client.LoadPendingAsync(repository.Users[1] with { IsAdmin = true })).Error is not null, "Client-supplied admin flag cannot bypass server authorization");
await client.LogoutAsync();
Check((await client.LoadPendingAsync(repository.Users[99])).Users is null, "Client clears its session on logout");
repository.ThrowReads = true;
Check(await GetStatus("/api/me", adminToken) == HttpStatusCode.ServiceUnavailable, "Database outage is returned as a safe 503");
repository.ThrowReads = false;
for (int i = 0; i < 13; i++)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new LoginRequest("", "")) };
    request.Headers.Add("X-Forwarded-For", "203.0.113.44");
    using var response = await http.SendAsync(request);
    if (i == 12) Check((int)response.StatusCode == 429, "Repeated authentication requests are rate limited");
}
var clock = new MutableClock();
var store = new SessionStore(clock);
var session = store.Create("BV-T123")!.Value;
clock.Now = clock.Now.AddHours(9);
Check(store.Find(session.Token) is null, "Expired sessions are rejected");
Console.WriteLine($"{count} API checks passed.");
await app.StopAsync();

sealed class MutableClock : TimeProvider
{
    public DateTimeOffset Now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}
sealed class MemoryRepository : IUserRepository
{
    public const string AdminPassword = "Network!123456";
    public readonly Dictionary<int, User> Users = new();
    public int Audits;
    public bool ThrowReads;
    public MemoryRepository()
    {
        var h = PasswordHasher.Create(AdminPassword);
        Users[99] = new(99, "BV-A999", "Test Administrator", "admin@hospitalX.vn", "CNTT", "Doctor", "0912345678", true,
            DateTime.Now, null, h.Salt, h.Hash, true, "APPROVED", "Doctor");
    }
    public Task<bool> ExistsAsync(string staffId, string email) => Task.FromResult(Users.Values.Any(x => x.StaffId == staffId || x.Email == email));
    public Task AddAsync(Registration r, string salt, string hash)
    {
        Users[1] = new(1, r.StaffId, r.FullName, r.Email, r.Department, r.RequestedRole, r.Phone, r.Consent, DateTime.Now, null, salt, hash);
        return Task.CompletedTask;
    }
    public Task<User?> FindAsync(string identifier)
    {
        if (ThrowReads) throw new IOException("Sensitive connection information MUST NOT be returned.");
        return Task.FromResult(Users.Values.FirstOrDefault(x => x.StaffId == identifier || x.Email == identifier));
    }
    public Task<DateTime> UpdateLastLoginAsync(int id) { Users[id] = Users[id] with { LastLogin = DateTime.Now }; return Task.FromResult(Users[id].LastLogin!.Value); }
    public Task<IReadOnlyList<User>> GetPendingUsersAsync() => Task.FromResult<IReadOnlyList<User>>(Users.Values.Where(x => !x.IsAdmin && x.ApprovalStatus == "PENDING").ToArray());
    public Task<bool> DecideRequestAsync(int id, int admin, string decision, string? role)
    {
        if (!Users[admin].IsAdmin || !Users.TryGetValue(id, out var user) || user.IsAdmin || user.ApprovalStatus != "PENDING" || (decision == "APPROVED" && user.RequestedRole != role)) return Task.FromResult(false);
        Users[id] = user with { ApprovalStatus = decision, ApprovedRole = decision == "APPROVED" ? role : null };
        Audits++; return Task.FromResult(true);
    }
}
