namespace HospitalUsers.Models;

public sealed record ResetReview(Guid Id, string StaffId, string FullName, DateTimeOffset VerifiedAt, DateTimeOffset ExpiresAt);
public sealed record ResetDecision(bool Approve);
