using System.Text.Json;
using Hospital.Csi;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

// One atomic result for one appointment. All deadlines are relative to the
// beginning of discovery, including the time spent reading other rooms.
internal sealed record ConsoleSnapshot(ConsoleAccess Access, long Started, TimeSpan Lifetime,
    RoomSummary[] Rooms, FleetSummary? Fleet)
{
    internal static readonly TimeSpan FleetLimit = TimeSpan.FromSeconds(30);

    internal static bool SameScope(ConsoleAccess a, ConsoleAccess b) =>
        a.Appointment == b.Appointment && a.Fleet == b.Fleet && a.Manage == b.Manage &&
        a.Role == b.Role && a.Scope == b.Scope && a.Rooms.SequenceEqual(b.Rooms);

    internal static async Task<ConsoleSnapshot> ReadAsync(HospitalApiClient api, ConsoleAccess access,
        TimeProvider clock, long started, CancellationToken ct, Action<TimeSpan>? onShorterWindow = null)
    {
        ct.ThrowIfCancellationRequested();
        if (access.Rooms.Length == 0)
            return new(access, started, FleetLimit, [], null);

        if (access.Fleet)
        {
            if (clock.GetElapsedTime(started) >= FleetLimit) throw new DisplayExpiredException();
            var fleet = await api.ConsoleRequestAsync<FleetSummary>(access.Appointment, "api/admin/devices/fleet", ct);
            ct.ThrowIfCancellationRequested();
            var devices = new HashSet<string>(StringComparer.Ordinal);
            if (fleet?.Nodes is null || fleet.ServerUtc == default ||
                fleet.Nodes.Any(n => n is null || !HospitalApiClient.ValidConsoleSegment(n.Device) ||
                    !devices.Add(n.Device) || n.Room != null && !access.Rooms.Contains(n.Room)))
                throw new JsonException();
            return new(access, started, FleetLimit, [], fleet);
        }

        var rooms = new List<RoomSummary>();
        var lifetime = TimeSpan.MaxValue;
        foreach (string name in access.Rooms)
        {
            var room = await api.ConsoleRequestAsync<RoomSummary>(access.Appointment,
                $"api/csi/rooms/{Uri.EscapeDataString(name)}?summary=true&limit=20", ct);
            ct.ThrowIfCancellationRequested();
            if (room?.Room != name || room.History is null || room.FromUtc == default ||
                room.FromUtc > room.ServerUtc || room.UntilUtc <= room.ServerUtc ||
                room.History.Any(a => a is null || a.EffectiveUtc < room.FromUtc || a.EffectiveUtc > room.ServerUtc))
                throw new JsonException();
            var remaining = room.UntilUtc - room.ServerUtc;
            if (remaining < lifetime)
            {
                lifetime = remaining;
                // Publish limits, never partial data. A later room can stall
                // past a newly announced handover for an already visible room.
                onShorterWindow?.Invoke(lifetime);
            }
            if (clock.GetElapsedTime(started) >= lifetime) throw new DisplayExpiredException();
            rooms.Add(room with { History = room.History.OrderByDescending(a => a.EffectiveUtc).Take(20).ToArray() });
        }
        return new(access, started, lifetime, rooms.ToArray(), null);
    }
}

internal sealed class DisplayExpiredException : Exception;
