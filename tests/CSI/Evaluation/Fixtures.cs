using Csi.Research;
using Csi.Research.Studio;

internal sealed class Fake : IEvaluationSource, IDisposable
{
    internal readonly CancellationTokenSource Lifetime = new();
    internal int Calls;
    internal CancellationToken Sent;
    internal bool Enabled = true;
    internal Func<ModelEvaluation, Task<ModelEvaluation>> Reply = Task.FromResult;

    public EvaluationAccess Access { get; set; }

    internal Fake(string split = "test", int windows = 20)
    {
        Access = new(ResearchMode.Offline, Guid.NewGuid(),
            new DatasetInfo(new(new string('a', 64), new string('b', 64)), "verified", 30, false, 4,
                [new(split, split == "check-v2" ? "evaluate" : "train", windows, windows - 1, 6, 6, 6)]),
            split, Lifetime.Token);
    }

    public Task<ModelEvaluation> EvaluateAsync(EvaluationAccess expected, string model, bool consent, CancellationToken ct)
    {
        Calls++;
        Sent = ct;
        if (!consent || expected != Access || !Access.Available || ct.IsCancellationRequested ||
            (Access.Split == "check-v2" && model != "v2"))
            throw new InvalidOperationException();
        bool v2 = model == "v2";
        var selection = Access.Details.Selection;
        int windows = Access.Details.Sessions.Single().Windows;
        List<TaskEvaluation> tasks = [];
        if (!v2) tasks.Add(Build("activity", ["standing", "sitting", "walking"]));
        else
        {
            tasks.Add(Build("motion", ["stationary", "moving"]));
            if (Enabled) tasks.Add(Build("posture", ["standing", "sitting"]));
        }
        return Reply(new(selection, model, v2 ? "s3-spread-2.0" : "knn-34-v1",
            new string(v2 ? 'd' : 'c', 64), Access.Split, windows, v2 ? Enabled : null, tasks));

        TaskEvaluation Build(string task, string[] labels)
        {
            List<ModelPrediction> history = [];
            int[][] counts = labels.Select(_ => new int[labels.Length]).ToArray();
            int[] abstain = new int[labels.Length];
            int excluded = 0;
            for (int i = 0; i < windows; i++)
            {
                int actual = task switch
                {
                    "motion" => i < 12 ? 0 : 1,
                    "posture" => i < 12 ? i / 6 : -1,
                    _ => i / 6
                };
                if (i >= 18) actual = -1;
                int predicted = task switch
                {
                    "motion" => i switch { 0 or 12 => -1, 1 => 1, 13 => 0, _ => actual },
                    "posture" => i is 0 or 1 ? -1 : actual,
                    _ => i < 6 ? 0 : -1
                };
                string state = i == 18 ? "unavailable" : predicted < 0 ? "uncertain" : labels[predicted];
                history.Add(new((i < 9 ? i : i + 4L) * 1_000_000L, task, model, state,
                    actual < 0 ? null : labels[actual]));
                if (actual < 0) excluded++;
                else if (predicted < 0) abstain[actual]++;
                else counts[actual][predicted]++;
            }
            return new(task, model, Access.Split, selection.Version, labels, counts, abstain, excluded, history);
        }
    }

    public void Dispose() => Lifetime.Dispose();
}
