using System.Globalization;
using System.Text;

namespace Csi.Research.Studio;

internal sealed class EvaluationReport(StudioLanguage language)
{
    private readonly CultureInfo culture = CultureInfo.GetCultureInfo(
        language == StudioLanguage.Vietnamese ? "vi-VN" : "en-US");

    internal string T(string en, string vi) => language == StudioLanguage.Vietnamese ? vi : en;
    internal string Missing => T("Unavailable", "Không có");
    internal string Label(string? key) => key switch
    {
        "activity" => T("Activity", "Hoạt động"),
        "motion" => T("Motion", "Chuyển động"),
        "posture" => T("Posture", "Tư thế"),
        "standing" => T("Standing", "Đứng"),
        "sitting" => T("Sitting", "Ngồi"),
        "walking" => T("Walking", "Đi bộ"),
        "stationary" => T("Stationary", "Đứng yên"),
        "moving" => T("Moving", "Di chuyển"),
        "uncertain" => T("Uncertain", "Chưa chắc"),
        "validation" => T("Validation · model selection", "Xác thực · chọn mô hình"),
        "test" => T("Test · held out", "Kiểm thử · độc lập"),
        "check-v2" => T("Fresh check · held out", "Kiểm tra mới · độc lập"),
        null => T("Excluded", "Loại trừ"),
        _ => Missing
    };

    internal string Scope(EvaluationAccess scope) =>
        $"{Label(scope.Split)} ({scope.Split})\r\n" +
        $"{T("Dataset", "Bộ dữ liệu")}\r\n{scope.Details.Selection.Id}\r\n" +
        $"{T("Version", "Phiên bản")}\r\n{scope.Details.Selection.Version}";

    internal string Comparison(EvaluationAccess scope, ModelEvaluation? v1, ModelEvaluation? v2)
    {
        var text = new StringBuilder();
        text.AppendLine(T("Different tasks. Scores cannot be ranked across models.",
            "Nhiệm vụ khác nhau. Không xếp hạng điểm giữa các mô hình."));
        if (scope.Split == "check-v2")
            text.AppendLine(T("Fresh check is V2 only.", "Chỉ V2 có kiểm tra mới."));
        else
            text.AppendLine(T("V1 · Activity distinguishes standing, sitting and walking.",
                "V1 · Hoạt động phân biệt đứng, ngồi và đi bộ."));
        text.AppendLine(T("V2 · Motion groups standing and sitting as stationary. Posture covers static actions only.",
            "V2 · Chuyển động gộp đứng và ngồi vào nhóm đứng yên. Tư thế chỉ xét các hoạt động tĩnh."));
        if (v2?.PostureEnabled == false)
            text.AppendLine(T("Posture unavailable · validation gate disabled.",
                "Không có kết quả tư thế · chưa đạt điều kiện xác thực."));
        foreach (var result in new[] { v1, v2 })
        {
            if (result == null) continue;
            text.AppendLine().AppendLine($"{result.Model} · {result.ModelVersion}")
                .AppendLine($"{result.Windows} {T("windows", "cửa sổ")}")
                .AppendLine(string.Join(" / ", result.Evaluations.Select(row => Label(row.Task))))
                .AppendLine("SHA-256").AppendLine(result.ModelHash);
        }
        return text.AppendLine().Append(Scope(scope)).ToString();
    }

    private string Percent(double ratio) => ratio.ToString("P1", culture);
    private string Rate(int count, int total) =>
        $"{(total == 0 ? Missing : Percent((double)count / total))} ({count}/{total})";

