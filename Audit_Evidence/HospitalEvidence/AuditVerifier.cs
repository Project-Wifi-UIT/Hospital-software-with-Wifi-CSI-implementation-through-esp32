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
            !DateTimeOffset.TryParseExact(args[1], "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var until) || from >= until)
        {
            Console.Error.WriteLine("Usage: verify <inclusive-from:O> <exclusive-until:O>");
            return 2;
        }
        try
        {
            string sql = Required("EVIDENCE_VERIFY_HOSPITAL_SQL");
            var url = new Uri(Required("EVIDENCE_VERIFY_URL"), UriKind.Absolute);
            if (url.Scheme != "https" || !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query))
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
            using var http = new HttpClient(handler) { BaseAddress = url };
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

    internal static async Task<int> Compare(SqlConnection db, HttpClient http, DateTimeOffset from, DateTimeOffset until)
    {
        var hospital = new Dictionary<Guid, SubmittedEvent>();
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
                var row = Read(reader);
                hospital.Add(row.EventId, row);
            }
        }
        int findings = 0;
        var decisions = new HashSet<Guid>();
        var confirmedOutcomes = new HashSet<Guid>();
        foreach (var row in hospital.Values)
            if (row.HasType("decision")) decisions.Add(row.RequestId);
        string path = "/audit/events?from=" + Encode(from) + "&until=" + Encode(until);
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
                if (!row.Verified) Finding("independent_receipt_invalid", id);
                else if (row.Event.HasType("decision")) decisions.Add(row.Event.RequestId);
                else if (row.Event.HasType("outcome")) confirmedOutcomes.Add(row.Event.RequestId);
                if (!hospital.Remove(id, out var local))
                {
                    // A modified timestamp may have moved the hospital copy outside the verification interval.
                    local = await FindLocal(db, id);
                }
                if (local is null) Finding("sql_copy_missing", id);
                else if (local != row.Event) Finding("integrity_mismatch", id);
            }
            if (page.Count < 100) break;
            var last = page[^1].Event;
            pageUrl = path + "&cursorTime=" + Encode(last.RecordedAtUtc) + "&cursorId=" + last.EventId.ToString("D");
        }
        foreach (var local in hospital.Values)
        {
            using var response = await http.GetAsync("/audit/events/" + local.EventId.ToString("D"));
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                Finding("independent_copy_missing", local.EventId);
            else
            {
                response.EnsureSuccessStatusCode();
                var original = await response.Content.ReadFromJsonAsync<AuditEvidence>() ??
                    throw new InvalidDataException("Missing evidence record.");
                if (!original.Verified) Finding("independent_receipt_invalid", local.EventId);
                if (original.Event != local) Finding("integrity_mismatch", local.EventId);
            }
        }
        foreach (var requestId in decisions.Except(confirmedOutcomes))
        {
            // A decision near the window boundary can have a perfectly valid outcome in the following interval.
            var outcomes = await http.GetFromJsonAsync<List<AuditEvidence>>("/audit/requests/" + requestId.ToString("D") + "/outcomes")
                ?? throw new InvalidDataException("Missing outcome lookup response.");
            bool confirmed = outcomes.Any(row => row.Verified && row.Event.RequestId == requestId && row.Event.HasType("outcome"));
            if (confirmed) continue;
            bool localOutcome = await HasLocalOutcome(db, requestId);
            var status = localOutcome ? "api_outcome_unconfirmed" : "api_outcome_unknown";
            Console.WriteLine(JsonSerializer.Serialize(new { finding = status, requestId }));
            findings++;
        }
        Console.WriteLine($"verification_complete findings={findings}");
        return findings == 0 ? 0 : 1;

        void Finding(string type, Guid id)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { finding = type, eventId = id }));
            findings++;
        }
    }

    private static string Encode(DateTimeOffset value) =>
        Uri.EscapeDataString(value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    private static async Task<SubmittedEvent?> FindLocal(SqlConnection db, Guid id)
    {
        using var query = new SqlCommand("SELECT EventId, RequestId, RecordedAtUtc, EventJson FROM dbo.ClinicalRecordAccessEvents WHERE EventId=@id", db);
        query.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        using var reader = await query.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    private static async Task<bool> HasLocalOutcome(SqlConnection db, Guid requestId)
    {
        using var query = new SqlCommand("""
            SELECT EventId, RequestId, RecordedAtUtc, EventJson FROM dbo.ClinicalRecordAccessEvents
            WHERE RequestId=@request AND JSON_VALUE(EventJson,'$.eventType')='outcome'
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
