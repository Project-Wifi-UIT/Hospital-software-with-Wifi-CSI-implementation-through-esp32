# Running Research Studio

Build the Windows .NET 10 ResearchStudio project in Release mode. The executable starts in Synthetic mode, with no camera, radio, recording or external service. Theme and language settings are per-user. The Diagnostics page can request a health snapshot.

## From the Hospital App

Sign in with an active DeviceTechnician appointment with ManageDevices and at least one assigned room.
Open the ESP32 fleet view (Thiết bị ESP32) or select that appointment in Bảng CSI.
Choose **Research Studio** under the appointment selector. The console checks the current
appointment and fleet with the server again before opening or focusing the owned window.
Keep the console open. Changing appointments, losing access, or closing the console
disposes the hosted Studio. The console refreshes every 10 seconds and expires a fleet view
after 30 seconds if the server cannot renew it.

On the acquisition PC, sign in through the private Hospital App as the device technician.
When both active ESP32-S3 receivers are assigned to WardA-101, select **Xem CSI trực tiếp**
on the dashboard. The two cards show local packet totals, packets per second and signal
strength in dBm. Rates appear after the first full second. A receiver that goes silent
for two seconds loses its LAN reading. Server upload counts are independent of local packets.
Select **Dừng CSI trực tiếp** to stop. This view starts neither camera nor recording.

Opening Research Studio stops the dashboard listener before handing over UDP 55101.
In Studio's Live mode the dashboard follows the same session. Closing Studio returns
control to the dashboard, where the operator can start another live session.

The Hospital App starts Studio in Synthetic mode. On the provisioned acquisition PC,
an ESP32 engineer managing both active WardA-101 receivers can select **Diagnostics → Live**
and open **Monitor**. Losing either receiver from the authorized fleet closes the window.
Return to Synthetic or close Studio to release the port. The standalone operator can instead
run `ResearchStudio.exe --lan` to open Live Monitor directly. Only one listener can run.

### Display-only LAN receiver

Use the trusted local Python environment with cryptography and the pinned research checkout.
Provision `%LOCALAPPDATA%/Csi/ResearchStudio/lan.json` with string fields `Python` (absolute
python.exe path), `PythonSha256` (operator-verified executable hash) and `ResearchRoot`
(absolute checkout path). Protect these files with local account permissions. The local
WSSEC1 registry stays in the research checkout. No credentials belong in the JSON settings.
The PC must own 192.168.1.100 on the private router and receive UDP 55101 from
esp32s3-01 (.11) and esp32s3-02 (.12). The application makes no firewall changes.

Both the engineer console and standalone LAN view check the exclusive UDP bind
on each switch to Live. If Windows dynamically reserved 55101, Studio offers a
one-time repair. Approve only when a brief interruption to virtual machine or
container networking is acceptable. Windows asks for administrator access for
the built-in repair only. It pauses WinNAT, requests a persistent single-port
exclusion for UDP 55101, restarts WinNAT and checks the bind as the signed-in
user. Other applications using the port, a missing local address, disabled
PowerShell or a denied repair require operator attention. Close other receivers
and check the address and WinNAT before retrying Live. The repair never changes
firewall rules, moves device traffic or removes existing exclusions.

The viewer authenticates packets, stores only replay counters in lan-replay.sqlite3,
and plots per-direction averages of nonzero CSI magnitudes, their within-packet spread,
RSSI and packet counts in roughly 100 ms intervals. It omits invalid first words.
Both nodes must send valid CSI. Three seconds of silence on either link ends the feed.
This mode has no recordings, activity classification, calibrated phase or offline
dataset access. Select Live again after resolving a missing source or port conflict.

### Optional LAN camera preview

On the acquisition PC, create a dedicated `CameraBridge` directory next to `lan.json`.
Copy only `bridge.py`, `protocol.py`, `research_sources.py`, `camera_preview.py` and
`sources.sha256` from this build’s Bridge directory and an approved DirectShow
`ffmpeg.exe` into it. Set `CameraFfmpegSha256` in `lan.json` to the verified hexadecimal
SHA256 of this executable. The configured Python environment needs NumPy. Keep the
directory private, free of extra files and synchronized with the installed build.
Remove the setting and restart Studio to disable camera support.

In Live mode, open **Camera**, obtain consent, check the preview consent box and
choose **Start**. The fixed HP True Vision FHD camera opens only for this preview.
Before the camera opens, Studio tests CUDA scaling on generated frames for up to
30 seconds. NVIDIA caches compiled kernels under `%LOCALAPPDATA%/Csi/ResearchStudio/PreviewCudaCache`.
This cache contains no camera frames. If GPU initialization fails, Studio tries CPU
preview before showing the first frame. The badge identifies the active backend.
Escape, emergency stop, unchecking consent or leaving Camera stops it. Closing the
session also releases the camera. No microphone, video file or calibration recording
is enabled. Return to Monitor to see the ongoing radio feed.

## Configured launch

An operator who has verified the local Python installation and pinned research checkout can supply these two options in order.

```powershell
.\ResearchStudio.exe --python $trustedPython --research-root $trustedResearchRoot
```

Use fully qualified local paths and keep the bundled Bridge directory with the executable. Never supply credentials. Do not launch an untrusted interpreter or use a working directory as the source of bridge code. Without launch options only Synthetic is enabled. An unavailable backend remains unavailable until the operator selects a mode again. Mode selection starts a new session after the previous one drains.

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
