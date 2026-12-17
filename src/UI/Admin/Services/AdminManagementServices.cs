// Dinh nghia interface va du lieu mo phong san sang thay the bang HTTP API cho Nhat ky va Quan ly tai khoan Admin.
// Thuan .NET (khong phu thuoc WinForms/Drawing) de tuong thich khi lien ket cung HospitalApi.
using System.Net;
using HospitalUsers.Models;

namespace HospitalUsers.Services;

internal sealed record DepartmentChoice(string? Name, string DisplayName)
{
    public static readonly DepartmentChoice None = new(null, "Không thuộc khoa");
    public static IEnumerable<DepartmentChoice> Registration =>
        DepartmentCatalog.Public.Departments.Select(d => new DepartmentChoice(d.Name, d.DisplayName));

    public static string Label(string? name) => string.IsNullOrWhiteSpace(name)
        ? None.DisplayName
        : DepartmentCatalog.Public.Departments.FirstOrDefault(d =>
            string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? name;

    public override string ToString() => DisplayName;
}

// Hop dong doc danh sach nhat ky he thong, xem chi tiet theo ma va ghi nhan thao tac quan tri.
public interface IAdminLogService : IAdminLogReader
{
    Task RecordActionAsync(
        User admin,
        string action,
        string severity,
        string status,
        string endpoint,
        string summary,
        string detailPayload,
        string executionResult,
        IPAddress? clientAddress = null);
}

// Dich vu nhat ky he thong mo phong day du dau tieng Viet chuan, san sang thay bang HTTP API that.
public sealed class SimulatedAdminLogService : IAdminLogService
{
    private readonly List<AdminSystemLogEntry> logs;
    private int nextSequence = 1011;

