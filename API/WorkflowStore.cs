using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

// Chỉ quyết định phát hành hoặc từ chối đã xác minh mới tạo sự kiện.
internal enum DicomReleaseDecision { Released, Denied, InvalidSession, Unverified }

/// <summary>Nhật ký của một quyết định phát hành gói DICOM.</summary>
/// <param name="AccountId">Khóa tài khoản đã xác thực.</param>
/// <param name="PatientScope">Mã phạm vi bệnh nhân đã xác minh.</param>
/// <param name="StudyRecordId">Mã hồ sơ của lần chụp đã xác minh.</param>
/// <param name="InstanceUid">UID của một ảnh DICOM đã xác minh.</param>
/// <param name="Operation">Tên thao tác dùng chung cho hai tuyến tải ảnh.</param>
/// <param name="Outcome">Kết quả Released hoặc Denied.</param>
/// <param name="AtUtc">Thời gian ghi sự kiện theo UTC.</param>
internal sealed record DicomReleaseEvent(int AccountId, Guid PatientScope, Guid StudyRecordId, string InstanceUid,
    string Operation, string Outcome, DateTimeOffset AtUtc);

/// <summary>Sự kiện kiểm toán bổ sung cho mọi quyết định thẩm quyền, khẩn cấp, điều tra, xuất báo cáo, bảo trì và chuyển đổi.</summary>
/// <param name="Category">Nhóm sự kiện: OwnerContinuity, EmergencyAccess, Investigation, ReportExport, Maintenance, DeviceLifecycle, Transition.</param>
/// <param name="Action">Tên hành động cụ thể được máy chủ ghi nhận.</param>
/// <param name="ActorAccountId">Khóa tài khoản người thực hiện hoặc 0 nếu là thiết bị.</param>
/// <param name="ActorStaffId">Mã nhân viên hoặc định danh thiết bị.</param>
/// <param name="AppointmentId">Khóa bổ nhiệm duy nhất cho phép thao tác, nếu có.</param>
/// <param name="TargetRef">Tài nguyên hoặc danh tính đích bị tác động.</param>
/// <param name="Scope">Đơn vị hoặc phạm vi áp dụng.</param>
/// <param name="Outcome">Allowed, Denied hoặc Recorded.</param>
/// <param name="DetailsJson">Chuỗi JSON bổ sung siêu dữ liệu tối thiểu, không chứa bí mật hay pixel.</param>
/// <param name="AtUtc">Thời điểm ghi nhận theo UTC.</param>
internal sealed record AuthorityAuditEvent(string Category, string Action, int ActorAccountId, string ActorStaffId,
    Guid? AppointmentId, string TargetRef, string Scope, string Outcome, string DetailsJson, DateTimeOffset AtUtc);

internal sealed record AuthorityAuditIndex(List<AuthorityAuditEvent> Events);

