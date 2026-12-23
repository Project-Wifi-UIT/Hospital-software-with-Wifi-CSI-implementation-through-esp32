using Csi.Research;
using Csi.Research.Replay;

internal sealed class Synthetic : IReplaySource, IDisposable
{
    public readonly CancellationTokenSource Revocation = new();
    public ReplayAccess Access { get; set; }
    public ReplaySnapshot Snapshot { get; set; }
    public TaskCompletionSource<ReplaySnapshot>? Delayed;
    public int Calls;
    public CancellationToken LastToken;

    public Synthetic(int count = 20)
    {
        Access = new(ResearchMode.Offline, Guid.NewGuid(), new(new('a', 64), new('b', 64)), "test", Revocation.Token);
        DatasetSplit split = new("test", "train", count, count - 1, 6, 6, 6);
        DatasetInfo details = new(Access.Selection, "verified", 1, false, 3, [split]);
        ReplayWindow[] windows = new ReplayWindow[count];
        for (int i = 0; i < count; ++i)
        {
            string? actual = i switch { < 6 => "standing", < 12 => "sitting", < 18 => "walking", _ => null };
            LinkSample[] links = i == 18 ? [] : [
                new("A", "B", i, null, -55, 0.01, 10),
                new("B", "A", i + 1, 0.1, -54, null, 9)];
            windows[i] = new(new(Access.Session, i, Time(i), links, null, "unavailable", null), i != 18, actual);
        }
        ModelEvaluation History(string model)
        {
            bool v2 = model == "v2";
            TaskEvaluation Row(string task, string[] labels, int[][] counts, int[] misses, int excluded)
            {
                ModelPrediction[] history = new ModelPrediction[count];
                for (int i = 0; i < count; ++i)
                {
                    string? actual = task switch
                    {
                        "motion" => i < 12 ? "stationary" : i < 18 ? "moving" : null,
                        "posture" when i >= 12 => null,
                        _ => windows[i].Actual
                    };
                    string state = i switch
                    {
                        18 => "unavailable",
                        // Frozen predictions. A gap resets both stages, while changing
                        // static poses leaves motion confirmed but resets posture.
                        0 => "uncertain",
                        2 or 12 when v2 => "uncertain",
                        6 when task == "posture" => "uncertain",
                        < 6 when task != "motion" => "standing",
                        < 12 when task != "motion" => "sitting",
                        < 12 => "stationary",
                        < 18 when !v2 => "walking",
                        < 18 when task == "motion" => "moving",
                        _ => "uncertain"
                    };
                    history[i] = new(Time(i), task, model, state, actual);
                }
                return new(task, model, "test", Access.Selection.Version, labels, counts, misses, excluded, history);
            }
            return new(Access.Selection, model, v2 ? "s3-spread-2.0" : "knn-34-v1", new('c', 64),
                "test", count, v2 ? true : null, v2 ? [
                    Row("motion", ["stationary", "moving"], [[10, 0], [0, 5]], [2, 1], count - 18),
                    Row("posture", ["standing", "sitting"], [[4, 0], [0, 5]], [2, 1], count - 12)
                ] : [Row("activity", ["standing", "sitting", "walking"],
                    [[5, 0, 0], [0, 6, 0], [0, 0, 6]], [1, 0, 0], count - 18)]);
        }
        Snapshot = new(Access, details, windows, [History("v1"), History("v2")]);
    }

    private static long Time(int i) => (i < 2 ? i : i + 2) * 1_000_000L;

    public Task<ReplaySnapshot> OpenAsync(ReplayAccess expected, bool consent, CancellationToken lifetime)
    {
        if (!consent || expected != Access || !expected.Available) throw new InvalidOperationException();
        Calls++;
        LastToken = lifetime;
        return Delayed?.Task ?? Task.FromResult(Snapshot);
    }

    public void Dispose() => Revocation.Dispose();
}
