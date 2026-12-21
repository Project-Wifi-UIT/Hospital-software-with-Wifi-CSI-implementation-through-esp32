namespace Csi.Research.Studio.Datasets;

public sealed partial class DatasetsPage
{
    private string T(string english, string vietnamese) =>
        settings.Language == StudioLanguage.Vietnamese ? vietnamese : english;

    private string State(string key) => key switch
    {
        "verified" => T("Verified", "Đã xác minh"),
        "unreviewed" => T("Unreviewed", "Chưa duyệt"),
        "denied" => T("Denied", "Từ chối"),
        "expired" => T("Expired", "Hết hạn"),
        "withdrawn" => T("Withdrawn", "Đã rút"),
        _ => T("All states", "Mọi trạng thái")
    };

    private string StatusText() => status switch
    {
        "idle" => T("Refresh to list offline studies.", "Làm mới để xem nghiên cứu ngoại tuyến."),
        "loading" => T("Loading studies…", "Đang tải nghiên cứu…"),
        "details" => T("Checking selection…", "Đang kiểm tra lựa chọn…"),
        "ready" => T("Select a study for details.", "Chọn nghiên cứu để xem chi tiết."),
        "empty" => T("No studies.", "Không có nghiên cứu."),
        "expired" => T("View expired. Refresh the list.", "Hết hạn xem. Làm mới danh sách."),
        "writing" => T("Working. Cancellation cannot undo changes.", "Đang xử lý. Hủy không thể hoàn tác thay đổi."),
        "exported" => T("Summary exported. Refresh to continue.", "Đã xuất tóm tắt. Làm mới để tiếp tục."),
        "withdrawn" => T("Study deleted. Refresh to continue.", "Đã xóa nghiên cứu. Làm mới để tiếp tục."),
        "uncertain" => T("Outcome unknown. Refresh and check the remaining scope before any new decision.",
            "Chưa rõ kết quả. Làm mới và kiểm tra phạm vi còn lại trước khi quyết định tiếp."),
        "busy" => T("Study busy. Refresh later.", "Nghiên cứu đang bận. Làm mới sau."),
        "cancelled" => T("Cancelled. Refresh to continue.", "Đã hủy. Làm mới để tiếp tục."),
        "invalid" => T("Selection invalid. Refresh the list.", "Lựa chọn không hợp lệ. Làm mới danh sách."),
        "revoked" or "denied" => T("Access denied. Refresh the list.", "Truy cập bị từ chối. Làm mới danh sách."),
        _ => T("Could not read studies. Refresh the list.", "Không đọc được nghiên cứu. Làm mới danh sách.")
    };

    private void ApplyTexts()
    {
        AccessibleName = T(EnglishName, VietnameseName);
        load.Text = T("Refresh", "Làm mới");
        cancel.Text = T("Cancel", "Hủy");
        searchBox.AccessibleName = searchBox.PlaceholderText = T("ID or version", "ID hoặc phiên bản");
        applySearch.Text = T("Search", "Tìm kiếm");
        stateFilterBox.AccessibleName = T("Study state", "Trạng thái nghiên cứu");
        updatingFilters = true;
        try
        {
            stateFilterBox.Items.Clear();
            for (int i = 0; i <= 5; i++) stateFilterBox.Items.Add(State(FilterKey(i)));
            stateFilterBox.SelectedIndex = Enumerable.Range(0, 6).First(i => FilterKey(i) == stateFilterValue);
        }
        finally { updatingFilters = false; }
        exportableBox.Text = T("Export allowed", "Được phép xuất");
        studies.AccessibleName = T("Studies", "Nghiên cứu");
        studies.Columns.Clear();
        studies.Columns.Add("ID");
        studies.Columns.Add(T("State", "Trạng thái"));
        studies.Columns.Add(T("Sessions", "Số phiên"));
        studies.Columns.Add(T("Days left", "Ngày còn"));
        prevPage.Text = T("Previous", "Trước");
        nextPage.Text = T("Next", "Sau");
        metadata.AccessibleName = T("Recording and sessions", "Bản ghi và các phiên");
        comparison.AccessibleName = T("Comparison", "So sánh");
        closeDetails.Text = T("Clear selection", "Bỏ chọn");
        openExport.Text = T("Export…", "Xuất…");
        openWithdraw.Text = T("Withdraw…", "Rút dữ liệu…");
        scope.AccessibleName = T("Confirm scope", "Xác nhận phạm vi");
        exportConfirm.Text = T("I approve summary export for this ID and version.",
            "Tôi cho phép xuất tóm tắt cho ID và phiên bản này.");
        withdrawConfirm.Text = T("Delete this entire study and local summary for this ID and version.",
            "Xóa toàn bộ nghiên cứu và tóm tắt cục bộ của ID và phiên bản này.");
        exportNow.Text = T("Export summary", "Xuất tóm tắt");
        withdrawNow.Text = T("Delete study", "Xóa nghiên cứu");
        dismiss.Text = T("Back", "Quay lại");
        StudioStyler.Apply(this, StudioPalette.For(settings.Theme));
    }