internal interface IWorkflowStore
{
    /// <summary>Tuần tự hóa các quyết định thẩm quyền giữa các tiến trình dùng chung kho SQL.</summary>
    /// <param name="action">Quyết định và các thao tác kho được thực hiện trong khi giữ khóa.</param>
    /// <param name="cancellationToken">Tín hiệu hủy lúc mở kết nối hoặc đợi khóa.</param>
    Task<T> SerializeAuthorityAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken);

    /// <summary>Ghi bền vững sự kiện thẩm quyền dạng append-only trước khi hoàn tất hoặc trả dữ liệu.</summary>
    /// <param name="entry">Sự kiện cần ghi nhận.</param>
    /// <param name="cancellationToken">Tín hiệu hủy thao tác.</param>
    Task RecordAuthorityAuditAsync(AuthorityAuditEvent entry, CancellationToken cancellationToken);

    /// <summary>Đọc danh sách sự kiện từ chỉ mục đối chiếu cho quy trình giám sát đã được duyệt.</summary>
    /// <param name="cancellationToken">Tín hiệu hủy thao tác.</param>
    Task<IReadOnlyList<AuthorityAuditEvent>> ReadAuthorityAuditAsync(CancellationToken cancellationToken);

    /// <summary>Kiểm tra quyền dưới khóa trạng thái bệnh nhân và ghi sự kiện trước khi trả kết quả.</summary>
    /// <remarks>Lỗi ghi hoặc commit được trả về cho tuyến HTTP. Tuyến giữ mã 404 khi đã từ chối và trả 503 khi chưa ghi được quyết định cấp ảnh.</remarks>
    /// <param name="accountId">Khóa tài khoản đã xác thực.</param>
    /// <param name="patientScope">Phạm vi bệnh nhân đã đối chiếu.</param>
    /// <param name="studyRecordId">Khóa hồ sơ nghiên cứu đã xác minh.</param>
    /// <param name="instanceUid">UID ảnh đã đối chiếu từ nguồn phía máy chủ.</param>
    /// <param name="decide">Đánh giá phiên và quyền trên trạng thái đang khóa.</param>
    /// <param name="cancellationToken">Tín hiệu hủy yêu cầu.</param>
    Task<DicomReleaseDecision> DecideDicomReleaseAsync(int accountId, Guid patientScope, Guid studyRecordId,
        string instanceUid, Func<ClinicalPatientState?, Task<DicomReleaseDecision>> decide, CancellationToken cancellationToken);
    Task<T?> ReadAsync<T>(string key, CancellationToken cancellationToken) where T : class;
    Task<IReadOnlyList<string>> KeysAsync(string prefix, CancellationToken cancellationToken);
    Task<TResult> ReadLockedAsync<T, TResult>(string key, Func<T?, Task<TResult>> read, CancellationToken cancellationToken) where T : class;
    Task<TResult> ChangeAsync<T, TResult>(string key, Func<T?, (T? State, TResult Result)> change,
        CancellationToken cancellationToken) where T : class =>
        ChangeLockedAsync<T, TResult>(key, state => Task.FromResult(change(state)), cancellationToken);
    Task<TResult> ChangeLockedAsync<T, TResult>(string key, Func<T?, Task<(T? State, TResult Result)>> change,
        CancellationToken cancellationToken) where T : class =>
        ChangeAndAuditAsync<T, TResult>(key, async previous =>
        {
            var (state, result) = await change(previous);
            return (state, result, null);
        }, cancellationToken);

    // A null state is a read-only decision. Otherwise, the state and optional audit event commit together.
    Task<TResult> ChangeAndAuditAsync<T, TResult>(string key,
        Func<T?, Task<(T? State, TResult Result, AuthorityAuditEvent? Audit)>> change,
        CancellationToken cancellationToken) where T : class;
}

