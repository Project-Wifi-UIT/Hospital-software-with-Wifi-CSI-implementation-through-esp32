// Doc va ghi ho so tai khoan trong SQL Server.
// Dung tham so truy van de du lieu nhap khong bi hieu thanh cau lenh SQL.
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using HospitalUsers.Models;

namespace HospitalUsers.Data;

// Giao dien doc/ghi tai khoan nguoi dung, tach lop SQL khoi tang dich vu.
public interface IUserRepository
{
    Task<bool> ExistsAsync(string staffId, string email);
    Task AddAsync(Registration registration, string salt, string hash);
    Task<User?> FindAsync(string identifier);
    Task<DateTime> UpdateLastLoginAsync(int userId);
    Task<IReadOnlyList<User>> GetPendingUsersAsync();
    Task<IReadOnlyList<User>> GetAccountsAsync();
    Task<bool> DecideRequestAsync(int staffUserId, int adminUserId, string decision, string? approvedRole);
    Task<bool> ResetPasswordAsync(int userId, string expectedHash, string salt, string hash);
    Task<bool> RevokeSessionsAsync(string targetStaffId, string actorStaffId);
    Task<bool> SuspendUserAsync(string targetStaffId, string actorStaffId);
    Task<bool> UnsuspendUserAsync(string targetStaffId, string actorStaffId);
    Task<bool> AssignNurseRoomAsync(string nurseStaffId, string roomNumber, string actorStaffId);
    Task AddCsiRecordAsync(string roomNumber, string fhirJson);
    Task<IReadOnlyList<CsiRecord>> GetCsiRecordsByRoomAsync(string roomNumber, int limit);
}

public sealed class DuplicateUserException : Exception;
public sealed class ConfigurationException : Exception;

