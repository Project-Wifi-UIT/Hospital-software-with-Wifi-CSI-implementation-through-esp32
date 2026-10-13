using System.Security.Cryptography;

namespace HospitalApi;

// Restarting the process ends all sessions. Only SHA-256 token digests are stored.
public sealed class SessionStore(TimeProvider clock)
{
    private readonly Dictionary<string, Session> sessions = new();
    private readonly object gate = new();
    public sealed record Session(string StaffId, DateTimeOffset ExpiresAt, string? CredentialVersion = null);

    public (string Token, DateTimeOffset ExpiresAt)? Create(string staffId, string? credentialVersion = null)
    {
        lock (gate)
        {
            foreach (var key in sessions.Where(x => x.Value.ExpiresAt <= clock.GetUtcNow()).Select(x => x.Key).ToArray())
                sessions.Remove(key);
            if (sessions.Count >= 10000) return null;
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var expiry = clock.GetUtcNow().AddHours(8);
            sessions[Digest(token)] = new(staffId, expiry, credentialVersion);
            return (token, expiry);
        }
    }

    public Session? Find(string? token)
    {
        if (token is null || token.Length != 64) return null;
        lock (gate)
        {
            string digest = Digest(token);
            if (!sessions.TryGetValue(digest, out var session)) return null;
            if (session.ExpiresAt > clock.GetUtcNow()) return session;
            sessions.Remove(digest);
            return null;
        }
    }
    public void Revoke(string? token)
    {
        if (token is null || token.Length != 64) return;
        lock (gate) sessions.Remove(Digest(token));
    }
    public void RevokeUser(string staffId)
    {
        lock (gate)
            foreach (var key in sessions.Where(x => x.Value.StaffId == staffId).Select(x => x.Key).ToArray()) sessions.Remove(key);
    }
    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
