using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Csi.Research;

namespace Csi.Research.Checks;

internal sealed class FixtureException(string message) : Exception(message);

internal sealed record AssessmentDto(DateTimeOffset EffectiveUtc, string State);
internal sealed record RoomSummaryDto(string Room, DateTimeOffset FromUtc, DateTimeOffset UntilUtc,
    DateTimeOffset ServerUtc, AssessmentDto[] History);
internal sealed record NodeHealthDto(string Device, string Model, string? Room, bool Retired, long Uploads,
    long Errors, DateTimeOffset? SeenUtc, double? RateHz, bool Pending);
internal sealed record FleetSummaryDto(DateTimeOffset ServerUtc, NodeHealthDto[] Nodes);
internal sealed record DenialDto(int Status, string Scope);
internal sealed record PredictionDto(long ElapsedUs, string Task, string Model, string State, string? Actual);
internal sealed record CameraDto(string Status, string Backend, double PreviewFps, double ScoreHz, long Dropped);
internal sealed record CalibrationDto(string Stage, int Attempt, double? Quality, bool Approved);
internal sealed record EvaluationDto(string Task, string Model, string Split, string DatasetVersion, string[] Labels,
    long[][] Matrix, long[] Abstained);

internal sealed record FixtureDocument(int V, bool Synthetic, RoomSummaryDto[] Rooms, FleetSummaryDto[] Fleets,
    DenialDto[] Denials, SignalFrame[] Signals, PredictionDto[] Predictions, CameraDto[] Cameras,
    CalibrationDto[] Calibrations, EvaluationDto[] Evaluations);

internal sealed class UtcZConverter : JsonConverter<DateTimeOffset>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString() ?? throw new JsonException("Expected UTC timestamp string.");
        if (!FixtureValidator.TryParseUtc(text, out var value)) throw new JsonException($"Invalid UTC timestamp '{text}'.");
        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture));
}

internal static class FixtureSerializer
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            NumberHandling = JsonNumberHandling.Strict,
            WriteIndented = false
        };
        options.Converters.Add(new UtcZConverter());
        return options;
    }

    public static FixtureDocument Deserialize(string json) =>
        JsonSerializer.Deserialize<FixtureDocument>(json, Options)
        ?? throw new FixtureException("Fixture document deserialized to null.");

    public static string Serialize(FixtureDocument document) => JsonSerializer.Serialize(document, Options);
}

internal static partial class FixtureValidator
{
    public const int SupportedVersion = 1;
    private const int MaxLinks = 2;

    private static readonly string[] RootFields =
    [
        "v", "synthetic", "rooms", "fleets", "denials", "signals", "predictions", "cameras", "calibrations",
        "evaluations"
    ];
    private static readonly string[] RoomFields = ["room", "fromUtc", "untilUtc", "serverUtc", "history"];
    private static readonly string[] AssessmentFields = ["effectiveUtc", "state"];
    private static readonly string[] FleetFields = ["serverUtc", "nodes"];
    private static readonly string[] NodeFields =
    [
        "device", "model", "room", "retired", "uploads", "errors", "seenUtc", "rateHz", "pending"
    ];
    private static readonly string[] DenialFields = ["status", "scope"];
    private static readonly string[] SignalFields =
    [
        "session", "sequence", "elapsedUs", "links", "threshold", "state", "model"
    ];
    private static readonly string[] LinkFields =
    [
        "from", "to", "amplitude", "phaseRad", "rssiDbm", "spread", "packets"
    ];
    private static readonly string[] PredictionFields = ["elapsedUs", "task", "model", "state", "actual"];
    private static readonly string[] CameraFields = ["status", "backend", "previewFps", "scoreHz", "dropped"];
    private static readonly string[] CalibrationFields = ["stage", "attempt", "quality", "approved"];
    private static readonly string[] EvaluationFields =
    [
        "task", "model", "split", "datasetVersion", "labels", "matrix", "abstained"
    ];

