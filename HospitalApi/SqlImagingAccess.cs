using System.Data;
using HospitalUsers.Models;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

/// <summary>Đọc chính sách phân công và ghi nhật ký truy cập trong SQL Server.</summary>
/// <param name="connectionString">Hàm lấy chuỗi kết nối với quyền tối thiểu.</param>
public sealed class SqlImagingAccess(Func<string> connectionString) : IImagingAccess
{
    private const string DoctorPredicate = "IsAdmin=0 AND ApprovalStatus='APPROVED' AND ApprovedRole='Doctor'";
    private const string AdminPredicate = "IsAdmin=1 AND ApprovalStatus NOT IN ('SUSPENDED','REJECTED')";

    /// <summary>Liệt kê các phân công đang hiệu lực và ghi nhật ký trong cùng giao dịch.</summary>
    /// <param name="doctor">Tài khoản bác sĩ từ phiên đăng nhập.</param>
    /// <param name="now">Thời điểm UTC dùng để đánh giá thời hạn phân công.</param>
    /// <param name="limit">Số dòng tối đa cần đọc.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<IReadOnlyList<ImagingPatient>?> ReadPatients(
        User doctor, DateTimeOffset now, int limit, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString());
        await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await IsCurrent(db, tx, doctor, DoctorPredicate, ct)) return null;
        var rows = await QueryPatients(db, tx, doctor, now, null, limit, ct);
        await WriteAudit(db, tx, doctor.UserId, new ImagingAudit("patient-list"), "allowed", "assigned-patients", ct);
        await tx.CommitAsync(ct);
        return rows;
    }

    /// <summary>Kiểm tra phân công và ánh xạ trước khi gọi kho ảnh.</summary>
    /// <param name="doctor">Tài khoản bác sĩ từ phiên đăng nhập.</param>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    /// <param name="now">Thời điểm UTC dùng để đánh giá thời hạn phân công.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<ImagingPatient?> FindAssignedPatient(
        User doctor, string patientId, DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString());
        await db.OpenAsync(ct);
        return (await QueryPatients(db, null, doctor, now, patientId, 1, ct)).SingleOrDefault();
    }

    /// <summary>Giữ kiểm tra quyền cuối cùng và nhật ký trong cùng giao dịch.</summary>
    /// <param name="doctor">Tài khoản bác sĩ từ phiên đăng nhập.</param>
    /// <param name="expected">Ánh xạ đã dùng để gọi kho.</param>
    /// <param name="now">Thời điểm UTC dùng để đánh giá thời hạn phân công.</param>
    /// <param name="audit">Thao tác và các định danh dùng để ghi nhật ký.</param>
    /// <param name="outcome">Mã kết quả truy cập.</param>
    /// <param name="reason">Mã lý do nội bộ để ghi nhật ký.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<bool> CompleteRead(User doctor, ImagingPatient expected, DateTimeOffset now,
        ImagingAudit audit, string outcome, string reason, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString());
        await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = (await QueryPatients(db, tx, doctor, now, expected.PatientId, 1, ct)).SingleOrDefault();
        if (current?.FhirPatientId != expected.FhirPatientId) return false;
        await WriteAudit(db, tx, doctor.UserId, audit, outcome, reason, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Trả ánh xạ nếu phiên quản trị còn hợp lệ và ghi nhật ký thành công.</summary>
    /// <param name="admin">Tài khoản quản trị từ phiên.</param>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task<ImagingPatient?> ReadMapping(User admin, string patientId, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString());
        await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        ImagingPatient? patient = null;
        if (await IsCurrent(db, tx, admin, AdminPredicate, ct))
        {
            using var cmd = Command(db, tx, """
                SELECT PatientId,FhirPatientId,DisplayName FROM dbo.ImagingPatients WHERE PatientId=@patient
                """);
            cmd.Parameters.Add("@patient", SqlDbType.VarChar, 64).Value = patientId;
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct)) patient = ReadPatient(reader);
        }
        if (patient is null) return null;
        await WriteAudit(db, tx, admin.UserId, new ImagingAudit("mapping-read", patientId), "allowed", "mapping-read", ct);
        await tx.CommitAsync(ct);
        return patient;
    }

    /// <summary>Ghi quyết định từ chối độc lập với truy vấn đọc.</summary>
    /// <param name="actorId">Mã người dùng nội bộ.</param>
    /// <param name="audit">Thao tác và các định danh dùng để ghi nhật ký.</param>
    /// <param name="reason">Mã lý do nội bộ để ghi nhật ký.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public async Task AuditDenied(int actorId, ImagingAudit audit, string reason, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString());
        await db.OpenAsync(ct);
        await WriteAudit(db, null, actorId, audit, "denied", reason, ct);
    }

    /// <summary>Kiểm tra vai trò, phiên và phân công theo khoảng thời gian nửa mở.</summary>
    /// <param name="db">Kết nối SQL đang mở.</param>
    /// <param name="tx">Giao dịch SQL hiện hành khi có.</param>
    /// <param name="doctor">Tài khoản bác sĩ từ phiên đăng nhập.</param>
    /// <param name="now">Thời điểm UTC dùng để đánh giá thời hạn phân công.</param>
    /// <param name="patientId">Mã bệnh nhân tùy chọn để giới hạn truy vấn.</param>
    /// <param name="limit">Số dòng trả về tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private static async Task<List<ImagingPatient>> QueryPatients(SqlConnection db, SqlTransaction? tx,
        User doctor, DateTimeOffset now, string? patientId, int limit, CancellationToken ct)
    {
        using var cmd = Command(db, tx, $"""
            SELECT TOP (@limit) p.PatientId,p.FhirPatientId,p.DisplayName
            FROM dbo.Users AS u
            INNER JOIN dbo.ImagingCareAssignments AS a ON a.DoctorUserId=u.UserId
            INNER JOIN dbo.ImagingPatients AS p ON p.PatientId=a.PatientId
            WHERE u.UserId=@user AND u.TokenVersion=@version AND {DoctorPredicate}
              AND a.StartsAtUtc<=@now AND @now<a.ExpiresAtUtc AND a.RevokedAtUtc IS NULL
              AND (@patient IS NULL OR p.PatientId=@patient)
            ORDER BY p.PatientId
            """);
        AddUserParameters(cmd, doctor);
        cmd.Parameters.Add("@limit", SqlDbType.Int).Value = limit;
        cmd.Parameters.Add("@patient", SqlDbType.VarChar, 64).Value = (object?)patientId ?? DBNull.Value;
        var timestamp = cmd.Parameters.Add("@now", SqlDbType.DateTime2);
        timestamp.Scale = 7;
        timestamp.Value = now.UtcDateTime;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<ImagingPatient>();
        while (await reader.ReadAsync(ct)) rows.Add(ReadPatient(reader));
        return rows;
    }

    /// <summary>Đối chiếu phiên và trạng thái vai trò với bản ghi hiện tại.</summary>
    /// <param name="db">Kết nối SQL đang mở.</param>
    /// <param name="tx">Giao dịch SQL hiện hành khi có.</param>
    /// <param name="user">Tài khoản trong phiên.</param>
    /// <param name="rolePredicate">Điều kiện vai trò cố định do mã nguồn chọn.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private static async Task<bool> IsCurrent(SqlConnection db, SqlTransaction tx, User user,
        string rolePredicate, CancellationToken ct)
    {
        using var cmd = Command(db, tx,
            $"SELECT 1 FROM dbo.Users WHERE UserId=@user AND TokenVersion=@version AND {rolePredicate}");
        AddUserParameters(cmd, user);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    /// <summary>Tạo ánh xạ bệnh nhân từ một dòng kết quả.</summary>
    /// <param name="reader">Bộ đọc đang trỏ đến dòng bệnh nhân.</param>
    private static ImagingPatient ReadPatient(SqlDataReader reader) =>
        new(reader.GetString(0), reader.GetString(1), reader.GetString(2));

    /// <summary>Tạo câu lệnh với thời hạn chờ hữu hạn.</summary>
    /// <param name="db">Kết nối SQL đang mở.</param>
    /// <param name="tx">Giao dịch SQL hiện hành khi có.</param>
    /// <param name="sql">Câu lệnh SQL dùng tham số.</param>
    private static SqlCommand Command(SqlConnection db, SqlTransaction? tx, string sql) =>
        new(sql, db, tx) { CommandTimeout = 15 };

    /// <summary>Gắn mã người dùng và phiên bản mã phiên.</summary>
    /// <param name="cmd">Câu lệnh SQL cần tham số.</param>
    /// <param name="user">Tài khoản trong phiên.</param>
    private static void AddUserParameters(SqlCommand cmd, User user)
    {
        cmd.Parameters.Add("@user", SqlDbType.Int).Value = user.UserId;
        cmd.Parameters.Add("@version", SqlDbType.Int).Value = user.TokenVersion;
    }

    /// <summary>Chỉ ghi định danh và mã kết quả vào nhật ký.</summary>
    /// <param name="db">Kết nối SQL đang mở.</param>
    /// <param name="tx">Giao dịch SQL hiện hành khi có.</param>
    /// <param name="actorId">Mã nội bộ của người thực hiện.</param>
    /// <param name="audit">Thao tác và các định danh dùng để ghi nhật ký.</param>
    /// <param name="outcome">Mã kết quả truy cập.</param>
    /// <param name="reason">Mã lý do nội bộ để ghi nhật ký.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    private static async Task WriteAudit(SqlConnection db, SqlTransaction? tx, int actorId, ImagingAudit audit,
        string outcome, string reason, CancellationToken ct)
    {
        using var cmd = Command(db, tx, """
            INSERT dbo.ImagingAudit(ActorUserId,Operation,PatientId,StudyId,ImageId,Outcome,Reason)
            VALUES(@actor,@operation,@patient,@study,@image,@outcome,@reason)
            """);
        cmd.Parameters.Add("@actor", SqlDbType.Int).Value = actorId;
        cmd.Parameters.Add("@operation", SqlDbType.VarChar, 24).Value = audit.Operation;
        cmd.Parameters.Add("@patient", SqlDbType.VarChar, 64).Value = (object?)audit.PatientId ?? DBNull.Value;
        cmd.Parameters.Add("@study", SqlDbType.VarChar, 64).Value = (object?)audit.StudyId ?? DBNull.Value;
        cmd.Parameters.Add("@image", SqlDbType.VarChar, 64).Value = (object?)audit.ImageId ?? DBNull.Value;
        cmd.Parameters.Add("@outcome", SqlDbType.VarChar, 12).Value = outcome;
        cmd.Parameters.Add("@reason", SqlDbType.VarChar, 32).Value = reason;
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
