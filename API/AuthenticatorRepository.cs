// Luu ma xac thuc, ma khoi phuc va so lan nhap sai vao SQL Server.
// Dung giao dich de hai yeu cau cung luc khong dung lai cung mot ma.
using System.Data;
using HospitalUsers.Data;
using HospitalUsers.Models;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

// Thong tin khoa xac thuc TOTP da ma hoa va trang thai khoa tam cua tai khoan.
public sealed record AuthenticatorCredential(string ProtectedSecret, Guid Id, long LastStep, DateTimeOffset? LockedUntil);
// Giao dien kho luu tru MFA, tach rieng SQL Server voi kho gia khi kiem thu.
public interface IAuthenticatorRepository
{
    Task<AuthenticatorCredential?> Get(int userId);
    Task<bool> HasEnrollment(int userId, string tokenHash, DateTimeOffset now);
    Task<bool> Enable(int userId, string expectedPasswordHash, string tokenHash, string secret, long step, string[] recoveryHashes, DateTimeOffset now);
    Task Register(Registration registration, string salt, string passwordHash, string secret, long step, string[] recoveryHashes);
    Task<bool> UseTotp(int userId, Guid credentialId, long step, DateTimeOffset now);
    Task<bool> UseRecovery(int userId, Guid credentialId, string hash, DateTimeOffset now);
    Task Failed(int userId, DateTimeOffset now);
}

