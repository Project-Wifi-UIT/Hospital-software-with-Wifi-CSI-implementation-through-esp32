# Hospital CSI console regression tests

Run the suite on Windows with PowerShell 7.5 or later and the .NET 10 SDK.
It exercises the WinForms console with synthetic replies from an in-memory HTTP handler.
No hospital login, server connection or physical device is needed.

## Commands

Run from the repository root with dependencies available in the local NuGet cache.
Start each script in a fresh STA process.

```powershell
dotnet build src/UI/HospitalUsers.csproj -c Release -m:1 -nr:false -p:NuGetAudit=false --source "$HOME/.nuget/packages"
pwsh -NoProfile -STA -File tests/CSI/Hospital/Invoke-HospitalCsiRegression.ps1
pwsh -NoProfile -STA -File tests/CSI/Console/Invoke-CsiConsoleRegression.ps1
pwsh -NoProfile -STA -File tests/CSI/Clinical/Invoke-ClinicalDashboardRegression.ps1
pwsh -NoProfile -STA -File tests/CSI/Fleet/Invoke-CsiFleetRegression.ps1
pwsh -NoProfile -STA -File tests/CSI/DeviceManagement/Invoke-CsiDeviceRegression.ps1
git diff --check
```

## Coverage

| Ticket 09 criterion | New hospital checks (`Invoke-HospitalCsiRegression.ps1`) | Existing coverage rerun |
|---|---|---|
| Role matrix | Five clinical and four technical roles, ClinicalLeader denial, independent nursing confirmation, invalid boundaries and duplicate appointments. Only DeviceTechnician with Manage and an in-scope room can open the fleet. Recheck the same appointment after a role or power downgrade. A separate test injects a false Manage grant for ItManager. | Fleet action controls and private device entry |
| Appointment selection | Clinical-then-fleet selector order, default first clinical, per-appointment authority header, cycle clinical → clinical → fleet → clinical with old card disposal | `tests/CSI/Console` rapid switch |
| Server-side denial | Discovery 403/404 empty state with no room read; denied room 403 clears all cards and removes only the failed appointment with no fallback | `tests/CSI/Console` safe failures; `tests/CSI/DeviceManagement` explicit rejections |
| Expired authorization | Selected clinical appointment disappears during blocked discovery; private fleet disappears while clinical remains; no automatic fallback or cached labels | `tests/CSI/DeviceManagement` expired power and denied refresh |
| Shift handover | Abandoned generation late deadline cannot clear/replace new selection; longer new deadline cannot extend old display during incomplete refresh; late reply ignored | `tests/CSI/Console` shortened deadline and 30-second cap; `tests/CSI/Clinical` window checks |
| Missing telemetry | Empty room history is neutral and not live; null fleet seen/rate shows missing beside live node; null history rejected as malformed and clears prior cards | `tests/CSI/Clinical` and `tests/CSI/Fleet` freshness/no-sample cases |
| Error handling | Navigation mixed discovery; 403/404 one-sided availability; 503/malformed on either side hides entry (fail-closed) | `tests/CSI/Console` safe failure labels; `tests/CSI/DeviceManagement` outage isolation |
| Unauthorized data isolation | Stale login during blocked discovery and blocked room read rejects old-token result, clears data and labels; original login needs fresh discovery; no cross-scope bind | `tests/CSI/Console` scope/narrowing; `tests/CSI/DeviceManagement` login change during dispatch/preflight |
| Form disposal | Owner disposal cancels blocked navigation discovery; form disposal cancels blocked discovery and blocked room read, ignores late replies, stops tick requests, closes open dialog without dispatch | `tests/CSI/Console` close/disposal; `tests/CSI/DeviceManagement` activation/close with dialog |
| Refresh cancellation | Manual refresh during active request starts no second request; rapid selection changes coalesce into one latest-generation refresh; close during blocked refresh cancels queued selection with no replay | `tests/CSI/Console` serialized peak 1, switching |
| No replays | All calls are GET, at most one is active and none remain at completion. Stale-login and recovery cases compare exact ordered requests, appointment headers and bearer values. | Device management checks for exactly one POST and no replay after reopening |

## Login and availability checks

Staff navigation checks clinical access before fleet access. A 403 or 404 removes
the affected choice. A service failure or malformed response hides the entry.
Private entry can retain verified fleet access when an optional nursing lookup
fails. Authentication failure or cancellation invalidates the whole attempt.

The hospital suite changes the login while each staff lookup is blocked and
again before clicking a previously authorized button. A stale result must clear
the entry. The next discovery must use the new login for both requests.
The handler records non-GET calls across all cases.

## Layout coverage

The script reports the actual client sizes and DPI. It checks the appointment
selector and button at requested widths of 540, 779, 780, 799, 800 and 1020 pixels
at a height of 540 pixels. The reference offscreen run achieved all sizes at 96 DPI.
Interactive keyboard focus, screen readers and changes between monitors with
different DPI settings need separate verification.