    private static readonly string[] RoomStates = ["quiet", "motion", "ambiguous", "offline"];
    private static readonly string[] Tasks = ["activity", "motion", "posture"];
    private static readonly string[] ActivityLabels = ["walking", "sitting"];
    private static readonly string[] MotionLabels = ["stationary", "moving"];
    private static readonly string[] PostureLabels = ["standing", "sitting"];
    private static readonly Dictionary<string, string> ExpectedTaskModels = new(StringComparer.Ordinal)
    {
        ["activity"] = "v1",
        ["motion"] = "v2",
        ["posture"] = "v2"
    };
    private static readonly string[] CameraStatuses = ["off", "running", "denied", "stalled"];
    private static readonly string[] CameraBackends = ["cpu", "cuda", "none"];
    private static readonly string[] CalibrationStages = ["empty", "standing", "sitting", "walking"];

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?Z$", RegexOptions.CultureInvariant)]
    private static partial Regex UtcPattern();

    public static JsonDocument ParseStrict(string json)
    {
        try
        {
            return JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 32
            });
        }
        catch (JsonException ex)
        {
            throw new FixtureException($"Malformed JSON: {ex.Message}");
        }
    }

    public static void ValidateJson(string json)
    {
        using var document = ParseStrict(json);
        ValidateRoot(document.RootElement);
    }

    public static void ValidateRoot(JsonElement root)
    {
        RequireObject(root, "$", RootFields);
        var version = RequireInt64(root, "v", "$");
        if (version != SupportedVersion) throw new FixtureException($"$.v: expected {SupportedVersion}, got {version}.");
        var synthetic = RequireBool(root, "synthetic", "$");
        if (!synthetic) throw new FixtureException("$.synthetic: non-synthetic fixture rejected.");

        ValidateArray(root, "rooms", "$", ValidateRoom);
        ValidateArray(root, "fleets", "$", ValidateFleet);
        ValidateArray(root, "denials", "$", ValidateDenial);
        var signalOrder = new Dictionary<Guid, (long Sequence, long ElapsedUs)>();
        ValidateArray(root, "signals", "$", (element, path) => ValidateSignal(element, path, signalOrder));
        ValidateArray(root, "predictions", "$", ValidatePrediction);
        ValidateArray(root, "cameras", "$", ValidateCamera);
        ValidateArray(root, "calibrations", "$", ValidateCalibration);
        var evaluationLabels = new Dictionary<string, string>(StringComparer.Ordinal);
        ValidateArray(root, "evaluations", "$", (element, path) => ValidateEvaluation(element, path, evaluationLabels));
    }

    private static string[] ExpectedLabels(string task) => task switch
    {
        "activity" => ActivityLabels,
        "motion" => MotionLabels,
        "posture" => PostureLabels,
        _ => throw new FixtureException($"unsupported task '{task}'.")
    };

    public static bool TryParseUtc(string? text, out DateTimeOffset value)
    {
        value = default;
        if (text == null || !UtcPattern().IsMatch(text)) return false;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value) &&
            value.Offset == TimeSpan.Zero;
    }

    private delegate void ElementValidator(JsonElement element, string path);

    private static void ValidateArray(JsonElement parent, string name, string parentPath, ElementValidator validate)
    {
        var array = RequireArray(parent, name, parentPath);
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            validate(item, $"{parentPath}.{name}[{index}]");
            index++;
        }
    }

    private static JsonElement RequireObject(JsonElement element, string path, string[] allowedFields)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new FixtureException($"{path}: expected object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name)) throw new FixtureException($"{path}: duplicate field '{property.Name}'.");
            if (Array.IndexOf(allowedFields, property.Name) < 0)
                throw new FixtureException($"{path}: unexpected field '{property.Name}'.");
        }
        foreach (var field in allowedFields)
            if (!element.TryGetProperty(field, out _)) throw new FixtureException($"{path}: missing field '{field}'.");
        return element;
    }

    private static JsonElement RequireArray(JsonElement parent, string name, string path)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind != JsonValueKind.Array)
            throw new FixtureException($"{path}.{name}: expected array.");
        return value;
    }

    private static string RequireString(JsonElement parent, string name, string path)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind != JsonValueKind.String) throw new FixtureException($"{path}.{name}: expected string.");
        var text = value.GetString()!;
        if (text.Length == 0) throw new FixtureException($"{path}.{name}: expected non-empty string.");
        return text;
    }

    private static string? RequireNullableString(JsonElement parent, string name, string path)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new FixtureException($"{path}.{name}: expected string or null.");
        var text = value.GetString()!;
        if (text.Length == 0) throw new FixtureException($"{path}.{name}: expected non-empty string or null.");
        return text;
    }

    private static string RequireEnum(JsonElement parent, string name, string path, string[] allowed)
    {
        var text = RequireString(parent, name, path);
        if (Array.IndexOf(allowed, text) < 0)
            throw new FixtureException($"{path}.{name}: unsupported value '{text}'.");
        return text;
    }

    private static bool RequireBool(JsonElement parent, string name, string path)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new FixtureException($"{path}.{name}: expected boolean.");
        return value.GetBoolean();
    }

    private static long RequireInt64(JsonElement parent, string name, string path, long minimum = long.MinValue)
    {
        var value = parent.GetProperty(name);
        var number = RequireInt64Value(value, $"{path}.{name}");
        if (number < minimum) throw new FixtureException($"{path}.{name}: expected integer >= {minimum}.");
        return number;
    }

    private static long RequireInt64Value(JsonElement value, string path)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number))
            throw new FixtureException($"{path}: expected integer.");
        return number;
    }

    private static double? RequireFiniteDouble(JsonElement parent, string name, string path, bool nullable,
        double? minimum = null, double? maximum = null)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (nullable) return null;
            throw new FixtureException($"{path}.{name}: expected finite number.");
        }
        if (value.ValueKind != JsonValueKind.Number)
            throw new FixtureException($"{path}.{name}: expected finite number.");
        double number;
        try
        {
            if (!value.TryGetDouble(out number))
                throw new FixtureException($"{path}.{name}: expected finite number.");
        }
        catch (Exception ex) when (ex is not FixtureException)
        {
            throw new FixtureException($"{path}.{name}: expected finite number.");
        }
        if (!double.IsFinite(number)) throw new FixtureException($"{path}.{name}: expected finite number.");
        if ((minimum.HasValue && number < minimum.Value) || (maximum.HasValue && number > maximum.Value))
            throw new FixtureException($"{path}.{name}: value out of range.");
        return number;
    }

    private static DateTimeOffset RequireUtc(JsonElement parent, string name, string path)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind != JsonValueKind.String) throw new FixtureException($"{path}.{name}: expected UTC time string.");
        var text = value.GetString();
        if (!TryParseUtc(text, out var at))
            throw new FixtureException($"{path}.{name}: expected UTC ISO 8601 time ending in Z.");
        return at;
    }

    private static DateTimeOffset? RequireNullableUtc(JsonElement parent, string name, string path)
    {
        var value = parent.GetProperty(name);
        if (value.ValueKind == JsonValueKind.Null) return null;
        return RequireUtc(parent, name, path);
    }

    private static string RequireGuidD(JsonElement parent, string name, string path)
    {
        var text = RequireString(parent, name, path);
        if (!Guid.TryParseExact(text, "D", out var guid) || guid == Guid.Empty)
            throw new FixtureException($"{path}.{name}: expected non-empty GUID in D format.");
        return text;
    }

    private static void ValidateRoom(JsonElement element, string path)
    {
        RequireObject(element, path, RoomFields);
        RequireString(element, "room", path);
        var from = RequireUtc(element, "fromUtc", path);
        var until = RequireUtc(element, "untilUtc", path);
        var server = RequireUtc(element, "serverUtc", path);
        if (from >= until) throw new FixtureException($"{path}: fromUtc must be before untilUtc.");
        if (server < from) throw new FixtureException($"{path}.serverUtc: must not precede fromUtc.");
        var history = RequireArray(element, "history", path);
        var index = 0;
        foreach (var entry in history.EnumerateArray())
        {
            var entryPath = $"{path}.history[{index}]";
            RequireObject(entry, entryPath, AssessmentFields);
            var effective = RequireUtc(entry, "effectiveUtc", entryPath);
            RequireEnum(entry, "state", entryPath, RoomStates);
            if (effective < from || effective >= until)
                throw new FixtureException($"{entryPath}.effectiveUtc: outside room window.");
            if (effective > server)
                throw new FixtureException($"{entryPath}.effectiveUtc: after serverUtc.");
            index++;
        }
    }

    private static void ValidateFleet(JsonElement element, string path)
    {
        RequireObject(element, path, FleetFields);
        var server = RequireUtc(element, "serverUtc", path);
        var nodes = RequireArray(element, "nodes", path);
        var index = 0;
        foreach (var node in nodes.EnumerateArray())
        {
            var nodePath = $"{path}.nodes[{index}]";
            RequireObject(node, nodePath, NodeFields);
            RequireString(node, "device", nodePath);
            RequireString(node, "model", nodePath);
            RequireNullableString(node, "room", nodePath);
            RequireBool(node, "retired", nodePath);
            RequireInt64(node, "uploads", nodePath, 0);
            RequireInt64(node, "errors", nodePath, 0);
            var seen = RequireNullableUtc(node, "seenUtc", nodePath);
            if (seen > server) throw new FixtureException($"{nodePath}.seenUtc: after serverUtc.");
            RequireFiniteDouble(node, "rateHz", nodePath, true, 0);
            RequireBool(node, "pending", nodePath);
            index++;
        }
    }

    private static void ValidateDenial(JsonElement element, string path)
    {
        RequireObject(element, path, DenialFields);
        var status = RequireInt64(element, "status", path);
        var scope = RequireString(element, "scope", path);
        var valid = (status, scope) is (403, "clinical") or (404, "fleet");
        if (!valid) throw new FixtureException($"{path}: expected 403/clinical or 404/fleet denial.");
    }

    private static void ValidateSignal(JsonElement element, string path,
        Dictionary<Guid, (long Sequence, long ElapsedUs)> order)
    {
        RequireObject(element, path, SignalFields);
        var sessionText = RequireGuidD(element, "session", path);
        var session = Guid.ParseExact(sessionText, "D");
        var sequence = RequireInt64(element, "sequence", path, 0);
        var elapsed = RequireInt64(element, "elapsedUs", path, 0);
        var links = RequireArray(element, "links", path);
        if (links.GetArrayLength() > MaxLinks)
            throw new FixtureException($"{path}.links: expected at most {MaxLinks} links.");
        var linkIndex = 0;
        foreach (var link in links.EnumerateArray())
        {
            var linkPath = $"{path}.links[{linkIndex}]";
            RequireObject(link, linkPath, LinkFields);
            RequireString(link, "from", linkPath);
            RequireString(link, "to", linkPath);
            RequireFiniteDouble(link, "amplitude", linkPath, true, 0, 1);
            RequireFiniteDouble(link, "phaseRad", linkPath, true);
            RequireFiniteDouble(link, "rssiDbm", linkPath, true);
            RequireFiniteDouble(link, "spread", linkPath, true, 0, 1);
            RequireInt64(link, "packets", linkPath, 0);
            linkIndex++;
        }
        RequireFiniteDouble(element, "threshold", path, true);
        RequireString(element, "state", path);
        RequireNullableString(element, "model", path);

        if (order.TryGetValue(session, out var last))
        {
            if (sequence <= last.Sequence)
                throw new FixtureException($"{path}.sequence: must strictly increase per session.");
            if (elapsed < last.ElapsedUs)
                throw new FixtureException($"{path}.elapsedUs: must not decrease per session.");
        }
        order[session] = (sequence, elapsed);
    }

    private static void ValidatePrediction(JsonElement element, string path)
    {
        RequireObject(element, path, PredictionFields);
        RequireInt64(element, "elapsedUs", path, 0);
        RequireEnum(element, "task", path, Tasks);
        RequireString(element, "model", path);
        RequireString(element, "state", path);
        RequireNullableString(element, "actual", path);
    }

    private static void ValidateCamera(JsonElement element, string path)
    {
        RequireObject(element, path, CameraFields);
        RequireEnum(element, "status", path, CameraStatuses);
        RequireEnum(element, "backend", path, CameraBackends);
        RequireFiniteDouble(element, "previewFps", path, false, 0);
        RequireFiniteDouble(element, "scoreHz", path, false, 0);
        RequireInt64(element, "dropped", path, 0);
    }

    private static void ValidateCalibration(JsonElement element, string path)
    {
        RequireObject(element, path, CalibrationFields);
        RequireEnum(element, "stage", path, CalibrationStages);
        RequireInt64(element, "attempt", path, 1);
        RequireFiniteDouble(element, "quality", path, true, 0, 1);
        RequireBool(element, "approved", path);
    }

    private static void ValidateEvaluation(JsonElement element, string path,
        Dictionary<string, string> labelSets)
    {
        RequireObject(element, path, EvaluationFields);
        var task = RequireEnum(element, "task", path, Tasks);
        var model = RequireString(element, "model", path);
        RequireString(element, "split", path);
        var datasetVersion = RequireString(element, "datasetVersion", path);
        if (ExpectedTaskModels[task] != model)
            throw new FixtureException($"{path}.model: task '{task}' requires model '{ExpectedTaskModels[task]}'.");
        var labels = RequireArray(element, "labels", path);
        var labelCount = labels.GetArrayLength();
        if (labelCount == 0) throw new FixtureException($"{path}.labels: expected at least one label.");
        var allowedLabels = ExpectedLabels(task);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var orderedLabels = new List<string>(labelCount);
        var labelIndex = 0;
        foreach (var label in labels.EnumerateArray())
        {
            var labelPath = $"{path}.labels[{labelIndex}]";
            if (label.ValueKind != JsonValueKind.String) throw new FixtureException($"{labelPath}: expected string.");
            var text = label.GetString()!;
            if (text.Length == 0) throw new FixtureException($"{labelPath}: expected non-empty string.");
            if (!seen.Add(text)) throw new FixtureException($"{labelPath}: duplicate label '{text}'.");
            if (Array.IndexOf(allowedLabels, text) < 0)
                throw new FixtureException($"{labelPath}: label '{text}' is not valid for task '{task}'.");
            orderedLabels.Add(text);
            labelIndex++;
        }
        var key = $"{task}\u001f{model}\u001f{datasetVersion}";
        var canonicalLabels = string.Join("\u001f", orderedLabels);
        if (labelSets.TryGetValue(key, out var existing))
        {
            if (!string.Equals(existing, canonicalLabels, StringComparison.Ordinal))
                throw new FixtureException($"{path}.labels: labels differ across splits for task '{task}', model '{model}', dataset '{datasetVersion}'.");
        }
        else labelSets[key] = canonicalLabels;
        var matrix = RequireArray(element, "matrix", path);
        if (matrix.GetArrayLength() != labelCount)
            throw new FixtureException($"{path}.matrix: expected {labelCount} rows.");
        var rowIndex = 0;
        foreach (var row in matrix.EnumerateArray())
        {
            var rowPath = $"{path}.matrix[{rowIndex}]";
            if (row.ValueKind != JsonValueKind.Array)
                throw new FixtureException($"{rowPath}: expected array.");
            if (row.GetArrayLength() != labelCount)
                throw new FixtureException($"{rowPath}: expected {labelCount} columns.");
            var columnIndex = 0;
            foreach (var cell in row.EnumerateArray())
            {
                var cellPath = $"{rowPath}[{columnIndex}]";
                var count = RequireInt64Value(cell, cellPath);
                if (count < 0) throw new FixtureException($"{cellPath}: expected nonnegative integer.");
                columnIndex++;
            }
            rowIndex++;
        }
        var abstained = RequireArray(element, "abstained", path);
        if (abstained.GetArrayLength() != labelCount)
            throw new FixtureException($"{path}.abstained: expected {labelCount} counts.");
        var abstainedIndex = 0;
        foreach (var countElement in abstained.EnumerateArray())
        {
            var countPath = $"{path}.abstained[{abstainedIndex}]";
            var count = RequireInt64Value(countElement, countPath);
            if (count < 0) throw new FixtureException($"{countPath}: expected nonnegative integer.");
            abstainedIndex++;
        }
    }
}
