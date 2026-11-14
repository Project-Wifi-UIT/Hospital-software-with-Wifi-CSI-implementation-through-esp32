// Giu yeu cau xac thuc dang cho trong toi da nam phut.
// Moi yeu cau chi dung mot lan va co gioi han so lan nhap sai.
using HospitalUsers.Models;

namespace HospitalApi;

// Luu tam du lieu cua mot yeu cau xac thuc dang cho (dang ky, dang nhap, lien ket TOTP, khoi phuc).
public sealed record AuthenticatorChallenge(string Purpose, string StaffId, string CredentialVersion,
    Guid? AuthenticatorId = null, string? Secret = null, string? EnrollmentHash = null,
    Registration? Registration = null, string? Salt = null, string? PasswordHash = null);

// Bounded, short-lived, one-use bearer challenges; no raw challenge tokens retained.
// Moi yeu cau het han sau 5 phut, gioi han 10000 muc va chi luu bam SHA-256 cua token.
public sealed class AuthenticatorChallenges(TimeProvider clock)
{
    private sealed record Entry(AuthenticatorChallenge Value, DateTimeOffset Expiry) { public int Attempts; }
    private readonly Dictionary<string,Entry> entries=new();
    private readonly object gate=new();
    // Don cac yeu cau het han, kiem tra gioi han bo nho va tao token ngau nhien 32 byte.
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
    // Tim yeu cau theo token bam; kiem tra dung muc dich, con han va chua vuot qua 5 lan thu.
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
    // Xoa ngay yeu cau sau khi dung thanh cong de tranh gui lap hoac dung lai.
    public bool Consume(string? token)
    {
        if(token?.Length!=64) return false;
        lock(gate) return entries.Remove(AuthenticatorCodes.Hash(token));
    }
}
