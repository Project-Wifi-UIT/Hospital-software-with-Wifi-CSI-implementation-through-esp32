using System.Data;
using System.Globalization;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace HospitalEvidence;

internal static class AuditVerifier
{
    // stdout contains identifiers and findings only. Exits 0 clean, 1 findings, 2 unavailable/incomplete.
    public static async Task<int> Run(string[] args)
    {
        if (args.Length != 2 ||
            !DateTimeOffset.TryParseExact(args[0], "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ||
            !DateTimeOffset.TryParseExact(args[1], "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var until) ||
            from.Offset != TimeSpan.Zero || until.Offset != TimeSpan.Zero || from >= until)
        {
            Console.Error.WriteLine("Usage: verify <inclusive-from:O> <exclusive-until:O>");
            return 2;
        }
        try
        {
            string sql = Required("EVIDENCE_VERIFY_HOSPITAL_SQL");
            var url = new Uri(Required("EVIDENCE_VERIFY_URL"), UriKind.Absolute);
            if (url.Scheme != "https" || !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query) ||
                !string.IsNullOrEmpty(url.Fragment))
                throw new InvalidOperationException("HTTPS evidence origin required.");
            using var certificate = LoadClientCertificate(Required("EVIDENCE_VERIFY_PFX"),
                Environment.GetEnvironmentVariable("EVIDENCE_VERIFY_PFX_PASSWORD"));
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
            handler.ClientCertificates.Add(certificate);
            if (Environment.GetEnvironmentVariable("EVIDENCE_VERIFY_SERVER_PIN") is { Length: > 0 } pin)
            {
                handler.ServerCertificateCustomValidationCallback = (_, server, _, errors) => server is not null &&
                    (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0 &&
                    server.NotBefore.ToUniversalTime() <= DateTime.UtcNow && DateTime.UtcNow < server.NotAfter.ToUniversalTime() &&
                    server.GetCertHashString(HashAlgorithmName.SHA256).Equals(pin, StringComparison.OrdinalIgnoreCase);
            }
            using var http = new HttpClient(handler) { BaseAddress = new Uri(url.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute) };
            await using var db = new SqlConnection(sql);
            await db.OpenAsync();
            return await Compare(db, http, from, until);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"verification_incomplete ({ex.GetType().Name})");
            return 2;
        }
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name) ??
        throw new InvalidOperationException("Missing verifier setting: " + name);

    internal static X509Certificate2 LoadClientCertificate(string path, string? password) =>
        X509CertificateLoader.LoadPkcs12FromFile(path, password,
            OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet);

    internal static Task<int> Compare(SqlConnection db, HttpClient http, DateTimeOffset from, DateTimeOffset until) =>
        Compare(new SqlHospitalEventReader(db), http, from, until);

    internal static async Task<int> Compare(IHospitalEventReader hospitalReader, HttpClient http, DateTimeOffset from, DateTimeOffset until)
    {
        int findings = 0;
        var hospital = new Dictionary<Guid, SubmittedEvent>();
        var decisions = new HashSet<Guid>();
        var confirmedOutcomes = new HashSet<Guid>();
        await foreach (var row in hospitalReader.ReadRangeAsync(from, until))
        {
            if (!hospital.TryAdd(row.EventId, row) || !row.IsValid()) Finding("malformed_hospital_event", row.EventId);
            else if (row.HasType("decision")) decisions.Add(row.RequestId);
        }
        string path = "audit/events?from=" + Encode(from) + "&until=" + Encode(until);
        string pageUrl = path;
        var seen = new HashSet<Guid>();
        while (true)
        {
            var page = await http.GetFromJsonAsync<List<AuditEvidence>>(pageUrl) ??
                throw new InvalidDataException("Missing evidence page.");
            foreach (var row in page)
            {
                var id = row.Event.EventId;
                if (!seen.Add(id)) throw new InvalidDataException("Duplicate evidence event.");
                InspectIndependent(row, id);
                if (!hospital.Remove(id, out var local))
                {
                    // A modified timestamp may have moved the hospital copy outside the verification interval.
                    local = await hospitalReader.FindAsync(id);
                    if (local is not null && !local.IsValid()) Finding("malformed_hospital_event", id);
                }
                if (local is null) Finding("sql_copy_missing", id);
                else CompareCopies(local, row.Event);
            }
            if (page.Count < 100) break;
            var last = page[^1].Event;
            pageUrl = path + "&cursorTime=" + Encode(last.RecordedAtUtc) + "&cursorId=" + last.EventId.ToString("D");
        }
        foreach (var local in hospital.Values)
        {
            using var response = await http.GetAsync("audit/events/" + local.EventId.ToString("D"));
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                Finding("independent_copy_missing", local.EventId);
            else
            {
                response.EnsureSuccessStatusCode();
                var original = await response.Content.ReadFromJsonAsync<AuditEvidence>() ??
                    throw new InvalidDataException("Missing evidence record.");
                InspectIndependent(original, local.EventId);
                CompareCopies(local, original.Event);
            }
        }
        foreach (var requestId in decisions.Except(confirmedOutcomes))
        {
            // A decision near the window boundary can have a perfectly valid outcome in the following interval.
            var outcomes = await http.GetFromJsonAsync<List<AuditEvidence>>("audit/requests/" + requestId.ToString("D") + "/outcomes")
                ?? throw new InvalidDataException("Missing outcome lookup response.");
            bool confirmed = outcomes.Any(row => row.Verified && row.Event.RequestId == requestId && row.Event.HasType("outcome"));
            if (confirmed) continue;
            bool localOutcome = await hospitalReader.HasOutcomeAsync(requestId);
            var status = localOutcome ? "api_outcome_unconfirmed" : "api_outcome_unknown";
            Console.WriteLine(JsonSerializer.Serialize(new { finding = status, requestId }));
            findings++;
        }
        Console.WriteLine($"verification_complete findings={findings}");
        return findings == 0 ? 0 : 1;

        void InspectIndependent(AuditEvidence row, Guid id)
        {
            bool valid = row.Event.IsValid();
            if (!valid) Finding("malformed_independent_event", id);
            if (!row.Verified) Finding("independent_receipt_invalid", id);
            if (!valid || !row.Verified || row.Event.EventId != id) return;
            if (row.Event.HasType("decision")) decisions.Add(row.Event.RequestId);
            else if (row.Event.HasType("outcome")) confirmedOutcomes.Add(row.Event.RequestId);
        }

        void CompareCopies(SubmittedEvent local, SubmittedEvent independent)
        {
            if (local != independent || (local.TryParseSummary(out var localSummary) &&
                independent.TryParseSummary(out var independentSummary) && localSummary != independentSummary))
                Finding("integrity_mismatch", local.EventId);
        }

        void Finding(string type, Guid id)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { finding = type, eventId = id }));
            findings++;
        }
    }

    private static string Encode(DateTimeOffset value) =>
        Uri.EscapeDataString(value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

}

