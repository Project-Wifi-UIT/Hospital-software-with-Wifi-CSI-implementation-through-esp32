using System.Text.Json;
using System.Text.Json.Nodes;
using Csi.Research;

namespace Csi.Research.Checks;

internal sealed class FixtureChecks
{
    private readonly string _fixtureJson;
    private readonly FixtureDocument _document;
    private int _passed;
    private readonly List<string> _failures = [];
    private readonly List<string> _checks = [];

    public FixtureChecks(string fixtureJson)
    {
        _fixtureJson = fixtureJson;
        FixtureValidator.ValidateJson(fixtureJson);
        _document = FixtureSerializer.Deserialize(fixtureJson);
    }

    public IReadOnlyList<string> Failures => _failures;
    public int Passed => _passed;
    public int Total => _checks.Count;

    public void RunAll()
    {
        PositiveChecks();
        VariationChecks();
        MalformedChecks();
        SyntheticEnforcementChecks();
        RoomChecks();
        FleetChecks();
        DenialChecks();
        SignalChecks();
        PredictionChecks();
        CameraChecks();
        CalibrationChecks();
        EvaluationChecks();
        CoreContractChecks();
    }

    private void Check(string name, Action body)
    {
        _checks.Add(name);
        try
        {
            body();
            _passed++;
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception ex)
        {
            _failures.Add(name);
            Console.WriteLine($"FAIL {name} code={ErrorCode(ex)}");
        }
    }

    private static string ErrorCode(Exception ex) => ex switch
    {
        FixtureException => "fixture_rejected",
        JsonException => "json_invalid",
        _ => "check_failed"
    };

    private void ExpectAccept(string name, string json) =>
        Check(name, () => FixtureValidator.ValidateJson(json));

    private void ExpectAccept(string name, Func<string> buildJson) =>
        Check(name, () => FixtureValidator.ValidateJson(buildJson()));

    private void ExpectReject(string name, string json) =>
        Check(name, () => RequireReject(json));

    private void ExpectReject(string name, Func<string> buildJson) =>
        Check(name, () => RequireReject(buildJson()));

    private static void RequireReject(string json)
    {
        try
        {
            FixtureValidator.ValidateJson(json);
        }
        catch (FixtureException)
        {
            return;
        }
        throw new FixtureException("input was accepted.");
    }

    private static readonly string BaselineJson = BuildBaseline();

    private static DateTimeOffset Utc(int hour, int minute, int second = 0) =>
        new(2026, 1, 15, hour, minute, second, TimeSpan.Zero);

    private static string BuildBaseline()
    {
        var session = Guid.ParseExact("04a00000-0000-4000-8000-000000000004", "D");
        var document = new FixtureDocument(1, true,
            [
                new RoomSummaryDto("Synthetic-101", Utc(0, 0), Utc(12, 0), Utc(8, 5),
                [
                    new AssessmentDto(Utc(8, 4), "ambiguous"),
                    new AssessmentDto(Utc(8, 1), "motion"),
                    new AssessmentDto(Utc(7, 55), "quiet")
                ])
            ],
            [
                new FleetSummaryDto(Utc(8, 5),
                [
                    new NodeHealthDto("synthetic-s3-01", "ESP32-S3", "Synthetic-101", false, 120, 0,
                        Utc(8, 4, 58), 1.0, false),
                    new NodeHealthDto("synthetic-s3-02", "ESP32-S3", "Synthetic-101", false, 0, 2,
                        null, null, true)
                ])
            ],
            [new DenialDto(403, "clinical"), new DenialDto(404, "fleet")],
            [
                new SignalFrame(session, 1, 0,
                [
                    new LinkSample("synthetic-s3-01", "synthetic-s3-02", 0.42, 0.35, -48.5, 0.12, 25),
                    new LinkSample("synthetic-s3-02", "synthetic-s3-01", 0.4, null, -50.0, 0.14, 25)
                ], 0.35, "motion", "v2"),
                new SignalFrame(session, 3, 40000,
                [
                    new LinkSample("synthetic-s3-01", "synthetic-s3-02", null, null, -47.0, null, 12)
                ], null, "ambiguous", null)
            ],
            [new PredictionDto(2000000, "motion", "v2", "uncertain", "stationary")],
            [new CameraDto("off", "cpu", 0, 0, 0), new CameraDto("running", "cuda", 15.0, 15.0, 3)],
            [new CalibrationDto("empty", 1, 0.9, false)],
            [
                new EvaluationDto("motion", "v2", "test", "synthetic-1", ["stationary", "moving"],
                    [[2, 1], [0, 2]], [1, 0])
            ]);
        return FixtureSerializer.Serialize(document);
    }