    public SimulatedAdminLogService()
    {
        var now = DateTimeOffset.Now;
        logs =
        [
            new(
                "LOG-2026-1010",
                now.AddMinutes(-3),
                "BV-0001",
                "Nguyễn Minh Quản",
                "Admin",
                "Phê duyệt tài khoản nhân sự",
                "INFO",
                "SUCCESS",
                "100.125.141.10",
                "POST /api/admin/users/110/decision",
                "Duyệt hồ sơ BS. Trần Quốc Bảo với vai trò Doctor tại khoa Cấp cứu.",
                """
                {
                  "targetUserId": 110,
                  "targetStaffId": "BV-1004",
                  "decision": "APPROVED",
                  "requestedRole": "Doctor",
                  "approvedRole": "Doctor",
                  "department": "Cấp cứu"
                }
                """,
                "HTTP 200 OK — Đã cập nhật ApprovalStatus=APPROVED và ghi nhận vào bảng ApprovalAudit."),

            new(
                "LOG-2026-1009",
                now.AddMinutes(-9),
                "BV-1002",
                "Lê Thị Hạnh",
                "Doctor",
                "Kích hoạt truy cập khẩn cấp (Break-glass)",
                "WARNING",
                "SUCCESS",
                "192.168.10.45",
                "POST /api/monitoring/break-glass",
                "Bác sĩ khoa Nội mở chế độ xem cảnh báo liên khoa để hỗ trợ ca trực phòng 101.",
                """
                {
                  "actorDepartment": "Nội tổng hợp",
                  "scope": "ALL_DEPARTMENTS",
                  "reason": "Hỗ trợ cấp cứu té ngã liên khoa",
                  "ttlMinutes": 15
                }
                """,
                "Đã cấp quyền tạm thời 15 phút và đánh dấu kiểm toán bắt buộc đối soát."),

            new(
                "LOG-2026-1008",
                now.AddMinutes(-16),
                "UNKNOWN",
                "Chưa xác thực",
                "Anonymous",
                "Truy cập trái phép cổng quản trị",
                "CRITICAL",
                "DENIED",
                "203.113.172.88",
                "GET /api/admin/pending",
                "Chặn yêu cầu truy cập tuyến /api/admin từ IP công cộng ngoài mạng riêng Tailscale.",
                """
                {
                  "sourceNetwork": "Public Internet",
                  "expectedBoundary": "Tailscale Private IPv4 (100.64.0.0/10 : 18082)",
                  "headerCacheControl": "no-store",
                  "blockedBy": "AdminNetworkBoundary"
                }
                """,
                "HTTP 404 Not Found — Từ chối định tuyến và ẩn bề mặt quản trị theo chính sách bảo mật."),

            new(
                "LOG-2026-1007",
                now.AddMinutes(-24),
                "BV-1007",
                "Phạm Văn Đức",
                "Nurse",
                "Khóa tạm thời do sai mật khẩu 5 lần",
                "WARNING",
                "FAILED",
                "192.168.10.72",
                "POST /api/auth/login",
                "Tài khoản BV-1007 nhập sai mật khẩu liên tiếp 5 lần, kích hoạt khóa tạm 5 phút.",
                """
                {
                  "identifier": "BV-1007",
                  "failedAttemptCount": 5,
                  "lockDurationSeconds": 300,
                  "mfaTriggered": false
                }
                """,
                "HTTP 429 Too Many Requests — Trả về mốc BlockedUntil để giao diện tạm khóa nút đăng nhập."),

            new(
                "LOG-2026-1006",
                now.AddMinutes(-35),
                "ESP32-CSI-101A",
                "Cảm biến phòng 101",
                "Edge_Device",
                "Cảnh báo nghi ngờ té ngã WiFi CSI",
                "CRITICAL",
                "SUCCESS",
                "10.20.1.101",
                "POST /api/FhirObservation/receive-csi",
                "Phát hiện biến động biên độ CSI bất thường tại phòng 101 (Độ tin cậy 94%).",
                """
                {
                  "eventId": "EVT-2026-091",
                  "roomId": "room-101",
                  "department": "Cấp cứu",
                  "eventType": "possible-fall",
                  "confidence": 0.94,
                  "subcarrierCount": 52
                }
                """,
                "HTTP 201 Created — Đã lưu bản ghi CSI và đẩy cảnh báo lên màn hình trực khoa Cấp cứu."),

            new(
                "LOG-2026-1005",
                now.AddMinutes(-48),
                "BV-1002",
                "Lê Thị Hạnh",
                "Doctor",
                "Gửi quan sát lâm sàng FHIR R4",
                "INFO",
                "SUCCESS",
                "192.168.10.45",
                "POST /api/fhir/observations",
                "Ghi nhận quan sát sinh hiệu bệnh nhân BN-202601 theo chuẩn HL7 FHIR R4 Observation.",
                """
                {
                  "resourceType": "Observation",
                  "status": "final",
                  "patientId": "BN-202601",
                  "roomNumber": "room-101",
                  "observationType": "vital-signs",
                  "payloadBytes": 1428
                }
                """,
                "HTTP 200 OK — Đóng gói JSON FHIR R4 hợp lệ và xác nhận lưu trữ thành công."),

            new(
                "LOG-2026-1004",
                now.AddHours(-1).AddMinutes(-12),
                "BV-0001",
                "Nguyễn Minh Quản",
                "Admin",
                "Chặn tài khoản nhân viên",
                "WARNING",
                "SUCCESS",
                "100.125.141.10",
                "PUT /api/admin/users/BV-1008/suspend",
                "Chặn tài khoản BV-1008 (Đỗ Thành Long) do kết thúc hợp đồng thử việc.",
                """
                {
                  "targetStaffId": "BV-1008",
                  "previousStatus": "APPROVED",
                  "newStatus": "SUSPENDED",
                  "tokenVersionIncremented": true,
                  "reason": "Kết thúc hợp đồng thử việc"
                }
                """,
                "HTTP 200 OK — Đã khóa tài khoản, tăng TokenVersion và thu hồi toàn bộ phiên JWT."),

            new(
                "LOG-2026-1003",
                now.AddHours(-2).AddMinutes(-5),
                "BV-0001",
                "Nguyễn Minh Quản",
                "Admin",
                "Thu hồi toàn bộ phiên JWT",
                "INFO",
                "SUCCESS",
                "100.125.141.10",
                "PUT /api/admin/users/BV-1005/revoke-sessions",
                "Thu hồi phiên đăng nhập từ xa cho điều dưỡng BV-1005 theo yêu cầu đổi thiết bị.",
                """
                {
                  "targetStaffId": "BV-1005",
                  "oldTokenVersion": 2,
                  "newTokenVersion": 3,
                  "auditTable": "SecurityAuditLogs"
                }
                """,
                "HTTP 200 OK — Toàn bộ JWT cũ của BV-1005 đã bị vô hiệu hóa ngay lập tức."),

            new(
                "LOG-2026-1002",
                now.AddHours(-3).AddMinutes(-20),
                "BV-0001",
                "Nguyễn Minh Quản",
                "Admin",
                "Từ chối hồ sơ đăng ký",
                "INFO",
                "SUCCESS",
                "100.125.141.10",
                "POST /api/admin/users/111/decision",
                "Từ chối yêu cầu đăng ký BV-1099 do sai thông tin mã nhân viên bệnh viện.",
                """
                {
                  "targetUserId": 111,
                  "targetStaffId": "BV-1099",
                  "decision": "REJECTED",
                  "requestedRole": "Doctor",
                  "reason": "Không tìm thấy hồ sơ nhân sự đối chiếu"
                }
                """,
                "HTTP 200 OK — Đã chuyển trạng thái sang REJECTED và ghi nhận nhật ký phê duyệt."),

            new(
                "LOG-2026-1001",
                now.AddHours(-4).AddMinutes(-40),
                "BV-1005",
                "Vũ Thị Mai",
                "Nurse",
                "Xác nhận tiếp nhận cảnh báo phòng",
                "INFO",
                "SUCCESS",
                "192.168.10.61",
                "POST /api/monitoring/events/EVT-2026-090/ack",
                "Điều dưỡng Vũ Thị Mai đã xác nhận kiểm tra trực tiếp phòng 102 (Hồi sức).",
                """
                {
                  "eventId": "EVT-2026-090",
                  "roomId": "room-102",
                  "department": "Hồi sức",
                  "acknowledgedBy": "BV-1005"
                }
                """,
                "HTTP 200 OK — Cập nhật trạng thái sự kiện thành Đã tiếp nhận.")
        ];
    }

