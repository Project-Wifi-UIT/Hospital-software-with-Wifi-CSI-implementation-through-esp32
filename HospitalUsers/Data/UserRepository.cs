// Doc va ghi ho so tai khoan trong SQL Server.
// Dung tham so truy van de du lieu nhap khong bi hieu thanh cau lenh SQL.
using System.Data;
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
    Task<bool> DecideRequestAsync(int staffUserId, int adminUserId, string decision, string? approvedRole);
    Task<bool> ResetPasswordAsync(int userId, string expectedHash, string salt, string hash);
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
            (TenDangNhap, MatKhauBam, Salt, HoTen, Email, KhoaPhong, VaiTroDeNghi, SoDienThoai, DongYBaoMat)
            VALUES (@staff, @hash, @salt, @name, @email, @department, @role, @phone, @consent)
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
                   IsAdmin, ApprovalStatus, ApprovedRole, ManagedRoom, TokenVersion
            FROM dbo.Users WHERE TenDangNhap=@identifier OR Email=@identifier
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
    public async Task<IReadOnlyList<User>> GetPendingUsersAsync()
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            SELECT UserId, TenDangNhap, HoTen, Email, KhoaPhong, VaiTroDeNghi,
                   SoDienThoai, DongYBaoMat, NgayTao, LanDangNhapCuoi, Salt,
                   MatKhauBam, IsAdmin, ApprovalStatus, ApprovedRole, ManagedRoom, TokenVersion
            FROM dbo.Users WHERE ApprovalStatus='PENDING' AND IsAdmin=0
            ORDER BY NgayTao, UserId
            """);
        await connection.OpenAsync();
        var users = new List<User>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            users.Add(new User(reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? "" : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetBoolean(7), reader.GetDateTime(8), reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                "", "", reader.GetBoolean(12), reader.GetString(13), reader.IsDBNull(14) ? null : reader.GetString(14), reader.GetString(15), reader.GetInt32(16)));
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
                ApprovedAt=SYSDATETIME(), ApprovedBy=@admin
            WHERE UserId=@target AND ApprovalStatus='PENDING' AND IsAdmin=0
              AND (@decision='REJECTED' OR VaiTroDeNghi=@role)
              AND EXISTS (SELECT 1 FROM dbo.Users WHERE UserId=@admin AND IsAdmin=1)
            """, connection, transaction) { CommandTimeout = 10 };
        update.Parameters.Add("@decision", SqlDbType.VarChar, 20).Value = decision;
        update.Parameters.Add("@role", SqlDbType.VarChar, 20).Value = (object?)approvedRole ?? DBNull.Value;
        update.Parameters.Add("@admin", SqlDbType.Int).Value = adminUserId;
        update.Parameters.Add("@target", SqlDbType.Int).Value = staffUserId;
        int changed = await update.ExecuteNonQueryAsync();
        if (changed != 1) { await transaction.RollbackAsync(); return false; }
        using var audit = new SqlCommand("""
            INSERT dbo.ApprovalAudit (AdminUserId, StaffUserId, Decision, ApprovedRole, ActionAt)
            VALUES (@admin, @target, @decision, @role, SYSDATETIME())
            """, connection, transaction) { CommandTimeout = 10 };
        audit.Parameters.Add("@admin", SqlDbType.Int).Value = adminUserId;
        audit.Parameters.Add("@target", SqlDbType.Int).Value = staffUserId;
        audit.Parameters.Add("@decision", SqlDbType.VarChar, 20).Value = decision;
        audit.Parameters.Add("@role", SqlDbType.VarChar, 20).Value = (object?)approvedRole ?? DBNull.Value;
        await audit.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return true;
    }
}
