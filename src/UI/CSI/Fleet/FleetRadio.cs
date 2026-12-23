using Csi.Research.Studio;

namespace HospitalUsers.Forms;

// The acquisition PC sees authenticated radio packets, not server uploads.
// Keep only the last measurements and two counters per receiver on the UI thread.
internal sealed class FleetRadio(TimeProvider clock)
{
    private readonly Dictionary<string, Receiver> receivers = new();
    private Guid session;
    private long lastSequence = -1;

    internal sealed class Receiver
    {
        public long Last;
        public long Packets;
        public double? Rssi;
        public double? Rate;
        public long WindowStart;
        public long WindowPackets;
    }

    internal Receiver? Current(string device) =>
        receivers.TryGetValue(device, out var row) &&
        clock.GetElapsedTime(row.Last) < TimeSpan.FromSeconds(2) ? row : null;

    internal void Add(StudioSignal frame)
    {
        if (frame.Session != session)
        {
            receivers.Clear();
            session = frame.Session;
            lastSequence = -1;
        }
        if (frame.Sequence <= lastSequence) return;
        lastSequence = frame.Sequence;
        foreach (var link in frame.Links)
        {
            if (link.To is not ("esp32s3-01" or "esp32s3-02") || link.Packets <= 0) continue;
            if (!receivers.TryGetValue(link.To, out var row))
                receivers[link.To] = row = new Receiver { WindowStart = frame.ElapsedUs };
            row.Last = clock.GetTimestamp();
            row.Rssi = link.RssiDbm;
            row.Packets += link.Packets;
            // The first batch precedes the first timestamp. Exclude it from the rate.
            if (row.WindowStart == frame.ElapsedUs) continue;
            row.WindowPackets += link.Packets;
            long duration = frame.ElapsedUs - row.WindowStart;
            if (duration < 1_000_000) continue;
            row.Rate = row.WindowPackets * 1_000_000d / duration;
            row.WindowStart = frame.ElapsedUs;
            row.WindowPackets = 0;
        }
    }
}
