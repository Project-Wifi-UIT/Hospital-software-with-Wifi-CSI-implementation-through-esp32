using System.Globalization;
using System.Text.Json;
using Hospital.Imaging;
using HospitalUsers.Models;

namespace HospitalApi;

/// <summary>Cung cấp đường dẫn ảnh cho bác sĩ và đường dẫn ánh xạ riêng cho công cụ nhập.</summary>
internal static class ImagingEndpoints
{
    private const int PageSize = 50;
    private const int MaxImageBytes = 8 * 1024 * 1024;
    private const string FirstImage = "1";

    /// <summary>Gắn các đường dẫn vào nhóm có xác thực và nhóm quản trị riêng.</summary>
    /// <param name="authenticated">Nhóm API yêu cầu phiên đăng nhập.</param>
    /// <param name="admin">Nhóm API yêu cầu mạng riêng và quyền quản trị.</param>
    internal static void Map(RouteGroupBuilder authenticated, RouteGroupBuilder admin)
    {
        var imaging = authenticated.MapGroup("/imaging");
        imaging.MapGet("/patients", ListPatients);
        imaging.MapGet("/patients/{patientId}/studies", ListStudies);
        imaging.MapGet("/patients/{patientId}/studies/{studyId}/images/{imageId}", ReadImage);
        admin.MapGet("/imaging/patient-mappings/{patientId}", ReadMapping);
    }

    /// <summary>Liệt kê bệnh nhân có phân công đang hiệu lực.</summary>
    /// <param name="ctx">Ngữ cảnh HTTP, phiên và tín hiệu hủy yêu cầu.</param>
    /// <param name="access">Kho SQL ánh xạ, phân công và nhật ký.</param>
    /// <param name="clock">Nguồn thời gian để kiểm tra hạn quyền.</param>
    private static async Task<IResult> ListPatients(HttpContext ctx, IImagingAccess access, TimeProvider clock)
    {
        var actor = ApiHost.Current(ctx);
        if (!IsDoctor(actor))
            return await Deny(ctx, access, new("patient-list"), "doctor-required");

        var patients = await access.ReadPatients(actor, clock.GetUtcNow(), PageSize + 1, ctx.RequestAborted);
        if (patients is null) return await Deny(ctx, access, new("patient-list"), "doctor-required");
        return Results.Ok(new
        {
            Patients = patients.Take(PageSize).Select(p => new { p.PatientId, p.DisplayName }).ToArray(),
            Truncated = patients.Count > PageSize
        });
    }

    /// <summary>Chỉ trả siêu dữ liệu nghiên cứu thuộc đúng Patient trong ánh xạ.</summary>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    /// <param name="ctx">Ngữ cảnh HTTP, phiên và tín hiệu hủy yêu cầu.</param>
    /// <param name="access">Kho SQL ánh xạ, phân công và nhật ký.</param>
    /// <param name="clock">Nguồn thời gian để kiểm tra hạn quyền.</param>
    private static Task<IResult> ListStudies(string patientId, HttpContext ctx, IImagingAccess access,
        TimeProvider clock) => ReadArchive(ctx, access, clock, new("study-list", ValidId(patientId)), async (archive, patient, ct) =>
    {
        var studies = await archive.ListStudies(patient.FhirPatientId, PageSize + 1, ct);
        if (studies.Any(s => !MatchesPatient(s, patient)))
            throw new InvalidDataException("Invalid imaging study search result.");

        return Results.Ok(new
        {
            Studies = studies.Take(PageSize).Select(s => new
            {
                StudyId = s.Id,
                Date = s.Started,
                s.Modalities,
                ImageId = ValidInstance(s.Instance) ? FirstImage : null
            }).ToArray(),
            Truncated = studies.Count > PageSize
        });
    });

