using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalEvidence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

internal static class SummaryFixtures
{
    public static SubmittedEvent Create(Guid eventId, DateTimeOffset recordedAtUtc)
    {
        var json = JsonSerializer.Serialize(new
        {
            eventId, requestId = eventId, recordedAtUtc, eventType = "rate_limit_summary",
            intervalStartUtc = recordedAtUtc.AddMinutes(-1), intervalEndUtc = recordedAtUtc, rejectedCount = 123L,
            stage = "rate_limited", reason = "rate_limited_overflow"
        });
        return new(eventId, eventId, recordedAtUtc, json);
    }

    public static SubmittedEvent Edit(SubmittedEvent item, string field, JsonNode? value)
    {
        var json = JsonNode.Parse(item.EventJson)!.AsObject();
        if (value is null) json.Remove(field);
        else json[field] = value;
        return item with { EventJson = json.ToJsonString() };
    }
}

internal static class VerifierChecks
{
    private sealed class HospitalReader(SubmittedEvent[] rows) : IHospitalEventReader
    {
        public async IAsyncEnumerable<SubmittedEvent> ReadRangeAsync(DateTimeOffset from, DateTimeOffset until)
        {
            await Task.CompletedTask;
            foreach (var row in rows.Where(row => from <= row.RecordedAtUtc && row.RecordedAtUtc < until))
                yield return row;
        }

        public Task<SubmittedEvent?> FindAsync(Guid id) => Task.FromResult(rows.SingleOrDefault(row => row.EventId == id));
        public Task<bool> HasOutcomeAsync(Guid requestId) =>
            Task.FromResult(rows.Any(row => row.RequestId == requestId && row.HasType("outcome")));
    }

    public static async Task Run(ReceiptAuthority authority, DateTimeOffset now, SubmittedEvent decision,
        SubmittedEvent outcome, SubmittedEvent summary)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(now.AddHours(-1), now.AddHours(1));
        // Windows TLS needs the private key in a key container.
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null,
            OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, options => options.UseHttps(certificate)));
        await using var app = builder.Build();
        var prefix = app.MapGroup("/evidence-prefix/audit");
        AuditEvidence[] independent = [];
        prefix.MapGet("/events", (DateTimeOffset from, DateTimeOffset until) =>
            independent.Where(row => from <= row.Event.RecordedAtUtc && row.Event.RecordedAtUtc < until));
        prefix.MapGet("/events/{id:guid}", (Guid id) =>
            independent.SingleOrDefault(row => row.Event.EventId == id) is { } row ? Results.Ok(row) : Results.NotFound());
        prefix.MapGet("/requests/{id:guid}/outcomes", (Guid id) =>
            independent.Where(row => row.Event.RequestId == id && row.Event.HasType("outcome")));
        await app.StartAsync();
        using var handler = new HttpClientHandler
        {
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, server, _, _) => certificate.Equals(server)
        };
        using var http = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.Single() + "/evidence-prefix/") };

        await Expect("individual decision and outcome under prefix", [decision, outcome], [decision, outcome]);
        await Expect("summary needs no outcome", [summary], [summary]);
        var laterOutcome = SummaryFixtures.Edit(outcome, "recordedAtUtc", now.AddSeconds(2)) with { RecordedAtUtc = now.AddSeconds(2) };
        await Expect("cross-window outcome under prefix", [decision, laterOutcome], [decision, laterOutcome]);
        var changed = SummaryFixtures.Edit(summary, "rejectedCount", 124);
        await Expect("changed count", [changed], [summary], "integrity_mismatch");
        await Expect("changed interval start", [SummaryFixtures.Edit(summary, "intervalStartUtc", now.AddMinutes(-2))],
            [summary], "integrity_mismatch");
        await Expect("changed interval end", [SummaryFixtures.Edit(summary, "intervalEndUtc", now.AddSeconds(-1))],
            [summary], "integrity_mismatch");
        var premature = SummaryFixtures.Edit(summary, "intervalEndUtc", now.AddSeconds(1));
        await Expect("prematurely closed hospital summary", [premature], [summary],
            "malformed_hospital_event", "integrity_mismatch");
        await Expect("prematurely closed independent summary", [summary], [premature],
            "malformed_independent_event", "independent_receipt_invalid", "integrity_mismatch");
        await Expect("both sides prematurely closed", [premature], [premature],
            "malformed_hospital_event", "malformed_independent_event", "independent_receipt_invalid");
        await Expect("missing hospital summary", [], [summary], "sql_copy_missing");
        await Expect("missing independent summary", [summary], [], "independent_copy_missing");
        await Expect("changed timestamp offset", [summary with { RecordedAtUtc = now.ToOffset(TimeSpan.FromHours(7)) }],
            [summary], "malformed_hospital_event", "integrity_mismatch");
        var malformed = SummaryFixtures.Edit(summary, "eventType", null);
        await Expect("missing hospital type", [malformed], [summary], "malformed_hospital_event", "integrity_mismatch");
        await Expect("malformed hospital fallback", [malformed with { RecordedAtUtc = now.AddDays(1) }],
            [summary], "malformed_hospital_event", "integrity_mismatch");
        await Expect("bad independent count", [summary], [SummaryFixtures.Edit(summary, "rejectedCount", 0)],
            "malformed_independent_event", "independent_receipt_invalid", "integrity_mismatch");
        await Expect("malformed independent fallback", [summary], [malformed with { RecordedAtUtc = now.AddDays(1) }],
            "malformed_independent_event", "independent_receipt_invalid", "integrity_mismatch");

        var error = Console.Error;
        using var usage = new StringWriter();
        try
        {
            Console.SetError(usage);
            if (await AuditVerifier.Run([now.ToOffset(TimeSpan.FromHours(7)).ToString("O"), now.AddDays(1).ToString("O")]) != 2 ||
                !usage.ToString().Contains("Usage:", StringComparison.Ordinal))
                throw new InvalidOperationException("Expected UTC argument validation before verifier configuration.");
        }
        finally { Console.SetError(error); }
        Console.WriteLine("PASS verifier rejects non-UTC CLI range");

        async Task Expect(string name, SubmittedEvent[] hospital, SubmittedEvent[] evidence, params string[] expected)
        {
            independent = evidence.Select(item =>
            {
                var receipt = authority.Issue(item, now);
                return new AuditEvidence(item, receipt, authority.Verify(new(item, receipt)));
            }).ToArray();
            using var output = new StringWriter(CultureInfo.InvariantCulture);
            var console = Console.Out;
            int status;
            try
            {
                Console.SetOut(output);
                status = await AuditVerifier.Compare(new HospitalReader(hospital), http, now, now.AddTicks(1));
            }
            finally { Console.SetOut(console); }
            var report = output.ToString();
            var findings = report.Split(Environment.NewLine).Where(line => line.StartsWith('{'))
                .Select(line => JsonNode.Parse(line)!.AsObject()).ToArray();
            if (status != (expected.Length == 0 ? 0 : 1) ||
                !findings.Select(row => row["finding"]!.GetValue<string>()).Order().SequenceEqual(expected.Order()) ||
                findings.Any(row => row["eventId"]?.GetValue<Guid>() != summary.EventId))
                throw new InvalidOperationException($"{name}: unexpected verifier report {report}");
            Console.WriteLine("PASS verifier " + name);
        }
    }
}
