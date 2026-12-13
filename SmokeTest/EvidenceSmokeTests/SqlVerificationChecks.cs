using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HospitalEvidence;
using Microsoft.Data.SqlClient;

internal static class SqlVerificationChecks
{
    public static string TestConnection(string variable, string expectedDatabase, int expectedPort)
    {
        var input = Environment.GetEnvironmentVariable(variable) ?? throw new InvalidOperationException($"Missing {variable}.");
        var connection = new SqlConnectionStringBuilder(input);
        string source = connection.DataSource;
        if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) source = source[4..];
        if (!connection.InitialCatalog.Equals(expectedDatabase, StringComparison.OrdinalIgnoreCase) ||
            !(source.Equals($"127.0.0.1,{expectedPort}", StringComparison.OrdinalIgnoreCase) ||
              source.Equals($"localhost,{expectedPort}", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Expected {expectedDatabase} on local synthetic port {expectedPort}.");
        return connection.ConnectionString;
    }

    public static async Task Run(HttpClient writer, HttpClient auditor, CancellationToken token)
    {
        var writerSql = TestConnection("AUDIT_TEST_HOSPITAL_WRITER_SQL", "HospitalAuditSynthetic", 22433);
        var readerSql = TestConnection("AUDIT_TEST_HOSPITAL_READER_SQL", "HospitalAuditSynthetic", 22433);
        await using var db = new SqlConnection(readerSql);
        await db.OpenAsync(token);
        var requestId = Guid.NewGuid();
        var time = DateTimeOffset.UtcNow;
        var decision = Create("decision", time);
        var outcome = Create("outcome", time.AddTicks(10));
        var first = await Submit(decision);
        var replay = await Submit(decision);
        if (first != replay) throw new InvalidOperationException("Retry did not return the original durable receipt.");
        Console.WriteLine("PASS identical event retry returns original receipt");
        using var conflict = await writer.PostAsJsonAsync("events",
            decision with { EventJson = decision.EventJson.Replace("synthetic", "different") }, token);
        if (conflict.StatusCode != HttpStatusCode.Conflict) throw new InvalidOperationException("Conflicting event ID accepted.");
        Console.WriteLine("PASS conflicting retry rejected");
        await Mirror(decision);
        await ExpectReport(time, 1, "api_outcome_unknown", requestId);

        var receipt = await Submit(outcome);
        using var altered = await writer.PostAsJsonAsync("receipts/verify",
            new VerifyRequest(receipt.EventId, receipt.EventHash, receipt with { Tag = Convert.ToBase64String(new byte[32]) }), token);
        if (altered.StatusCode != HttpStatusCode.UnprocessableEntity) throw new InvalidOperationException("Altered receipt accepted remotely.");
        Console.WriteLine("PASS remote verifier rejects altered receipt");
        await ExpectReport(time, 0);
        await ExpectReport(outcome.RecordedAtUtc, 1, "sql_copy_missing", outcome.EventId);
        await Mirror(outcome);
        await ExpectReport(outcome.RecordedAtUtc, 0);

        var summary = SummaryFixtures.Create(Guid.NewGuid(), time.AddTicks(20));
        var summaryReceipt = await Submit(summary);
        if (await Submit(summary) != summaryReceipt) throw new InvalidOperationException("Summary retry receipt changed.");
        Console.WriteLine("PASS summary retry returns original verified receipt");
        await Mirror(summary);
        await ExpectReport(summary.RecordedAtUtc, 0);

        var secondSummary = SummaryFixtures.Create(Guid.NewGuid(), time.AddTicks(30));
        await Submit(secondSummary);
        // Insert a divergent mirror so the fixture can exercise tampering with append-only permissions.
        await Mirror(SummaryFixtures.Edit(secondSummary, "rejectedCount", 124));
        await ExpectReport(secondSummary.RecordedAtUtc, 1, "integrity_mismatch", secondSummary.EventId);

        SubmittedEvent Create(string type, DateTimeOffset recordedAtUtc)
        {
            var eventId = Guid.NewGuid();
            var json = JsonSerializer.Serialize(new { eventId, requestId, recordedAtUtc, eventType = type, reason = "synthetic" });
            return new(eventId, requestId, recordedAtUtc, json);
        }

        async Task<Receipt> Submit(SubmittedEvent item)
        {
            using var result = await writer.PostAsJsonAsync("events", item, token);
            result.EnsureSuccessStatusCode();
            var signed = await result.Content.ReadFromJsonAsync<Receipt>(token)
                ?? throw new InvalidDataException("Evidence receipt missing.");
            using var verified = await writer.PostAsJsonAsync("receipts/verify",
                new VerifyRequest(item.EventId, item.Hash(), signed), token);
            if (verified.StatusCode != HttpStatusCode.NoContent) throw new InvalidOperationException("Stored receipt failed verification.");
            return signed;
        }

        async Task Mirror(SubmittedEvent item)
        {
            await using var hospital = new SqlConnection(writerSql);
            await hospital.OpenAsync(token);
            using var cmd = new SqlCommand("""
                INSERT dbo.ClinicalRecordAccessEvents (EventId,RequestId,RecordedAtUtc,EventJson,EvidenceAcknowledged)
                VALUES (@id,@request,@at,@json,1)
                """, hospital);
            cmd.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = item.EventId;
            cmd.Parameters.Add("@request", SqlDbType.UniqueIdentifier).Value = item.RequestId;
            cmd.Parameters.Add("@at", SqlDbType.DateTimeOffset).Value = item.RecordedAtUtc;
            cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = item.EventJson;
            await cmd.ExecuteNonQueryAsync(token);
        }

        async Task ExpectReport(DateTimeOffset start, int exit, string? expected = null, Guid? expectedId = null)
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture);
            var console = Console.Out;
            int status;
            try
            {
                Console.SetOut(output);
                status = await AuditVerifier.Compare(db, auditor, start, start.AddTicks(1));
            }
            finally { Console.SetOut(console); }
            var report = output.ToString();
            if (status != exit || expected is not null &&
                (!report.Contains(expected, StringComparison.Ordinal) || !report.Contains(expectedId!.Value.ToString("D"), StringComparison.Ordinal)))
                throw new InvalidOperationException("Unexpected verifier report: " + report);
            Console.WriteLine("PASS verifier " + (expected ?? "clean cross-window comparison"));
        }
    }
}
