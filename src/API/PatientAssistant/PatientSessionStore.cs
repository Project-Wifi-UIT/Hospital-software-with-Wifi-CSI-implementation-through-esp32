// Giu danh sach phien dang nhap CONG BENH NHAN trong bo nho, tach biet hoan toan voi SessionStore cua nhan vien.
// Chi luu ban bam SHA-256 cua JWE; dang xuat benh nhan xoa phien ngay va khong cham vao phien nhan vien.
using System.Security.Cryptography;

namespace HospitalApi;

// Chi luu ban bam SHA-256 cua token cong benh nhan; JWT goc khong nam trong bo nho.
// Moi phien co TTL 8 gio, toi da 10000 phien, het han thi don truoc khi cap token moi.
internal sealed class PatientSessionStore(TimeProvider clock, JwtTokenManager jwt, IPatientPortalStore portalStore)
{
    private readonly Dictionary<string, Session> sessions = new();
    private readonly object gate = new();
    // Login and issuance must be atomic relative to a reset.
    internal PatientPortalLoginResult Login(string identifier, string password,
        out (string Token, DateTimeOffset ExpiresAt)? issued)
    {
        lock (gate)
        {
            var result = portalStore.Login(identifier, password);
            issued = result.Success && result.Patient is not null ? Create(result.Patient.PatientId) : null;
            return result;
        }
    }

    internal bool Reset(string id, string version, (string Salt, string Hash) hash)
    {
        lock (gate)
        {
            if (portalStore is not PatientPortalStore store || !store.ChangePassword(id, version, hash)) return false;
            foreach (var pair in sessions.Where(x => x.Value.PatientId == id).ToArray())
            {
                pair.Value.Revoked = true;
                sessions.Remove(pair.Key);
            }
            return true;
        }
    }

    public sealed record Session(string PatientId, DateTimeOffset ExpiresAt)
    {
        internal volatile bool Revoked;

        internal bool IsActive(string patientId, DateTimeOffset now) =>
            !Revoked && PatientId == patientId && now < ExpiresAt;
    }

    // Don phien het han, gioi han 10000 phien, cap JWT cong benh nhan moi qua jwt.IssuePatient.
    public (string Token, DateTimeOffset ExpiresAt)? Create(string patientId)
    {
        lock (gate)
        {
            foreach (var key in sessions.Where(x => x.Value.ExpiresAt <= clock.GetUtcNow()).Select(x => x.Key).ToArray())
            {
                sessions[key].Revoked = true;
                sessions.Remove(key);
            }
            if (sessions.Count >= 10000) return null;
            // expiry duoc ghi vao phien va truyen cho jwt.IssuePatient; TTL co dinh 8 gio.
            var expiry = clock.GetUtcNow().AddHours(8);
            string token = jwt.IssuePatient(patientId, expiry);
            sessions[Digest(token)] = new(patientId, expiry);
            return (token, expiry);
        }
    }

    // Giai ma JWE cong benh nhan, kiem tra phien con hieu luc, doi chieu patientId va benh nhan con ton tai.
    public Session? Find(string? token)
    {
        if (!jwt.TryValidatePatient(token, out var patientId)) return null;
        lock (gate)
        {
            string digest = Digest(token!);
            if (!sessions.TryGetValue(digest, out var session)) return null;
            if (session.IsActive(patientId, clock.GetUtcNow()) && portalStore.GetProfile(patientId) is not null)
                return session;
            session.Revoked = true;
            sessions.Remove(digest);
            return null;
        }
    }

    // Xoa phien cong benh nhan theo token khi dang xuat; khong dung toi SessionStore cua nhan vien.
    public string? Revoke(string? token)
    {
        if (token is null || token.Length > 2048) return null;
        lock (gate)
        {
            if (!sessions.Remove(Digest(token), out var session)) return null;
            session.Revoked = true;
            return session.PatientId;
        }
    }

    // Bam token bang SHA-256, khong giu JWE goc trong bo nho phien.
    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
