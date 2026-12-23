using System.Globalization;

namespace Csi.Research.Studio;

public sealed partial class CalibrationPage
{
    private string T(string english, string vietnamese) =>
        settings.Language == StudioLanguage.Vietnamese ? vietnamese : english;

    private void SetCreationOptions(int selected = -1)
    {
        creation.Items.Clear();
        creation.Items.Add(T("Existing only", "Đã có"));
        if (CanCreate) creation.Items.Add(T("Create new", "Tạo mới"));
        creation.SelectedIndex = selected < creation.Items.Count ? selected : -1;
    }

    private void Localize()
    {
        study.AccessibleName = studyLabel.Text = T("Study path under recordings", "Đường dẫn nghiên cứu trong recordings");
        split.AccessibleName = splitLabel.Text = T("Data split", "Phân tập dữ liệu");
        creation.AccessibleName = createLabel.Text = T("Study permission", "Quyền sử dụng nghiên cứu");
        resetting = true;
        int splitSelection = split.SelectedIndex;
        split.Items.Clear();
        split.Items.AddRange([T("Training", "Huấn luyện"), T("Validation", "Xác thực"),
            T("Test", "Kiểm thử"), T("V2 check", "Kiểm tra V2")]);
        split.SelectedIndex = splitSelection;
        SetCreationOptions(creation.SelectedIndex);
        resetting = false;
        record.Text = T("Allow radio capture and CSI recording", "Cho thu sóng và ghi CSI");
        camera.Text = T("Allow camera preview and scoring", "Cho xem và chấm điểm ảnh camera");
        sound.Text = T("Countdown sound", "Âm báo đếm ngược");
        start.Text = T("Start calibration", "Bắt đầu hiệu chuẩn");
        retry.Text = T("Retry all stages", "Làm lại toàn bộ");
        standing.Text = T("I stood alone.", "Tôi đứng một mình.");
        sitting.Text = T("I sat alone.", "Tôi ngồi một mình.");
        walking.Text = T("I walked alone.", "Tôi đi bộ một mình.");
        train.Text = T("Allow training", "Cho phép huấn luyện");
        evaluate.Text = T("Allow evaluation", "Cho phép đánh giá");
        approve.Text = T("Approve and save", "Duyệt và lưu");
        preview.AccessibleName = T("Camera preview", "Xem trước camera");
        preview.SetCaption(T("No frame", "Chưa có ảnh"));
        difference.AccessibleName = T("Framing difference", "Độ lệch khung hình");
        progress.AccessibleName = T("Stage", "Bước");
        if (window != null) window.Text = T("Calibration", "Hiệu chuẩn");
    }

    private string Phase(string phase) => phase switch
    {
        "starting" => T("Starting", "Đang khởi động"),
        "readiness" => T("Checking devices", "Đang kiểm tra thiết bị"),
        "countdown" => T("Get ready", "Chuẩn bị"),
        "reference" => T("Reference", "Mẫu tham chiếu"),
        "trial" => T("Trial", "Lần thử"),
        "finishing" => T("Finishing", "Đang hoàn tất"),
        "review" => T("Review", "Xem lại"),
        _ => T("Unavailable", "Không có dữ liệu")
    };

    private string Instruction(CalibrationStatus status) => status.Cue switch
    {
        "empty" => T("Leave the room empty", "Để phòng trống"),
        "standing" => T("Stand still", "Đứng yên"),
        "sitting" => T("Sit still", "Ngồi yên"),
        "walking" => T("Walk", "Đi bộ"),
        _ => Phase(status.Phase)
    };

