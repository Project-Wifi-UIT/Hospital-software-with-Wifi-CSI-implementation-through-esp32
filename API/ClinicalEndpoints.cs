using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Identity;
using FellowOakDicom;
using Hospital.Imaging;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services.FhirObservation;

namespace HospitalApi;

internal static class ClinicalEndpoints
{
    public static void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new ClinicalCryptography(configuration["Clinical:AbeTool"] ?? ClinicalCryptography.DefaultTool));
        if (configuration["Clinical:AzureFhirUrl"] is { Length: > 0 } azureFhirUrl)
        {
            services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
            services.AddHttpClient<AzureFhirClinicalStore>(http => http.BaseAddress = Endpoint(azureFhirUrl, allowLoopback: false))
                .ConfigurePrimaryHttpMessageHandler(NoRedirects);
            services.AddTransient<IClinicalStore>(sp => sp.GetRequiredService<AzureFhirClinicalStore>());
        }
        else
        {
            var directory = configuration["Clinical:LocalStore"] ?? throw new InvalidOperationException("Set Clinical:AzureFhirUrl or Clinical:LocalStore.");
            services.AddSingleton<IClinicalStore>(new FileClinicalStore(Path.GetFullPath(directory)));
        }

        if (configuration["Clinical:OrthancCertificatePath"] is { Length: > 0 } certificatePath)
            services.AddKeyedSingleton<X509Certificate2>("clinical-orthanc", (_, _) =>
                ImagingTransport.LoadCertificate(certificatePath, configuration["Clinical:OrthancCertificatePassword"], forTls: true));
        services.AddHttpClient<ClinicalOrthanc>(http =>
        {
            http.BaseAddress = Endpoint(configuration["Clinical:OrthancUrl"] ?? "http://127.0.0.1:8042", allowLoopback: true);
            http.Timeout = TimeSpan.FromSeconds(30);
            http.MaxResponseContentBufferSize = 48 * 1024 * 1024;
            if (configuration["Clinical:OrthancUsername"] is { Length: > 0 } username &&
                configuration["Clinical:OrthancPassword"] is { Length: > 0 } password)
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
        }).ConfigurePrimaryHttpMessageHandler(sp => ImagingTransport.CreateHandler(
            sp.GetKeyedService<X509Certificate2>("clinical-orthanc"), useProxy: false,
            trustedCaPath: configuration["Clinical:OrthancTrustedCaPath"]));
    }

    public static void Map(RouteGroupBuilder authenticated)
    {
        var group = authenticated.MapGroup("/clinical");
        ImagingAssignmentEndpoints.Map(group);
        CareAssignmentEndpoints.Map(group);
        NursingShiftEndpoints.Map(group);
        EmergencyAccessEndpoints.MapClinical(group);
        group.MapPost("/observations", WriteObservationAsync);
        group.MapPost("/imaging-studies", LinkImagingAsync);
        group.MapGet("/records/{id:guid}", ReadRecordAsync)
            .WithMetadata(new AuditedRoute("read_record"), ScopedAuthority.LockAtRelease);
        group.MapGet("/records/{id:guid}/head", ReadHeadAsync)
            .WithMetadata(new AuditedRoute("read_head"), ScopedAuthority.LockAtRelease);
        group.MapGet("/records/{id:guid}/versions", ReadHistoryAsync);
        group.MapGet("/records/{id:guid}/versions/{number:int}", ReadVersionAsync)
            .WithMetadata(new AuditedRoute("read_version"), ScopedAuthority.LockAtRelease);
        group.MapPost("/records/{id:guid}/versions", UpdateObservationAsync);
        group.MapGet("/imaging-studies/{id:guid}/instances/{instanceUid}", ReadDicomAsync).WithMetadata(ScopedAuthority.LockAtRelease);
        group.MapGet("/imaging-import-patients/{patientId}", FindImportPatientAsync);
        group.MapPost("/imaging-import-patients/{patientId}", ImportDicomAsync);
        authenticated.MapGet("/imaging/patients", ListImagingPatientsAsync);
        authenticated.MapGet("/imaging/patients/{patientId}/studies", ListImagingStudiesAsync);
        authenticated.MapGet("/imaging/patients/{patientId}/studies/{id:guid}/images/{instanceUid}", ReadViewerDicomAsync)
            .WithMetadata(ScopedAuthority.LockAtRelease);
    }

    private static async Task<IResult> WriteObservationAsync(DoctorObservationInputDto input, HttpContext ctx,
        ClinicalAccess access, IFhirObservationService fhir, ClinicalCryptography crypto, IClinicalStore store,
        IConfiguration configuration, TimeProvider clock, CancellationToken cancellationToken)
    {
        var doctor = Current(ctx);
        var patient = access.FindById(input.PatientId);
        if (patient is null) return Denied();
        var policy = await access.StateAsync(patient.Scope, cancellationToken);
        if (!await access.AllowsAsync(doctor, patient, policy, "Write")) return Denied();
        var observation = fhir.ConvertDoctorObservation(input, doctor.StaffId, doctor.FullName);
        if (observation.Outcome != FhirObservationOutcome.Success)
            return Results.BadRequest(new ApiResult(false, observation.ToMessage("Thông tin quan sát")));

        var id = Guid.NewGuid();
        var resource = JsonNode.Parse(observation.FhirJson!)!.AsObject();
        resource["id"] = id.ToString("N");
        resource["subject"] = new JsonObject { ["reference"] = $"Patient/{patient.PatientId}" };
        var envelope = await SealAsync(crypto, configuration, id, patient.Scope, "Observation", resource,
            policy?.Policy("observation").Version ?? 0, cancellationToken);
        if (!await access.SaveAuthorizedAsync(patient, doctor, "Write", new(envelope, null, Author: doctor.StaffId, CreatedAt: clock.GetUtcNow()),
            null, store, cancellationToken)) return StaleVersion();
        return Saved(id);
    }

    private static async Task<IResult> LinkImagingAsync(ClinicalImagingRequest input, HttpContext ctx,
        ClinicalAccess access, ClinicalOrthanc orthanc, ClinicalCryptography crypto, IClinicalStore store,
        IConfiguration configuration, CancellationToken cancellationToken)
    {
        if (!ClinicalOrthanc.IsUid(input.StudyInstanceUid) ||
            input.SopInstanceUid is not null && !ClinicalOrthanc.IsUid(input.SopInstanceUid))
            return Results.BadRequest(new ApiResult(false, "UID của lần chụp hoặc ảnh không hợp lệ."));
        var patient = access.FindById(input.PatientId);
        if (patient is null) return Denied();
        var doctor = Current(ctx);
        var policy = await access.StateAsync(patient.Scope, cancellationToken);
        if (!await access.AllowsAsync(doctor, patient, policy, "LinkImaging")) return Denied();
        if (policy?.Policy("imaging").Pending == true) return StaleVersion();
        var id = ImagingStudyId(patient.Scope, input.StudyInstanceUid);
        int version = policy?.Policy("imaging").Version ?? 0;
        try
        {
            var (previous, current) = await ReadLinkedStudyAsync(cancellationToken);
            // Take the FHIR snapshot before scanning Orthanc. The commit checks it again under the grant lock.
            if (await orthanc.DescribeStudyAsync(patient, input.StudyInstanceUid, cancellationToken) is not { } archiveStudy)
                return Results.NotFound();
            if ((input.SopInstanceUid ?? StudyInstances(archiveStudy).FirstOrDefault()) is { } instance)
            {
                if (!StudyInstances(archiveStudy).Contains(instance, StringComparer.Ordinal) ||
                    await orthanc.ReadInstanceAsync(patient, input.StudyInstanceUid, instance, cancellationToken) is not { } original)
                    return Results.NotFound();
                if (original.PolicyVersion != version)
                {
                    if (original.PolicyVersion < version) await access.QueueStaleRecordAsync(original, cancellationToken);
                    return StaleVersion();
                }
            }

            string resourceId = current is null ? previous?.StudyResourceId ?? id.ToString("N") : StudyText(current, "id") ?? "";
            if (!ClinicalAccess.IsFhirId(resourceId) ||
                current is not null && (!MatchesStudy(current, resourceId, patient, input.StudyInstanceUid) ||
                    StudyText(current, "status") is "entered-in-error" or "cancelled") ||
                previous is not null && (previous.Envelope.Scope != patient.Scope || previous.Envelope.Kind != "ImagingStudy" ||
                    previous.StudyInstanceUid != input.StudyInstanceUid || previous.StudyResourceId != resourceId))
                return StaleVersion();
            var imagingStudy = current?.DeepClone().AsObject() ?? new JsonObject();
            foreach (var field in archiveStudy)
            {
                if (field.Key is "subject" or "identifier" or "started" && imagingStudy.ContainsKey(field.Key)) continue;
                imagingStudy[field.Key] = field.Key == "series" && field.Value is JsonArray series
                    ? MergeStudyEntries(imagingStudy["series"] as JsonArray, series)
                    : field.Value?.DeepClone();
            }
            imagingStudy["id"] = resourceId;
            var envelope = await SealAsync(crypto, configuration, id, patient.Scope, "ImagingStudy", imagingStudy, version, cancellationToken);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            return await access.SaveAuthorizedAsync(patient, doctor, "LinkImaging", id, "imaging", version,
                StaleVersion(), async () =>
                {
                    var (latest, latestStudy) = await ReadLinkedStudyAsync(deadline.Token);
                    if (previous?.StudyResourceId != latest?.StudyResourceId || !JsonNode.DeepEquals(current, latestStudy))
                        return StaleVersion();
                    await store.SaveAsync(new(envelope, input.StudyInstanceUid, ImagingStudyResourceId: resourceId),
                        imagingStudy, deadline.Token);
                    return Saved(id);
                }, deadline.Token);
        }
        catch (InvalidDataException) { return StaleVersion(); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        { return StaleVersion(); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }

        async Task<(StoredClinicalRecord? Record, JsonObject? Study)> ReadLinkedStudyAsync(CancellationToken token)
        {
            var record = await store.FindAsync(id, token);
            var study = await store.FindImagingStudyAsync(id, input.StudyInstanceUid, token);
            if (study is null && record is not null)
                study = await store.ReadImagingStudyAsync(record, token);
            return (record, study);
        }
    }

    private static JsonArray MergeStudyEntries(JsonArray? existing, JsonArray verified)
    {
        var merged = new JsonArray();
        foreach (var entry in verified.OfType<JsonObject>())
        {
            string? uid = StudyText(entry, "uid");
            var candidates = existing?.OfType<JsonObject>().Where(item => StudyText(item, "uid") == uid).Take(2).ToArray();
            if (candidates is { Length: > 1 }) throw new InvalidDataException("Ambiguous series or instance UID in FHIR.");
            var item = candidates is [var previous] ? previous.DeepClone().AsObject() : new JsonObject();
            foreach (var field in entry)
                item[field.Key] = field.Key == "instance" && field.Value is JsonArray instances
                    ? MergeStudyEntries(item["instance"] as JsonArray, instances)
                    : field.Value?.DeepClone();
            merged.Add(item);
        }
        return merged;
    }

    private static async Task<IResult> ImportDicomAsync(string patientId, bool? validateOnly, HttpContext ctx,
        ClinicalAccess access, ClinicalOrthanc orthanc, IWorkflowStore workflow, ClinicalCryptography crypto,
        IClinicalStore store, IConfiguration configuration, CancellationToken cancellationToken)
    {
        var doctor = Current(ctx);
        if (access.FindByHospitalId(patientId) is not { DicomPatientId: { } dicomId } patient ||
            !DicomFixture.IsDemoPatient(patient.HospitalPatientId) || !DicomFixture.IsDemoPatient(dicomId) ||
            !await access.AllowsAsync(doctor, patient, await access.StateAsync(patient.Scope, cancellationToken), "LinkImaging"))
            return Results.NotFound();
        if (!MediaTypeHeaderValue.TryParse(ctx.Request.ContentType, out var mediaType) ||
            !string.Equals(mediaType.MediaType, "application/dicom", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (ctx.Request.ContentLength > DicomFixture.MaxBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        byte[]? bytes = null;
        try
        {
            DicomUids uids;
            try
            {
                bytes = await ImagingTransport.ReadBounded(ctx.Request.Body, DicomFixture.MaxBytes, cancellationToken);
                uids = DicomFixture.Parse(bytes, dicomId).Uids;
            }
            catch (Exception ex) when (ex is DicomException or InvalidDataException)
            {
                return Results.BadRequest(new ApiResult(false, "Tệp DICOM thử nghiệm không hợp lệ hoặc sai bệnh nhân."));
            }
            if (!await orthanc.CanImportStudyAsync(patient, uids.StudyUid, cancellationToken))
                return StaleVersion();
            var native = await store.FindImagingStudyAsync(ImagingStudyId(patient.Scope, uids.StudyUid), uids.StudyUid, cancellationToken);
            if (native is not null && (StudyText(native, "id") is not { } nativeId ||
                !MatchesStudy(native, nativeId, patient, uids.StudyUid) ||
                StudyText(native, "status") is "entered-in-error" or "cancelled")) return StaleVersion();
            // A study UID is global, while the permission lock below is per patient.
            if (validateOnly != true && !await workflow.ChangeAsync<StudyOwner, bool>($"clinical/study-owner/{uids.StudyUid}",
                owner => owner is null ? (new(patient.Scope), true) : (null, owner.Scope == patient.Scope), cancellationToken))
                return StaleVersion();
            string digest = Convert.ToHexString(SHA256.HashData(bytes));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            var status = await workflow.ReadLockedAsync<ClinicalPatientState, HttpStatusCode>(
                ClinicalAccess.StateKey(patient.Scope), async state =>
                {
                    if (!await access.AllowsAsync(doctor, patient, state, "LinkImaging")) return HttpStatusCode.Forbidden;
                    if (state?.Policy("imaging").Pending == true) return HttpStatusCode.Conflict;
                    var match = await orthanc.VerifyOriginalAsync(patient, uids, digest, deadline.Token);
                    if (match != HttpStatusCode.NotFound) return match;
                    if (validateOnly == true) return HttpStatusCode.NoContent;
                    await orthanc.StoreAsync(bytes, deadline.Token);
                    return await orthanc.VerifyOriginalAsync(patient, uids, digest, deadline.Token);
                }, deadline.Token);
            if (status != HttpStatusCode.NoContent)
                return status == HttpStatusCode.Forbidden ? Results.NotFound() : StaleVersion();
            if (validateOnly == true) return Results.NoContent();
            return await LinkImagingAsync(new(patient.PatientId, uids.StudyUid, uids.SopInstanceUid), ctx, access,
                orthanc, crypto, store, configuration, cancellationToken);
        }
        catch (InvalidDataException) { return StaleVersion(); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
        finally
        {
            if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private sealed record StudyOwner(Guid Scope);

    private static async Task<IResult> FindImportPatientAsync(string patientId, HttpContext ctx, ClinicalAccess access,
        CancellationToken cancellationToken)
    {
        if (access.FindByHospitalId(patientId) is not { DicomPatientId: { Length: > 0 } dicomId } patient ||
            !await access.AllowsAsync(Current(ctx), patient, await access.StateAsync(patient.Scope, cancellationToken), "LinkImaging"))
            return Results.NotFound();
        return Results.Ok(new { patientId, FhirPatientId = patient.PatientId, DicomPatientId = dicomId });
    }

    private static async Task<IResult> ListImagingPatientsAsync(HttpContext ctx, ClinicalAccess access, ScopedAuthority scoped,
        IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        const int limit = 40;
        var doctor = Current(ctx);
        if (doctor.IsAdmin || doctor.ApprovalStatus != "APPROVED" || doctor.ApprovedRole != "Doctor")
            return Results.NotFound();
        var patients = new List<object>();
        foreach (var patient in access.Patients().OrderBy(patient => patient.HospitalPatientId, StringComparer.Ordinal))
        {
            if (access.FindByHospitalId(patient.HospitalPatientId)?.Scope != patient.Scope) continue;
            bool allowed = await access.AllowsAsync(doctor, patient, await access.StateAsync(patient.Scope, cancellationToken), "ReadImaging") ||
                (scoped.Enabled && await EmergencyAccessEndpoints.ActivePatientEmergencyAsync(
                    scoped, workflow, clock, doctor, patient, cancellationToken) is not null);
            if (!allowed) continue;
            if (patients.Count == limit) return Results.Ok(new { patients, truncated = true });
            patients.Add(new { PatientId = patient.HospitalPatientId, patient.DisplayName });
        }
        return Results.Ok(new { patients, truncated = false });
    }

    private static async Task<IResult> ListImagingStudiesAsync(string patientId, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, ScopedAuthority scoped, IWorkflowStore workflow, TimeProvider clock, CancellationToken cancellationToken)
    {
        const int limit = 40;
        var doctor = Current(ctx);
        if (access.FindByHospitalId(patientId) is not { } patient) return Results.NotFound();
        var state = await access.StateAsync(patient.Scope, cancellationToken);
        bool allowed = await access.AllowsAsync(doctor, patient, state, "ReadImaging");
        EmergencyGrant? emergency = null;
        if (!allowed && scoped.Enabled)
        {
            emergency = await EmergencyAccessEndpoints.ActivePatientEmergencyAsync(scoped, workflow, clock, doctor, patient, cancellationToken);
            if (emergency is not null && !await EmergencyAccessEndpoints.TryRecordEmergencyReadAsync(
                workflow, clock, emergency, doctor, "emergency-list-studies", patient.PatientId, cancellationToken))
                return Results.Json(new ApiResult(false, EmergencyAccessEndpoints.DowntimeMessage), statusCode: 503);
        }
        if (!allowed && emergency is null) return Results.NotFound();
        var studies = new List<ImagingListItem>();
        if (state?.Policy("imaging").Pending != true)
        {
            foreach (var id in access.ImagingRecordIds(patient.Scope, state))
            {
                if (await store.FindAsync(id, cancellationToken) is not
                    { Envelope: { Kind: "ImagingStudy" } envelope, StudyInstanceUid: { } studyUid } record ||
                    envelope.Id != id || envelope.Scope != patient.Scope || !ClinicalOrthanc.IsUid(studyUid) ||
                    ImagingStudyId(patient.Scope, studyUid) != id || !CurrentPolicy(envelope, state))
                    continue;
                var study = await store.ReadImagingStudyAsync(record, cancellationToken);
                if (study is null || StudyText(study, "status") != "available" ||
                    !MatchesStudy(study, record.StudyResourceId, patient, studyUid)) continue;
                DateTimeOffset? date = DateTimeOffset.TryParse(StudyText(study, "started"),
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed)
                    ? parsed : null;
                var modalities = (study["modality"] as JsonArray ?? []).OfType<JsonObject>()
                    .Select(modality => StudyText(modality, "code")).OfType<string>().Distinct().ToArray();
                studies.Add(new(record.StudyResourceId, id, date, modalities, StudyInstances(study).FirstOrDefault()));
            }
        }
        var latest = await access.StateAsync(patient.Scope, cancellationToken);
        bool latestAllowed = await access.AllowsAsync(doctor, patient, latest, "ReadImaging") ||
            (scoped.Enabled && await EmergencyAccessEndpoints.ActivePatientEmergencyAsync(scoped, workflow, clock, doctor, patient, cancellationToken) is not null);
        if (!latestAllowed) return Results.NotFound();
        if (latest?.Policy("imaging") != state?.Policy("imaging")) return StaleVersion();
        return Results.Ok(new { studies = studies.OrderByDescending(study => study.Date).ThenBy(study => study.StudyId).Take(limit),
            truncated = studies.Count > limit });
    }

    private sealed record ImagingListItem(string StudyId, Guid RecordId, DateTimeOffset? Date, string[] Modalities, string? ImageId);

    private static string? StudyText(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool MatchesStudy(JsonObject study, string resourceId, ClinicalPatient patient, string studyUid) =>
        StudyText(study, "resourceType") == "ImagingStudy" && StudyText(study, "id") == resourceId &&
        study["subject"] is JsonObject subject && StudyText(subject, "reference") == $"Patient/{patient.PatientId}" &&
        (study["identifier"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(identifier => StudyText(identifier, "system") == "urn:dicom:uid")
            .Select(identifier => StudyText(identifier, "value")).SequenceEqual([$"urn:oid:{studyUid}"]);

    private static IEnumerable<string> StudyInstances(JsonObject study) =>
        (study["series"] as JsonArray ?? []).OfType<JsonObject>().Where(series => ClinicalOrthanc.IsUid(StudyText(series, "uid")))
            .SelectMany(series => (series["instance"] as JsonArray ?? []).OfType<JsonObject>())
            .Select(instance => StudyText(instance, "uid")).OfType<string>().Where(ClinicalOrthanc.IsUid);

    private static Task<IResult> ReadRecordAsync(Guid id, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, IWorkflowStore workflow, CancellationToken cancellationToken) =>
        ReadAuditedAsync(id, ctx, access, store, workflow, includeHead: false, cancellationToken);

    private static Task<IResult> ReadHeadAsync(Guid id, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, IWorkflowStore workflow, CancellationToken cancellationToken) =>
        ReadAuditedAsync(id, ctx, access, store, workflow, includeHead: true, cancellationToken);

    private sealed record RecordVersion(Guid Blob, ClinicalVersion Description);
    private sealed record RecordHistory(List<RecordVersion> Versions);

    private static string RecordKey(Guid id) => $"clinical/record/{id:N}";

    private sealed record ReadDecision(string Kind, ClinicalRecordHead? Head, AccessEvaluation Evaluation,
        int? PolicyVersion = null, EmergencyGrant? Emergency = null, bool AuditUnavailable = false,
        int? ResolvedVersion = null, int? HistoryGrantRevision = null)
    {
        public string PolicyDecision => Head is not null ? "allowed" : Evaluation.Doctor is null ? "not_evaluated" : "denied";
    }

    private static async Task<ClinicalRecordHead?> GetHeadAsync(Guid id, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, IWorkflowStore workflow, CancellationToken cancellationToken) =>
        (await ReadDecisionAsync(id, ctx, access, store, workflow, allowEmergency: false, recordEmergencyAudit: false, cancellationToken)).Head;

    private static async Task<IResult> ReadAuditedAsync(Guid id, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, IWorkflowStore workflow, bool includeHead, CancellationToken token, int? requestedVersion = null)
    {
        var audit = ObservationAudit.For(ctx);
        var scoped = ctx.RequestServices.GetRequiredService<ScopedAuthority>();
        var clock = ctx.RequestServices.GetRequiredService<TimeProvider>();

        if (audit is null) return await ReadSerializedAsync();

        var first = await ReadDecisionAsync(id, ctx, access, store, workflow, allowEmergency: true, recordEmergencyAudit: false, token, requestedVersion);
        audit.Identify(first.Kind);
        if (first.Kind == "ImagingStudy")
            return requestedVersion.HasValue ? audit.Error(404) : await ReadSerializedAsync();
        if (!await audit.DecideAsync("initial_read", first.PolicyDecision, first.Evaluation, first.PolicyVersion, first.ResolvedVersion))
            return audit.Error(503);
        if (first.Head is null) return audit.Error(404);

        // The receipt wait is a revocation window. Re-read the session, account, head, and patient grant under the authority lock.
        async Task<(bool SessionInvalid, bool Changed, ReadDecision? Latest)> VerifyReleaseAsync()
        {
            var currentUser = await ApiHost.FindCurrentUserAsync(ctx);
            if (currentUser is null) return (true, false, null);
            ctx.Items["AuthenticatedUser"] = currentUser;
            var latest = await ReadDecisionAsync(id, ctx, access, store, workflow, allowEmergency: true, recordEmergencyAudit: false, token, requestedVersion);
            if (latest.Head is null) return (false, false, latest);
            bool changed = latest.Head.Envelope.Id != first.Head.Envelope.Id ||
                latest.Head.Version != first.Head.Version ||
                latest.HistoryGrantRevision != first.HistoryGrantRevision ||
                latest.Kind != first.Kind ||
                latest.Head.Envelope.Scope != first.Head.Envelope.Scope ||
                latest.PolicyVersion != first.PolicyVersion ||
                latest.Evaluation.GrantRevision != first.Evaluation.GrantRevision ||
                latest.Emergency?.Id != first.Emergency?.Id;
            if (!changed && latest.Emergency is { } emergency)
            {
                var patient = access.FindByScope(latest.Head.Envelope.Scope);
                if (patient is null || !await EmergencyAccessEndpoints.TryRecordEmergencyReadAsync(
                    workflow, clock, emergency, currentUser, "emergency-record-read", patient.PatientId, token))
                    return (false, false, latest with { AuditUnavailable = true });
            }
            return (false, changed, latest);
        }

        var (sessionInvalid, changed, latest) = scoped.Enabled
            ? await scoped.SerializeAsync(VerifyReleaseAsync, token)
            : await VerifyReleaseAsync();
        if (sessionInvalid)
            return await audit.StopAsync("session_no_longer_valid", 401);
        if (latest!.AuditUnavailable)
            return await audit.StopAsync("emergency_audit_unavailable", 503);
        if (latest.Head is null)
        {
            bool confirmed = await audit.DecideAsync("final_read", latest.PolicyDecision, latest.Evaluation, latest.PolicyVersion, latest.ResolvedVersion);
            return audit.Error(confirmed ? 404 : 503);
        }
        if (changed)
            return await audit.StopAsync("record_or_policy_changed", 503);
        return Response(latest);

        async Task<IResult> ReadSerializedAsync()
        {
            async Task<(bool SessionInvalid, ReadDecision? Result)> ExecuteAsync()
            {
                if (scoped.Enabled)
                {
                    var current = await ApiHost.FindCurrentUserAsync(ctx);
                    if (current is null) return (true, null);
                    ctx.Items["AuthenticatedUser"] = current;
                }
                return (false, await ReadDecisionAsync(id, ctx, access, store, workflow, allowEmergency: true, recordEmergencyAudit: true, token, requestedVersion));
            }
            var (invalid, result) = scoped.Enabled
                ? await scoped.SerializeAsync(ExecuteAsync, token)
                : await ExecuteAsync();
            if (invalid) return audit?.Error(401) ?? ApiHost.InvalidSession();
            if (result!.AuditUnavailable)
                return audit?.Error(503) ?? Results.Json(new ApiResult(false, EmergencyAccessEndpoints.DowntimeMessage), statusCode: 503);
            if (audit is not null && (result.Head is null || result.Kind != "ImagingStudy")) return audit.Error(404);
            return Response(result);
        }

        IResult Response(ReadDecision result) => result.Head is null ? Results.NotFound()
            : includeHead ? Results.Ok(result.Head) : Results.Ok(result.Head.Envelope);
    }

    private static async Task<ReadDecision> ReadDecisionAsync(Guid id, HttpContext ctx,
        ClinicalAccess access, IClinicalStore store, IWorkflowStore workflow, bool allowEmergency, bool recordEmergencyAudit,
        CancellationToken cancellationToken, int? requestedVersion = null)
    {
        if (requestedVersion < 1) return new("unknown", null, new("version_not_found"));
        var history = await workflow.ReadAsync<RecordHistory>(RecordKey(id), cancellationToken);
        StoredClinicalRecord? record;
        int version;
        if (requestedVersion is { } number)
        {
            var root = await store.FindAsync(id, cancellationToken);
            if (root?.Envelope is not { } rootEnvelope || rootEnvelope.Id != id || root.RootId is not null)
                return new("unknown", null, new("record_not_found"));
            if (rootEnvelope.Kind == "ImagingStudy") return new("ImagingStudy", null, new("unsupported_resource"));
            if (rootEnvelope.Kind != "Observation") return new("unknown", null, new("unsupported_resource"));
            var blob = number == 1 ? id : history?.Versions.Find(v => v.Description.Number == number)?.Blob;
            record = number == 1 ? root : blob.HasValue ? await store.FindAsync(blob.Value, cancellationToken) : null;
            if (record?.Envelope is not { Kind: "Observation" } target || target.Id != blob ||
                (record.RootId ?? target.Id) != id || target.Scope != rootEnvelope.Scope)
                return new("Observation", null, new("version_not_found"));
            version = number;
        }
        else
        {
            var last = history?.Versions.LastOrDefault();
            var blob = last?.Blob ?? id;
            record = await store.FindAsync(blob, cancellationToken);
            if (record?.Envelope is not { } target || target.Id != blob || (record.RootId ?? target.Id) != id)
                return new("unknown", null, new("record_not_found"));
            version = last?.Description.Number ?? 1;
        }
        var envelope = record.Envelope;
        var patient = access.FindByScope(envelope.Scope);
        if (patient is null) return new(envelope.Kind, null, new("patient_mapping_missing"), ResolvedVersion: version);
        var permission = envelope.Kind switch { "Observation" => "Read", "ImagingStudy" => "ReadImaging", _ => null };
        if (permission is null) return new("unknown", null, new("unsupported_resource"));
        var state = await access.StateAsync(patient.Scope, cancellationToken);
        int policyVersion = state?.Policy(ClinicalAccess.Category(envelope.Kind)).Version ?? 0;
        var user = Current(ctx);
        var evaluated = await access.EvaluateAsync(user, patient, state, permission, cancellationToken);
        int? historyRevision = null;
        if (requestedVersion.HasValue)
        {
            var historyAccess = await access.EvaluateAsync(user, patient, state, "ReadHistory", cancellationToken);
            historyRevision = historyAccess.GrantRevision;
            if (evaluated.Allowed && !historyAccess.Allowed) evaluated = historyAccess;
        }
        if (!evaluated.Allowed && allowEmergency && requestedVersion is null)
        {
            var scoped = ctx.RequestServices.GetRequiredService<ScopedAuthority>();
            var clock = ctx.RequestServices.GetRequiredService<TimeProvider>();
            if (scoped.Enabled && await EmergencyAccessEndpoints.ActivePatientEmergencyAsync(
                scoped, workflow, clock, user, patient, cancellationToken) is { } emergency)
            {
                if (!CurrentPolicy(envelope, state))
                {
                    await access.QueueStaleRecordAsync(envelope, cancellationToken);
                    return new(envelope.Kind, null, evaluated with { Reason = "stale_policy_version" }, policyVersion, ResolvedVersion: version);
                }
                if (recordEmergencyAudit && !await EmergencyAccessEndpoints.TryRecordEmergencyReadAsync(
                    workflow, clock, emergency, user, "emergency-record-read", patient.PatientId, cancellationToken))
                {
                    return new(envelope.Kind, null, evaluated with { Reason = "emergency_audit_unavailable" },
                        policyVersion, emergency, AuditUnavailable: true, ResolvedVersion: version);
                }
                return new(envelope.Kind, new(version, envelope, false),
                    evaluated with { Reason = "emergency_allowed", Permission = true, Unexpired = true }, policyVersion, emergency, ResolvedVersion: version);
            }
        }
        if (!evaluated.Allowed) return new(envelope.Kind, null, evaluated, policyVersion, ResolvedVersion: version);
        if (!CurrentPolicy(envelope, state))
        {
            await access.QueueStaleRecordAsync(envelope, cancellationToken);
            return new(envelope.Kind, null, evaluated with { Reason = "stale_policy_version" }, policyVersion, ResolvedVersion: version);
        }
        bool canUpdate = requestedVersion is null && envelope.Kind == "Observation" && await access.AllowsAsync(user, patient, state, "Update");
        return new(envelope.Kind, new(version, envelope, canUpdate), evaluated, policyVersion,
            ResolvedVersion: version, HistoryGrantRevision: historyRevision);
    }

    private static async Task<IResult> ReadHistoryAsync(Guid id, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        var history = await workflow.ReadAsync<RecordHistory>(RecordKey(id), cancellationToken);
        if (await CanReadHistory(id, ctx, access, store, cancellationToken) is not { } root) return Results.NotFound();
        ClinicalVersion[] versions = history is null ? [new(1, root.Author, root.CreatedAt)] : history.Versions.Select(v => v.Description).ToArray();
        return Results.Ok(versions);
    }

    private static Task<IResult> ReadVersionAsync(Guid id, int number, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, IWorkflowStore workflow, CancellationToken cancellationToken) =>
        ReadAuditedAsync(id, ctx, access, store, workflow, includeHead: false, cancellationToken, number);

    private static async Task<StoredClinicalRecord?> CanReadHistory(Guid id, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, CancellationToken cancellationToken)
    {
        var root = await store.FindAsync(id, cancellationToken);
        if (root?.Envelope is not { Kind: "Observation" } envelope || envelope.Id != id || root.RootId is not null ||
            access.FindByScope(envelope.Scope) is not { } patient) return null;
        var state = await access.StateAsync(patient.Scope, cancellationToken);
        return await access.AllowsAsync(Current(ctx), patient, state, "Read") && await access.AllowsAsync(Current(ctx), patient, state, "ReadHistory") ? root : null;
    }

    private static async Task<IResult> UpdateObservationAsync(Guid id, ClinicalCorrection input, HttpContext ctx, ClinicalAccess access,
        IClinicalStore store, IWorkflowStore workflow, IFhirObservationService fhir, ClinicalCryptography crypto,
        IConfiguration configuration, TimeProvider clock, CancellationToken cancellationToken)
    {
        var head = await GetHeadAsync(id, ctx, access, store, workflow, cancellationToken);
        if (head is null || !head.CanUpdate || access.FindByScope(head.Envelope.Scope) is not { } patient) return Results.NotFound();
        if (head.Version != input.ExpectedVersion) return StaleVersion();
        if (input.Observation is null || input.Observation.PatientId != patient.PatientId)
            return Results.BadRequest(new ApiResult(false, "Mã bệnh nhân của bản đính chính phải khớp hồ sơ."));

        var doctor = Current(ctx);
        var observation = fhir.ConvertDoctorObservation(input.Observation, doctor.StaffId, doctor.FullName);
        if (observation.Outcome != FhirObservationOutcome.Success)
            return Results.BadRequest(new ApiResult(false, observation.ToMessage("Thông tin quan sát")));
        var root = (await store.FindAsync(id, cancellationToken))!;
        var resource = JsonNode.Parse(observation.FhirJson!)!.AsObject();
        resource["id"] = id.ToString("N");
        resource["status"] = "amended";
        resource["subject"] = new JsonObject { ["reference"] = $"Patient/{patient.PatientId}" };
        var savedAt = clock.GetUtcNow();
        resource["issued"] = savedAt.ToString("O");
        if (root.CreatedAt is { } originalAt) resource["effectiveDateTime"] = originalAt.ToString("O");
        else resource.Remove("effectiveDateTime");
        if (root.Author is { } originalAuthor)
            resource["performer"] = new JsonArray(new JsonObject { ["reference"] = $"Practitioner/{originalAuthor}" });
        else resource.Remove("performer");
        var blob = Guid.NewGuid();
        var envelope = await SealAsync(crypto, configuration, blob, patient.Scope, "Observation", resource,
            head.Envelope.PolicyVersion, cancellationToken);
        if (!await access.SaveAuthorizedAsync(patient, doctor, "Update", new(envelope, null, id, doctor.StaffId, savedAt),
            null, store, cancellationToken)) return StaleVersion();

        var state = await access.StateAsync(patient.Scope, cancellationToken);
        if (!await access.AllowsAsync(doctor, patient, state, "Read") || !await access.AllowsAsync(doctor, patient, state, "Update") || !CurrentPolicy(envelope, state))
            return StaleVersion();
        var saved = await workflow.ChangeAsync<RecordHistory, ClinicalVersion?>(RecordKey(id), existing =>
        {
            var history = existing ?? new([new RecordVersion(id, new(1, root.Author, root.CreatedAt))]);
            if (history.Versions[^1].Description.Number != input.ExpectedVersion) return (null, null);
            var version = new ClinicalVersion(checked(input.ExpectedVersion + 1), doctor.StaffId, savedAt);
            history.Versions.Add(new(blob, version));
            return (history, version);
        }, cancellationToken);
        return saved is null ? StaleVersion() : Results.Ok(saved);
    }

    private static IResult StaleVersion() => Results.Conflict(new ApiResult(false, "Hồ sơ hoặc quyền đã thay đổi. Hãy mở lại bản hiện tại."));

    private static bool CurrentPolicy(ClinicalEnvelope envelope, ClinicalPatientState? state) =>
        envelope.PolicyVersion == (state?.Policy(ClinicalAccess.Category(envelope.Kind)).Version ?? 0);

    private static Task<IResult> ReadDicomAsync(Guid id, string instanceUid, HttpContext ctx,
        ClinicalAccess access, IClinicalStore store, ClinicalOrthanc orthanc, IWorkflowStore workflow, CancellationToken cancellationToken) =>
        ReadProtectedDicomAsync(id, instanceUid, null, ctx, access, store, orthanc, workflow, cancellationToken);

    private static Task<IResult> ReadViewerDicomAsync(string patientId, Guid id, string instanceUid, HttpContext ctx,
        ClinicalAccess access, IClinicalStore store, ClinicalOrthanc orthanc, IWorkflowStore workflow, CancellationToken cancellationToken) =>
        ReadProtectedDicomAsync(id, instanceUid, patientId, ctx, access, store, orthanc, workflow, cancellationToken);

    private static async Task<IResult> ReadProtectedDicomAsync(Guid id, string instanceUid, string? hospitalPatientId, HttpContext ctx,
        ClinicalAccess access, IClinicalStore store, ClinicalOrthanc orthanc, IWorkflowStore workflow, CancellationToken cancellationToken)
    {
        if (!ClinicalOrthanc.IsUid(instanceUid)) return Results.BadRequest(new ApiResult(false, "SOP Instance UID không hợp lệ."));
        var record = await store.FindAsync(id, cancellationToken);
        if (record?.Envelope is not { Kind: "ImagingStudy" } envelope || envelope.Id != id ||
            record.StudyInstanceUid is not { } study || !ClinicalOrthanc.IsUid(study) ||
            ImagingStudyId(envelope.Scope, study) != id ||
            access.FindByScope(envelope.Scope) is not { } patient ||
            hospitalPatientId is not null && access.FindByHospitalId(hospitalPatientId)?.Scope != patient.Scope)
            return Results.NotFound();
        var account = Current(ctx);
        var scoped = ctx.RequestServices.GetRequiredService<ScopedAuthority>();
        var clock = ctx.RequestServices.GetRequiredService<TimeProvider>();
        var policy = await access.StateAsync(patient.Scope, cancellationToken);
        bool normalInitial = await MayRead(account, policy);
        EmergencyGrant? emergencyInitial = !normalInitial && scoped.Enabled
            ? await EmergencyAccessEndpoints.ActivePatientEmergencyAsync(scoped, workflow, clock, account, patient, cancellationToken)
            : null;
        bool initiallyAllowed = normalInitial || (emergencyInitial is not null && CurrentPolicy(envelope, policy) && policy?.Policy("imaging").Pending != true);
        bool denied = !initiallyAllowed;
        bool queueStale = false;
        ClinicalEnvelope? dicom = null;
        EmergencyLedger? emergencySnapshot = null;
        try
        {
            // Khi đã từ chối, chỉ dùng dữ liệu nghiên cứu phía máy chủ để xác minh UID, không tải ảnh.
            if ((!initiallyAllowed || hospitalPatientId is not null) && !await HasCanonicalInstanceAsync())
                return Results.NotFound();
            if (initiallyAllowed)
            {
                if (!normalInitial && emergencyInitial is not null &&
                    !await EmergencyAccessEndpoints.TryRecordEmergencyReadAsync(workflow, clock, emergencyInitial, account, "emergency-dicom-read", patient.PatientId, cancellationToken))
                    return Results.Json(new ApiResult(false, EmergencyAccessEndpoints.DowntimeMessage), statusCode: 503);
                dicom = await orthanc.ReadInstanceAsync(patient, study, instanceUid, cancellationToken);
                // Chụp lại liên kết FHIR sau khi tải ảnh; tránh gọi FHIR trong giao dịch SQL.
                if (dicom is null || hospitalPatientId is not null && !await HasCanonicalInstanceAsync())
                {
                    var current = await ApiHost.FindCurrentUserAsync(ctx);
                    return current?.UserId == account.UserId ? Results.NotFound() : ApiHost.InvalidSession();
                }
            }

            async Task<DicomReleaseDecision> RecordDecisionAsync()
            {
                if (scoped.Enabled && !normalInitial)
                    emergencySnapshot = await workflow.ReadAsync<EmergencyLedger>(EmergencyAccessEndpoints.StateKey, cancellationToken);
                return await workflow.DecideDicomReleaseAsync(
                    account.UserId, patient.Scope, id, instanceUid, DecideAsync, cancellationToken);
            }
            var decision = await (scoped.Enabled ? scoped.SerializeAsync(RecordDecisionAsync, cancellationToken) : RecordDecisionAsync());
            if (decision == DicomReleaseDecision.InvalidSession) return ApiHost.InvalidSession();
            if (decision == DicomReleaseDecision.Released)
            {
                if (!normalInitial && emergencyInitial is not null &&
                    !await EmergencyAccessEndpoints.TryRecordEmergencyReadAsync(workflow, clock, emergencyInitial, account, "emergency-dicom-release", patient.PatientId, cancellationToken))
                    return Results.Json(new ApiResult(false, EmergencyAccessEndpoints.DowntimeMessage), statusCode: 503);
                return Results.Ok(dicom);
            }
            if (queueStale && dicom is not null) await access.QueueStaleRecordAsync(dicom, cancellationToken);
            return Results.NotFound();
        }
        catch (Exception ex) when (denied && !cancellationToken.IsCancellationRequested)
        {
            // Giữ phản hồi thống nhất khi việc xác minh hoặc ghi nhận một yêu cầu đã bị từ chối gặp lỗi.
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("DicomReleaseAudit")
                .LogWarning("Không hoàn tất ghi nhận từ chối DICOM ({ExceptionType}).", ex.GetType().Name);
            return Results.NotFound();
        }

        /// <summary>Đối chiếu quyền đọc và phiên bản chính sách của hồ sơ.</summary>
        /// <param name="user">Tài khoản đã xác minh.</param>
        /// <param name="state">Trạng thái quyền hiện tại của bệnh nhân.</param>
        async Task<bool> MayRead(User user, ClinicalPatientState? state) =>
            await access.AllowsAsync(user, patient, state, "ReadImaging") && CurrentPolicy(envelope, state) &&
            state?.Policy("imaging").Pending != true;

        // Tuyến viewer dựa trên ImagingStudy. Tuyến clinical đã dùng liên kết Orthanc khi được phép tải.
        // Khi từ chối ngay từ đầu, đối chiếu FHIR để xác minh nguồn gốc mà không tải ảnh từ Orthanc.
        async Task<bool> HasCanonicalInstanceAsync() =>
            await store.ReadImagingStudyAsync(record, cancellationToken) is { } canonical &&
            StudyText(canonical, "status") == "available" && MatchesStudy(canonical, record.StudyResourceId, patient, study) &&
            StudyInstances(canonical).Contains(instanceUid, StringComparer.Ordinal);

        /// <summary>Ra quyết định trong khi kho workflow giữ khóa trạng thái bệnh nhân.</summary>
        /// <param name="state">Trạng thái đọc được dưới khóa cùng giao dịch ghi audit.</param>
        async Task<DicomReleaseDecision> DecideAsync(ClinicalPatientState? state)
        {
            var current = await ApiHost.FindCurrentUserAsync(ctx);
            if (current is null || current.UserId != account.UserId) return DicomReleaseDecision.InvalidSession;
            if (access.FindByScope(patient.Scope) is not { } mapped || mapped.PatientId != patient.PatientId ||
                mapped.DicomPatientId != patient.DicomPatientId ||
                scoped.Enabled && mapped.OrganizationScope != patient.OrganizationScope ||
                hospitalPatientId is not null && access.FindByHospitalId(hospitalPatientId)?.Scope != patient.Scope)
                return DicomReleaseDecision.Unverified;
            bool allowedNow = await MayRead(current, state) ||
                (scoped.Enabled && CurrentPolicy(envelope, state) && state?.Policy("imaging").Pending != true &&
                 await EmergencyAccessEndpoints.ActivePatientEmergencyAsync(
                     scoped, workflow, clock, current, patient, cancellationToken, emergencySnapshot, readFromStore: false) is not null);
            bool allowed = initiallyAllowed && allowedNow;
            queueStale = allowed && dicom is not null && !CurrentPolicy(dicom, state);
            denied = !allowed || queueStale;
            return denied ? DicomReleaseDecision.Denied : DicomReleaseDecision.Released;
        }

    }

    private static async Task<ClinicalEnvelope> SealAsync(ClinicalCryptography crypto, IConfiguration configuration,
        Guid id, Guid scope, string kind, JsonObject resource, int policyVersion, CancellationToken cancellationToken)
    {
        var publicKey = configuration["Clinical:AbePublicKey"] ?? throw new InvalidOperationException("Set Clinical:AbePublicKey.");
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(resource, JsonSerializerOptions.Web);
        try { return await crypto.SealAsync(publicKey, id, scope, kind, plaintext, cancellationToken, policyVersion, recovery: true); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    private static Uri Endpoint(string url, bool allowLoopback)
    {
        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !(uri.Scheme == "https" || allowLoopback && uri.IsLoopback && uri.Scheme == "http"))
            throw new InvalidOperationException("Invalid clinical upstream URL.");
        return uri;
    }

    private static Guid ImagingStudyId(Guid scope, string studyInstanceUid)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"hospital-imaging-study-v1:{scope:N}:{studyInstanceUid}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static HttpClientHandler NoRedirects() => new() { AllowAutoRedirect = false };
    private static User Current(HttpContext ctx) => (User)ctx.Items["AuthenticatedUser"]!;
    private static IResult Denied() => Results.Json(new ApiResult(false, "Bạn không có quyền thao tác với hồ sơ này."), statusCode: 403);
    private static IResult Saved(Guid id) => Results.Created($"/api/clinical/records/{id:N}", new ClinicalSaved(id));
}
