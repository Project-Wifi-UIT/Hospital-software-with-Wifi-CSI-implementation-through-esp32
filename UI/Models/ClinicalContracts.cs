namespace HospitalUsers.Models;

using HospitalUsers.DTOs.FhirObservation;

public sealed record ClinicalEnvelope(Guid Id, Guid Scope, string Kind, byte[] Ciphertext,
    byte[] Nonce, byte[] Tag, byte[] WrappedKey, int PolicyVersion = 0);

public sealed record ClinicalSaved(Guid Id);
public sealed record ClinicalImagingRequest(string PatientId, string StudyInstanceUid, string? SopInstanceUid = null);
public sealed record ClinicalGrant(DateTimeOffset? ExpiresAt, bool Write = false, bool Read = false, bool LinkImaging = false,
    bool ReadImaging = false, bool Update = false, bool ReadHistory = false)
{
    public bool Allows(string permission) => permission switch
    {
        "Write" => Write, "Read" => Read, "LinkImaging" => LinkImaging, "ReadImaging" => ReadImaging,
        "Update" => Update, "ReadHistory" => ReadHistory,
        _ => false
    };
}

public sealed record ClinicalRevocation(string Permission, bool Rotate);
public sealed record ClinicalKeyPlan(string StaffId, string[] Attributes);
public sealed record ClinicalPolicyStatus(int Version, bool Pending, string? Error = null, long Generation = 0);
public sealed record ClinicalGrantView(ClinicalGrant Grant, Guid Scope, ClinicalPolicyStatus Observation, ClinicalPolicyStatus Imaging,
    int Revision = 0);
public sealed record ClinicalGrantUpdate(ClinicalGrant Grant, int ExpectedRevision);
public sealed record ClinicalVersion(int Number, string? Author, DateTimeOffset? SavedAt);
public sealed record ClinicalRecordHead(int Version, ClinicalEnvelope Envelope, bool CanUpdate = false);
public sealed record ClinicalCorrection(int ExpectedVersion, DoctorObservationInputDto Observation);
