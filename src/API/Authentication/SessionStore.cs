// Giu danh sach phien dang nhap con hieu luc trong bo nho.
// Dang xuat xoa phien ngay; khoi dong lai may chu se ket thuc tat ca phien.
using System.Security.Cryptography;

namespace HospitalApi;

// Restarting the process ends all sessions. Only SHA-256 token digests are stored.
// Chi luu ban bam SHA-256 cua JWT trong bo nho de thu hoi tuc thi khi dang xuat hoac doi quyen.
public sealed class SessionStore(TimeProvider clock, JwtTokenManager jwt)
{
    private readonly Dictionary<string, Session> sessions = new();
    private readonly object gate = new();
    public sealed record Session(string StaffId, DateTimeOffset ExpiresAt, string? CredentialVersion = null, bool PendingApproval = false);

    // Don phien het han, gioi han toi da 10000 phien, cap JWT moi va luu ban bam kem phien ban thong tin.
    public (string Token, DateTimeOffset ExpiresAt)? Create(string staffId, string? credentialVersion = null, bool pendingApproval = false)
    {
        lock (gate)
        {
            foreach (var key in sessions.Where(x => x.Value.ExpiresAt <= clock.GetUtcNow()).Select(x => x.Key).ToArray())
                sessions.Remove(key);
            if (sessions.Count >= 10000) return null;
            // expiry duoc Create ghi vao phien va truyen cho jwt.Issue.
            var expiry = clock.GetUtcNow().AddHours(8);
            // JWT da ma hoa van phai nam trong danh sach nay de co the thu hoi ngay.
            string token = jwt.Issue(staffId, expiry);
            sessions[Digest(token)] = new(staffId, expiry, credentialVersion, pendingApproval);
            return (token, expiry);
        }
    }

    // Nang cap phien ban thong tin cua phien dang cho duyet sau khi admin duyet thanh cong mot lan duy nhat.
    public void MarkApproved(string token, string newCredentialVersion)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        lock (gate)
        {
            string digest = Digest(token);
            if (sessions.TryGetValue(digest, out var existing) && existing.PendingApproval)
                sessions[digest] = existing with { CredentialVersion = newCredentialVersion, PendingApproval = false };
        }
    }

    // Giai ma va xac thuc JWT, sau do kiem tra phien trong bo nho va doi chieu staffId.
    public Session? Find(string? token)
    {
        if (!jwt.TryValidate(token, out var staffId)) return null;
        lock (gate)
        {
            string digest = Digest(token!);
            if (!sessions.TryGetValue(digest, out var session)) return null;
            if (session.ExpiresAt > clock.GetUtcNow() && session.StaffId == staffId) return session;
            sessions.Remove(digest);
            return null;
        }
    }
    // Xoa phien theo token khi nguoi dung bam dang xuat.
    public void Revoke(string? token) => TryRevoke(token);

    internal bool TryRevoke(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 2048) return false;
        lock (gate) return sessions.Remove(Digest(token), out var session) && session.ExpiresAt > clock.GetUtcNow();
    }
    // Thu hoi toan bo phien cua mot nhan vien (dung khi doi mat khau, reset MFA hoac khoa tai khoan).
    public void RevokeUser(string staffId)
    {
        lock (gate)
            foreach (var key in sessions.Where(x => x.Value.StaffId == staffId).Select(x => x.Key).ToArray()) sessions.Remove(key);
    }
    // Bam token bang SHA-256 de khong giu JWT goc trong bo nho phien.
    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
