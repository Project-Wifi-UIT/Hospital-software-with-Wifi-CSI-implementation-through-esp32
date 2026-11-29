using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace HospitalApi;

internal interface IWorkflowStore
{
    Task<T?> ReadAsync<T>(string key, CancellationToken cancellationToken) where T : class;
    Task<IReadOnlyList<string>> KeysAsync(string prefix, CancellationToken cancellationToken);
    Task<TResult> ReadLockedAsync<T, TResult>(string key, Func<T?, Task<TResult>> read, CancellationToken cancellationToken) where T : class;
    Task<TResult> ChangeAsync<T, TResult>(string key, Func<T?, (T? State, TResult Result)> change,
        CancellationToken cancellationToken) where T : class;
}

internal sealed class SqlWorkflowStore(Func<string> connectionString) : IWorkflowStore
{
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

    public async Task<TResult> ChangeAsync<T, TResult>(string key, Func<T?, (T? State, TResult Result)> change,
        CancellationToken cancellationToken) where T : class
    {
        await using var connection = new SqlConnection(connectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var previous = await ReadAsync<T>(connection, transaction, key, cancellationToken);
        var (state, result) = change(previous);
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

    public async Task<TResult> ChangeAsync<T, TResult>(string key, Func<T?, (T? State, TResult Result)> change,
        CancellationToken cancellationToken) where T : class
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var all = await LoadAsync(cancellationToken);
            var previous = all.TryGetValue(key, out var value) ? value.Deserialize<T>(JsonSerializerOptions.Web) : null;
            var (state, result) = change(previous);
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
