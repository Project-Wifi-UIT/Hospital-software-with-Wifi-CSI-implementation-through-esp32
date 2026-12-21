#Requires -Version 7.0
<#
.SYNOPSIS
    Offline, offscreen regression checks for the CSI ticket 05 ClinicalDashboard
    (src/UI/CSI/Clinical/ClinicalDashboard.cs) built on the ticket 01 controls.

.DESCRIPTION
    Isolated synthetic harness. It loads the built Release DLLs by reflection only
    (no project references, no project file changes), creates the internal dashboard
    without showing any window, and asserts:

      0. Input integrity - the 12 ticket-01 control files and the approved fixture
         still match the SHA-256 hashes recorded in verification/05-inputs.csv.
      1. Initial state   - empty status, summary badge and room disclaimer visible.
      2. Bind happy path - room cards from the 01 RoomStatusCard, summary metrics,
         badge, disclaimer and per-card select buttons.
      3. Freshness math  - SyncStatus.Live always uses transport age (Bind) PLUS
         display age (UpdateFreshness); 29.9s/30s boundaries, future samples,
         empty history, negative-age clamping.
      4. Scope rejection - out-of-scope, duplicate, null and invalid-window rooms are
         rejected and surfaced; empty authorized sets are a normal empty state.
      5. Selection       - card click / button click / keyboard-reachable button,
         stale-selection suppression on refresh and on scope change, out-of-scope
         rooms can never be selected.
      6. Refresh keep    - routine re-Bind and UpdateFreshness keep the same card
         instances and HWND handles (focus survives because the handle survives),
         keep the scroll offset and keep the selection; buttons stay tab-reachable.
      7. ShowStatus      - status mode hides cards, keeps badge + disclaimer visible;
         identical status refresh keeps the StatePanel scroll offset (R3), changed
         text or tone resets it.
      8. ClearView       - immediate data clear, disposal, selection reset, metrics
         reset; UpdateFreshness afterwards is a safe no-op.
      9. Wrap discipline - SetWrapWidth is applied only when the available width
         actually changes (application counters), for header and content regions.
     10. Layout matrix   - 779/780/799/800/400/360 px widths: no horizontal overflow,
         header + disclaimer stay visible, offscreen DrawToBitmap rendering works.
     11. Null guards     - ArgumentNullException for null Bind/ShowStatus arguments.
     12. Approved fixture- the shipped tests/CSI/Fixtures/synthetic-fixtures.v1.json
         rooms bind end-to-end with correct freshness and timeline rows.
     13. Resource disposal - handle count stable across repeated lifecycles.
     14. Fleet isolation (R1) - fleet ConsoleAccess is rejected before binding even when
         room names match; prior clinical data, selection and metrics are cleared.
     15. Window/sample validation (R1) - FromUtc <= ServerUtc < UntilUtc enforced;
         pre-shift, future and null history elements reject the room without crashing.
     16. Narrow bounds (R1 clipping) - 520x420/400x500/360x500/320x200 in data and error
         states: header inside dashboard, disclaimer + badge + title inside header,
         real status viewport / room area height, bounded badge text, keyboard-reachable
         overflow regions.
     17. Keyboard (R1) - arrow/PageUp/PageDown/Home/End scroll via the real ProcessCmdKey
         path; overflow regions are tab stops exactly when they overflow; every select
         button stays tab-reachable.
     18. Hidden transitions (R2) - Bind/ShowStatus/ClearView/fleet rejection performed
         while the dashboard is hidden, then revealed: exactly one content panel is
         visible (child Visible assigned directly, not branched on the ancestor-
         reflecting getter) and a visibility-aware hit-test inside the content area
         never lands on the empty card scroll region above the status message.
     19. Accessible names (R2) - each select button's AccessibleName follows the
         selection state (Chọn phòng <room> / Bỏ chọn phòng <room>) across clicks,
         refreshes, scope changes, stale-selection suppression and re-bind, matching
         its visible text.

    Changed expectations vs the R1 review baseline (documented per dispatch):
      - 3d previously expected a future-sample room to bind with a warning card; R1
        requires rejecting the room at Bind, so 3d now asserts rejection + empty metrics.
      - 3e previously expected negative ages clamped to zero (which made stale data
        appear live, contrary to ConsoleContracts.SyncStatus.Live); R1 requires
        rejection, so 3e now asserts ArgumentOutOfRangeException and intact prior data.
      - 7 previously left cards/selection/metrics intact after ShowStatus; R1 requires
        clearing, so 7 now asserts disposal, selection reset and metric reset.
      - The badge now caps its visible text at 64 chars (full text stays in the state
        panel and in the badge AccessibleDescription) so the fixed header cannot grow
        without bound at narrow widths; no existing assertion used a longer badge text.
      - R2: child Visible is assigned directly on data/status transitions instead of
        branching on the Visible getter (which reflects ancestors); previously a
        hide -> status/error -> reveal sequence could leave both Fill panels visible
        with the empty card region winning the hit-test above the message.
      - R2: the select button AccessibleName now tracks the selection action instead of
        staying "Chọn phòng ..." while the visible text reads "Bỏ chọn".

    Synthetic fixtures only: no network, no services, no data access, no hardware,
    no SQL Server. Offscreen checks are NOT interactive evidence: real keyboard
    focus, physical key input, screen readers, monitor/DPI transitions and GDI
    stress remain unverified (focus preservation is evidenced via control-instance
    and HWND-handle identity across refreshes, which is the WinForms mechanism
    that retains focus).

.EXAMPLE
    pwsh -NoProfile -File tests/CSI/Clinical/Invoke-ClinicalDashboardRegression.ps1

    Exit code 0 = all checks passed, 1 = at least one failure.
