using System.Data;
using Microsoft.Data.SqlClient;
using HospitalUsers.Models;

namespace HospitalUsers.Data;

public interface IUserRepository
{
    Task<bool> ExistsAsync(string staffId, string email);
    Task AddAsync(Registration registration, string salt, string hash);
    Task<User?> FindAsync(string identifier);
    Task<DateTime> UpdateLastLoginAsync(int userId);
}

public sealed class DuplicateUserException : Exception;
public sealed class ConfigurationException : Exception;

public sealed class UserRepository(Func<string> connectionString) : IUserRepository
{
    private SqlConnection Connection()
    {
        string value = connectionString();
        if (string.IsNullOrWhiteSpace(value)) throw new ConfigurationException();
        return new SqlConnection(value);
    }

    private static SqlCommand Command(SqlConnection connection, string sql) =>
        new(sql, connection) { CommandTimeout = 10 };

    public async Task<bool> ExistsAsync(string staffId, string email)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, "SELECT COUNT(*) FROM dbo.Users WHERE TenDangNhap=@staff OR Email=@email");
        cmd.Parameters.Add("@staff", SqlDbType.NVarChar, 20).Value = staffId;
        cmd.Parameters.Add("@email", SqlDbType.NVarChar, 100).Value = email;
        await connection.OpenAsync();
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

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

    public async Task<User?> FindAsync(string identifier)
    {
        await using var connection = Connection();
        using var cmd = Command(connection, """
            SELECT UserId, TenDangNhap, HoTen, Email, KhoaPhong, VaiTroDeNghi,
                   SoDienThoai, DongYBaoMat, NgayTao, LanDangNhapCuoi, Salt, MatKhauBam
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
            reader.GetDateTime(8), reader.IsDBNull(9) ? null : reader.GetDateTime(9), reader.GetString(10), reader.GetString(11));
    }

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
}
