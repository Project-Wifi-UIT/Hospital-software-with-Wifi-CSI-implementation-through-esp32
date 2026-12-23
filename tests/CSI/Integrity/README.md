# CSI 27 research integrity

Run from the repository root on Windows with Python 3.11, NumPy, local temporary storage that supports hard links and byte-range locks, and the adjacent Collector and Models test fixtures. Use a dedicated process. The pinned module loader owns imports for the process lifetime.

## Reproduce the worker run

In PowerShell, set `$py` to the approved ESP-IDF Python executable, `$w` to the absolute path of the pinned wifi-sensing checkout and `$verification` to the coordinator's verification directory. These manifests contain local paths and stay outside the suite. The seed check applies to the dispatched worktrees while both exist.

```powershell
$ErrorActionPreference = 'Stop'
function Test-IntegrityInputs {
    if ((git -C $w rev-parse HEAD) -ne '1229b4c60e478da74059ca9dd5db04ed73d5abeb') {
        throw 'Unexpected research revision'
    }
    $pins = Import-Csv (Join-Path $verification '00A.csv')
    $pairs = Import-Csv (Join-Path $verification '27-inputs.csv')
    if ($pins.Count -ne 31 -or $pairs.Count -ne 57) { throw 'Incomplete manifests' }
    foreach ($pin in $pins) {
        if ((Get-FileHash -LiteralPath $pin.Path).Hash -ne $pin.SHA256) { throw 'Research drift' }
    }
    foreach ($pair in $pairs) {
        if ($pair.SourceHash -ne $pair.DestHash -or
            (Get-FileHash -LiteralPath $pair.Source).Hash -ne $pair.SourceHash -or
            (Get-FileHash -LiteralPath $pair.Destination).Hash -ne $pair.DestHash) {
            throw 'Seed drift'
        }
    }
}
Test-IntegrityInputs
try {
    & $py -I -B tests/CSI/Integrity/run.py $w -v
    if ($LASTEXITCODE -ne 0) { throw 'Integrity suite failed' }
} finally {
    Test-IntegrityInputs
}
```

To isolate a failure, append a unittest selector such as `Evidence.test_drain_closes_reader_before_scoped_delete` or `Separation.test_only_csi_drives_predictions` after `-v`. A fresh run creates a new temporary fixture even for one test.

## What the tests establish

| File | Observable checks |
| --- | --- |
| `separation.py` | Validation alone changes the V1 winner from k=9 to a tie resolved at k=3 while training statistics stay fixed. Replacing test vectors changes only the held-out report. Independent changes to camera candidate, change, distances or cue preserve fitting and both models' scores. Removing labels separately preserves predictions. V2 checks a training boundary, independent per-class 75% motion and posture gates, two adjacent seconds and resets after gaps, boot changes or a new session. |
| `frozen.py` | All six split pairs reject shared sessions and batches. The bridge rejects missing splits, invalid fresh approvals, changed features, source order, payload corruption outside the requested page, unsafe links and interrupted session state. It rechecks frozen evidence and withholds unapproved comparisons. Paginated replay checks timing, measurements, missing samples, labels and model grants. Explicit evaluation compares the actual score input session and rows with each fixture and checks every ordered history point, exclusions, confusion counts and abstentions. |
| `lifetime.py` | A second isolated Python process holds the shared study lock. Inventory, replay, evaluation, deletion and observer access must fail busy and recover after release. A controlled clock checks expiry before the bind callback and at read time. Other tests revoke permission before publication, drain active replay before deletion, interrupt deletion after one payload and require a fresh confirmed selection while preserving a sibling. |
| `run.py` | Creates a disposable study from pinned modules and synthetic observations via `Models/synthetic.py` and `Collector/fixture.py`. Each bridge case gets its own copy and Offline session. Guards count forbidden acquisition, active-window, fitting and write-wrapper calls even if dispatch converts exceptions to denials. |

The read-only check takes an inventory after initializing the shared lock and before discovery. It compares all relative directory names and file SHA-256 digests under the synthetic recordings parent after replay and each evaluation. File timestamps are outside that comparison. The corruption case restores payload length and modification time. Review entries exist in memory, and the export grant exists only in the temporary directory.

## Worker evidence

The R1 correction covers V1 and V2 validation and test, plus V2 fresh check. The short validation fixture has 19 windows with one exclusion. Test and fresh check each have 25 windows with seven exclusions. All have 18 labeled rows. The input comparison distinguishes even sessions with identical class counts. Expected states use the synthetic action sequence, gap and boot change in `Collector/fixture.py`, independent of the returned history.

To rerun the corrected cases after the same input checks, use

```powershell
& $py -I -B tests/CSI/Integrity/run.py $w -v Separation Evidence.test_completed_replay_and_evaluation_leave_identical_inventory
```

On branch `csi-27-research-integrity` at base `0d9d304441cb9cc5c1734b923c422e326b799a19`, all 62 R1 input hashes matched before edits. The focused run passed 7/7 in 66.112 seconds. The full rerun passed **21/21 in 192.744 seconds** with zero failures, errors or skips. Both input checks matched all 57 seed pairs and 31 research hashes at `1229b4c`.

Separate in-memory negative controls used `& $py -I -B - $w` with the same runner and fixture. Each control required a single failure at the expected assertion with no test errors. All eight were detected. The injected changes lasted only for the corresponding case.

| Injected fault | Cases | Detecting assertion |
| --- | ---: | --- |
| Force V1 fit to return k=3 without changing validation counts | 1 | k must equal 9 when scores are 16, 16 and 24 |
| Replace features with 34 tens when visual change exceeds 0.012 or sitting distance falls below 0.02, separately for each model and field | 4 | Full scores must equal the unchanged CSI baseline |
| Substitute train or validation for the selected test session before V1 scoring while preserving the request | 2 | Measured session IDs at the score boundary must match the fixture |
| Reverse the returned activity history without changing counts | 1 | All history points must match in chronological order |

## Scope and limits

The suite calls local Python modules and bridge dispatch directly. It uses only the generated embedded SQLite journal. The interrupted-session test substitutes a capture state at the row factory, and the expiry test invokes the bind audit callback directly. The lock, worker drain, file operations and synthetic journal reads are real. The suite never opens a device or listener, contacts a database server, starts a GUI, provisions a trusted review or reads recordings from the research checkout.

These tests cover the Python owner. They do not validate clinical workflows, .NET transport and UI behavior, physical acquisition, real model quality or crash recovery after power loss. The integration owner runs release and solution checks separately.
