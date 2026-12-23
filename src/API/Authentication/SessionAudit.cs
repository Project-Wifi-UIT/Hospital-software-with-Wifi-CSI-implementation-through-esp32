using HospitalUsers.Models;

namespace HospitalApi;

// Only completed sign-ins and explicit session revocations. Never retain identity or token data.
internal sealed class SessionAudit(TimeProvider clock)
{
    private readonly Queue<SessionAuditEntry> entries = new();

    public void Record(bool patient, bool login)
    {
        lock (entries)
        {
            if (entries.Count >= 500) entries.Dequeue();
            entries.Enqueue(new(Guid.NewGuid(), clock.GetUtcNow(), patient, login));
        }
    }

    public SessionAuditEntry[] Read()
    {
        lock (entries) return entries.Reverse().ToArray();
    }
}
