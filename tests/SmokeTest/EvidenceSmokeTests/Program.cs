using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalApi;
using HospitalEvidence;
using Microsoft.Extensions.Configuration;

var requestId = Guid.NewGuid();
var eventId = Guid.NewGuid();
var now = DateTimeOffset.UtcNow;
var json = JsonSerializer.Serialize(new { eventId, requestId, recordedAtUtc = now, eventType = "decision", reason = "grant_expired" });
var input = new SubmittedEvent(eventId, requestId, now, json);
string firstKey = "fixture_" + Guid.NewGuid().ToString("N");
string secondKey = "fixture_" + Guid.NewGuid().ToString("N");
var secret = RandomNumberGenerator.GetBytes(32);
Environment.SetEnvironmentVariable("EVIDENCE_HMAC_" + firstKey, Convert.ToBase64String(secret));
Environment.SetEnvironmentVariable("EVIDENCE_HMAC_" + secondKey, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
try
{
    using var authority = Configure(firstKey);
    var receipt = authority.Issue(input, now);
    Check(input.IsValid() && input.HasType("decision"), "valid event envelope and type");
    Check(!input.HasType("outcome"), "decision is distinguishable from API outcome");
    Check(!(input with { RequestId = Guid.NewGuid() }).IsValid(), "reject mismatched request ID");
    Check(!(input with { EventJson = json.Insert(1, "\"eventType\":\"outcome\",") }).IsValid(), "reject duplicate JSON field");
    Check(authority.Verify(new(input, receipt)), "authentic receipt");
    Check(receipt.EventHash == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))), "hash covers immutable UTF-8 bytes");
    Check(!authority.Verify(new(input with { EventJson = json.Replace("grant_expired", "grant_allowed") }, receipt)), "detect modified decision");
    Check(!authority.Verify(new(input, receipt with { AcknowledgedAtUtc = now.AddMilliseconds(1) })), "detect changed acknowledgment time");
    Check(!authority.Verify(new(input, receipt with { Tag = Convert.ToBase64String(new byte[32]) })), "reject incorrect MAC");
    Check(!authority.Verify(new(input, receipt with { KeyId = secondKey })), "reject swapped signing key ID");
    Check(!authority.Verify(new(input, receipt with { KeyId = "missing" })), "reject unknown signing key");
    using var rotated = Configure(secondKey);
    Check(rotated.Verify(new(input, receipt)), "verify old receipt after routine key rotation");
    var latest = rotated.Issue(input, now.AddMinutes(2));
    Check(latest.KeyId == secondKey && rotated.Verify(new(input, latest)), "issue with new active key");
    var outcomeId = Guid.NewGuid();
    var outcome = SummaryFixtures.Edit(input, "eventId", outcomeId) with { EventId = outcomeId };
    outcome = SummaryFixtures.Edit(outcome, "eventType", "outcome");
    var summary = SummaryFixtures.Create(Guid.NewGuid(), now);
    Check(outcome.HasType("outcome"), "historical minimal outcome");
    Check(summary.TryParseSummary(out var metadata) && metadata == new RateLimitSummaryInfo(now.AddMinutes(-1), now, 123),
        "closed summary exposes count and interval");
    foreach (var item in new[] { input, outcome, summary })
    {
        var original = authority.Issue(item, now);
        var retry = EvidenceStore.VerifyRetry(new(item, original), item, rotated);
        Check(retry == (200, original), "retry returns original verified receipt after rotation for " +
            JsonNode.Parse(item.EventJson)!["eventType"]);
    }
    var shifted = now.ToOffset(TimeSpan.FromHours(7));
    var shiftedEvent = input with { RecordedAtUtc = shifted };
    var shiftedReceipt = receipt with { AcknowledgedAtUtc = shifted };
    Check(shiftedEvent != input && !shiftedEvent.IsValid(), "reject same event instant with a non-UTC offset");
    Check(shiftedReceipt != receipt && !authority.Verify(new(input, shiftedReceipt)), "reject same receipt instant with a non-UTC offset");
    Check(!SummaryFixtures.Edit(input, "eventType", null).IsValid(), "reject missing event type");
    Check(!SummaryFixtures.Edit(input, "eventType", "unknown").IsValid(), "reject unknown event type");
    Check(!SummaryFixtures.Edit(input, "recordedAtUtc", shifted).IsValid(), "reject non-UTC payload timestamp");
    Check(!SummaryFixtures.Edit(summary, "intervalStartUtc", shifted.AddMinutes(-1)).IsValid(), "reject non-UTC interval start");
    Check(!SummaryFixtures.Edit(summary, "intervalEndUtc", shifted).IsValid(), "reject non-UTC interval end");
    Check(!SummaryFixtures.Edit(summary, "intervalStartUtc", now).IsValid(), "reject empty interval");
    Check(!SummaryFixtures.Edit(summary, "intervalStartUtc", now.AddTicks(1)).IsValid(), "reject reversed interval");
    Check(!SummaryFixtures.Edit(summary, "intervalEndUtc", now.AddTicks(1)).IsValid(), "reject prematurely closed summary");
    foreach (var count in new JsonNode[] { 0, -1, 1.5, "123" })
        Check(!SummaryFixtures.Edit(summary, "rejectedCount", count).IsValid(), "reject invalid summary count " + count.ToJsonString());
    var otherId = Guid.NewGuid();
    Check(!(SummaryFixtures.Edit(summary, "requestId", otherId) with { RequestId = otherId }).IsValid(), "reject individual request ID on summary");
    foreach (var field in new[] { "requestIds", "supportIds", "items", "individualIds" })
        Check(!SummaryFixtures.Edit(summary, field, new JsonArray()).IsValid(), "reject summary collection " + field);
    Check(!(summary with { EventJson = summary.EventJson.Insert(1, "\"REJECTEDCOUNT\":1,") }).IsValid(), "reject case-insensitive duplicate field");

    await VerifierChecks.Run(authority, now, input, outcome, summary);
    var assistantContext = new PatientAssistantAuditContext(Guid.NewGuid(), "BN-202601", "qa", "allowed",
        "guard", "qa_allowed", "allowed", null, null);
    var assistantDecisionSubmission = AuditEventFactory.CreateAssistantDecision(assistantContext, now);
    var assistantOutcomeSubmission = AuditEventFactory.CreateAssistantOutcome(assistantContext with
    {
        Stage = "response",
        Reason = "response_finished",
        ResponseId = "mistral-response-1",
        HttpStatus = 200
    }, now);
    var assistantDecision = ToSubmittedEvent(assistantDecisionSubmission);
    var assistantOutcome = ToSubmittedEvent(assistantOutcomeSubmission);
    foreach (var (submission, item) in new[]
             {
                 (assistantDecisionSubmission, assistantDecision),
                 (assistantOutcomeSubmission, assistantOutcome)
             })
    {
        var assistantReceipt = authority.Issue(item, now);
        Check(item.IsValid() && authority.Verify(new(item, assistantReceipt)) &&
            EvidenceStore.VerifyRetry(new(item, assistantReceipt), item, rotated) == (200, assistantReceipt),
            $"Actual API PatientAssistant {JsonNode.Parse(submission.EventJson)!["eventType"]} event passes evidence issue, verify, and retry");
    }
    await VerifierChecks.Run(authority, now, assistantDecision, assistantOutcome, summary);
    bool rejected = false;
    try { authority.Issue(input, now.AddMinutes(3)); }
    catch (InvalidOperationException) { rejected = true; }
    Check(rejected, "expired key cannot issue");
}
finally
{
    Environment.SetEnvironmentVariable("EVIDENCE_HMAC_" + firstKey, null);
    Environment.SetEnvironmentVariable("EVIDENCE_HMAC_" + secondKey, null);
    CryptographicOperations.ZeroMemory(secret);
}

if (args.Length != 0 && args is not ["--sql"])
    throw new ArgumentException("Expected no arguments or --sql for the local integration checks.");
await CertificateChecks.Run(args is ["--sql"]);

static SubmittedEvent ToSubmittedEvent(EvidenceSubmission submission) =>
    new(submission.EventId, submission.RequestId, submission.RecordedAtUtc, submission.EventJson);

ReceiptAuthority Configure(string active)
{
    var settings = new Dictionary<string, string?>
    {
        ["Evidence:ActiveKey"] = active,
        [$"Evidence:Keys:{firstKey}:FromUtc"] = now.AddHours(-1).ToString("O"),
        [$"Evidence:Keys:{firstKey}:UntilUtc"] = now.AddMinutes(1).ToString("O"),
        [$"Evidence:Keys:{secondKey}:FromUtc"] = now.AddMinutes(1).ToString("O"),
        [$"Evidence:Keys:{secondKey}:UntilUtc"] = now.AddHours(1).ToString("O")
    };
    return new(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
}

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}
