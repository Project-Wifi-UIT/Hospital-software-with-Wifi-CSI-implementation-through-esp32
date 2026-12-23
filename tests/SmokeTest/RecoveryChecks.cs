using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Threading.Channels;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using OtpNet;

internal static class RecoveryChecks
{
    private sealed class Mail : IRecoveryMail
    {
        public bool Ready => true;
        internal readonly Channel<(string Address,string Code,bool Patient)> Messages =
            Channel.CreateUnbounded<(string,string,bool)>();
        public Task Send(string email, string code, bool patient, CancellationToken ct) =>
            Messages.Writer.WriteAsync((email,code,patient),ct).AsTask();
        internal Task<(string Address,string Code,bool Patient)> Next() =>
            Messages.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(4));
    }

    internal static async Task Run()
    {
        string dir = Directory.CreateTempSubdirectory("recovery-checks-").FullName;
        try { await RunCore(dir); }
        finally { Directory.Delete(dir,true); }
    }

    private static async Task RunCore(string dir)
    {
        int checks = 0, sequence = 0;
        void Check(bool ok,string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
            checks++;
        }
        var clock = new MutableClock();
        var users = new MemoryRepository();
        users.Users[1] = users.Users[99] with { StaffId="BV-T123", FullName="Test Nurse",
            UserId=1, IsAdmin=false, ApprovedRole="Nurse", Email="worker@gmail.com" };
        var credentials = new MemoryAuthenticators(users);
        var protector = new MfaSecretProtector(RandomNumberGenerator.GetBytes(32));
        var secret = Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
        foreach (var (id,u) in users.Users)
            credentials.Records[id] = new(protector.Protect(secret,u.StaffId), Guid.NewGuid(), -1, null);
        var authId=credentials.Records[1].Id;
        var mail = new Mail();
        var owner = Guid.NewGuid();
        var root = $"--ScopedAuthority:Roots:{owner:N}:";
        await using var app = ApiHost.Build([
            "--HOSPITAL_JWT_KEY="+Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Logging:LogLevel:Default=Warning","--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104",
            "--PatientAssistant:Enabled=true","--Recovery:Patients:BN-202601=patient@gmail.com",
            "--Recovery:PatientDataDirectory="+dir,"--Workflow:LocalPath="+Path.Combine(dir,"ledger.json"),
            "--ScopedAuthority:Enabled=true",root+"AccountId=99",root+"StaffId=BV-A999",root+"Role=Owner",
            root+"Scope=*",root+"ValidFrom="+clock.Now.AddHours(-1).ToString("O"),root+"ValidUntil="+clock.Now.AddDays(1).ToString("O"),
            "--ScopedAuthority:People:BV-A999:AccountId=99","--ScopedAuthority:People:BV-A999:Scopes:0=*",
            "--ScopedAuthority:People:BV-T123:AccountId=1","--ScopedAuthority:People:BV-T123:Scopes:0=*"
        ],users,clock,credentials,protector,s =>
        {
            s.AddSingleton<IStartupFilter,PrivateSocketTestFilter>();
            s.AddSingleton<IRecoveryMail>(mail);
        });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy=false }) { BaseAddress=new Uri(app.Urls.Single()) };
        async Task<HttpResponseMessage> Call(string url,object? body=null,string? token=null,bool appointment=true)
        {
            using var request = new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,url);
            if (body != null) request.Content = JsonContent.Create(body);
            if (token != null)
            {
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                request.Headers.Add(PrivateSocketTestFilter.Header,"private");
                if (appointment) request.Headers.Add("X-Authority-Appointment",owner.ToString("N"));
            }
            request.Headers.Add("X-Forwarded-For","198.51.100."+(++sequence));
            return await http.SendAsync(request);
        }
        async Task<ApiResult> Post(string url,object body)
        {
            using var res = await Call(url,body);
            return await res.Content.ReadFromJsonAsync<ApiResult>() ?? throw new Exception(url);
        }
        string Session(int id)=>app.Services.GetRequiredService<SessionStore>().Create(users.Users[id].StaffId,
            AuthenticatorService.SessionVersion(users.Users[id],credentials.Records[id]))!.Value.Token;
        string admin=Session(99), worker=Session(1);
        const string p="/api/patient/auth/recovery/", s="/api/auth/recovery/", dashboard="/api/admin/users/recovery";
        var patientSessions=app.Services.GetRequiredService<PatientSessionStore>();
        var old=patientSessions.Create("BN-202601")!.Value.Token;
        var other=patientSessions.Create("BN-202602")!.Value.Token;
        var decoy=await Post(p+"send",new RecoveryRequest("unknown@gmail.com"));
        var request=await Post(p+"send",new RecoveryRequest("patient@gmail.com"));
        var message=await mail.Next();
        Check(decoy.Message==request.Message && decoy.ChallengeId?.Length==64 && message.Patient &&
            message.Address=="patient@gmail.com" && !mail.Messages.Reader.TryPeek(out _),"patient mailbox binding and uniform response");
        var proof=new OtpRequest(request.ChallengeId,message.Code,null);
        Check(!(await Post(s+"verify",proof)).Success,"patient OTP cannot authorize staff");
        var grant=await Post(p+"verify",proof);
        Check(grant.RecoveryToken!=null && !(await Post(p+"verify",proof)).Success,"single use patient OTP");
        const string next="Phoenix!704926";
        var reset=new PasswordResetRequest(grant.RecoveryToken,next,next);
        Check(!(await Post(p+"reset",reset with {Password="bad",Confirmation="bad"})).Success,"password policy");
        Check(!(await Post("/api/auth/reset-password",reset)).Success,"patient grant rejected for staff");
        Check((await Post(p+"reset",reset)).Success && !(await Post(p+"reset",reset)).Success,"patient reset once");
        Check(patientSessions.Find(old)==null && patientSessions.Find(other)!=null,"only target patient sessions revoked");
        var reopened=new PatientPortalStore(clock,new PatientPasswords(app.Services.GetRequiredService<IConfiguration>()));
        Check(reopened.Login("BN-202601",next).Success && !File.ReadAllText(Path.Combine(dir,"patient-passwords.json")).Contains(next),
            "restart preserves salted password");
        Check((await Call(dashboard)).StatusCode==HttpStatusCode.NotFound,"public dashboard hidden");
        Check((await Call(dashboard,null,worker)).StatusCode==HttpStatusCode.Forbidden,"staff cannot approve");
        Check((await Call(dashboard,null,admin,false)).StatusCode==HttpStatusCode.Forbidden,"missing appointment");
        async Task<ResetReview[]> List()=> (await (await Call(dashboard,null,admin)).Content.ReadFromJsonAsync<ResetReview[]>())!;
        var staff=new RecoveryRequest("BV-T123");
        async Task<ApiResult> SendStaff()
        {
            var req=await Post(s+"send",staff);
            var email=await mail.Next();
            Check(email.Address=="worker@gmail.com" && !email.Patient,"registered staff mailbox");
            Check((await List()).Length==0,"no request before verification");
            return await Post(s+"verify",new OtpRequest(req.ChallengeId,email.Code,null));
        }
        var pending=await SendStaff();
        var ticket=new ResendRequest(pending.DeliveryTicket);
        Check(pending.RecoveryToken==null && !(await Post(s+"claim",ticket)).Success,"pending cannot reset");
        var row=(await List()).Single();
        Check((await Call(dashboard+"/"+row.Id,new ResetDecision(false),admin)).IsSuccessStatusCode &&
            !(await Post(s+"claim",ticket)).Success,"denial final");
        clock.Now=clock.Now.AddMinutes(2);
        pending=await SendStaff();
        row=(await List()).Single();
        ticket=new(pending.DeliveryTicket);
        Check((await Call(dashboard+"/"+row.Id,new ResetDecision(true),admin)).IsSuccessStatusCode,"scoped approval");
        Check(!(await Post(s+"claim",new ResendRequest(row.Id.ToString("N")))).Success,"public review id cannot claim");
        var approved=await Post(s+"claim",ticket);
        Check(approved.RecoveryToken!=null && approved.AccessToken==null && !(await Post(s+"claim",ticket)).Success,"claim once, no login");
        Check((await Post("/api/auth/reset-password",reset with {RecoveryToken=approved.RecoveryToken})).Success &&
            app.Services.GetRequiredService<SessionStore>().Find(worker)==null,"staff reset revokes sessions");
        var start=await Post(s+"authenticator",staff);
        string code=new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.Now.UtcDateTime);
        var auth=new OtpRequest(start.ChallengeId,code,start.OtpPurpose);
        var direct=await Post("/api/auth/otp/verify",auth);
        Check(direct.RecoveryToken!=null && direct.AccessToken==null && (await List()).Length==0,"TOTP skips admin, reset only");
        var second=await Post(s+"authenticator",staff);
        Check(!(await Post("/api/auth/otp/verify",auth with {ChallengeId=second.ChallengeId})).Success,"reject reused TOTP step");
        clock.Now=clock.Now.AddMinutes(6);
        Check(!(await Post("/api/auth/reset-password",reset with {RecoveryToken=direct.RecoveryToken})).Success,"expired reset");
        start=await Post(s+"authenticator",staff);
        direct=await Post("/api/auth/otp/verify",new OtpRequest(start.ChallengeId,
            new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.Now.UtcDateTime),start.OtpPurpose));
        const string changed="Cobalt!508467";
        Check((await Post("/api/auth/reset-password", new PasswordResetRequest(direct.RecoveryToken,changed,changed))).Success,
            "fresh TOTP completes reset directly");
        Check(credentials.Records[1].Id==authId,"MFA remains paired");
        pending=await SendStaff();
        row=(await List()).Single();
        Check((await Call(dashboard+"/"+row.Id,new ResetDecision(true),admin)).IsSuccessStatusCode,"fresh approval");
        users.Users[1]=users.Users[1] with { TokenVersion=users.Users[1].TokenVersion+1 };
        Check(!(await Post(s+"claim",new ResendRequest(pending.DeliveryTicket))).Success,"version change invalidates approval");
        var send=new RecoveryRequest("patient@gmail.com");
        var first=await Post(p+"send",send);
        var firstCode=await mail.Next();
        await Post(p+"send",send);
        clock.Now=clock.Now.AddSeconds(61);
        var fresh=await Post(p+"send",send);
        var freshCode=await mail.Next();
        Check(!mail.Messages.Reader.TryPeek(out _) && !(await Post(p+"verify",new OtpRequest(first.ChallengeId,firstCode.Code,null))).Success,
            "resend cooldown and previous OTP invalidation");
        for(int i=0;i<5;i++) await Post(p+"verify",new OtpRequest(fresh.ChallengeId,"invalid",null));
        Check(!(await Post(p+"verify",new OtpRequest(fresh.ChallengeId,freshCode.Code,null))).Success,"OTP attempt budget");
        clock.Now=clock.Now.AddSeconds(61);
        var expiring=await Post(p+"send",send);
        var last=await mail.Next();
        clock.Now=clock.Now.AddMinutes(5);
        Check(!(await Post(p+"verify",new OtpRequest(expiring.ChallengeId,last.Code,null))).Success,"OTP expires at five minutes");
        await app.StopAsync();
        Console.WriteLine($"Recovery checks passed: {checks}");
    }
}
