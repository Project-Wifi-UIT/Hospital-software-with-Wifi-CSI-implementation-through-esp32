using System.Buffers.Binary;
using System.Text.Json;

namespace Csi.Research;

public sealed class BackendException(string code) : IOException(code)
{
    public string Code { get; } = code;
}

internal static class Wire
{
    internal const int Limit = 1 << 20;
    internal static BackendReply Error(string code) => new(false, code, null);
    internal static BackendReply Success(object? data = null) =>
        new(true, "ok", data is null ? null : JsonSerializer.SerializeToElement(data));

    internal static void Require(bool valid)
    {
        if (!valid) throw new BackendException("protocol_error");
    }

    private static void Fields(JsonElement value, params ReadOnlySpan<string> keys)
    {
        Require(value.ValueKind == JsonValueKind.Object && value.GetPropertyCount() == keys.Length);
        foreach (var key in keys) Require(value.TryGetProperty(key, out _));
    }

    internal static string? ValidateCommand(string command, JsonElement? payload, ResearchMode mode)
    {
        var data = payload.GetValueOrDefault();
        if (command == "replayWindows") return Replay.ReplayWire.Validate(data, mode);
        if (command == "modelEvaluate") return ModelWire.Validate(data, mode);
        if (command == "datasetDrain")
            return mode != ResearchMode.Offline ? "denied" : payload.HasValue ? "invalid_request" : null;
        if (command is "datasetList" or "datasetDetails" or "datasetExport" or "datasetWithdraw")
            return DatasetWire.Validate(command, data, mode);
        // Calibration payloads are generated exclusively by CalibrationSession.
        if (command is "calibrationStart" or "calibrationStatus" or "calibrationCancel" or "calibrationApprove")
        {
            if (mode != ResearchMode.Live) return "denied";
            if (!data.TryGetProperty("round", out var id) || id.GetGuid().Version != 4)
                return "invalid_request";
            if (command != "calibrationStart") return null;
            if (data.GetProperty("split").GetString() is not ("train" or "validation" or "test" or "check-v2"))
                return "invalid_request";
            var study = data.GetProperty("study").GetString();
            return StreamCommands.Validate("recordingStart",
                JsonSerializer.SerializeToElement(new { study, model = "none", consent = true, record = true }), mode);
        }
        if (command is "previewStart" or "previewStop")
        {
            if (mode != ResearchMode.Live) return "denied";
            if (command == "previewStop")
                return !payload.HasValue || data.ValueKind == JsonValueKind.Null ? null : "invalid_request";
            if (data.ValueKind != JsonValueKind.Object || data.GetPropertyCount() != 3 ||
                !data.TryGetProperty("consent", out var consent) ||
                !data.TryGetProperty("camera", out var camera) || !camera.ValueEquals("hp") ||
                !data.TryGetProperty("pipe", out var pipe) || pipe.GetString() is not { Length: 44 } name ||
                !name.StartsWith("csi-preview-", StringComparison.Ordinal) ||
                name.AsSpan(12).ContainsAnyExcept("0123456789abcdef")) return "invalid_request";
            return consent.ValueKind == JsonValueKind.True ? null : "denied";
        }
        if (payload.HasValue && data.ValueKind == JsonValueKind.Undefined && command == "streamStop")
            return "invalid_request";
        if (command is "journalStart" or "recordingStart" or "streamStop")
            return StreamCommands.Validate(command, data, mode);
        if (command is "health" or "stop")
            return !payload.HasValue || data.ValueKind == JsonValueKind.Null ? null : "invalid_request";
        if (command is not ("cancel" or "syntheticStart")) return "unsupported";
        if (command == "syntheticStart" && mode != ResearchMode.Synthetic) return "denied";
        if (data.ValueKind != JsonValueKind.Object || data.GetPropertyCount() != 1 ||
            !data.TryGetProperty(command == "cancel" ? "id" : "hz", out var number) ||
            number.ValueKind != JsonValueKind.Number || !number.TryGetInt64(out var n) || n <= 0 ||
            command == "syntheticStart" && n > 120) return "invalid_request";
        return null;
    }