internal interface IHospitalEventReader
{
    IAsyncEnumerable<SubmittedEvent> ReadRangeAsync(DateTimeOffset from, DateTimeOffset until);
    Task<SubmittedEvent?> FindAsync(Guid id);
    Task<bool> HasOutcomeAsync(Guid requestId);
}

internal sealed class SqlHospitalEventReader(SqlConnection db) : IHospitalEventReader
{
    public async IAsyncEnumerable<SubmittedEvent> ReadRangeAsync(DateTimeOffset from, DateTimeOffset until)
    {
        using (var query = new SqlCommand("""
            SELECT EventId, RequestId, RecordedAtUtc, EventJson FROM dbo.ClinicalRecordAccessEvents
            WHERE RecordedAtUtc >= @from AND RecordedAtUtc < @until
            """, db))
        {
            query.Parameters.Add("@from", SqlDbType.DateTimeOffset).Value = from;
            query.Parameters.Add("@until", SqlDbType.DateTimeOffset).Value = until;
            using var reader = await query.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                yield return Read(reader);
            }
        }
    }

    public async Task<SubmittedEvent?> FindAsync(Guid id)
    {
        using var query = new SqlCommand("SELECT EventId, RequestId, RecordedAtUtc, EventJson FROM dbo.ClinicalRecordAccessEvents WHERE EventId=@id", db);
        query.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        using var reader = await query.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    public async Task<bool> HasOutcomeAsync(Guid requestId)
    {
        using var query = new SqlCommand("""
            SELECT EventId, RequestId, RecordedAtUtc, EventJson FROM dbo.ClinicalRecordAccessEvents
            WHERE RequestId=@request
            """, db);
        query.Parameters.Add("@request", SqlDbType.UniqueIdentifier).Value = requestId;
        using var reader = await query.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            if (Read(reader).HasType("outcome")) return true;
        return false;
    }

    private static SubmittedEvent Read(SqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetGuid(1), reader.GetDateTimeOffset(2), reader.GetString(3));
}
