// Nhan lenh quan tri va yeu cau gui, doc ban ghi CSI.
// Kiem tra nguoi gui, quyen theo phong va kich thuoc truoc khi luu du lieu.
using System.Text;
using System.Text.RegularExpressions;
using HospitalUsers.Models;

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
    public static void Map(WebApplication app, RouteGroupBuilder authenticated, RouteGroupBuilder admin)
    {
        // Cac lenh quan tri tai khoan: thu hoi phien, khoa tam hoac mo khoa tai khoan nhan vien.
        foreach (string action in new[] { "revoke-sessions", "suspend", "unsuspend" })
        {
            string selected = action;
            admin.MapPut("/users/{staffId}/" + selected, async (string staffId, HttpContext ctx, IOperationsRepository repo) =>
            {
                if (!HospitalUsers.Services.Validation.IsStaffId(staffId)) return Results.BadRequest(new ApiResult(false, "Mã nhân viên không hợp lệ."));
                bool changed = await repo.ChangeAccount(Current(ctx).StaffId, staffId, selected, null);
                return Results.Json(new ApiResult(changed, changed ? "Đã cập nhật tài khoản." : "Không thể thực hiện thay đổi này."), statusCode: changed ? 200 : 409);
            });
        }
        // Phan phong quan ly cho dieu duong da duoc duyet; dong thoi tang TokenVersion de bat dang nhap lai.
        admin.MapPut("/users/{staffId}/room", async (string staffId, RoomAssignment input, HttpContext ctx, IOperationsRepository repo) =>
        {
            if (!HospitalUsers.Services.Validation.IsStaffId(staffId) || !CsiRules.IsName(input.RoomNumber)) return Results.BadRequest(new ApiResult(false, "Mã nhân viên hoặc phòng không hợp lệ."));
            bool changed = await repo.ChangeAccount(Current(ctx).StaffId, staffId, "assign-room", input.RoomNumber);
            return Results.Json(new ApiResult(changed, changed ? "Đã phân phòng." : "Chỉ phân phòng cho điều dưỡng đã được duyệt."), statusCode: changed ? 200 : 409);
        });
        // Nhan ban ghi CSI tho tu thiet bi da cau hinh khoa rieng, khong dung JWT nguoi dung.
        app.MapPost("/api/csi/records", async (HttpContext ctx, DeviceApiKeyValidator keys, IOperationsRepository repo, TimeProvider clock) =>
        {
            // Kiem tra khoa truoc khi doc noi dung gui len. Khoa nguoi dung khong thay khoa thiet bi.
            string device = ctx.Request.Headers["X-Device-Id"].ToString();
            if (!keys.Verify(device, ctx.Request.Headers[DeviceApiKeyValidator.HeaderName].ToString())) return Results.Unauthorized();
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
        authenticated.MapGet("/csi/rooms/{room}", async (string room, int? limit, HttpContext ctx, IOperationsRepository repo) =>
        {
            if (!CsiRules.IsName(room) || limit is < 1 or > 100) return Results.BadRequest(new CsiResponse(false, "Phòng hoặc số bản ghi không hợp lệ."));
            var user = Current(ctx);
            if (user.ApprovalStatus != "APPROVED" || user.ApprovedRole is not ("Doctor" or "Nurse")
                || user.ApprovedRole == "Nurse" && user.ManagedRoom != room) return Results.StatusCode(403);
            var records = await repo.ReadRoom(user.StaffId, room, limit ?? 20);
            return records is null ? Results.StatusCode(403) : Results.Ok(new CsiResponse(true, "", records));
        });
    }
    private static User Current(HttpContext ctx) => (User)ctx.Items["AuthenticatedUser"]!;
}
