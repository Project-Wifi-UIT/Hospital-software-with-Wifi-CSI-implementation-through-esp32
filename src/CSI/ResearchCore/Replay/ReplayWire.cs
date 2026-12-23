using System.Text.Json;
using static Csi.Research.Wire;

namespace Csi.Research.Replay;

internal static class ReplayWire
{
    internal static string? Validate(JsonElement data, ResearchMode mode)
    {
        if (mode != ResearchMode.Offline || data.GetProperty("consent").ValueKind != JsonValueKind.True)
            return "denied";
        return data.GetPropertyCount() == 6 &&
            ReplayAccess.Digest(data.GetProperty("id").GetString()) &&
            ReplayAccess.Digest(data.GetProperty("version").GetString()) &&
            data.GetProperty("split").GetString() is "train" or "validation" or "test" or "check-v2" &&
            data.GetProperty("offset").GetInt32() is >= 0 and < 4096 &&
            data.GetProperty("limit").GetInt32() is >= 1 and <= 128 ? null : "invalid_request";
    }

    // Also validate abandoned replies in the one transport reader.
    internal static ReplayWindow[] Parse(JsonElement data, JsonElement request, Guid session)
    {
        int offset = request.GetProperty("offset").GetInt32();
        int limit = request.GetProperty("limit").GetInt32();
        int total = data.GetProperty("total").GetInt32();
        var rows = data.GetProperty("windows");
        var split = request.GetProperty("split").GetString();
        Require(data.GetPropertyCount() == 7 && total is >= 18 and <= 4096 && offset < total &&
            data.GetProperty("offset").GetInt32() == offset &&
            data.GetProperty("id").ValueEquals(request.GetProperty("id").GetString()) &&
            data.GetProperty("version").ValueEquals(request.GetProperty("version").GetString()) &&
            data.GetProperty("split").ValueEquals(split) &&
            rows.GetArrayLength() == Math.Min(limit, total - offset));
        foreach (var model in data.GetProperty("models").EnumerateObject())
            Require(split != "train" && (model.Name == "v2" || split != "check-v2" && model.Name == "v1") &&
                    ReplayAccess.Digest(model.Value.GetString()));

        var result = new ReplayWindow[rows.GetArrayLength()];
        long previous = -1;
        for (int i = 0; i < result.Length; i++)
        {
            var row = rows[i];
            var time = row.GetProperty("elapsedUs").GetInt64();
            var actual = row.GetProperty("actual").GetString();
            bool measured = row.GetProperty("measured").GetBoolean();
            var links = row.GetProperty("links");
            Require(row.GetPropertyCount() == 4 && time > previous && time < 90L * 86400 * 1_000_000 &&
                time % 1_000_000 == 0 && (time == 0) == (offset + i == 0) &&
                actual is null or "standing" or "sitting" or "walking" &&
                links.GetArrayLength() <= 2 && measured == (links.GetArrayLength() > 0) &&
                (measured || actual == null));
            previous = time;
            var samples = new LinkSample[links.GetArrayLength()];
            for (int j = 0; j < samples.Length; j++)
            {
                var link = links[j];
                string? from = link.GetProperty("from").GetString(), to = link.GetProperty("to").GetString();
                var packets = link.GetProperty("packets").GetInt32();
                var spread = link.GetProperty("spread").GetDouble();
                var rssi = link.GetProperty("rssiDbm");
                double? dbm = rssi.ValueKind == JsonValueKind.Null ? null : rssi.GetDouble();
                Require(link.GetPropertyCount() == 7 && from is "a" or "b" && to is "a" or "b" && from != to &&
                    (j == 0 || from != samples[0].From) && packets is > 0 and <= 25600 &&
                    double.IsFinite(spread) && spread >= 0 && dbm is null or >= -128 and <= 127 &&
                    link.GetProperty("amplitude").ValueKind == JsonValueKind.Null &&
                    link.GetProperty("phaseRad").ValueKind == JsonValueKind.Null);
                samples[j] = new(from!, to!, null, null, dbm, spread, packets);
            }
            result[i] = new(new(session, time / 1_000_000, time, samples, null, "unavailable", null),
                measured, actual);
        }
        return result;
    }
}
