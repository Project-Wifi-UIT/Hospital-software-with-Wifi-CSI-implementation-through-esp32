using System.Collections.Concurrent;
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
var inbox = new TestInbox();
var clock = new MutableClock();
await using var app = ApiHost.Build(["--Logging:LogLevel:Default=Warning"], repository, clock, inbox);
app.Urls.Add("http://127.0.0.1:0");
await app.StartAsync();
var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var http = new HttpClient { BaseAddress = new Uri(address) };
int count = 0, requestNumber = 0;
void Check(bool success, string label) { if (!success) throw new Exception("FAIL: " + label); Console.WriteLine("PASS: " + label); count++; }
async Task<(HttpStatusCode Status, ApiResult Result)> Post(string path, object body, string? token = null)
{
    using var req = new HttpRequestMessage(HttpMethod.Post,path) { Content=JsonContent.Create(body) };
    req.Headers.Add("X-Forwarded-For","198.51.100."+ (++requestNumber % 200 + 1));
    if (token is not null) req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
    using var response=await http.SendAsync(req);
    return (response.StatusCode,(await response.Content.ReadFromJsonAsync<ApiResult>())!);
}
async Task<HttpStatusCode> Get(string path,string? token=null)
{
    using var req=new HttpRequestMessage(HttpMethod.Get,path);
    if(token is not null) req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
    using var response=await http.SendAsync(req); return response.StatusCode;
}
async Task<string> GetBody(string path)
{
    using var response=await http.GetAsync(path);
    return await response.Content.ReadAsStringAsync();
}
async Task<ApiResult> Send(ApiResult start,string email)
{
    var r=await Post("/api/auth/otp/send",new OtpDeliveryRequest(start.DeliveryTicket,email));
    if(r.Status!=HttpStatusCode.OK || r.Result.ChallengeId is null) throw new Exception("OTP send failed: "+r.Result.Message);
    return r.Result;
}
async Task<ApiResult> Login(string id,string password,string email)
{
    var begin=(await Post("/api/auth/login",new LoginRequest(id,password))).Result;
    var previous=inbox.Latest("login",email);
    var challenge=await Send(begin,email);
    string code=await inbox.Wait("login",email,previous);
    return (await Post("/api/auth/otp/verify",new OtpRequest(challenge.ChallengeId,code,"login"))).Result;
}
Check(await Get("/health")==HttpStatusCode.OK,"Health endpoint works");
var statusPage=await GetBody("/");
Check(statusPage.Contains("Online and responding") && statusPage.Contains("Show online status") &&
    statusPage.Contains("API is online and responding.") && statusPage.Contains("Technical health check") &&
    statusPage.Contains("prototype service status page"),"Root status page has an online notification and discreet health link");
