using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hospital.Csi;

namespace HospitalApi;

internal static class LanReceiver
{
    internal sealed record Entry(string Id, Assessment Sample);
    private sealed record Receipt(string Digest);
    internal static string HistoryKey(string room) => $"csi/lan/history/{room}";

    internal static async Task<IResult> Receive(HttpContext ctx, IConfiguration config, IWorkflowStore store,
        TimeProvider clock)
    {
        var request = ctx.Request;
        var auth = request.Headers.Authorization.ToString();
        var expected = config["CsiLan:TokenSha256"];
        if (expected is not { Length: 64 } || !expected.All(Uri.IsHexDigit) ||
            !auth.StartsWith("Bearer ", StringComparison.Ordinal) || auth.Length is < 39 or > 519 ||
            !auth[7..].All(c => c is >= '!' and <= '~') ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected),
                SHA256.HashData(Encoding.ASCII.GetBytes(auth[7..]))))
            return Results.Unauthorized();
        if (!string.Equals(request.ContentType, "application/fhir+json", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(415);
        if (request.ContentLength is not (> 0 and <= 4096)) return Results.StatusCode(413);
        var ct = ctx.RequestAborted;
        var bytes = new byte[request.ContentLength.Value];
        await request.Body.ReadExactlyAsync(bytes, ct);
        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (request.Headers["Idempotency-Key"].ToString() != digest ||
            Parse(bytes, clock.GetUtcNow()) is not { } parsed)
            return Results.BadRequest();
        var (room, entry) = parsed;
        if (NursingShiftEndpoints.RoomScope(config, room) == null) return Results.StatusCode(403);

        // Reserve an immutable Observation identifier first. A retry after a crash between
        // commits repairs the bounded projection before we acknowledge the FIFO head.
        var accepted = await store.ChangeAsync<Receipt, bool>($"csi/lan/id/{entry.Id}",
            prior => prior == null ? (new(digest), true) : (null, prior.Digest == digest), ct);
        if (!accepted) return Results.Conflict();
        await store.ChangeAsync<List<Entry>, bool>(HistoryKey(room), prior =>
        {
            prior ??= [];
            if (prior.Any(x => x.Id == entry.Id)) return (null, true);
            prior.Add(entry);
            return (prior.OrderByDescending(x => x.Sample.EffectiveUtc).ThenBy(x => x.Id, StringComparer.Ordinal)
                .Take(100).ToList(), true);
        }, ct);
        return Results.NoContent();
    }

    private static (string Room, Entry Entry)? Parse(byte[] bytes, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12, AllowDuplicateProperties = false });
            var entries = doc.RootElement.GetProperty("entry");
            if (entries.GetArrayLength() != 4) return null;
            var room = entries[0].GetProperty("resource").GetProperty("id").GetString();
            var obs = entries[3].GetProperty("resource");
            var id = obs.GetProperty("id").GetString();
            var time = obs.GetProperty("effectiveDateTime").GetString();
            var coding = obs.GetProperty("valueCodeableConcept").GetProperty("coding");
            if (coding.GetArrayLength() != 1) return null;
            var state = coding[0].GetProperty("code").GetString();
            if (room == null || !CsiConsole.Deployment.ContainsKey(room) ||
                id is not { Length: 32 } || !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ||
                state is not ("quiet" or "motion" or "ambiguous" or "offline") ||
                !DateTimeOffset.TryParseExact(time, ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'"],
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ||
                at < DateTimeOffset.UnixEpoch || at > now.AddSeconds(5)) return null;

            // Ticket 05 sends sorted, whitespace-free ASCII. Reconstructing every byte
            // excludes extra fields, mismatched PUT targets, references and free text.
            if (!bytes.AsSpan().SequenceEqual(Canonical(room, id, time!, state))) return null;
            return (room, new(id, new(at, state)));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static byte[] Canonical(string room, string id, string effectiveDateTime, string state)
    {
        static object Put(string url, object resource) => new { request = new { method = "PUT", url }, resource };
        var location = new { reference = "Location/" + room };
        var entries = new List<object>
        {
            Put(location.reference, new { id = room, mode = "instance", name = room, resourceType = "Location", status = "active" })
        };
        foreach (var node in CsiConsole.Deployment[room])
            entries.Add(Put("Device/" + node, new
            {
                id = node, identifier = new[] { new { system = "urn:csi:sensing-node", value = node } },
                location, manufacturer = "Wi-Fi Sensing", modelNumber = CsiConsole.Model(node),
                resourceType = "Device", status = "active"
            }));
        const string display = "Room state assessment";
        entries.Add(Put("Observation/" + id, new
        {
            code = new { coding = new[] { new { code = "room-state", display, system = "urn:csi:observation-code" } }, text = display },
            effectiveDateTime, focus = new[] { location }, id, resourceType = "Observation", status = "final",
            subject = location,
            valueCodeableConcept = new { coding = new[] { new { code = state, system = "urn:csi:room-state" } } }
        }));
        return JsonSerializer.SerializeToUtf8Bytes(new { entry = entries, resourceType = "Bundle", type = "transaction" });
    }
}