    internal string Scores(TaskEvaluation row)
    {
        var text = new StringBuilder();
        var matrix = row.Matrix;
        int n = row.Labels.Count;
        var classes = Enumerable.Range(0, n);
        var actual = classes.Select(i => matrix[i].Sum() + row.Abstained[i]).ToArray();
        int eligible = actual.Sum();
        int correct = classes.Sum(i => matrix[i][i]);
        string balanced = actual.Any(count => count == 0) ? Missing :
            Percent(classes.Average(i => (double)matrix[i][i] / actual[i]));
        text.AppendLine($"{row.Model} · {Label(row.Task)} · {Label(row.Split)}")
            .AppendLine($"{T("Eligible", "Đủ điều kiện")} {eligible} / {row.History.Count}")
            .AppendLine($"{T("Excluded", "Loại trừ")} {row.Excluded}")
            .AppendLine(T("Excluded windows have no actual label for this task.",
                "Cửa sổ bị loại không có nhãn thực tế cho nhiệm vụ này."))
            .AppendLine().AppendLine($"{T("Accuracy", "Độ đúng")} · {Rate(correct, eligible)}")
            .AppendLine($"{T("Abstention rate", "Tỷ lệ từ chối dự đoán")} · {Rate(row.Abstained.Sum(), eligible)}")
            .AppendLine(T("Both use all eligible windows, including abstentions.",
                "Cả hai dùng mọi cửa sổ đủ điều kiện, kể cả khi từ chối dự đoán."))
            .AppendLine($"{T("Balanced accuracy", "Độ đúng cân bằng")} · {balanced}")
            .AppendLine(T("Mean recall across all classes. Every class needs support.",
                "Trung bình độ bao phủ của mọi lớp. Mỗi lớp phải có mẫu thực tế."));
        if (row.Task == "motion")
            text.AppendLine($"{T("False motion rate", "Tỷ lệ báo chuyển động sai")} · {Rate(matrix[0][1], actual[0])}")
                .AppendLine(T("Moving predictions / all actual stationary windows.",
                    "Dự đoán di chuyển / mọi cửa sổ thực tế đứng yên."));

        text.AppendLine().AppendLine(T("Confusion matrix", "Ma trận nhầm lẫn"))
            .AppendLine(T("Rows = actual. Columns = predicted. A = abstained.",
                "Hàng = thực tế. Cột = dự đoán. A = từ chối."));
        foreach (int i in classes) text.AppendLine($"{i + 1} · {Label(row.Labels[i])}");
        // Repeat column keys so wrapped rows stay unambiguous in the narrow rail layout.
        foreach (int i in classes)
        {
            var cells = classes.Select(j => $"{j + 1}={matrix[i][j]}");
            text.AppendLine($"{i + 1} → {string.Join("   ", cells)}   A={row.Abstained[i]}");
        }

        text.AppendLine().AppendLine(T("Per class", "Theo lớp"))
            .AppendLine(T("Precision = correct / predicted. Recall = correct / actual including abstentions. " +
                "F1 = twice correct / (actual + predicted). Zero denominator means unavailable.",
                "Độ chính xác = đúng / dự đoán. Độ bao phủ = đúng / thực tế kể cả từ chối. " +
                "F1 = hai lần số đúng / (thực tế + dự đoán). Mẫu số bằng 0 thì không có kết quả."));
        foreach (int i in classes)
        {
            int hit = matrix[i][i], predicted = matrix.Sum(r => r[i]);
            text.AppendLine().AppendLine(Label(row.Labels[i]))
                .AppendLine($"{T("Precision", "Độ chính xác")} · {Rate(hit, predicted)}")
                .AppendLine($"{T("Recall", "Độ bao phủ")} · {Rate(hit, actual[i])}")
                .AppendLine($"F1 · {Rate(2 * hit, actual[i] + predicted)}");
        }
        return text.ToString();
    }

    internal string History(TaskEvaluation row)
    {
        var text = new StringBuilder();
        text.AppendLine(T("Prediction history", "Lịch sử dự đoán"))
            .AppendLine($"{row.Model} · {Label(row.Task)} · {Label(row.Split)}")
            .AppendLine(T("Elapsed seconds · actual → prediction", "Giây đã qua · thực tế → dự đoán"));
        long previous = -1;
        foreach (var point in row.History)
        {
            long second = point.ElapsedUs / 1_000_000;
            if (second > previous + 1)
                text.AppendLine($"… {T("Gap", "Khoảng trống")} {second - previous - 1} s …");
            text.AppendLine($"{second} s · {Label(point.Actual)} → {Label(point.State)}");
            previous = second;
        }
        return text.ToString();
    }
}