Check(await Get("/api/me")==HttpStatusCode.Unauthorized,"Profile requires authentication");
var r=new Registration("BV-T123","Nguyễn Minh","tester@hospitalX.vn","Cấp cứu","Nurse","0912345678","Secure!987654","Secure!987654",true);
var begin=(await Post("/api/auth/register",r)).Result;
Check(begin.DeliveryTicket is not null && begin.AccessToken is null && repository.Users.Count==1,"Registration waits for email OTP before creating an account");
Check((await Post("/api/auth/otp/send",new OtpDeliveryRequest(begin.DeliveryTicket,"attacker@gmail.com"))).Status==HttpStatusCode.BadRequest,"Registration OTP cannot be redirected to another address");
var registrationChallenge=await Send(begin,r.Email);
var registrationCode=await inbox.Wait("registration",r.Email);
Check(!System.Text.Json.JsonSerializer.Serialize(registrationChallenge).Contains(registrationCode),"OTP code is never included in API response");
string wrong=((int.Parse(registrationCode)+1)%1000000).ToString("D6");
Check((await Post("/api/auth/otp/verify",new OtpRequest(registrationChallenge.ChallengeId,wrong,"registration"))).Status==HttpStatusCode.BadRequest,"Incorrect OTP is rejected");
Check((await Post("/api/auth/otp/verify",new OtpRequest(registrationChallenge.ChallengeId,registrationCode,"registration"))).Status==HttpStatusCode.Created,"Correct OTP creates the pending registration");
Check(repository.Users[1].ApprovalStatus=="PENDING" && !repository.Users[1].IsAdmin,"Email verification does not grant roles or admin");
Check(repository.Users[1].PasswordHash!=r.Password && repository.Users[1].Salt.Length>0,"Registration stores a salted password hash");
Check((await Post("/api/auth/otp/verify",new OtpRequest(registrationChallenge.ChallengeId,registrationCode,"registration"))).Status==HttpStatusCode.BadRequest,"Registration OTP cannot be replayed");
Check((await Post("/api/auth/register",r)).Status==HttpStatusCode.BadRequest,"Duplicate account is rejected");
Check((await Post("/api/auth/register",new {staffId=(string?)null,fullName=(string?)null,email=(string?)null,phone=(string?)null,password=(string?)null})).Status==HttpStatusCode.BadRequest,"Null registration fields are safely rejected");
var bad=await Post("/api/auth/login",new LoginRequest(r.StaffId,"Wrong!987654"));
var unknown=await Post("/api/auth/login",new LoginRequest("BV-Z999","Wrong!987654"));
Check(bad.Status==HttpStatusCode.Unauthorized && bad.Result==unknown.Result,"Wrong password and unknown account use the same error");
var loginBegin=(await Post("/api/auth/login",new LoginRequest(r.StaffId,r.Password))).Result;
Check(loginBegin.AccessToken is null && loginBegin.User is null && repository.Users[1].LastLogin is null,"Password alone issues no session and does not update last login");
Check((await Post("/api/auth/otp/send",new OtpDeliveryRequest(loginBegin.DeliveryTicket,"attacker@gmail.com"))).Status==HttpStatusCode.BadRequest,"Login delivery form must use the stored account email");
var loginChallenge=await Send(loginBegin,r.Email);
var loginCode=await inbox.Wait("login",r.Email);
Check((await Post("/api/auth/otp/verify",new OtpRequest(loginChallenge.ChallengeId,loginCode,"recovery"))).Status==HttpStatusCode.BadRequest,"Login OTP cannot be used as a recovery OTP");
var login=(await Post("/api/auth/otp/verify",new OtpRequest(loginChallenge.ChallengeId,loginCode,"login"))).Result;
string token=login.AccessToken!;
Check(login.Success && token.Length==64 && repository.Users[1].LastLogin is not null,"Password plus OTP creates a session and updates login time");
string publicProfile=System.Text.Json.JsonSerializer.Serialize(login);
Check(!publicProfile.Contains("PasswordHash")&&!publicProfile.Contains("Salt"),"Public login response excludes password hash and salt");
Check(await Get("/api/me",token)==HttpStatusCode.OK,"OTP-authenticated employee can read own profile");
Check(await Get("/api/admin/pending",token)==HttpStatusCode.Forbidden,"OTP-authenticated staff cannot read admin queue");
Check((await Post("/api/admin/users/1/decision",new {decision="APPROVED",approvedRole="Nurse",isAdmin=true},token)).Status==HttpStatusCode.Forbidden,"Client cannot forge admin identity");
var adminLogin=await Login("BV-A999",MemoryRepository.AdminPassword,"admin@hospitalX.vn");
string adminToken=adminLogin.AccessToken!;
Check(await Get("/api/admin/pending",adminToken)==HttpStatusCode.OK,"Admin requires OTP and can read pending queue");
Check((await Post("/api/admin/users/1/decision",new DecisionRequest("APPROVED","Admin"),adminToken)).Status==HttpStatusCode.BadRequest,"Admin role cannot be granted by approval");
Check(!(await Post("/api/admin/users/1/decision",new DecisionRequest("APPROVED","Doctor"),adminToken)).Result.Success,"An unrequested role cannot be granted");
Check((await Post("/api/admin/users/1/decision",new DecisionRequest("APPROVED","Nurse"),adminToken)).Result.Success && repository.Audits==1,"Admin manually approves the requested role with audit");
repository.Users[99]=repository.Users[99] with {IsAdmin=false};
Check(await Get("/api/admin/pending",adminToken)==HttpStatusCode.Forbidden,"Removing admin flag revokes existing admin authority");
var recovery=(await Post("/api/auth/forgot-password",new RecoveryRequest(r.StaffId))).Result;
var missing=(await Post("/api/auth/forgot-password",new RecoveryRequest("BV-Z999"))).Result;
Check(recovery.Success==missing.Success && recovery.Message==missing.Message && recovery.DeliveryTicket?.Length==missing.DeliveryTicket?.Length,"Recovery request does not reveal account existence");
int emailsBefore=inbox.Count;
var decoy=await Send(missing,"missing@gmail.com");
Check(inbox.Count==emailsBefore,"Unknown account does not cause a real email send");
Check((await Post("/api/auth/otp/verify",new OtpRequest(decoy.ChallengeId,"000000","recovery"))).Status==HttpStatusCode.BadRequest,"Decoy recovery cannot grant password reset");
var recoveryChallenge=await Send(recovery,r.Email);
string recoveryCode=await inbox.Wait("recovery",r.Email);
var verified=(await Post("/api/auth/otp/verify",new OtpRequest(recoveryChallenge.ChallengeId,recoveryCode,"recovery"))).Result;
Check(verified.RecoveryToken is not null && verified.AccessToken is null,"Recovery OTP grants only password reset, not login");
Check(await Get("/api/me",verified.RecoveryToken)==HttpStatusCode.Unauthorized,"Reset token cannot be used as a session");
Check((await Post("/api/auth/reset-password",new PasswordResetRequest(verified.RecoveryToken,"weak","weak"))).Status==HttpStatusCode.BadRequest,"Weak reset password is rejected without consuming the reset grant");
string newPassword="Renewed!987654";
Check((await Post("/api/auth/reset-password",new PasswordResetRequest(verified.RecoveryToken,newPassword,newPassword))).Result.Success,"Verified recovery changes the password");
Check(await Get("/api/me",token)==HttpStatusCode.Unauthorized,"Password reset revokes previous sessions");
Check((await Post("/api/auth/reset-password",new PasswordResetRequest(verified.RecoveryToken,newPassword,newPassword))).Status==HttpStatusCode.BadRequest,"Reset grant cannot be replayed");
Check((await Post("/api/auth/login",new LoginRequest(r.StaffId,r.Password))).Status==HttpStatusCode.Unauthorized,"Old password no longer authenticates");
clock.Now=clock.Now.AddSeconds(61);
using var client=new HospitalApiClient(address);
var clientBegin=await client.LoginAsync(r.StaffId,newPassword);
Check(!clientBegin.Success && clientBegin.DeliveryTicket is not null,"WinForms API client recognizes the email delivery step");
var prior=inbox.Latest("login",r.Email);
var clientSend=await client.SendOtpAsync(clientBegin.DeliveryTicket!,r.Email);
Check(clientSend.ChallengeId is not null&&!clientSend.Success,"WinForms API client recognizes OTP entry step");
var clientCode=await inbox.Wait("login",r.Email,prior);
Check((await client.VerifyOtpAsync(clientSend.ChallengeId!,clientCode,"login")).Success,"WinForms API client completes password plus OTP login");
Check((await client.GetProfileAsync())?.ApprovalStatus=="APPROVED","Client reads approved profile after OTP");
Check((await client.LoadPendingAsync(repository.Users[1] with {IsAdmin=true})).Error is not null,"Client-side admin flag cannot bypass server");
await client.LogoutAsync();
Check((await client.LoadPendingAsync(repository.Users[99])).Users is null,"Client logout clears and revokes its session");
repository.ThrowReads=true;
Check(await Get("/api/me",adminToken)==HttpStatusCode.ServiceUnavailable,"Database outage is a safe 503");
repository.ThrowReads=false;
inbox.Configured=false;
Check((await Post("/api/auth/login",new LoginRequest(r.StaffId,newPassword))).Status==HttpStatusCode.ServiceUnavailable,"Missing SMTP fails closed instead of bypassing OTP");
inbox.Configured=true;
var unitClock=new MutableClock();var otpStore=new OtpStore(unitClock);
var payload=new OtpPayload("login",r.Email,r.StaffId,"v1");
var issue=otpStore.Issue(payload,r.Email)!;
Check(otpStore.Issue(payload,r.Email) is null,"OTP resend cooldown is enforced");
unitClock.Now=unitClock.Now.AddSeconds(61);
var replacement=otpStore.Issue(payload,r.Email,issue.Id)!;
Check(otpStore.Consume(issue.Id,issue.Code,"login") is null,"Resend invalidates the previous challenge");
string unitWrong=((int.Parse(replacement.Code)+1)%1000000).ToString("D6");
for(int i=0;i<5;i++) otpStore.Consume(replacement.Id,unitWrong,"login");
Check(otpStore.Consume(replacement.Id,replacement.Code,"login") is null,"Five wrong attempts invalidate the challenge");
unitClock.Now=unitClock.Now.AddSeconds(61);var expiring=otpStore.Issue(payload,r.Email)!;
unitClock.Now=unitClock.Now.AddMinutes(6);
Check(otpStore.Consume(expiring.Id,expiring.Code,"login") is null,"OTP expires after five minutes");
var expiredDelivery=otpStore.CreateDeliveryTicket(payload);var expiredReset=otpStore.CreateRecoveryGrant(payload);
unitClock.Now=unitClock.Now.AddMinutes(6);
Check(otpStore.DeliveryTicket(expiredDelivery) is null&&otpStore.RecoveryGrant(expiredReset) is null,"Delivery and reset grants expire");
var sessions=new SessionStore(unitClock);var s=sessions.Create(r.StaffId)!;
unitClock.Now=unitClock.Now.AddHours(9);
Check(sessions.Find(s.Value.Token) is null,"Session expiry remains enforced");
for(int i=0;i<13;i++)
{
    using var req=new HttpRequestMessage(HttpMethod.Post,"/api/auth/login") {Content=JsonContent.Create(new LoginRequest("",""))};
    req.Headers.Add("X-Forwarded-For","203.0.113.44");
    using var response=await http.SendAsync(req);
    if(i==12) Check((int)response.StatusCode==429,"Authentication rate limiting remains enforced");
}
Console.WriteLine($"{count} OTP/API checks passed.");
await app.StopAsync();