// Cai dat truy van dbo.Users tren SQL Server voi tham so hoa va timeout co dinh.
public sealed class UserRepository(Func<string> connectionString) : IUserRepository
{
    // Kiem tra thu tuc doi mat khau da ton tai va tai khoan ung dung co quyen EXECUTE hay chua.
    public async Task<bool> CanResetPasswordAsync()
    {
        await using var connection = Connection();
        using var cmd = Command(connection, "SELECT CASE WHEN OBJECT_ID(N'dbo.ResetUserPassword', N'P') IS NOT NULL AND HAS_PERMS_BY_NAME(N'dbo.ResetUserPassword', N'OBJECT', N'EXECUTE')=1 THEN 1 ELSE 0 END");
        await connection.OpenAsync();
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 1;
    }
    // Goi thu tuc ResetUserPassword de doi salt va mat khau bam neu khop ban bam cu.
    public async Task<bool> ResetPasswordAsync(int userId, string expectedHash, string salt, string hash)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, "EXEC dbo.ResetUserPassword @UserId=@id, @ExpectedHash=@expected, @Salt=@salt, @Hash=@hash");
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = userId;
        cmd.Parameters.Add("@expected", SqlDbType.NVarChar, 64).Value = expectedHash;
        cmd.Parameters.Add("@salt", SqlDbType.NVarChar, 32).Value = salt;
        cmd.Parameters.Add("@hash", SqlDbType.NVarChar, 64).Value = hash;
        await connection.OpenAsync();
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 1;
    }
    private SqlConnection Connection()
    {
        string value = connectionString();
        if (string.IsNullOrWhiteSpace(value)) throw new ConfigurationException();
        return new SqlConnection(value);
    }

    private static SqlCommand Command(SqlConnection connection, string sql) =>
        new(sql, connection) { CommandTimeout = 10 };

    // Kiem tra trung ma nhan vien hoac email truoc khi tao tai khoan moi.
    public async Task<bool> ExistsAsync(string staffId, string email)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, "SELECT COUNT(*) FROM dbo.Users WHERE TenDangNhap=@staff OR Email=@email");
        cmd.Parameters.Add("@staff", SqlDbType.NVarChar, 20).Value = staffId;
        cmd.Parameters.Add("@email", SqlDbType.NVarChar, 100).Value = email;
        await connection.OpenAsync();
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    // Them ban ghi nguoi dung moi o trang thai PENDING; trung khoa duy nhat se nem DuplicateUserException.
    public async Task AddAsync(Registration r, string salt, string hash)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            INSERT INTO dbo.Users
            (TenDangNhap, MatKhauBam, Salt, HoTen, Email, KhoaPhong, VaiTroDeNghi, SoDienThoai, DongYBaoMat, ManagedRoom, TokenVersion)
            VALUES (@staff, @hash, @salt, @name, @email, @department, @role, @phone, @consent, N'', 1)
            """);
        cmd.Parameters.Add("@staff", SqlDbType.NVarChar, 20).Value = r.StaffId;
        cmd.Parameters.Add("@hash", SqlDbType.NVarChar, 64).Value = hash;
        cmd.Parameters.Add("@salt", SqlDbType.NVarChar, 32).Value = salt;
        cmd.Parameters.Add("@name", SqlDbType.NVarChar, 50).Value = r.FullName;
        cmd.Parameters.Add("@email", SqlDbType.NVarChar, 100).Value = r.Email;
        cmd.Parameters.Add("@department", SqlDbType.NVarChar, 30).Value = (object?)r.Department ?? DBNull.Value;
        cmd.Parameters.Add("@role", SqlDbType.VarChar, 20).Value = (object?)r.RequestedRole ?? DBNull.Value;
        cmd.Parameters.Add("@phone", SqlDbType.VarChar, 10).Value = r.Phone;
        cmd.Parameters.Add("@consent", SqlDbType.Bit).Value = r.Consent;
        await connection.OpenAsync();
        try { await cmd.ExecuteNonQueryAsync(); }
        catch (SqlException ex) when (ex.Number is 2601 or 2627) { throw new DuplicateUserException(); }
    }

    // Tim ho so nhan vien theo ma nhan vien hoac email.
    public async Task<User?> FindAsync(string identifier)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            SELECT UserId, TenDangNhap, HoTen, Email, KhoaPhong, VaiTroDeNghi,
                   SoDienThoai, DongYBaoMat, NgayTao, LanDangNhapCuoi, Salt, MatKhauBam,
                   IsAdmin, ApprovalStatus, ApprovedRole, ISNULL(ManagedRoom, N''), ISNULL(TokenVersion, 1)
            FROM dbo.Users WHERE (TenDangNhap=@identifier OR Email=@identifier) AND ApprovalStatus <> 'DELETED'
            """);
        cmd.Parameters.Add("@identifier", SqlDbType.NVarChar, 100).Value = identifier;
        await connection.OpenAsync();
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new User(reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
            reader.IsDBNull(3) ? "" : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetBoolean(7),
            reader.GetDateTime(8), reader.IsDBNull(9) ? null : reader.GetDateTime(9), reader.GetString(10), reader.GetString(11),
            reader.GetBoolean(12), reader.GetString(13), reader.IsDBNull(14) ? null : reader.GetString(14), reader.GetString(15), reader.GetInt32(16));
    }

    // Cap nhat thoi gian dang nhap cuoi va tra ve moc gio cua SQL Server.
    public async Task<DateTime> UpdateLastLoginAsync(int userId)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            UPDATE dbo.Users SET LanDangNhapCuoi=SYSDATETIME()
            OUTPUT inserted.LanDangNhapCuoi WHERE UserId=@id
            """);
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = userId;
        await connection.OpenAsync();
        return (DateTime)(await cmd.ExecuteScalarAsync() ?? throw new InvalidOperationException());
    }

    // Doc danh sach tai khoan dang cho duyet (khong tra ve salt va mat khau bam).
    public Task<IReadOnlyList<User>> GetPendingUsersAsync() => ReadAccountsAsync(pendingOnly: true);

    public Task<IReadOnlyList<User>> GetAccountsAsync() => ReadAccountsAsync(pendingOnly: false);

    private async Task<IReadOnlyList<User>> ReadAccountsAsync(bool pendingOnly)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            SELECT UserId, TenDangNhap, HoTen, Email, KhoaPhong, VaiTroDeNghi,
                   SoDienThoai, DongYBaoMat, NgayTao, LanDangNhapCuoi,
                   IsAdmin, ApprovalStatus, ApprovedRole, ISNULL(ManagedRoom, N''), ISNULL(TokenVersion, 1)
            FROM dbo.Users WHERE ApprovalStatus <> 'DELETED' AND (@pendingOnly=0 OR (ApprovalStatus='PENDING' AND IsAdmin=0))
            ORDER BY NgayTao, UserId
            """);
        cmd.Parameters.Add("@pendingOnly", SqlDbType.Bit).Value = pendingOnly;
        await connection.OpenAsync();
        var users = new List<User>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            users.Add(new User(reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? "" : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetBoolean(7), reader.GetDateTime(8), reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                "", "", reader.GetBoolean(10), reader.GetString(11), reader.IsDBNull(12) ? null : reader.GetString(12), reader.GetString(13), reader.GetInt32(14)));
        return users;
    }

    // Duyet hoac tu choi yeu cau vai tro va ghi bang ApprovalAudit trong cung giao dich.
    public async Task<bool> DecideRequestAsync(int staffUserId, int adminUserId, string decision, string? approvedRole)
    {
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        using var update = new SqlCommand("""
            UPDATE dbo.Users
            SET ApprovalStatus=@decision,
                ApprovedRole=CASE WHEN @decision='APPROVED' THEN @role ELSE NULL END,
                ApprovedAt=SYSDATETIME(), ApprovedBy=@admin, TokenVersion=TokenVersion+1
            WHERE UserId=@target AND ApprovalStatus='PENDING' AND IsAdmin=0 AND TokenVersion<2147483647
              AND (@decision='REJECTED' OR VaiTroDeNghi=@role)
              AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId=@admin AND IsAdmin=1 AND ApprovalStatus NOT IN ('SUSPENDED','REJECTED'))
            """, connection, transaction) { CommandTimeout = 10 };
        update.Parameters.Add("@decision", SqlDbType.VarChar, 20).Value = decision;
        update.Parameters.Add("@role", SqlDbType.VarChar, 20).Value = (object?)approvedRole ?? DBNull.Value;
        update.Parameters.Add("@admin", SqlDbType.Int).Value = adminUserId;
        update.Parameters.Add("@target", SqlDbType.Int).Value = staffUserId;
        int changed = await update.ExecuteNonQueryAsync();
        if (changed != 1) { await transaction.RollbackAsync(); return false; }
        using var audit = new SqlCommand("""
            INSERT dbo.ApprovalAudit (AdminUserId, StaffUserId, Decision, ApprovedRole, ActionAt)
            VALUES (@admin, @target, @decision, @role, SYSDATETIME());
            IF COL_LENGTH('dbo.SecurityAuditLogs', 'ActorStaffId') IS NOT NULL
                EXEC sys.sp_executesql N'
                    INSERT dbo.SecurityAuditLogs (ActorStaffId, TargetStaffId, Action, Result, CreatedAtUtc)
                    SELECT a.TenDangNhap, t.TenDangNhap,
                        CASE WHEN @decision=''APPROVED'' THEN ''APPROVE_USER'' ELSE ''REJECT_USER'' END,
                        ''SUCCESS'', SYSUTCDATETIME()
                    FROM dbo.Users a CROSS JOIN dbo.Users t WHERE a.UserId=@admin AND t.UserId=@target',
                    N'@admin int, @target int, @decision varchar(20)', @admin, @target, @decision;
            ELSE IF OBJECT_ID(N'dbo.SecurityAuditLogs', N'U') IS NOT NULL
                EXEC sys.sp_executesql N'
                    INSERT dbo.SecurityAuditLogs (Actor, Target, Action, CreatedAt)
                    SELECT a.TenDangNhap, t.TenDangNhap,
                        CASE WHEN @decision=''APPROVED'' THEN ''APPROVE_USER'' ELSE ''REJECT_USER'' END,
                        SYSUTCDATETIME()
                    FROM dbo.Users a CROSS JOIN dbo.Users t WHERE a.UserId=@admin AND t.UserId=@target',
                    N'@admin int, @target int, @decision varchar(20)', @admin, @target, @decision;
            """, connection, transaction) { CommandTimeout = 10 };
        audit.Parameters.Add("@admin", SqlDbType.Int).Value = adminUserId;
        audit.Parameters.Add("@target", SqlDbType.Int).Value = staffUserId;
        audit.Parameters.Add("@decision", SqlDbType.VarChar, 20).Value = decision;
        audit.Parameters.Add("@role", SqlDbType.VarChar, 20).Value = (object?)approvedRole ?? DBNull.Value;
        await audit.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return true;
    }

    // Ghi va doc theo luoc do hien co; SQL dong co tham so tranh bien dich cot khong ton tai.
    public async Task<bool> RevokeSessionsAsync(string targetStaffId, string actorStaffId)
    {
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();

        using var cmd = new SqlCommand("""
            UPDATE dbo.Users
            SET TokenVersion = TokenVersion + 1
            WHERE TenDangNhap = @target AND TokenVersion < 2147483647
              AND (@actor = @target OR EXISTS (
                  SELECT 1 FROM dbo.Users
                  WHERE TenDangNhap = @actor AND IsAdmin = 1 AND ApprovalStatus NOT IN ('SUSPENDED', 'REJECTED')))
            """, connection, tx) { CommandTimeout = 10 };
        cmd.Parameters.Add("@target", SqlDbType.NVarChar, 20).Value = targetStaffId;
        cmd.Parameters.Add("@actor", SqlDbType.NVarChar, 20).Value = actorStaffId;

        if (await cmd.ExecuteNonQueryAsync() != 1) { await tx.RollbackAsync(); return false; }
        await WriteSecurityAuditAsync(connection, tx, actorStaffId, targetStaffId, "REVOKE_SESSIONS", "SUCCESS");
        await tx.CommitAsync();
        return true;
    }

    public async Task<bool> SuspendUserAsync(string targetStaffId, string actorStaffId)
    {
        if (string.Equals(targetStaffId, actorStaffId, StringComparison.OrdinalIgnoreCase))
            return false;

        await using var connection = Connection();
        await connection.OpenAsync();
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();

        using var cmd = new SqlCommand("""
            UPDATE dbo.Users
            SET ApprovalStatus = 'SUSPENDED',
                TokenVersion = TokenVersion + 1
            WHERE TenDangNhap = @target AND IsAdmin = 0 AND ApprovalStatus = 'APPROVED' AND TokenVersion < 2147483647
              AND EXISTS (
                  SELECT 1 FROM dbo.Users
                  WHERE TenDangNhap = @actor AND IsAdmin = 1 AND ApprovalStatus NOT IN ('SUSPENDED', 'REJECTED'))
            """, connection, tx) { CommandTimeout = 10 };
        cmd.Parameters.Add("@target", SqlDbType.NVarChar, 20).Value = targetStaffId;
        cmd.Parameters.Add("@actor", SqlDbType.NVarChar, 20).Value = actorStaffId;

        if (await cmd.ExecuteNonQueryAsync() != 1) { await tx.RollbackAsync(); return false; }
        await WriteSecurityAuditAsync(connection, tx, actorStaffId, targetStaffId, "SUSPEND_USER", "SUCCESS");
        await tx.CommitAsync();
        return true;
    }

    public async Task<bool> UnsuspendUserAsync(string targetStaffId, string actorStaffId)
    {
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();

        using var cmd = new SqlCommand("""
            UPDATE dbo.Users
            SET ApprovalStatus = 'APPROVED',
                TokenVersion = TokenVersion + 1
            WHERE TenDangNhap = @target AND IsAdmin = 0 AND ApprovalStatus = 'SUSPENDED' AND TokenVersion < 2147483647
              AND EXISTS (
                  SELECT 1 FROM dbo.Users
                  WHERE TenDangNhap = @actor AND IsAdmin = 1 AND ApprovalStatus NOT IN ('SUSPENDED', 'REJECTED'))
            """, connection, tx) { CommandTimeout = 10 };
        cmd.Parameters.Add("@target", SqlDbType.NVarChar, 20).Value = targetStaffId;
        cmd.Parameters.Add("@actor", SqlDbType.NVarChar, 20).Value = actorStaffId;

        if (await cmd.ExecuteNonQueryAsync() != 1) { await tx.RollbackAsync(); return false; }
        await WriteSecurityAuditAsync(connection, tx, actorStaffId, targetStaffId, "UNSUSPEND_USER", "SUCCESS");
        await tx.CommitAsync();
        return true;
    }

    public async Task<bool> AssignNurseRoomAsync(string nurseStaffId, string roomNumber, string actorStaffId)
    {
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();

        using var cmd = new SqlCommand("""
            UPDATE dbo.Users
            SET ManagedRoom = @room, TokenVersion = TokenVersion + 1
            WHERE TenDangNhap = @target AND ApprovedRole = 'Nurse' AND IsAdmin = 0
              AND ApprovalStatus = 'APPROVED' AND TokenVersion < 2147483647
              AND EXISTS (
                  SELECT 1 FROM dbo.Users
                  WHERE TenDangNhap = @actor AND IsAdmin = 1 AND ApprovalStatus NOT IN ('SUSPENDED', 'REJECTED'))
            """, connection, tx) { CommandTimeout = 10 };
        cmd.Parameters.Add("@room", SqlDbType.NVarChar, 50).Value = roomNumber.Trim();
        cmd.Parameters.Add("@target", SqlDbType.NVarChar, 20).Value = nurseStaffId;
        cmd.Parameters.Add("@actor", SqlDbType.NVarChar, 20).Value = actorStaffId;

        if (await cmd.ExecuteNonQueryAsync() != 1) { await tx.RollbackAsync(); return false; }
        await WriteSecurityAuditAsync(connection, tx, actorStaffId, nurseStaffId, "ASSIGN_ROOM", "SUCCESS");
        await tx.CommitAsync();
        return true;
    }

    public async Task AddCsiRecordAsync(string roomNumber, string fhirJson)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            IF COL_LENGTH('dbo.CsiRecords', 'FhirObservationJson') IS NOT NULL
                EXEC sys.sp_executesql N'
                    INSERT dbo.CsiRecords (RoomNumber, FhirObservationJson, RecordedAt)
                    VALUES (@room, @json, SYSUTCDATETIME())',
                    N'@room varchar(50), @json nvarchar(max)', @room, @json;
            ELSE
                EXEC sys.sp_executesql N'
                    INSERT dbo.CsiRecords (DeviceId, SessionId, Sequence, RoomNumber, CapturedAt, Data, ContentHash)
                    VALUES (''esp32'', ''fhir'', @sequence, @room, SYSUTCDATETIME(), @json, @hash)',
                    N'@room varchar(50), @json nvarchar(max), @sequence bigint, @hash char(64)',
                    @room, @json, @sequence, @hash;
            """);
        cmd.Parameters.Add("@room", SqlDbType.VarChar, 50).Value = roomNumber;
        cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = fhirJson;
        // So ngau nhien khong am de tranh trung khoa giua cac tien trinh ghi FHIR.
        cmd.Parameters.Add("@sequence", SqlDbType.BigInt).Value =
            BitConverter.ToInt64(RandomNumberGenerator.GetBytes(sizeof(long))) & long.MaxValue;
        cmd.Parameters.Add("@hash", SqlDbType.Char, 64).Value =
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fhirJson)));
        await connection.OpenAsync();
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyList<CsiRecord>> GetCsiRecordsByRoomAsync(string roomNumber, int limit)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            IF COL_LENGTH('dbo.CsiRecords', 'FhirObservationJson') IS NOT NULL
                EXEC sys.sp_executesql N'
                    SELECT TOP (@limit) CAST(Id AS bigint), CAST(''esp32'' AS varchar(50)), CAST(''fhir'' AS varchar(50)), CAST(0 AS bigint), CAST(RoomNumber AS varchar(50)), CAST(RecordedAt AS datetime2), FhirObservationJson
                    FROM dbo.CsiRecords WHERE RoomNumber=@room ORDER BY RecordedAt DESC, Id DESC',
                    N'@limit int, @room varchar(50)', @limit, @room;
            ELSE
                EXEC sys.sp_executesql N'
                    SELECT TOP (@limit) Id, DeviceId, SessionId, Sequence, RoomNumber, CapturedAt, Data
                    FROM dbo.CsiRecords WHERE RoomNumber=@room ORDER BY CapturedAt DESC, Id DESC',
                    N'@limit int, @room varchar(50)', @limit, @room;
            """);
        cmd.Parameters.Add("@limit", SqlDbType.Int).Value = Math.Clamp(limit, 1, 100);
        cmd.Parameters.Add("@room", SqlDbType.VarChar, 50).Value = roomNumber;
        await connection.OpenAsync();
        var list = new List<CsiRecord>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(new CsiRecord(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3),
                reader.GetString(4), new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)), reader.GetString(6)));
        return list;
    }

    private static async Task WriteSecurityAuditAsync(
        SqlConnection conn, SqlTransaction tx, string actorStaffId, string targetStaffId, string action, string result)
    {
        using var audit = new SqlCommand("""
            IF COL_LENGTH('dbo.SecurityAuditLogs', 'ActorStaffId') IS NOT NULL
                EXEC sys.sp_executesql N'
                    INSERT dbo.SecurityAuditLogs (ActorStaffId, TargetStaffId, Action, Result, CreatedAtUtc)
                    VALUES (@actor, @target, @action, @result, SYSUTCDATETIME())',
                    N'@actor nvarchar(20), @target nvarchar(20), @action nvarchar(50), @result nvarchar(20)',
                    @actor, @target, @action, @result;
            ELSE
                EXEC sys.sp_executesql N'
                    INSERT dbo.SecurityAuditLogs (Actor, Target, Action, CreatedAt)
                    VALUES (@actor, @target, @action, SYSUTCDATETIME())',
                    N'@actor nvarchar(20), @target nvarchar(20), @action nvarchar(50)', @actor, @target, @action;
            """, conn, tx) { CommandTimeout = 10 };
        audit.Parameters.Add("@actor", SqlDbType.NVarChar, 20).Value = actorStaffId;
        audit.Parameters.Add("@target", SqlDbType.NVarChar, 20).Value = targetStaffId;
        audit.Parameters.Add("@action", SqlDbType.NVarChar, 50).Value = action;
        audit.Parameters.Add("@result", SqlDbType.NVarChar, 20).Value = result;
        await audit.ExecuteNonQueryAsync();
    }
}