    private string Identity(DatasetInfo info) =>
        $"ID {info.Selection.Id}\r\n{T("Version", "Phiên bản")} {info.Selection.Version}";

    private void RenderDetails()
    {
        var captions = new LabelDistributionText(T("Label distribution", "Phân bố nhãn"),
            T("Standing", "Đứng"), T("Sitting", "Ngồi"), T("Walking", "Đi bộ"),
            T("Unlabelled", "Chưa gán nhãn"), T("Windows", "Cửa sổ"), new Dictionary<string, string>
            {
                ["train"] = T("Training", "Huấn luyện"), ["validation"] = T("Validation", "Xác thực"),
                ["test"] = T("Test", "Kiểm thử"), ["check-v2"] = T("Independent check", "Kiểm tra độc lập")
            });
        ShowSplits(captions.SplitNames);
        chart.Update(VerifiedSelection?.Sessions, captions, StudioPalette.For(settings.Theme), Culture);

        string Counts(int windows, int measured, int labelled) =>
            $"{captions.Windows} (1 s) {windows} · {T("Measured", "Đã đo")} {measured}/{windows}" +
            $" · {T("Labelled", "Đã gán nhãn")} {labelled}/{windows}";
        string Totals(DatasetInfo info) => Identity(info) + "\r\n" +
            Counts(info.Sessions.Sum(s => s.Windows), info.Sessions.Sum(s => s.Measured),
                info.Sessions.Sum(s => s.Labelled));

        var lines = new List<string>();
        if (details is { } info)
        {
            lines.Add(Identity(info));
            lines.Add($"{State(info.State)} · {T("Days left", "Ngày còn")} {info.DaysLeft?.ToString(Culture) ?? "—"}" +
                $" · {T("Export", "Xuất")} {(info.Export ? T("Yes", "Có") : T("No", "Không"))}" +
                $" · {T("Reviewed sessions", "Phiên đã duyệt")} {info.Total}");
            if (VerifiedSelection != null)
                foreach (var split in info.Sessions)
                {
                    lines.Add($"{captions.SplitNames[split.Split]} · " +
                        (split.Permission == "evaluate" ? T("Evaluate", "Đánh giá") : T("Train", "Huấn luyện")));
                    lines.Add(Counts(split.Windows, split.Measured, split.Labelled));
                    lines.Add($"{captions.Standing} {split.Standing} · {captions.Sitting} {split.Sitting} · " +
                        $"{captions.Walking} {split.Walking} · {captions.Unlabelled} {split.Unlabelled}");
                }
        }
        metadata.Text = string.Join("\r\n", lines);
        comparison.Text = baseline == null ? "" : "A · " + Totals(baseline) + "\r\n" +
            (VerifiedSelection is { } other && other.Selection != baseline.Selection
                ? "B · " + Totals(other)
                : T("Select another verified study.", "Chọn nghiên cứu đã xác minh khác."));
    }
}
