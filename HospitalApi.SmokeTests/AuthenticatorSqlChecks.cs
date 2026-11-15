// Thu luu TOTP va ma khoi phuc tren SQL Server thu rieng.
// Chi nhan database co ten bat dau bang HospitalMfaTest_.
using System.Security.Cryptography;
using HospitalApi;
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;
using Microsoft.Data.SqlClient;
using OtpNet;

// Kiem thu TOTP, chong replay song song, khoa tai khoan va doi mat khau tren SQL Server thu
internal static class AuthenticatorSqlChecks
{
    // Thuc thi cac buoc dang ky, xac thuc dong thoi, dung ma khoi phuc va reset mat khau qua stored procedure
    public static async Task Run()
    {
        string connection=Environment.GetEnvironmentVariable("HOSPITAL_TEST_DB_CONNECTION")??throw new InvalidOperationException("Test connection missing");
        string admin=Environment.GetEnvironmentVariable("HOSPITAL_TEST_ADMIN_CONNECTION")??throw new InvalidOperationException("Test admin connection missing");
        var builder=new SqlConnectionStringBuilder(connection);
        if(!builder.InitialCatalog.StartsWith("HospitalMfaTest_",StringComparison.Ordinal))throw new InvalidOperationException("Only disposable test databases allowed");
        int count=0;
        void Check(bool ok,string message){if(!ok)throw new Exception("SQL CHECK FAILED: "+message);Console.WriteLine("PASS: "+message);count++;}
        var users=new UserRepository(()=>connection);var credentials=new SqlAuthenticatorRepository(()=>connection);
        var clock=new MutableClock();var protector=new MfaSecretProtector(RandomNumberGenerator.GetBytes(32));
        var challenges=new AuthenticatorChallenges(clock);var sessions=new SessionStore(clock,new HospitalApi.JwtTokenManager(RandomNumberGenerator.GetBytes(32),clock));
        var service=new AuthenticatorService(users,credentials,new AuthService(users),challenges,protector,sessions,clock);
        Check(await credentials.IsConfigured(),"Migration available to restricted application login");
        var registration=new Registration("BV-S123","SQL Test","sqltest@gmail.com","CNTT","Nurse","0912345678","Secure!987654","Secure!987654",true);
        var start=(await service.Register(registration)).Item1;
        string secret=start.AuthenticatorSecret!;
        string Code()=>new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.Now.UtcDateTime);
        var paired=(await service.Verify(new(start.ChallengeId,Code(),start.OtpPurpose))).Item1;
        var user=(await users.FindAsync(registration.StaffId))!;
        Check(paired.Success&&paired.RecoveryCodes?.Count==10&&await credentials.Get(user.UserId) is not null,"Registration and credential committed together on SQL Server");
        clock.Now=clock.Now.AddSeconds(31);
        var first=(await service.Login(new(registration.StaffId,registration.Password))).Item1;
        var second=(await service.Login(new(registration.StaffId,registration.Password))).Item1;
        string code=Code();
        var concurrent=await Task.WhenAll(service.Verify(new(first.ChallengeId,code,first.OtpPurpose)),service.Verify(new(second.ChallengeId,code,second.OtpPurpose)));
        Check(concurrent.Count(x=>x.Item1.Success)==1,"SQL atomically rejects TOTP replay across concurrent requests");
        var state=(await credentials.Get(user.UserId))!;
        Check(!await new SqlAuthenticatorRepository(()=>connection).UseTotp(user.UserId,state.Id,state.LastStep,clock.Now),"Replay protection persists across repository restarts");
        string recovery=AuthenticatorCodes.RecoveryHash(paired.RecoveryCodes![0])!;
        var recoveryRace=await Task.WhenAll(credentials.UseRecovery(user.UserId,state.Id,recovery,clock.Now),credentials.UseRecovery(user.UserId,state.Id,recovery,clock.Now));
        Check(recoveryRace.Count(x=>x)==1,"SQL atomically consumes recovery code once");
        for(int i=0;i<5;i++)await credentials.Failed(user.UserId,clock.Now);
        Check((await credentials.Get(user.UserId))!.LockedUntil>clock.Now,"Account lock stored in SQL Server");
        Check(!await credentials.UseRecovery(user.UserId,state.Id,AuthenticatorCodes.RecoveryHash(paired.RecoveryCodes[1])!,clock.Now),"Recovery cannot bypass active SQL account lock");
        clock.Now=clock.Now.AddMinutes(6);
        await credentials.Failed(user.UserId,clock.Now);
        Check((await credentials.Get(user.UserId))!.LockedUntil is null,"Expired SQL lock resets failure window");
        string setupToken=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using(var c=new SqlConnection(admin))
        {
            await c.OpenAsync();
            using var cmd=new SqlCommand("DELETE dbo.AuthenticatorCredentials WHERE UserId=@id; INSERT dbo.AuthenticatorEnrollment(UserId,TokenHash,ExpiresAt) VALUES(@id,@hash,@expiry);",c);
            cmd.Parameters.AddWithValue("@id",user.UserId);cmd.Parameters.AddWithValue("@hash",AuthenticatorCodes.Hash(setupToken));cmd.Parameters.AddWithValue("@expiry",clock.Now.AddMinutes(15).UtcDateTime);await cmd.ExecuteNonQueryAsync();
        }
        var begin=(await service.Login(new(user.StaffId,registration.Password))).Item1;
        var setup=(await service.Setup(new(begin.ChallengeId,setupToken))).Item1;
        var confirmed=(await service.Verify(new(setup.ChallengeId,new Totp(Base32Encoding.ToBytes(setup.AuthenticatorSecret!)).ComputeTotp(clock.Now.UtcDateTime),setup.OtpPurpose))).Item1;
        Check(confirmed.Success&&!await credentials.HasEnrollment(user.UserId,AuthenticatorCodes.Hash(setupToken),clock.Now),"SQL enrollment token consumed with new encrypted credential");
        var recoveryStart=(await service.Recovery(new(user.StaffId))).Item1;
        var grant=(await service.Verify(new(recoveryStart.ChallengeId,confirmed.RecoveryCodes![0],recoveryStart.OtpPurpose))).Item1;
        var reset=(await service.Reset(new(grant.RecoveryToken,"Renewed!987654","Renewed!987654"))).Item1;
        Check(reset.Success&&PasswordHasher.Verify("Renewed!987654",(await users.FindAsync(user.StaffId))!.Salt,(await users.FindAsync(user.StaffId))!.PasswordHash),"Restricted SQL login resets password through stored procedure");
        Console.WriteLine($"{count} SQL Server authenticator checks passed.");
    }
}
