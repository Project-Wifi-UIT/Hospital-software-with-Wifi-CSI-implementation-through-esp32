// Thu luong mat khau, TOTP, ma khoi phuc va dang xuat qua API.
// Dung tai khoan gia va dong ho dieu khien duoc de thu het han va nhap sai.
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using HospitalApi;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using OtpNet;

// Bo kiem thu toan dien API dang ky, TOTP, phan quyen admin, rate limit va thu hoi token
internal static class AuthenticatorChecks
{
    // Dung host API trong bo nho va chay 61 kiem tra tu ma hoa secret den dang xuat va lockout
    public static async Task Run()
    {
        int count=0,requestNumber=0;
        void Check(bool condition,string label) { if(!condition)throw new Exception("FAIL: "+label); Console.WriteLine("PASS: "+label);count++; }
        AdminBoundaryChecks.Run();
        var clock=new MutableClock();
        var users=new MemoryRepository();
        var protector=new MfaSecretProtector(RandomNumberGenerator.GetBytes(32));
        var credentials=new MemoryAuthenticators(users);
        await AdminBoundaryChecks.CheckProductionComposition(users,clock,credentials,protector);
        await using var app=ApiHost.Build(["--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), "--Logging:LogLevel:Default=Warning",
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104"],users,clock,credentials,protector,
            services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                // Keep test errors visible without requiring Windows Event Log write access.
                services.AddLogging(logging => logging.ClearProviders().AddConsole());
            });
        app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();
        string address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var http=new HttpClient(new HttpClientHandler { UseProxy=false, AllowAutoRedirect=false })
            { BaseAddress=new Uri(address), Timeout=TimeSpan.FromSeconds(15) };
        async Task<(HttpStatusCode Status,ApiResult Result)> Post(string path,object body,string? token=null,string? ip=null)
        {
            using var req=new HttpRequestMessage(HttpMethod.Post,path) { Content=JsonContent.Create(body) };
            if(path.StartsWith("/api/admin/",StringComparison.Ordinal)) req.Headers.Add(PrivateSocketTestFilter.Header,"private");
            req.Headers.Add("X-Forwarded-For",ip??$"198.51.100.{Interlocked.Increment(ref requestNumber)%240+1}");
            if(token is not null)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
            using var response=await http.SendAsync(req);
            // Post doc phan hoi JSON khoa tai khoan, va xu ly rieng 429 khong co JSON.
            if(response.StatusCode==HttpStatusCode.TooManyRequests&&response.Content.Headers.ContentType?.MediaType!="application/json")
                return(response.StatusCode,new(false,"Rate limited"));
            if(response.Content.Headers.ContentType?.MediaType!="application/json")
                throw new Exception($"Expected JSON from POST {path}; received HTTP {(int)response.StatusCode}.");
            return(response.StatusCode,(await response.Content.ReadFromJsonAsync<ApiResult>())
                ?? throw new Exception($"Empty JSON from POST {path}; received HTTP {(int)response.StatusCode}."));
        }
        async Task<HttpStatusCode> Get(string path,string? token=null,bool privateSocket=true)
        {
            using var req=new HttpRequestMessage(HttpMethod.Get,path);
            if(privateSocket&&path.StartsWith("/api/admin/",StringComparison.Ordinal)) req.Headers.Add(PrivateSocketTestFilter.Header,"private");
            if(token is not null)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
            using var response=await http.SendAsync(req);return response.StatusCode;
        }
        // Helpers sinh ma TOTP 6 so va thuc hien luong dang nhap 2 buoc
        string Code(string secret)=>new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.Now.UtcDateTime);
        async Task<ApiResult> Login(string id,string password)
        {
            clock.Now=clock.Now.AddSeconds(31);
            var begin=(await Post("/api/auth/login",new LoginRequest(id,password))).Result;
            var user=(await users.FindAsync(id))!;var state=(await credentials.Get(user.UserId))!;
            return(await Post("/api/auth/otp/verify",new OtpRequest(begin.ChallengeId,Code(protector.Unprotect(state.ProtectedSecret,id)),begin.OtpPurpose))).Result;
        }
        string rfcSecret=Base32Encoding.ToString(System.Text.Encoding.ASCII.GetBytes("12345678901234567890"));
        Check(AuthenticatorCodes.Verify(rfcSecret,"287082",DateTimeOffset.FromUnixTimeSeconds(59),out var rfcStep)&&rfcStep==1,"RFC 6238 SHA1 vector and time step");
        Check(!AuthenticatorCodes.Verify(rfcSecret,"１２３４５６",clock.Now,out _),"Only six ASCII digits accepted");
        // Lech dong ho: chap nhan ma cua 2 buoc truoc (±60s), tu choi ma cu hon 2 buoc.
        string twoStepsAgo=new Totp(Base32Encoding.ToBytes(rfcSecret)).ComputeTotp(DateTimeOffset.FromUnixTimeSeconds(59).AddSeconds(-60).UtcDateTime);
        string threeStepsAgo=new Totp(Base32Encoding.ToBytes(rfcSecret)).ComputeTotp(DateTimeOffset.FromUnixTimeSeconds(59).AddSeconds(-90).UtcDateTime);
        Check(AuthenticatorCodes.Verify(rfcSecret,twoStepsAgo,DateTimeOffset.FromUnixTimeSeconds(59),out _),"Code from two steps ago accepted for clock drift");
        Check(!AuthenticatorCodes.Verify(rfcSecret,threeStepsAgo,DateTimeOffset.FromUnixTimeSeconds(59),out _),"Code from three steps ago rejected");
        string encrypted=protector.Protect(rfcSecret,"BV-A999");
        Check(encrypted!=rfcSecret&&protector.Unprotect(encrypted,"BV-A999")==rfcSecret,"Secret encrypted and decryptable with stable key");
        bool tamperRejected=false;try {protector.Unprotect(encrypted,"BV-T123");}catch(CryptographicException){tamperRejected=true;}
        Check(tamperRejected,"Encrypted secret bound to staff account");
        Check(await Get("/health")==HttpStatusCode.OK&&await Get("/api/me")==HttpStatusCode.Unauthorized,"Health public; profile protected");
        Check((await Post("/api/auth/otp/send",new OtpDeliveryRequest("x","x@gmail.com"))).Status==HttpStatusCode.Gone,"Email OTP cannot bypass authenticator");
        var bad=await Post("/api/auth/login",new LoginRequest("BV-A999","Wrong!987654"));
        var missing=await Post("/api/auth/login",new LoginRequest("BV-Z999","Wrong!987654"));
        Check(bad.Status==HttpStatusCode.Unauthorized&&bad.Result==missing.Result,"Unknown account and wrong password indistinguishable");
        // Kiem tra lien ket Authenticator cho admin, tieu huy token va chong replay
        var adminBegin=(await Post("/api/auth/login",new LoginRequest("BV-A999",MemoryRepository.AdminPassword))).Result;
        Check(adminBegin.OtpPurpose=="totp-setup-required"&&adminBegin.AuthenticatorSecret is null&&adminBegin.AccessToken is null,"Password alone cannot enroll or sign in");
        Check(!(await Post("/api/auth/authenticator/setup",new AuthenticatorSetupRequest(adminBegin.ChallengeId,new string('A',64)))).Result.Success,"Enrollment requires administrative token");
        string enrollmentToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        credentials.Tokens[99]=(AuthenticatorCodes.Hash(enrollmentToken),clock.Now.AddMinutes(15));
        var setup=(await Post("/api/auth/authenticator/setup",new AuthenticatorSetupRequest(adminBegin.ChallengeId,enrollmentToken))).Result;
        Check(setup.AuthenticatorSecret?.Length==32&&setup.AuthenticatorUri!.StartsWith("otpauth://totp/")&&setup.AccessToken is null,"Authorized setup yields local QR material, no session");
        var paired=(await Post("/api/auth/otp/verify",new OtpRequest(setup.ChallengeId,Code(setup.AuthenticatorSecret!),setup.OtpPurpose))).Result;
        Check(paired.Success&&paired.RecoveryCodes?.Count==10&&paired.AccessToken is null,"Enrollment requires valid code and returns recovery codes once");
        Check(!await credentials.HasEnrollment(99,AuthenticatorCodes.Hash(enrollmentToken),clock.Now),"Enrollment token consumed atomically");
        Check(!(await Post("/api/auth/otp/verify",new OtpRequest(setup.ChallengeId,Code(setup.AuthenticatorSecret!),setup.OtpPurpose))).Result.Success,"Setup challenge cannot be replayed");
        var sameStep=(await Post("/api/auth/login",new LoginRequest("BV-A999",MemoryRepository.AdminPassword))).Result;
        Check(!(await Post("/api/auth/otp/verify",new OtpRequest(sameStep.ChallengeId,Code(setup.AuthenticatorSecret!),sameStep.OtpPurpose))).Result.Success,"Enrollment code cannot be reused for login");
        var sessionLog = app.Services.GetRequiredService<SessionAudit>();
        Check(sessionLog.Read().Length == 0, "Enrollment and unsuccessful attempts do not log a completed sign-in");
        var adminLogin=await Login("BV-A999",MemoryRepository.AdminPassword);
        Check(sessionLog.Read() is [{ Patient: false, Login: true }], "Staff sign-in logged once after MFA");
        string adminToken=adminLogin.AccessToken!;
        Check(adminLogin.Success&&adminToken?.Split('.').Length==5,"Password plus TOTP issues an encrypted administrator session token");
        Check(await Get("/api/me",adminToken)==HttpStatusCode.OK,"Administrator session authenticates profile request");
        Check(await Get("/api/admin/pending",adminToken,privateSocket:false)==HttpStatusCode.NotFound,"Loopback conceals admin queue even with administrator token");
        Check(await Get("/api/admin/pending",privateSocket:false)==HttpStatusCode.NotFound,"Loopback conceals admin queue without authentication");
        Check(await Get("/api/admin/pending")==HttpStatusCode.Unauthorized,"Private socket still requires authentication");
        Check(await Get("/api/admin/pending",new string('0',64))==HttpStatusCode.Unauthorized,"Private socket rejects invalid bearer token");
        Check(await Get("/api/admin/pending",adminToken)==HttpStatusCode.OK,"Private socket and administrator session allow queue access");
        using(var spoof=new HttpRequestMessage(HttpMethod.Post,"/api/admin/users/1/decision"))
        {
            spoof.Headers.Authorization=new AuthenticationHeaderValue("Bearer",adminToken);
            spoof.Headers.Add("X-Forwarded-For","100.105.117.10");
            spoof.Content=JsonContent.Create(new DecisionRequest("APPROVED","Nurse"));
            using var denied=await http.SendAsync(spoof);
            Check(denied.StatusCode==HttpStatusCode.NotFound&&users.Audits==0,"Forwarded Tailscale address cannot bypass loopback boundary or write audit");
        }
        Check(adminLogin.AuthenticatorSecret is null&&adminLogin.RecoveryCodes is null,"Normal login never reveals secrets or recovery codes");
        // Kiem tra dang ky nhan vien, phan quyen duyet va gioi han chi duyet dung vai tro yeu cau
        var r=new Registration("BV-T123","Nguyễn Minh","tester@gmail.com","Cấp cứu","Nurse","0912345678","Secure!987654","Secure!987654",true);
        var register=(await Post("/api/auth/register",r)).Result;
        Check(register.OtpPurpose=="totp-registration"&&users.Users.Count==1,"Registration waits for authenticator proof before inserting account");
        string registrationCode=Code(register.AuthenticatorSecret!);
        Check(!(await Post("/api/auth/otp/verify",new OtpRequest(register.ChallengeId,registrationCode,"totp-login"))).Result.Success,"Registration proof cannot be used for login");
        var registered=(await Post("/api/auth/otp/verify",new OtpRequest(register.ChallengeId,registrationCode,register.OtpPurpose))).Result;
        Check(registered.Success&&users.Users[1].ApprovalStatus=="PENDING"&&!users.Users[1].IsAdmin,"Authenticator registration preserves administrator approval");
        Check(users.Users[1].PasswordHash!=r.Password&&credentials.Records[1].ProtectedSecret!=register.AuthenticatorSecret,"Passwords hashed and authenticator secret encrypted");
        Check((await Post("/api/auth/register",r)).Status==HttpStatusCode.BadRequest,"Duplicate registration rejected");
        var login=await Login(r.StaffId,r.Password);string token=login.AccessToken!;
        Check(login.Success&&token.Split('.').Length==5&&await Get("/api/me",token)==HttpStatusCode.OK,"Staff signs in without SMTP or email access");
        Check(await Get("/api/admin/pending",token)==HttpStatusCode.Forbidden,"Staff cannot access administrator queue");
        Check((await Post("/api/admin/users/1/decision",new DecisionRequest("APPROVED","Nurse"),token)).Status==HttpStatusCode.Forbidden,"Client cannot forge administrator identity");
        Check(users.Users[1].ApprovalStatus=="PENDING"&&users.Audits==0,"Denied staff decision leaves account and audit unchanged");
        Check((await Post("/api/admin/users/1/decision",new DecisionRequest("APPROVED","Admin"),adminToken)).Status==HttpStatusCode.BadRequest,"Approval cannot grant administrator role");
        Check(!(await Post("/api/admin/users/1/decision",new DecisionRequest("APPROVED","Doctor"),adminToken)).Result.Success,"Approval cannot grant an unrequested role");
        Check((await Post("/api/admin/users/1/decision",new DecisionRequest("APPROVED","Nurse"),adminToken)).Result.Success&&users.Audits==1,"Administrator approval remains audited");
        clock.Now=clock.Now.AddSeconds(31);
        var a=(await Post("/api/auth/login",new LoginRequest(r.StaffId,r.Password))).Result;
        var b=(await Post("/api/auth/login",new LoginRequest(r.StaffId,r.Password))).Result;
        string code=Code(register.AuthenticatorSecret!);
        var parallel=await Task.WhenAll(Post("/api/auth/otp/verify",new OtpRequest(a.ChallengeId,code,a.OtpPurpose)),Post("/api/auth/otp/verify",new OtpRequest(b.ChallengeId,code,b.OtpPurpose)));
        Check(parallel.Count(x=>x.Result.Success)==1,"One TOTP time step accepted across parallel challenges only once");
        // Kiem tra khoi phuc mat khau bang recovery code, thu hoi JWT cu va khoa sau 5 lan sai
        var recovery=(await Post("/api/auth/forgot-password",new RecoveryRequest(r.StaffId))).Result;
        var unknown=(await Post("/api/auth/forgot-password",new RecoveryRequest("BV-Z999"))).Result;
        Check(recovery.Message==unknown.Message&&recovery.ChallengeId?.Length==unknown.ChallengeId?.Length,"Recovery does not reveal account existence");
        Check(!(await Post("/api/auth/otp/verify",new OtpRequest(unknown.ChallengeId,registered.RecoveryCodes![0],unknown.OtpPurpose))).Result.Success,"Unknown account cannot use another account recovery code");
        Check(!(await Post("/api/auth/otp/verify",new OtpRequest(recovery.ChallengeId,code,recovery.OtpPurpose))).Result.Success,"Password reset requires recovery code, not ordinary TOTP");
        var grant=(await Post("/api/auth/otp/verify",new OtpRequest(recovery.ChallengeId,registered.RecoveryCodes![0],recovery.OtpPurpose))).Result;
        Check(grant.RecoveryToken is not null&&grant.AccessToken is null&&await Get("/api/me",grant.RecoveryToken)==HttpStatusCode.Unauthorized,"Recovery grants only password reset");
        var repeated=(await Post("/api/auth/forgot-password",new RecoveryRequest(r.StaffId))).Result;
        Check(!(await Post("/api/auth/otp/verify",new OtpRequest(repeated.ChallengeId,registered.RecoveryCodes[0],repeated.OtpPurpose))).Result.Success,"Recovery code cannot be reused across challenges");
        Check(!(await Post("/api/auth/reset-password",new PasswordResetRequest(grant.RecoveryToken,"weak","weak"))).Result.Success,"Weak reset password rejected without consuming grant");
        const string newPassword="Renewed!987654";
        Check((await Post("/api/auth/reset-password",new PasswordResetRequest(grant.RecoveryToken,newPassword,newPassword))).Result.Success,"Recovery code permits password reset without email");
        Check(await Get("/api/me",token)==HttpStatusCode.Unauthorized,"Password reset revokes previous sessions");
        Check(!(await Post("/api/auth/reset-password",new PasswordResetRequest(grant.RecoveryToken,newPassword,newPassword))).Result.Success,"Reset grant single-use");
        Check((await Post("/api/auth/login",new LoginRequest(r.StaffId,r.Password))).Status==HttpStatusCode.Unauthorized,"Old password rejected");
        Check((await Login(r.StaffId,newPassword)).Success,"Valid login resets both failure counters");
        // wrong trong moi vong duoc Check doi chieu hanh vi sai mat khau theo ca hai dinh danh.
        for(int i=0;i<5;i++)
        {
            var wrong=await Post("/api/auth/login",new LoginRequest(i%2==0?r.StaffId:r.Email,"Wrong!987654"));
            Check(i<4 ? wrong.Status==HttpStatusCode.Unauthorized : wrong.Status==HttpStatusCode.TooManyRequests&&wrong.Result.BlockedUntil>clock.Now,
                $"Incorrect password {i+1} shares one counter across login aliases");
        }
        // passwordLocked duoc Check dung de xac nhan mat khau dung khong vuot qua khoa.
        var passwordLocked=await Post("/api/auth/login",new LoginRequest(r.Email,newPassword));
        Check(passwordLocked.Status==HttpStatusCode.TooManyRequests&&passwordLocked.Result.ChallengeId is null,"Correct password cannot bypass lock");
        clock.Now=clock.Now.AddMinutes(5);
        // attempts giu challenge de Post gui cac lan thu TOTP va kiem tra het han.
        var attempts=(await Post("/api/auth/login",new LoginRequest(r.StaffId,newPassword))).Result;
        Check(attempts.ChallengeId is not null,"Password lock expires after five minutes");
        for(int i=0;i<5;i++)
        {
            var wrong=await Post("/api/auth/otp/verify",new OtpRequest(attempts.ChallengeId,"0000000",attempts.OtpPurpose));
            Check(i<4 ? wrong.Status==HttpStatusCode.BadRequest : wrong.Status==HttpStatusCode.TooManyRequests&&wrong.Result.BlockedUntil>clock.Now,
                $"Incorrect TOTP {i+1} is limited by the server");
        }
        Check(credentials.Records[1].LockedUntil>clock.Now,"Five failures persistently lock the account");
        Check((await Post("/api/auth/otp/verify",new OtpRequest(attempts.ChallengeId,Code(register.AuthenticatorSecret!),attempts.OtpPurpose))).Status==HttpStatusCode.TooManyRequests,
            "Correct TOTP cannot bypass the exhausted challenge");
        // locked duoc Check dung de xac nhan khong cap challenge moi khi MFA bi khoa.
        var locked=await Post("/api/auth/login",new LoginRequest(r.StaffId,newPassword));
        Check(locked.Status==HttpStatusCode.TooManyRequests&&locked.Result.ChallengeId is null,"New challenges cannot bypass account lock");
        clock.Now=clock.Now.AddMinutes(6);
        Check(!(await Post("/api/auth/otp/verify",new OtpRequest(attempts.ChallengeId,Code(register.AuthenticatorSecret!),attempts.OtpPurpose))).Result.Success,"Challenges expire after five minutes");
        Check((await Login(r.StaffId,newPassword)).Success,"Account works after lock expires");
        // Kiem tra client WinForms goi API dang nhap, doc profile, dang xuat va rate limit 429
        using var client=new HospitalApiClient(address);
        // Nhan ket noi chi hien thanh cong khi endpoint health tra dung trang thai.
        Check(await client.CheckServerAsync(),"Desktop connection check recognizes healthy API");
        using(var wrongPathClient=new HospitalApiClient(address.TrimEnd('/')+"/missing-api"))
            Check(!await wrongPathClient.CheckServerAsync(),"Desktop connection check rejects unavailable health endpoint");
        clock.Now=clock.Now.AddSeconds(31);
        var clientStart=await client.LoginAsync(r.StaffId,newPassword);
        Check(!clientStart.Success&&clientStart.OtpPurpose=="totp-login"&&clientStart.DeliveryTicket is null,"Desktop client recognizes authenticator challenge");
        Check((await client.VerifyOtpAsync(clientStart.ChallengeId!,Code(register.AuthenticatorSecret!),clientStart.OtpPurpose!)).Success,"Desktop client completes authenticator login");
        Check((await client.GetProfileAsync())?.ApprovalStatus=="APPROVED","Desktop client reads profile after MFA");
        await client.LogoutAsync();
        bool loggedOutProfileDenied=false;
        try { await client.GetProfileAsync(); }
        catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.Unauthorized)
        { loggedOutProfileDenied=true; }
        Check(loggedOutProfileDenied,"Desktop profile returns 401 after logout");
        // Capture a separate session so client-side token clearing cannot hide
        // a server that acknowledges logout without actually revoking the token.
        var logoutSession=await Login(r.StaffId,newPassword);
        string logoutToken=logoutSession.AccessToken!;
        Check(logoutSession.Success&&logoutToken?.Split('.').Length==5&&await Get("/api/me",logoutToken)==HttpStatusCode.OK,
            "Captured logout token authenticates profile before revocation");
        var logoutResponse=await Post("/api/auth/logout",new {},logoutToken);
        Check(sessionLog.Read().First() is { Patient: false, Login: false }, "Explicit staff logout recorded");
        Check(logoutResponse.Status==HttpStatusCode.OK&&logoutResponse.Result.Success,"Server acknowledges authenticated logout");
        Check(await Get("/api/me",logoutToken)==HttpStatusCode.Unauthorized,"Server rejects the same bearer token after logout");
        var active=await Login(r.StaffId,newPassword);
        credentials.Records.Remove(1);
        Check(await Get("/api/me",active.AccessToken)==HttpStatusCode.Unauthorized,"Administrative MFA reset revokes existing sessions");
        var bootstrap=(await Post("/api/auth/login",new LoginRequest(r.StaffId,newPassword))).Result;
        credentials.Tokens[1]=(AuthenticatorCodes.Hash(enrollmentToken),clock.Now.AddSeconds(-1));
        Check(!(await Post("/api/auth/authenticator/setup",new AuthenticatorSetupRequest(bootstrap.ChallengeId,enrollmentToken))).Result.Success,"Expired administrative enrollment token rejected");
        users.ThrowReads=true;Check(await Get("/api/me",adminToken)==HttpStatusCode.ServiceUnavailable,"Database outage fails closed");users.ThrowReads=false;
        for(int i=0;i<13;i++)
        {
            var response=await Post("/api/auth/login",new LoginRequest("",""),ip:"203.0.113.44");
            if(i==12)Check((int)response.Status==429,"Authentication rate limit enforced");
        }
        Console.WriteLine($"{count} authenticator/API checks passed.");await app.StopAsync();
    }
}