#>
[CmdletBinding()]
param(
    [string]$BinDir = (Join-Path $PSScriptRoot '..\..\..\src\UI\bin\Release\net10.0-windows')
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$uiDll     = Join-Path $BinDir 'HospitalUsers.dll'
$sharedDll = Join-Path $BinDir 'HospitalApp.Shared.dll'
foreach ($dll in @($uiDll, $sharedDll)) {
    if (-not (Test-Path $dll)) {
        throw "Build output not found: $dll`nRun first: dotnet build src/UI/HospitalUsers.csproj -c Release -m:1 -nr:false -p:NuGetAudit=false"
    }
}

$ui     = [System.Reflection.Assembly]::LoadFrom($uiDll)
$shared = [System.Reflection.Assembly]::LoadFrom($sharedDll)

$instanceFlags = [System.Reflection.BindingFlags]::NonPublic -bor
    [System.Reflection.BindingFlags]::Instance -bor [System.Reflection.BindingFlags]::Public
$staticFlags = [System.Reflection.BindingFlags]::NonPublic -bor
    [System.Reflection.BindingFlags]::Static -bor [System.Reflection.BindingFlags]::Public

$script:checkCount = 0
$script:failures = [System.Collections.Generic.List[string]]::new()

function Assert-Check {
    param([bool]$Condition, [string]$Name, [string]$Detail = '')
    $script:checkCount++
    if ($Condition) {
        Write-Output "PASS  $Name"
    }
    else {
        $script:failures.Add($Name)
        Write-Output "FAIL  $Name$(if ($Detail) { "  [$Detail]" })"
    }
}

function Assert-ThrowsArgumentNull {
    param([scriptblock]$Block, [string]$Name)
    try {
        & $Block
        Assert-Check $false $Name 'no exception thrown'
    }
    catch {
        # PowerShell wraps reflection failures in MethodInvocationException outside
        # TargetInvocationException; walk the whole chain for the guard exception.
        $found = $false
        $cur = $_.Exception
        while ($null -ne $cur) {
            if ($cur -is [System.ArgumentNullException]) { $found = $true; break }
            $cur = $cur.InnerException
        }
        Assert-Check $found $Name "got $($_.Exception.GetType().Name)"
    }
}

function Assert-ThrowsArgumentOutOfRange {
    param([scriptblock]$Block, [string]$Name)
    try {
        & $Block
        Assert-Check $false $Name 'no exception thrown'
    }
    catch {
        $found = $false
        $cur = $_.Exception
        while ($null -ne $cur) {
            if ($cur -is [System.ArgumentOutOfRangeException]) { $found = $true; break }
            $cur = $cur.InnerException
        }
        Assert-Check $found $Name "got $($_.Exception.GetType().Name)"
    }
}

function Get-InstanceField($Object, [string]$Name) {
    $field = $Object.GetType().GetField($Name, $instanceFlags)
    if ($null -eq $field) { throw "Field '$Name' not found on $($Object.GetType().FullName)" }
    # Unary comma: keep IEnumerable values (dictionaries, lists) as single pipeline objects.
    return ,$field.GetValue($Object)
}

# ---- reflected types and methods (dashboard and controls are internal) ----
$assessmentType    = $shared.GetType('Hospital.Csi.Assessment', $true)
$roomSummaryType   = $shared.GetType('Hospital.Csi.RoomSummary', $true)
$consoleAccessType = $shared.GetType('Hospital.Csi.ConsoleAccess', $true)
$dashType          = $ui.GetType('HospitalUsers.Forms.ClinicalDashboard', $true)
$cardType          = $ui.GetType('HospitalUsers.Forms.CsiControls.RoomStatusCard', $true)
$toneType          = $ui.GetType('HospitalUsers.Forms.CsiControls.CsiTone', $true)
$designType        = $ui.GetType('HospitalUsers.Forms.CsiControls.CsiDesign', $true)

$bindMethod       = $dashType.GetMethod('Bind', $instanceFlags)
$updateMethod     = $dashType.GetMethod('UpdateFreshness', $instanceFlags)
$clearMethod      = $dashType.GetMethod('ClearView', $instanceFlags)
$showStatusMethod = $dashType.GetMethod('ShowStatus', $instanceFlags)
$setWrapMethod    = $dashType.GetMethod('SetWrapWidth', $instanceFlags)
$toggleMethod     = $dashType.GetMethod('ToggleSelection', $instanceFlags)
$selectedProp     = $dashType.GetProperty('SelectedRoom', $instanceFlags)
$selectionEvent   = $dashType.GetEvent('SelectionChanged', $instanceFlags)
$onClickMethod    = [System.Windows.Forms.Control].GetMethod('OnClick', $instanceFlags)
$roomDisclaimer   = $designType.GetField('RoomDisclaimer', $staticFlags).GetValue($null)
$blueColor        = $designType.GetField('Blue', $staticFlags).GetValue($null)
$tintMethod       = $designType.GetMethod('Tint', $staticFlags)
$selectedTint     = $tintMethod.Invoke($null, [object[]]@($blueColor, [float]0.90))

$roomListType = [System.Collections.Generic.List``1].MakeGenericType($roomSummaryType)

$neutralTone = [System.Enum]::Parse($toneType, 'Neutral')
$liveTone    = [System.Enum]::Parse($toneType, 'Live')
$warningTone = [System.Enum]::Parse($toneType, 'Warning')
$errorTone   = [System.Enum]::Parse($toneType, 'Error')

function New-Assessment([DateTimeOffset]$At, [string]$State) {
    [System.Activator]::CreateInstance($assessmentType, [object[]]@($At, $State))
}

function New-Room([string]$Name, [DateTimeOffset]$Server, [array]$History,
                  [DateTimeOffset]$From = [DateTimeOffset]::MinValue,
                  [DateTimeOffset]$Until = [DateTimeOffset]::MinValue) {
    if ($From -eq [DateTimeOffset]::MinValue) { $From = $Server.AddHours(-8) }
    if ($Until -eq [DateTimeOffset]::MinValue) { $Until = $Server.AddHours(4) }
    $arr = [System.Array]::CreateInstance($assessmentType, $History.Count)
    for ($i = 0; $i -lt $History.Count; $i++) { $arr.SetValue($History[$i], $i) }
    [System.Activator]::CreateInstance($roomSummaryType, [object[]]@($Name, $From, $Until, $Server, $arr))
}

function New-Access([Guid]$Appointment, [string[]]$Rooms) {
    [System.Activator]::CreateInstance($consoleAccessType, [object[]]@(
        $Appointment, 'StaffNurse', 'clinical', $Rooms, $false, $false))
}

function New-FleetAccess([Guid]$Appointment, [string[]]$Rooms) {
    # Fleet scope exactly as API CsiConsole.Access builds it (fleet = true).
    [System.Activator]::CreateInstance($consoleAccessType, [object[]]@(
        $Appointment, 'DeviceTechnician', 'ward-a', $Rooms, $true, $true))
}

function New-RoomList([array]$Rooms) {
    $list = [System.Activator]::CreateInstance($roomListType)
    foreach ($r in $Rooms) { $list.Add($r) }
    return ,$list
}

function New-Dashboard([int]$Width = 800, [int]$Height = 600) {
    # Parentless container keeps the visible chain alive so CanSelect stays true offscreen.
    $container = [System.Windows.Forms.Panel]::new()
    $container.Size = [System.Drawing.Size]::new($Width, $Height)
    $dash = [System.Activator]::CreateInstance($dashType, $true)
    $dash.Dock = [System.Windows.Forms.DockStyle]::Fill
    $container.Controls.Add($dash)
    $container.CreateControl()
    $script:selectionEvents = 0
    $handler = [System.EventHandler]{ param($s, $e) $script:selectionEvents++ }
    $selectionEvent.AddEventHandler($dash, $handler)
    return @{ Container = $container; Dash = $dash }
}

function Settle-Layout($Hosted) {
    $dash = $Hosted.Dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    $header = Get-InstanceField $dash 'header'
    foreach ($pass in 1..2) {
        $null = $Hosted.Container.PerformLayout()
        $null = $dash.PerformLayout()
        $null = $header.PerformLayout()
        $null = $scroll.PerformLayout()
    }
}

function Invoke-Bind($Dash, $Access, $Rooms, [TimeSpan]$Age) {
    # Function output reaches here PSObject-wrapped; reflection needs the base objects.
    if ($Access -is [System.Management.Automation.PSObject]) { $Access = $Access.BaseObject }
    if ($Rooms -is [System.Management.Automation.PSObject]) { $Rooms = $Rooms.BaseObject }
    $null = $bindMethod.Invoke($Dash, [object[]]@($Access, $Rooms, $Age))
}

function Get-Cards($Dash) { Get-InstanceField $Dash 'cards' }

function Get-Entry($Dash, [string]$Room) {
    $cards = Get-Cards $Dash
    if ($cards.ContainsKey($Room)) { return $cards[$Room] }
    return $null
}

function Get-EntryCard($Entry)   { return $Entry.GetType().GetProperty('Card').GetValue($Entry) }
function Get-EntryButton($Entry) { return $Entry.GetType().GetProperty('SelectButton').GetValue($Entry) }
function Get-EntryWrap($Entry)   { return $Entry.GetType().GetField('WrapWidth').GetValue($Entry) }

function Get-DotTone($Owner) {
    $dot = Get-InstanceField $Owner 'dot'
    $prop = $dot.GetType().GetProperty('Tone', $instanceFlags)
    return $prop.GetValue($dot).ToString()
}

function Get-CardFreshness($Card) {
    $freshness = $cardType.GetProperty('Freshness').GetValue($Card)
    return @{ Text = $freshness.AccessibleDescription; Tone = Get-DotTone $freshness }
}

function Get-CardHeading($Card) { return (Get-InstanceField $Card 'heading').Text }

function Get-Badge($Dash) {
    $badge = Get-InstanceField $Dash 'badge'
    $label = Get-InstanceField $badge 'label'
    return @{ Text = $label.Text; Tone = Get-DotTone $badge; Control = $badge }
}

function Get-State($Dash) {
    $panel = Get-InstanceField $Dash 'statePanel'
    $message = Get-InstanceField $panel 'message'
    $scroll = Get-InstanceField $panel 'scrollHost'
    return @{ Text = $message.Text; Panel = $panel; ScrollHost = $scroll; Tone = Get-DotTone $panel }
}

function Get-Metric($Dash, [string]$Field) {
    $m = Get-InstanceField $Dash $Field
    return @{
        Title  = (Get-InstanceField $m 'title').Text
        Value  = (Get-InstanceField $m 'value').Text
        Detail = (Get-InstanceField $m 'detail').Text
    }
}

function Get-ScrollOffsetY($ScrollHost) { return -$ScrollHost.AutoScrollPosition.Y }

function Invoke-CardClick($Control) {
    $null = $onClickMethod.Invoke($Control, [object[]]@([System.EventArgs]::Empty))
}

function Invoke-KeyDown($Control, [System.Windows.Forms.Keys]$Key) {
    # Invoke the real WM_KEYDOWN path (ProcessCmdKey) via reflection: genuine keyboard
    # reachability evidence offscreen, not just attribute checks.
    $msg = [System.Windows.Forms.Message]::Create([IntPtr]::Zero, 0x0100, [IntPtr][int]$Key, [IntPtr]::Zero)
    $args = @($msg, $Key)
    $method = $Control.GetType().GetMethod('ProcessCmdKey', $instanceFlags)
    if ($null -eq $method) { throw "ProcessCmdKey not found on $($Control.GetType().FullName)" }
    return $method.Invoke($Control, $args)
}

function Count-DistinctColors($Bmp, $Region) {
    $seen = @{}
    for ($y = $Region.Top; $y -lt $Region.Bottom; $y += 3) {
        for ($x = $Region.Left; $x -lt $Region.Right; $x += 3) {
            $seen[$Bmp.GetPixel($x, $y).ToArgb()] = $true
        }
    }
    return $seen.Count
}

# R2: hit-test that models real mouse input. Native hit-testing skips hidden windows,
# but the default GetChildAtPoint overload does NOT skip invisible children, so the
# Invisible skip flag is passed explicitly (enum resolved by reflection; its name
# differs between .NET Framework and modern .NET).
$hitTestOverload = [System.Windows.Forms.Control].GetMethods() |
    Where-Object { $_.Name -eq 'GetChildAtPoint' -and $_.GetParameters().Count -eq 2 } |
    Select-Object -First 1
$hitSkipEnum = $hitTestOverload.GetParameters()[1].ParameterType
$hitSkipInvisible = [Enum]::Parse($hitSkipEnum, 'Invisible')

function Get-VisibleChildAtPoint($Dash, [System.Drawing.Point]$Point) {
    return $hitTestOverload.Invoke($Dash, [object[]]@($Point, $hitSkipInvisible))
}

function Get-HitName($Hit) {
    if ($null -eq $Hit) { return 'null' }
    return $Hit.GetType().Name
}

function Assert-SelectionNameInvariant($Dash, [string]$Name) {
    # R2: every card button must announce the action matching the current selection
    # state, and the accessible name must start with the visible button text (screen
    # readers announce AccessibleName, not Text).
    $ok = $true
    $detail = ''
    $selected = $selectedProp.GetValue($Dash)
    foreach ($key in (Get-Cards $Dash).Keys) {
        $b = Get-EntryButton (Get-Entry $Dash $key)
        $expect = if ($key -eq $selected) { "Bỏ chọn phòng $key" } else { "Chọn phòng $key" }
        if ($b.AccessibleName -ne $expect -or -not $b.AccessibleName.StartsWith($b.Text)) {
            $ok = $false
            $detail = "room=$key name=$($b.AccessibleName) text=$($b.Text) selected=$selected"
        }
    }
    Assert-Check $ok $Name $detail
}

$server = [DateTimeOffset]::new(2026, 1, 15, 8, 5, 0, [TimeSpan]::Zero)
$apptA = [Guid]::Parse('aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')
$apptB = [Guid]::Parse('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb')

Write-Output 'ClinicalDashboard regression harness (offline, offscreen, synthetic fixtures only)'
Write-Output "Root: $root"
Write-Output "BinDir: $BinDir"
Write-Output ''

# ===================== 0. Input integrity (approved hashes) =====================
Write-Output '[0] Input integrity: ticket-01 controls and fixture match verification/05-inputs.csv'
$expectedHashes = @{
    'src/UI/CSI/Controls/ActivityTimeline.cs'    = 'B501D16F1B19824875B0BF8A2C02112A05A10771BD720C7B83EAF248E602BAC9'
    'src/UI/CSI/Controls/ConnectionBadge.cs'     = 'F850525611D57ABD3C56E8D6EB20151C860D857762A20A3090F69FB7E15F1F7C'
    'src/UI/CSI/Controls/CsiCard.cs'             = '190967BFC26B9FEFC563DA8D2ED0D01C86D1608EB39B400EF4769FA37073ECB3'
    'src/UI/CSI/Controls/CsiDesign.cs'           = 'A9BDBA534A36AD6147F02D4A1ECC5EDE481E90DA1F3827CA8CB2503F12B39A9E'
    'src/UI/CSI/Controls/CsiTone.cs'             = '66F132DC0420D919E5144031359E1BD52D2A72589FBC27ABCFEC8746BE26382A'
    'src/UI/CSI/Controls/DeviceStatusCard.cs'    = '2548C61D1BFC32E21CAC28B284D240AE9A11E1A785900EC603A7DAC60D2166A4'
    'src/UI/CSI/Controls/MetricCard.cs'          = '50EAE04F7F7015958DE8DFADED7E04617049C68E19FB2F691E68A328EC4ECF69'
    'src/UI/CSI/Controls/RoomStatusCard.cs'      = '439B7052D62AB54D819D1A01CB0DC4CA276CD542477DA919F9A15FA55F433CE0'
    'src/UI/CSI/Controls/StatePanel.cs'          = '74C40F7672C9BC49DA051F336F000798F6FB1E4B6BBA5E94728A60287F9D0456'
    'src/UI/CSI/Controls/StatusIndicator.cs'     = '5E6BF2B7F186939B8312CF934162AB895B2AC42D5B759B8EBB48210CCBC84B14'
    'src/UI/CSI/Controls/ToneDot.cs'             = '5E48E3B2545103F9CA39B904B6E5E3C4DE8E00426226DD07E33195E12721EBA9'
    'src/UI/CSI/Controls/TransparentFlowPanel.cs' = '17455D8B33484E2F7D45F82DA6A1764427FF98643C19217534DAA4E21A900532'
    'tests/CSI/Fixtures/synthetic-fixtures.v1.json' = '8E591AE9853160C78E81559F4B0E4BD1D3CB5449C78A71DE0F055420097298C9'
}
foreach ($rel in $expectedHashes.Keys | Sort-Object) {
    $path = Join-Path $root $rel
    if (-not (Test-Path $path)) {
        Assert-Check $false "integrity: $rel exists" 'file missing'
        continue
    }
    $actual = (Get-FileHash -Algorithm SHA256 $path).Hash
    Assert-Check ($actual -eq $expectedHashes[$rel]) "integrity: $rel unchanged" "hash=$actual"
}

# ===================== 1. Initial state =====================
Write-Output ''
Write-Output '[1] Initial state: empty status, badge and disclaimer visible'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    Settle-Layout $hosted
    $state = Get-State $dash
    $badge = Get-Badge $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    $disclaimer = Get-InstanceField $dash 'disclaimer'
    Assert-Check ($state.Panel.Visible) 'initial: state panel visible'
    Assert-Check (-not $scroll.Visible) 'initial: card scroll region hidden'
    Assert-Check ($state.Text -eq 'Chưa có dữ liệu') 'initial: state text is empty-data notice' "text=$($state.Text)"
    Assert-Check ($state.Tone -eq 'Neutral') 'initial: state tone neutral' "tone=$($state.Tone)"
    Assert-Check ($badge.Text -eq 'Chưa có dữ liệu' -and $badge.Tone -eq 'Neutral') `
        'initial: summary badge shows empty-data neutral' "text=$($badge.Text) tone=$($badge.Tone)"
    Assert-Check ($badge.Control.Visible) 'initial: summary badge visible'
    Assert-Check ($disclaimer.Visible -and $disclaimer.Text -eq $roomDisclaimer) `
        'initial: room-only disclaimer visible with approved text' "text=$($disclaimer.Text)"
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'initial: no room cards'
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'initial: no selection'
    Assert-Check (-not [string]::IsNullOrWhiteSpace($dash.AccessibleName)) 'initial: accessible name set'
}
finally { $hosted.Container.Dispose() }