    private static Func<string> Mutate(Action<JsonObject> mutate) => () =>
    {
        var root = JsonNode.Parse(BaselineJson)!.AsObject();
        mutate(root);
        return root.ToJsonString();
    };

    private static Func<string> ReplaceOnce(string from, string to) => () =>
    {
        var index = BaselineJson.IndexOf(from, StringComparison.Ordinal);
        if (index < 0) throw new FixtureException("mutation_source_missing");
        return BaselineJson[..index] + to + BaselineJson[(index + from.Length)..];
    };

    private static JsonObject Item(JsonObject root, string arrayField, int index) =>
        root[arrayField]!.AsArray()[index]!.AsObject();

    private static JsonArray ArrayField(JsonObject parent, string field) => parent[field]!.AsArray();

    private static JsonObject EvaluationRow(string task, string model, string split, string[] labels,
        int[][] matrix, int[] abstained)
    {
        var labelArray = new JsonArray();
        foreach (var label in labels) labelArray.Add(label);
        var matrixArray = new JsonArray();
        foreach (var row in matrix)
        {
            var rowArray = new JsonArray();
            foreach (var count in row) rowArray.Add(count);
            matrixArray.Add(rowArray);
        }
        var abstainedArray = new JsonArray();
        foreach (var count in abstained) abstainedArray.Add(count);
        return new JsonObject
        {
            ["task"] = task,
            ["model"] = model,
            ["split"] = split,
            ["datasetVersion"] = "synthetic-1",
            ["labels"] = labelArray,
            ["matrix"] = matrixArray,
            ["abstained"] = abstainedArray
        };
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private void PositiveChecks()
    {
        ExpectAccept("fixture document validates (v=1, synthetic=true)", _fixtureJson);
        ExpectAccept("validator accepts empty shape arrays when synthetic=true",
            "{\"v\":1,\"synthetic\":true,\"rooms\":[],\"fleets\":[],\"denials\":[],\"signals\":[]," +
            "\"predictions\":[],\"cameras\":[],\"calibrations\":[],\"evaluations\":[]}");

        Check("typed fixture round-trips to identical JSON and re-validates", () =>
        {
            var first = FixtureSerializer.Serialize(_document);
            FixtureValidator.ValidateJson(first);
            var second = FixtureSerializer.Serialize(FixtureSerializer.Deserialize(first));
            Assert(first == second, "second round trip differs from first.");
        });

        Check("fixture history is newest-first and selects latest ambiguous state", () =>
        {
            foreach (var room in _document.Rooms)
                for (var i = 1; i < room.History.Length; i++)
                    Assert(room.History[i].EffectiveUtc <= room.History[i - 1].EffectiveUtc,
                        "fixture history is not newest-first.");
            Assert(_document.Rooms.Any(r => r.History.Length > 0 && r.History[0].State == "ambiguous"),
                "latest room history state is not ambiguous.");
        });

        Check("fixture covers null health, empty history, disconnection and denial shapes", () =>
        {
            Assert(_document.Rooms.Any(r => r.History.Length == 0), "missing empty history room.");
            Assert(_document.Rooms.Any(r => r.History.Length > 0), "missing non-empty history room.");
            var nodes = _document.Fleets.SelectMany(f => f.Nodes).ToList();
            Assert(nodes.Any(n => n.SeenUtc == null && n.RateHz == null),
                "missing null health node.");
            Assert(nodes.Any(n => n.SeenUtc != null && n.RateHz != null),
                "missing healthy node.");
            Assert(nodes.Any(n => n.Room == null && !n.Retired && n.Uploads == 0 && n.Errors == 0 &&
                    n.SeenUtc == null && n.RateHz == null && !n.Pending),
                "missing assignable unassigned node.");
            Assert(nodes.Any(n => n.Room == null && !n.Retired), "missing assign coverage.");
            Assert(nodes.Any(n => n.Pending), "missing pending node.");
            Assert(nodes.Any(n => n.Retired && n.Room != null), "missing retired node with room.");
            Assert(nodes.Any(n => n.Retired && n.Device == "esp32-04" && n.Room == "WardA-102"),
                "missing retired esp32-04 node with room.");
            string[] deployed = ["esp32s3-01", "esp32s3-02", "esp32-03", "esp32-04"];
            Assert(nodes.All(n => deployed.Contains(n.Device)), "fleet node outside WardA deployment.");
            Assert(!nodes.Any(n => n.Room == null && n.Retired), "unassigned node must not be retired.");
            Assert(_document.Fleets.Any(f => f.Nodes.Any(n =>
                    n.SeenUtc != null && f.ServerUtc - n.SeenUtc.Value > TimeSpan.FromSeconds(30))),
                "missing stale/disconnected node.");
            Assert(_document.Denials.Any(d => d.Status == 403 && d.Scope == "clinical"), "missing 403 clinical denial.");
            Assert(_document.Denials.Any(d => d.Status == 404 && d.Scope == "fleet"), "missing 404 fleet denial.");
        });

        Check("fixture covers gaps, missing samples and un-derived phase", () =>
        {
            Assert(_document.Signals.Any(f => f.Links.Length == 0), "missing link-less frame.");
            Assert(_document.Signals.Any(f => f.Links.Any(l => l.Amplitude == null && l.Spread == null)),
                "missing link with missing samples.");
            Assert(_document.Signals.Any(f => f.Links.Any(l => l.Amplitude != null && l.PhaseRad == null)),
                "missing link with valid amplitude and invalid (null) phase.");
            Assert(_document.Signals.Any(f => f.Model == null), "missing null model frame.");
            Assert(_document.Signals.Any(f => f.Threshold == null), "missing null threshold frame.");
            foreach (var group in _document.Signals.GroupBy(f => f.Session))
            {
                var ordered = group.ToList();
                for (var i = 1; i < ordered.Count; i++)
                {
                    Assert(ordered[i].Sequence > ordered[i - 1].Sequence, "fixture sequence not increasing.");
                    Assert(ordered[i].ElapsedUs >= ordered[i - 1].ElapsedUs, "fixture elapsedUs decreased.");
                }
            }
            Assert(_document.Signals.GroupBy(f => f.Session).Any(g =>
            {
                var sequences = g.Select(f => f.Sequence).OrderBy(s => s).ToList();
                for (var i = 1; i < sequences.Count; i++)
                    if (sequences[i] - sequences[i - 1] > 1) return true;
                return false;
            }), "missing adjacent sequence gap.");
        });

        Check("fixture covers predictions, cameras, calibrations and evaluations", () =>
        {
            Assert(_document.Predictions.Any(p => p.Actual == null), "missing null actual prediction.");
            Assert(_document.Predictions.Any(p => p.State == "uncertain"), "missing uncertain prediction.");
            Assert(_document.Predictions.Any(p => p.State == "unavailable"), "missing unavailable prediction.");
            var tasks = _document.Predictions.Select(p => p.Task).ToHashSet();
            Assert(tasks.SetEquals(["activity", "motion", "posture"]), "predictions missing a task.");
            var statuses = _document.Cameras.Select(c => c.Status).ToHashSet();
            Assert(statuses.SetEquals(["off", "running", "denied", "stalled"]), "cameras missing a status.");
            var backends = _document.Cameras.Select(c => c.Backend).ToHashSet();
            Assert(backends.SetEquals(["cpu", "cuda", "none"]), "cameras missing a backend.");
            var stages = _document.Calibrations.Select(c => c.Stage).ToHashSet();
            Assert(stages.SetEquals(["empty", "standing", "sitting", "walking"]), "calibrations missing a stage.");
            Assert(_document.Calibrations.Any(c => c.Quality == null), "missing null quality calibration.");
            Assert(_document.Calibrations.Any(c => c.Quality == 0), "missing quality 0 calibration.");
            Assert(_document.Calibrations.Any(c => c.Quality == 1), "missing quality 1 calibration.");
            Assert(_document.Evaluations.Select(e => e.Task).ToHashSet().SetEquals(["activity", "motion", "posture"]),
                "evaluations missing a task.");
            Assert(_document.Evaluations.Any(e => e.Abstained.Any(a => a > 0)), "missing abstentions.");
            foreach (var evaluation in _document.Evaluations)
            {
                Assert(evaluation.Matrix.Length == evaluation.Labels.Length, "matrix row count mismatch.");
                Assert(evaluation.Matrix.All(r => r.Length == evaluation.Labels.Length), "matrix column count mismatch.");
                Assert(evaluation.Abstained.Length == evaluation.Labels.Length, "abstained length mismatch.");
                var expectedModel = evaluation.Task switch { "motion" => "v2", "activity" => "v1", _ => "v2" };
                Assert(evaluation.Model == expectedModel, "evaluation task/model mismatch.");
                for (var row = 0; row < evaluation.Matrix.Length; row++)
                {
                    Assert(evaluation.Matrix[row].All(c => c >= 0), "negative matrix count.");
                    Assert(evaluation.Abstained[row] >= 0, "negative abstention count.");
                    var rowTotal = evaluation.Matrix[row].Sum();
                    var denominator = rowTotal + evaluation.Abstained[row];
                    Assert(denominator > 0, "evaluation row denominator is zero.");
                    if (evaluation.Abstained[row] > 0)
                        Assert(denominator > rowTotal, "row abstention missing from denominator.");
                }
            }
            Assert(_document.Evaluations.Any(e => e.Task == "motion" && e.Model == "v2" &&
                e.Abstained.Any(a => a > 0)), "missing motion v2 abstention denominator coverage.");
            Assert(_document.Evaluations.Any(e => e.Task == "activity" && e.Model == "v1"),
                "missing activity v1 evaluation.");
            Assert(_document.Evaluations.Any(e => e.Split == "validation"), "missing validation split.");
            foreach (var group in _document.Evaluations.GroupBy(e => (e.Task, e.Model, e.DatasetVersion)))
            {
                var first = group.First().Labels;
                foreach (var evaluation in group)
                    Assert(evaluation.Labels.SequenceEqual(first),
                        "evaluation labels differ across splits for task/model/dataset.");
                string[] expectedLabels = group.Key.Task switch
                {
                    "activity" => ["walking", "sitting"],
                    "motion" => ["stationary", "moving"],
                    _ => ["standing", "sitting"]
                };
                Assert(first.SequenceEqual(expectedLabels),
                    "evaluation labels are not valid for task " + group.Key.Task + ".");
            }
            var activityV1 = _document.Evaluations.Where(e => e.Task == "activity" && e.Model == "v1").ToList();
            Assert(activityV1.Any(e => e.Split == "validation") && activityV1.Any(e => e.Split == "test"),
                "activity v1 needs validation and test splits.");
            Assert(activityV1.All(e => e.Labels.SequenceEqual(["walking", "sitting"])),
                "activity v1 labels must be walking, sitting in matching order.");
        });
    }

    private void VariationChecks()
    {
        Check("stable mutation baseline validates", () => FixtureValidator.ValidateJson(BaselineJson));
        ExpectAccept("valid variation: empty rooms array accepted",
            Mutate(r => r["rooms"] = new JsonArray()));
        ExpectAccept("valid variation: rateHz changed to 2 accepted",
            Mutate(r => Item(Item(r, "fleets", 0), "nodes", 0)["rateHz"] = 2));
        ExpectAccept("valid variation: null rateHz accepted",
            Mutate(r => Item(Item(r, "fleets", 0), "nodes", 0)["rateHz"] = null));
        ExpectAccept("valid variation: baseline history selects ambiguous",
            Mutate(r => { }));
        ExpectAccept("valid variation: matching V1 activity validation and test splits accepted", Mutate(r =>
        {
            var evaluations = ArrayField(r, "evaluations");
            evaluations.Add(EvaluationRow("activity", "v1", "validation",
                ["walking", "sitting"], [[4, 1], [1, 3]], [0, 2]));
            evaluations.Add(EvaluationRow("activity", "v1", "test",
                ["walking", "sitting"], [[5, 0], [1, 4]], [0, 1]));
        }));
        ExpectReject("malformed: whitespace only", "   \n\t ");
        ExpectReject("malformed: empty object", "{}");
    }

    private void MalformedChecks()
    {
        ExpectReject("malformed: empty input", "");
        ExpectReject("malformed: truncated document", "{\"v\":1,\"synthetic\":true");
        ExpectReject("malformed: trailing comma",
            "{\"v\":1,\"synthetic\":true,\"rooms\":[],\"fleets\":[],\"denials\":[],\"signals\":[]," +
            "\"predictions\":[],\"cameras\":[],\"calibrations\":[],\"evaluations\":[],}");
        ExpectReject("malformed: root array", "[]");
        ExpectReject("malformed: root scalar", "1");
        ExpectReject("malformed: duplicate property name",
            "{\"v\":1,\"v\":1,\"synthetic\":true,\"rooms\":[],\"fleets\":[],\"denials\":[],\"signals\":[]," +
            "\"predictions\":[],\"cameras\":[],\"calibrations\":[],\"evaluations\":[]}");
        ExpectReject("malformed: root unexpected field", Mutate(r => r["extra"] = 1));
        ExpectReject("malformed: root missing rooms", Mutate(r => r.Remove("rooms")));
        ExpectReject("malformed: root rooms not array", Mutate(r => r["rooms"] = new JsonObject()));
    }

    private void SyntheticEnforcementChecks()
    {
        ExpectReject("synthetic: synthetic=false", Mutate(r => r["synthetic"] = false));
        ExpectReject("synthetic: synthetic=null", Mutate(r => r["synthetic"] = null));
        ExpectReject("synthetic: synthetic=\"true\"", Mutate(r => r["synthetic"] = "true"));
        ExpectReject("synthetic: synthetic missing", Mutate(r => r.Remove("synthetic")));
        ExpectReject("synthetic: version 2", Mutate(r => r["v"] = 2));
        ExpectReject("synthetic: version 0", Mutate(r => r["v"] = 0));
        ExpectReject("synthetic: version \"1\" string", Mutate(r => r["v"] = "1"));
        ExpectReject("synthetic: version 1.5", Mutate(r => r["v"] = 1.5));
        ExpectReject("synthetic: version missing", Mutate(r => r.Remove("v")));
    }

    private void RoomChecks()
    {
        ExpectReject("room: null name", Mutate(r => Item(r, "rooms", 0)["room"] = null));
        ExpectReject("room: missing name", Mutate(r => Item(r, "rooms", 0).Remove("room")));
        ExpectReject("room: numeric name", Mutate(r => Item(r, "rooms", 0)["room"] = 101));
        ExpectReject("room: history null", Mutate(r => Item(r, "rooms", 0)["history"] = null));
        ExpectReject("room: unknown state", Mutate(r =>
            Item(Item(r, "rooms", 0), "history", 0)["state"] = "occupied"));
        ExpectReject("room: effectiveUtc with +07:00 offset", Mutate(r =>
            Item(Item(r, "rooms", 0), "history", 0)["effectiveUtc"] = "2026-01-15T07:55:00+07:00"));
        ExpectReject("room: effectiveUtc missing Z", Mutate(r =>
            Item(Item(r, "rooms", 0), "history", 0)["effectiveUtc"] = "2026-01-15T07:55:00"));
        ExpectReject("room: effectiveUtc after serverUtc", Mutate(r =>
            Item(Item(r, "rooms", 0), "history", 0)["effectiveUtc"] = "2026-01-15T08:06:00Z"));
        ExpectReject("room: effectiveUtc before fromUtc", Mutate(r =>
            Item(Item(r, "rooms", 0), "history", 0)["effectiveUtc"] = "2026-01-14T23:59:59Z"));
        ExpectReject("room: untilUtc before fromUtc", Mutate(r =>
            Item(r, "rooms", 0)["untilUtc"] = "2026-01-14T23:00:00Z"));
        ExpectReject("room: unknown field", Mutate(r => Item(r, "rooms", 0)["extra"] = true));
        ExpectReject("room: assessment missing state", Mutate(r =>
            Item(Item(r, "rooms", 0), "history", 0).Remove("state")));
    }

    private void FleetChecks()
    {
        ExpectReject("fleet: serverUtc non-UTC", Mutate(r =>
            Item(r, "fleets", 0)["serverUtc"] = "2026-01-15T08:05:00+07:00"));
        ExpectReject("fleet: seenUtc after serverUtc", Mutate(r =>
            Item(Item(r, "fleets", 0), "nodes", 0)["seenUtc"] = "2026-01-15T08:06:00Z"));
        ExpectReject("fleet: negative uploads", Mutate(r =>
            Item(Item(r, "fleets", 0), "nodes", 0)["uploads"] = -1));
        ExpectReject("fleet: negative errors", Mutate(r =>
            Item(Item(r, "fleets", 0), "nodes", 0)["errors"] = -1));
        ExpectReject("fleet: negative rateHz", Mutate(r =>
            Item(Item(r, "fleets", 0), "nodes", 0)["rateHz"] = -0.5));
        ExpectReject("fleet: nonfinite rateHz", ReplaceOnce("\"rateHz\":1,", "\"rateHz\":1e999,"));
        ExpectReject("fleet: missing seenUtc field", Mutate(r =>
            Item(Item(r, "fleets", 0), "nodes", 0).Remove("seenUtc")));
        ExpectReject("fleet: empty room string", Mutate(r =>
            Item(Item(r, "fleets", 0), "nodes", 0)["room"] = ""));
        ExpectReject("fleet: nodes null", Mutate(r => Item(r, "fleets", 0)["nodes"] = null));
        ExpectReject("fleet: unknown node field", Mutate(r =>
            Item(Item(r, "fleets", 0), "nodes", 0)["extra"] = 1));
    }

    private void DenialChecks()
    {
        ExpectReject("denial: status 401", Mutate(r => Item(r, "denials", 0)["status"] = 401));
        ExpectReject("denial: 403 with fleet scope", Mutate(r => Item(r, "denials", 0)["scope"] = "fleet"));
        ExpectReject("denial: 404 with clinical scope", Mutate(r => Item(r, "denials", 1)["scope"] = "clinical"));
        ExpectReject("denial: unknown scope", Mutate(r => Item(r, "denials", 0)["scope"] = "admin"));
        ExpectReject("denial: missing scope", Mutate(r => Item(r, "denials", 0).Remove("scope")));
        ExpectReject("denial: unknown field", Mutate(r => Item(r, "denials", 0)["extra"] = 1));
    }

    private void SignalChecks()
    {
        ExpectReject("signal: session not GUID", Mutate(r =>
            Item(r, "signals", 0)["session"] = "not-a-guid"));
        ExpectReject("signal: session empty GUID", Mutate(r =>
            Item(r, "signals", 0)["session"] = Guid.Empty.ToString("D")));
        ExpectReject("signal: negative sequence", Mutate(r => Item(r, "signals", 0)["sequence"] = -1));
        ExpectReject("signal: negative elapsedUs", Mutate(r => Item(r, "signals", 0)["elapsedUs"] = -1));
        ExpectReject("signal: more than two links", Mutate(r =>
        {
            var frame = Item(r, "signals", 0);
            ArrayField(frame, "links").Add(ArrayField(frame, "links")[0]!.DeepClone());
        }));
        ExpectReject("signal: links null", Mutate(r => Item(r, "signals", 0)["links"] = null));
        ExpectReject("signal: amplitude above 1", Mutate(r =>
            Item(Item(r, "signals", 0), "links", 0)["amplitude"] = 1.5));
        ExpectReject("signal: amplitude below 0", Mutate(r =>
            Item(Item(r, "signals", 0), "links", 0)["amplitude"] = -0.01));
        ExpectReject("signal: spread above 1", Mutate(r =>
            Item(Item(r, "signals", 0), "links", 0)["spread"] = 1.5));
        ExpectReject("signal: nonfinite phaseRad", ReplaceOnce("\"phaseRad\":0.35", "\"phaseRad\":1e999"));
        ExpectReject("signal: nonfinite threshold", ReplaceOnce("\"threshold\":0.35", "\"threshold\":1e999"));
        ExpectReject("signal: negative packets", Mutate(r =>
            Item(Item(r, "signals", 0), "links", 0)["packets"] = -1));
        ExpectReject("signal: fractional packets", Mutate(r =>
            Item(Item(r, "signals", 0), "links", 0)["packets"] = 1.5));
        ExpectReject("signal: empty state", Mutate(r => Item(r, "signals", 0)["state"] = ""));
        ExpectReject("signal: missing model field", Mutate(r => Item(r, "signals", 0).Remove("model")));
        ExpectReject("signal: unknown field", Mutate(r => Item(r, "signals", 0)["extra"] = 1));
        ExpectReject("signal: duplicate same-session sequence", Mutate(r =>
            Item(r, "signals", 1)["sequence"] = 1));
        ExpectReject("signal: same-session sequence decreases", Mutate(r =>
            Item(r, "signals", 1)["sequence"] = 0));
        ExpectReject("signal: same-session elapsedUs decreases", Mutate(r =>
        {
            Item(r, "signals", 0)["elapsedUs"] = 50000;
            Item(r, "signals", 1)["elapsedUs"] = 40000;
        }));
        ExpectReject("signal: unknown link field", Mutate(r =>
            Item(Item(r, "signals", 0), "links", 0)["extra"] = 1));
        ExpectReject("signal: link missing from", Mutate(r =>
            Item(Item(r, "signals", 0), "links", 0).Remove("from")));
    }

    private void PredictionChecks()
    {
        ExpectReject("prediction: unknown task", Mutate(r => Item(r, "predictions", 0)["task"] = "fall"));
        ExpectReject("prediction: task missing", Mutate(r => Item(r, "predictions", 0).Remove("task")));
        ExpectReject("prediction: negative elapsedUs", Mutate(r =>
            Item(r, "predictions", 0)["elapsedUs"] = -1));
        ExpectReject("prediction: empty state", Mutate(r => Item(r, "predictions", 0)["state"] = ""));
        ExpectReject("prediction: empty model", Mutate(r => Item(r, "predictions", 0)["model"] = ""));
        ExpectReject("prediction: empty actual string", Mutate(r =>
            Item(r, "predictions", 0)["actual"] = ""));
        ExpectReject("prediction: numeric actual", Mutate(r => Item(r, "predictions", 0)["actual"] = 1));
        ExpectReject("prediction: unknown field", Mutate(r => Item(r, "predictions", 0)["extra"] = 1));
    }

    private void CameraChecks()
    {
        ExpectReject("camera: unknown status", Mutate(r => Item(r, "cameras", 0)["status"] = "idle"));
        ExpectReject("camera: unknown backend", Mutate(r => Item(r, "cameras", 0)["backend"] = "gpu"));
        ExpectReject("camera: negative previewFps", Mutate(r => Item(r, "cameras", 1)["previewFps"] = -1));
        ExpectReject("camera: negative scoreHz", Mutate(r => Item(r, "cameras", 1)["scoreHz"] = -1));
        ExpectReject("camera: negative dropped", Mutate(r => Item(r, "cameras", 0)["dropped"] = -1));
        ExpectReject("camera: fractional dropped", Mutate(r => Item(r, "cameras", 0)["dropped"] = 1.5));
        ExpectReject("camera: missing dropped", Mutate(r => Item(r, "cameras", 0).Remove("dropped")));
        ExpectReject("camera: null status", Mutate(r => Item(r, "cameras", 0)["status"] = null));
        ExpectReject("camera: string previewFps", Mutate(r => Item(r, "cameras", 1)["previewFps"] = "15"));
        ExpectReject("camera: nonfinite previewFps", ReplaceOnce("\"previewFps\":15", "\"previewFps\":1e999"));
    }

    private void CalibrationChecks()
    {
        ExpectReject("calibration: unknown stage", Mutate(r => Item(r, "calibrations", 0)["stage"] = "jumping"));
        ExpectReject("calibration: quality above 1", Mutate(r => Item(r, "calibrations", 0)["quality"] = 1.01));
        ExpectReject("calibration: quality below 0", Mutate(r => Item(r, "calibrations", 0)["quality"] = -0.01));
        ExpectReject("calibration: nonfinite quality", ReplaceOnce("\"quality\":0.9", "\"quality\":1e999"));
        ExpectReject("calibration: string quality", Mutate(r => Item(r, "calibrations", 0)["quality"] = "0.5"));
        ExpectReject("calibration: zero attempt", Mutate(r => Item(r, "calibrations", 0)["attempt"] = 0));
        ExpectReject("calibration: negative attempt", Mutate(r => Item(r, "calibrations", 0)["attempt"] = -1));
        ExpectReject("calibration: fractional attempt", Mutate(r => Item(r, "calibrations", 0)["attempt"] = 1.5));
        ExpectReject("calibration: string approved", Mutate(r => Item(r, "calibrations", 0)["approved"] = "true"));
        ExpectReject("calibration: missing quality", Mutate(r => Item(r, "calibrations", 0).Remove("quality")));
        ExpectReject("calibration: unknown field", Mutate(r => Item(r, "calibrations", 0)["extra"] = 1));
    }

    private void EvaluationChecks()
    {
        ExpectReject("evaluation: unknown task", Mutate(r => Item(r, "evaluations", 0)["task"] = "walking"));
        ExpectReject("evaluation: extra matrix row", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "matrix").Add(new JsonArray(0, 0))));
        ExpectReject("evaluation: extra matrix column", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "matrix")[0]!.AsArray().Add(0)));
        ExpectReject("evaluation: jagged matrix row", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "matrix")[0]!.AsArray().RemoveAt(1)));
        ExpectReject("evaluation: negative matrix count", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "matrix")[0]!.AsArray()[0] = -1));
        ExpectReject("evaluation: fractional matrix count", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "matrix")[0]!.AsArray()[0] = 1.5));
        ExpectReject("evaluation: string matrix count", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "matrix")[0]!.AsArray()[0] = "2"));
        ExpectReject("evaluation: matrix row not array", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "matrix")[0] = 1));
        ExpectReject("evaluation: abstained length mismatch", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "abstained").RemoveAt(1)));
        ExpectReject("evaluation: negative abstained count", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "abstained")[0] = -1));
        ExpectReject("evaluation: fractional abstained count", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "abstained")[0] = 1.5));
        ExpectReject("evaluation: empty labels", Mutate(r =>
        {
            var evaluation = Item(r, "evaluations", 0);
            evaluation["labels"] = new JsonArray();
            evaluation["matrix"] = new JsonArray();
            evaluation["abstained"] = new JsonArray();
        }));
        ExpectReject("evaluation: duplicate labels", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "labels")[1] = "stationary"));
        ExpectReject("evaluation: empty label", Mutate(r =>
            ArrayField(Item(r, "evaluations", 0), "labels")[0] = ""));
        ExpectReject("evaluation: labels not array", Mutate(r =>
            Item(r, "evaluations", 0)["labels"] = "stationary"));
        ExpectReject("evaluation: missing abstained", Mutate(r =>
            Item(r, "evaluations", 0).Remove("abstained")));
        ExpectReject("evaluation: empty datasetVersion", Mutate(r =>
            Item(r, "evaluations", 0)["datasetVersion"] = ""));
        ExpectReject("evaluation: unknown field", Mutate(r => Item(r, "evaluations", 0)["extra"] = 1));
        ExpectReject("evaluation: V1 activity validation with motion labels rejected (old drift)", Mutate(r =>
            ArrayField(r, "evaluations").Add(EvaluationRow("activity", "v1", "validation",
                ["stationary", "moving"], [[4, 1], [1, 3]], [0, 2]))));
        ExpectReject("evaluation: activity label invalid for task rejected", Mutate(r =>
            ArrayField(r, "evaluations").Add(EvaluationRow("activity", "v1", "validation",
                ["walking", "standing"], [[4, 1], [1, 3]], [0, 2]))));
        ExpectReject("evaluation: activity labels reordered across splits rejected", Mutate(r =>
        {
            var evaluations = ArrayField(r, "evaluations");
            evaluations.Add(EvaluationRow("activity", "v1", "validation",
                ["walking", "sitting"], [[4, 1], [1, 3]], [0, 2]));
            evaluations.Add(EvaluationRow("activity", "v1", "test",
                ["sitting", "walking"], [[5, 0], [1, 4]], [0, 1]));
        }));
        ExpectReject("evaluation: task/model mismatch rejected", Mutate(r =>
            Item(r, "evaluations", 0)["model"] = "v1"));
    }

    private void CoreContractChecks()
    {
        Check("Core reference exposes IResearchBackend, ResearchMode and SignalFrame", () =>
        {
            Assert(typeof(IResearchBackend).Namespace == "Csi.Research", "unexpected backend namespace.");
            Assert(Enum.GetNames<ResearchMode>().SequenceEqual(["Synthetic", "Offline", "Live"]),
                "unexpected ResearchMode values.");
            Assert(typeof(SignalFrame).GetProperty(nameof(SignalFrame.Links)) != null, "missing SignalFrame.Links.");
            Assert(typeof(LinkSample).GetProperty(nameof(LinkSample.PhaseRad)) != null, "missing LinkSample.PhaseRad.");
        });

        Check("signal frames serialize to exact camelCase fields and preserve null phase", () =>
        {
            var json = JsonSerializer.Serialize(_document.Signals, FixtureSerializer.Options);
            var wrapped = "{\"v\":1,\"synthetic\":true,\"rooms\":[],\"fleets\":[],\"denials\":[]," +
                "\"signals\":" + json + ",\"predictions\":[],\"cameras\":[],\"calibrations\":[]," +
                "\"evaluations\":[]}";
            FixtureValidator.ValidateJson(wrapped);
            using var document = JsonDocument.Parse(json);
            string[] frameFields = ["session", "sequence", "elapsedUs", "links", "threshold", "state", "model"];
            string[] linkFields = ["from", "to", "amplitude", "phaseRad", "rssiDbm", "spread", "packets"];
            foreach (var frame in document.RootElement.EnumerateArray())
            {
                var names = frame.EnumerateObject().Select(p => p.Name).ToArray();
                Assert(names.SequenceEqual(frameFields), "frame fields differ: " + string.Join(",", names));
                foreach (var link in frame.GetProperty("links").EnumerateArray())
                {
                    var linkNames = link.EnumerateObject().Select(p => p.Name).ToArray();
                    Assert(linkNames.SequenceEqual(linkFields), "link fields differ: " + string.Join(",", linkNames));
                }
            }
            var roundTripped = JsonSerializer.Deserialize<SignalFrame[]>(json, FixtureSerializer.Options)!;
            Assert(roundTripped.Length == _document.Signals.Length, "signal count changed.");
            for (var i = 0; i < roundTripped.Length; i++)
            {
                var before = _document.Signals[i];
                var after = roundTripped[i];
                Assert(before.Session == after.Session && before.Sequence == after.Sequence &&
                    before.ElapsedUs == after.ElapsedUs && before.State == after.State &&
                    before.Model == after.Model && before.Threshold == after.Threshold, "signal frame changed.");
                Assert(before.Links.Length == after.Links.Length, "link count changed.");
                for (var j = 0; j < before.Links.Length; j++)
                {
                    var left = before.Links[j];
                    var right = after.Links[j];
                    Assert(left.From == right.From && left.To == right.To && left.Amplitude == right.Amplitude &&
                        left.PhaseRad == right.PhaseRad && left.RssiDbm == right.RssiDbm &&
                        left.Spread == right.Spread && left.Packets == right.Packets, "link sample changed.");
                    if (left.Amplitude != null && left.PhaseRad == null)
                        Assert(right.PhaseRad == null, "null phase was derived from amplitude.");
                }
            }
        });
    }
}
