using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
