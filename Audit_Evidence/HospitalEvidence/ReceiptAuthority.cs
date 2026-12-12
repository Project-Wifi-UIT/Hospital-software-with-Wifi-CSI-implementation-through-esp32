using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HospitalEvidence;

internal sealed record RateLimitSummaryInfo(DateTimeOffset IntervalStartUtc, DateTimeOffset IntervalEndUtc, long RejectedCount);

internal sealed record SubmittedEvent(Guid EventId, Guid RequestId, DateTimeOffset RecordedAtUtc, string EventJson)
{
    public bool Equals(SubmittedEvent? other) => other is not null && EventId == other.EventId &&
        RequestId == other.RequestId && RecordedAtUtc.EqualsExact(other.RecordedAtUtc) &&
        string.Equals(EventJson, other.EventJson, StringComparison.Ordinal);

    public override int GetHashCode() => HashCode.Combine(EventId, RequestId, RecordedAtUtc.Ticks, RecordedAtUtc.Offset, EventJson);
    public string Hash() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(EventJson)));

    public bool IsValid() => TryRead(out _, out _);
    public bool HasType(string type) => TryRead(out var eventType, out _) && type == eventType;
    public bool TryParseSummary(out RateLimitSummaryInfo? summary) => TryRead(out _, out summary) && summary is not null;

    private bool TryRead(out string? eventType, out RateLimitSummaryInfo? summary)
    {
        eventType = null;
        summary = null;
        if (EventId == Guid.Empty || RequestId == Guid.Empty || RecordedAtUtc.Offset != TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(EventJson) || Encoding.UTF8.GetByteCount(EventJson) > 32768) return false;
        try
        {
            using var document = JsonDocument.Parse(EventJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            var fields = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in root.EnumerateObject())
                if (!fields.TryAdd(field.Name, field.Value)) return false;

            if (!fields.TryGetValue("eventId", out var id) || !id.TryGetGuid(out var parsedId) || parsedId != EventId ||
                !fields.TryGetValue("requestId", out var request) || !request.TryGetGuid(out var parsedRequest) || parsedRequest != RequestId ||
                !ReadUtc("recordedAtUtc", out var recorded) || !recorded.EqualsExact(RecordedAtUtc) ||
                !root.TryGetProperty("eventType", out var type) || type.ValueKind != JsonValueKind.String) return false;

            eventType = type.GetString();
            if (eventType is "decision" or "outcome") return true;
            if (eventType != "rate_limit_summary" || RequestId != EventId ||
                !ReadUtc("intervalStartUtc", out var start) || !ReadUtc("intervalEndUtc", out var end) || start >= end || end > recorded ||
                !fields.TryGetValue("rejectedCount", out var count) || !count.TryGetInt64(out var rejected) || rejected < 1)
                return false;

            // A closed summary carries only aggregate metadata, including no per-request collections.
            foreach (var field in root.EnumerateObject())
                if (field.Name is not ("eventId" or "requestId" or "recordedAtUtc" or "eventType" or
                    "intervalStartUtc" or "intervalEndUtc" or "rejectedCount" or "stage" or "reason")) return false;
            if (fields.TryGetValue("stage", out var stage) && stage.GetString() != "rate_limited" ||
                fields.TryGetValue("reason", out var reason) && reason.GetString() != "rate_limited_overflow") return false;

            summary = new(start, end, rejected);
            return true;

            bool ReadUtc(string name, out DateTimeOffset value)
            {
                value = default;
                if (!fields.TryGetValue(name, out var field) || !field.TryGetDateTimeOffset(out value) ||
                    value.Offset != TimeSpan.Zero) return false;
                // An unspecified offset would otherwise depend on the verifier machine's local timezone.
                var timestamp = field.GetString()!;
                return timestamp.EndsWith('Z') || timestamp.EndsWith("+00:00", StringComparison.Ordinal) ||
                    timestamp.EndsWith("-00:00", StringComparison.Ordinal);
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
    }
}

internal sealed record Receipt(Guid EventId, string EventHash, DateTimeOffset AcknowledgedAtUtc, string KeyId, string Tag)
{
    public bool Equals(Receipt? other) => other is not null && EventId == other.EventId &&
        AcknowledgedAtUtc.EqualsExact(other.AcknowledgedAtUtc) && EventHash == other.EventHash &&
        KeyId == other.KeyId && Tag == other.Tag;

    public override int GetHashCode() =>
        HashCode.Combine(EventId, EventHash, AcknowledgedAtUtc.Ticks, AcknowledgedAtUtc.Offset, KeyId, Tag);
}
internal sealed record VerifyRequest(Guid EventId, string EventHash, Receipt Receipt);
internal sealed record StoredEvidence(SubmittedEvent Event, Receipt Receipt);
internal sealed record AuditEvidence(SubmittedEvent Event, Receipt Receipt, bool Verified);

internal sealed class ReceiptAuthority : IDisposable
{
    private sealed record Key(byte[] Secret, DateTimeOffset From, DateTimeOffset Until)
    {
        public bool Covers(DateTimeOffset time) => From <= time && time < Until;
    }
    private readonly Dictionary<string, Key> keys = new(StringComparer.Ordinal);
    private readonly string active;

    public ReceiptAuthority(IConfiguration config)
    {
        active = config["Evidence:ActiveKey"] ?? throw new InvalidOperationException("Missing active receipt key ID.");
        foreach (var entry in config.GetSection("Evidence:Keys").GetChildren())
        {
            if (!Regex.IsMatch(entry.Key, @"\A[A-Za-z0-9_]{1,64}\z")) throw new InvalidOperationException("Invalid receipt key ID.");
            var secret = Environment.GetEnvironmentVariable("EVIDENCE_HMAC_" + entry.Key)
                ?? throw new InvalidOperationException("Missing configured receipt secret.");
            byte[] raw = Convert.FromBase64String(secret);
            if (raw.Length != 32) throw new InvalidOperationException("Receipt keys require 32 random bytes.");
            var from = entry.GetValue<DateTimeOffset?>("FromUtc");
            var until = entry.GetValue<DateTimeOffset?>("UntilUtc");
            if (from is null || until is null || from >= until) throw new InvalidOperationException("Invalid receipt key validity window.");
            keys.Add(entry.Key, new(raw, from.Value, until.Value));
        }
        if (!keys.ContainsKey(active)) throw new InvalidOperationException("Active key is missing from the key ring.");
    }

    public Receipt Issue(SubmittedEvent input, DateTimeOffset now)
    {
        var key = keys[active];
        if (!key.Covers(now)) throw new InvalidOperationException("Active receipt key is outside its issuance window.");
        var receipt = new Receipt(input.EventId, input.Hash(), now.ToUniversalTime(), active, "");
        return receipt with { Tag = Convert.ToBase64String(Mac(receipt, key)) };
    }

    public bool Verify(StoredEvidence stored)
    {
        var r = stored.Receipt;
        if (r.AcknowledgedAtUtc.Offset != TimeSpan.Zero || !stored.Event.IsValid() || r.EventId != stored.Event.EventId || r.EventHash != stored.Event.Hash() ||
            !keys.TryGetValue(r.KeyId, out var key) || !key.Covers(r.AcknowledgedAtUtc)) return false;
        Span<byte> tag = stackalloc byte[32];
        return Convert.TryFromBase64String(r.Tag, tag, out var length) && length == tag.Length &&
            CryptographicOperations.FixedTimeEquals(tag, Mac(r, key));
    }

    private static byte[] Mac(Receipt r, Key key)
    {
        string message = string.Join('\n', "hospital-evidence-receipt-v1", r.EventId.ToString("D"),
            r.EventHash, r.AcknowledgedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), r.KeyId);
        return HMACSHA256.HashData(key.Secret, Encoding.UTF8.GetBytes(message));
    }

    public void Dispose()
    {
        foreach (var key in keys.Values) CryptographicOperations.ZeroMemory(key.Secret);
    }
}
