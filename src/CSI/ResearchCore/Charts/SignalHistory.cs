namespace Csi.Research.Charts;

public readonly record struct Measures(double? Amplitude, double? PhaseRad, double? RssiDbm, double? Spread)
{
    internal static Measures Read(LinkSample link)
    {
        static double? Valid(double? value) => value is double d && double.IsFinite(d) ? d : null;
        return link.Packets <= 0 ? default :
            new(Valid(link.Amplitude), Valid(link.PhaseRad), Valid(link.RssiDbm), Valid(link.Spread));
    }
}

public readonly record struct SignalRow(long Sequence, long ElapsedUs, bool GapBefore,
    Measures Forward, Measures Reverse, double? Threshold);

/// <summary>Single-owner ring. One row per frame keeps every series on the same clock.</summary>
public sealed class SignalHistory
{
    public const int Capacity = 8192; // More than 60 s at 120 Hz.
    private readonly SignalRow[] rows = new SignalRow[Capacity];
    private int first;

    public Guid Session { get; private set; }
    public string? From { get; private set; }
    public string? To { get; private set; }
    public int Count { get; private set; }

    public ref readonly SignalRow this[int index]
    {
        get
        {
            if ((uint)index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            return ref rows[(first + index) % Capacity];
        }
    }

    public void Clear()
    {
        Array.Clear(rows);
        Count = first = 0;
        Session = Guid.Empty;
        From = To = null;
    }

    public SignalHistory Freeze()
    {
        var copy = new SignalHistory { Count = Count, Session = Session, From = From, To = To };
        for (int i = 0; i < Count; ++i) copy.rows[i] = this[i];
        return copy;
    }

    // Pin the pair by identity, never by array position. A different session requires an explicit reset.
    public bool Append(Guid session, long sequence, long elapsedUs, ReadOnlySpan<LinkSample> links,
        double? threshold)
    {
        if (session == Guid.Empty || (Session != Guid.Empty && Session != session) ||
            sequence < 0 || elapsedUs < 0 || links.Length > 2) return false;
        var last = Count == 0 ? default : this[Count - 1];
        if (Count > 0 && (sequence <= last.Sequence || elapsedUs < last.ElapsedUs)) return false;

        string? from = From, to = To;
        Measures forward = default, reverse = default;
        bool hasForward = false, hasReverse = false;
        foreach (var link in links)
        {
            if (link is null || string.IsNullOrWhiteSpace(link.From) || string.IsNullOrWhiteSpace(link.To)
                || link.From == link.To || link.Packets < 0) return false;
            from ??= link.From;
            to ??= link.To;
            if (!hasForward && link.From == from && link.To == to)
            {
                forward = Measures.Read(link);
                hasForward = true;
            }
            else if (!hasReverse && link.From == to && link.To == from)
            {
                reverse = Measures.Read(link);
                hasReverse = true;
            }
            else return false;
        }

        Session = session;
        From = from;
        To = to;
        var row = new SignalRow(sequence, elapsedUs, Count > 0 && sequence - last.Sequence > 1,
            forward, reverse, threshold is double t && double.IsFinite(t) ? t : null);
        rows[(first + Count) % Capacity] = row;
        if (Count == Capacity) first = (first + 1) % Capacity;
        else Count++;
        return true;
    }

    public int LowerBound(long timeUs)
    {
        int lo = 0, hi = Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (this[mid].ElapsedUs < timeUs) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