# ===================== 2. Bind happy path =====================
Write-Output ''
Write-Output '[2] Bind happy path: cards, metrics, badge, disclaimer, select buttons'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('WardA-101', 'WardA-102'))
    $room1 = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $room2 = New-Room 'WardA-102' $server @()
    Invoke-Bind $dash $access (New-RoomList @($room1, $room2)) ([TimeSpan]::FromMilliseconds(200))
    Settle-Layout $hosted

    $cards = Get-Cards $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    $state = Get-State $dash
    Assert-Check ($cards.Count -eq 2) 'bind: two room cards created' "count=$($cards.Count)"
    Assert-Check ($scroll.Visible -and -not $state.Panel.Visible) 'bind: data mode shows cards, hides state panel'
    # R2: a visibility-aware hit-test inside the content area lands on the card scroll
    # region, never on the hidden status panel.
    $contentPoint = [System.Drawing.Point]::new($scroll.Bounds.Left + 35, $scroll.Bounds.Top + 15)
    $hit = Get-VisibleChildAtPoint $dash $contentPoint
    Assert-Check ([object]::ReferenceEquals($hit, $scroll)) `
        'bind: visible hit-test inside content area lands on the card scroll region' "hit=$(Get-HitName $hit)"
    $e1 = Get-Entry $dash 'WardA-101'
    $e2 = Get-Entry $dash 'WardA-102'
    $c1 = Get-EntryCard $e1
    $c2 = Get-EntryCard $e2
    Assert-Check ((Get-CardHeading $c1) -eq 'Phòng WardA-101') 'bind: card heading follows room' "heading=$(Get-CardHeading $c1)"
    Assert-Check ((Get-CardHeading $c2) -eq 'Phòng WardA-102') 'bind: second card heading follows room'
    $f1 = Get-CardFreshness $c1
    Assert-Check ($f1.Text -match '^Đang đồng bộ' -and $f1.Tone -eq 'Live') `
        'bind: 2s sample + 200ms transport is live' "text=$($f1.Text) tone=$($f1.Tone)"
    $f2 = Get-CardFreshness $c2
    Assert-Check ($f2.Text -eq 'Chưa có dữ liệu' -and $f2.Tone -eq 'Neutral') `
        'bind: empty history shows no-data neutral' "text=$($f2.Text) tone=$($f2.Tone)"
    $badge = Get-Badge $dash
    Assert-Check ($badge.Text -eq '1/2 phòng cập nhật trong 30 giây' -and $badge.Tone -eq 'Warning') `
        'bind: summary badge counts live rooms' "text=$($badge.Text) tone=$($badge.Tone)"
    $mRooms = Get-Metric $dash 'metricRooms'
    Assert-Check ($mRooms.Value -eq '2' -and $mRooms.Detail -eq 'Tất cả phòng đều trong phạm vi') `
        'bind: room metric shows accepted count' "value=$($mRooms.Value) detail=$($mRooms.Detail)"
    $mLive = Get-Metric $dash 'metricLive'
    Assert-Check ($mLive.Value -eq '1') 'bind: live metric counts live rooms' "value=$($mLive.Value)"
    $mLatest = Get-Metric $dash 'metricLatest'
    Assert-Check ($mLatest.Value -ne '—' -and $mLatest.Value -ne '') 'bind: latest-sample metric populated' "value=$($mLatest.Value)"
    $disclaimer = Get-InstanceField $dash 'disclaimer'
    Assert-Check ($disclaimer.Visible -and $badge.Control.Visible) 'bind: disclaimer and badge stay visible in data mode'
    $b1 = Get-EntryButton $e1
    $actions = $cardType.GetProperty('Actions').GetValue($c1)
    Assert-Check ($null -ne $b1 -and $actions.Controls.Contains($b1)) 'bind: select button hosted in card Actions region'
    Assert-Check ($b1.Text -eq 'Chọn phòng' -and $b1.TabStop -and $b1.CanSelect) `
        'bind: select button is tab-reachable with default label' "text=$($b1.Text) tabstop=$($b1.TabStop) canselect=$($b1.CanSelect)"
}
finally { $hosted.Container.Dispose() }

# ===================== 3. Freshness math =====================
Write-Output ''
Write-Output '[3] Freshness: transport age (Bind) plus display age (UpdateFreshness)'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1'))

    # 3a. 29.9s sample: live with zero transport, stale once 200ms transport is included.
    $room = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-29.9) 'motion'))
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::Zero)
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Đang đồng bộ' -and $f.Tone -eq 'Live') `
        'freshness: 29.9s sample with zero age is live' "text=$($f.Text) tone=$($f.Tone)"
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::FromMilliseconds(200))
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Dữ liệu cũ' -and $f.Tone -eq 'Warning') `
        'freshness: 29.9s sample + 200ms transport is stale (transport included at Bind)' "text=$($f.Text) tone=$($f.Tone)"

    # 3b. Display age accumulates on top of transport age.
    $room = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-25) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::Zero)
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(4)))
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Đang đồng bộ') 'freshness: 25s + 4s display = 29s still live' "text=$($f.Text)"
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(5.5)))
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Dữ liệu cũ' -and $f.Tone -eq 'Warning') `
        'freshness: 25s + 5.5s display = 30.5s stale' "text=$($f.Text) tone=$($f.Tone)"

    # 3c. Sum, not max: transport 1.5s + display 1s must cross the boundary together.
    $room = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-28) 'motion'))
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::FromSeconds(1.5))
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Đang đồng bộ') 'freshness: 28s + 1.5s transport = 29.5s live' "text=$($f.Text)"
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(1)))
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Dữ liệu cũ') `
        'freshness: transport 1.5s + display 1s sum to 30.5s stale (not max)' "text=$($f.Text)"

    # 3d. R1 shift isolation: a room whose history contains a future sample is rejected at
    # Bind (previously it rendered and could count as live). Changed expectation vs the
    # R1 baseline, documented in the header: the old test expected a warning card.
    $room = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(5) 'motion'))
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'freshness: future-sample room rejected at Bind, no card'
    $state = Get-State $dash
    Assert-Check ($state.Text -eq 'Không có dữ liệu phòng hợp lệ trong phạm vi.' -and $state.Tone -eq 'Warning') `
        'freshness: all-rejected bind shows invalid-data warning' "text=$($state.Text) tone=$($state.Tone)"
    $mLatest = Get-Metric $dash 'metricLatest'
    Assert-Check ($mLatest.Value -eq '—') 'freshness: future sample never populates the latest metric' "value=$($mLatest.Value)"
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::Zero))
    $badge = Get-Badge $dash
    Assert-Check ($badge.Tone -ne 'Live') 'freshness: rejected future sample never becomes live' "tone=$($badge.Tone)"

    # 3d2. Mixed history: only the invalid room is rejected; metrics count valid samples only.
    $good = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $bad = New-Room 'R2' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'), (New-Assessment $server.AddSeconds(5) 'motion'))
    $access2 = New-Access $apptA ([string[]]@('R1', 'R2'))
    Invoke-Bind $dash $access2 (New-RoomList @($good, $bad)) ([TimeSpan]::Zero)
    $cards = Get-Cards $dash
    Assert-Check ($cards.Count -eq 1 -and $cards.ContainsKey('R1') -and -not $cards.ContainsKey('R2')) `
        'freshness: mixed valid/invalid history rejects only the invalid room' "count=$($cards.Count)"
    $mLive = Get-Metric $dash 'metricLive'
    Assert-Check ($mLive.Value -eq '1') 'freshness: live count excludes the rejected room' "value=$($mLive.Value)"
    $mLatest = Get-Metric $dash 'metricLatest'
    Assert-Check ($mLatest.Value -ne '—') 'freshness: latest metric uses the valid sample only' "value=$($mLatest.Value)"
    $mRooms = Get-Metric $dash 'metricRooms'
    Assert-Check ($mRooms.Detail -match 'Từ chối 1') 'freshness: rejection surfaced in room metric' "detail=$($mRooms.Detail)"

    # 3e. R1: negative ages are REJECTED (previously clamped to zero, which made stale data
    # appear live contrary to ConsoleContracts.SyncStatus.Live elapsed >= 0). Changed
    # expectation vs the R1 baseline, documented in the header.
    $room = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::Zero)
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Đang đồng bộ') 'freshness: valid zero-age bind is live (baseline)' "text=$($f.Text)"
    Assert-ThrowsArgumentOutOfRange {
        $null = $bindMethod.Invoke($dash, [object[]]@($access, (New-RoomList @($room)), [TimeSpan]::FromSeconds(-5)))
    } 'freshness: negative Bind age rejected with ArgumentOutOfRangeException'
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Đang đồng bộ') 'freshness: rejected negative Bind leaves prior valid data intact' "text=$($f.Text)"
    Assert-ThrowsArgumentOutOfRange {
        $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(-1)))
    } 'freshness: negative UpdateFreshness age rejected with ArgumentOutOfRangeException'
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -match '^Đang đồng bộ') 'freshness: rejected negative update leaves freshness unchanged' "text=$($f.Text)"

    # 3f. Empty history stays no-data under freshness updates.
    $room = New-Room 'R1' $server @()
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::Zero)
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(10)))
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Text -eq 'Chưa có dữ liệu' -and $f.Tone -eq 'Neutral') `
        'freshness: empty history stays neutral no-data after update' "text=$($f.Text) tone=$($f.Tone)"

    # 3g. R1 overflow: extreme ages saturate instead of throwing OverflowException, and the
    # valid sample still feeds the latest metric.
    $room = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($room)) ([TimeSpan]::MaxValue)
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Tone -eq 'Warning' -and $f.Text -match '^Dữ liệu cũ') `
        'freshness: MaxValue transport age is stale, never live, no overflow' "text=$($f.Text) tone=$($f.Tone)"
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::MaxValue))
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Tone -eq 'Warning' -and $f.Text -match '^Dữ liệu cũ') `
        'freshness: MaxValue transport + MaxValue display saturates without overflow' "text=$($f.Text) tone=$($f.Tone)"
    $mLatest = Get-Metric $dash 'metricLatest'
    Assert-Check ($mLatest.Value -ne '—') 'freshness: latest metric still shows the valid sample under extreme age' "value=$($mLatest.Value)"
    $badge = Get-Badge $dash
    Assert-Check ($badge.Tone -eq 'Warning') 'freshness: badge never claims live under extreme age' "tone=$($badge.Tone)"
}
finally { $hosted.Container.Dispose() }

# ===================== 4. Scope rejection and empty states =====================
Write-Output ''
Write-Output '[4] Scope rejection: out-of-scope, duplicate, null, invalid-window rooms'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash

    # 4a. Out-of-scope room is rejected and surfaced in the metric detail.
    $access = New-Access $apptA ([string[]]@('WardA-101'))
    $inScope = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $outScope = New-Room 'WardA-999' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($inScope, $outScope)) ([TimeSpan]::Zero)
    $cards = Get-Cards $dash
    Assert-Check ($cards.Count -eq 1 -and $cards.ContainsKey('WardA-101') -and -not $cards.ContainsKey('WardA-999')) `
        'scope: out-of-scope room gets no card' "count=$($cards.Count)"
    $mRooms = Get-Metric $dash 'metricRooms'
    Assert-Check ($mRooms.Detail -match 'Từ chối 1') 'scope: rejection surfaced in room metric' "detail=$($mRooms.Detail)"

    # 4b. Invalid time window (Until <= From) is rejected; all-rejected shows warning state.
    $badWindow = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet')) `
        -From $server -Until $server
    Invoke-Bind $dash $access (New-RoomList @($badWindow)) ([TimeSpan]::Zero)
    $state = Get-State $dash
    $badge = Get-Badge $dash
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'scope: invalid-window room gets no card'
    Assert-Check ($state.Text -eq 'Không có dữ liệu phòng hợp lệ trong phạm vi.' -and $state.Tone -eq 'Warning') `
        'scope: all-rejected shows invalid-data warning' "text=$($state.Text) tone=$($state.Tone)"
    Assert-Check ($badge.Text -eq 'Dữ liệu không hợp lệ' -and $badge.Tone -eq 'Warning') `
        'scope: badge mirrors invalid-data warning' "text=$($badge.Text) tone=$($badge.Tone)"

    # 4c. Duplicate room entries: first wins, rest rejected.
    $dup1 = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $dup2 = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-3) 'motion'))
    Invoke-Bind $dash $access (New-RoomList @($dup1, $dup2)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 1) 'scope: duplicate room collapsed to one card'
    $mRooms = Get-Metric $dash 'metricRooms'
    Assert-Check ($mRooms.Detail -match 'Từ chối 1') 'scope: duplicate rejection surfaced' "detail=$($mRooms.Detail)"

    # 4d. Empty authorized set is a normal neutral empty state; header stays visible.
    $emptyAccess = New-Access $apptA ([string[]]@())
    Invoke-Bind $dash $emptyAccess (New-RoomList @($inScope)) ([TimeSpan]::Zero)
    $state = Get-State $dash
    $badge = Get-Badge $dash
    $disclaimer = Get-InstanceField $dash 'disclaimer'
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'scope: empty authorized set shows no cards'
    Assert-Check ($state.Text -eq 'Không có phòng trong phạm vi được cấp.' -and $state.Tone -eq 'Neutral') `
        'scope: empty authorized set is neutral empty state' "text=$($state.Text) tone=$($state.Tone)"
    Assert-Check ($badge.Text -eq 'Không có dữ liệu' -and $badge.Tone -eq 'Neutral') `
        'scope: badge shows neutral empty' "text=$($badge.Text)"
    Assert-Check ($disclaimer.Visible -and $badge.Control.Visible) `
        'scope: disclaimer and badge remain visible in empty state'

    # 4e. Authorized but empty response list.
    Invoke-Bind $dash $access (New-RoomList @()) ([TimeSpan]::Zero)
    $state = Get-State $dash
    Assert-Check ($state.Text -eq 'Không có dữ liệu phòng.' -and $state.Tone -eq 'Neutral') `
        'scope: empty response list shows neutral no-data' "text=$($state.Text) tone=$($state.Tone)"

    # 4f. Null room entry is rejected, valid sibling still binds.
    $list = New-RoomList @($null, $inScope)
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 1) 'scope: null room entry rejected, valid room binds'
    $mRooms = Get-Metric $dash 'metricRooms'
    Assert-Check ($mRooms.Detail -match 'Từ chối 1') 'scope: null rejection surfaced' "detail=$($mRooms.Detail)"
}
finally { $hosted.Container.Dispose() }

