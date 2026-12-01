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

internal interface IWorkflowStore
{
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
        CancellationToken cancellationToken) where T : class;
}

internal sealed class SqlWorkflowStore(Func<string> connectionString) : IWorkflowStore
{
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

    public async Task<TResult> ChangeLockedAsync<T, TResult>(string key, Func<T?, Task<(T? State, TResult Result)>> change,
        CancellationToken cancellationToken) where T : class
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var previous = await ReadAsync<T>(connection, transaction, key, cancellationToken);
        var (state, result) = await change(previous);
        if (state is not null)
        {
            var sql = previous is null
                ? "INSERT dbo.HospitalWorkflowState(StateKey, StateJson) VALUES(@key, @json)"
                : "UPDATE dbo.HospitalWorkflowState SET StateJson=@json WHERE StateKey=@key";
            using var update = new SqlCommand(sql, connection, transaction);
            update.Parameters.Add("@key", SqlDbType.NVarChar, 160).Value = key;
            update.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(state, JsonSerializerOptions.Web);
            await update.ExecuteNonQueryAsync(cancellationToken);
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
    private readonly SemaphoreSlim gate = new(1);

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

    public async Task<TResult> ChangeLockedAsync<T, TResult>(string key, Func<T?, Task<(T? State, TResult Result)>> change,
        CancellationToken cancellationToken) where T : class
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var all = await LoadAsync(cancellationToken);
            var previous = all.TryGetValue(key, out var value) ? value.Deserialize<T>(JsonSerializerOptions.Web) : null;
            var (state, result) = await change(previous);
            if (state is null) return result;
            all[key] = JsonSerializer.SerializeToElement(state, JsonSerializerOptions.Web);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                    await JsonSerializer.SerializeAsync(file, all, JsonSerializerOptions.Web, cancellationToken);
                File.Move(temporary, path, overwrite: true);
            }
            finally { File.Delete(temporary); }
            return result;
        }
        finally { gate.Release(); }
    }

    private async Task<Dictionary<string, JsonElement>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return new(StringComparer.Ordinal);
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<Dictionary<string, JsonElement>>(stream, cancellationToken: cancellationToken)
            ?? throw new IOException("Invalid workflow storage.");
    }

    public void Dispose() => gate.Dispose();
}