    /// <summary>Đối chiếu nghiên cứu, phân công và UID trước khi lấy PNG.</summary>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    /// <param name="studyId">Mã logic của ImagingStudy.</param>
    /// <param name="imageId">Mã ảnh công khai trong phản hồi danh sách.</param>
    /// <param name="ctx">Ngữ cảnh HTTP, phiên và tín hiệu hủy yêu cầu.</param>
    /// <param name="access">Kho SQL ánh xạ, phân công và nhật ký.</param>
    /// <param name="clock">Nguồn thời gian để kiểm tra hạn quyền.</param>
    private static Task<IResult> ReadImage(string patientId, string studyId, string imageId,
        HttpContext ctx, IImagingAccess access, TimeProvider clock) =>
        ReadArchive(ctx, access, clock, new("image-read", ValidId(patientId), ValidId(studyId), ValidId(imageId)),
            async (archive, patient, ct) =>
            {
                var study = await archive.FindStudy(studyId, ct);
                if (study is null || study.Id != studyId || !MatchesPatient(study, patient) ||
                    study.Instance is not { } instance || !ValidInstance(instance))
                    return null;

                var current = await access.FindAssignedPatient(ApiHost.Current(ctx), patient.PatientId, clock.GetUtcNow(), ct);
                if (current?.FhirPatientId != patient.FhirPatientId) return null;

                byte[]? bytes = await archive.RenderFirstFrame(instance, MaxImageBytes, ct);
                if (bytes is null) return null;
                if (bytes.Length > MaxImageBytes || !bytes.AsSpan().StartsWith(PngSignature))
                    throw new InvalidDataException("Invalid imaging frame response.");

                return Results.Bytes(bytes, "image/png");
            });

