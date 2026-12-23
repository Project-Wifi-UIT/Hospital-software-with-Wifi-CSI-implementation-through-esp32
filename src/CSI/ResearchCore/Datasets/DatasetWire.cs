using System.Text.Json;
using static Csi.Research.Wire;

namespace Csi.Research;

internal static class DatasetWire
{
    private static readonly string[] Splits = ["train", "validation", "test", "check-v2"];
    private static bool Token(string? s) =>
        s is { Length: 64 } && !s.AsSpan().ContainsAnyExcept("0123456789abcdef");

    // Only DatasetSession creates these exact, owned request objects.
    internal static string? Validate(string command, JsonElement data, ResearchMode mode)
    {
        if (mode != ResearchMode.Offline) return "denied";
        bool list = command == "datasetList";
        if (!list && (!Token(data.GetProperty("id").GetString()) ||
                      !Token(data.GetProperty("version").GetString()))) return "invalid_request";
        if (!list && command != "datasetDetails")
            return data.GetProperty("confirm").GetString() ==
                (command == "datasetExport" ? "EXPORT_SUMMARY" : "DELETE_STUDY") ? null : "denied";
        int offset = data.GetProperty("offset").GetInt32(), limit = data.GetProperty("limit").GetInt32();
        return offset >= 0 && offset < (list ? 256 : 4) && limit > 0 && limit <= (list ? 8 : 4)
            ? null : "invalid_request";
    }

    internal static DatasetPage Parse(string command, JsonElement data, JsonElement request)
    {
        int offset = request.GetProperty("offset").GetInt32(), limit = request.GetProperty("limit").GetInt32();
        int total = data.GetProperty("total").GetInt32();
        if (command == "datasetDetails")
        {
            var info = Item(data, offset, limit);
            Require(info.Selection.Id == request.GetProperty("id").GetString() &&
                    info.Selection.Version == request.GetProperty("version").GetString());
            return new(1, [info]);
        }
        var items = data.GetProperty("items");
        Require(data.GetPropertyCount() == 2 && total is >= 0 and <= 256 &&
                items.GetArrayLength() == Math.Clamp(total - offset, 0, limit));
        var page = items.EnumerateArray().Select(i => Item(i)).ToArray();
        Require(page.DistinctBy(i => i.Selection.Id).Count() == page.Length);
        return new(total, page);
    }

    private static DatasetInfo Item(JsonElement item, int offset = 0, int? limit = null)
    {
        Require(item.GetPropertyCount() == (limit.HasValue ? 7 : 6));
        var id = item.GetProperty("id").GetString();
        var version = item.GetProperty("version").GetString();
        var state = item.GetProperty("state").GetString();
        var days = item.GetProperty("daysLeft");
        int? left = days.ValueKind == JsonValueKind.Null ? null : days.GetInt32();
        bool export = item.GetProperty("export").GetBoolean();
        var rows = item.GetProperty("sessions");
        int total = limit.HasValue ? item.GetProperty("total").GetInt32() : rows.GetArrayLength();
        Require(Token(id) && Token(version) && total is >= 0 and <= 4 &&
                rows.GetArrayLength() == Math.Clamp(total - offset, 0, limit ?? 4) &&
                (state == "verified" ? total > 0 : total == 0 && !export));
        Require(state switch
        {
            "verified" or "unreviewed" => left is >= 1 and <= 90,
            "expired" => left == 0,
            "denied" or "withdrawn" => left == null,
            _ => false
        });
        var sessions = new List<DatasetSplit>();
        foreach (var row in rows.EnumerateArray())
        {
            var split = Splits[offset++];
            var permission = split == "check-v2" ? "evaluate" : "train";
            Require(row.GetPropertyCount() == 7 && row.GetProperty("split").GetString() == split &&
                    row.GetProperty("permission").GetString() == permission);
            int Count(string name)
            {
                int n = row.GetProperty(name).GetInt32();
                Require(n is >= 6 and <= 4096);
                return n;
            }
            var value = new DatasetSplit(split, permission, Count("windows"), Count("measured"),
                Count("standing"), Count("sitting"), Count("walking"));
            Require(value.Labelled <= value.Measured && value.Measured <= value.Windows);
            sessions.Add(value);
        }
        return new(new(id!, version!), state!, left, export, total, sessions.AsReadOnly());
    }
}
