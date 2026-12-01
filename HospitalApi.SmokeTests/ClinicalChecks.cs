using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hospital.Imaging;
using HospitalApi;
using HospitalUsers.Models;
using HospitalUsers.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

internal static partial class ClinicalChecks
{
    public static async Task Run(string tool)
    {
        var work = Directory.CreateTempSubdirectory("hospital-clinical-");
        try { await RunCore(tool, work.FullName); }
        finally
        {
            // Xóa nhật ký giả do hai cấu hình workflow trong đợt kiểm thử tạo ra.
            foreach (string name in new[] { "workflow.json", "azure-workflow.json" })
            {
                var audit = new DirectoryInfo(Path.Combine(work.FullName, name + ".dicom-release-audit"));
                if (!audit.Exists) continue;
                foreach (var entry in audit.EnumerateFiles()) entry.Delete();
                audit.Delete();
            }
            foreach (string file in work.EnumerateFiles().Select(f => f.FullName)) File.Delete(file);
            work.Delete();
        }
    }

    private static async Task RunCore(string tool, string directory)
    {
        var publicKey = Path.Combine(directory, "public.key");
        var masterKey = Path.Combine(directory, "master.key");
        var doctorKey = Path.Combine(directory, "doctor.key");
        var wrongKey = Path.Combine(directory, "wrong.key");
        var observationKey = Path.Combine(directory, "observation.key");
        var recoveryKey = Path.Combine(directory, "recovery.key");
        var nextKey = Path.Combine(directory, "next.key");
        Guid scope = Guid.NewGuid();
        Guid otherScope = Guid.NewGuid();
        await RunTool(tool, "setup", publicKey, masterKey);
        await RunTool(tool, "issue-doctor", masterKey, doctorKey, $"observation:{scope:N}", $"imaging:{scope:N}", $"observation:{otherScope:N}", $"imaging:{otherScope:N}");
        await RunTool(tool, "issue-doctor", masterKey, wrongKey, $"observation:{Guid.NewGuid():N}");
        await RunTool(tool, "issue-doctor", masterKey, observationKey, $"observation:{scope:N}");
        await RunTool(tool, "issue-recovery", masterKey, recoveryKey);

        var clock = new MutableClock();
        var users = new MemoryRepository();
        users.Users[1] = users.Users[99] with { UserId = 1, StaffId = "BV-D001", IsAdmin = false };
        users.Users[2] = users.Users[99] with { UserId = 2, StaffId = "BV-D002", IsAdmin = false };
        users.Users[3] = users.Users[1] with { UserId = 3, StaffId = "BV-N001", ApprovedRole = "Nurse", ManagedRoom = "R1" };
        users.Users[4] = users.Users[3] with { UserId = 4, StaffId = "BV-N002" };
        users.Users[5] = users.Users[3] with { UserId = 5, StaffId = "BV-N003", ManagedRoom = "R2" };
        users.Users[6] = users.Users[3] with { UserId = 6, StaffId = "BV-N004" };
        var credentials = new MemoryAuthenticators(users);
        foreach (int userId in users.Users.Keys) credentials.Records[userId] = new("unused", Guid.NewGuid(), 0, null);

        var crypto = new ClinicalCryptography(tool);
        const string dicomPatient = "DEMO-DICOM1";
        var fixture = DicomFixture.Parse(await DicomFixture.Create(dicomPatient), dicomPatient);
        var (studyUid, seriesUid, sop) = fixture.Uids;
        const string orthancId = "12345678-12345678-12345678-12345678-12345678";
        var dicom = fixture.Bytes;
        int archiveWrites = 0;
        bool rejectDigest = false;
        var orthancEnvelope = await crypto.SealAsync(publicKey, Guid.NewGuid(), scope, "Dicom", dicom, CancellationToken.None);
        // Chuẩn bị ảnh, UID và phạm vi mã hóa độc lập cho bệnh nhân thứ hai.
        const string secondDicomPatient = "DEMO-DICOM2";
        const string secondOrthancId = "87654321-87654321-87654321-87654321-87654321";
        var secondFixture = DicomFixture.Parse(await DicomFixture.Create(secondDicomPatient), secondDicomPatient);
        var (secondStudy, secondSeries, secondSop) = secondFixture.Uids;
        var secondEnvelope = await crypto.SealAsync(publicKey, Guid.NewGuid(), otherScope, "Dicom",
            secondFixture.Bytes, CancellationToken.None);
        Guid requestedRotationScope = Guid.Empty;
        var fake = WebApplication.CreateBuilder(["--Logging:LogLevel:Default=None", "--Logging:EventLog:LogLevel:Default=None"]);
        await using var orthanc = fake.Build();
        orthanc.MapPost("/tools/find", async (HttpContext request) =>
        {
            var body = await request.Request.ReadFromJsonAsync<JsonElement>();
            var requestedStudy = body.GetProperty("Query").GetProperty("StudyInstanceUID").GetString();
            return requestedStudy == secondStudy ? new[] { secondOrthancId } :
                archiveWrites > 0 ? new[] { orthancId } : [];
        });
        orthanc.MapPost("/instances", async (HttpContext request) =>
        {
            using var received = new MemoryStream();
            await request.Request.Body.CopyToAsync(received);
            if (!received.ToArray().SequenceEqual(dicom)) return Results.BadRequest();
            archiveWrites++;
            return Results.Ok();
        });
        orthanc.MapPost($"/hospital-envelopes/instances/{orthancId}/verify", async (HttpContext request) =>
        {
            var body = await request.Request.ReadFromJsonAsync<JsonElement>();
            return !rejectDigest && body.GetProperty("scope").GetGuid() == scope &&
                body.GetProperty("sha256").GetString() == Convert.ToHexString(SHA256.HashData(dicom))
                ? Results.NoContent() : Results.Conflict();
        });
        var orthancJson = new JsonSerializerOptions();
        orthanc.MapGet($"/studies/{orthancId}", () => Results.Json(new
        {
            MainDicomTags = new { StudyInstanceUID = studyUid, StudyDate = "20260102" },
            PatientMainDicomTags = new { PatientID = dicomPatient }, Series = new[] { orthancId }
        }, orthancJson));
        orthanc.MapGet($"/series/{orthancId}", () => Results.Json(new
        {
            MainDicomTags = new { SeriesInstanceUID = seriesUid, Modality = "DX" }, Instances = new[] { orthancId }
        }, orthancJson));
        orthanc.MapGet($"/instances/{orthancId}/simplified-tags", () => Results.Json(new
        {
            PatientID = dicomPatient, StudyInstanceUID = studyUid, SeriesInstanceUID = seriesUid,
            SOPInstanceUID = sop, SOPClassUID = "1.2.840.10008.5.1.4.1.1.1"
        }, orthancJson));
        // Dừng đúng một phản hồi Orthanc để thử thu hồi khi yêu cầu ảnh đang chạy.
        int pauseNextImageRead = 0;
        var imageReadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseImageRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        orthanc.MapGet($"/hospital-envelopes/instances/{orthancId}", async (CancellationToken cancellationToken) =>
        {
            if (Interlocked.Exchange(ref pauseNextImageRead, 0) == 1)
            {
                imageReadStarted.TrySetResult();
                await releaseImageRead.Task.WaitAsync(cancellationToken);
            }
            return orthancEnvelope;
        });
        orthanc.MapGet($"/studies/{secondOrthancId}", () => Results.Json(new
        {
            MainDicomTags = new { StudyInstanceUID = secondStudy, StudyDate = "20260103" },
            PatientMainDicomTags = new { PatientID = secondDicomPatient }, Series = new[] { secondOrthancId }
        }, orthancJson));
        orthanc.MapGet($"/series/{secondOrthancId}", () => Results.Json(new
        {
            MainDicomTags = new { SeriesInstanceUID = secondSeries, Modality = "DX" }, Instances = new[] { secondOrthancId }
        }, orthancJson));
        orthanc.MapGet($"/instances/{secondOrthancId}/simplified-tags", () => Results.Json(new
        {
            PatientID = secondDicomPatient, StudyInstanceUID = secondStudy, SeriesInstanceUID = secondSeries,
            SOPInstanceUID = secondSop, SOPClassUID = "1.2.840.10008.5.1.4.1.1.1"
        }, orthancJson));
        orthanc.MapGet($"/hospital-envelopes/instances/{secondOrthancId}", () => secondEnvelope);
        orthanc.MapPost("/hospital-envelopes/rotation", async (HttpContext request) =>
        {
            var job = await request.Request.ReadFromJsonAsync<JsonElement>();
            requestedRotationScope = Guid.Parse(job.GetProperty("scope").GetString()!);
            if (requestedRotationScope != scope) return Results.BadRequest();
            int version = job.GetProperty("policyVersion").GetInt32();
            orthancEnvelope = await crypto.SealAsync(publicKey, orthancEnvelope.Id, scope, "Dicom", dicom,
                request.RequestAborted, version);
            return Results.Ok(new { complete = true });
        });
        await Start(orthanc);

        string[] settings = [
            "--Logging:LogLevel:Default=None", "--Logging:EventLog:LogLevel:Default=None", "--Logging:Console:LogLevel:Default=Warning",
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Clinical:Enabled=true", "--Clinical:LocalStore=" + directory, "--Clinical:AbeTool=" + tool,
            "--Clinical:AbePublicKey=" + publicKey, "--Clinical:OrthancUrl=" + Address(orthanc),
            "--Workflow:LocalPath=" + Path.Combine(directory, "workflow.json"),
            "--Workflow:ProtectionKeys=" + directory,
            "--Clinical:RunRotationWorker=true", "--Clinical:RecoveryKey=" + recoveryKey,
            "--Clinical:OrthancRotationPassword=synthetic-rotation-password",
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104",
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:DicomPatientId=" + dicomPatient,
            "--Clinical:Patients:0:HospitalPatientId=DEMO-P1", "--Clinical:Patients:0:DisplayName=Test Patient",
            "--Clinical:Patients:0:Scope=" + scope.ToString("N"), "--Clinical:Patients:0:TreatmentConsent=true",
            "--Clinical:Patients:0:Grants:0:StaffId=BV-D001", "--Clinical:Patients:0:Grants:0:Read=true",
            "--Clinical:Patients:0:Grants:0:Write=true", "--Clinical:Patients:0:Grants:0:LinkImaging=true",
            "--Clinical:Patients:0:Grants:0:ReadImaging=true", "--Clinical:Patients:0:Grants:0:ExpiresAt=" + clock.Now.AddMinutes(1).ToString("O"),
            "--Clinical:Patients:1:PatientId=P2", "--Clinical:Patients:1:Scope=" + otherScope.ToString("N"),
            "--Clinical:Patients:1:DicomPatientId=" + secondDicomPatient,
            "--Clinical:Patients:1:TreatmentConsent=true", "--Clinical:Patients:1:Grants:0:StaffId=BV-D001",
            "--Clinical:Patients:1:Grants:0:Read=true", "--Clinical:Patients:1:Grants:0:Write=true",
            "--Clinical:Patients:1:Grants:0:ExpiresAt=" + clock.Now.AddHours(1).ToString("O")
        ];
        await using var app = ApiHost.Build(settings, users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
        {
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, PrivateSocketTestFilter>();
            services.AddSingleton<IOperationsRepository>(new MemoryOperations(users));
        });
        await Start(app);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = Address(app) };
        string an = Token(1), other = Token(2);
        const string route = "api/clinical/observations";
        const string marker = "synthetic observation secret";
        var body = new { PatientId = "P1", ObservationData = marker };
        using var unauthorized = await Send(HttpMethod.Post, route, null, body);
        Check(unauthorized.StatusCode == HttpStatusCode.Unauthorized, "Clinical routes require a session");
        using var forbidden = await Send(HttpMethod.Post, route, other, body);
        Check(forbidden.StatusCode == HttpStatusCode.Forbidden, "Approved doctor without patient grant cannot write");
        using var created = await Send(HttpMethod.Post, route, an, body);
        Check(created.StatusCode == HttpStatusCode.Created, "Assigned doctor stores encrypted observation");
        var saved = (await created.Content.ReadFromJsonAsync<ClinicalSaved>())!;
        var stored = await File.ReadAllTextAsync(Path.Combine(directory, $"{saved.Id:N}.json"));
        Check(!stored.Contains(marker, StringComparison.Ordinal), "Observation plaintext is absent from storage");
        var recordPath = $"api/clinical/records/{saved.Id:N}";
        using var deniedRead = await Send(HttpMethod.Get, recordPath, other);
        Check(deniedRead.StatusCode == HttpStatusCode.NotFound, "Unassigned doctor cannot download ciphertext");
        using var fetched = await Send(HttpMethod.Get, recordPath, an);
        var envelope = (await fetched.Content.ReadFromJsonAsync<ClinicalEnvelope>())!;
        Check(envelope.Kind == "Observation", "Assigned doctor receives a FHIR envelope");
        byte[] correctKey = await File.ReadAllBytesAsync(doctorKey);
        Check(Encoding.UTF8.GetString(await crypto.OpenAsync(envelope, correctKey, CancellationToken.None)).Contains(marker), "Real CP-ABE and AES-GCM open the observation");
        await CheckRejected(envelope, await File.ReadAllBytesAsync(wrongKey), "A key for a different patient cannot decrypt");
        await CheckRejected(envelope with { Scope = Guid.NewGuid() }, correctKey, "AES-GCM rejects modified envelope routing metadata");

