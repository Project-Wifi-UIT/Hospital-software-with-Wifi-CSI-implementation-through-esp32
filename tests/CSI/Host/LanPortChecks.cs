using Csi.Research.Studio;
using State = Csi.Research.Studio.LanPort.State;

internal static partial class SwitchChecks
{
    private static async Task CheckLanPortAsync()
    {
        using var resource = typeof(StudioWindow).Assembly.GetManifestResourceStream("LanPort.ps1");
        Check(resource != null, "LAN repair packaged in Studio");
        var events = new List<string>();
        var ui = Environment.CurrentManagedThreadId;
        async Task Test(State initial, bool consent, State result, State after, State expected, string trace)
        {
            events.Clear();
            var actual = await LanPort.CheckAsync(
                () => { events.Add("probe"); return events.Count == 1 ? initial : after; },
                () => { events.Add("ask"); return consent && Environment.CurrentManagedThreadId == ui; },
                () => { events.Add("repair"); return result; }, default);
            Check(actual == expected && string.Join(" ", events) == trace,
                $"LAN {initial}, consent {consent}, repair {result}, verify {after}");
        }
        await Test(State.Available, true, State.Available, State.Available, State.Available, "probe");
        await Test(State.Unavailable, true, State.Available, State.Available, State.Unavailable, "probe");
        await Test(State.Reserved, false, State.Available, State.Available, State.Declined, "probe ask");
        await Test(State.Reserved, true, State.Unavailable, State.Available, State.Unavailable, "probe ask repair");
        await Test(State.Reserved, true, State.RestartFailed, State.Available, State.RestartFailed, "probe ask repair");
        await Test(State.Reserved, true, State.Declined, State.Available, State.Declined, "probe ask repair");
        await Test(State.Reserved, true, State.Available, State.Reserved, State.Unavailable, "probe ask repair probe");
        await Test(State.Reserved, true, State.Available, State.Available, State.Available, "probe ask repair probe");
        await CheckPendingRepairAsync();
        using var cancel = new CancellationTokenSource();
        try
        {
            await LanPort.CheckAsync(() => State.Reserved, () => { cancel.Cancel(); return true; },
                () => throw new Exception("late repair"), cancel.Token);
            throw new Exception("cancellation ignored");
        }
        catch (OperationCanceledException) { Check(true, "closing during prompt prevents elevation"); }
    }

    private static async Task CheckPendingRepairAsync()
    {
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var pending = LanPort.CheckAsync(() => State.Reserved, () => true, () =>
        {
            started.SetResult();
            return release.Wait(TimeSpan.FromSeconds(5)) ? State.Available : State.Unavailable;
        }, cancel.Token);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            cancel.Cancel();
            try { await pending; throw new Exception("closing must release navigation"); }
            catch (OperationCanceledException) { }
            var next = LanPort.CheckAsync(() => State.Available, () => false, () => State.Unavailable, default);
            await Task.Delay(100);
            Check(!next.IsCompleted, "second window waits during WinNAT restoration");
            release.Set();
            Check(await next == State.Available, "check resumes after repair exits");
        }
        finally { release.Set(); }
    }
}