# ===================== 5. Selection =====================
Write-Output ''
Write-Output '[5] Selection: click, button, stale suppression, scope change, out-of-scope guard'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1', 'R2'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $r2 = New-Room 'R2' $server @((New-Assessment $server.AddSeconds(-2) 'motion'))
    $list = New-RoomList @($r1, $r2)
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    Settle-Layout $hosted

    # 5a. Clicking the card surface selects; tint + button label + event follow.
    $e1 = Get-Entry $dash 'R1'
    $c1 = Get-EntryCard $e1
    $b1 = Get-EntryButton $e1
    Invoke-CardClick $c1
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R1') 'select: card click selects room' "selected=$($selectedProp.GetValue($dash))"
    Assert-Check ($script:selectionEvents -eq 1) 'select: SelectionChanged fired once' "events=$script:selectionEvents"
    Assert-Check ($c1.BackColor.ToArgb() -eq $selectedTint.ToArgb()) 'select: selected card uses tint background'
    Assert-Check ($b1.Text -eq 'Bỏ chọn') 'select: button label switches to deselect' "text=$($b1.Text)"
    Assert-SelectionNameInvariant $dash 'select: accessible names match the selection state'

    # 5a2. Clicking a descendant label also selects (whole card clickable outside Actions).
    Invoke-CardClick $c1
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'select: second click deselects' "selected=$($selectedProp.GetValue($dash))"
    $heading = Get-InstanceField $c1 'heading'
    Invoke-CardClick $heading
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R1') 'select: descendant label click selects too'

    # 5b. Button click toggles as well.
    $b1.PerformClick()
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'select: button click deselects when selected'
    $b1.PerformClick()
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R1') 'select: button click selects'
    $eventsBefore = $script:selectionEvents

    # 5c. Stale selection suppressed when the room leaves the refreshed list.
    $oldCard = $c1
    $r2only = New-RoomList @($r2)
    Invoke-Bind $dash $access $r2only ([TimeSpan]::Zero)
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'select: stale selection suppressed on refresh' "selected=$($selectedProp.GetValue($dash))"
    Assert-Check ($script:selectionEvents -gt $eventsBefore) 'select: suppression raises SelectionChanged'
    Assert-Check ($oldCard.IsDisposed) 'select: removed room card disposed immediately'
    Assert-Check (-not (Get-Cards $dash).ContainsKey('R1')) 'select: removed room has no card'

    # 5d. Scope change (new appointment) clears selection and rebuilds cards.
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    $e2 = Get-Entry $dash 'R2'
    $b2 = Get-EntryButton $e2
    $b2.PerformClick()
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R2') 'select: selection works before scope change'
    $oldR2Card = Get-EntryCard $e2
    $accessB = New-Access $apptB ([string[]]@('R1', 'R2'))
    $eventsBefore = $script:selectionEvents
    Invoke-Bind $dash $accessB $list ([TimeSpan]::Zero)
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'select: scope change clears selection' "selected=$($selectedProp.GetValue($dash))"
    Assert-Check ($script:selectionEvents -gt $eventsBefore) 'select: scope-change clearing raises SelectionChanged'
    Assert-Check ($oldR2Card.IsDisposed) 'select: scope change disposes old cards immediately'
    Assert-Check ((Get-Cards $dash).Count -eq 2) 'select: new scope cards rebuilt'
    Assert-SelectionNameInvariant $dash 'select: accessible names reset after scope change'

    # 5e. Out-of-scope / unknown rooms can never be selected programmatically.
    $eventsBefore = $script:selectionEvents
    $null = $toggleMethod.Invoke($dash, [object[]]@('WardA-999'))
    Assert-Check ($null -eq $selectedProp.GetValue($dash) -and $script:selectionEvents -eq $eventsBefore) `
        'select: unknown room cannot be selected'

    # 5f. Selection is inert while a status is shown.
    $null = $showStatusMethod.Invoke($dash, [object[]]@('Đang tải…', $neutralTone))
    $null = $toggleMethod.Invoke($dash, [object[]]@('R1'))
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'select: no selection while status mode active'
}
finally { $hosted.Container.Dispose() }

# ===================== 6. Refresh preservation =====================
Write-Output ''
Write-Output '[6] Refresh: same instances/handles, scroll offset, selection, tab reachability'
$hosted = New-Dashboard 800 400
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1', 'R2', 'R3', 'R4', 'R5', 'R6'))
    $rooms = @()
    foreach ($n in 1..6) {
        $rooms += New-Room "R$n" $server @(
            (New-Assessment $server.AddSeconds(-2) 'quiet'),
            (New-Assessment $server.AddSeconds(-70) 'motion'),
            (New-Assessment $server.AddSeconds(-140) 'ambiguous'))
    }
    $list = New-RoomList $rooms
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    Settle-Layout $hosted

    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($scroll.DisplayRectangle.Height -gt $scroll.ClientSize.Height) `
        'refresh: fixture overflows vertically for scroll testing' "display=$($scroll.DisplayRectangle.Height) client=$($scroll.ClientSize.Height)"

    $e3 = Get-Entry $dash 'R3'
    $b3 = Get-EntryButton $e3
    $b3.PerformClick()
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R3') 'refresh: selection active before refresh'

    $scroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 80)
    $offset0 = Get-ScrollOffsetY $scroll
    Assert-Check ($offset0 -gt 0) 'refresh: fixture scrolled to non-zero offset' "offset=$offset0"

    $handlesBefore = @{}
    foreach ($name in @('R1', 'R2', 'R3', 'R4', 'R5', 'R6')) {
        $e = Get-Entry $dash $name
        $handlesBefore[$name] = @{
            Card   = Get-EntryCard $e
            Button = Get-EntryButton $e
            Handle = (Get-EntryButton $e).Handle
        }
    }

    # Routine refresh: same appointment, same rooms, new transport age.
    Invoke-Bind $dash $access $list ([TimeSpan]::FromMilliseconds(500))
    Settle-Layout $hosted

    $sameInstances = $true; $sameHandles = $true; $notDisposed = $true
    foreach ($name in $handlesBefore.Keys) {
        $e = Get-Entry $dash $name
        if (-not [object]::ReferenceEquals($handlesBefore[$name].Card, (Get-EntryCard $e))) { $sameInstances = $false }
        $btn = Get-EntryButton $e
        if (-not [object]::ReferenceEquals($handlesBefore[$name].Button, $btn)) { $sameInstances = $false }
        if ($btn.Handle -ne $handlesBefore[$name].Handle) { $sameHandles = $false }
        if ($btn.IsDisposed) { $notDisposed = $false }
    }
    Assert-Check $sameInstances 'refresh: re-Bind keeps the same card and button instances'
    Assert-Check $sameHandles 'refresh: re-Bind keeps the same HWND handles (focus survives via handle identity)'
    Assert-Check $notDisposed 'refresh: no focused-subtree control disposed during routine refresh'
    Assert-Check ((Get-ScrollOffsetY $scroll) -eq $offset0) `
        'refresh: scroll offset preserved across re-Bind' "offset=$(Get-ScrollOffsetY $scroll) expected=$offset0"
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R3') 'refresh: selection preserved across re-Bind'

    # Freshness-only update must not disturb anything either.
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(2)))
    Assert-Check ((Get-ScrollOffsetY $scroll) -eq $offset0) 'refresh: UpdateFreshness keeps scroll offset'
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R3') 'refresh: UpdateFreshness keeps selection'
    $e3After = Get-Entry $dash 'R3'
    Assert-Check ([object]::ReferenceEquals($b3, (Get-EntryButton $e3After))) 'refresh: UpdateFreshness keeps button instance'
    Assert-SelectionNameInvariant $dash 'refresh: accessible names stay synced across refresh and freshness update'

    # Keyboard reachability attributes (real key input is out of scope offscreen).
    $btn = Get-EntryButton (Get-Entry $dash 'R1')
    Assert-Check ($btn.TabStop -and $btn.CanSelect -and $btn.Visible) `
        'refresh: select buttons remain tab-reachable (TabStop+CanSelect+Visible)'
    Assert-Check ($btn.AccessibleName -match 'R1') 'refresh: select button has accessible name' "name=$($btn.AccessibleName)"
    $actions = $cardType.GetProperty('Actions').GetValue((Get-EntryCard (Get-Entry $dash 'R1')))
    Assert-Check ($actions.Controls.Contains($btn)) 'refresh: Actions region still hosts the same button'
}
finally { $hosted.Container.Dispose() }

# ===================== 7. ShowStatus =====================
Write-Output ''
Write-Output '[7] ShowStatus: status mode, visible header, identical-refresh scroll keep'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($r1)) ([TimeSpan]::Zero)

    # R1 failure clearing: select the room first so ShowStatus must clear real retained state.
    $e1 = Get-Entry $dash 'R1'
    $c1 = Get-EntryCard $e1
    (Get-EntryButton $e1).PerformClick()
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R1') 'status: selection active before failure'
    $eventsBefore = $script:selectionEvents

    $null = $showStatusMethod.Invoke($dash, [object[]]@('Mất kết nối đến máy chủ. Vui lòng thử lại.', $errorTone))
    $state = Get-State $dash
    $badge = Get-Badge $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    $disclaimer = Get-InstanceField $dash 'disclaimer'
    $header = Get-InstanceField $dash 'header'
    Assert-Check ($state.Panel.Visible -and -not $scroll.Visible) 'status: state panel replaces cards'
    # R2: a visibility-aware hit-test inside the content area must land on the status
    # panel, never on the (empty) card scroll region above it.
    Settle-Layout $hosted
    $contentPoint = [System.Drawing.Point]::new($state.Panel.Bounds.Left + 35, $state.Panel.Bounds.Top + 15)
    $hit = Get-VisibleChildAtPoint $dash $contentPoint
    Assert-Check ([object]::ReferenceEquals($hit, $state.Panel)) `
        'status: visible hit-test inside content area lands on the status panel' "hit=$(Get-HitName $hit)"
    Assert-Check ($state.Text -eq 'Mất kết nối đến máy chủ. Vui lòng thử lại.' -and $state.Tone -eq 'Error') `
        'status: message and tone applied' "text=$($state.Text) tone=$($state.Tone)"
    Assert-Check ($badge.Text -eq 'Mất kết nối đến máy chủ. Vui lòng thử lại.' -and $badge.Tone -eq 'Error') `
        'status: summary badge mirrors status' "text=$($badge.Text) tone=$($badge.Tone)"
    Assert-Check ($disclaimer.Visible -and $badge.Control.Visible -and $header.Bounds.Top -eq 0) `
        'status: disclaimer, badge and header remain visible'
    Assert-Check (-not (Get-InstanceField $dash 'dataMode')) 'status: data mode cleared'

    # R1: ShowStatus clears retained data and selection (previously left intact).
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'status: ShowStatus clears retained room cards'
    Assert-Check ($c1.IsDisposed) 'status: cleared cards disposed immediately'
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'status: ShowStatus clears the selected room'
    Assert-Check ($script:selectionEvents -gt $eventsBefore) 'status: clearing selection raises SelectionChanged'
    $mRooms = Get-Metric $dash 'metricRooms'
    $mLive = Get-Metric $dash 'metricLive'
    $mLatest = Get-Metric $dash 'metricLatest'
    Assert-Check ($mRooms.Value -eq '0' -and $mLive.Value -eq '0' -and $mLatest.Value -eq '—') `
        'status: room/live/latest metrics reset on failure' "rooms=$($mRooms.Value) live=$($mLive.Value) latest=$($mLatest.Value)"

    # UpdateFreshness must not overwrite an active status.
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(3)))
    $badge = Get-Badge $dash
    Assert-Check ($badge.Text -eq 'Mất kết nối đến máy chủ. Vui lòng thử lại.') `
        'status: UpdateFreshness does not overwrite active status' "text=$($badge.Text)"
}
finally { $hosted.Container.Dispose() }

