# Frozen evaluation over pipe v1

Use `await backend.Models.EvaluateAsync(selected, model, split, consent, ct)` on an Offline
`PipeBackend`. Pass the `DatasetSelection` from the current verified dataset details and
obtain explicit consent for each request. Never evaluate on startup, selection, navigation,
replay or refresh. Cancel and clear results on selection or permission changes. Discard
late results from an earlier selection or session. A result is a snapshot and grants no
further access. Errors raise `BackendException` with a pipe v1 code. Caller cancellation
uses the normal token and outstanding request rules.

## Request

`modelEvaluate` takes exactly five fields. Both `id` and `version` are 64 lowercase hex
characters. `model` is `v1` or `v2`. `split` is `validation`, `test` or, for V2 alone,
`check-v2`. `consent` must be boolean true. Validation is model-selection evidence.
Only test and the independent fresh check are held out. The fresh check requires the
reviewed EVALUATE split exposed by dataset details. A saved scored check is never an
input split and is never replaced.

The owner holds the dataset lock while validating the selected version, retention,
permissions, ordered independent sessions, frozen artifact review and journal evidence.
It rechecks pinned bytes, review and journal before returning. Evaluation has the dataset
two-minute timeout, five-second abandoned-call watchdog and ordinary request limits.
Withdrawal blocks admission and drains sent work. No result files are written.

## Success data

All listed fields are required. The payload maps to `ModelEvaluation`.

| Field | Value |
|---|---|
| v | integer 1 |
| id, datasetVersion | request id and version |
| model, split | exact request values |
| modelVersion | `knn-34-v1` for the pinned V1 predictor or `s3-spread-2.0` for V2 |
| modelHash | 64 lowercase hex SHA-256 of the reviewed result (V1) or motion artifact (V2) |
| windows | integer 18–4096, including unlabelled rows |
| postureEnabled | null for V1, reviewed validation gate boolean for V2 |
| evaluations | one activity row for V1, one motion row followed by a posture row only when enabled for V2 |

Each `TaskEvaluation` has exactly `task`, `model`, `split`, `datasetVersion`, `labels`,
`matrix`, `abstained`, `excluded` and `history`. Provenance repeats the top-level values.
The task determines the ordered labels.

| Task | Labels | Eligible reviewed actions |
|---|---|---|
| activity | standing, sitting, walking | all three actions |
| motion | stationary, moving | standing and sitting map to stationary, walking to moving |
| posture | standing, sitting | all static actions, including failures of the motion stage |

For N labels the matrix has N actual rows by N predicted columns. The N abstention counts
are per actual class. All counts are integers from 0 through windows. Include abstentions in
each actual class denominator. The sum of all cells and abstentions is `Eligible`.
`excluded` counts null actuals including walking for posture, so Eligible + excluded equals
windows. Disabled posture has no metrics. Compare only like tasks and splits.

History contains one `ModelPrediction` per window, in order. Fields are `elapsedUs`
(integer microseconds from first window start, strictly increasing in whole seconds within
signed 64-bit range), `task`, `model`, `state` and `actual`. Actual is a task label or null.
State is a task label, `uncertain` or `unavailable`. Missing measurements are unavailable
and cannot carry a reviewed label. Unrecorded gaps remain visible as time jumps. No
history is truncated. Both full histories fit the 1 MiB envelope. The client reconstructs
counts from history and rejects inconsistent replies.

V1 uses the original per-window 34-feature KNN evaluation rule. V2 starts a new detector
for each call and uses both directional spreads and the frozen training boundary.
All verified measurements advance inference independently of label availability.
Missing measurements, boot changes and gaps interrupt confirmation. Static posture
names imply stationary motion. When posture is enabled, a measured window with no
confirmed posture contributes an uncertain prediction, including a motion-stage error.
