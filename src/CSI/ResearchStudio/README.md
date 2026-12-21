# Running Research Studio

Build the Windows .NET 10 ResearchStudio project in Release mode. The executable starts in Synthetic mode, with no camera, radio, recording or external service. Theme and language settings are per-user. The Diagnostics page can request a health snapshot.

## Configured launch

An operator who has verified the local Python installation and pinned research checkout can supply these two options in order.

```powershell
.\ResearchStudio.exe --python $trustedPython --research-root $trustedResearchRoot
```

Use fully qualified local paths and keep the bundled Bridge directory with the executable. Never supply credentials. Do not launch an untrusted interpreter or use a working directory as the source of bridge code. Without the two options only Synthetic is enabled. An unavailable backend remains unavailable until the operator selects a mode again. Mode selection starts a new session after the previous one drains.

Diagnostic export requires a configured, accessible research root, even in Synthetic mode. Choose a new local JSON file outside that tree. Use full directory names and avoid links, junctions and substituted drives. Studio refuses ambiguous destinations and never replaces existing files.

## Provisioning the installed Bridge

The build copies Python scripts and `sources.sha256` to `Bridge` beside `ResearchStudio.exe`. An authorized operator supplies the following files separately in that installed directory. Keep them out of Git and the recordings tree. Restrict write access to the trusted provisioning process. Check the files again after rebuilding or replacing the installation.

- **Camera and calibration.** Verify the origin and checksum of an approved Windows FFmpeg build with DirectShow support and install it as `Bridge/ffmpeg.exe`. The isolated child uses that exact file and the pinned camera name. Verify FFmpeg before starting a round. Without it, preview cannot start and calibration cannot finish. A consented round can create a study and begin recording CSI before the camera opens. Provisioning grants no permission to capture. Obtain separate hardware authorization and fresh consent before starting a session.
- **Model review.** Install the independent reviewer’s UTF-8 JSON array as `Bridge/reviewed-models.json`. Without a matching approval, inference and evaluation for that model are unavailable. The V2 fresh-check round also requires an approved V2 model. Never generate an approval from the candidate files alone.
- **Summary export.** Install a separate UTF-8 array in `Bridge/dataset-export-grants.json`. Each entry has exactly `id`, `version` and Boolean `export`. Export requires one entry for the selected dataset ID, matching its current version with `export` set to true. Missing or invalid grants disable export. The operator must still confirm each export.

### Checking a model review

For each model, require one matching entry with `approved` set to true and `version` equal to `v1` or `v2`. Compare lowercase SHA-256 digests of the exact file bytes. The `sources` array lists the digests of `train.json`, `validation.json` and `test.json` in that order. The `result` field identifies `result.json` for both versions.

For V1, check the selected `k` and the `validation_correct` counts keyed by `3`, `5` and `9`. For V2, check the `motion` digest of `motion-v2.json`, the `posture_enabled` flag and the `motion_validation` and `posture_validation` maps. Each action maps to a pair of integers giving correct and total counts. If evidence changes, stop using the affected model and request independent review again.

## Live

Selecting Live connects the bridge with no acquisition. Use Camera for a preview with fresh consent. Use Calibration for a guided round. A new study starts with training. After an uncertain approval, verify the outcome before any further write.

Monitor requires an existing authorized study folder under the research recordings directory. Choose a model or the dash for no inference. The consent box covers acquisition **and recording** for one run. Changing the folder or model clears consent. Stop or leave Monitor to close the Live session. Reconnect in Diagnostics for another run. If cleanup is unconfirmed, check the session before using the devices again.

## Offline

Select Offline, load Datasets and select a verified study. Choose a split and then Evaluate or Replay. Each destination requests fresh details for that study version. Training can be replayed but cannot be scored. A fresh check is V2 only. Each evaluation requires confirmation and uses existing reviewed artifacts. Missing reviews disable the affected result. Replay may use matching results from this backend session. A change to the study, permission or session invalidates access. Reopen Datasets for a new selection.

While the catalog is open, Studio rechecks all listed studies. If any entry changes or the check misses its six-second deadline, the catalog and comparison clear together. Select Refresh to start again. During evaluation Studio hides previous results and checks the exact reviewed model versions together before displaying a comparison.

Exporting a summary and withdrawing a study are separate actions with their own confirmations. Withdrawal can delete the entire selected study. Never repeat an uncertain write automatically. Diagnostic export contains no recording or study paths.

## Verification boundaries

Use disposable synthetic fixtures for automated tests. A successful offscreen check does not establish physical camera, radio, GPU, audio or mixed-monitor behavior. Keep hardware-dependent checks separate and obtain authorization before any acquisition.
