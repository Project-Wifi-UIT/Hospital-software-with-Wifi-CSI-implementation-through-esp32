// Thuc hien thay doi tai khoan va luu, doc CSI trong SQL Server.
// Ghi du lieu cung nhat ky; gap loi thi huy giao dich de tranh luu mot nua.
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using HospitalUsers.Models;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

// Tach cho luu du lieu khoi duong dan API de co the kiem thu bang du lieu gia.
public enum IngestResult { Created, Duplicate, Conflict }
public interface IOperationsRepository
{
    Task<bool> ChangeAccount(string actor, string target, string action, string? room);
    Task<IngestResult> Ingest(CsiUpload input);
    Task<IReadOnlyList<CsiRecord>?> ReadRoom(string actor, string room, int limit);
}

// Moi thay doi va nhat ky duoc luu chung: loi giua chung thi huy ca hai.
public sealed class SqlOperationsRepository(Func<string> connectionString) : IOperationsRepository
{
    private static SqlCommand Cmd(SqlConnection c, SqlTransaction tx, string sql, params (string, object)[] values)
    {
        var cmd = new SqlCommand(sql, c, tx) { CommandTimeout = 15 };
        foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }
    // Ghi mot dong nhat ky bao mat trong cung giao dich voi thay doi nghiep vu.
    private static async Task Audit(SqlConnection c, SqlTransaction tx, string actor, string target, string action)
    {
        using var cmd = Cmd(c, tx, "INSERT dbo.SecurityAuditLogs(Actor,Target,Action) VALUES(@actor,@target,@action)", ("@actor", actor), ("@target", target), ("@action", action));
        await cmd.ExecuteNonQueryAsync();
    }
    // Cap nhat trang thai, phong quan ly va tang TokenVersion kem nhat ky; kiem tra lai quyen quan tri trong DB.
    public async Task<bool> ChangeAccount(string actor, string target, string action, string? room)
    {
        await using var c = new SqlConnection(connectionString()); await c.OpenAsync();
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync(IsolationLevel.Serializable);
        using (var check = Cmd(c, tx, "SELECT COUNT(*) FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE TenDangNhap=@actor AND IsAdmin=1 AND ApprovalStatus NOT IN ('SUSPENDED','REJECTED')", ("@actor", actor)))
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) != 1) return false;
        string? change = action switch
        {
            "revoke-sessions" => "TokenVersion=TokenVersion+1",
            "suspend" => "ApprovalStatus='SUSPENDED',TokenVersion=TokenVersion+1",
            "unsuspend" => "ApprovalStatus='APPROVED',TokenVersion=TokenVersion+1",
            "assign-room" => "ManagedRoom=@room,TokenVersion=TokenVersion+1",
            "unassign-room" => "ManagedRoom='',TokenVersion=TokenVersion+1", _ => null
        };
        if (change is null) return false;
        // Khong cho tu khoa minh hay khoa quan tri vien khac qua luong nay.
        string condition = action switch
        {
            "suspend" => " AND IsAdmin=0 AND ApprovalStatus='APPROVED' AND TenDangNhap<>@actor",
            "unsuspend" => " AND IsAdmin=0 AND ApprovalStatus='SUSPENDED'",
            "assign-room" => " AND IsAdmin=0 AND ApprovalStatus='APPROVED' AND ApprovedRole='Nurse'",
            "unassign-room" => " AND IsAdmin=0 AND ApprovalStatus='APPROVED' AND ApprovedRole='Nurse' AND ManagedRoom<>''", _ => ""
        };
        using var update = Cmd(c, tx, "UPDATE dbo.Users SET " + change + " WHERE TenDangNhap=@target AND TokenVersion<2147483647" + condition,
            ("@actor", actor), ("@target", target), ("@room", (object?)room ?? DBNull.Value));
        if (await update.ExecuteNonQueryAsync() != 1) return false;
        await Audit(c, tx, actor, target, action); await tx.CommitAsync(); return true;
    }
    // Luu ban ghi CSI theo bo ba khoa duy nhat (DeviceId, SessionId, Sequence) va chong trung lap bang bam noi dung.
    public async Task<IngestResult> Ingest(CsiUpload input)
    {
        // Cung ma ban ghi va cung noi dung la gui lai, khong tao ban sao.
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input with { CapturedAt = input.CapturedAt.ToUniversalTime() })));
        await using var c = new SqlConnection(connectionString()); await c.OpenAsync();
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync(IsolationLevel.Serializable);
        using var existing = Cmd(c, tx, "SELECT ContentHash FROM dbo.CsiRecords WITH(UPDLOCK,HOLDLOCK) WHERE DeviceId=@device AND SessionId=@session AND Sequence=@seq",
            ("@device", input.DeviceId!), ("@session", input.SessionId!), ("@seq", input.Sequence));
        var old = await existing.ExecuteScalarAsync();
        if (old is string oldHash) return oldHash == hash ? IngestResult.Duplicate : IngestResult.Conflict;
        using var insert = Cmd(c, tx, """
            INSERT dbo.CsiRecords(DeviceId,SessionId,Sequence,RoomNumber,CapturedAt,Data,ContentHash)
            VALUES(@device,@session,@seq,@room,@time,@data,@hash)
            """, ("@device", input.DeviceId!), ("@session", input.SessionId!), ("@seq", input.Sequence),
            ("@room", input.RoomNumber!), ("@time", input.CapturedAt.UtcDateTime), ("@data", input.Data!), ("@hash", hash));
        await insert.ExecuteNonQueryAsync();
        await Audit(c, tx, "device:" + input.DeviceId, input.RoomNumber!, "csi-ingest");
        await tx.CommitAsync(); return IngestResult.Created;
    }
    // Doc danh sach ban ghi CSI moi nhat cua mot phong sau khi xac minh quyen trong giao dich va ghi nhat ky doc.
    public async Task<IReadOnlyList<CsiRecord>?> ReadRoom(string actor, string room, int limit)
    {
        await using var c = new SqlConnection(connectionString()); await c.OpenAsync();
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync(IsolationLevel.Serializable);
        // Doc lai quyen trong cung lan truy cap du lieu de tranh dung phong cu sau khi phan lai.
        using (var check = Cmd(c, tx, """
            SELECT COUNT(*) FROM dbo.Users WITH(HOLDLOCK) WHERE TenDangNhap=@actor AND ApprovalStatus='APPROVED'
            AND (ApprovedRole='Doctor' OR (ApprovedRole='Nurse' AND ManagedRoom COLLATE Latin1_General_100_BIN2=@room))
            """, ("@actor", actor), ("@room", room)))
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) != 1) return null;
        using var cmd = Cmd(c, tx, "SELECT TOP (@limit) Id,DeviceId,SessionId,Sequence,RoomNumber,CapturedAt,Data FROM dbo.CsiRecords WHERE RoomNumber=@room ORDER BY CapturedAt DESC,Id DESC", ("@room", room), ("@limit", Math.Clamp(limit, 1, 100)));
        var result = new List<CsiRecord>();
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) result.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(5), DateTimeKind.Utc)), r.GetString(6)));
        await Audit(c, tx, actor, room, "csi-read"); await tx.CommitAsync(); return result;
    }
}
