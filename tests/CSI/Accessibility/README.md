# CSI 30 · Research Studio accessibility checks

Run from the checkout root on Windows with an SDK that targets .NET 10, the .NET 10 Windows Desktop runtime and cached dependencies. The STA executable references ResearchStudio directly. It uses no test packages or external services.

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1'
$cache=(dotnet nuget locals global-packages --list).Split(': ',2)[1]
dotnet build tests/CSI/Accessibility/Accessibility.csproj -c Release -m:1 -nr:false -p:NuGetAudit=false --source $cache -p:BaseOutputPath=bin/r1/
$dll='tests/CSI/Accessibility/bin/r1/Release/net10.0-windows/Csi.Research.AccessibilityChecks.dll'
dotnet $dll --self-test
dotnet $dll --probe
dotnet $dll --negative-probe  # Intentionally exits 1 on the supplied inputs
$LASTEXITCODE
```

Run the full matrix separately after host integration.

```powershell
dotnet $dll --verbose > tests/CSI/Accessibility/obj/matrix.txt
$LASTEXITCODE
Get-Content tests/CSI/Accessibility/obj/matrix.txt -Tail 18
```

Exit 0 means all executed assertions passed. Exit 1 reports regressions. Exit 2 means a self-test or execution error prevented completion. The full run includes the self-tests. Omit `--verbose` to limit examples to three per failure category. The ignored output file can be searched for `FAIL`, `OBSERVE`, `PENDING` or an individual page and size.

## Coverage

- The startup host invokes the production `Program.CreateWindow(StudioSettingsStore)` with an isolated disposable settings directory. It checks the ten expected registrations, enumerates every current `RegisteredPageIds` entry and visits each with `NavigateAsync`. Rerun after host integration. New page IDs receive generic layout, keyboard, text and contrast checks with a pending note for page-specific translation review.
- The supplemental host exercises Camera, Datasets, Evaluation, Replay and Diagnostics independently of startup registration. The synthetic backend must deliver a signal. Only the test camera adapter supplies a constant in-memory frame and calibration feedback. It exercises the enabled emergency stop. Dataset, evaluation and replay sources stay unbound. Diagnostics uses inert callbacks. No study, system camera, connected mode, export or profile is opened.
- The form is a child under a parked WinForms panel. The native window stays hidden. WinForms processes dialog keys from the managed selection in both directions. The suite checks each cycle against enabled, selectable tab stops in nested tab order, including the header, page actions and registration order. It checks rail names, unique collapsed codes, automatic collapse at 559 and expansion at 560, the last rail entry and the last enabled page button. Compact Map editor cases include the actions hidden in plan view.
- `OBSERVE` records selection outside the viewport before explicit scrolling. `ScrollControlIntoView` runs from the inner scroll container outward. The suite checks the resulting selection and requires the complete positive-area HWND rectangle to fit every ancestor client rectangle up to the form in screen coordinates. It pumps deferred layout callbacks after rail changes before repeating the checks. A `page rail changed` result refers to the opposite rail from the case's starting state. Strict containment also flags oversized content that can only be read in parts.
- Native window and client rectangles determine the sizes actually tested. For each 420×280 physical request the harness measures the non-client frame and checks the outer and client dimensions. At 96 DPI the size must match exactly. At other DPIs it applies the declared outer minimum independently to each axis and prints `PENDING clamped to declared minimum` for any corresponding size adjustment. It also requests 420×280 logical units as an outer size. All adjusted requests remain pending at the unachieved size. The self-tests cover a native 525×350 clamp on a separate form, a one-axis clamp, exact 96 DPI calculation, each edge clipped by one pixel, zero width and height, nested clipping, widened edge arithmetic, reference contrast values, and traversal through a nested spinner with and without a tabbable container.
- The language checks sample English and Vietnamese strings, accessible names, replacement characters, and decimal formatting. The contrast screen uses configured enabled text and background colors with relative luminance thresholds of 4.5 or 3 for large text (18 pt regular or 14 pt bold). Label and button text estimates use the control graphics context, font, wrapping, padding and a scaled check glyph allowance. Ellipsis is reported separately. These tests cannot certify rendered pixels or all translations.

## R1 regression checks at 120 DPI

The focused probes use a parked English dark window with an empty `StudioFactory`. They traverse Overview at client 1600×900, then register Map and exercise its compact editor at client 560×400. The negative probe changes only `OverviewPage.TabStop` and the Map toggle's `Enabled` property to false. Inspect the failure groups and case count as well as the exit code.

On the 67 supplied inputs, SDK 11.0.100 built Release with zero warnings or errors. The executable ran on .NET 10.0.16. All 31 self-tests passed, including both directions through a composite row, spinner normalization, disabled editor entry, successful return and blocked return. The positive probe passed 631 checks including self-tests and credited one editor case. The negative probe passed 77 checks and failed 33 as intended.

| Negative control | Original harness | Corrected harness |
| --- | --- | --- |
| Overview skips 15 selectable rows, dropping from 19 to 4 steps each way | Zero failures in either direction | 15 unreachable rows and one order failure per direction |
| Disabled toggle leaves the canvas visible and inspector hidden | 185 checks passed and one editor case credited | One opening failure and zero cases credited |

Expected tab order includes selectable composite stops whose descendants have no eligible tab stop. A spinner counts once, including its private editor. The Map check verifies the initial plan, editor before and after inspection, and restored plan. It checks managed visibility, native child visibility styles and active pane bounds while the parent stays parked. Only a completed round trip earns an editor case.

## Historical matrix before R1 at 120 DPI

Branch `csi-30-accessibility` at `0d9d304` with the 67 supplied inputs. This shell declares a physical minimum of 420×280. It allowed the physical minimum unchanged. The counts below predate the corrections. The full matrix with the integrated host, calibration and scaled minimum remains pending.

The Release build completed with 0 warnings and 0 errors. All 21 self-tests passed. The full command exited 1 after 8 min 19 s. It executed 1,048 inspections (1,008 page and size combinations plus 40 compact editor checks), 28,512 dialog key steps and 13,395 scroll changes. It recorded **336,460 passed and 6,821 failed assertions**. These counts include repeats across directions, sizes, languages and themes. Synthetic refresh timing can change individual readings. There were 144 adjusted large-size requests, zero minimum clamps and 3,296 observations outside the viewport before explicit scrolling.

| Assertion group | Failed checks |
| --- | ---: |
| Skipped targets and tab order, confined to Monitor and Devices | 2,912 and 448 |
| Selected control clipped after scrolling, Tab and Shift-Tab | 636 and 636 |
| Other scroll containment checks | 1,018 |
| Last enabled page action clipped before and after rail change | 4 and 4 |
| Ellipsis and other text fit estimates | 135 and 12 |
| Contrast | 1,016 |

No failures occurred in the localization samples, rail code uniqueness, final rail button containment, minimum sizing or shutdown checks. The observed pagination button clipping in an earlier run disappeared after allowing queued layout work to complete.

| Requested dimensions in pixels | Observed native client dimensions in pixels |
| --- | --- |
| Outer 420×280 | 402×233 |
| Client 420×280 | 420×280 |
| Outer 525×350 (420×280 logical) | 507×303 |
| Client 559×400 and 560×400 | Both matched |
| Client 974, 975, 999 and 1000 wide by 600 high (779, 780, 799 and 800 logical widths) | All four matched |
| Client 1024×640 and 1600×900 | Both matched |
| Outer 1920×1080 | 1902×1033 |
| Client 1920×1080 | 1920×1055, requested size pending |
| Client 3840×2160 | 1924×1055, requested size pending |

## Reproductions

Run the verbose command above. The following examples use the seeded implementation at `0d9d304` with the four-page startup host.

| Where to look | Observed behavior | Suggested correction to investigate |
| --- | --- | --- |
| Camera, outer 420×280, expanded, both themes | After scrolling to the enabled emergency stop, the toolbar ends at x=395. The English button ends at x=399 and the Vietnamese button at x=397. Expanding the rail with the button selected also reproduces the clip. | Reflow the commands in `CameraPage.View.cs` to include margins and use the available width at minimum size. |
| Monitor and Devices, either rail, including client 1600×900 | Tab and Shift-Tab skip all ten chart commands on Monitor. Devices skips the endpoint list, inspector and topology text. | Check the `TabStop = false` container boundaries in `SignalChart.cs` and `DevicesPage.cs`, including the split container. Validate both directions again with native keyboard focus. |
| Light theme, selected rail entry, either rail | The blue foreground #006CEF on #D6E5F7 gives 3.74 at 10 pt bold. Section accents on #F2F7FD give 4.44. | Review selected text and section accent colors in `NavigationRail.cs` and `StudioPalette.cs`. |
| Overview, outer 420×280, expanded, English | The viewport is 173 px wide. A readout row needs at least 220 px. The synthetic mode text measures 81 px in a 24 px value cell. | Reflow the fixed 190 px caption column in `ReadoutRow.cs` at narrow widths. |
| Overview and Monitor, outer 525×350, expanded, English | The overview mode still needs 81 px in a 50 px value cell. A Monitor readout is 680 px wide in a 278 px viewport. | Check compact readout layouts and the minimum surface width in `MonitorPage.cs`. |
| Datasets, outer 420×280, either rail, English | The study list is 80 px tall in a 70 px viewport after layout settles. | Review the two-row minimum in `DatasetsPage.View.cs` when the viewport is shorter. |
| Replay in both languages and Evaluation in Vietnamese, client 420×280, expanded | The consent check label measures two lines at 40 px high with 24 px available. | Check the checkbox height after wrapping in `ReplayPage.View.cs` and `EvaluationPage.View.cs`. Confirm with native rendering. |
| Devices and compact Map editor, outer 420×280, expanded, English | A 62 px inspector heading has 25 px of viewport height. An 85 px editor note has 34 px. | Review the minimum usable height after the header wraps and allow the page to reflow. |

## Limits

Only offscreen layout and managed selection were tested. Native focus and focus indicators, automatic scrolling with physical Tab, screen readers, keyboard activation, maximization, monitor transitions, other DPI values, high-resolution displays, glyphs, rendered colors, chart painting and screenshots remain pending. So do final host integration, independent review and interactive validation. No live, clinical, camera hardware, recording, or dataset behavior is verified here.

## Combined host regression

The self-test resizes status rows from 480 down to 148 pixels and back across the 200-pixel breakpoint. It compares grouped counter strings and accessibility names to the original values, verifies both labels fit, and counts rendered foreground pixels against a larger reference label. These offscreen checks do not exercise a screen reader.

The production startup run requires all ten pages and checks their English and Vietnamese navigation labels, including the calibration page and its Start action. Run the native PerMonitorV2 build first. For a separate logical 96 DPI layout check, use a fresh output location from the repository root.

```powershell
$out = Join-Path ([IO.Directory]::CreateTempSubdirectory().FullName) 'logical'
dotnet build tests/CSI/Accessibility/Accessibility.csproj -c Release -m:1 -nr:false -p:NuGetAudit=false --source $cache -p:ApplicationHighDpiMode=DpiUnaware --artifacts-path $out
if ($LASTEXITCODE) { throw 'Logical build failed' }
dotnet (Get-Item "$out/bin/Accessibility/release/Csi.Research.AccessibilityChecks.dll").FullName --verbose --logical-96
```

The logical run requires DpiUnaware and 96 device DPI. Record any clamped or unavailable sizes separately. Physical monitor transitions still require desktop inspection.