    private string MessageText()
    {
        if (uncertain) return T("Approval may have been saved. Check the study inventory before any further action. Do not resubmit.",
            "Có thể đã lưu phê duyệt. Kiểm tra dữ liệu nghiên cứu trước khi tiếp tục. Không gửi lại.");
        if (!stopping.IsCompleted) return T("Waiting for cancellation…", "Đang chờ xác nhận hủy…");
        if (!Stopped)
            return T("Stop unconfirmed. Check the session.", "Chưa xác nhận dừng. Kiểm tra phiên.");
        return notice switch
        {
            "approved" => T("Approved and saved.", "Đã duyệt và lưu."),
            "retry" => T("Round cancelled. Select the study and grant new permissions for all stages.",
                "Đã hủy lượt. Chọn nghiên cứu và cấp lại quyền cho tất cả các bước."),
            "cancelled" => T("Cancelled.", "Đã hủy."),
            "idle" when adapter == null => T("Live calibration unavailable.", "Không thể hiệu chuẩn trực tiếp."),
            "idle" => T("Select a study and split. Each permission applies only to this round.",
                "Chọn nghiên cứu và phân tập. Mỗi quyền chỉ áp dụng cho lượt này."),
            "denied" => T("Permission denied.", "Quyền bị từ chối."),
            "withdrawn" => T("Study withdrawn.", "Nghiên cứu đã bị thu hồi."),
            "expired" => T("Study expired.", "Nghiên cứu đã hết hạn."),
            "busy" or "study_busy" => T("Study or device busy.", "Nghiên cứu hoặc thiết bị đang bận."),
            "timeout" => T("Status timed out.", "Hết thời gian chờ trạng thái."),
            "invalid_request" => T("Check the study and split.", "Kiểm tra nghiên cứu và phân tập."),
            "protocol_error" => T("Invalid status.", "Trạng thái không hợp lệ."),
            _ => T("Calibration unavailable.", "Không thể hiệu chuẩn.")
        };
    }

    private void Render(bool resetScroll)
    {
        if (disposed) return;
        var run = current;
        var status = run?.Status;
        var culture = CultureInfo.GetCultureInfo(T("en-US", "vi-VN"));
        string Unit(double? value) => value?.ToString("P1", culture) ?? "—";
        string Ready(bool value) => value ? T("ready", "sẵn sàng") : T("not ready", "chưa sẵn sàng");
        var next = new List<Control> { heading, detail };
        if (run == null || run.Writing || status == null)
        {
            stage.Text = metrics.Text = "";
            difference.Value = progress.Value = 0;
        }
        if (run == null)
        {
            heading.Text = T("Calibration", "Hiệu chuẩn");
            detail.Text = MessageText();
            next.AddRange([studyLabel, study, splitLabel, split, createLabel, creation, record, camera, sound, start]);
        }
        else if (run.Writing || status == null)
        {
            heading.Text = run.Writing ? T("Saving decision", "Đang lưu quyết định") : Phase("starting");
            detail.Text = T("You can cancel with Esc.", "Nhấn Esc để hủy.");
        }
        else
        {
            heading.Text = Instruction(status);
            stage.Text = $"{Phase(status.Phase)}   ·   {T("Stage", "Bước")} {status.Step} / 6   ·   {split.Text}";
            progress.Value = status.Step;
            next.AddRange([stage, progress]);
            if (status.Phase == "review")
            {
                metrics.Text = "";
                difference.Value = 0;
                detail.Text = T("Matching camera candidates", "Mẫu camera phù hợp") + "\n" +
                    $"{T("Standing", "Đứng")} {status.Standing}/12   ·   {T("Sitting", "Ngồi")} {status.Sitting}/12   ·   " +
                    $"{T("Walking", "Đi bộ")} {status.Walking}/12\n\n" +
                    T("Confirm each action only if you performed it alone for the entire duration of every corresponding trial.",
                        "Chỉ xác nhận từng động tác nếu bạn thực hiện một mình trong suốt tất cả các lần thử tương ứng.");
                next.AddRange([standing, sitting, walking]);
                if (status.TrainRequired) next.Add(train);
                next.AddRange([evaluate, approve]);
            }
            else
            {
                if (status.Phase == "countdown")
                    heading.Text += $"   {Math.Ceiling(status.RemainingMs / 1000d)} s";
                detail.Text = $"Camera {Ready(status.CameraReady)}   ·   {T("Radio", "Bộ thu")} {Ready(status.RadioReady)}";
                metrics.Text = $"{difference.AccessibleName} {Unit(status.Difference)}   ·   " +
                    $"{T("CSI quality", "Chất lượng CSI")} {Unit(status.Quality)}";
                next.AddRange([preview, metrics]);
                if (status.Difference is double value)
                {
                    difference.Value = (int)Math.Round(value * difference.Maximum);
                    next.Add(difference);
                }
                else difference.Value = 0;
            }
            next.Add(retry);
        }
        if (resetScroll) scroll.AutoScrollPosition = Point.Empty;
        if (!rows.SequenceEqual(next))
        {
            rows = next.ToArray();
            foreach (Control c in content.Controls) c.Visible = next.Contains(c);
        }
        UpdateActions();
        Arrange();
    }
}
