// Nhan lenh quan tri, yeu cau gui/doc ban ghi CSI theo phong va chuyen doi CSI sang chuan FHIR R4 Observation.
// Kiem tra nguoi gui, quyen theo phong, khoa thiet bi va kich thuoc truoc khi xu ly hoac luu du lieu.
using System.Text;
using System.Text.RegularExpressions;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Models;
using HospitalUsers.Services.FhirObservation;

namespace HospitalApi;

// Kiem tra du lieu truoc khi luu; ten phong phan biet chu hoa va chu thuong.
public static class CsiRules
{
    public static bool IsName(string? value) => value is not null && Regex.IsMatch(value, @"\A[A-Za-z0-9_-]{1,50}\z");
    public static bool Valid(CsiUpload x, DateTimeOffset now) => x.SchemaVersion == 1
        && IsName(x.DeviceId) && IsName(x.SessionId) && IsName(x.RoomNumber) && x.Sequence >= 0
        && x.CapturedAt >= DateTimeOffset.UnixEpoch && x.CapturedAt <= now.AddMinutes(5)
        && !string.IsNullOrWhiteSpace(x.Data) && Encoding.UTF8.GetByteCount(x.Data) <= 8192;
}

// Noi cac thao tac moi vao API. Quyen quan tri van duoc kiem tra o nhom /api/admin.
public static class OperationsEndpoints
{
    /// <summary>Đăng ký tuyến nghiệp vụ và chọn kiểm tra quản trị theo chế độ bật trên máy chủ.</summary>
    /// <param name="app">Máy chủ chứa các tuyến dành cho thiết bị.</param>
    /// <param name="authenticated">Nhóm yêu cầu phiên người dùng hiện hành.</param>
    /// <param name="admin">Nhóm yêu cầu mạng quản trị riêng.</param>
    /// <param name="scopedEnabled">Dùng bổ nhiệm theo đơn vị cho quản trị tài khoản.</param>
    public static void Map(WebApplication app, RouteGroupBuilder authenticated, RouteGroupBuilder admin, bool scopedEnabled)
    {
        // Cac lenh quan tri tai khoan: thu hoi phien, khoa tam hoac mo khoa tai khoan nhan vien.
        foreach (string action in new[] { "revoke-sessions", "suspend", "unsuspend" })
        {
            string selected = action;
            admin.MapPut("/users/{staffId}/" + selected, async (string staffId, HttpContext ctx, IOperationsRepository repo) =>
            {
                if (!HospitalUsers.Services.Validation.IsStaffId(staffId)) return Results.BadRequest(new ApiResult(false, "Mã nhân viên không hợp lệ."));
                if (scopedEnabled) return await ScopedAuthorityEndpoints.AccountAsync(staffId, selected, ctx, repo);
                bool changed = await repo.ChangeAccount(Current(ctx).StaffId, staffId, selected, null);
                return Results.Json(new ApiResult(changed, changed ? "Đã cập nhật tài khoản." : "Không thể thực hiện thay đổi này."), statusCode: changed ? 200 : 409);
            });
        }
        // Phan phong quan ly cho dieu duong da duoc duyet; dong thoi tang TokenVersion de bat dang nhap lai.
        admin.MapPut("/users/{staffId}/room", async (string staffId, RoomAssignment input, HttpContext ctx, IOperationsRepository repo) =>
        {
            if (scopedEnabled) return Results.StatusCode(403);
            if (!HospitalUsers.Services.Validation.IsStaffId(staffId) || !CsiRules.IsName(input.RoomNumber)) return Results.BadRequest(new ApiResult(false, "Mã nhân viên hoặc phòng không hợp lệ."));
            bool changed = await repo.ChangeAccount(Current(ctx).StaffId, staffId, "assign-room", input.RoomNumber);
            return Results.Json(new ApiResult(changed, changed ? "Đã phân phòng." : "Chỉ phân phòng cho điều dưỡng đã được duyệt."), statusCode: changed ? 200 : 409);
        });
        admin.MapDelete("/users/{staffId}/room", async (string staffId, HttpContext ctx, IOperationsRepository repo) =>
        {
            if (scopedEnabled) return Results.StatusCode(403);
            if (!HospitalUsers.Services.Validation.IsStaffId(staffId)) return Results.BadRequest(new ApiResult(false, "Mã nhân viên không hợp lệ."));
            return await repo.ChangeAccount(Current(ctx).StaffId, staffId, "unassign-room", null)
                ? Results.Ok(new ApiResult(true, "Đã bỏ phân công phòng."))
                : Results.Conflict(new ApiResult(false, "Điều dưỡng hiện không có phân công phòng phù hợp."));
        });
        if (scopedEnabled) CsiConsole.Map(app, authenticated, admin);
        // Nhan ban ghi CSI tho tu thiet bi da cau hinh khoa rieng, khong dung JWT nguoi dung.
        app.MapPost("/api/csi/records", async (HttpContext ctx, DeviceApiKeyValidator keys, IOperationsRepository repo,
            ScopedAuthority scoped, IWorkflowStore workflow, TimeProvider clock) =>
        {
            string device = ctx.Request.Headers["X-Device-Id"].ToString();
            string apiKey = ctx.Request.Headers[DeviceApiKeyValidator.HeaderName].ToString();
            if (scopedEnabled)
            {
                return await scoped.SerializeAsync(async () =>
                {
                    var (authStatus, _) = await DeviceLifecycleEndpoints.AuthorizeUploadAsync(
                        workflow, clock, device, apiKey, null, null, false, ctx.RequestAborted);
                    if (authStatus != 200) return Results.Unauthorized();
                    if (!ctx.Request.HasJsonContentType()) return Results.StatusCode(415);
                    CsiUpload? scopedInput;
                    try { scopedInput = await ctx.Request.ReadFromJsonAsync<CsiUpload>(); }
                    catch (System.Text.Json.JsonException) { return Results.BadRequest(new ApiResult(false, "Dữ liệu JSON không hợp lệ.")); }
                    if (scopedInput is null || !CsiRules.Valid(scopedInput, clock.GetUtcNow()))
                        return Results.BadRequest(new ApiResult(false, "Bản ghi CSI không hợp lệ (v1, tối đa 8192 byte)."));
                    var (roomStatus, _) = await DeviceLifecycleEndpoints.AuthorizeUploadAsync(
                        workflow, clock, device, apiKey, scopedInput.DeviceId, scopedInput.RoomNumber, true, ctx.RequestAborted);
                    if (roomStatus == 401) return Results.Unauthorized();
                    if (roomStatus != 200) return Results.StatusCode(403);
                    var scopedResult = await repo.Ingest(scopedInput);
                    return Results.Json(new ApiResult(scopedResult != IngestResult.Conflict, scopedResult switch
                    {
                        IngestResult.Created => "Đã lưu bản ghi CSI.", IngestResult.Duplicate => "Bản ghi đã được lưu trước đó.", _ => "Mã bản ghi đã có nội dung khác."
                    }), statusCode: scopedResult == IngestResult.Created ? 201 : scopedResult == IngestResult.Duplicate ? 200 : 409);
                }, ctx.RequestAborted);
            }
            // Kiem tra khoa truoc khi doc noi dung gui len. Khoa nguoi dung khong thay khoa thiet bi.
            if (!keys.Verify(device, apiKey)) return Results.Unauthorized();
            if (!ctx.Request.HasJsonContentType()) return Results.StatusCode(415);
            CsiUpload? input;
            try { input = await ctx.Request.ReadFromJsonAsync<CsiUpload>(); }
            catch (System.Text.Json.JsonException) { return Results.BadRequest(new ApiResult(false, "Dữ liệu JSON không hợp lệ.")); }
            if (input is null || !CsiRules.Valid(input, clock.GetUtcNow())) return Results.BadRequest(new ApiResult(false, "Bản ghi CSI không hợp lệ (v1, tối đa 8192 byte)."));
            if (input.DeviceId != device || !keys.Allows(device, input.RoomNumber!)) return Results.StatusCode(403);
            var result = await repo.Ingest(input);
            return Results.Json(new ApiResult(result != IngestResult.Conflict, result switch
            {
                IngestResult.Created => "Đã lưu bản ghi CSI.", IngestResult.Duplicate => "Bản ghi đã được lưu trước đó.", _ => "Mã bản ghi đã có nội dung khác."
            }), statusCode: result == IngestResult.Created ? 201 : result == IngestResult.Duplicate ? 200 : 409);
        });
        // Doc ban ghi CSI theo phong: Bac si xem duoc cac phong, Dieu duong chi xem phong duoc phan.
        authenticated.MapGet("/csi/rooms/{room}", async (string room, int? limit, HttpContext ctx, IOperationsRepository repo,
            ScopedAuthority scoped, IWorkflowStore workflow, IConfiguration configuration, TimeProvider clock) =>
        {
            if (!CsiRules.IsName(room) || limit is < 1 or > 100) return Results.BadRequest(new CsiResponse(false, "Phòng hoặc số bản ghi không hợp lệ."));
            var user = Current(ctx);
            if (ctx.Request.Query.ContainsKey("summary"))
                return ctx.Request.Query["summary"].ToString() != "true" ? Results.BadRequest()
                    : !scopedEnabled ? Results.StatusCode(403)
                    : await CsiConsole.Summary(ctx, room, limit ?? 20, scoped, workflow, configuration, clock);
            if (scopedEnabled)
            {
                if (user.IsAdmin || user.ApprovalStatus != "APPROVED" || repo is not IScopedAccountRepository scopedRepo)
                    return Results.StatusCode(403);
                var now = clock.GetUtcNow();
                var windows = await NursingShiftEndpoints.ActiveRoomCsiWindowsAsync(
                    scoped, workflow, configuration, user, room, now, ctx.RequestAborted);
                if (windows.Count > 0)
                {
                    var fromUtc = windows.Min(w => w.StartsAt);
                    var toUtc = windows.Max(w => w.EndsAt);
                    var raw = await scopedRepo.ReadScopedRoom(user.StaffId, room, fromUtc, toUtc, limit ?? 20, windows[0].AppointmentId);
                    if (raw is null) return Results.StatusCode(403);
                    var filtered = raw.Where(r => windows.Any(w => w.StartsAt <= r.CapturedAt && r.CapturedAt < w.EndsAt)).ToArray();
                    return Results.Ok(new CsiResponse(true, "", filtered));
                }

                var emergency = await EmergencyAccessEndpoints.ActiveRoomEmergencyAsync(
                    scoped, workflow, configuration, clock, user, room, ctx.RequestAborted);
                if (emergency is null) return Results.StatusCode(403);
                if (!await EmergencyAccessEndpoints.TryRecordEmergencyReadAsync(
                    workflow, clock, emergency, user, "emergency-csi-read", room, ctx.RequestAborted))
                    return Results.Json(new ApiResult(false, EmergencyAccessEndpoints.DowntimeMessage), statusCode: 503);
                var emergencyRecords = await scopedRepo.ReadScopedRoom(
                    user.StaffId, room, DateTimeOffset.UnixEpoch, emergency.EndsAt, limit ?? 20, emergency.AppointmentId);
                return emergencyRecords is null ? Results.StatusCode(403) : Results.Ok(new CsiResponse(true, "", emergencyRecords));
            }
            if (user.ApprovalStatus != "APPROVED" || user.ApprovedRole is not ("Doctor" or "Nurse")
                || user.ApprovedRole == "Nurse" && user.ManagedRoom != room) return Results.StatusCode(403);
            var records = await repo.ReadRoom(user.StaffId, room, limit ?? 20);
            return records is null ? Results.StatusCode(403) : Results.Ok(new CsiResponse(true, "", records));
        });
        // POST /api/FhirObservation/receive-csi: Chuyen doi du lieu CSI sang FHIR R4 Observation; khong luu xuong SQL Server.
        app.MapPost("/api/FhirObservation/receive-csi", async (HttpContext ctx, DeviceApiKeyValidator keys, IFhirObservationService fhirService,
            ScopedAuthority scoped, IWorkflowStore workflow, IConfiguration configuration, TimeProvider clock) =>
        {
            // Xac thuc khoa thiet bi X-Device-Api-Key (kem X-Device-Id neu co) truoc khi doc noi dung JSON.
            string device = ctx.Request.Headers["X-Device-Id"].ToString();
            string apiKey = ctx.Request.Headers[DeviceApiKeyValidator.HeaderName].ToString();
            if (scopedEnabled)
            {
                return await scoped.SerializeAsync(async () =>
                {
                    if (!DeviceApiKeyValidator.TryDecodeKey(apiKey, out _))
                        return Results.Unauthorized();
                    bool allowLegacyKeyOnly = configuration.GetValue<bool>("ScopedAuthority:AllowLegacyKeyOnlyObservation");
                    if (string.IsNullOrWhiteSpace(device))
                    {
                        if (!allowLegacyKeyOnly)
                            return Results.Json(new ApiResult(false, "Thiết bị phải gửi kèm X-Device-Id đã được chuyển đổi hoặc bật chế độ tương thích key cũ."), statusCode: 403);
                        if (!await DeviceLifecycleEndpoints.VerifyAnyActiveKeyAsync(workflow, apiKey, ctx.RequestAborted))
                            return Results.Unauthorized();
                    }
                    else
                    {
                        var (authStatus, _) = await DeviceLifecycleEndpoints.AuthorizeUploadAsync(
                            workflow, clock, device, apiKey, null, null, false, ctx.RequestAborted);
                        if (authStatus != 200)
                            return Results.Unauthorized();
                    }

                    if (!ctx.Request.HasJsonContentType()) return Results.StatusCode(415);
                    CsiObservationInputDto? scopedInput;
                    try { scopedInput = await ctx.Request.ReadFromJsonAsync<CsiObservationInputDto>(); }
                    catch (System.Text.Json.JsonException) { return Results.BadRequest(new { message = "Thiếu dữ liệu CSI." }); }
                    if (scopedInput is null) return Results.BadRequest(new { message = "Thiếu dữ liệu CSI." });
                    FhirObservationResult scopedResult = fhirService.ConvertCsi(scopedInput);
                    return MapFhirResult(scopedResult, "Đã dịch thành công sang chuẩn y tế FHIR", "Dữ liệu CSI");
                }, ctx.RequestAborted);
            }
            if (!keys.VerifyDeviceOrKey(device, apiKey)) return Results.Unauthorized();
            if (!ctx.Request.HasJsonContentType()) return Results.StatusCode(415);

            CsiObservationInputDto? input;
            try { input = await ctx.Request.ReadFromJsonAsync<CsiObservationInputDto>(); }
            catch (System.Text.Json.JsonException) { return Results.BadRequest(new { message = "Thiếu dữ liệu CSI." }); }

            if (input is null) return Results.BadRequest(new { message = "Thiếu dữ liệu CSI." });

            FhirObservationResult result = fhirService.ConvertCsi(input);
            return MapFhirResult(result, "Đã dịch thành công sang chuẩn y tế FHIR", "Dữ liệu CSI");
        }).RequireRateLimiting("device-csi");

        // POST /api/fhir/observations: Tuyen rieng cho Bac si (Doctor) da duoc duyet gui thong tin / quan sat benh nhan.
        authenticated.MapPost("/fhir/observations", async (HttpContext ctx, IFhirObservationService fhirService, ScopedAuthority scoped,
            IWorkflowStore workflow, TimeProvider clock) =>
        {
            var user = Current(ctx);
            if (user.IsAdmin || user.ApprovalStatus != "APPROVED" || user.ApprovedRole != "Doctor")
                return Results.Json(new ApiResult(false, "Chỉ Bác sĩ (Doctor) đã được duyệt mới được phép gửi quan sát bệnh nhân."), statusCode: 403);
            if (!ctx.Request.HasJsonContentType()) return Results.StatusCode(415);

            DoctorObservationInputDto? input;
            try { input = await ctx.Request.ReadFromJsonAsync<DoctorObservationInputDto>(); }
            catch (System.Text.Json.JsonException) { return Results.BadRequest(new { message = "Dữ liệu quan sát bệnh nhân không hợp lệ." }); }

            if (input is null) return Results.BadRequest(new { message = "Thiếu dữ liệu quan sát bệnh nhân." });

            if (scoped.Enabled)
            {
                var access = ctx.RequestServices.GetService<ClinicalAccess>();
                var patient = access is not null && input.PatientId is { } pid ? access.FindById(pid) ?? access.FindByHospitalId(pid) : null;
                if (access is null || patient is null ||
                    !await access.AllowsAsync(user, patient, await access.StateAsync(patient.Scope, ctx.RequestAborted), "Write"))
                    return Results.Json(new ApiResult(false, "Bạn không có phân công ghi quan sát còn hiệu lực cho bệnh nhân này."), statusCode: 403);
                FhirObservationResult scopedResult = fhirService.ConvertDoctorObservation(input, user.StaffId, user.FullName);
                if (scopedResult.Outcome == FhirObservationOutcome.Success)
                {
                    await workflow.RecordAuthorityAuditAsync(new AuthorityAuditEvent(
                        "ClinicalObservation", "write-fhir-observation", user.UserId, user.StaffId, null,
                        patient.PatientId, patient.OrganizationScope ?? "", "Allowed",
                        """{"route":"/api/fhir/observations"}""", clock.GetUtcNow()), ctx.RequestAborted);
                }
                return MapFhirResult(scopedResult, "Đã ghi nhận và chuyển đổi thông tin bệnh nhân sang chuẩn FHIR R4.", "Thông tin quan sát");
            }

            FhirObservationResult result = fhirService.ConvertDoctorObservation(input, user.StaffId, user.FullName);
            return MapFhirResult(result, "Đã ghi nhận và chuyển đổi thông tin bệnh nhân sang chuẩn FHIR R4.", "Thông tin quan sát");
        });
    }

    // Ham dung chung quy doi FhirObservationResult thanh phan hoi HTTP 200/400/500 thong nhat.
    private static IResult MapFhirResult(FhirObservationResult result, string successMessage, string dataLabel) =>
        result.Outcome switch
        {
            FhirObservationOutcome.Success => Results.Ok(new FhirObservationResponseDto
            {
                Message = successMessage,
                Data = result.FhirJson!
            }),
            FhirObservationOutcome.MissingPatientId or
            FhirObservationOutcome.MissingCsiData or
            FhirObservationOutcome.InvalidPatientId or
            FhirObservationOutcome.InvalidCsiLength => Results.BadRequest(new
            {
                message = result.ToMessage(dataLabel)
            }),
            _ => Results.Json(new
            {
                message = "Không thể chuyển đổi dữ liệu sang FHIR."
            }, statusCode: 500)
        };
    private static User Current(HttpContext ctx) => (User)ctx.Items["AuthenticatedUser"]!;
}