# 7b. Identical status refresh keeps the StatePanel scroll offset (R3 through the dashboard).
$hosted = New-Dashboard 520 420
try {
    $dash = $hosted.Dash
    Settle-Layout $hosted
    $longText = ('Không thể đồng bộ dữ liệu phòng. Hãy kiểm tra kết nối mạng và quyền truy cập của bạn rồi thử lại sau ít phút. ' * 6).Trim()
    $null = $showStatusMethod.Invoke($dash, [object[]]@($longText, $errorTone))
    Settle-Layout $hosted
    $state = Get-State $dash
    $inner = $state.ScrollHost
    Assert-Check ($inner.DisplayRectangle.Height -gt $inner.ClientSize.Height) `
        'status scroll: fixture overflows the state panel' "display=$($inner.DisplayRectangle.Height) client=$($inner.ClientSize.Height)"
    $inner.AutoScrollPosition = [System.Drawing.Point]::new(0, 60)
    $offset0 = Get-ScrollOffsetY $inner
    Assert-Check ($offset0 -gt 0) 'status scroll: scrolled to non-zero offset' "offset=$offset0"

    $null = $showStatusMethod.Invoke($dash, [object[]]@($longText, $errorTone))
    Assert-Check ((Get-ScrollOffsetY $inner) -eq $offset0) `
        'status scroll: identical refresh keeps scroll offset' "offset=$(Get-ScrollOffsetY $inner) expected=$offset0"
    $null = $showStatusMethod.Invoke($dash, [object[]]@($longText, $errorTone))
    $null = $showStatusMethod.Invoke($dash, [object[]]@($longText, $errorTone))
    Assert-Check ((Get-ScrollOffsetY $inner) -eq $offset0) 'status scroll: repeated identical refreshes keep offset'

    $null = $showStatusMethod.Invoke($dash, [object[]]@($longText, $warningTone))
    Assert-Check ((Get-ScrollOffsetY $inner) -eq 0) 'status scroll: changed tone resets scroll to top'
    $inner.AutoScrollPosition = [System.Drawing.Point]::new(0, 60)
    $null = $showStatusMethod.Invoke($dash, [object[]]@('Thông báo khác hẳn.', $warningTone))
    Assert-Check ((Get-ScrollOffsetY $inner) -eq 0) 'status scroll: changed text resets scroll to top'
}
finally { $hosted.Container.Dispose() }

# ===================== 8. ClearView =====================
Write-Output ''
Write-Output '[8] ClearView: immediate clear, disposal, reset, safe no-op freshness'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1', 'R2'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $r2 = New-Room 'R2' $server @((New-Assessment $server.AddSeconds(-2) 'motion'))
    Invoke-Bind $dash $access (New-RoomList @($r1, $r2)) ([TimeSpan]::Zero)
    $e1 = Get-Entry $dash 'R1'
    $c1 = Get-EntryCard $e1
    (Get-EntryButton $e1).PerformClick()
    Assert-Check ($selectedProp.GetValue($dash) -eq 'R1') 'clear: selection active before clear'
    $eventsBefore = $script:selectionEvents

    $null = $clearMethod.Invoke($dash, [object[]]@())
    $state = Get-State $dash
    $badge = Get-Badge $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'clear: all cards removed'
    Assert-Check ($c1.IsDisposed) 'clear: old cards disposed immediately'
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'clear: selection cleared'
    Assert-Check ($script:selectionEvents -gt $eventsBefore) 'clear: clearing selection raises SelectionChanged'
    Assert-Check ($state.Text -eq 'Chưa có dữ liệu' -and $state.Tone -eq 'Neutral') `
        'clear: neutral empty state shown' "text=$($state.Text) tone=$($state.Tone)"
    Assert-Check ($badge.Text -eq 'Chưa có dữ liệu') 'clear: badge reset' "text=$($badge.Text)"
    Assert-Check (-not $scroll.Visible -and $state.Panel.Visible) 'clear: cards hidden, state panel shown'
    $mRooms = Get-Metric $dash 'metricRooms'
    $mLive = Get-Metric $dash 'metricLive'
    Assert-Check ($mRooms.Value -eq '0' -and $mLive.Value -eq '0') 'clear: metrics reset to zero'

    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(5)))
    $badge = Get-Badge $dash
    Assert-Check ($badge.Text -eq 'Chưa có dữ liệu') 'clear: UpdateFreshness after clear is a safe no-op' "text=$($badge.Text)"

    Invoke-Bind $dash $access (New-RoomList @($r1, $r2)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 2) 'clear: dashboard binds again after clear'
}
finally { $hosted.Container.Dispose() }

# ===================== 9. Wrap discipline =====================
Write-Output ''
Write-Output '[9] Wrap discipline: SetWrapWidth applied only when available width changes'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1', 'R2'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $r2 = New-Room 'R2' $server @((New-Assessment $server.AddSeconds(-2) 'motion'))
    Invoke-Bind $dash $access (New-RoomList @($r1, $r2)) ([TimeSpan]::Zero)
    Settle-Layout $hosted

    $c0 = Get-InstanceField $dash 'contentWrapApplications'
    $h0 = Get-InstanceField $dash 'headerWrapApplications'
    $w0 = Get-InstanceField $dash 'lastContentWidth'
    Assert-Check ($c0 -gt 0 -and $h0 -gt 0) 'wrap: initial application happened' "content=$c0 header=$h0"
    Assert-Check ($w0 -gt 0) 'wrap: content width recorded' "width=$w0"
    $wraps = @((Get-EntryWrap (Get-Entry $dash 'R1')), (Get-EntryWrap (Get-Entry $dash 'R2')))
    Assert-Check ($wraps[0] -gt 0 -and $wraps[0] -eq $wraps[1]) 'wrap: all cards share the applied width' "wraps=$($wraps -join ',')"
    $card = Get-EntryCard (Get-Entry $dash 'R1')
    Assert-Check ([Math]::Abs($card.MaximumSize.Width - $wraps[0]) -le 1) `
        'wrap: card MaximumSize matches applied wrap width' "max=$($card.MaximumSize.Width) wrap=$($wraps[0])"

    # Repeated layout passes at the same size must not re-apply.
    foreach ($i in 1..5) { Settle-Layout $hosted }
    Assert-Check ((Get-InstanceField $dash 'contentWrapApplications') -eq $c0) `
        'wrap: same-width layout passes do not re-apply content wrap' "now=$(Get-InstanceField $dash 'contentWrapApplications') expected=$c0"
    Assert-Check ((Get-InstanceField $dash 'headerWrapApplications') -eq $h0) `
        'wrap: same-width layout passes do not re-apply header wrap'

    # Host API with the same effective width is also a no-op.
    $null = $setWrapMethod.Invoke($dash, [object[]]@($w0))
    Assert-Check ((Get-InstanceField $dash 'contentWrapApplications') -eq $c0) `
        'wrap: SetWrapWidth with unchanged effective width is a no-op'

    # Real width change applies exactly again.
    $hosted.Container.Size = [System.Drawing.Size]::new(500, 600)
    Settle-Layout $hosted
    $c1 = Get-InstanceField $dash 'contentWrapApplications'
    $w1 = Get-InstanceField $dash 'lastContentWidth'
    Assert-Check ($c1 -gt $c0) 'wrap: width change re-applies content wrap' "now=$c1 was=$c0"
    Assert-Check ((Get-InstanceField $dash 'headerWrapApplications') -gt $h0) 'wrap: width change re-applies header wrap'
    Assert-Check ($w1 -ne $w0) 'wrap: recorded content width follows the resize' "w1=$w1 w0=$w0"
    $wraps1 = @((Get-EntryWrap (Get-Entry $dash 'R1')), (Get-EntryWrap (Get-Entry $dash 'R2')))
    Assert-Check ($wraps1[0] -eq $wraps1[1] -and $wraps1[0] -ne $wraps[0]) `
        'wrap: card widths updated on resize' "wraps=$($wraps1 -join ',')"

    # Host-forced narrow width clamps card width.
    $null = $setWrapMethod.Invoke($dash, [object[]]@(300))
    Settle-Layout $hosted
    Assert-Check ((Get-InstanceField $dash 'lastContentWidth') -eq 300) `
        'wrap: host SetWrapWidth(300) clamps content width' "now=$(Get-InstanceField $dash 'lastContentWidth')"
    $card = Get-EntryCard (Get-Entry $dash 'R1')
    Assert-Check ($card.MaximumSize.Width -le 280 -and $card.MaximumSize.Width -ge 260) `
        'wrap: forced width produces bounded card width' "max=$($card.MaximumSize.Width)"
    $cBefore = Get-InstanceField $dash 'contentWrapApplications'
    $null = $setWrapMethod.Invoke($dash, [object[]]@(300))
    Assert-Check ((Get-InstanceField $dash 'contentWrapApplications') -eq $cBefore) `
        'wrap: repeated identical host width is a no-op'
    $null = $setWrapMethod.Invoke($dash, [object[]]@(0))
    Settle-Layout $hosted
    Assert-Check ((Get-InstanceField $dash 'lastContentWidth') -gt 300) `
        'wrap: SetWrapWidth(0) releases host clamp back to client width'
}
finally { $hosted.Container.Dispose() }

# ===================== 10. Layout matrix and offscreen rendering =====================
Write-Output ''
Write-Output '[10] Layout matrix: 779/780/799/800/400/360 px, no overflow, offscreen render'
$hosted = New-Dashboard 800 500
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1', 'R2', 'R3', 'R4'))
    $rooms = @()
    foreach ($n in 1..4) {
        $rooms += New-Room "R$n" $server @(
            (New-Assessment $server.AddSeconds(-2) 'quiet'),
            (New-Assessment $server.AddSeconds(-70) 'motion'))
    }
    Invoke-Bind $dash $access (New-RoomList $rooms) ([TimeSpan]::Zero)

    foreach ($w in @(779, 780, 799, 800, 400, 360)) {
        $hosted.Container.Size = [System.Drawing.Size]::new($w, 500)
        Settle-Layout $hosted
        $scroll = Get-InstanceField $dash 'scrollHost'
        $header = Get-InstanceField $dash 'header'
        $disclaimer = Get-InstanceField $dash 'disclaimer'
        $badge = Get-Badge $dash
        $achieved = $dash.ClientSize.Width

        Assert-Check (-not $scroll.HorizontalScroll.Visible) "layout ${w}px: no horizontal scrollbar (achieved ${achieved}px)"
        $overflow = $false
        foreach ($name in @('R1', 'R2', 'R3', 'R4')) {
            $card = Get-EntryCard (Get-Entry $dash $name)
            if ($card.Bounds.Right -gt $scroll.ClientSize.Width + 1 -or $card.Bounds.Width -le 0) { $overflow = $true }
        }
        Assert-Check (-not $overflow) "layout ${w}px: all cards inside the scroll viewport"
        Assert-Check ($header.Bounds.Top -eq 0 -and $header.Visible) "layout ${w}px: header docked and visible"
        Assert-Check ($disclaimer.Visible -and $disclaimer.Bounds.Bottom -le $header.Bounds.Bottom + 1) `
            "layout ${w}px: disclaimer visible inside header"
        Assert-Check ($badge.Control.Visible) "layout ${w}px: summary badge visible"

        $bmp = [System.Drawing.Bitmap]::new([Math]::Max(1, $dash.ClientSize.Width), [Math]::Max(1, $dash.ClientSize.Height))
        try {
            $dash.DrawToBitmap($bmp, [System.Drawing.Rectangle]::new(0, 0, $bmp.Width, $bmp.Height))
            $region = [System.Drawing.Rectangle]::new(0, 0, $bmp.Width, [Math]::Min(80, $bmp.Height))
            $colors = Count-DistinctColors $bmp $region
            Assert-Check ($colors -gt 2) "layout ${w}px: offscreen render draws header content" "colors=$colors"
        }
        finally { $bmp.Dispose() }
    }

    # Tall content scrolls vertically at a short height.
    $hosted.Container.Size = [System.Drawing.Size]::new(800, 300)
    Settle-Layout $hosted
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($scroll.VerticalScroll.Visible) 'layout short: vertical scrollbar appears for tall content'
    $scroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 10000)
    Assert-Check ((Get-ScrollOffsetY $scroll) -gt 0) 'layout short: scroll offset clamps to a reachable range'
}
finally { $hosted.Container.Dispose() }

# ===================== 11. Null guards =====================
Write-Output ''
Write-Output '[11] Null guards'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $list = New-RoomList @($r1)
    Assert-ThrowsArgumentNull { $null = $bindMethod.Invoke($dash, [object[]]@($null, $list, [TimeSpan]::Zero)) } `
        'guards: Bind(null access) throws ArgumentNullException'
    Assert-ThrowsArgumentNull { $null = $bindMethod.Invoke($dash, [object[]]@($access, $null, [TimeSpan]::Zero)) } `
        'guards: Bind(null rooms) throws ArgumentNullException'
    Assert-ThrowsArgumentNull { $null = $showStatusMethod.Invoke($dash, [object[]]@($null, $neutralTone)) } `
        'guards: ShowStatus(null text) throws ArgumentNullException'
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(1)))
    $null = $clearMethod.Invoke($dash, [object[]]@())
    Assert-Check $true 'guards: UpdateFreshness/ClearView on empty dashboard do not throw'
}
finally { $hosted.Container.Dispose() }

