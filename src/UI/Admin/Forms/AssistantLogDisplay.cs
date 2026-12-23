using HospitalUsers.Models;

namespace HospitalUsers.Forms;

internal sealed record AssistantLogDisplay(string Action, string Topic, string Reason, string[] Values, string Verification)
{
    public static AssistantLogDisplay From(PatientAssistantAdminAuditEntry entry)
    {
        const string Missing = "Chưa ghi nhận";
        var outcome = entry.Outcome;
        bool invalid = entry.ReplayProofValid == false;
        bool delivered = !invalid && entry.Paired && entry.Status == "SUCCESS" && outcome?.HttpStatus == 200;
        var route = delivered ? outcome?.RouteKind : null;
        var department = route == "department" ? DepartmentCatalog.Find(outcome?.DepartmentCode)?.Summary.DisplayName : null;
        var topic = entry.PromptTopicClass switch
        {
            "booking" => "Đặt lịch và tái khám",
            "wayfinding" => "Chỉ đường",
            "symptoms" => "Chọn khoa khám",
            "qa" => "Hỏi đáp hồ sơ",
            "off_topic" => "Ngoài phạm vi",
            "emergency" => "Khẩn cấp",
            _ => "Chưa phân loại"
        };
        var verdict = entry.GuardVerdict switch
        {
            "allowed" => "Cho phép",
            "refused" => "Từ chối",
            "emergency_escalated" => "Chuyển cấp cứu",
            "not_evaluated" => "Chưa đánh giá",
            _ => Missing
        };
        string? error = outcome?.Reason switch
        {
            "audit_decision_rejected" => "Không ghi được quyết định kiểm duyệt",
            "response_interrupted" => "Phản hồi bị gián đoạn",
            "mistral_unavailable" => "Mistral không khả dụng",
            _ => null
        };
        string action = (invalid, entry.Paired, error) switch
        {
            (true, _, _) => "Nhật ký không hợp lệ",
            (_, false, _) => "Thiếu sự kiện đối ứng",
            (_, _, not null) => error,
            _ when entry.HttpStatus == 401 => "Yêu cầu đăng nhập lại",
            _ when entry.HttpStatus == 429 => "Vượt giới hạn yêu cầu",
            _ when entry.Status == "FAILED" => "Không hoàn tất phản hồi",
            _ when entry.GuardVerdict == "refused" => "Từ chối yêu cầu",
            _ when entry.GuardVerdict == "emergency_escalated" => "Hướng dẫn cấp cứu",
            _ when route == "clarification" => "Hỏi thêm thông tin",
            _ when route == "reception" => "Hướng dẫn đến quầy tiếp nhận",
            _ when route == "landmark" => "Chỉ đường trong bệnh viện",
            _ when department != null => (entry.PromptTopicClass == "symptoms" ? "Gợi ý " : "Chỉ đường đến ") + department,
            _ => entry.PromptTopicClass switch
            {
                "symptoms" => "Hướng dẫn chọn khoa khám",
                "wayfinding" => "Chỉ đường trong bệnh viện",
                "booking" => "Hướng dẫn đặt lịch",
                "qa" => "Giải đáp thông tin hồ sơ",
                _ => "Xử lý yêu cầu"
            }
        };
        var reason = invalid || !entry.Paired || error != null || entry.Status == "FAILED" ? action :
            entry.Decision?.Reason switch
            {
                "guard_parse_fail_closed" => "Không xác nhận được kết quả kiểm duyệt",
                "refused_off_topic" => "Yêu cầu ngoài phạm vi hỗ trợ",
                "guard_emergency_override" or "emergency_red_flag" => "Phát hiện dấu hiệu khẩn cấp",
                _ when route == "clarification" => "Cần làm rõ yêu cầu",
                _ when route == "reception" => "Chuyển đến quầy tiếp nhận",
                _ when entry.HttpStatus == 401 => "Phiên không còn hiệu lực",
                _ when delivered => "Đã gửi phản hồi",
                _ => verdict
            };
        string evidence = entry.ReplayProofValid switch
        {
            false => "Không hợp lệ",
            true => "Hợp lệ",
            null => "Không áp dụng"
        };
        string receipt = entry.EvidenceAcknowledged ? "Đã xác nhận" : entry.ReplayProofValid is null ? "Không áp dụng" : "Chưa xác nhận";
        string elapsed = outcome?.ElapsedMs is int ms ? $"{ms:N0} ms" : Missing;
        string destination = department ?? (route == "reception" ? "Quầy tiếp nhận" :
            route is "landmark" or "clarification" ? "Không đề xuất khoa" : Missing);
        return new(action, topic, reason,
            [topic, action, destination, verdict, reason, entry.HttpStatus?.ToString() ?? Missing,
             elapsed, entry.RequestId.ToString("D"), entry.ResponseId ?? Missing],
            string.Join(Environment.NewLine,
                $"Ghép quyết định và kết quả: {(entry.Paired ? "Đầy đủ" : "Chưa đầy đủ")}",
                $"Kiểm tra tính toàn vẹn: {evidence}", $"Biên nhận bằng chứng: {receipt}",
                $"Ghi nhận (UTC): {entry.RecordedAtUtc.UtcDateTime:dd/MM/yyyy HH:mm:ss.fff}"));
    }
}
