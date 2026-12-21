using System.Collections.Immutable;
using Csi.Research.Charts;

namespace Csi.Research.Replay;

/// <summary>Validated copy of the plotted fields only. No expansion of sparse time ranges.</summary>
public sealed class ReplayTimeline
{
    private ReplayTimeline(ImmutableArray<ReplayPoint> points, ImmutableArray<ReplayTrack> tracks)
    {
        Points = points;
        Tracks = tracks;
    }

    public ImmutableArray<ReplayPoint> Points { get; }
    public ImmutableArray<ReplayTrack> Tracks { get; }
    public int LastSecond => Points[^1].Second;

    // A negative complement is an insertion point in a gap, never the previous observation.
    public int Find(int second)
    {
        int lo = 0, hi = Points.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (Points[mid].Second < second) lo = mid + 1;
            else hi = mid;
        }
        return lo < Points.Length && Points[lo].Second == second ? lo : ~lo;
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException();
    }

    public static ReplayTimeline Validate(ReplayAccess expected, ReplaySnapshot snapshot, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var details = snapshot.Details;
        Require(expected.Available && snapshot.Access == expected && details.Selection == expected.Selection &&
            details.State == "verified" && details.DaysLeft is >= 1 and <= 90 &&
            details.Sessions.Count is >= 1 and <= 4 && details.Total is >= 1 and <= 4 &&
            details.Sessions.Count <= details.Total && snapshot.Histories.Count is >= 0 and <= 2);
        var split = details.Sessions.Single(s => s.Split == expected.Split);
        Require(split.Permission == (split.Split == "check-v2" ? "evaluate" : "train") &&
            split.Windows is >= 18 and <= 4096 && split.Windows == snapshot.Windows.Count &&
            split.Standing >= 6 && split.Sitting >= 6 && split.Walking >= 6);

        var points = ImmutableArray.CreateBuilder<ReplayPoint>(split.Windows);
        var series = new SignalHistory();
        int measured = 0, standing = 0, sitting = 0, walking = 0;
        for (int i = 0; i < split.Windows; ++i)
        {
            ct.ThrowIfCancellationRequested();
            var window = snapshot.Windows[i];
            var frame = window.Signal;
            Require(frame.Session == expected.Session && frame.Links is { Length: <= 2 } &&
                frame.ElapsedUs is >= 0 and < 90L * 86400 * 1_000_000 && frame.ElapsedUs % 1_000_000 == 0 &&
                (i == 0 ? frame.ElapsedUs == 0 : frame.ElapsedUs > series[i - 1].ElapsedUs) &&
                Finite(frame.Threshold));
            ImmutableArray<LinkSample> links = [.. frame.Links];
            foreach (var link in links)
            {
                Require(Alias(link.From) && Alias(link.To) && Finite(link.Amplitude) &&
                    Finite(link.PhaseRad) && Finite(link.RssiDbm) && Finite(link.Spread) &&
                    (link.Packets > 0 || (link.Amplitude, link.PhaseRad, link.RssiDbm, link.Spread) ==
                        (null, null, null, null)));
            }
            Require(series.Append(frame.Session, frame.Sequence, frame.ElapsedUs, links.AsSpan(), frame.Threshold));
            Require(window.Measured == links.Any(l => l.Packets > 0) && (window.Measured || window.Actual == null));
            if (window.Measured) measured++;
            switch (window.Actual)
            {
                case "standing": standing++; break;
                case "sitting": sitting++; break;
                case "walking": walking++; break;
                case null: break;
                default: throw new InvalidDataException();
            }
            points.Add(new(frame.Sequence, (int)(frame.ElapsedUs / 1_000_000), links,
                frame.Threshold, window.Measured, window.Actual));
        }
        Require((measured, standing, sitting, walking) == (split.Measured, split.Standing, split.Sitting, split.Walking));

        var tracks = ImmutableArray.CreateBuilder<ReplayTrack>();
        var models = new HashSet<string>();
        for (int i = 0; i < snapshot.Histories.Count; ++i)
        {
            var result = snapshot.Histories[i];
            bool v2 = result.Model == "v2";
            Require(result.Selection == expected.Selection && result.Split == expected.Split &&
                result.Split != "train" && (v2 || result.Model == "v1" && result.Split != "check-v2") &&
                models.Add(result.Model) && ReplayAccess.Digest(result.ModelHash) &&
                result.ModelVersion == (v2 ? "s3-spread-2.0" : "knn-34-v1") &&
                result.Windows == points.Count && result.PostureEnabled.HasValue == v2 &&
                result.Evaluations.Count == (result.PostureEnabled == true ? 2 : 1));
            tracks.Add(ReadTrack(result, 0, v2 ? "motion" : "activity", points, null, ct));
            if (result.PostureEnabled == true)
                tracks.Add(ReadTrack(result, 1, "posture", points, tracks[^1], ct));
        }
        expected.Revoked.ThrowIfCancellationRequested();
        return new(points.MoveToImmutable(), tracks.ToImmutable());

        static bool Finite(double? value) => value == null || double.IsFinite(value.Value);
        static bool Alias(string text) => text is { Length: >= 1 and <= 32 } &&
            text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    private static ReplayTrack ReadTrack(ModelEvaluation result, int index, string task,
        ImmutableArray<ReplayPoint>.Builder points, ReplayTrack? motion, CancellationToken ct)
    {
        var row = result.Evaluations[index];
        string[] labels = task switch
        {
            "activity" => ["standing", "sitting", "walking"],
            "motion" => ["stationary", "moving"],
            _ => ["standing", "sitting"]
        };
        int n = labels.Length;
        Require(row.Task == task && row.Model == result.Model && row.Split == result.Split &&
            row.DatasetVersion == result.Selection.Version && row.History.Count == points.Count &&
            row.Labels.Count == n && row.Matrix.Count == n && row.Abstained.Count == n);
        var history = ImmutableArray.CreateBuilder<ModelPrediction>(points.Count);
        int eligible = 0;
        var counts = new int[n, n];
        var abstained = new int[n];
        for (int i = 0; i < points.Count; ++i)
        {
            ct.ThrowIfCancellationRequested();
            var p = points[i];
            var h = row.History[i];
            // Check recorded ground truth only. Predictions always come from the frozen history.
            var actual = (task, p.Actual) switch
            {
                ("motion", "walking") => "moving",
                ("motion", "standing" or "sitting") => "stationary",
                ("posture", "walking") => null,
                _ => p.Actual
            };
            int predicted = Array.IndexOf(labels, h.State);
            Require(h.Model == row.Model && h.Task == task && h.ElapsedUs == p.Second * 1_000_000L &&
                h.Actual == actual && (predicted >= 0 || h.State is "uncertain" or "unavailable") &&
                (h.State == "unavailable") == !p.Measured &&
                (motion == null || predicted < 0 || motion.History[i].State == "stationary"));
            history.Add(h);
            if (actual == null) continue;
            eligible++;
            int a = Array.IndexOf(labels, actual);
            if (predicted < 0) abstained[a]++;
            else counts[a, predicted]++;
        }
        Require(row.Excluded == points.Count - eligible);
        for (int i = 0; i < n; ++i)
        {
            Require(row.Labels[i] == labels[i] && row.Abstained[i] == abstained[i] && row.Matrix[i].Count == n);
            for (int j = 0; j < n; ++j) Require(row.Matrix[i][j] == counts[i, j]);
        }
        return new(row.Model, result.ModelVersion, task, history.MoveToImmutable(), eligible, abstained.Sum());
    }
}