    public Task<IReadOnlyList<AdminSystemLogEntry>> GetLogsAsync(
        User admin,
        string? keyword = null,
        string? severity = null,
        string? status = null)
    {
        if (admin is not { IsAdmin: true })
            return Task.FromResult<IReadOnlyList<AdminSystemLogEntry>>([]);

        string search = (keyword ?? "").Trim();
        IEnumerable<AdminSystemLogEntry> query;
        lock (logs)
            query = logs.ToArray();

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(log =>
                log.LogId.Contains(search, StringComparison.OrdinalIgnoreCase)
                || log.ActorStaffId.Contains(search, StringComparison.OrdinalIgnoreCase)
                || log.ActorName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || log.Action.Contains(search, StringComparison.OrdinalIgnoreCase)
                || log.IpAddress?.Contains(search, StringComparison.OrdinalIgnoreCase) == true
                || log.Endpoint.Contains(search, StringComparison.OrdinalIgnoreCase)
                || log.Summary.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(severity))
        {
            query = query.Where(log => string.Equals(log.Severity, severity, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(log => string.Equals(log.Status, status, StringComparison.OrdinalIgnoreCase));
        }

        return Task.FromResult<IReadOnlyList<AdminSystemLogEntry>>(
            query.OrderByDescending(l => l.Timestamp).ToList());
    }

    public Task<AdminSystemLogEntry?> GetLogByIdAsync(User admin, string logId)
    {
        if (admin is not { IsAdmin: true } || string.IsNullOrWhiteSpace(logId))
            return Task.FromResult<AdminSystemLogEntry?>(null);

        lock (logs)
            return Task.FromResult(logs.FirstOrDefault(l => string.Equals(l.LogId, logId.Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    public Task RecordActionAsync(
        User admin,
        string action,
        string severity,
        string status,
        string endpoint,
        string summary,
        string detailPayload,
        string executionResult,
        IPAddress? clientAddress = null)
    {
        if (admin is not { IsAdmin: true })
            return Task.CompletedTask;

        lock (logs)
        {
            var now = DateTimeOffset.Now;
            string id = $"LOG-{now.Year}-{nextSequence++:D4}";
            logs.Insert(0, new AdminSystemLogEntry(
                id, now, admin.StaffId, admin.FullName, "Admin", action, severity, status,
                clientAddress?.ToString(), endpoint, summary, detailPayload, executionResult));
        }
        return Task.CompletedTask;
    }
}

// Dich vu quan ly danh sach, chan/bo chan va xoa tai khoan mo phong co kiem tra bao ve tai khoan Admin dang dang nhap.
public sealed class SimulatedUserManagementService : IUserManagementService
{
    private readonly IAdminLogService? logService;
    private readonly SemaphoreSlim accountGate = new(1);
    private readonly List<ManagedAccountSummary> accounts;

    public SimulatedUserManagementService(IAdminLogService? logService = null)
    {
        this.logService = logService;
        var now = DateTime.Now;
        accounts =
        [
            new(101, "BV-1001", "BS. Nguyễn Hoàng Nam", "hoangnam@hospitalX.vn", "0901234561", "Cấp cứu", "Doctor", "ACTIVE", false, now.AddMonths(-6), now.AddMinutes(-22)),
            new(102, "BV-1002", "BS. Lê Thị Hạnh", "lethihanh@hospitalX.vn", "0902345672", "Nội tổng hợp", "Doctor", "ACTIVE", false, now.AddMonths(-5), now.AddMinutes(-9)),
            new(103, "BV-1005", "ĐD. Vũ Thị Mai", "vuthimai@hospitalX.vn", "0913456783", "Hồi sức", "Nurse", "ACTIVE", false, now.AddMonths(-4), now.AddHours(-1)),
            new(104, "BV-1006", "KS. Trần Quang Huy", "quanghuy@hospitalX.vn", "0984567894", "CNTT", "Edge_Engineer", "ACTIVE", false, now.AddMonths(-3), now.AddHours(-3)),
            new(105, "BV-1007", "ĐD. Phạm Văn Đức", "phamvanduc@hospitalX.vn", "0975678905", "Ngoại tổng hợp", "Nurse", "ACTIVE", false, now.AddMonths(-2), now.AddMinutes(-24)),
            new(106, "BV-1008", "Đỗ Thành Long", "thanhlong@hospitalX.vn", "0936789016", "Nội tổng hợp", "Nurse", "BLOCKED", false, now.AddMonths(-2), now.AddDays(-12), "Đã chặn theo quyết định quản trị"),
            new(107, "BV-1012", "BS. Hoàng Minh Tuấn", "minhtuan@hospitalX.vn", "0917890127", "Cấp cứu", "Doctor", "PENDING", false, now.AddDays(-1), null, "Đang chờ Admin phê duyệt"),
            new(108, "BV-1015", "ĐD. Bùi Ngọc Lan", "ngoclan@hospitalX.vn", "0908901238", "Hồi sức", "Nurse", "PENDING", false, now.AddHours(-5), null, "Đang chờ Admin phê duyệt"),
            new(109, "BV-2013", "BS. Đặng Thảo Vy", "thaovy@hospitalX.vn", "0934567891", "Nội tổng hợp", "Doctor", "PENDING", false, now.AddHours(-2), null, "Đang chờ Admin phê duyệt"),
            new(110, "BV-1004", "BS. Trần Quốc Bảo", "quocbao@example.test", "", "Cấp cứu", "Doctor", "ACTIVE", false, now.AddDays(-3), null),
            new(111, "BV-1099", "Hồ sơ mẫu BV-1099", "bv1099@example.test", "", "", "Doctor", "REJECTED", false, now.AddDays(-2), null)
        ];
    }

    public async Task<IReadOnlyList<ManagedAccountSummary>> GetAllAccountsAsync(
        User admin,
        string? keyword = null,
        string? status = null)
    {
        if (admin is not { IsAdmin: true })
            return [];

        await accountGate.WaitAsync();
        try
        {
            string search = (keyword ?? "").Trim();
            IEnumerable<ManagedAccountSummary> query = accounts;
            if (!accounts.Any(account => IsSelf(admin, account.StaffId)))
                query = query.Prepend(CurrentAdminSummary(admin));

            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(a =>
                    a.StaffId.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || a.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || a.Email.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || a.Department?.Contains(search, StringComparison.OrdinalIgnoreCase) == true
                    || DepartmentChoice.Label(a.Department).Contains(search, StringComparison.OrdinalIgnoreCase)
                    || a.Role.Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                query = query.Where(a => string.Equals(a.Status, status, StringComparison.OrdinalIgnoreCase));
            }

            return query.OrderByDescending(a => string.Equals(a.StaffId, admin.StaffId, StringComparison.OrdinalIgnoreCase))
                     .ThenBy(a => a.Status == "BLOCKED" ? 1 : 0)
                     .ThenBy(a => a.StaffId, StringComparer.OrdinalIgnoreCase)
                     .ToList();
        }
        finally
        {
            accountGate.Release();
        }
    }

    public async Task<AdminActionResult> SetBlockedAsync(
        User admin,
        string targetStaffId,
        bool block,
        string? reason = null)
    {
        if (admin is not { IsAdmin: true })
            return new(false, "Tài khoản này không có quyền quản trị.");

        string target = (targetStaffId ?? "").Trim();
        if (string.IsNullOrEmpty(target))
            return new(false, "Vui lòng chọn một tài khoản hợp lệ.");

        if (IsSelf(admin, target))
            return new(false, "Quản trị viên không được phép tự chặn hoặc tự xóa tài khoản của chính mình.");

        await accountGate.WaitAsync();
        try
        {
            int idx = accounts.FindIndex(a => string.Equals(a.StaffId, target, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
                return new(false, $"Không tìm thấy tài khoản {target} trong hệ thống.");

            var current = accounts[idx];
            if (current.IsAdmin)
                return new(false, "Không thể thay đổi trạng thái tài khoản quản trị.");
            if (block)
            {
                if (current.Status != "ACTIVE")
                    return new(false, "Chỉ có thể chặn tài khoản đang hoạt động.");

                string note = string.IsNullOrWhiteSpace(reason) ? "Đã bị quản trị viên chặn" : reason.Trim();

                if (logService is not null)
                {
                    await logService.RecordActionAsync(
                        admin,
                        "Chặn tài khoản nhân viên",
                        "WARNING",
                        "SUCCESS",
                        $"PUT /api/admin/users/{current.StaffId}/suspend",
                        $"Quản trị viên {admin.StaffId} đã chặn tài khoản {current.StaffId} ({current.FullName}).",
                        System.Text.Json.JsonSerializer.Serialize(new
                        {
                            targetStaffId = current.StaffId,
                            targetName = current.FullName,
                            previousStatus = current.Status,
                            newStatus = "BLOCKED"
                        }),
                        $"Đã chuyển tài khoản mẫu {current.StaffId} sang trạng thái bị chặn.");
                }

                accounts[idx] = current with { Status = "BLOCKED", StatusNote = note };
                return new(true, $"Đã chặn tài khoản {current.StaffId} ({current.FullName}) thành công.");
            }

            if (current.Status != "BLOCKED")
                return new(false, $"Tài khoản {current.StaffId} hiện không bị chặn.");

            if (logService is not null)
            {
                await logService.RecordActionAsync(
                    admin,
                    "Bỏ chặn tài khoản nhân viên",
                    "INFO",
                    "SUCCESS",
                    $"PUT /api/admin/users/{current.StaffId}/unsuspend",
                    $"Quản trị viên {admin.StaffId} đã bỏ chặn tài khoản {current.StaffId} ({current.FullName}).",
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        targetStaffId = current.StaffId,
                        targetName = current.FullName,
                        previousStatus = "BLOCKED",
                        restoredStatus = "ACTIVE"
                    }),
                    $"Đã khôi phục trạng thái hoạt động cho tài khoản mẫu {current.StaffId}.");
            }

            accounts[idx] = current with { Status = "ACTIVE", StatusNote = "Đã mở khóa bởi quản trị viên" };
            return new(true, $"Đã bỏ chặn tài khoản {current.StaffId} ({current.FullName}) thành công.");
        }
        finally
        {
            accountGate.Release();
        }
    }

    public async Task<AdminActionResult> DeleteAccountAsync(
        User admin,
        string targetStaffId,
        string? reason = null)
    {
        if (admin is not { IsAdmin: true })
            return new(false, "Tài khoản này không có quyền quản trị.");

        string target = (targetStaffId ?? "").Trim();
        if (string.IsNullOrEmpty(target))
            return new(false, "Vui lòng chọn một tài khoản hợp lệ.");

        if (IsSelf(admin, target))
            return new(false, "Quản trị viên không được phép tự chặn hoặc tự xóa tài khoản của chính mình.");

        await accountGate.WaitAsync();
        try
        {
            int idx = accounts.FindIndex(a => string.Equals(a.StaffId, target, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
                return new(false, $"Không tìm thấy tài khoản {target} trong hệ thống.");

            var removed = accounts[idx];
            if (removed.IsAdmin)
                return new(false, "Không thể xóa tài khoản quản trị.");

            if (logService is not null)
            {
                string note = string.IsNullOrWhiteSpace(reason) ? "Xóa tài khoản theo yêu cầu quản trị" : reason.Trim();
                await logService.RecordActionAsync(
                    admin,
                    "Xóa tài khoản khỏi hệ thống",
                    "CRITICAL",
                    "SUCCESS",
                    $"DELETE /api/admin/users/{removed.StaffId}",
                    $"Quản trị viên {admin.StaffId} đã xóa vĩnh viễn tài khoản {removed.StaffId} ({removed.FullName}).",
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        targetUserId = removed.UserId,
                        targetStaffId = removed.StaffId,
                        targetName = removed.FullName,
                        department = removed.Department,
                        role = removed.Role,
                        reason = note
                    }),
                    $"Đã xóa tài khoản {removed.StaffId} và ghi nhận vào nhật ký kiểm toán.");
            }

            accounts.RemoveAt(idx);
            return new(true, $"Đã xóa tài khoản {removed.StaffId} ({removed.FullName}) khỏi hệ thống.");
        }
        finally
        {
            accountGate.Release();
        }
    }

    private static ManagedAccountSummary CurrentAdminSummary(User admin) =>
        new(
            admin.UserId > 0 ? admin.UserId : 1,
            admin.StaffId,
            admin.FullName,
            admin.Email,
            string.IsNullOrWhiteSpace(admin.Phone) ? "Chưa cập nhật" : admin.Phone,
            string.IsNullOrWhiteSpace(admin.Department) ? "Ban quản trị" : admin.Department,
            "Admin",
            "ACTIVE",
            true,
            admin.CreatedAt,
            admin.LastLogin,
            "Tài khoản quản trị đang đăng nhập", CanSuspend: false, CanDelete: false);

    private static bool IsSelf(User admin, string targetStaffId) =>
        string.Equals(admin.StaffId.Trim(), targetStaffId.Trim(), StringComparison.OrdinalIgnoreCase);

    internal async Task<(bool Success, string Message)> DecidePendingAsync(User admin, int accountId, string decision, string? role)
    {
        if (admin is not { IsAdmin: true })
            return (false, "Tài khoản này không có quyền quản trị.");
        if (decision is not ("APPROVED" or "REJECTED"))
            return (false, "Lựa chọn xử lý không hợp lệ.");

        await accountGate.WaitAsync();
        try
        {
            int index = accounts.FindIndex(account => account.UserId == accountId && account.Status == "PENDING");
            if (index < 0 || IsSelf(admin, accounts[index].StaffId))
                return (false, "Không có yêu cầu hợp lệ đang chờ duyệt.");
            var target = accounts[index];
            if (decision == "APPROVED" && role != target.Role)
                return (false, "Chỉ được duyệt đúng vai trò nhân viên đã đề nghị.");

            if (logService is not null)
                await logService.RecordActionAsync(admin,
                    decision == "APPROVED" ? "Phê duyệt tài khoản nhân sự" : "Từ chối hồ sơ đăng ký",
                    "INFO", "SUCCESS", $"POST /api/admin/users/{target.UserId}/decision",
                    $"Quản trị viên {admin.StaffId} xử lý {decision} cho {target.StaffId} ({target.FullName}).",
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        targetUserId = target.UserId,
                        targetStaffId = target.StaffId,
                        targetName = target.FullName,
                        decision,
                        approvedRole = decision == "APPROVED" ? role : null
                    }),
                    "Đã cập nhật trạng thái tài khoản mẫu.");

            accounts[index] = target with { Status = decision == "APPROVED" ? "ACTIVE" : "REJECTED", StatusNote = null };
            return (true, decision == "APPROVED" ? "Đã duyệt vai trò (chế độ xem thử)." : "Đã từ chối yêu cầu (chế độ xem thử).");
        }
        finally
        {
            accountGate.Release();
        }
    }
}

// Dich vu duyet yeu cau cho duyet mo phong (chi dung cho che do xem thu giao dien --admin-ui-preview).
public sealed class SimulatedPendingAdminService(SimulatedUserManagementService accounts) : IAdminService
{
    public async Task<(IReadOnlyList<User>? Users, string? Error)> LoadPendingAsync(User admin)
    {
        if (admin is not { IsAdmin: true })
            return (null, "Tài khoản này không có quyền quản trị.");
        var pending = await accounts.GetAllAccountsAsync(admin, status: "PENDING");
        return (pending.Select(account => new User(account.UserId, account.StaffId, account.FullName, account.Email,
            account.Department, account.Role, account.Phone, true, account.CreatedAt, account.LastLogin, "", "")).ToArray(), null);
    }

    public Task<(bool Success, string Message)> DecideAsync(User admin, int staffUserId, string decision, string? approvedRole) =>
        accounts.DecidePendingAsync(admin, staffUserId, decision, approvedRole);

    public Task<(bool Success, string Message)> RevokeSessionsAsync(User admin, string targetStaffId) =>
        UnsupportedOperation();

    public Task<(bool Success, string Message)> SuspendUserAsync(User admin, string targetStaffId) =>
        UnsupportedOperation();

    public Task<(bool Success, string Message)> UnsuspendUserAsync(User admin, string targetStaffId) =>
        UnsupportedOperation();

    public Task<(bool Success, string Message)> AssignNurseRoomAsync(User admin, string nurseStaffId, string roomNumber) =>
        UnsupportedOperation();

    private static Task<(bool Success, string Message)> UnsupportedOperation() =>
        Task.FromResult((false, "Thao tác này không khả dụng trong bản xem thử hàng đợi phê duyệt."));
}
