using System.Data;
using Microsoft.Data.SqlClient;

namespace HospitalEvidence;

internal sealed class EvidenceStore(IConfiguration config, ReceiptAuthority authority, TimeProvider clock)
{
    private readonly string connectionString = config["Evidence:Sql"] ?? throw new InvalidOperationException("Missing independent SQL connection.");
    private const string Columns = "EventId, RequestId, RecordedAtUtc, EventJson, EventHash, AcknowledgedAtUtc, KeyId, Tag";

    public async Task<(int Status, Receipt? Receipt)> Append(SubmittedEvent input, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var existing = await Find(connection, transaction, input.EventId, token);
        if (existing is not null)
            return VerifyRetry(existing, input, authority);
        var receipt = authority.Issue(input, clock.GetUtcNow());
        using var insert = new SqlCommand($"INSERT dbo.EvidenceEvents ({Columns}) VALUES (@id,@request,@recorded,@json,@hash,@ack,@key,@tag)", connection, transaction);
        insert.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = input.EventId;
        insert.Parameters.Add("@request", SqlDbType.UniqueIdentifier).Value = input.RequestId;
        insert.Parameters.Add("@recorded", SqlDbType.DateTimeOffset).Value = input.RecordedAtUtc;
        insert.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = input.EventJson;
        insert.Parameters.Add("@hash", SqlDbType.Char, 64).Value = receipt.EventHash;
        insert.Parameters.Add("@ack", SqlDbType.DateTimeOffset).Value = receipt.AcknowledgedAtUtc;
        insert.Parameters.Add("@key", SqlDbType.VarChar, 64).Value = receipt.KeyId;
        insert.Parameters.Add("@tag", SqlDbType.VarChar, 44).Value = receipt.Tag;
        await insert.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return (StatusCodes.Status200OK, receipt);
    }

    internal static (int Status, Receipt? Receipt) VerifyRetry(StoredEvidence existing, SubmittedEvent input, ReceiptAuthority authority)
    {
        if (!authority.Verify(existing)) return (StatusCodes.Status422UnprocessableEntity, null);
        if (existing.Event != input) return (StatusCodes.Status409Conflict, null);
        return (StatusCodes.Status200OK, existing.Receipt);
    }

    public async Task<StoredEvidence?> Find(Guid id, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        return await Find(connection, null, id, token);
    }

    private static async Task<StoredEvidence?> Find(SqlConnection connection, SqlTransaction? transaction, Guid id, CancellationToken token)
    {
        string lockHint = transaction is null ? "" : " WITH(UPDLOCK,HOLDLOCK)";
        using var command = new SqlCommand($"SELECT {Columns} FROM dbo.EvidenceEvents{lockHint} WHERE EventId=@id", connection, transaction);
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token) ? Read(reader) : null;
    }

    // Keyset paging avoids unstable offsets and includes independent-only rows even when the SQL tail was removed.
    public async Task<List<AuditEvidence>> List(DateTimeOffset from, DateTimeOffset until,
        DateTimeOffset? cursorTime, Guid? cursorId, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        using var command = new SqlCommand($"""
            SELECT TOP(100) {Columns} FROM dbo.EvidenceEvents
            WHERE RecordedAtUtc >= @from AND RecordedAtUtc < @until AND
              (@cursor IS NULL OR RecordedAtUtc > @cursor OR (RecordedAtUtc = @cursor AND EventId > @id))
            ORDER BY RecordedAtUtc, EventId
            """, connection);
        command.Parameters.Add("@from", SqlDbType.DateTimeOffset).Value = from;
        command.Parameters.Add("@until", SqlDbType.DateTimeOffset).Value = until;
        command.Parameters.Add("@cursor", SqlDbType.DateTimeOffset).Value = (object?)cursorTime ?? DBNull.Value;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = (object?)cursorId ?? DBNull.Value;
        using var reader = await command.ExecuteReaderAsync(token);
        var values = new List<AuditEvidence>();
        while (await reader.ReadAsync(token))
        {
            var row = Read(reader);
            values.Add(new(row.Event, row.Receipt, authority.Verify(row)));
        }
        return values;
    }

    private static StoredEvidence Read(SqlDataReader reader)
    {
        var id = reader.GetGuid(0);
        return new(new(id, reader.GetGuid(1), reader.GetDateTimeOffset(2), reader.GetString(3)),
            new(id, reader.GetString(4), reader.GetDateTimeOffset(5), reader.GetString(6), reader.GetString(7)));
    }

    public async Task<List<AuditEvidence>> Outcomes(Guid requestId, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        using var command = new SqlCommand($"""
            SELECT {Columns} FROM dbo.EvidenceEvents
            WHERE RequestId=@request
            """, connection);
        command.Parameters.Add("@request", SqlDbType.UniqueIdentifier).Value = requestId;
        using var reader = await command.ExecuteReaderAsync(token);
        var rows = new List<AuditEvidence>();
        while (await reader.ReadAsync(token))
        {
            var row = Read(reader);
            if (row.Event.HasType("outcome")) rows.Add(new(row.Event, row.Receipt, authority.Verify(row)));
        }
        return rows;
    }
}
