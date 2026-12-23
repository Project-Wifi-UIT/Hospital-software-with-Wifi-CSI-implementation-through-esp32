using System.Text.Json;
using static Csi.Research.Wire;

namespace Csi.Research;

internal static class ModelWire
{
    private static bool Digest(string? value) =>
        value is { Length: 64 } && !value.AsSpan().ContainsAnyExcept("0123456789abcdef");

    internal static string? Validate(JsonElement request, ResearchMode mode)
    {
        if (mode != ResearchMode.Offline || !request.GetProperty("consent").GetBoolean()) return "denied";
        var model = request.GetProperty("model").GetString();
        var split = request.GetProperty("split").GetString();
        return Digest(request.GetProperty("id").GetString()) && Digest(request.GetProperty("version").GetString())
            && model is "v1" or "v2" && (split is "validation" or "test" || model == "v2" && split == "check-v2")
            ? null : "invalid_request";
    }

    internal static ModelEvaluation Parse(JsonElement data, JsonElement request)
    {
        string Get(string name) => request.GetProperty(name).GetString()!;
        var selection = new DatasetSelection(Get("id"), Get("version"));
        string model = Get("model"), split = Get("split");
        bool v2 = model == "v2";
        var hash = data.GetProperty("modelHash").GetString();
        var version = v2 ? "s3-spread-2.0" : "knn-34-v1";
        int windows = data.GetProperty("windows").GetInt32();
        var gate = data.GetProperty("postureEnabled");
        bool? enabled = gate.ValueKind == JsonValueKind.Null ? null : gate.GetBoolean();
        var tasks = data.GetProperty("evaluations");
        Require(data.GetPropertyCount() == 10 && data.GetProperty("v").GetInt32() == 1 &&
                data.GetProperty("id").ValueEquals(selection.Id) && Digest(hash) &&
                data.GetProperty("modelVersion").ValueEquals(version) &&
                data.GetProperty("model").ValueEquals(model) && data.GetProperty("split").ValueEquals(split) &&
                data.GetProperty("datasetVersion").ValueEquals(selection.Version) &&
                windows is >= 18 and <= 4096 && enabled.HasValue == v2 &&
                tasks.GetArrayLength() == (enabled == true ? 2 : 1));

        var rows = new List<TaskEvaluation>();
        rows.Add(v2 ? Read(tasks[0], "motion", ["stationary", "moving"])
                    : Read(tasks[0], "activity", ["standing", "sitting", "walking"]));
        if (enabled == true) rows.Add(Read(tasks[1], "posture", ["standing", "sitting"]));
        return new(selection, model, version, hash!, split, windows, enabled, rows.AsReadOnly());

        TaskEvaluation Read(JsonElement row, string task, string[] labels)
        {
            int n = labels.Length;
            var matrix = row.GetProperty("matrix");
            var abstained = row.GetProperty("abstained");
            var history = row.GetProperty("history");
            Require(row.GetPropertyCount() == 9 && row.GetProperty("task").ValueEquals(task) &&
                    row.GetProperty("model").ValueEquals(model) && row.GetProperty("split").ValueEquals(split) &&
                    row.GetProperty("datasetVersion").ValueEquals(selection.Version) &&
                    row.GetProperty("labels").GetArrayLength() == n && matrix.GetArrayLength() == n &&
                    abstained.GetArrayLength() == n && history.GetArrayLength() == windows);

            // Rebuild counts from the entire bounded history. Validate even abandoned
            // replies in the pipe reader before retiring the request slot.
            int excluded = 0;
            int[] misses = new int[n];
            var counts = labels.Select(_ => new int[n]).ToArray();
            var points = new List<ModelPrediction>(windows);
            foreach (var point in history.EnumerateArray())
            {
                long time = point.GetProperty("elapsedUs").GetInt64();
                var actual = point.GetProperty("actual").GetString();
                var state = point.GetProperty("state").GetString();
                int i = Array.IndexOf(labels, actual), j = Array.IndexOf(labels, state);
                Require(point.GetPropertyCount() == 5 && point.GetProperty("task").ValueEquals(task) &&
                        point.GetProperty("model").ValueEquals(model) && time % 1_000_000 == 0 &&
                        (points.Count == 0 ? time == 0 : time > points[^1].ElapsedUs) &&
                        (actual == null || i >= 0) && (j >= 0 || state is "uncertain" or "unavailable") &&
                        (state != "unavailable" || actual == null));
                if (task == "posture")
                {
                    var motion = rows[0].History[points.Count];
                    Require(time == motion.ElapsedUs && (actual != null) == (motion.Actual == "stationary") &&
                            (j < 0 || motion.State == "stationary") &&
                            (state == "unavailable") == (motion.State == "unavailable"));
                }
                if (actual == null) excluded++;
                else if (j < 0) misses[i]++;
                else counts[i][j]++;
                points.Add(new(time, task, model, state!, actual));
            }
            Require(row.GetProperty("excluded").GetInt32() == excluded);
            for (int i = 0; i < n; i++)
            {
                Require(row.GetProperty("labels")[i].ValueEquals(labels[i]) &&
                        matrix[i].GetArrayLength() == n && abstained[i].GetInt32() == misses[i] &&
                        counts[i].Sum() + misses[i] >= (labels[i] == "stationary" ? 12 : 6));
                for (int j = 0; j < n; j++) Require(matrix[i][j].GetInt32() == counts[i][j]);
            }
            return new(task, model, split, selection.Version, Array.AsReadOnly(labels),
                Array.AsReadOnly<IReadOnlyList<int>>(counts.Select(Array.AsReadOnly).ToArray()),
                Array.AsReadOnly(misses), excluded, points.AsReadOnly());
        }
    }
}
