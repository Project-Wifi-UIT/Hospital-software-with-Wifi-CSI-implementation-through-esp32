# Hidden Windows performance checks

Run from the repository root in PowerShell with a .NET SDK that targets .NET 10, the Windows Desktop runtime and the required reference packs installed or cached locally. The harness references ResearchCore and ResearchStudio directly. It creates a hidden STA form with in-memory settings and adapters. It never launches the Studio entry point.

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1'
$cache=if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
if (!(Test-Path -LiteralPath $cache)) {throw 'Local cache unavailable'}
dotnet build tests/CSI/Performance/Performance.csproj -c Release --source $cache -m:1 -nr:false -p:NuGetAudit=false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) {exit $LASTEXITCODE}
dotnet tests/CSI/Performance/bin/Release/net10.0-windows/Performance.dll 3 6
```

The arguments are measured cycles (3–100) and seconds per workload (3–300). The defaults are 3 and 4. For a longer run, use `5 60`. Each cycle runs the dense chart, monitor, preview, pending evaluation and replay in sequence. A paced synthetic feed stays active across the hosted pages. Two short warm-ups exercise the same path and include teardown. Exit 0 means the functional and retention checks passed. Exit 1 signals a failure or timeout. Exit 2 signals invalid arguments.

## Reading the measurements

- The 1280×720 chart starts with 8,192 samples, two links, sparse phase gaps and a 60-second view. Its input catches up on the UI thread against a 120 Hz schedule. The separate hosted monitor receives an independently paced fake reader. Both report achieved rates and plot dimensions.
- Production WinForms timers drive invalidations on a message loop. On a new sequence the harness calls the real control paint method into a reusable bitmap and counts completed calls. It verifies a nonempty chart plot and the last preview pixel. The synchronous startup preview is excluded from timer FPS and included in copy and paint latency statistics. This measures hidden drawing, excluding desktop composition, native window presentation and toolbar painting.
- The camera adapter generates one latest 640×360 RGB24 frame at a requested 30 Hz. A separate 100 ms timer computes a synthetic grayscale difference at 160×90. Skips count missed sequences through the last copied frame. Camera layout counts refer to the body table. Unchecking consent must clear both the image and RGB buffer immediately, stop the timer and start a fresh stop task. Revoke timing ends when that task confirms the adapter stopped. The harness checks for a quiet preview over another 100 ms before deactivating the page.
- Replay opens 4,095 generated windows through the real validator. Playback starts at the earlier of second 4,000 and the last second minus the requested duration and five seconds of headroom. The scrubber must pass 4,000, advance in the final two seconds and finish within one whole tick of elapsed time with playback still active. Evaluation waits on a gate and delivers a late denial after cancellation and rebinding.
- SyntheticBackend health measures an in-process request. Read wait includes producer cadence. The pressure test stalls the reader and brackets the observed sequence gap with two health drop counts. Its rate comes from timestamps spanning 127 intervals. The host test separately holds the UI during a gated 512-frame burst and requires exactly frames 385–512. It blocks disposal during replacement, challenges duplicate ownership and replays a captured stale listener.
- Host delivery starts at the fake reader's yield and ends at the host observer, after earlier subscribers. Navigation covers the awaited page change. Each latency series reports all observations (`total`), the latest 65,536 or fewer (`retained`), nearest-rank percentiles and `retainedMax` for that window, and `max` across the entire series.
- UI post delay starts immediately before posting and ends when the callback runs. One callback can be outstanding. The probe waits 25 ms after each acknowledgment and drains the last post before reporting. Missing callbacks or an empty workload phase fail the run. Each phase count includes posts issued and completed within that phase. The overall count also includes transitions and posts crossing phase boundaries. The slowest stage identifies where the callback ran.
- CPU is process CPU seconds divided by wall seconds in logical cores. Memory, OS threads, process handles and GDI counts are point samples. After each shutdown the harness lets queued callbacks drain and forces collections around finalization. It compares the last warm teardown with the final sample, rejecting GDI growth over three objects, strictly rising GDI counts or managed growth of 16 MiB or more. These are test guardrails. A deliberate 16-DC retention control must trigger the detector and clean up. Private bytes and worker thread counts can vary with runtime caching and pool activity.
- Compare measured chart FPS with the 20–30 target, preview with approximately 30 FPS and independent synthetic sampling with approximately 10 Hz. Rates are reported separately from assertions so slower machines still produce complete evidence. Record host load, runtime, DPI and repeat count when comparing runs.

This harness uses reflection for private page actions, timer observation and state checks. Update those bindings if control internals change. It does not validate visible interaction, physical devices, real collector exclusivity, camera drivers, vision scoring, model inference, the Python bridge, network transport or sustained operation beyond the run duration.

## Controls before warm-up

The measured preview holds the stop acknowledgement until the page has cleared the image and exposed a pending stop task. The measured interval includes that check. A separate case checks an already finished producer, where two successful calls can return the same completed task. The harness suppresses the consent handler on a separate preview to verify that deactivation could hide a missed withdrawal. It also holds the UI thread for 450 ms with a post pending and requires the report to include that delay. A latency series evicts a 999 ms spike with 65,536 one-millisecond samples to check both maxima.

The replay control reproduces the old end at second 4,094 after just 94 seconds of progress. It then advances the real page's playback anchor and invokes its timer handler at the last two checkpoints for 94, 95 and 300 seconds. Each case rejects a stalled scrubber and requires continued progress with playback active. These accelerated checks exercise the playback logic only. A wall-clock soak requires running the desired duration explicitly.

## Reference run on 2026-12-21

The command above ran on the original CSI 29 input snapshot at base `0d9d304` with SDK 11.0.100, runtime 10.0.16, 20 logical CPUs and 120 DPI on a shared Windows machine. The build took 4.59 s with zero errors or warnings. The harness exited 0 with 244 checks passed and zero failed, including controls and both warm-ups. The held post measured 453.843 ms. The accelerated 300-second control advanced from 3,789 through 4,087 to 4,089. Only the three measured six-second cycles appear below.

| Metric | Cycle 1 | Cycle 2 | Cycle 3 |
| --- | ---: | ---: | ---: |
| Dense chart FPS | 21.15 | 21.22 | 21.31 |
| Dense chart paint p95, ms | 26.083 | 25.619 | 24.838 |
| Hosted monitor 1072×420 FPS | 21.11 | 21.10 | 21.29 |
| Preview 1037×360 FPS | 29.46 | 29.49 | 29.29 |
| Preview skipped sequences | 4 | 5 | 5 |
| Synthetic differences per second | 9.97 | 9.89 | 9.87 |
| SyntheticBackend retained Hz at requested 120 | 64.15 | 64.33 | 64.06 |
| Paced fake Hz | 120.00 | 119.98 | 119.97 |
| Host delivery p95, ms | 18.834 | 19.853 | 18.192 |
| UI posts completed / issued | 748 / 748 | 741 / 741 | 751 / 751 |
| Posts within monitor / preview / evaluation / playback | 185 / 164 / 192 / 189 | 180 / 162 / 192 / 190 | 186 / 164 / 193 / 192 |
| UI post p95 / max, ms | 11.066 / 204.920 | 16.500 / 233.349 | 10.219 / 240.195 |
| Camera navigation, ms | 202.56 | 179.78 | 145.91 |
| Camera body layouts in six seconds | 242 | 236 | 246 |
| Preview revoke through stop, ms | 67.31 | 81.34 | 78.08 |
| Evaluation navigation through cancellation, ms | 7.42 | 7.86 | 9.32 |
| Replay open / seek / play, ms | 71.02 / 54.93 / 65.66 | 71.82 / 51.06 / 41.91 | 88.84 / 41.01 / 35.92 |
| Playback elapsed, s | 6.03 | 6.02 | 6.02 |
| Close through disposal, ms | 13.65 | 14.63 | 14.57 |
| Post-GC private MiB | 40.31 | 34.51 | 38.58 |

Playback advanced from 4,000 through 4,004 to 4,005 and remained active in each cycle. All 2,240 UI posts completed. The preview drew 530 timed frames plus three startup frames, matching 533 unique copies. The host delivered all 9,038 paced frames with a maximum batch of 34. Every held-UI burst dropped exactly 384 of 512. The separate backend pressure test drained 128 after gaps of 10, 10 and 9. Health p95 was 0.002–0.003 ms and read wait p95 was 49.186–54.022 ms at a requested 25 Hz.

Process CPU use ranged from 0.36–0.38 cores for the dense chart, 0.32–0.36 for the monitor, 0.31–0.42 for preview and 0.09 for replay. The GDI control went from 3 to 19 and back to 3. Warm teardowns measured 33 then 38. Subsequent teardowns stayed at 38 with 16–19 threads, 352–357 handles and 0.49 MiB managed.

The camera was the slowest navigation in each cycle, with 51 body layouts during navigation and 46 during setup and start. Profile batching layout around camera wrapping, initial state and telemetry changes first. Replay performed 15 body layouts through consent and open, then five on seek. Measure the effect of batching these updates separately. For high-rate simulation, examine the per-frame relative delay in `SyntheticBackend.GenerateAsync` against elapsed-time pacing. These are candidates for follow-up. The run does not establish causality or prove long-term stability.