    internal static byte[] Request(Guid session, long id, string name, JsonElement? data)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new { v = 1, session, kind = "request", id, name, data });
        Require(body.Length <= Limit);
        var bytes = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, body.Length);
        body.CopyTo(bytes, 4);
        return bytes;
    }

    internal static async Task<JsonElement> ReceiveAsync(Stream pipe, CancellationToken ct)
    {
        var prefix = new byte[4];
        if (await pipe.ReadAsync(prefix.AsMemory(0, 1), ct).ConfigureAwait(false) == 0)
            throw new BackendException("unavailable");
        try
        {
            await pipe.ReadExactlyAsync(prefix.AsMemory(1), ct).ConfigureAwait(false);
            var count = BinaryPrimitives.ReadInt32LittleEndian(prefix);
            Require(count is > 0 and <= Limit);
            var body = new byte[count];
            await pipe.ReadExactlyAsync(body, ct).ConfigureAwait(false);
            using var json = JsonDocument.Parse(body, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 });
            return json.RootElement.Clone();
        }
        catch (Exception e) when (e is JsonException or EndOfStreamException)
        {
            throw new BackendException("protocol_error");
        }
    }

    private static bool Matches(JsonElement data, Guid session) =>
        data.GetProperty("session").GetString() is { Length: 36 } text &&
        Guid.TryParseExact(text, "D", out var id) && id == session;

    internal static (long Id, string Name, JsonElement Data) Envelope(JsonElement message, Guid session)
    {
        var id = message.GetProperty("id").GetInt64();
        var name = message.GetProperty("name").GetString();
        var kind = message.GetProperty("kind").GetString();
        Require(message.GetProperty("v").GetInt32() == 1 && Matches(message, session) && name != null);
        if (id == 0)
        {
            Fields(message, "v", "session", "id", "kind", "name", "data");
            Require(kind == "event" && name == "signal");
        }
        else
        {
            Fields(message, "v", "session", "id", "kind", "name", "data", "ok", "code");
            Require(id > 0 && kind == "reply");
        }
        return (id, name!, message.GetProperty("data"));
    }

    internal static BackendReply Reply(JsonElement message, string name, JsonElement data,
        JsonElement? request, string mode, long dropped, out ModelEvaluation? evaluation)
    {
        evaluation = null;
        var code = message.GetProperty("code").GetString();
        if (!message.GetProperty("ok").GetBoolean())
        {
            Require(data.ValueKind == JsonValueKind.Null && code is "invalid_request" or "unsupported" or "busy"
                or "denied" or "study_busy" or "expired" or "withdrawn" or "unavailable" or "cancelled"
                or "already_done" or "timeout" or "protocol_error" or "internal_error");
            if (code == "protocol_error") throw new BackendException(code);
            return Error(code!);
        }
        Require(code == "ok");
        switch (name)
        {
            case "replayWindows":
                Replay.ReplayWire.Parse(data, request!.Value, message.GetProperty("session").GetGuid());
                break;
            case "modelEvaluate":
                evaluation = ModelWire.Parse(data, request!.Value);
                break;
            case "datasetList":
            case "datasetDetails":
                DatasetWire.Parse(name, data, request!.Value);
                break;
            case "calibrationStart":
                Fields(data, "round");
                Require(data.GetProperty("round").GetGuid() == request!.Value.GetProperty("round").GetGuid());
                break;
            case "calibrationStatus":
                Require(CalibrationStatus.Parse(data).Round == request!.Value.GetProperty("round").GetGuid());
                break;
            case "hello":
                Fields(data, "mode");
                Require(data.GetProperty("mode").GetString() == mode);
                break;
            case "health":
                Fields(data, "mode", "collector", "camera", "dropped");
                var collector = data.GetProperty("collector").GetString();
                var camera = data.GetProperty("camera").GetString();
                var remote = data.GetProperty("dropped").GetInt64();
                Require(data.GetProperty("mode").GetString() == mode && remote >= 0
                    && collector is "idle" or "active" or "unavailable" && camera is "off" or "running" or "unavailable");
                return Success(new { mode, collector, camera, dropped = checked(remote + dropped) });
            case "syntheticStart":
                Fields(data, "hz");
                Require(data.GetProperty("hz").GetInt32() == request!.Value.GetProperty("hz").GetInt32());
                break;
            case "journalStart":
            case "recordingStart":
            case "streamStop":
            case "datasetDrain":
                Require(data.ValueKind == JsonValueKind.Null);
                return Success();
            default:
                Require(data.ValueKind == JsonValueKind.Null);
                return Success();
        }
        return new(true, "ok", data);
    }

    private static string Text(JsonElement data, string key)
    {
        var text = data.GetProperty(key).GetString();
        Require(!string.IsNullOrWhiteSpace(text));
        return text!;
    }

    private static double? Unit(JsonElement data, string key)
    {
        var value = data.GetProperty(key);
        if (value.ValueKind == JsonValueKind.Null) return null;
        var number = value.GetDouble();
        Require(double.IsFinite(number));
        return number;
    }

    internal static SignalFrame Signal(JsonElement data, Guid session, long sequence, long elapsed)
    {
        Fields(data, "session", "sequence", "elapsedUs", "links", "threshold", "state", "model");
        var next = data.GetProperty("sequence").GetInt64();
        var time = data.GetProperty("elapsedUs").GetInt64();
        var links = data.GetProperty("links");
        Require(Matches(data, session) && next > sequence && time >= 0 && time >= elapsed && links.GetArrayLength() <= 2);
        var samples = new LinkSample[links.GetArrayLength()];
        for (var i = 0; i < samples.Length; i++)
        {
            var link = links[i];
            Fields(link, "from", "to", "amplitude", "phaseRad", "rssiDbm", "spread", "packets");
            var packets = link.GetProperty("packets").GetInt32();
            Require(packets >= 0);
            samples[i] = new(Text(link, "from"), Text(link, "to"), Unit(link, "amplitude"),
                Unit(link, "phaseRad"), Unit(link, "rssiDbm"), Unit(link, "spread"), packets);
        }
        return new(session, next, time, samples, Unit(data, "threshold"), Text(data, "state"), data.GetProperty("model").GetString());
    }
}