# ===================== 12. Approved fixture end-to-end =====================
Write-Output ''
Write-Output '[12] Approved fixture: tests/CSI/Fixtures/synthetic-fixtures.v1.json binds end-to-end'
$fixturePath = Join-Path $root 'tests/CSI/Fixtures/synthetic-fixtures.v1.json'
$fixture = Get-Content -Raw -LiteralPath $fixturePath | ConvertFrom-Json
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $fixtureRooms = @($fixture.rooms)
    $names = [string[]]@($fixtureRooms | ForEach-Object { $_.room })
    $access = New-Access $apptA $names
    $list = [System.Activator]::CreateInstance($roomListType)
    foreach ($fr in $fixtureRooms) {
        $history = @()
        foreach ($h in @($fr.history)) {
            $history += New-Assessment ([DateTimeOffset]$h.effectiveUtc) ([string]$h.state)
        }
        $list.Add((New-Room ([string]$fr.room) ([DateTimeOffset]$fr.serverUtc) $history `
            -From ([DateTimeOffset]$fr.fromUtc) -Until ([DateTimeOffset]$fr.untilUtc)))
    }
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    Settle-Layout $hosted

    $cards = Get-Cards $dash
    Assert-Check ($cards.Count -eq $fixtureRooms.Count) 'fixture: all fixture rooms bind' "count=$($cards.Count)"
    $c101 = Get-EntryCard (Get-Entry $dash 'WardA-101')
    $c102 = Get-EntryCard (Get-Entry $dash 'WardA-102')
    Assert-Check ((Get-CardHeading $c101) -eq 'Phòng WardA-101') 'fixture: WardA-101 heading'
    $f101 = Get-CardFreshness $c101
    Assert-Check ($f101.Text -match '^Dữ liệu cũ' -and $f101.Tone -eq 'Warning') `
        'fixture: WardA-101 latest sample is 60s old so stale' "text=$($f101.Text) tone=$($f101.Tone)"
    $timeline = Get-InstanceField $c101 'timeline'
    Assert-Check ($timeline.Controls.Count -eq 3) 'fixture: WardA-101 timeline shows 3 history rows' "rows=$($timeline.Controls.Count)"
    $f102 = Get-CardFreshness $c102
    Assert-Check ($f102.Text -eq 'Chưa có dữ liệu' -and $f102.Tone -eq 'Neutral') `
        'fixture: WardA-102 empty history shows no-data' "text=$($f102.Text) tone=$($f102.Tone)"
    $badge = Get-Badge $dash
    Assert-Check ($badge.Text -eq '0/2 phòng cập nhật trong 30 giây' -and $badge.Tone -eq 'Warning') `
        'fixture: badge summarizes zero live rooms' "text=$($badge.Text) tone=$($badge.Tone)"
    $mRooms = Get-Metric $dash 'metricRooms'
    Assert-Check ($mRooms.Value -eq '2') 'fixture: room metric counts fixture rooms' "value=$($mRooms.Value)"
}
finally { $hosted.Container.Dispose() }

# ===================== 13. Resource disposal =====================
Write-Output ''
Write-Output '[13] Resource disposal: repeated lifecycles keep the process handle count stable'
$proc = [System.Diagnostics.Process]::GetCurrentProcess()
$null = $proc.Refresh()
$baseline = $proc.HandleCount
for ($i = 1; $i -le 10; $i++) {
    $h = New-Dashboard 800 600
    try {
        $d = $h.Dash
        $access = New-Access $apptA ([string[]]@('R1', 'R2'))
        $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
        $r2 = New-Room 'R2' $server @((New-Assessment $server.AddSeconds(-2) 'motion'))
        Invoke-Bind $d $access (New-RoomList @($r1, $r2)) ([TimeSpan]::Zero)
        $null = $updateMethod.Invoke($d, [object[]]@([TimeSpan]::FromSeconds(1)))
        (Get-EntryButton (Get-Entry $d 'R1')).PerformClick()
        $null = $showStatusMethod.Invoke($d, [object[]]@('Trạng thái tạm.', $neutralTone))
        $null = $clearMethod.Invoke($d, [object[]]@())
        Invoke-Bind $d $access (New-RoomList @($r1, $r2)) ([TimeSpan]::Zero)
        Settle-Layout $h
    }
    finally { $h.Container.Dispose() }
}
$null = $proc.Refresh()
$after = $proc.HandleCount
Assert-Check ($after -le $baseline + 50) `
    'disposal: handle count stable across 10 create/bind/clear/dispose lifecycles' "baseline=$baseline after=$after"

# ===================== 14. Fleet isolation (R1) =====================
Write-Output ''
Write-Output '[14] Fleet isolation: fleet access rejected before binding even with matching names'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('WardA-101', 'WardA-102'))
    $r1 = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($r1)) ([TimeSpan]::Zero)
    $e1 = Get-Entry $dash 'WardA-101'
    $c1 = Get-EntryCard $e1
    (Get-EntryButton $e1).PerformClick()
    Assert-Check ($selectedProp.GetValue($dash) -eq 'WardA-101') 'fleet: clinical selection active before fleet bind'
    $eventsBefore = $script:selectionEvents

    # API CsiConsole.cs:70-74 supplies fleet rooms without clinical windows; a matching
    # name must never admit fleet data into the clinical dashboard.
    $fleetAccess = New-FleetAccess $apptA ([string[]]@('WardA-101', 'WardA-102'))
    $fleetRoom = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $fleetAccess (New-RoomList @($fleetRoom)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'fleet: fleet access binds no cards even with matching room names'
    Assert-Check ($c1.IsDisposed) 'fleet: prior clinical cards disposed on fleet rejection'
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'fleet: selection cleared on fleet rejection'
    Assert-Check ($script:selectionEvents -gt $eventsBefore) 'fleet: rejection raises SelectionChanged'
    $state = Get-State $dash
    Assert-Check ($state.Panel.Visible -and $state.Tone -eq 'Warning' -and $state.Text -match 'fleet') `
        'fleet: rejection shows a warning status naming the fleet scope' "text=$($state.Text) tone=$($state.Tone)"
    $badge = Get-Badge $dash
    Assert-Check ($badge.Tone -eq 'Warning' -and $badge.Text -match 'Phạm vi') `
        'fleet: badge shows invalid-scope warning' "text=$($badge.Text) tone=$($badge.Tone)"
    $mLive = Get-Metric $dash 'metricLive'
    $mLatest = Get-Metric $dash 'metricLatest'
    Assert-Check ($mLive.Value -eq '0' -and $mLatest.Value -eq '—') `
        'fleet: live/latest metrics cleared on fleet rejection' "live=$($mLive.Value) latest=$($mLatest.Value)"
    Assert-Check (-not (Get-InstanceField $dash 'dataMode')) 'fleet: data mode cleared on fleet rejection'

    # Recovery: a clinical bind works again after the fleet rejection.
    Invoke-Bind $dash $access (New-RoomList @($r1)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 1) 'fleet: clinical bind recovers after fleet rejection'
}
finally { $hosted.Container.Dispose() }

# ===================== 15. Clinical window and sample validation (R1) =====================
Write-Output ''
Write-Output '[15] Window FromUtc<=ServerUtc<UntilUtc and per-sample validation'
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1', 'R2'))

    # 15a. FromUtc after ServerUtc: invalid clinical window, rejected before binding.
    $badFrom = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet')) `
        -From $server.AddHours(1) -Until $server.AddHours(2)
    Invoke-Bind $dash $access (New-RoomList @($badFrom)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'window: FromUtc > ServerUtc rejected'
    $state = Get-State $dash
    Assert-Check ($state.Tone -eq 'Warning') 'window: invalid window surfaces warning state' "tone=$($state.Tone)"

    # 15b. ServerUtc at or after UntilUtc: invalid clinical window.
    $badUntil = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet')) `
        -From $server.AddHours(-8) -Until $server
    Invoke-Bind $dash $access (New-RoomList @($badUntil)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'window: ServerUtc >= UntilUtc rejected'
    $badUntil2 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet')) `
        -From $server.AddHours(-8) -Until $server.AddSeconds(-1)
    Invoke-Bind $dash $access (New-RoomList @($badUntil2)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'window: ServerUtc > UntilUtc rejected'

    # 15c. Boundary-valid: samples exactly at FromUtc and exactly at ServerUtc are inside
    # the shift (API CsiConsole.Summary line 108 uses >= shift.Start and <= now).
    $edge = New-Room 'R1' $server @(
        (New-Assessment $server.AddHours(-8) 'motion'),
        (New-Assessment $server 'quiet')) `
        -From $server.AddHours(-8) -Until $server.AddHours(4)
    Invoke-Bind $dash $access (New-RoomList @($edge)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 1) 'window: boundary samples at FromUtc/ServerUtc accepted'
    $f = Get-CardFreshness (Get-EntryCard (Get-Entry $dash 'R1'))
    Assert-Check ($f.Tone -eq 'Live') 'window: sample at ServerUtc with zero age is live' "text=$($f.Text) tone=$($f.Tone)"

    # 15d. Pre-shift sample (before FromUtc) rejects the room and removes the stale card.
    $preShift = New-Room 'R1' $server @((New-Assessment $server.AddHours(-9) 'quiet')) `
        -From $server.AddHours(-8) -Until $server.AddHours(4)
    Invoke-Bind $dash $access (New-RoomList @($preShift)) ([TimeSpan]::Zero)
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'window: pre-shift sample rejected, stale card removed'

    # 15e. Null history element rejects the room without throwing (ActivityTimeline.cs:52
    # would throw on null); a valid sibling still binds.
    $nullRoom = New-Room 'R1' $server @($null)
    $goodRoom = New-Room 'R2' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($nullRoom, $goodRoom)) ([TimeSpan]::Zero)
    $cards = Get-Cards $dash
    Assert-Check ($cards.Count -eq 1 -and $cards.ContainsKey('R2') -and -not $cards.ContainsKey('R1')) `
        'window: null history element rejected without crash, valid sibling binds' "count=$($cards.Count)"
    $mRooms = Get-Metric $dash 'metricRooms'
    Assert-Check ($mRooms.Detail -match 'Từ chối 1') 'window: null-element rejection surfaced' "detail=$($mRooms.Detail)"
}
finally { $hosted.Container.Dispose() }

# ===================== 16. Narrow-size viewport and disclaimer bounds (R1 clipping) =====================
Write-Output ''
Write-Output '[16] Narrow sizes: status viewport, room area, disclaimer bounds, data and error states'
foreach ($size in @(@(520, 420), @(400, 500), @(360, 500), @(320, 200))) {
    $w = $size[0]; $h = $size[1]
    foreach ($mode in @('data', 'error')) {
        $hosted = New-Dashboard $w $h
        try {
            $dash = $hosted.Dash
            $longText = ('Không thể đồng bộ dữ liệu phòng. Hãy kiểm tra kết nối mạng và quyền truy cập của bạn rồi thử lại sau ít phút. ' * 6).Trim()
            if ($mode -eq 'data') {
                $names = [string[]]@(1..6 | ForEach-Object { "R$_" })
                $access = New-Access $apptA $names
                $list = [System.Activator]::CreateInstance($roomListType)
                foreach ($n in $names) {
                    $list.Add((New-Room $n $server @(
                        (New-Assessment $server.AddSeconds(-2) 'quiet'),
                        (New-Assessment $server.AddSeconds(-70) 'motion'),
                        (New-Assessment $server.AddSeconds(-140) 'ambiguous'))))
                }
                Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
            }
            else {
                $null = $showStatusMethod.Invoke($dash, [object[]]@($longText, $errorTone))
            }
            Settle-Layout $hosted
            $header = Get-InstanceField $dash 'header'
            $disclaimer = Get-InstanceField $dash 'disclaimer'
            $badge = Get-Badge $dash
            $titleRow = Get-InstanceField $dash 'titleRow'
            $metricsScroll = Get-InstanceField $dash 'metricsScroll'
            $scroll = Get-InstanceField $dash 'scrollHost'
            $state = Get-State $dash
            $dashH = $dash.ClientSize.Height
            $tag = "${w}x${h} $mode"

            Assert-Check ($header.Visible -and $header.Bounds.Top -eq 0 -and $header.Bounds.Bottom -le $dashH) `
                "bounds ${tag}: header docked inside the dashboard" "headerBottom=$($header.Bounds.Bottom) dashH=$dashH"
            Assert-Check ($disclaimer.Visible -and $disclaimer.Bounds.Top -ge $header.Bounds.Top -and `
                $disclaimer.Bounds.Bottom -le $header.Bounds.Bottom + 1 -and $disclaimer.Bounds.Bottom -le $dashH) `
                "bounds ${tag}: disclaimer fully inside header and dashboard" "top=$($disclaimer.Bounds.Top) bottom=$($disclaimer.Bounds.Bottom) headerBottom=$($header.Bounds.Bottom)"
            Assert-Check ($badge.Control.Visible -and $badge.Control.Bounds.Bottom -le $header.Bounds.Bottom + 1) `
                "bounds ${tag}: summary badge inside header"
            Assert-Check ($titleRow.Bounds.Bottom -le $header.Bounds.Bottom + 1) `
                "bounds ${tag}: title row inside header"
            Assert-Check ($metricsScroll.ClientSize.Height -gt 0 -and $metricsScroll.Bounds.Bottom -le $header.Bounds.Bottom + 1) `
                "bounds ${tag}: metrics region has real height inside header" "h=$($metricsScroll.ClientSize.Height)"
            $metricsOverflow = $metricsScroll.DisplayRectangle.Height -gt $metricsScroll.ClientSize.Height
            Assert-Check ($metricsScroll.TabStop -eq $metricsOverflow) `
                "bounds ${tag}: metrics region keyboard focusable exactly when it overflows" "overflow=$metricsOverflow tabstop=$($metricsScroll.TabStop)"

            if ($mode -eq 'data') {
                Assert-Check ($scroll.Visible -and $scroll.ClientSize.Height -gt 0 -and $scroll.ClientSize.Width -gt 0) `
                    "bounds ${tag}: actual room area has real height" "h=$($scroll.ClientSize.Height) w=$($scroll.ClientSize.Width)"
                Assert-Check (-not $scroll.HorizontalScroll.Visible) "bounds ${tag}: no horizontal scrollbar"
                $scrollOverflow = $scroll.DisplayRectangle.Height -gt $scroll.ClientSize.Height
                Assert-Check ($scroll.TabStop -eq $scrollOverflow -and $scroll.CanSelect -eq $scrollOverflow) `
                    "bounds ${tag}: card region keyboard focusable exactly when it overflows" "overflow=$scrollOverflow tabstop=$($scroll.TabStop) canselect=$($scroll.CanSelect)"
                $anyCardVisible = $false; $cardOverflow = $false
                foreach ($n in $names) {
                    $card = Get-EntryCard (Get-Entry $dash $n)
                    if ($card.Bounds.Right -gt $scroll.ClientSize.Width + 1 -or $card.Bounds.Width -le 0) { $cardOverflow = $true }
                    if ($card.Bounds.Bottom -gt 0 -and $card.Bounds.Top -lt $scroll.ClientSize.Height) { $anyCardVisible = $true }
                }
                Assert-Check (-not $cardOverflow) "bounds ${tag}: all cards inside the scroll viewport width"
                Assert-Check $anyCardVisible "bounds ${tag}: at least one room card visible in the room area"
            }
            else {
                Assert-Check ($state.Panel.Visible -and $state.Panel.ClientSize.Height -gt 0 -and $state.Panel.ClientSize.Width -gt 0) `
                    "bounds ${tag}: status viewport has real height" "h=$($state.Panel.ClientSize.Height) w=$($state.Panel.ClientSize.Width)"
                Assert-Check (-not $scroll.Visible) "bounds ${tag}: card region hidden in error state"
                # R2: visibility-aware hit-test inside the status viewport lands on the
                # status panel, never on the hidden card region.
                $contentPoint = [System.Drawing.Point]::new($state.Panel.Bounds.Left + 35, $state.Panel.Bounds.Top + 15)
                $hit = Get-VisibleChildAtPoint $dash $contentPoint
                Assert-Check ([object]::ReferenceEquals($hit, $state.Panel)) `
                    "bounds ${tag}: visible hit-test lands on the status panel" "hit=$(Get-HitName $hit)"
                Assert-Check ($state.Text -eq $longText) "bounds ${tag}: full error text shown in status panel"
                Assert-Check ($badge.Text.Length -le 64) `
                    "bounds ${tag}: badge text bounded for narrow header" "len=$($badge.Text.Length)"
                Assert-Check ($badge.Control.AccessibleDescription -eq $longText) `
                    "bounds ${tag}: full error text preserved on badge accessible description"
                # Genuine keyboard reachability where the status message requires scrolling.
                $inner = $state.ScrollHost
                Assert-Check ($inner.DisplayRectangle.Height -gt $inner.ClientSize.Height) `
                    "bounds ${tag}: long error text overflows the status viewport" "display=$($inner.DisplayRectangle.Height) client=$($inner.ClientSize.Height)"
                Assert-Check ($state.Panel.TabStop -and $inner.TabStop -and $inner.CanSelect) `
                    "bounds ${tag}: overflowing status region is keyboard reachable" "panelTab=$($state.Panel.TabStop) innerTab=$($inner.TabStop) canselect=$($inner.CanSelect)"
                $before = Get-ScrollOffsetY $inner
                $null = Invoke-KeyDown $inner ([System.Windows.Forms.Keys]::Down)
                Assert-Check ((Get-ScrollOffsetY $inner) -gt $before) `
                    "bounds ${tag}: Down arrow scrolls the status region via ProcessCmdKey" "before=$before after=$(Get-ScrollOffsetY $inner)"
            }
        }
        finally { $hosted.Container.Dispose() }
    }
}

# ===================== 17. Keyboard reachability of the card scroll region (R1) =====================
Write-Output ''
Write-Output '[17] Keyboard: arrow/page/home/end via ProcessCmdKey; tab reachability of buttons'
$hosted = New-Dashboard 360 500
try {
    $dash = $hosted.Dash
    $names = [string[]]@(1..6 | ForEach-Object { "R$_" })
    $access = New-Access $apptA $names
    $list = [System.Activator]::CreateInstance($roomListType)
    foreach ($n in $names) {
        $list.Add((New-Room $n $server @(
            (New-Assessment $server.AddSeconds(-2) 'quiet'),
            (New-Assessment $server.AddSeconds(-70) 'motion'),
            (New-Assessment $server.AddSeconds(-140) 'ambiguous'))))
    }
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    Settle-Layout $hosted
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($scroll.DisplayRectangle.Height -gt $scroll.ClientSize.Height) `
        'keyboard: card region overflows at 360x500' "display=$($scroll.DisplayRectangle.Height) client=$($scroll.ClientSize.Height)"
    Assert-Check ($scroll.TabStop -and $scroll.CanSelect) `
        'keyboard: overflowing card region is a genuine tab stop' "tabstop=$($scroll.TabStop) canselect=$($scroll.CanSelect)"

    $null = Invoke-KeyDown $scroll ([System.Windows.Forms.Keys]::Down)
    $offset1 = Get-ScrollOffsetY $scroll
    Assert-Check ($offset1 -gt 0) 'keyboard: Down arrow scrolls the card region' "offset=$offset1"
    $null = Invoke-KeyDown $scroll ([System.Windows.Forms.Keys]::PageDown)
    $offset2 = Get-ScrollOffsetY $scroll
    Assert-Check ($offset2 -gt $offset1) 'keyboard: PageDown scrolls further' "offset=$offset2"
    $scroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 100000)
    $maxOffset = Get-ScrollOffsetY $scroll
    $scroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 0)
    $null = Invoke-KeyDown $scroll ([System.Windows.Forms.Keys]::End)
    Assert-Check ((Get-ScrollOffsetY $scroll) -eq $maxOffset) `
        'keyboard: End jumps to the bottom' "offset=$(Get-ScrollOffsetY $scroll) max=$maxOffset"
    $null = Invoke-KeyDown $scroll ([System.Windows.Forms.Keys]::Home)
    Assert-Check ((Get-ScrollOffsetY $scroll) -eq 0) 'keyboard: Home returns to the top'
    $null = Invoke-KeyDown $scroll ([System.Windows.Forms.Keys]::Up)
    Assert-Check ((Get-ScrollOffsetY $scroll) -eq 0) 'keyboard: Up at top stays clamped at 0'

    # Every select button stays tab-reachable so each card is reachable by keyboard even
    # when scrolled out of view (WinForms scrolls the focused control into view).
    $allReachable = $true
    foreach ($n in $names) {
        $b = Get-EntryButton (Get-Entry $dash $n)
        if (-not ($b.TabStop -and $b.CanSelect -and $b.Visible)) { $allReachable = $false }
    }
    Assert-Check $allReachable 'keyboard: every select button remains tab-reachable'
}
finally { $hosted.Container.Dispose() }

# A region that fits must not add a tab stop.
$hosted = New-Dashboard 800 900
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1', 'R2'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $r2 = New-Room 'R2' $server @((New-Assessment $server.AddSeconds(-2) 'motion'))
    Invoke-Bind $dash $access (New-RoomList @($r1, $r2)) ([TimeSpan]::Zero)
    Settle-Layout $hosted
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($scroll.DisplayRectangle.Height -le $scroll.ClientSize.Height) `
        'keyboard: two cards fit at 800x900' "display=$($scroll.DisplayRectangle.Height) client=$($scroll.ClientSize.Height)"
    Assert-Check (-not $scroll.TabStop) 'keyboard: fitting card region adds no tab stop'
}
finally { $hosted.Container.Dispose() }

# ===================== 18. Hidden transitions (R2 P2) =====================
Write-Output ''
Write-Output '[18] Hidden transitions: child Visible set directly; hit-test never hits the empty card region'
# R2 repro shape: Bind, hide the dashboard, change state, reveal. The Visible getter
# reflects ancestors, so branching on it while hidden skips the assignment, leaves
# stale local bits and both Dock=Fill panels end up visible after reveal - the empty
# card scroll region on top of the status message, winning the hit-test.

# 18a. Review repro: Bind -> hide -> ShowStatus(error) -> reveal.
$hosted = New-Dashboard 360 500
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('WardA-101'))
    $r1 = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($r1)) ([TimeSpan]::Zero)
    Settle-Layout $hosted
    Assert-Check ((Get-Cards $dash).Count -eq 1) 'hidden 18a: card bound before hiding'

    $dash.Visible = $false
    $null = $showStatusMethod.Invoke($dash, [object[]]@('Mất kết nối đến máy chủ. Vui lòng thử lại.', $errorTone))
    $dash.Visible = $true
    Settle-Layout $hosted

    $state = Get-State $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($state.Panel.Visible -and -not $scroll.Visible) `
        'hidden 18a: exactly the status panel is visible after reveal' "state=$($state.Panel.Visible) scroll=$($scroll.Visible)"
    Assert-Check ($state.Panel.Visible -xor $scroll.Visible) `
        'hidden 18a: the two Fill panels are never both visible'
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'hidden 18a: zero retained cards (empty card region)'
    Assert-Check ($state.Text -eq 'Mất kết nối đến máy chủ. Vui lòng thử lại.') `
        'hidden 18a: error text shown after reveal' "text=$($state.Text)"
    Assert-Check ($state.Panel.ClientSize.Height -gt 0) `
        'hidden 18a: status viewport has real height after reveal' "h=$($state.Panel.ClientSize.Height)"
    $contentPoint = [System.Drawing.Point]::new($state.Panel.Bounds.Left + 35, $state.Panel.Bounds.Top + 15)
    $hit = Get-VisibleChildAtPoint $dash $contentPoint
    Assert-Check ([object]::ReferenceEquals($hit, $state.Panel)) `
        'hidden 18a: visible hit-test lands on the status panel, not the empty card region' "hit=$(Get-HitName $hit)"
}
finally { $hosted.Container.Dispose() }

# 18b. Fleet rejection while hidden (R2 repro variant through Bind).
$hosted = New-Dashboard 360 500
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('WardA-101'))
    $r1 = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($r1)) ([TimeSpan]::Zero)
    Settle-Layout $hosted

    $dash.Visible = $false
    $fleetAccess = New-FleetAccess $apptA ([string[]]@('WardA-101'))
    $fleetRoom = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $fleetAccess (New-RoomList @($fleetRoom)) ([TimeSpan]::Zero)
    $dash.Visible = $true
    Settle-Layout $hosted

    $state = Get-State $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($state.Panel.Visible -and -not $scroll.Visible) `
        'hidden 18b: fleet rejection while hidden shows only the status panel' "state=$($state.Panel.Visible) scroll=$($scroll.Visible)"
    Assert-Check ($state.Panel.Visible -xor $scroll.Visible) `
        'hidden 18b: the two Fill panels are never both visible'
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'hidden 18b: fleet rejection binds no cards'
    Assert-Check ($state.Text -match 'fleet') 'hidden 18b: fleet warning text shown' "text=$($state.Text)"
    $contentPoint = [System.Drawing.Point]::new($state.Panel.Bounds.Left + 35, $state.Panel.Bounds.Top + 15)
    $hit = Get-VisibleChildAtPoint $dash $contentPoint
    Assert-Check ([object]::ReferenceEquals($hit, $state.Panel)) `
        'hidden 18b: visible hit-test lands on the status panel' "hit=$(Get-HitName $hit)"
}
finally { $hosted.Container.Dispose() }

# 18c. Reverse transition: ShowStatus -> hide -> Bind(data) -> reveal.
$hosted = New-Dashboard 360 500
try {
    $dash = $hosted.Dash
    $null = $showStatusMethod.Invoke($dash, [object[]]@('Đang tải…', $neutralTone))
    Settle-Layout $hosted
    $dash.Visible = $false
    $names = [string[]]@(1..6 | ForEach-Object { "R$_" })
    $access = New-Access $apptA $names
    $list = [System.Activator]::CreateInstance($roomListType)
    foreach ($n in $names) {
        $list.Add((New-Room $n $server @(
            (New-Assessment $server.AddSeconds(-2) 'quiet'),
            (New-Assessment $server.AddSeconds(-70) 'motion'),
            (New-Assessment $server.AddSeconds(-140) 'ambiguous'))))
    }
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    $dash.Visible = $true
    Settle-Layout $hosted

    $state = Get-State $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($scroll.Visible -and -not $state.Panel.Visible) `
        'hidden 18c: exactly the card region is visible after reveal' "state=$($state.Panel.Visible) scroll=$($scroll.Visible)"
    Assert-Check ($state.Panel.Visible -xor $scroll.Visible) `
        'hidden 18c: the two Fill panels are never both visible'
    Assert-Check ((Get-Cards $dash).Count -eq 6) 'hidden 18c: all six cards bound while hidden'
    $contentPoint = [System.Drawing.Point]::new($scroll.Bounds.Left + 35, $scroll.Bounds.Top + 15)
    $hit = Get-VisibleChildAtPoint $dash $contentPoint
    Assert-Check ([object]::ReferenceEquals($hit, $scroll)) `
        'hidden 18c: visible hit-test lands on the card region, not the status panel' "hit=$(Get-HitName $hit)"
    # Layout and keyboard focusability self-heal after a bind performed while hidden.
    $allWrapped = $true
    foreach ($n in $names) {
        if ((Get-EntryWrap (Get-Entry $dash $n)) -le 0) { $allWrapped = $false }
    }
    Assert-Check $allWrapped 'hidden 18c: card wrap widths applied after reveal'
    Assert-Check ($scroll.DisplayRectangle.Height -gt $scroll.ClientSize.Height) `
        'hidden 18c: card region overflows at 360x500 after reveal' "display=$($scroll.DisplayRectangle.Height) client=$($scroll.ClientSize.Height)"
    Assert-Check ($scroll.TabStop -and $scroll.CanSelect) `
        'hidden 18c: overflowing card region is keyboard focusable after reveal' "tabstop=$($scroll.TabStop) canselect=$($scroll.CanSelect)"
}
finally { $hosted.Container.Dispose() }