    /// <summary>Chỉ phát phản hồi sau khi kiểm tra lại quyền và ghi nhật ký thành công.</summary>
    /// <param name="ctx">Ngữ cảnh HTTP, phiên và tín hiệu hủy yêu cầu.</param>
    /// <param name="access">Kho SQL ánh xạ, phân công và nhật ký.</param>
    /// <param name="clock">Nguồn thời gian để kiểm tra hạn quyền.</param>
    /// <param name="audit">Thao tác và các định danh dùng để ghi nhật ký.</param>
    /// <param name="load">Hàm lấy dữ liệu từ kho sau lượt kiểm tra phân công ban đầu.</param>
    private static async Task<IResult> ReadArchive(HttpContext ctx, IImagingAccess access, TimeProvider clock,
        ImagingAudit audit, Func<IImagingArchive, ImagingPatient, CancellationToken, Task<IResult?>> load)
    {
        var actor = ApiHost.Current(ctx);
        if (!IsDoctor(actor)) return await Deny(ctx, access, audit, "doctor-required");
        if (audit.PatientId is null ||
            audit.Operation == "image-read" && (audit.StudyId is null || audit.ImageId != FirstImage))
            return await Deny(ctx, access, audit, "invalid-reference");

        var ct = ctx.RequestAborted;
        var patient = await access.FindAssignedPatient(actor, audit.PatientId, clock.GetUtcNow(), ct);
        if (patient is null) return await Deny(ctx, access, audit, "no-active-assignment");

        IResult? response;
        string outcome = "allowed", reason = "verified-read";
        try
        {
            var archive = ctx.RequestServices.GetService<IImagingArchive>();
            if (archive is null) throw new IOException("Imaging archive is not configured.");
            response = await load(archive, patient, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or IOException or InvalidDataException or JsonException or TimeoutException or
                OperationCanceledException)
        {
            outcome = "unavailable";
            reason = "archive-unavailable";
            response = Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (response is null) return await Deny(ctx, access, audit, "resource-unavailable");
        return await access.CompleteRead(actor, patient, clock.GetUtcNow(), audit, outcome, reason, ct)
            ? response : await Deny(ctx, access, audit, "assignment-or-mapping-changed");
    }

    /// <summary>Chỉ cấp ánh xạ cho quản trị viên trong danh sách vận hành.</summary>
    /// <param name="patientId">Mã bệnh nhân tổng hợp do bệnh viện cấp.</param>
    /// <param name="ctx">Ngữ cảnh HTTP, phiên và tín hiệu hủy yêu cầu.</param>
    /// <param name="access">Kho SQL ánh xạ, phân công và nhật ký.</param>
    /// <param name="configuration">Cấu hình danh sách mã người vận hành.</param>
    private static async Task<IResult> ReadMapping(string patientId, HttpContext ctx, IImagingAccess access,
        IConfiguration configuration)
    {
        var actor = ApiHost.Current(ctx);
        var audit = new ImagingAudit("mapping-read", ValidId(patientId));
        string actorId = actor.UserId.ToString(CultureInfo.InvariantCulture);
        if (!configuration.GetSection("Imaging:OperatorUserIds").GetChildren().Any(x => x.Value == actorId))
        {
            await AuditDenial(ctx, access, audit, "operator-not-allowlisted");
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        if (audit.PatientId is null) return await Deny(ctx, access, audit, "invalid-reference");

        var patient = await access.ReadMapping(actor, audit.PatientId, ctx.RequestAborted);
        return patient is null
            ? await Deny(ctx, access, audit, "mapping-unavailable")
            : Results.Ok(new { patient.PatientId, patient.FhirPatientId });
    }

    /// <summary>Ghi nhận quyết định rồi trả cùng 404 cho các trường hợp bị che.</summary>
    /// <param name="ctx">Ngữ cảnh HTTP, phiên và tín hiệu hủy yêu cầu.</param>
    /// <param name="access">Kho SQL ánh xạ, phân công và nhật ký.</param>
    /// <param name="audit">Thao tác và các định danh dùng để ghi nhật ký.</param>
    /// <param name="reason">Mã lý do nội bộ để ghi nhật ký.</param>
    private static async Task<IResult> Deny(HttpContext ctx, IImagingAccess access, ImagingAudit audit, string reason)
    {
        await AuditDenial(ctx, access, audit, reason);
        return UnavailableResource();
    }

    /// <summary>Ghi lý do từ chối và chỉ ghi loại ngoại lệ nếu SQL gặp lỗi.</summary>
    /// <param name="ctx">Ngữ cảnh HTTP, phiên và tín hiệu hủy yêu cầu.</param>
    /// <param name="access">Kho SQL ánh xạ, phân công và nhật ký.</param>
    /// <param name="audit">Thao tác và các định danh dùng để ghi nhật ký.</param>
    /// <param name="reason">Mã lý do nội bộ để ghi nhật ký.</param>
    private static async Task AuditDenial(HttpContext ctx, IImagingAccess access, ImagingAudit audit, string reason)
    {
        try
        {
            await access.AuditDenied(ApiHost.Current(ctx).UserId, audit, reason, ctx.RequestAborted);
        }
        catch (Exception ex) when (!ctx.RequestAborted.IsCancellationRequested)
        {
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("HospitalApi.Imaging")
                .LogError("Imaging denial audit failed: {ExceptionType}", ex.GetType().Name);
        }
    }

    /// <summary>Xác nhận vai trò Doctor đã duyệt và không phải quản trị viên.</summary>
    /// <param name="actor">Tài khoản trong phiên.</param>
    private static bool IsDoctor(User actor) =>
        actor is { IsAdmin: false, ApprovalStatus: "APPROVED", ApprovedRole: "Doctor" };
    /// <summary>Kiểm tra nghiên cứu liên kết với đúng FHIR Patient.</summary>
    /// <param name="study">Nghiên cứu trả về từ kho.</param>
    /// <param name="patient">Ánh xạ bệnh nhân đã được cấp quyền.</param>
    private static bool MatchesPatient(ImagingStudy study, ImagingPatient patient) =>
        ValidId(study.Id) is not null && study.Subject == "Patient/" + patient.FhirPatientId;
    /// <summary>Kiểm tra đủ bộ UID hợp lệ trước khi dùng trong đường dẫn.</summary>
    /// <param name="instance">Ảnh có thể được liên kết từ nghiên cứu.</param>
    private static bool ValidInstance(DicomInstance? instance) =>
        instance is not null && ImagingTransport.IsUid(instance.StudyUid) &&
        ImagingTransport.IsUid(instance.SeriesUid) && ImagingTransport.IsUid(instance.SopInstanceUid);

    /// <summary>Kiểm tra mã tài nguyên trước khi dùng cho tra cứu.</summary>
    /// <param name="value">Mã nhận từ tuyến HTTP hoặc dịch vụ FHIR.</param>
    private static string? ValidId(string value) => ImagingTransport.IsId(value) ? value : null;

    private static IResult UnavailableResource() => Results.NotFound();
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];
}