internal sealed class SqlWorkflowStore(Func<string> connectionString) : IWorkflowStore
{
    /// <inheritdoc />
    public async Task<T> SerializeAuthorityAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        using var command = new SqlCommand("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource='HospitalApi.ScopedAuthority.v1',
                @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000;
            SELECT @result;
            """, connection, transaction);
        if (await command.ExecuteScalarAsync(cancellationToken) is not int status || status < 0)
            throw new InvalidOperationException("Could not acquire the scoped authority lock.");
        // Giao dịch này chỉ giữ khóa. Các thao tác nghiệp vụ tự commit trước khi giải phóng khóa.
        return await action();
    }

    private const string AuditIndexKey = "authority/audit-index/v1";

    /// <inheritdoc />
    public async Task RecordAuthorityAuditAsync(AuthorityAuditEvent entry, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await AppendAuditAsync(connection, transaction, entry, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task AppendAuditAsync(SqlConnection connection, SqlTransaction transaction,
        AuthorityAuditEvent entry, CancellationToken cancellationToken)
    {
        var utc = entry.AtUtc.ToUniversalTime();
        using var insert = new SqlCommand("""
            INSERT dbo.AuthorityAudit(Category,Action,ActorAccountId,ActorStaffId,AppointmentId,TargetRef,Scope,Outcome,DetailsJson,AtUtc)
            VALUES(@category,@action,@actorId,@actorStaff,@appointment,@target,@scope,@outcome,@details,@atUtc)
            """, connection, transaction);
        insert.Parameters.Add("@category", SqlDbType.VarChar, 32).Value = entry.Category;
        insert.Parameters.Add("@action", SqlDbType.VarChar, 64).Value = entry.Action;
        insert.Parameters.Add("@actorId", SqlDbType.Int).Value = entry.ActorAccountId;
        insert.Parameters.Add("@actorStaff", SqlDbType.NVarChar, 20).Value = entry.ActorStaffId;
        insert.Parameters.Add("@appointment", SqlDbType.UniqueIdentifier).Value = (object?)entry.AppointmentId ?? DBNull.Value;
        insert.Parameters.Add("@target", SqlDbType.NVarChar, 128).Value = entry.TargetRef;
        insert.Parameters.Add("@scope", SqlDbType.NVarChar, 64).Value = entry.Scope;
        insert.Parameters.Add("@outcome", SqlDbType.VarChar, 16).Value = entry.Outcome;
        insert.Parameters.Add("@details", SqlDbType.NVarChar, -1).Value = string.IsNullOrWhiteSpace(entry.DetailsJson) ? "{}" : entry.DetailsJson;
        insert.Parameters.Add("@atUtc", SqlDbType.DateTimeOffset, 7).Value = utc;
        await insert.ExecuteNonQueryAsync(cancellationToken);

        using var hasStateTable = new SqlCommand("SELECT CASE WHEN OBJECT_ID('dbo.HospitalWorkflowState','U') IS NOT NULL THEN 1 ELSE 0 END", connection, transaction);
        if (Convert.ToInt32(await hasStateTable.ExecuteScalarAsync(cancellationToken)) == 1)
        {
            var index = await ReadAsync<AuthorityAuditIndex>(connection, transaction, AuditIndexKey, cancellationToken) ?? new([]);
            index.Events.Add(entry with { AtUtc = utc });
            var sql = index.Events.Count == 1
                ? "IF NOT EXISTS(SELECT 1 FROM dbo.HospitalWorkflowState WHERE StateKey=@key) INSERT dbo.HospitalWorkflowState(StateKey, StateJson) VALUES(@key, @json) ELSE UPDATE dbo.HospitalWorkflowState SET StateJson=@json WHERE StateKey=@key"
                : "UPDATE dbo.HospitalWorkflowState SET StateJson=@json WHERE StateKey=@key";
            using var update = new SqlCommand(sql, connection, transaction);
            update.Parameters.Add("@key", SqlDbType.NVarChar, 160).Value = AuditIndexKey;
            update.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(index, JsonSerializerOptions.Web);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuthorityAuditEvent>> ReadAuthorityAuditAsync(CancellationToken cancellationToken) =>
        (await ReadAsync<AuthorityAuditIndex>(AuditIndexKey, cancellationToken))?.Events ?? [];

    /// <inheritdoc />
    public async Task<DicomReleaseDecision> DecideDicomReleaseAsync(int accountId, Guid patientScope, Guid studyRecordId,
        string instanceUid, Func<ClinicalPatientState?, Task<DicomReleaseDecision>> decide, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var state = await ReadAsync<ClinicalPatientState>(connection, transaction, ClinicalAccess.StateKey(patientScope), cancellationToken);
        var decision = await decide(state);
        if (decision is DicomReleaseDecision.InvalidSession or DicomReleaseDecision.Unverified) return decision;

        // Cùng giao dịch với khóa bệnh nhân để tuần tự hóa việc cấp ảnh và thu hồi quyền.
        using var insert = new SqlCommand("""
            INSERT dbo.DicomReleaseAudit(AccountId,PatientScope,StudyRecordId,InstanceUid,Operation,Outcome,AtUtc)
            VALUES(@account,@scope,@study,@instance,'DicomRelease',@outcome,SYSUTCDATETIME())
            """, connection, transaction);
        insert.Parameters.Add("@account", SqlDbType.Int).Value = accountId;
        insert.Parameters.Add("@scope", SqlDbType.UniqueIdentifier).Value = patientScope;
        insert.Parameters.Add("@study", SqlDbType.UniqueIdentifier).Value = studyRecordId;
        insert.Parameters.Add("@instance", SqlDbType.VarChar, 64).Value = instanceUid;
        insert.Parameters.Add("@outcome", SqlDbType.VarChar, 8).Value = decision.ToString();
        await insert.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return decision;
    }

    public async Task<TResult> ReadLockedAsync<T, TResult>(string key, Func<T?, Task<TResult>> read,
        CancellationToken cancellationToken) where T : class
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var result = await read(await ReadAsync<T>(connection, transaction, key, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<T?> ReadAsync<T>(string key, CancellationToken cancellationToken) where T : class
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        return await ReadAsync<T>(connection, null, key, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> KeysAsync(string prefix, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        using var query = new SqlCommand("SELECT StateKey FROM dbo.HospitalWorkflowState WHERE LEFT(StateKey,LEN(@prefix))=@prefix", connection);
        query.Parameters.Add("@prefix", SqlDbType.NVarChar, 160).Value = prefix;
        using var reader = await query.ExecuteReaderAsync(cancellationToken);
        var keys = new List<string>();
        while (await reader.ReadAsync(cancellationToken)) keys.Add(reader.GetString(0));
        return keys;
    }

    public async Task<TResult> ChangeAndAuditAsync<T, TResult>(string key,
        Func<T?, Task<(T? State, TResult Result, AuthorityAuditEvent? Audit)>> change,
        CancellationToken cancellationToken) where T : class
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var previous = await ReadAsync<T>(connection, transaction, key, cancellationToken);
        var (state, result, audit) = await change(previous);
        if (state is not null)
        {
            var sql = previous is null
                ? "INSERT dbo.HospitalWorkflowState(StateKey, StateJson) VALUES(@key, @json)"
                : "UPDATE dbo.HospitalWorkflowState SET StateJson=@json WHERE StateKey=@key";
            using var update = new SqlCommand(sql, connection, transaction);
            update.Parameters.Add("@key", SqlDbType.NVarChar, 160).Value = key;
            update.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(state, JsonSerializerOptions.Web);
            await update.ExecuteNonQueryAsync(cancellationToken);
            if (audit is not null)
                await AppendAuditAsync(connection, transaction, audit, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static async Task<T?> ReadAsync<T>(SqlConnection connection, SqlTransaction? transaction, string key,
        CancellationToken cancellationToken) where T : class
    {
        var hint = transaction is null ? "" : " WITH(UPDLOCK,HOLDLOCK)";
        using var read = new SqlCommand("SELECT StateJson FROM dbo.HospitalWorkflowState" + hint + " WHERE StateKey=@key", connection, transaction);
        read.Parameters.Add("@key", SqlDbType.NVarChar, 160).Value = key;
        return await read.ExecuteScalarAsync(cancellationToken) is string json
            ? JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web) : null;
    }
}

internal sealed class FileWorkflowStore(string path) : IWorkflowStore, IDisposable
{
    private const string TransactionalAuditKey = "authority/audit-index/v1";
    private readonly SemaphoreSlim gate = new(1);
    private readonly SemaphoreSlim auditGate = new(1);
    private long auditSequence;
    internal bool FailAuthorityAudit { get; set; }
    internal Func<Task>? OnCommitBoundaryForTests { get; set; }

    /// <inheritdoc />
    // Kho file dành cho một tiến trình. ScopedAuthority đã giữ khóa trong tiến trình này.
    public Task<T> SerializeAuthorityAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken) => action();

    /// <inheritdoc />
    public async Task RecordAuthorityAuditAsync(AuthorityAuditEvent entry, CancellationToken cancellationToken)
    {
        if (FailAuthorityAudit) throw new IOException("Simulated authority audit write failure.");
        await auditGate.WaitAsync(cancellationToken);
        try
        {
            string directory = path + ".authority-audit";
            Directory.CreateDirectory(directory);
            long seq = Interlocked.Increment(ref auditSequence);
            string destination = Path.Combine(directory, $"{seq:D12}-{Guid.NewGuid():N}.json");
            string temporary = destination + ".tmp";
            try
            {
                await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                {
                    await JsonSerializer.SerializeAsync(file, entry with { AtUtc = entry.AtUtc.ToUniversalTime() },
                        JsonSerializerOptions.Web, cancellationToken);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temporary, destination);
            }
            finally { File.Delete(temporary); }
        }
        finally { auditGate.Release(); }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuthorityAuditEvent>> ReadAuthorityAuditAsync(CancellationToken cancellationToken)
    {
        var index = await ReadAsync<AuthorityAuditIndex>(TransactionalAuditKey, cancellationToken);
        var result = index?.Events ?? [];
        await auditGate.WaitAsync(cancellationToken);
        try
        {
            string directory = path + ".authority-audit";
            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*.json").OrderBy(f => f, StringComparer.Ordinal))
                {
                    await using var stream = File.OpenRead(file);
                    var item = await JsonSerializer.DeserializeAsync<AuthorityAuditEvent>(stream, JsonSerializerOptions.Web, cancellationToken);
                    if (item is not null) result.Add(item);
                }
            }
            return result.OrderBy(entry => entry.AtUtc).ToArray();
        }
        finally { auditGate.Release(); }
    }

    public Task<DicomReleaseDecision> DecideDicomReleaseAsync(int accountId, Guid patientScope, Guid studyRecordId,
        string instanceUid, Func<ClinicalPatientState?, Task<DicomReleaseDecision>> decide, CancellationToken cancellationToken) =>
        ReadLockedAsync<ClinicalPatientState, DicomReleaseDecision>(ClinicalAccess.StateKey(patientScope), async state =>
        {
            var decision = await decide(state);
            if (decision is DicomReleaseDecision.InvalidSession or DicomReleaseDecision.Unverified) return decision;
            var entry = new DicomReleaseEvent(accountId, patientScope, studyRecordId, instanceUid,
                "DicomRelease", decision.ToString(), DateTimeOffset.UtcNow);
            string directory = path + ".dicom-release-audit";
            Directory.CreateDirectory(directory);
            string destination = Path.Combine(directory, $"{Guid.NewGuid():N}.json");
            string temporary = destination + ".tmp";
            try
            {
                // Chỉ công bố sự kiện hoàn chỉnh sau khi dữ liệu đã được đẩy xuống đĩa.
                await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                {
                    await JsonSerializer.SerializeAsync(file, entry, JsonSerializerOptions.Web, cancellationToken);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temporary, destination);
            }
            finally { File.Delete(temporary); }
            return decision;
        }, cancellationToken);

    public async Task<TResult> ReadLockedAsync<T, TResult>(string key, Func<T?, Task<TResult>> read,
        CancellationToken cancellationToken) where T : class
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var all = await LoadAsync(cancellationToken);
            return await read(all.TryGetValue(key, out var value) ? value.Deserialize<T>(JsonSerializerOptions.Web) : null);
        }
        finally { gate.Release(); }
    }

    public async Task<T?> ReadAsync<T>(string key, CancellationToken cancellationToken) where T : class
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var all = await LoadAsync(cancellationToken);
            return all.TryGetValue(key, out var value) ? value.Deserialize<T>(JsonSerializerOptions.Web) : null;
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<string>> KeysAsync(string prefix, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try { return (await LoadAsync(cancellationToken)).Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray(); }
        finally { gate.Release(); }
    }

    public async Task<TResult> ChangeAndAuditAsync<T, TResult>(string key,
        Func<T?, Task<(T? State, TResult Result, AuthorityAuditEvent? Audit)>> change,
        CancellationToken cancellationToken) where T : class
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var all = await LoadAsync(cancellationToken);
            var previous = all.TryGetValue(key, out var value) ? value.Deserialize<T>(JsonSerializerOptions.Web) : null;
            var (state, result, audit) = await change(previous);
            if (state is null) return result;
            if (audit is not null)
            {
                if (FailAuthorityAudit) throw new IOException("Simulated authority audit write failure.");
                var index = all.TryGetValue(TransactionalAuditKey, out var data)
                    ? data.Deserialize<AuthorityAuditIndex>(JsonSerializerOptions.Web)! : new([]);
                index.Events.Add(audit with { AtUtc = audit.AtUtc.ToUniversalTime() });
                all[TransactionalAuditKey] = JsonSerializer.SerializeToElement(index, JsonSerializerOptions.Web);
            }
            all[key] = JsonSerializer.SerializeToElement(state, JsonSerializerOptions.Web);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                {
                    await JsonSerializer.SerializeAsync(file, all, JsonSerializerOptions.Web, cancellationToken);
                    file.Flush(flushToDisk: true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (OnCommitBoundaryForTests is { } hook) await hook();
                await MoveWithRetryAsync(temporary, path, CancellationToken.None);
            }
            finally { File.Delete(temporary); }
            return result;
        }
        finally { gate.Release(); }
    }

    internal static async Task MoveWithRetryAsync(string source, string destination, CancellationToken cancellationToken)
    {
        int[] delaysMs = [5, 10, 20, 40, 80, 120];
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < delaysMs.Length &&
                (ex is UnauthorizedAccessException or IOException) && File.Exists(source))
            {
                await Task.Delay(delaysMs[attempt], cancellationToken);
            }
        }
    }

    private async Task<Dictionary<string, JsonElement>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return new(StringComparer.Ordinal);
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<Dictionary<string, JsonElement>>(stream, cancellationToken: cancellationToken)
            ?? throw new IOException("Invalid workflow storage.");
    }

    public void Dispose()
    {
        gate.Dispose();
        auditGate.Dispose();
    }
}
