namespace Csi.Research.Charts;

/// <summary>One viewport for all lanes. Panning holds a time position until it rolls out of history.</summary>
public sealed class ChartWindow
{
    private const long Second = 1_000_000;
    private SignalHistory? frozen;
    private long? heldEnd;

    public SignalHistory Incoming { get; } = new();
    public SignalHistory Display => frozen ?? Incoming;
    public bool Paused => frozen != null;
    public bool Following => heldEnd == null;
    public long WidthUs { get; private set; } = 10 * Second;
    private long Latest => Display.Count == 0 ? 0 : Display[Display.Count - 1].ElapsedUs;
    private long Right => Math.Max(WidthUs, Latest);
    private long Left => Display.Count == 0 ? 0 : Math.Min(Display[0].ElapsedUs, Right - WidthUs);
    public long EndUs => Math.Clamp(heldEnd ?? Right, Left + WidthUs, Right);
    public long StartUs => EndUs - WidthUs;

    public void Reset()
    {
        Incoming.Clear();
        frozen = null;
        Follow();
    }

    public void TogglePause() => frozen = Paused ? null : Incoming.Freeze();
    public void Follow() => heldEnd = null;

    public void SelectSeconds(int seconds)
    {
        WidthUs = Math.Clamp(seconds, 1, 60) * Second;
        Follow();
    }

    public void Pan(double fraction)
    {
        if (!double.IsFinite(fraction) || fraction == 0) return;
        MoveEnd(Math.Clamp(fraction, -1, 1) * WidthUs, EndUs);
    }

    public void Zoom(bool closer, double anchor = 1)
    {
        if (!double.IsFinite(anchor)) return;
        long end = EndUs, previous = WidthUs;
        WidthUs = Math.Clamp(closer ? previous / 2 : previous * 2, Second, 60 * Second);
        if (previous != WidthUs && !(Following && anchor >= 1))
            MoveEnd((WidthUs - previous) * (1 - Math.Clamp(anchor, 0, 1)), end);
    }

    private void MoveEnd(double offset, long end)
    {
        long delta = Math.Clamp((long)Math.Round(offset), Left + WidthUs - end, Right - end);
        heldEnd = end + delta == Right ? null : end + delta;
    }
}
