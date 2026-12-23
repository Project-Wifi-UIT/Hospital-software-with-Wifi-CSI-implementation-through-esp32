using System.Text.Json;

namespace Csi.Research;

/// <summary>Explicit opt-in for an existing pilot. No command creates a study.</summary>
public static class StreamCommands
{
    public static Task<BackendReply> StartJournalAsync(this IResearchBackend backend, string study,
        string split, string model, bool consent, CancellationToken ct) =>
        backend.SendAsync("journalStart", JsonSerializer.SerializeToElement(new { study, split, model, consent }), ct);

    public static Task<BackendReply> StartRecordingAsync(this IResearchBackend backend, string study,
        string model, bool consent, bool record, CancellationToken ct) =>
        backend.SendAsync("recordingStart", JsonSerializer.SerializeToElement(new { study, model, consent, record }), ct);

    public static Task<BackendReply> StopStreamAsync(this IResearchBackend backend, CancellationToken ct) =>
        backend.SendAsync("streamStop", null, ct);

    internal static string? Validate(string name, JsonElement data, ResearchMode mode)
    {
        if (mode == ResearchMode.Synthetic) return "denied";
        if (name == "streamStop")
            return data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : "invalid_request";
        var journal = name == "journalStart";
        if (journal != (mode == ResearchMode.Offline)) return "denied";
        try
        {
            if (data.ValueKind != JsonValueKind.Object || data.GetPropertyCount() != 4 ||
                !data.TryGetProperty("study", out var path) || path.GetString() is not { Length: >= 4 and <= 32767 } study ||
                !char.IsAsciiLetter(study[0]) || study[1] != ':' || study[2] is not ('\\' or '/') ||
                study[3..].Split('/', '\\').Any(part => part.Length == 0 || part.EndsWith('.') ||
                    part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                !data.TryGetProperty("model", out var model) || model.GetString() is not ("none" or "v1" or "v2") ||
                !data.TryGetProperty("consent", out var consent) ||
                !data.TryGetProperty(journal ? "split" : "record", out var option) ||
                journal && option.GetString() is not ("train" or "validation" or "test")) return "invalid_request";
            return consent.ValueKind == JsonValueKind.True && (journal || option.ValueKind == JsonValueKind.True)
                ? null : "denied";
        }
        catch (InvalidOperationException) { return "invalid_request"; }
    }

    internal static JsonElement Copy(JsonElement data)
    {
        var study = data.GetProperty("study").GetString();
        var model = data.GetProperty("model").GetString();
        var consent = data.GetProperty("consent").GetBoolean();
        return data.TryGetProperty("split", out var split)
            ? JsonSerializer.SerializeToElement(new { study, model, split = split.GetString(), consent })
            : JsonSerializer.SerializeToElement(new { study, model, consent, record = data.GetProperty("record").GetBoolean() });
    }
}
