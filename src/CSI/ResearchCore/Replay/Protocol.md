# Offline replay over pipe v1

## Binding the source

Use the started Offline `PipeBackend` already owned by the workspace. Bind the current
verified `DatasetSelection` and the explicitly selected split. Supply a cancellable
token for that selection. The source implements `IReplaySource` and uses the existing
request pump. It never calls `ReadAsync` or starts a stream.

```cs
using var source = backend.BindReplay(selection, split, selectionChanged.Token);
// Inject source into the replay page. On the explicit open action only:
var expected = source.Access;
var snapshot = await source.OpenAsync(expected, freshConsent, viewLifetime.Token);
var timeline = ReplayTimeline.Validate(expected, snapshot, viewLifetime.Token);
```

Keep the source and the view lifetime alive through playback, pause and scrub.
Watch `expected.Revoked` from before opening, clear the view on cancellation,
and recheck the current access and lifetime at display time. On close, cancel
the view lifetime and discard the snapshot. On selection or mode change, cancel
the selection token and dispose the binding. Bind again after any revocation.
An unsuccessful open yields no partial data. One binding is current per backend.
Opening again while a load or monitor is active returns `busy`.

Backend shutdown, disconnect, a replacement binding and withdrawal admission
invalidate replay locally. Withdrawal cancels queued and running requests and waits
for the existing drain barrier. While open, a one-row verification request runs
one second after the previous check, including while paused. Checks never overlap.
A failed check or a five-second probe timeout revokes access. A large study or a
busy pipe can therefore close replay. Each load request has the usual dataset
two-minute deadline. Cancellation retains the five-second abandoned-reply watchdog.
Use the default system clock in production. The optional clock is for tests.

## Page contract

Only the typed adapter sends `replayWindows`. The six required request fields are
`id` and `version` (64 lowercase hex characters each), `split` (train, validation,
test or check-v2), `consent` (true), zero-based `offset` (0–4095, below total)
and `limit` (1–128). The 1 MiB envelope limit and normal error codes apply.

The response echoes `id`, `version`, `split`, `offset` and includes `total` (18–4096),
`models` and `windows`. The window count equals the smaller of limit and total
minus offset. Rows contain exactly these fields.

| Field | Meaning |
| --- | --- |
| elapsedUs | Whole seconds in microseconds from the first reviewed row in this split, strictly increasing, less than 90 days |
| measured | Boolean indicating verified directional data |
| actual | Reviewed standing, sitting, walking or null. Missing measurements require null |
| links | Up to two unique directions between aliases a and b. Each carries from, to, packets, spread, rssiDbm, amplitude and phaseRad |

Spread is finite and nonnegative. RSSI is a median in −128 through 127 or null.
Amplitude and phase are null. Packet counts are positive and bounded by 512 batches
of 50 observations. Empty links mean no measurement. Unrecorded seconds stay absent.
Sequence is the relative second. There is no replay threshold or inferred signal state.

The owner holds the study lock for each request, validates the selected version,
permissions, retention, independent splits, completed sessions and pinned sources.
The first page reconciles all reviewed features. The pipe keeps one digest of the
exact reviewed batch records keyed by selection. Further requests verify schema,
completion, all referenced packet bytes and that digest again, then reconstruct
the requested links. No raw observations, paths or absolute times cross the pipe.
The client checks every page and validates the assembled timeline against details.

## Historical comparisons

`models` maps currently approved model names to frozen artifact SHA-256 digests.
The session retains only validated, successfully delivered explicit `modelEvaluate`
results for its latest evaluated selection, at most five histories across splits.
A snapshot uses up to two from the requested split, captured at open. Train has
none and check-v2 can have only V2. No caller-supplied predictions are accepted.
The current ordered sources, review, artifact bytes and validation evidence must
still match. Missing authorization for a retained history rejects replay. Without
histories, replay can show signals alone. Withdrawal and backend shutdown clear
the cache. Replay never evaluates, fits, captures or writes a result.
