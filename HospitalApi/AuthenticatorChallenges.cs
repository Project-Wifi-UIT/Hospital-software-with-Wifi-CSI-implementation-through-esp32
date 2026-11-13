using HospitalUsers.Models;

namespace HospitalApi;

public sealed record AuthenticatorChallenge(string Purpose, string StaffId, string CredentialVersion,
    Guid? AuthenticatorId = null, string? Secret = null, string? EnrollmentHash = null,
    Registration? Registration = null, string? Salt = null, string? PasswordHash = null);

// Bounded, short-lived, one-use bearer challenges; no raw challenge tokens retained.
public sealed class AuthenticatorChallenges(TimeProvider clock)
{
    private sealed record Entry(AuthenticatorChallenge Value, DateTimeOffset Expiry) { public int Attempts; }
    private readonly Dictionary<string,Entry> entries=new();
    private readonly object gate=new();
    public (string Token,DateTimeOffset Expiry)? Create(AuthenticatorChallenge value)
    {
        lock(gate)
        {
            foreach(var key in entries.Where(x=>x.Value.Expiry<=clock.GetUtcNow()).Select(x=>x.Key).ToArray()) entries.Remove(key);
            if(entries.Count>=10000) return null;
            string token=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            var expiry=clock.GetUtcNow().AddMinutes(5);
            entries[AuthenticatorCodes.Hash(token)]=new(value,expiry);
            return (token,expiry);
        }
    }
    public AuthenticatorChallenge? Get(string? token,string purpose,bool attempt=false)
    {
        if(token?.Length!=64) return null;
        lock(gate)
        {
            string hash=AuthenticatorCodes.Hash(token);
            if(!entries.TryGetValue(hash,out var entry)||entry.Expiry<=clock.GetUtcNow()||entry.Value.Purpose!=purpose||entry.Attempts>=5) return null;
            if(attempt) entry.Attempts++;
            return entry.Value;
        }
    }
    public bool Consume(string? token)
    {
        if(token?.Length!=64) return false;
        lock(gate) return entries.Remove(AuthenticatorCodes.Hash(token));
    }
}