// Cai dat kho luu tru MFA tren SQL Server, dung giao dich va khoa dong de chong dung lai ma.
public sealed class SqlAuthenticatorRepository(Func<string> connectionString) : IAuthenticatorRepository
{
    private SqlConnection Connection() => new(connectionString());
    private static SqlCommand Cmd(SqlConnection c, string text, SqlTransaction? tx = null, params (string, object)[] values)
    {
        var cmd = new SqlCommand(text, c, tx) { CommandTimeout = 15 };
        foreach (var (key,value) in values) cmd.Parameters.AddWithValue(key,value);
        return cmd;
    }
    // Kiem tra cac bang MFA da ton tai va tai khoan ung dung co quyen cap nhat hay chua.
    public async Task<bool> IsConfigured()
    {
        await using var c = Connection(); await c.OpenAsync();
        using var cmd = Cmd(c,"SELECT CASE WHEN OBJECT_ID(N'dbo.AuthenticatorCredentials',N'U') IS NOT NULL AND OBJECT_ID(N'dbo.AuthenticatorEnrollment',N'U') IS NOT NULL AND OBJECT_ID(N'dbo.AuthenticatorRecoveryCodes',N'U') IS NOT NULL AND HAS_PERMS_BY_NAME(N'dbo.AuthenticatorCredentials',N'OBJECT',N'UPDATE')=1 THEN 1 ELSE 0 END");
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 1;
    }
    // Doc khoa bi mat da ma hoa, step cuoi cung va thoi diem het khoa tam cua nguoi dung.
    public async Task<AuthenticatorCredential?> Get(int userId)
    {
        await using var c=Connection(); await c.OpenAsync();
        using var cmd=Cmd(c,"SELECT ProtectedSecret,CredentialId,LastStep,LockedUntil FROM dbo.AuthenticatorCredentials WHERE UserId=@id",null,("@id",userId));
        await using var r=await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? new(r.GetString(0),r.GetGuid(1),r.GetInt64(2),r.IsDBNull(3)?null:new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(3),DateTimeKind.Utc))) : null;
    }
    // Kiem tra ma kich hoat TOTP do quan tri cap con hieu luc hay khong.
    public async Task<bool> HasEnrollment(int id,string hash,DateTimeOffset now)
    {
        await using var c=Connection(); await c.OpenAsync();
        using var cmd=Cmd(c,"SELECT COUNT(*) FROM dbo.AuthenticatorEnrollment WHERE UserId=@id AND TokenHash=@hash AND ExpiresAt>@now",null,("@id",id),("@hash",hash),("@now",now.UtcDateTime));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync())==1;
    }
    // Chen khoa TOTP moi, ghi nhat ky ENROLLED va luu 10 ban bam ma khoi phuc trong giao dich.
    private static async Task InsertCredential(SqlConnection c,SqlTransaction tx,int id,string secret,long step,string[] hashes)
    {
        using(var cmd=Cmd(c,"INSERT dbo.AuthenticatorCredentials(UserId,ProtectedSecret,CredentialId,LastStep) VALUES(@id,@secret,@version,@step); INSERT dbo.AuthenticatorAudit(UserId,Action) VALUES(@id,'ENROLLED');",tx,("@id",id),("@secret",secret),("@version",Guid.NewGuid()),("@step",step))) await cmd.ExecuteNonQueryAsync();
        foreach(string hash in hashes)
        {
            using var cmd=Cmd(c,"INSERT dbo.AuthenticatorRecoveryCodes(UserId,CodeHash) VALUES(@id,@hash)",tx,("@id",id),("@hash",hash)); await cmd.ExecuteNonQueryAsync();
        }
    }
    // Kich hoat hoac doi TOTP cho tai khoan da co: xoa token kich hoat va khoa cu mot cach nguyen tu.
    public async Task<bool> Enable(int id,string expected,string tokenHash,string secret,long step,string[] hashes,DateTimeOffset now)
    {
        await using var c=Connection(); await c.OpenAsync(); await using var tx=(SqlTransaction)await c.BeginTransactionAsync(IsolationLevel.Serializable);
        using(var cmd=Cmd(c,"SELECT COUNT(*) FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@id AND MatKhauBam=@expected",tx,("@id",id),("@expected",expected)))
            if(Convert.ToInt32(await cmd.ExecuteScalarAsync())!=1) return false;
        using(var cmd=Cmd(c,"DELETE dbo.AuthenticatorEnrollment WHERE UserId=@id AND TokenHash=@hash AND ExpiresAt>@now",tx,("@id",id),("@hash",tokenHash),("@now",now.UtcDateTime)))
            if(await cmd.ExecuteNonQueryAsync()!=1) return false;
        using(var cmd=Cmd(c,"DELETE dbo.AuthenticatorCredentials WHERE UserId=@id",tx,("@id",id))) await cmd.ExecuteNonQueryAsync();
        await InsertCredential(c,tx,id,secret,step,hashes); await tx.CommitAsync(); return true;
    }
    // Tao tai khoan moi kem khoa TOTP va ma khoi phuc trong cung giao dich; trung ma/email thi nem loi.
    public async Task Register(Registration r,string salt,string hash,string secret,long step,string[] hashes)
    {
        await using var c=Connection(); await c.OpenAsync(); await using var tx=(SqlTransaction)await c.BeginTransactionAsync();
        using var cmd=Cmd(c,"""
            INSERT dbo.Users(TenDangNhap,MatKhauBam,Salt,HoTen,Email,KhoaPhong,VaiTroDeNghi,SoDienThoai,DongYBaoMat)
            OUTPUT INSERTED.UserId VALUES(@staff,@hash,@salt,@name,@email,@department,@role,@phone,@consent)
            """,tx,("@staff",r.StaffId),("@hash",hash),("@salt",salt),("@name",r.FullName),("@email",r.Email),("@department",(object?)r.Department??DBNull.Value),("@role",(object?)r.RequestedRole??DBNull.Value),("@phone",r.Phone),("@consent",r.Consent));
        try
        {
            int id=Convert.ToInt32(await cmd.ExecuteScalarAsync());
            await InsertCredential(c,tx,id,secret,step,hashes); await tx.CommitAsync();
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627) { throw new DuplicateUserException(); }
    }
    // Cap nhat LastStep bang dieu kien LastStep<@step de ngan hai yeu cau dung chung mot ma TOTP.
    public async Task<bool> UseTotp(int id,Guid version,long step,DateTimeOffset now)
    {
        await using var c=Connection(); await c.OpenAsync();
        using var cmd=Cmd(c,"UPDATE dbo.AuthenticatorCredentials SET LastStep=@step,FailedAttempts=0,LockedUntil=NULL WHERE UserId=@id AND CredentialId=@version AND LastStep<@step AND (LockedUntil IS NULL OR LockedUntil<=@now)",null,("@id",id),("@version",version),("@step",step),("@now",now.UtcDateTime));
        return await cmd.ExecuteNonQueryAsync()==1;
    }
    // Tieu thu mot ma khoi phuc (xoa khoi bang) va ghi nhat ky RECOVERY_CODE_USED trong giao dich.
    public async Task<bool> UseRecovery(int id,Guid version,string hash,DateTimeOffset now)
    {
        await using var c=Connection(); await c.OpenAsync(); await using var tx=(SqlTransaction)await c.BeginTransactionAsync();
        using(var cmd=Cmd(c,"SELECT COUNT(*) FROM dbo.AuthenticatorCredentials WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@id AND CredentialId=@version AND (LockedUntil IS NULL OR LockedUntil<=@now)",tx,("@id",id),("@version",version),("@now",now.UtcDateTime)))
            if(Convert.ToInt32(await cmd.ExecuteScalarAsync())!=1) return false;
        using(var cmd=Cmd(c,"DELETE dbo.AuthenticatorRecoveryCodes WHERE UserId=@id AND CodeHash=@hash",tx,("@id",id),("@hash",hash)))
            if(await cmd.ExecuteNonQueryAsync()!=1) return false;
        using(var cmd=Cmd(c,"UPDATE dbo.AuthenticatorCredentials SET FailedAttempts=0,LockedUntil=NULL WHERE UserId=@id; INSERT dbo.AuthenticatorAudit(UserId,Action) VALUES(@id,'RECOVERY_CODE_USED');",tx,("@id",id))) await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync(); return true;
    }
    // Tang so lan nhap sai TOTP/khoi phuc; sai tu 5 lan tro len se khoa tam tai khoan 5 phut.
    public async Task Failed(int id,DateTimeOffset now)
    {
        await using var c=Connection(); await c.OpenAsync();
        using var cmd=Cmd(c,"""
            UPDATE dbo.AuthenticatorCredentials
            SET FailedAttempts=CASE WHEN LockedUntil<=@now THEN 1 ELSE FailedAttempts+1 END,
            LockedUntil=CASE WHEN LockedUntil>@now THEN LockedUntil WHEN LockedUntil<=@now THEN NULL WHEN FailedAttempts>=4 THEN DATEADD(minute,5,@now) ELSE NULL END
            WHERE UserId=@id
            """,null,("@id",id),("@now",now.UtcDateTime));
        await cmd.ExecuteNonQueryAsync();
    }
}
