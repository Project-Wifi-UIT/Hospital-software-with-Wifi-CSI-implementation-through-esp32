using System.Security.Cryptography;
using System.Text;
using HospitalUsers.Models;

namespace HospitalApi;

public sealed record OtpPayload(string Purpose, string? Email, string StaffId, string CredentialVersion,
    Registration? Registration = null, string? Salt = null, string? Hash = null);
public sealed record OtpIssue(string Id, string Code, DateTimeOffset ExpiresAt, OtpPayload Payload);

public sealed class OtpStore(TimeProvider clock)
{
    private sealed record Entry(OtpPayload Payload, byte[] Digest, DateTimeOffset Expiry, int Attempts);
    private sealed record Grant(OtpPayload Payload, DateTimeOffset Expiry);
    private readonly object gate = new();
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private readonly Dictionary<string, Entry> entries = new();
    private readonly Dictionary<string, Grant> grants = new();
    private readonly Dictionary<string, Grant> deliveries = new();
    private readonly Dictionary<string, List<DateTimeOffset>> sends = new();

    public OtpIssue? Issue(OtpPayload payload, string recipientKey, string? replaceId = null)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            Cleanup(now);
            // The recipient key also exists for decoy recovery requests.
            string sendKey = payload.Purpose + ":" + recipientKey.ToLowerInvariant();
            if (!sends.TryGetValue(sendKey, out var history))
            {
                if (sends.Count >= 20000) return null;
                sends[sendKey] = history = new();
            }
            history.RemoveAll(x => x <= now.AddHours(-1));
            if (history.Count >= 5 || history.Count > 0 && history[^1] > now.AddSeconds(-60) || entries.Count >= 10000) return null;
            if (replaceId is not null) entries.Remove(replaceId);
            string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            string code = RandomNumberGenerator.GetInt32(1000000).ToString("D6");
            var expires = now.AddMinutes(5);
            entries[id] = new(payload, Digest(id + ":" + code), expires, 0);
            history.Add(now);
            return new(id, code, expires, payload);
        }
    }

    public OtpPayload? Peek(string? id)
    {
        if (id is null || id.Length != 64) return null;
        lock (gate) return entries.TryGetValue(id, out var e) && e.Expiry > clock.GetUtcNow() ? e.Payload : null;
    }
    public OtpPayload? Consume(string? id, string code, string purpose)
    {
        if (id is null || id.Length != 64) return null;
        lock (gate)
        {
            if (!entries.TryGetValue(id, out var e)) return null;
            if (e.Expiry <= clock.GetUtcNow() || e.Attempts >= 5) { entries.Remove(id); return null; }
            bool valid = e.Payload.Email is not null && e.Payload.Purpose == purpose && code.Length == 6
                && code.All(char.IsAsciiDigit) && CryptographicOperations.FixedTimeEquals(e.Digest, Digest(id + ":" + code));
            if (valid) { entries.Remove(id); return e.Payload; }
            if (e.Attempts + 1 >= 5) entries.Remove(id); else entries[id] = e with { Attempts = e.Attempts + 1 };
            return null;
        }
    }
    public string CreateRecoveryGrant(OtpPayload payload)
    {
        lock (gate)
        {
            Cleanup(clock.GetUtcNow());
            if (grants.Count >= 10000) throw new InvalidOperationException("Recovery capacity reached.");
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            grants[Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))] = new(payload, clock.GetUtcNow().AddMinutes(5));
            return token;
        }
    }
    public string CreateDeliveryTicket(OtpPayload payload)
    {
        lock (gate)
        {
            Cleanup(clock.GetUtcNow());
            if (deliveries.Count >= 10000) throw new InvalidOperationException("Delivery capacity reached.");
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            deliveries[TokenDigest(token)] = new(payload, clock.GetUtcNow().AddMinutes(5));
            return token;
        }
    }
    public OtpPayload? DeliveryTicket(string? token, bool consume = false)
    {
        if (token is null || token.Length != 64) return null;
        lock (gate)
        {
            string digest = TokenDigest(token);
            if (!deliveries.TryGetValue(digest, out var g) || g.Expiry <= clock.GetUtcNow()) return null;
            if (consume) deliveries.Remove(digest);
            return g.Payload;
        }
    }
    private static string TokenDigest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public OtpPayload? RecoveryGrant(string? token, bool consume = false)
    {
        if (token is null || token.Length != 64) return null;
        lock (gate)
        {
            string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            if (!grants.TryGetValue(digest, out var g) || g.Expiry <= clock.GetUtcNow()) return null;
            if (consume) grants.Remove(digest);
            return g.Payload;
        }
    }
    public void Cancel(string id) { lock (gate) entries.Remove(id); }
    public void InvalidateUser(string staffId)
    {
        lock (gate)
        {
            foreach (var id in entries.Where(x => x.Value.Payload.StaffId == staffId).Select(x => x.Key).ToArray()) entries.Remove(id);
            foreach (var id in grants.Where(x => x.Value.Payload.StaffId == staffId).Select(x => x.Key).ToArray()) grants.Remove(id);
            foreach (var id in deliveries.Where(x => x.Value.Payload.StaffId == staffId).Select(x => x.Key).ToArray()) deliveries.Remove(id);
        }
    }
    private byte[] Digest(string text) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text));
    private void Cleanup(DateTimeOffset now)
    {
        foreach (var id in entries.Where(x => x.Value.Expiry <= now).Select(x => x.Key).ToArray()) entries.Remove(id);
        foreach (var id in grants.Where(x => x.Value.Expiry <= now).Select(x => x.Key).ToArray()) grants.Remove(id);
        foreach (var id in deliveries.Where(x => x.Value.Expiry <= now).Select(x => x.Key).ToArray()) deliveries.Remove(id);
        foreach (var id in sends.Where(x => x.Value.Count == 0 || x.Value[^1] <= now.AddHours(-1)).Select(x => x.Key).ToArray()) sends.Remove(id);
    }
    public static string CredentialVersion(User u) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(u.Salt + ":" + u.PasswordHash + ":" + u.Email.ToLowerInvariant())));
}