        const string importPath = "api/clinical/imaging-import-patients/DEMO-P1";
        using var deniedImport = await Send(HttpMethod.Post, importPath, other, DicomContent(dicom));
        Check(deniedImport.StatusCode == HttpStatusCode.NotFound && archiveWrites == 0,
            "A doctor lacking LinkImaging cannot write into Orthanc");
        using var validated = await Send(HttpMethod.Post, importPath + "?validateOnly=true", an, DicomContent(dicom));
        Check(validated.StatusCode == HttpStatusCode.NoContent && archiveWrites == 0,
            "Validate-only checks the protected mapping without writing an image");
        using var wrongImport = await Send(HttpMethod.Post, importPath, an, DicomContent(await DicomFixture.Create("DEMO-OTHER")));
        Check(wrongImport.StatusCode == HttpStatusCode.BadRequest && archiveWrites == 0,
            "The import path rejects a DICOM file belonging to another patient before storage");
        using var linked = await Send(HttpMethod.Post, importPath, an, DicomContent(dicom));
        Check(linked.StatusCode == HttpStatusCode.Created && archiveWrites == 1,
            $"HospitalApi verifies and publishes a DICOM after encrypted Orthanc storage ({linked.StatusCode})");
        var imaging = (await linked.Content.ReadFromJsonAsync<ClinicalSaved>())!;
        var dicomPath = $"api/clinical/imaging-studies/{imaging.Id:N}/instances/{sop}";
        using var retried = await Send(HttpMethod.Post, importPath, an, DicomContent(dicom));
        Check((await retried.Content.ReadFromJsonAsync<ClinicalSaved>())?.Id == imaging.Id && archiveWrites == 1,
            "Reimport verifies the existing bytes without storing another copy");
        rejectDigest = true;
        using var digestMismatch = await Send(HttpMethod.Post, importPath, an, DicomContent(dicom));
        Check(digestMismatch.StatusCode == HttpStatusCode.Conflict && archiveWrites == 1,
            "An Orthanc digest mismatch stops the import before a new write");
        rejectDigest = false;
        using var republished = await Send(HttpMethod.Post, "api/clinical/imaging-studies", an, new ClinicalImagingRequest("P1", studyUid));
        Check((await republished.Content.ReadFromJsonAsync<ClinicalSaved>())?.Id == imaging.Id,
            "Relinking the same DICOM UID reuses the protected record ID");
        using var viewerPatients = await Send(HttpMethod.Get, "api/imaging/patients", an);
        var patientItems = (await viewerPatients.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("patients");
        Check(patientItems.GetArrayLength() == 1 && patientItems[0].GetProperty("patientId").GetString() == "DEMO-P1",
            "The viewer uses the hospital ID and only lists patients with ReadImaging");
        using var importMapping = await Send(HttpMethod.Get, "api/clinical/imaging-import-patients/DEMO-P1", an);
        var mapped = await importMapping.Content.ReadFromJsonAsync<JsonElement>();
        Check(mapped.GetProperty("fhirPatientId").GetString() == "P1" && mapped.GetProperty("dicomPatientId").GetString() == dicomPatient,
            "The importer uses the same hospital, FHIR and DICOM patient mapping");
        using var studyList = await Send(HttpMethod.Get, "api/imaging/patients/DEMO-P1/studies", an);
        Check(studyList.StatusCode == HttpStatusCode.OK, $"The imaging viewer reads the published study ({studyList.StatusCode})");
        var studyItems = (await studyList.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("studies");
        Check(studyItems.GetArrayLength() == 1 && studyItems[0].GetProperty("imageId").GetString() == sop,
            "The viewer lists one study and the real SOP Instance UID after a retry");
        var viewerPath = $"api/imaging/patients/DEMO-P1/studies/{studyItems[0].GetProperty("recordId").GetGuid():N}/images/{sop}";
        string auditPath = Path.Combine(directory, "workflow.json.dicom-release-audit");
        string doctorGrantPath = "api/admin/clinical/patients/P1/grants/BV-D001";
        string auditAdmin = Token(99);
        using var beforeAuditRead = await Send(HttpMethod.Get, doctorGrantPath, auditAdmin);
        int? revisionBeforeAuditRead = (await beforeAuditRead.Content.ReadFromJsonAsync<ClinicalGrantView>())?.Revision;
        int auditCountBeforeViewer = ReadReleaseAudit().Length;
        using var viewerImage = await Send(HttpMethod.Get, viewerPath, an);
        Check((await viewerImage.Content.ReadFromJsonAsync<ClinicalEnvelope>())?.Ciphertext.SequenceEqual(orthancEnvelope.Ciphertext) == true,
            "The viewer downloads an encrypted DICOM envelope rather than raw pixels");
        Check(ReadReleaseAudit() is { } afterViewer && afterViewer.Length == auditCountBeforeViewer + 1 &&
            afterViewer.Count(entry => MatchesReleaseEvent(entry, "Released")) == 1,
            "The viewer commits one attributable DICOM release audit event");
        using var crossPatient = await Send(HttpMethod.Get, viewerPath.Replace("DEMO-P1", "P2", StringComparison.Ordinal), an);
        using var unknownInstance = await Send(HttpMethod.Get, viewerPath[..viewerPath.LastIndexOf('/')] + "/1.2.826.999", an);
        using var unknownClinicalInstance = await Send(HttpMethod.Get, dicomPath[..dicomPath.LastIndexOf('/')] + "/1.2.826.999", an);
        Check(crossPatient.StatusCode == HttpStatusCode.NotFound && unknownInstance.StatusCode == HttpStatusCode.NotFound &&
            unknownClinicalInstance.StatusCode == HttpStatusCode.NotFound &&
            ReadReleaseAudit().Length == auditCountBeforeViewer + 1, "Unverified patient and instance bindings create no audit event");
        using var falseStudy = await Send(HttpMethod.Post, "api/clinical/imaging-studies", an, new ClinicalImagingRequest("P1", "1.2.826.999"));
        Check(falseStudy.StatusCode == HttpStatusCode.NotFound, "Orthanc study UID is independently checked");
        using var dicomReply = await Send(HttpMethod.Get, dicomPath, an);
        var encryptedDicom = (await dicomReply.Content.ReadFromJsonAsync<ClinicalEnvelope>())!;
        Check((await crypto.OpenAsync(encryptedDicom, correctKey, CancellationToken.None)).SequenceEqual(dicom), "Authorized DICOM download opens with patient key");
        Check(ReadReleaseAudit().Count(entry => MatchesReleaseEvent(entry, "Released")) == 2,
            "The clinical download alias also commits one release event");
        using var afterAuditRead = await Send(HttpMethod.Get, doctorGrantPath, auditAdmin);
        Check(revisionBeforeAuditRead.HasValue &&
            (await afterAuditRead.Content.ReadFromJsonAsync<ClinicalGrantView>())?.Revision == revisionBeforeAuditRead,
            "DICOM release auditing does not change the grant editor revision");

        await WithUnavailableAudit(async () =>
        {
            using var unavailable = await Send(HttpMethod.Get, viewerPath, an);
            Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable &&
                !(await unavailable.Content.ReadAsStringAsync()).Contains("ciphertext", StringComparison.OrdinalIgnoreCase),
                "Authorized viewer receives 503 without the envelope when the audit write fails");
        });

        string endingSession = Token(1);
        int beforeLogout = ReadReleaseAudit().Length;
        Interlocked.Exchange(ref pauseNextImageRead, 1);
        var pendingLogoutImage = Send(HttpMethod.Get, viewerPath, endingSession);
        try
        {
            await imageReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var logout = await Send(HttpMethod.Post, "api/auth/logout", endingSession);
            Check(logout.StatusCode == HttpStatusCode.OK, "Synthetic session ends during an in-flight DICOM read");
        }
        finally { releaseImageRead.TrySetResult(); }
        using var afterLogout = await pendingLogoutImage;
        Check(afterLogout.StatusCode == HttpStatusCode.Unauthorized &&
            !(await afterLogout.Content.ReadAsStringAsync()).Contains("ciphertext", StringComparison.OrdinalIgnoreCase) &&
            ReadReleaseAudit().Length == beforeLogout,
            "In-flight session revocation returns 401 and writes no patient-scoped audit");
        imageReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        releaseImageRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await CheckRejected(encryptedDicom, await File.ReadAllBytesAsync(observationKey), "Observation-only key cannot decrypt DICOM for the same patient");
        await ImagingFhirChecks.Run(tool, directory, Address(orthanc), publicKey, scope, fixture, users, credentials, clock);
        clock.Now = clock.Now.AddMinutes(2);
        using var expired = await Send(HttpMethod.Get, dicomPath, an);
        Check(expired.StatusCode == HttpStatusCode.NotFound, "Expired clinical grant stops new downloads");

        const string handoffPath = "api/handoff/rooms/R1";
        using var note = await Send(HttpMethod.Post, handoffPath, Token(3), new { PatientId = "P1", Text = "Theo dõi lại trong ca sau" });
        Check(note.StatusCode == HttpStatusCode.Created, "Nurse can post a handoff for the assigned room");
        Guid noteId = (await note.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var beforeRead = await Send(HttpMethod.Get, handoffPath, Token(4));
        var before = (await beforeRead.Content.ReadFromJsonAsync<JsonElement>())[0];
        Check(before.GetProperty("patientId").GetString() == "P1" && before.GetProperty("readAt").ValueKind == JsonValueKind.Null,
            "A second nurse sees the room note as unread");
        using var acknowledgement = await Send(HttpMethod.Put, $"{handoffPath}/{noteId:N}/read", Token(4));
        Check(acknowledgement.StatusCode == HttpStatusCode.OK, "Nurse can acknowledge a handoff personally");
        using var afterRead = await Send(HttpMethod.Get, handoffPath, Token(4));
        Check((await afterRead.Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("readAt").ValueKind == JsonValueKind.String,
            "Personal acknowledgement persists");
        using var wrongRoom = await Send(HttpMethod.Get, handoffPath, Token(5));
        Check(wrongRoom.StatusCode == HttpStatusCode.NotFound, "A nurse assigned to another room cannot read the handoff");
        using var thirdReader = await Send(HttpMethod.Get, handoffPath, Token(6));
        Check((await thirdReader.Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("readAt").ValueKind == JsonValueKind.Null,
            "Reading a note does not mark it read for another nurse");
        using var unassignment = await Send(HttpMethod.Delete, "api/admin/users/BV-N002/room", Token(99));
        Check(unassignment.StatusCode == HttpStatusCode.OK, "Administrator can clear a nurse's room assignment");
        using var removedNurse = await Send(HttpMethod.Get, handoffPath, Token(4));
        Check(removedNurse.StatusCode == HttpStatusCode.NotFound, "Unassigned nurse can no longer read that room's notes");

        string admin = Token(99);
        string grantPath = "api/admin/clinical/patients/P1/grants/";
        var doctorGrant = new ClinicalGrant(clock.Now.AddHours(1), Write: true, Read: true, ReadImaging: true, Update: true, ReadHistory: true);
        using var savedGrant = await Send(HttpMethod.Put, grantPath + "BV-D001", admin, new ClinicalGrantUpdate(doctorGrant, 0));
        Check(savedGrant.StatusCode == HttpStatusCode.OK, "Administrator can persist a doctor's per-patient grant");
        using var anotherGrant = await Send(HttpMethod.Put, grantPath + "BV-D002", admin,
            new ClinicalGrantUpdate(doctorGrant with { Read = false, ReadHistory = false }, 0));
        Check(anotherGrant.StatusCode == HttpStatusCode.OK, "Administrator can grant update without read for the negative test");
        var correction = new { ExpectedVersion = 1, Observation = new { PatientId = "P1", ObservationData = "Corrected clinical observation" } };
        using var blind = await Send(HttpMethod.Post, recordPath + "/versions", other, correction);
        Check(blind.StatusCode == HttpStatusCode.NotFound, "Update without Read cannot amend an existing record");
        using var amended = await Send(HttpMethod.Post, recordPath + "/versions", an, correction);
        Check(amended.StatusCode == HttpStatusCode.OK && (await amended.Content.ReadFromJsonAsync<ClinicalVersion>())?.Number == 2,
            "Read and Update create a second observation version");
        using var stale = await Send(HttpMethod.Post, recordPath + "/versions", an, correction);
        Check(stale.StatusCode == HttpStatusCode.Conflict, "Stale edits cannot replace the current version");
        using var headReply = await Send(HttpMethod.Get, recordPath + "/head", an);
        var head = (await headReply.Content.ReadFromJsonAsync<ClinicalRecordHead>())!;
        Check(head.Version == 2 && Encoding.UTF8.GetString(await crypto.OpenAsync(head.Envelope, correctKey, CancellationToken.None)).Contains("Corrected clinical observation"),
            "Ordinary reads return the amended content with a fresh envelope");
        using var originalReply = await Send(HttpMethod.Get, recordPath + "/versions/1", an);
        var original = (await originalReply.Content.ReadFromJsonAsync<ClinicalEnvelope>())!;
        Check(Encoding.UTF8.GetString(await crypto.OpenAsync(original, correctKey, CancellationToken.None)).Contains(marker),
            "ReadHistory opens the unchanged original observation");
        using var directBlob = await Send(HttpMethod.Get, $"api/clinical/records/{head.Envelope.Id:N}", an);
        Check(directBlob.StatusCode == HttpStatusCode.NotFound, "Physical version IDs cannot bypass clinical record routes");

        using var readerGrant = await Send(HttpMethod.Put, grantPath + "BV-D002", admin,
            new ClinicalGrantUpdate(doctorGrant with { Update = false, ReadHistory = false }, 1));
        Check(readerGrant.StatusCode == HttpStatusCode.OK, "Administrator can grant current-read access without history access");
        using var deniedHistory = await Send(HttpMethod.Get, recordPath + "/versions/1", other);
        Check(deniedHistory.StatusCode == HttpStatusCode.NotFound, "Read without ReadHistory cannot open the original");
        // Cấp quyền và liên kết ảnh thứ hai trước khi thu hồi riêng bệnh nhân thứ nhất.
        const string secondStudiesPath = "api/imaging/patients/P2/studies";
        using var secondGrant = await Send(HttpMethod.Put, "api/admin/clinical/patients/P2/grants/BV-D001", admin,
            new ClinicalGrantUpdate(doctorGrant with { LinkImaging = true }, 0));
        Check(secondGrant.StatusCode == HttpStatusCode.OK, "Second patient's image grant is active independently");
        using var secondLink = await Send(HttpMethod.Post, "api/clinical/imaging-studies", an,
            new ClinicalImagingRequest("P2", secondStudy));
        Check(secondLink.StatusCode == HttpStatusCode.Created, "Second patient's DICOM is linked to a distinct study");
        var secondRecord = (await secondLink.Content.ReadFromJsonAsync<ClinicalSaved>())!.Id;
        string secondViewerPath = $"{secondStudiesPath}/{secondRecord:N}/images/{secondSop}";
        using var beforeRevoke = await Send(HttpMethod.Get, "api/imaging/patients", an);
        var beforePatients = (await beforeRevoke.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("patients");
        using var firstAvailable = await Send(HttpMethod.Get, viewerPath, an);
        using var secondAvailable = await Send(HttpMethod.Get, secondViewerPath, an);
        Check(beforeRevoke.StatusCode == HttpStatusCode.OK && beforePatients.GetArrayLength() == 2 &&
            firstAvailable.StatusCode == HttpStatusCode.OK && secondAvailable.StatusCode == HttpStatusCode.OK,
            "Both patients' images are available in the same session before revocation");

        Interlocked.Exchange(ref pauseNextImageRead, 1);
        var pendingImage = Send(HttpMethod.Get, viewerPath, an);
        HttpResponseMessage revokeResponse;
        try
        {
            await imageReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            revokeResponse = await Send(HttpMethod.Post, grantPath + "BV-D001/revoke", admin,
                new ClinicalRevocation("ReadImaging", false));
        }
        finally { releaseImageRead.TrySetResult(); }
        using var simpleRevoke = revokeResponse;
        using var racedImage = await pendingImage;
        Check(racedImage.StatusCode == HttpStatusCode.NotFound &&
            (await racedImage.Content.ReadAsByteArrayAsync()).Length == 0,
            "Revocation during Orthanc read withholds the in-flight encrypted DICOM");
        Check(ReadReleaseAudit().Count(entry => MatchesReleaseEvent(entry, "Denied")) >= 2,
            "Verified DICOM denial and in-flight revocation leave an attributable audit event");
        var simple = (await simpleRevoke.Content.ReadFromJsonAsync<ClinicalGrantView>())!;
        Check(!simple.Grant.ReadImaging && simple.Imaging.Version == 0 && !simple.Imaging.Pending,
            "Revoke-only does not queue a key rotation");
        using var deniedViewer = await Send(HttpMethod.Get, viewerPath, an);
        using var deniedViewerStudies = await Send(HttpMethod.Get, "api/imaging/patients/DEMO-P1/studies", an);
        Check(deniedViewer.StatusCode == HttpStatusCode.NotFound && deniedViewerStudies.StatusCode == HttpStatusCode.NotFound,
            "Revoke-only stops imaging viewer access even while the doctor can still use the session");
        await WithUnavailableAudit(async () =>
        {
            using var refused = await Send(HttpMethod.Get, viewerPath, an);
            Check(refused.StatusCode == HttpStatusCode.NotFound &&
                (await refused.Content.ReadAsByteArrayAsync()).Length == 0,
                "Verified denial remains an empty 404 when its audit write fails");
        });
        using var afterDenialAudit = await Send(HttpMethod.Get, doctorGrantPath, auditAdmin);
        Check((await afterDenialAudit.Content.ReadFromJsonAsync<ClinicalGrantView>())?.Revision == simple.Revision,
            "DICOM denial auditing does not change the grant editor revision");
        using var afterRevoke = await Send(HttpMethod.Get, "api/imaging/patients", an);
        var remainingPatients = (await afterRevoke.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("patients");
        Check(afterRevoke.StatusCode == HttpStatusCode.OK && remainingPatients.GetArrayLength() == 1 &&
            remainingPatients[0].GetProperty("patientId").GetString() == "P2",
            "Same session lists only the still-assigned patient after revocation");
        using var remainingStudies = await Send(HttpMethod.Get, secondStudiesPath, an);
        using var remainingImage = await Send(HttpMethod.Get, secondViewerPath, an);
        var remainingEnvelope = await remainingImage.Content.ReadFromJsonAsync<ClinicalEnvelope>();
        Check(remainingStudies.StatusCode == HttpStatusCode.OK && remainingImage.StatusCode == HttpStatusCode.OK &&
            remainingEnvelope is not null && remainingEnvelope.Scope == otherScope &&
            (await crypto.OpenAsync(remainingEnvelope, correctKey, CancellationToken.None)).SequenceEqual(secondFixture.Bytes),
            "Remaining patient's study and encrypted DICOM stay readable in the same session");

        using var staleGrant = await Send(HttpMethod.Put, grantPath + "BV-D001", admin, new ClinicalGrantUpdate(doctorGrant, 1));
        Check(staleGrant.StatusCode == HttpStatusCode.Conflict, "Stale grant editor cannot restore a revoked permission");
        using var stillCanRead = await Send(HttpMethod.Get, recordPath, an);
        Check(stillCanRead.StatusCode == HttpStatusCode.OK, "Removing image access leaves observation access intact");

        string offlineKey = recoveryKey + ".unavailable";
        File.Move(recoveryKey, offlineKey);
        using var rotate = await Send(HttpMethod.Post, grantPath + "BV-D001/revoke", admin, new ClinicalRevocation("Read", true));
        var queued = (await rotate.Content.ReadFromJsonAsync<ClinicalGrantView>())!;
        Check(!queued.Grant.Read && queued.Observation.Version == 1 && queued.Observation.Pending,
            "Revoke with rotation advances only the affected policy and queues a job");
        using var revokedRead = await Send(HttpMethod.Get, recordPath, an);
        Check(revokedRead.StatusCode == HttpStatusCode.NotFound, "Revoked doctor is denied immediately during rotation");
        using var separate = await Send(HttpMethod.Post, route, an, new { PatientId = "P2", ObservationData = "Other patient observation" });
        var secondPatient = (await separate.Content.ReadFromJsonAsync<ClinicalSaved>())!;
        using var otherPatientRead = await Send(HttpMethod.Get, $"api/clinical/records/{secondPatient.Id:N}", an);
        Check((await otherPatientRead.Content.ReadFromJsonAsync<ClinicalEnvelope>()) is { PolicyVersion: 0 },
            "Revocation leaves the other patient's access policy and DEK flow unchanged");
        ClinicalPolicyStatus? waiting = null;
        for (int attempt = 0; attempt < 24 && waiting?.Error is null; attempt++)
        {
            using var checkStatus = await Send(HttpMethod.Get, grantPath + "BV-D001", admin);
            waiting = (await checkStatus.Content.ReadFromJsonAsync<ClinicalGrantView>())?.Observation;
            if (waiting?.Error is null) await Task.Delay(250);
        }
        Check(waiting is { Pending: true, Error: not null }, "Rotation remains queued when recovery credentials are unavailable");
        File.Move(offlineKey, recoveryKey);
        await RunTool(tool, "issue-doctor", masterKey, nextKey, $"observation:{scope:N}:1");
        ClinicalEnvelope? rotated = null;
        for (int attempt = 0; attempt < 40 && rotated is null; attempt++)
        {
            using var latest = await Send(HttpMethod.Get, recordPath, other);
            if (latest.StatusCode == HttpStatusCode.OK)
                rotated = await latest.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            else await Task.Delay(250);
        }
        Check(rotated is { PolicyVersion: 1 }, "Background task republishes the current observation under the new policy");
        await CheckRejected(rotated!, correctKey, "Old CP-ABE key cannot open a rotated envelope");
        Check(Encoding.UTF8.GetString(await crypto.OpenAsync(rotated!, await File.ReadAllBytesAsync(nextKey), CancellationToken.None))
            .Contains("Corrected clinical observation"), "New CP-ABE key opens the rotated observation");

        using var rotateImages = await Send(HttpMethod.Post, grantPath + "BV-D001/revoke", admin, new ClinicalRevocation("ReadImaging", true));
        Check((await rotateImages.Content.ReadFromJsonAsync<ClinicalGrantView>())?.Imaging is { Version: 1, Pending: true },
            "An existing revoke-only decision can be followed by rotation of imaging");
        ClinicalEnvelope? rotatedDicom = null;
        for (int attempt = 0; attempt < 50 && rotatedDicom is null; attempt++)
        {
            using var latest = await Send(HttpMethod.Get, viewerPath, other);
            if (latest.StatusCode == HttpStatusCode.OK) rotatedDicom = await latest.Content.ReadFromJsonAsync<ClinicalEnvelope>();
            else await Task.Delay(250);
        }
        Check(rotatedDicom is { PolicyVersion: 1 } && !rotatedDicom.Ciphertext.SequenceEqual(encryptedDicom.Ciphertext),
            "Viewer waits for the protected DICOM and its study to be rotated");
        await CheckRejected(rotatedDicom!, correctKey, "Old imaging key cannot open the new DICOM envelope");
        string newImagingKey = Path.Combine(directory, "imaging-next.key");
        await RunTool(tool, "issue-doctor", masterKey, newImagingKey, $"imaging:{scope:N}:1");
        Check((await crypto.OpenAsync(rotatedDicom!, await File.ReadAllBytesAsync(newImagingKey), CancellationToken.None)).SequenceEqual(dicom),
            "The current imaging key opens the viewer's rotated DICOM");
        Check(requestedRotationScope == scope, "Image rotation sends only the affected patient's scope to Orthanc");

        var probe = new AssignmentRequest(new(scope, 2, users.Users[2].StaffId, "ReadImaging", clock.Now, clock.Now.AddMinutes(1)),
            0, Guid.NewGuid(), Guid.NewGuid(), "Synthetic pilot");
        using var disabled = await Send(HttpMethod.Post, $"api/clinical/patients/P1/imaging-assignments/{Guid.NewGuid()}/sponsor", an, probe);
        Check(disabled.StatusCode == HttpStatusCode.NotFound, "Legacy mode keeps Phase 2 transitions disabled");
        await app.StopAsync();
        await CheckAssignmentRuntime(settings, users, credentials, clock, scope, viewerPath);

        string Token(int id) => app.Services.GetRequiredService<SessionStore>().Create(users.Users[id].StaffId,
            AuthenticatorService.SessionVersion(users.Users[id], credentials.Records[id]))!.Value.Token;

        // Mỗi lần đọc dùng dữ liệu đã lưu cho đến khi được đọc lại từ đĩa.
        JsonElement[] ReadReleaseAudit()
        {
            if (!Directory.Exists(auditPath)) return [];
            return Directory.EnumerateFiles(auditPath, "*.json")
                .Select(file => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file))).ToArray();
        }

        /// <summary>Đối chiếu các khóa giả của lần tải hiện tại và quyết định cuối.</summary>
        /// <param name="entry">Sự kiện được đọc từ bản ghi trên đĩa.</param>
        /// <param name="outcome">Kết quả cần tìm trong bản ghi thử.</param>
        bool MatchesReleaseEvent(JsonElement entry, string outcome) =>
            entry.GetProperty("accountId").GetInt32() == 1 &&
            entry.GetProperty("patientScope").GetGuid() == scope &&
            entry.GetProperty("studyRecordId").GetGuid() == imaging.Id &&
            entry.GetProperty("instanceUid").GetString() == sop &&
            entry.GetProperty("operation").GetString() == "DicomRelease" &&
            entry.GetProperty("outcome").GetString() == outcome &&
            entry.GetProperty("atUtc").GetDateTimeOffset().Offset == TimeSpan.Zero &&
            entry.EnumerateObject().Count() == 7;

        /// <summary>Thay thư mục audit bằng một tệp thường để mô phỏng lỗi lưu trữ.</summary>
        /// <param name="check">Kiểm tra HTTP chạy trong khi audit không ghi được.</param>
        async Task WithUnavailableAudit(Func<Task> check)
        {
            string savedAuditPath = auditPath + ".saved";
            Directory.Move(auditPath, savedAuditPath);
            try
            {
                await File.WriteAllTextAsync(auditPath, "synthetic audit storage failure");
                await check();
            }
            finally
            {
                File.Delete(auditPath);
                Directory.Move(savedAuditPath, auditPath);
            }
        }

        async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, object? payload = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            if (payload is not null) request.Content = payload as HttpContent ?? JsonContent.Create(payload);
            return await http.SendAsync(request);
        }

        static ByteArrayContent DicomContent(byte[] bytes)
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new("application/dicom");
            return content;
        }

        async Task CheckRejected(ClinicalEnvelope invalid, byte[] key, string label)
        {
            try { await crypto.OpenAsync(invalid, key, CancellationToken.None); }
            catch (CryptographicException) { Check(true, label); return; }
            Check(false, label);
        }
    }

    private static async Task Start(WebApplication app)
    {
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
    }

    private static Uri Address(WebApplication app) => new(app.Services.GetRequiredService<IServer>().Features
        .Get<IServerAddressesFeature>()!.Addresses.Single().TrimEnd('/') + "/");

    private static async Task RunTool(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        Check(process.ExitCode == 0, "CP-ABE " + arguments[0]);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS: {message}");
    }
}