# 18d. ClearView while hidden.
$hosted = New-Dashboard 360 500
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    Invoke-Bind $dash $access (New-RoomList @($r1)) ([TimeSpan]::Zero)
    Settle-Layout $hosted
    $dash.Visible = $false
    $null = $clearMethod.Invoke($dash, [object[]]@())
    $dash.Visible = $true
    Settle-Layout $hosted

    $state = Get-State $dash
    $scroll = Get-InstanceField $dash 'scrollHost'
    Assert-Check ($state.Panel.Visible -and -not $scroll.Visible) `
        'hidden 18d: ClearView while hidden shows only the status panel' "state=$($state.Panel.Visible) scroll=$($scroll.Visible)"
    Assert-Check ($state.Panel.Visible -xor $scroll.Visible) `
        'hidden 18d: the two Fill panels are never both visible'
    Assert-Check ($state.Text -eq 'Chưa có dữ liệu') 'hidden 18d: neutral empty text after reveal' "text=$($state.Text)"
    $contentPoint = [System.Drawing.Point]::new($state.Panel.Bounds.Left + 35, $state.Panel.Bounds.Top + 15)
    $hit = Get-VisibleChildAtPoint $dash $contentPoint
    Assert-Check ([object]::ReferenceEquals($hit, $state.Panel)) `
        'hidden 18d: visible hit-test lands on the status panel' "hit=$(Get-HitName $hit)"
}
finally { $hosted.Container.Dispose() }

# 18e. Repeated hidden status/data transitions never leave both panels visible.
$hosted = New-Dashboard 400 500
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('R1'))
    $r1 = New-Room 'R1' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $list = New-RoomList @($r1)
    $ok = $true
    $detail = ''
    for ($i = 1; $i -le 3; $i++) {
        $dash.Visible = $false
        $null = $showStatusMethod.Invoke($dash, [object[]]@("Lỗi lần $i.", $errorTone))
        $dash.Visible = $true
        Settle-Layout $hosted
        $state = Get-State $dash
        $scroll = Get-InstanceField $dash 'scrollHost'
        if (-not ($state.Panel.Visible -and -not $scroll.Visible)) {
            $ok = $false; $detail = "iter=$i status state=$($state.Panel.Visible) scroll=$($scroll.Visible)"
        }
        $dash.Visible = $false
        Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
        $dash.Visible = $true
        Settle-Layout $hosted
        $state = Get-State $dash
        $scroll = Get-InstanceField $dash 'scrollHost'
        if (-not ($scroll.Visible -and -not $state.Panel.Visible)) {
            $ok = $false; $detail = "iter=$i data state=$($state.Panel.Visible) scroll=$($scroll.Visible)"
        }
    }
    Assert-Check $ok 'hidden 18e: repeated hidden status/data transitions keep exactly one panel visible' $detail
}
finally { $hosted.Container.Dispose() }

# ===================== 19. Accessible action names (R2 P3) =====================
Write-Output ''
Write-Output '[19] Accessible names: select button name follows the selection state'
# R2: screen readers announce AccessibleName, not Text - a selected button whose visible
# text read "Bỏ chọn" still announced "Chọn phòng <room>". The name must track the action.
$hosted = New-Dashboard 800 600
try {
    $dash = $hosted.Dash
    $access = New-Access $apptA ([string[]]@('WardA-101', 'WardA-102'))
    $r1 = New-Room 'WardA-101' $server @((New-Assessment $server.AddSeconds(-2) 'quiet'))
    $r2 = New-Room 'WardA-102' $server @((New-Assessment $server.AddSeconds(-2) 'motion'))
    $list = New-RoomList @($r1, $r2)
    Invoke-Bind $dash $access $list ([TimeSpan]::Zero)
    Settle-Layout $hosted

    $e1 = Get-Entry $dash 'WardA-101'
    $e2 = Get-Entry $dash 'WardA-102'
    $b1 = Get-EntryButton $e1
    $b2 = Get-EntryButton $e2

    # 19a. Unselected: name matches the visible select action and names the room.
    Assert-Check ($b1.AccessibleName -eq 'Chọn phòng WardA-101') `
        'a11y 19a: unselected button announces select action with room' "name=$($b1.AccessibleName)"
    Assert-Check ($b2.AccessibleName -eq 'Chọn phòng WardA-102') `
        'a11y 19a: second unselected button announces select action' "name=$($b2.AccessibleName)"
    Assert-SelectionNameInvariant $dash 'a11y 19a: name invariant holds when nothing is selected'

    # 19b. Selected via button: name switches to the deselect action.
    $b1.PerformClick()
    Assert-Check ($selectedProp.GetValue($dash) -eq 'WardA-101') 'a11y 19b: selection active'
    Assert-Check ($b1.Text -eq 'Bỏ chọn') 'a11y 19b: visible text switches to deselect' "text=$($b1.Text)"
    Assert-Check ($b1.AccessibleName -eq 'Bỏ chọn phòng WardA-101') `
        'a11y 19b: selected button announces deselect action with room' "name=$($b1.AccessibleName)"
    Assert-Check ($b1.AccessibleName.StartsWith($b1.Text)) `
        'a11y 19b: accessible name starts with the visible button text (selected)'
    Assert-Check ($b2.AccessibleName -eq 'Chọn phòng WardA-102') `
        'a11y 19b: unselected sibling keeps the select action name' "name=$($b2.AccessibleName)"

    # 19c. Deselect via card surface click: name returns to the select action.
    $c1 = Get-EntryCard $e1
    Invoke-CardClick $c1
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'a11y 19c: deselected'
    Assert-Check ($b1.AccessibleName -eq 'Chọn phòng WardA-101' -and $b1.Text -eq 'Chọn phòng') `
        'a11y 19c: deselected button announces select action again' "name=$($b1.AccessibleName) text=$($b1.Text)"

    # 19d. Selection via card surface click also syncs the name.
    Invoke-CardClick $c1
    Assert-Check ($b1.AccessibleName -eq 'Bỏ chọn phòng WardA-101') `
        'a11y 19d: card-click selection syncs the accessible name' "name=$($b1.AccessibleName)"

    # 19e. Routine refresh and UpdateFreshness keep the instance and the synced name.
    Invoke-Bind $dash $access $list ([TimeSpan]::FromMilliseconds(300))
    Settle-Layout $hosted
    $b1After = Get-EntryButton (Get-Entry $dash 'WardA-101')
    Assert-Check ([object]::ReferenceEquals($b1, $b1After)) 'a11y 19e: refresh keeps the same button instance'
    Assert-Check ($b1After.AccessibleName -eq 'Bỏ chọn phòng WardA-101') `
        'a11y 19e: refresh keeps the synced deselect name' "name=$($b1After.AccessibleName)"
    $null = $updateMethod.Invoke($dash, [object[]]@([TimeSpan]::FromSeconds(1)))
    Assert-Check ($b1After.AccessibleName -eq 'Bỏ chọn phòng WardA-101') `
        'a11y 19e: UpdateFreshness keeps the synced name' "name=$($b1After.AccessibleName)"
    Assert-SelectionNameInvariant $dash 'a11y 19e: name invariant holds across refresh with active selection'

    # 19f. Scope change rebuilds buttons unselected with select names.
    $accessB = New-Access $apptB ([string[]]@('WardA-101', 'WardA-102'))
    Invoke-Bind $dash $accessB $list ([TimeSpan]::Zero)
    Settle-Layout $hosted
    $b1New = Get-EntryButton (Get-Entry $dash 'WardA-101')
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'a11y 19f: scope change cleared selection'
    Assert-Check ($b1New.AccessibleName -eq 'Chọn phòng WardA-101' -and $b1New.Text -eq 'Chọn phòng') `
        'a11y 19f: scope-change rebuild resets to the select action name' "name=$($b1New.AccessibleName)"

    # 19g. Stale-selection suppression on refresh restores select names on survivors.
    $b1New.PerformClick()
    Assert-Check ($b1New.AccessibleName -eq 'Bỏ chọn phòng WardA-101') 'a11y 19g: re-selected before suppression'
    $r2only = New-RoomList @($r2)
    Invoke-Bind $dash $accessB $r2only ([TimeSpan]::Zero)
    Assert-Check ($null -eq $selectedProp.GetValue($dash)) 'a11y 19g: stale selection suppressed'
    $b2After = Get-EntryButton (Get-Entry $dash 'WardA-102')
    Assert-Check ($b2After.AccessibleName -eq 'Chọn phòng WardA-102') `
        'a11y 19g: surviving button keeps the select name after suppression' "name=$($b2After.AccessibleName)"
    Assert-SelectionNameInvariant $dash 'a11y 19g: name invariant holds after stale-selection suppression'

    # 19h. ShowStatus clears cards; re-bind creates fresh select-named buttons.
    $null = $showStatusMethod.Invoke($dash, [object[]]@('Mất kết nối.', $errorTone))
    Assert-Check ((Get-Cards $dash).Count -eq 0) 'a11y 19h: status mode clears cards'
    Invoke-Bind $dash $accessB $list ([TimeSpan]::Zero)
    $b1Fresh = Get-EntryButton (Get-Entry $dash 'WardA-101')
    Assert-Check ($b1Fresh.AccessibleName -eq 'Chọn phòng WardA-101') `
        'a11y 19h: re-bind after status creates a select-named button' "name=$($b1Fresh.AccessibleName)"
    Assert-SelectionNameInvariant $dash 'a11y 19h: name invariant holds after re-bind'
}
finally { $hosted.Container.Dispose() }

# ===================== summary =====================
Write-Output ''
Write-Output "Checks run: $script:checkCount; failures: $($script:failures.Count)"
if ($script:failures.Count -gt 0) {
    Write-Output 'FAILED checks:'
    foreach ($failure in $script:failures) { Write-Output "  - $failure" }
    exit 1
}
Write-Output 'ALL CHECKS PASSED'
exit 0