sealed class MutableClock:TimeProvider {public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
sealed class TestInbox:IOtpEmailSender
{
    public bool Configured=true;public bool IsConfigured=>Configured;
    private readonly ConcurrentDictionary<string,string> codes=new();
    public int Count;
    public string? Latest(string purpose,string email)=>codes.GetValueOrDefault(purpose+":"+email.ToLowerInvariant());
    public Task SendAsync(string email,string purpose,string code,CancellationToken ct){codes[purpose+":"+email.ToLowerInvariant()]=code;Interlocked.Increment(ref Count);return Task.CompletedTask;}
    public async Task<string> Wait(string purpose,string email,string? previous=null)
    {
        for(int i=0;i<100;i++){var code=Latest(purpose,email);if(code is not null && code!=previous)return code;await Task.Delay(20);}
        throw new Exception("Test email did not arrive.");
    }
}
sealed class MemoryRepository:IUserRepository
{
    public const string AdminPassword="Network!123456";
    public readonly Dictionary<int,User> Users=new();public int Audits;public bool ThrowReads;
    public MemoryRepository(){var h=PasswordHasher.Create(AdminPassword);Users[99]=new(99,"BV-A999","Test Administrator","admin@hospitalX.vn","CNTT","Doctor","0912345678",true,DateTime.Now,null,h.Salt,h.Hash,true,"APPROVED","Doctor");}
    public Task<bool> ExistsAsync(string id,string email)=>Task.FromResult(Users.Values.Any(x=>x.StaffId==id||x.Email==email));
    public Task AddAsync(Registration r,string salt,string hash){if(Users.Values.Any(x=>x.StaffId==r.StaffId||x.Email==r.Email))throw new DuplicateUserException();Users[1]=new(1,r.StaffId,r.FullName,r.Email,r.Department,r.RequestedRole,r.Phone,r.Consent,DateTime.Now,null,salt,hash);return Task.CompletedTask;}
    public Task<User?> FindAsync(string id){if(ThrowReads)throw new IOException("Sensitive details");return Task.FromResult(Users.Values.FirstOrDefault(x=>x.StaffId==id||x.Email==id));}
    public Task<DateTime> UpdateLastLoginAsync(int id){Users[id]=Users[id] with {LastLogin=DateTime.Now};return Task.FromResult(Users[id].LastLogin!.Value);}
    public Task<IReadOnlyList<User>> GetPendingUsersAsync()=>Task.FromResult<IReadOnlyList<User>>(Users.Values.Where(x=>!x.IsAdmin&&x.ApprovalStatus=="PENDING").ToArray());
    public Task<bool> DecideRequestAsync(int id,int admin,string decision,string? role){if(!Users[admin].IsAdmin||!Users.TryGetValue(id,out var u)||u.IsAdmin||u.ApprovalStatus!="PENDING"||decision=="APPROVED"&&u.RequestedRole!=role)return Task.FromResult(false);Users[id]=u with {ApprovalStatus=decision,ApprovedRole=decision=="APPROVED"?role:null};Audits++;return Task.FromResult(true);}
    public Task<bool> ResetPasswordAsync(int id,string expected,string salt,string hash){if(!Users.TryGetValue(id,out var u)||u.PasswordHash!=expected)return Task.FromResult(false);Users[id]=u with {Salt=salt,PasswordHash=hash};return Task.FromResult(true);}
}