// Kho du lieu TOTP/ma khoi phuc trong bo nho dung cho AuthenticatorChecks
internal sealed class MemoryAuthenticators(MemoryRepository users):IAuthenticatorRepository
{
    public readonly Dictionary<int,AuthenticatorCredential> Records=new();
    public readonly Dictionary<int,(string Hash,DateTimeOffset Expiry)> Tokens=new();
    private readonly Dictionary<int,HashSet<string>> codes=new();
    private readonly Dictionary<int,int> failures=new();
    private readonly object gate=new();
    public Task<AuthenticatorCredential?> Get(int id){lock(gate)return Task.FromResult(Records.GetValueOrDefault(id));}
    public Task<bool> HasEnrollment(int id,string hash,DateTimeOffset now){lock(gate)return Task.FromResult(Tokens.TryGetValue(id,out var t)&&t.Hash==hash&&t.Expiry>now);}
    private void Put(int id,string secret,long step,string[] hashes){Records[id]=new(secret,Guid.NewGuid(),step,null);codes[id]=hashes.ToHashSet();failures[id]=0;}
    public Task<bool> Enable(int id,string expected,string tokenHash,string secret,long step,string[] hashes,DateTimeOffset now)
    {
        lock(gate){if(!Tokens.TryGetValue(id,out var t)||t.Hash!=tokenHash||t.Expiry<=now||users.Users[id].PasswordHash!=expected)return Task.FromResult(false);Tokens.Remove(id);Put(id,secret,step,hashes);return Task.FromResult(true);}
    }
    public async Task Register(Registration r,string salt,string hash,string secret,long step,string[] hashes){await users.AddAsync(r,salt,hash);lock(gate)Put(1,secret,step,hashes);}
    public Task<bool> UseTotp(int id,Guid version,long step,DateTimeOffset now)
    {
        lock(gate){if(!Records.TryGetValue(id,out var c)||c.Id!=version||c.LastStep>=step||c.LockedUntil>now)return Task.FromResult(false);Records[id]=c with {LastStep=step,LockedUntil=null};failures[id]=0;return Task.FromResult(true);}
    }
    public Task<bool> UseRecovery(int id,Guid version,string hash,DateTimeOffset now)
    {
        lock(gate){if(!Records.TryGetValue(id,out var c)||c.Id!=version||c.LockedUntil>now||!codes[id].Remove(hash))return Task.FromResult(false);Records[id]=c with {LockedUntil=null};failures[id]=0;return Task.FromResult(true);}
    }
    public Task Failed(int id,DateTimeOffset now)
    {
        lock(gate){var c=Records[id];if(c.LockedUntil<=now)failures[id]=0;failures[id]=failures.GetValueOrDefault(id)+1;Records[id]=c with {LockedUntil=failures[id]>=5?now.AddMinutes(5):null};return Task.CompletedTask;}
    }
}
