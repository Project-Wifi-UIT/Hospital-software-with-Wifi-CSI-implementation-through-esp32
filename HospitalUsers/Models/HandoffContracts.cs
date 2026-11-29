namespace HospitalUsers.Models;

public sealed record HandoffInput(string? PatientId, string? Text);
public sealed record HandoffNote(Guid Id, string Author, DateTimeOffset CreatedAt, string? PatientId, string Text, DateTimeOffset? ReadAt);
