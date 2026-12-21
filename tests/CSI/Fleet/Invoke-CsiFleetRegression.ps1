#Requires -Version 7.0
<#
.SYNOPSIS
    Offline, offscreen regression checks for the CSI ticket 06 FleetDashboard
    (src/UI/CSI/Fleet/FleetDashboard.cs, internal HospitalUsers.Forms.FleetDashboard).

.DESCRIPTION
    Isolated synthetic harness. It loads the built Release DLLs by reflection only
    (no project references, no project file changes), creates the internal dashboard
    without showing any window, and asserts:

      1. Static guards    - no Timer/HttpClient/SqlClient fields, no TextBox anywhere
                            in the dashboard tree (never collects keys, no network/timers).
      2. Inventory        - Bind builds one DeviceStatusCard per fixture node, in fleet order.
      3. Freshness        - age is applied directly via SyncStatus.Live (transport+display
                            elapsed since request start, per the ticket 05/06 dispatch
                            contract "Age includes request duration"); boundary 29.9/30.0 s,
                            no-sample Neutral, future-sample Error, stale Warning, fleet-level
                            partial/all-live texts, monotonic clamp, 30 s display cap clears
                            cards + totals + actions immediately.
      4. Action gating    - write buttons only for Fleet && Manage && Role==DeviceTechnician
                            and eligible node (assign/rotate/remap matrix incl. retired,
                            pending, room-less, single-room cases).
      5. Events           - ActionRequested raises only assign/rotate/remap with the CURRENT
                            node snapshot; recheck refuses after permission/state change and
                            after the 30 s cap; hidden or expired actions cannot raise even
                            when invoked programmatically.
      6. Focus mechanism  - identical rebind updates cards and action buttons in place
                            (same instances, no dispose/recreate), so focus is preserved.
      7. Scroll           - identical rebind keeps the fleet scroll offset.
      8. Wrap width       - SetWrapWidth re-applies only when the available width changes
                            (perturbation probe), incl. the Resize path.
      9. ClearView        - disposes cards, clears state, safe no-op UpdateFreshness after.
     10. ShowStatus       - switches to the status view, retains data, and identical
                            refreshes keep the StatePanel scroll offset (01 R3 delegation).
     11. Empty fleet      - normal empty state with zeroed summary.
     12. Scope change     - a different appointment clears prior cards immediately.
     13. Offscreen render - DrawToBitmap at 1024/800/780/700 px wide: no exception,
                            cards render, no horizontal overflow; PNG evidence in temp.
     14. Scope fail-closed - Fleet=false, zero authorized rooms and cross-scope roomed
                            nodes display, count and raise nothing; assign only when a
                            valid destination room exists (review 06-r1 P1).
     15. Expiry clearing   - the 30 s cap on Bind and UpdateFreshness clears cards, totals
                            and actions and shows the expired status; fresh Bind recovers
                            (review 06-r1 P2).
     16. Hidden actions    - ShowStatus hides action buttons explicitly (own state false,
                            not only inherited) and programmatic clicks on hidden actions
                            raise nothing; rebind after a hidden parent shows no stale
                            buttons (review 06-r1 P2).
     17. Keyboard          - the dashboard is a parent Tab stop (parent walk treats a
                            UserControl as ONE stop, 01 R3) and the internal walk reaches
                            the technician actions; a read-only overflowing fleet scroll
                            region is a keyboard target and scrolls via simulated
                            ProcessCmdKey; non-overflowing content adds no extra stop
                            (review 06-r1 P2).
     18. Responsive header - the header sits in its own scroll viewport (R2): at 640x360 the
                            capped header scrolls with keyboard access so EVERY metric card and
                            the freshness indicator have actual fully-visible bounds when
                            scrolled into view; fitting layouts show everything without
                            scrolling and add no tab stop; regrowth removes the overflow
                            (review 06-r1 P2 + 06-r2 P2).
     19. Malformed rooms   - null/empty/whitespace room entries are rejected fail-closed for
                            scope, counting and action eligibility (assign/remap destinations)
                            without duplicating the server room registry (review 06-r2 P2).
     20. Ancestor reveal   - binding while the dashboard is hidden then revealing recomputes
                            eligible action buttons immediately (no freshness tick), while
                            programmatic clicks stay refused whenever the chain is hidden
                            (review 06-r2 P2).

    Synthetic fixtures only (tests/CSI/Fixtures/synthetic-fixtures.v1.json shapes):
    no network, no services, no SQL Server, no data access, no hardware, no visible UI.
    Offscreen checks are NOT interactive evidence: native focus, physical keyboard,
    screen reader, real DPI transitions and GDI stress remain unverified (root performs
    interactive verification per spec section 16).

.EXAMPLE
    pwsh -NoProfile -File tests/CSI/Fleet/Invoke-CsiFleetRegression.ps1

    Exit code 0 = all checks passed, 1 = at least one failure.
#>
[CmdletBinding()]
param(
    [string]$BinDir = (Join-Path $PSScriptRoot '..\..\..\src\UI\bin\Release\net10.0-windows')
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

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

function Get-InstanceField($Object, [string]$Name) {
    $field = $Object.GetType().GetField($Name, $instanceFlags)
    if ($null -eq $field) { throw "Field '$Name' not found on $($Object.GetType().FullName)" }
    # Unary comma: collections must not be unrolled by the pipeline.
    return ,$field.GetValue($Object)
}

function Invoke-Method($Object, [string]$Name, [object[]]$ArgList) {
    $m = $Object.GetType().GetMethod($Name, $instanceFlags)
    if ($null -eq $m) { throw "Method '$Name' not found on $($Object.GetType().FullName)" }
    return $m.Invoke($Object, $ArgList)
}

# ---- reflected types (dashboard and contracts are internal) ----
$dashType       = $ui.GetType('HospitalUsers.Forms.FleetDashboard', $true)
$cardType       = $ui.GetType('HospitalUsers.Forms.CsiControls.DeviceStatusCard', $true)
$metricType     = $ui.GetType('HospitalUsers.Forms.CsiControls.MetricCard', $true)
$indicatorType  = $ui.GetType('HospitalUsers.Forms.CsiControls.StatusIndicator', $true)
$panelType      = $ui.GetType('HospitalUsers.Forms.CsiControls.StatePanel', $true)
$toneType       = $ui.GetType('HospitalUsers.Forms.CsiControls.CsiTone', $true)
$accessType     = $shared.GetType('Hospital.Csi.ConsoleAccess', $true)
$fleetType      = $shared.GetType('Hospital.Csi.FleetSummary', $true)
$nodeType       = $shared.GetType('Hospital.Csi.NodeHealth', $true)

$toneNeutral = [System.Enum]::Parse($toneType, 'Neutral')
$toneLive    = [System.Enum]::Parse($toneType, 'Live')
$toneWarning = [System.Enum]::Parse($toneType, 'Warning')
$toneError   = [System.Enum]::Parse($toneType, 'Error')

$onClickM = [System.Windows.Forms.Button].GetMethod('OnClick', $instanceFlags)

# ---- event sink: records Device|operation|Uploads of every raised ActionRequested ----
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Reflection;
public sealed class FleetActionSink
{
    public readonly List<string> Raised = new List<string>();
    public void OnAction<T>(T node, string operation)
    {
        var t = node.GetType();
        var device = Convert.ToString(t.GetProperty("Device").GetValue(node, null));
        var uploads = Convert.ToString(t.GetProperty("Uploads").GetValue(node, null));
        Raised.Add(device + "|" + operation + "|" + uploads);
    }
    public Delegate MakeHandler(Type eventHandlerType, Type nodeType)
    {
        var m = GetType().GetMethod("OnAction").MakeGenericMethod(nodeType);
        return Delegate.CreateDelegate(eventHandlerType, this, m);
    }
}
'@

# ---- synthetic record factories (explicit arrays: no pipeline unrolling, nulls preserved) ----
function New-Record($Type, [object[]]$ArgList) {
    $ctor = $Type.GetConstructors() | Where-Object { $_.GetParameters().Count -eq $ArgList.Count } | Select-Object -First 1
    if ($null -eq $ctor) { throw "No public ctor with $($ArgList.Count) parameters on $($Type.FullName)" }
    return $ctor.Invoke($ArgList)
}

function New-NodeEx($Device, $Model, $Room, $Retired, $Uploads, $Errors, $Seen, $Rate, $Pending) {
    # Params stay untyped on purpose: a [string] param would turn $null into "",
    # but NodeHealth.Room relies on a real $null. Argument-mode literals can arrive
    # PSObject-wrapped, which reflection cannot map to Nullable<T>: unwrap every slot.
    $a = [object[]]::new(9)
    $a[0] = [string]$Device; $a[1] = [string]$Model; $a[2] = $Room; $a[3] = [bool]$Retired
    $a[4] = [long]$Uploads; $a[5] = [long]$Errors; $a[6] = $Seen; $a[7] = $Rate; $a[8] = [bool]$Pending
    for ($i = 0; $i -lt 9; $i++) {
        if ($a[$i] -is [System.Management.Automation.PSObject]) { $a[$i] = $a[$i].BaseObject }
    }
    return New-Record $nodeType -ArgList $a
}

function New-FleetEx([DateTimeOffset]$Server, [object[]]$Nodes) {
    $arr = [System.Array]::CreateInstance($nodeType, $Nodes.Count)
    for ($i = 0; $i -lt $Nodes.Count; $i++) {
        $node = $Nodes[$i]
        if ($node -is [System.Management.Automation.PSObject]) { $node = $node.BaseObject }
        $arr.SetValue($node, $i)
    }
    $a = [object[]]::new(2)
    $a[0] = $Server; $a[1] = $arr
    return New-Record $fleetType -ArgList $a
}

function New-Access([string]$Role = 'DeviceTechnician', [bool]$Fleet = $true, [bool]$Manage = $true,
    [string[]]$Rooms = @('WardA-101', 'WardA-102'), [Guid]$Appointment = '06a00000-0000-4000-8000-000000000006') {
    $a = [object[]]::new(6)
    $a[0] = $Appointment; $a[1] = $Role; $a[2] = 'fleet'; $a[3] = $Rooms; $a[4] = $Fleet; $a[5] = $Manage
    return New-Record $accessType -ArgList $a
}

# ---- approved fixture shapes (tests/CSI/Fixtures/synthetic-fixtures.v1.json) ----
$fixturePath = Join-Path $PSScriptRoot '..\Fixtures\synthetic-fixtures.v1.json'
$fixture = Get-Content -LiteralPath $fixturePath -Raw | ConvertFrom-Json

function New-NodeFromJson($N) {
    $seen = if ($null -ne $N.seenUtc) { [DateTimeOffset]::Parse([string]$N.seenUtc) } else { $null }
    $rate = if ($null -ne $N.rateHz) { [double]$N.rateHz } else { $null }
    $room = if ($null -ne $N.room) { [string]$N.room } else { $null }
    return New-NodeEx ([string]$N.device) ([string]$N.model) $room ([bool]$N.retired) `
        ([long]$N.uploads) ([long]$N.errors) $seen $rate ([bool]$N.pending)
}

function New-FleetFromJson($F) {
    $nodes = @()
    foreach ($n in $F.nodes) { $nodes += New-NodeFromJson $n }
    return New-FleetEx ([DateTimeOffset]::Parse([string]$F.serverUtc)) $nodes
}

$server = [DateTimeOffset]::Parse([string]$fixture.fleets[0].serverUtc) # 2026-01-15T08:05:00Z
$fleet1 = New-FleetFromJson $fixture.fleets[0]   # 4 nodes: live, pending, room-less, retired
$fleet2 = New-FleetFromJson $fixture.fleets[1]   # 1 node: esp32-03 now in WardA-102

# ---- dashboard helpers ----
function New-Dashboard([int]$Width = 1024, [int]$Height = 700) {
    $d = [System.Activator]::CreateInstance($dashType, $true)
    $d.ClientSize = [System.Drawing.Size]::new($Width, $Height)
    $d.CreateControl() # offscreen handle so Resize/layout/AutoScroll paths really run
    return $d
}

function Invoke-Bind($Dash, $Access, $Fleet, [TimeSpan]$Age) {
    $a = [object[]]::new(3)
    $a[0] = $Access; $a[1] = $Fleet; $a[2] = $Age
    Invoke-Method $Dash 'Bind' $a
}

function Invoke-UpdateFreshness($Dash, [TimeSpan]$Age) {
    Invoke-Method $Dash 'UpdateFreshness' ([object[]]@($Age))
}

function Invoke-ShowStatus($Dash, [string]$Text, $Tone) {
    $a = [object[]]::new(2)
    $a[0] = $Text; $a[1] = $Tone
    Invoke-Method $Dash 'ShowStatus' $a
}

function Invoke-SetWrap($Dash, [int]$Width) {
    Invoke-Method $Dash 'SetWrapWidth' ([object[]]@($Width))
}

function Get-Views($Dash) { return ,(Get-InstanceField $Dash 'views') }

function Get-View($Dash, [string]$Device) {
    $views = Get-Views $Dash
    if ($views.ContainsKey($Device)) { return $views[$Device] }
    return $null
}

function Get-ViewField($View, [string]$Name) {
    $f = $View.GetType().GetField($Name, $instanceFlags)
    if ($null -eq $f) { throw "Field '$Name' not found on NodeView" }
    return $f.GetValue($View)
}

function Get-IndicatorState($Indicator) {
    $dot = Get-InstanceField $Indicator 'dot'
    $toneProp = $dot.GetType().GetProperty('Tone', $instanceFlags)
    return @{
        Text = $Indicator.AccessibleDescription
        Tone = $toneProp.GetValue($dot).ToString()
    }
}

function Get-CardFreshness($Card) {
    $fresh = $cardType.GetProperty('Freshness').GetValue($Card)
    return Get-IndicatorState $fresh
}

function Get-DashFreshness($Dash) {
    return Get-IndicatorState (Get-InstanceField $Dash 'fleetFreshness')
}

function Get-ScrollHost($Dash) { return Get-InstanceField $Dash 'scrollHost' }
function Get-HeaderScroll($Dash) { return Get-InstanceField $Dash 'headerScroll' }
function Get-CardsFlow($Dash) { return ,(Get-InstanceField $Dash 'cardsFlow') }
function Get-StatePanel($Dash) { return Get-InstanceField $Dash 'statePanel' }

# Bounds của control trong toạ độ viewport của $Ancestor (cộng dồn Left/Top qua các cha;
# WinForms AutoScroll di chuyển con thật nên toạ độ đã gồm offset cuộn hiện tại).
function Get-ViewBounds($Control, $Ancestor) {
    $x = 0; $y = 0; $c = $Control
    while ($null -ne $c -and -not [object]::ReferenceEquals($c, $Ancestor)) {
        $x += $c.Left; $y += $c.Top
        $c = $c.Parent
    }
    return [System.Drawing.Rectangle]::new($x, $y, $Control.Width, $Control.Height)
}

function Test-FullyInside($Rect, $ClientSize) {
    return ($Rect.X -ge 0 -and $Rect.Y -ge 0 -and
        $Rect.Right -le $ClientSize.Width -and $Rect.Bottom -le $ClientSize.Height)
}

# Mảng phòng kiểu string[] GIỮ ĐƯỢC phần tử $null thật (param [string[]] của PowerShell sẽ
# biến $null thành "" nên phải xây bằng Array.CreateInstance + SetValue).
function New-RoomArray([object[]]$Entries) {
    $arr = [System.Array]::CreateInstance([string], $Entries.Count)
    for ($i = 0; $i -lt $Entries.Count; $i++) { $arr.SetValue($Entries[$i], $i) }
    return ,$arr
}

# ConsoleAccess với mảng phòng thô (có thể chứa $null/"" /khoảng trắng) để kiểm thử fail-closed.
function New-AccessRawRooms([object]$Rooms, [string]$Role = 'DeviceTechnician', [bool]$Fleet = $true,
    [bool]$Manage = $true, [Guid]$Appointment = '06a00000-0000-4000-8000-000000000006') {
    $a = [object[]]::new(6)
    $a[0] = $Appointment; $a[1] = $Role; $a[2] = 'fleet'; $a[3] = $Rooms; $a[4] = $Fleet; $a[5] = $Manage
    return New-Record $accessType -ArgList $a
}

function Get-ScrollOffsetY($ScrollHost) { return -$ScrollHost.AutoScrollPosition.Y }

function Invoke-ButtonClick($Button) {
    $onClickM.Invoke($Button, [object[]]@([System.EventArgs]::Empty))
}

function Count-TextBoxes($Control) {
    $n = if ($Control -is [System.Windows.Forms.TextBox]) { 1 } else { 0 }
    foreach ($c in $Control.Controls) { $n += Count-TextBoxes $c }
    return $n
}

function New-ManyNodeFleet([DateTimeOffset]$Server, [int]$Count) {
    $nodes = @()
    for ($i = 0; $i -lt $Count; $i++) {
        $room = if ($i % 2 -eq 0) { 'WardA-101' } else { 'WardA-102' }
        $nodes += New-NodeEx ("esp32-{0:D2}" -f (10 + $i)) 'ESP32' $room $false (10 * $i) ($i % 3) `
            ($Server.AddSeconds(-2)) ([double]1.0) $false
    }
    return New-FleetEx $Server $nodes
}

$techAccess = New-Access
$transport = [TimeSpan]::FromMilliseconds(200)

Write-Output 'CSI 06 FleetDashboard regression harness (offline, offscreen, synthetic fixtures only)'
Write-Output "BinDir: $BinDir"
Write-Output "Fixture: $fixturePath"
Write-Output ''

# ===================== 1. Static guards: no network, no timers, no key collection =====================
Write-Output '[1] Static guards: no Timer/HttpClient/SqlClient fields; no TextBox in the tree'

$badFields = $dashType.GetFields($instanceFlags -bor $staticFlags) | Where-Object {
    $_.FieldType.FullName -match 'Timer|HttpClient|SqlClient|Socket|WebClient'
}
Assert-Check ($null -eq $badFields -or $badFields.Count -eq 0) `
    'guards: FleetDashboard declares no Timer/HttpClient/SqlClient/Socket fields' `
    "found=$($badFields.FieldType.FullName -join ',')"

$d = New-Dashboard
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    Assert-Check ((Count-TextBoxes $d) -eq 0) 'guards: no TextBox anywhere in the bound dashboard tree (never collects keys)'
}
finally { $d.Dispose() }

# ===================== 2. Inventory: one card per fixture node, in fleet order =====================
Write-Output ''
Write-Output '[2] Inventory: Bind builds one DeviceStatusCard per node, in fleet order'

$d = New-Dashboard
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $flow = Get-CardsFlow $d
    Assert-Check ($flow.Controls.Count -eq 4) 'inventory: 4 fixture nodes produce 4 device cards' "count=$($flow.Controls.Count)"
    $views = Get-Views $d
    Assert-Check ($views.Count -eq 4) 'inventory: views dictionary tracks 4 nodes'
    $orderOk = $true
    $expected = @('esp32s3-01', 'esp32s3-02', 'esp32-03', 'esp32-04')
    for ($i = 0; $i -lt 4; $i++) {
        $card = $flow.Controls[$i]
        $view = Get-View $d $expected[$i]
        if (-not [object]::ReferenceEquals($card, (Get-ViewField $view 'Card'))) { $orderOk = $false }
    }
    Assert-Check $orderOk 'inventory: card order matches fleet node order'
    $heading = Get-InstanceField (Get-ViewField (Get-View $d 'esp32s3-01') 'Card') 'heading'
    Assert-Check ($heading.Text -match 'esp32s3-01') 'inventory: card heading shows device identity' "text=$($heading.Text)"
    $scrollHost = Get-ScrollHost $d
    $statePanel = Get-StatePanel $d
    Assert-Check ($scrollHost.Visible -and -not $statePanel.Visible) 'inventory: content view visible, status view hidden after Bind'
}
finally { $d.Dispose() }

# ===================== 3. Freshness: age applied directly, boundaries, states, cap =====================
Write-Output ''
Write-Output '[3] Freshness: SyncStatus.Live with the supplied elapsed age (transport+display)'

$d = New-Dashboard
try {
    # esp32s3-01 seen 2 s before server; Bind age 200 ms -> 2.2 s < 30 s -> live.
    Invoke-Bind $d $techAccess $fleet1 $transport
    $f = Get-CardFreshness (Get-ViewField (Get-View $d 'esp32s3-01') 'Card')
    Assert-Check ($f.Tone -eq 'Live' -and $f.Text -match 'Đang đồng bộ') `
        'freshness: 2 s sample + 200 ms age shows live' "tone=$($f.Tone) text=$($f.Text)"

    # Fleet-level indicator at bind state: 1 of 4 live -> partial warning text.
    $ff = Get-DashFreshness $d
    Assert-Check ($ff.Tone -eq 'Warning' -and $ff.Text -match 'Cập nhật một phần · 1/4') `
        'freshness: fleet indicator shows partial sync 1/4 (Warning)' "tone=$($ff.Tone) text=$($ff.Text)"

    # 27.8 s total -> 29.8 s < 30 s -> still live. A dashboard that wrongly added the
    # stored 200 ms transport on top would show stale here (30.0 s), so this pins the
    # "age already includes request duration" contract.
    Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(27.8))
    $f = Get-CardFreshness (Get-ViewField (Get-View $d 'esp32s3-01') 'Card')
    Assert-Check ($f.Tone -eq 'Live') `
        'freshness: 27.8 s total age (29.8 s sample age) still live - no double-counted transport' "tone=$($f.Tone) text=$($f.Text)"

    # 28.0 s total -> exactly 30.0 s -> not < 30 s -> stale.
    Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(28.0))
    $f = Get-CardFreshness (Get-ViewField (Get-View $d 'esp32s3-01') 'Card')
    Assert-Check ($f.Tone -eq 'Warning' -and $f.Text -match 'Dữ liệu cũ') `
        'freshness: 28.0 s total age (30.0 s sample age) turns stale at the boundary' "tone=$($f.Tone) text=$($f.Text)"

    # Monotonic clamp: a smaller age must not freshen data within one request generation.
    Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(10.0))
    $f = Get-CardFreshness (Get-ViewField (Get-View $d 'esp32s3-01') 'Card')
    Assert-Check ($f.Tone -eq 'Warning') `
        'freshness: smaller age is clamped monotonic within a generation (no freshening)' "tone=$($f.Tone) text=$($f.Text)"

    # No-sample node stays the explicit unavailable state.
    $f = Get-CardFreshness (Get-ViewField (Get-View $d 'esp32s3-02') 'Card')
    Assert-Check ($f.Tone -eq 'Neutral' -and $f.Text -eq 'Chưa có dữ liệu') `
        'freshness: null SeenUtc shows "Chưa có dữ liệu" (Neutral)' "tone=$($f.Tone) text=$($f.Text)"

    # 30 s display cap: content cleared immediately (cards, totals, actions) + expired notice.
    $capCard = Get-ViewField (Get-View $d 'esp32s3-01') 'Card'
    Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(30.0))
    $ff = Get-DashFreshness $d
    Assert-Check ($ff.Tone -eq 'Warning' -and $ff.Text -eq 'Đã hết thời hạn hiển thị') `
        'freshness: 30 s cap shows expired fleet text' "tone=$($ff.Tone) text=$($ff.Text)"
    Assert-Check ((Get-Views $d).Count -eq 0 -and (Get-CardsFlow $d).Controls.Count -eq 0) `
        'freshness: 30 s cap clears all cards and views immediately'
    Assert-Check ($capCard.IsDisposed) 'freshness: 30 s cap disposes the removed cards'
    $capTotalValue = Get-InstanceField (Get-InstanceField $d 'totalCard') 'value'
    Assert-Check ($capTotalValue.Text -eq '') `
        'freshness: 30 s cap clears the summary totals' "value='$($capTotalValue.Text)'"
    $capScroll = Get-ScrollHost $d
    $capState = Get-StatePanel $d
    Assert-Check (-not $capScroll.Visible -and $capState.Visible -and
        $capState.AccessibleDescription -eq 'Đã hết thời hạn hiển thị') `
        'freshness: 30 s cap hides inventory and shows the expired status view'
}
finally { $d.Dispose() }

# Future sample and all-live fleet-level text on a dedicated dashboard.
$d = New-Dashboard
try {
    $futureNode = New-NodeEx 'esp32-future' 'ESP32' 'WardA-101' $false 0 0 ($server.AddSeconds(5)) $null $false
    $futureFleet = New-FleetEx $server @($futureNode)
    Invoke-Bind $d $techAccess $futureFleet $transport
    $f = Get-CardFreshness (Get-ViewField (Get-View $d 'esp32-future') 'Card')
    Assert-Check ($f.Tone -eq 'Error' -and $f.Text -match 'không hợp lệ') `
        'freshness: future sample (seen > server) shows invalid-timestamp Error' "tone=$($f.Tone) text=$($f.Text)"

    $liveNode = New-NodeEx 'esp32-live' 'ESP32' 'WardA-101' $false 5 0 ($server.AddSeconds(-2)) 1.0 $false
    $liveFleet = New-FleetEx $server @($liveNode)
    Invoke-Bind $d $techAccess $liveFleet ([TimeSpan]::Zero)
    $ff = Get-DashFreshness $d
    Assert-Check ($ff.Tone -eq 'Live' -and $ff.Text -match 'Đang đồng bộ · 1/1') `
        'freshness: all-live fleet shows "Đang đồng bộ · 1/1" (Live)' "tone=$($ff.Tone) text=$($ff.Text)"
}
finally { $d.Dispose() }

# UpdateFreshness with nothing bound is a safe no-op.
$d = New-Dashboard
try {
    $threw = $false
    try { Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(5)) } catch { $threw = $true }
    Assert-Check (-not $threw) 'freshness: UpdateFreshness before any Bind is a safe no-op'
}
finally { $d.Dispose() }

# ===================== 4. Action gating matrix =====================
Write-Output ''
Write-Output '[4] Action gating: Fleet && Manage && Role==DeviceTechnician && eligible node'

function Get-ButtonStates($Dash) {
    $states = @{}
    foreach ($device in @('esp32s3-01', 'esp32s3-02', 'esp32-03', 'esp32-04')) {
        $view = Get-View $Dash $device
        if ($null -eq $view) { continue }
        $states[$device] = @{
            Assign = (Get-ViewField $view 'Assign').Visible
            Rotate = (Get-ViewField $view 'Rotate').Visible
            Remap  = (Get-ViewField $view 'Remap').Visible
            Actions = (Get-ViewField $view 'Card').Actions.Visible
        }
    }
    return $states
}

$d = New-Dashboard
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $s = Get-ButtonStates $d
    Assert-Check (-not $s['esp32s3-01'].Assign -and $s['esp32s3-01'].Rotate -and $s['esp32s3-01'].Remap) `
        'gating: roomed node gets rotate+remap, no assign' "=$($s['esp32s3-01'].Assign)/$($s['esp32s3-01'].Rotate)/$($s['esp32s3-01'].Remap)"
    Assert-Check (-not $s['esp32s3-02'].Assign -and $s['esp32s3-02'].Rotate -and -not $s['esp32s3-02'].Remap) `
        'gating: pending node gets rotate only (no remap while transfer pending)'
    Assert-Check ($s['esp32-03'].Assign -and -not $s['esp32-03'].Rotate -and -not $s['esp32-03'].Remap) `
        'gating: room-less node gets assign only'
    Assert-Check (-not $s['esp32-04'].Assign -and -not $s['esp32-04'].Rotate -and -not $s['esp32-04'].Remap -and -not $s['esp32-04'].Actions) `
        'gating: retired node gets no actions and hides the Actions strip'

    # Permission variants: each removed condition must hide every write button.
    foreach ($case in @(
        @{ Name = 'Manage=false'; Access = (New-Access -Manage $false) },
        @{ Name = 'Role=ItManager'; Access = (New-Access -Role 'ItManager') },
        @{ Name = 'Fleet=false'; Access = (New-Access -Fleet $false) })) {
        Invoke-Bind $d $case.Access $fleet1 $transport
        $s = Get-ButtonStates $d
        $anyVisible = $false
        foreach ($device in $s.Keys) {
            if ($s[$device].Assign -or $s[$device].Rotate -or $s[$device].Remap) { $anyVisible = $true }
        }
        Assert-Check (-not $anyVisible) "gating: $($case.Name) hides all write buttons"
    }

    # Single authorized room: remap needs a different destination room.
    Invoke-Bind $d (New-Access -Rooms @('WardA-101')) $fleet1 $transport
    $s = Get-ButtonStates $d
    Assert-Check ($s['esp32s3-01'].Rotate -and -not $s['esp32s3-01'].Remap) `
        'gating: single-room access shows rotate but no remap (no destination)'
    Assert-Check (-not (Get-Views $d).ContainsKey('esp32-04')) `
        'gating: single-room access does not display the cross-scope WardA-102 node'
}
finally { $d.Dispose() }

# ===================== 5. Events: raise with current node, recheck refuses stale state =====================
Write-Output ''
Write-Output '[5] Events: ActionRequested for assign/rotate/remap only, with recheck before raising'

$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo = $dashType.GetEvent('ActionRequested')
$handler = $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType)
$eventInfo.AddEventHandler($d, $handler)
try {
    Invoke-Bind $d $techAccess $fleet1 $transport

    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate')
    Assert-Check ($sink.Raised.Count -eq 1 -and $sink.Raised[0] -eq 'esp32s3-01|rotate|120') `
        'event: rotate raises with device, operation and current uploads' "raised=$($sink.Raised -join ';')"

    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32-03') 'Assign')
    Assert-Check ($sink.Raised.Count -eq 2 -and $sink.Raised[1] -eq 'esp32-03|assign|0') `
        'event: assign raises for room-less node' "raised=$($sink.Raised -join ';')"

    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32s3-01') 'Remap')
    Assert-Check ($sink.Raised.Count -eq 3 -and $sink.Raised[2] -eq 'esp32s3-01|remap|120') `
        'event: remap raises for eligible node' "raised=$($sink.Raised -join ';')"

    # Recheck refuses: pending node remap button is hidden; a stale click must not raise.
    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32s3-02') 'Remap')
    Assert-Check ($sink.Raised.Count -eq 3) 'event: recheck refuses remap on pending node (hidden button click)'

    # Recheck refuses: retired node rotate.
    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32-04') 'Rotate')
    Assert-Check ($sink.Raised.Count -eq 3) 'event: recheck refuses rotate on retired node'

    # Payload currency: rebind same scope with updated node values; event must carry the NEW snapshot.
    $updatedNodes = @()
    foreach ($n in $fixture.fleets[0].nodes) {
        $uploads = if ($n.device -eq 'esp32s3-01') { 999 } else { [long]$n.uploads }
        $updatedNodes += New-NodeEx ([string]$n.device) ([string]$n.model) `
            $(if ($null -ne $n.room) { [string]$n.room } else { $null }) ([bool]$n.retired) `
            $uploads ([long]$n.errors) `
            $(if ($null -ne $n.seenUtc) { [DateTimeOffset]::Parse([string]$n.seenUtc) } else { $null }) `
            $(if ($null -ne $n.rateHz) { [double]$n.rateHz } else { $null }) ([bool]$n.pending)
    }
    $updatedFleet = New-FleetEx $server $updatedNodes
    Invoke-Bind $d $techAccess $updatedFleet $transport
    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate')
    Assert-Check ($sink.Raised.Count -eq 4 -and $sink.Raised[3] -eq 'esp32s3-01|rotate|999') `
        'event: payload uses the CURRENT node snapshot after rebind (uploads 999, not stale 120)' "raised=$($sink.Raised -join ';')"

    # Recheck refuses after node state change: node becomes retired on rebind.
    $retiredNodes = @()
    foreach ($n in $fixture.fleets[0].nodes) {
        $retired = if ($n.device -eq 'esp32s3-01') { $true } else { [bool]$n.retired }
        $retiredNodes += New-NodeEx ([string]$n.device) ([string]$n.model) `
            $(if ($null -ne $n.room) { [string]$n.room } else { $null }) $retired `
            ([long]$n.uploads) ([long]$n.errors) `
            $(if ($null -ne $n.seenUtc) { [DateTimeOffset]::Parse([string]$n.seenUtc) } else { $null }) `
            $(if ($null -ne $n.rateHz) { [double]$n.rateHz } else { $null }) ([bool]$n.pending)
    }
    $retiredFleet = New-FleetEx $server $retiredNodes
    Invoke-Bind $d $techAccess $retiredFleet $transport
    $rotateBtn = Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate'
    Assert-Check (-not $rotateBtn.Visible) 'event: rebind with retired node hides its rotate button'
    Invoke-ButtonClick $rotateBtn
    Assert-Check ($sink.Raised.Count -eq 4) 'event: recheck refuses click on node that became retired'

    # Recheck refuses after permission revocation (same appointment, Manage removed -> scope change
    # clears; use role change on a fresh dashboard to exercise the in-place recheck path).
    $d2 = New-Dashboard
    $sink2 = [FleetActionSink]::new()
    $handler2 = $sink2.MakeHandler($eventInfo.EventHandlerType, $nodeType)
    $eventInfo.AddEventHandler($d2, $handler2)
    try {
        Invoke-Bind $d2 $techAccess $fleet1 $transport
        Invoke-Bind $d2 (New-Access -Role 'ItManager') $fleet1 $transport
        $rotate2 = Get-ViewField (Get-View $d2 'esp32s3-01') 'Rotate'
        Assert-Check (-not $rotate2.Visible) 'event: role change to ItManager hides write buttons'
        Invoke-ButtonClick $rotate2
        Assert-Check ($sink2.Raised.Count -eq 0) 'event: recheck refuses click after role revocation'
    }
    finally { $d2.Dispose() }

    # Expiry guard: at the 30 s cap the view is cleared; a programmatic click on the
    # pre-expiry button must not raise even when invoked directly.
    Invoke-Bind $d $techAccess $fleet1 $transport
    $preExpiryRotate = Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate'
    Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(31))
    Assert-Check ((Get-Views $d).Count -eq 0) `
        'event: 30 s cap clears views so no action target remains'
    $threw = $false
    try { Invoke-ButtonClick $preExpiryRotate } catch { $threw = $true }
    Assert-Check ($sink.Raised.Count -eq 4) `
        'event: no action raises on data past the 30 s display cap (programmatic click refused)' `
        "raised=$($sink.Raised -join ';') threw=$threw"

    # Recovery: a fresh Bind restores eligible actions.
    Invoke-Bind $d $techAccess $fleet1 $transport
    $rotateBtn = Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate'
    Assert-Check ($rotateBtn.Visible) 'event: fresh Bind restores eligible write actions after expiry'
}
finally { $d.Dispose() }

# ===================== 6. Focus mechanism: in-place rebind, no dispose/recreate =====================
Write-Output ''
Write-Output '[6] Focus mechanism: identical rebind keeps card, button and Actions instances'

$d = New-Dashboard
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $view = Get-View $d 'esp32s3-01'
    $cardBefore = Get-ViewField $view 'Card'
    $rotateBefore = Get-ViewField $view 'Rotate'
    $actionsBefore = $cardBefore.Actions

    Invoke-Bind $d $techAccess (New-FleetFromJson $fixture.fleets[0]) $transport
    $view = Get-View $d 'esp32s3-01'
    Assert-Check ([object]::ReferenceEquals($cardBefore, (Get-ViewField $view 'Card'))) `
        'focus: identical rebind keeps the same DeviceStatusCard instance (no recreate)'
    Assert-Check ([object]::ReferenceEquals($rotateBefore, (Get-ViewField $view 'Rotate'))) `
        'focus: identical rebind keeps the same action button instance (no recreate)'
    Assert-Check ([object]::ReferenceEquals($actionsBefore, ((Get-ViewField $view 'Card').Actions))) `
        'focus: identical rebind keeps the same Actions strip instance'
    Assert-Check (-not $cardBefore.IsDisposed) 'focus: card is not disposed on identical rebind'

    # In-place value update reaches the existing card labels.
    $updatedNodes = @()
    foreach ($n in $fixture.fleets[0].nodes) {
        $uploads = if ($n.device -eq 'esp32s3-01') { 121 } else { [long]$n.uploads }
        $updatedNodes += New-NodeEx ([string]$n.device) ([string]$n.model) `
            $(if ($null -ne $n.room) { [string]$n.room } else { $null }) ([bool]$n.retired) `
            $uploads ([long]$n.errors) `
            $(if ($null -ne $n.seenUtc) { [DateTimeOffset]::Parse([string]$n.seenUtc) } else { $null }) `
            $(if ($null -ne $n.rateHz) { [double]$n.rateHz } else { $null }) ([bool]$n.pending)
    }
    Invoke-Bind $d $techAccess (New-FleetEx $server $updatedNodes) $transport
    $counters = Get-InstanceField $cardBefore 'counters'
    Assert-Check ($counters.Text -match '121') `
        'focus: rebind updates card text in place (counters show 121)' "text=$($counters.Text)"
    Assert-Check ([object]::ReferenceEquals($cardBefore, (Get-ViewField (Get-View $d 'esp32s3-01') 'Card'))) `
        'focus: card instance still identical after value-changing rebind'
}
finally { $d.Dispose() }

# ===================== 7. Scroll: identical rebind keeps the fleet scroll offset =====================
Write-Output ''
Write-Output '[7] Scroll: identical rebind preserves the fleet scroll offset'

$d = New-Dashboard -Width 1024 -Height 360
try {
    $manyFleet = New-ManyNodeFleet $server 12
    Invoke-Bind $d $techAccess $manyFleet $transport
    $scrollHost = Get-ScrollHost $d
    Assert-Check ($scrollHost.DisplayRectangle.Height -gt $scrollHost.ClientSize.Height) `
        'scroll: 12-node fleet overflows the viewport (scrollable)' `
        "display=$($scrollHost.DisplayRectangle.Height) client=$($scrollHost.ClientSize.Height)"
    $scrollHost.AutoScrollPosition = [System.Drawing.Point]::new(0, 80)
    $offsetBefore = Get-ScrollOffsetY $scrollHost
    Assert-Check ($offsetBefore -eq 80) 'scroll: offset 80 applied' "offset=$offsetBefore"

    $cardBefore = Get-ViewField (Get-View $d 'esp32-10') 'Card'
    Invoke-Bind $d $techAccess (New-ManyNodeFleet $server 12) $transport
    $offsetAfter = Get-ScrollOffsetY $scrollHost
    Assert-Check ($offsetAfter -eq 80) 'scroll: identical rebind keeps scroll offset 80' "offset=$offsetAfter"
    Assert-Check ([object]::ReferenceEquals($cardBefore, (Get-ViewField (Get-View $d 'esp32-10') 'Card'))) `
        'scroll: rebind did not recreate cards (scroll + focus mechanism intact)'
}
finally { $d.Dispose() }

# ===================== 8. Wrap width: re-apply only when available width changes =====================
Write-Output ''
Write-Output '[8] Wrap width: SetWrapWidth re-applies only on actual width change (perturbation probe)'

$d = New-Dashboard -Width 1024 -Height 700
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $card = Get-ViewField (Get-View $d 'esp32s3-01') 'Card'
    # 1024 - 24 padding = 1000 >= 930 two-column threshold -> default 445 logical card width.
    Assert-Check ($card.MinimumSize.Width -eq 445) `
        'wrap: wide dashboard keeps default 445 px cards (two-column flow)' "min=$($card.MinimumSize.Width)"

    Invoke-SetWrap $d 600
    Assert-Check ($card.MinimumSize.Width -eq 556 -and $card.MaximumSize.Width -eq 556) `
        'wrap: 600 px available -> single-column card width 556 (600-44)' "min=$($card.MinimumSize.Width) max=$($card.MaximumSize.Width)"

    # Perturb the card, then repeat the SAME width: the guard must skip re-application.
    $card.MaximumSize = [System.Drawing.Size]::new(123, 0)
    Invoke-SetWrap $d 600
    Assert-Check ($card.MaximumSize.Width -eq 123) `
        'wrap: identical width does NOT re-apply SetWrapWidth (perturbation survives)' "max=$($card.MaximumSize.Width)"

    Invoke-SetWrap $d 700
    Assert-Check ($card.MaximumSize.Width -eq 656) `
        'wrap: changed width re-applies (700-44=656)' "max=$($card.MaximumSize.Width)"

    # Resize path with the same available width must also skip; a new width must re-apply.
    $card.MaximumSize = [System.Drawing.Size]::new(123, 0)
    $d.ClientSize = [System.Drawing.Size]::new(724, 700) # available 700 == last applied
    Assert-Check ($card.MaximumSize.Width -eq 123) `
        'wrap: Resize to the same available width does not re-apply' "max=$($card.MaximumSize.Width)"
    $d.ClientSize = [System.Drawing.Size]::new(824, 700) # available 800 -> 756
    Assert-Check ($card.MaximumSize.Width -eq 756) `
        'wrap: Resize to a new available width re-applies (800-44=756)' "max=$($card.MaximumSize.Width)"
}
finally { $d.Dispose() }

# ===================== 9. ClearView =====================
Write-Output ''
Write-Output '[9] ClearView: disposes cards, clears state, safe afterwards'

$d = New-Dashboard
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $card = Get-ViewField (Get-View $d 'esp32s3-01') 'Card'
    Invoke-Method $d 'ClearView' ([object[]]@())
    $flow = Get-CardsFlow $d
    Assert-Check ($flow.Controls.Count -eq 0) 'clear: cards removed from the flow'
    Assert-Check ($card.IsDisposed) 'clear: removed cards are disposed'
    Assert-Check ((Get-Views $d).Count -eq 0) 'clear: views dictionary emptied'
    Assert-Check ($null -eq (Get-InstanceField $d 'currentFleet')) 'clear: current fleet released'
    Assert-Check ((Get-InstanceField $d 'lastTotalAge') -eq [TimeSpan]::Zero) 'clear: age state reset'
    $scrollHost = Get-ScrollHost $d
    $statePanel = Get-StatePanel $d
    Assert-Check (-not $scrollHost.Visible -and -not $statePanel.Visible) 'clear: both body views hidden (blank stage)'
    $ff = Get-DashFreshness $d
    Assert-Check ($ff.Text -eq 'Chưa có dữ liệu' -and $ff.Tone -eq 'Neutral') 'clear: fleet indicator reset to no-data'

    $threw = $false
    try { Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(5)) } catch { $threw = $true }
    Assert-Check (-not $threw) 'clear: UpdateFreshness after ClearView is a safe no-op'

    Invoke-Bind $d $techAccess $fleet1 $transport
    Assert-Check ((Get-CardsFlow $d).Controls.Count -eq 4) 'clear: dashboard binds again after ClearView'
}
finally { $d.Dispose() }

# ===================== 10. ShowStatus: status view, retained data, identical-refresh scroll keep =====================
Write-Output ''
Write-Output '[10] ShowStatus: status view switch, data retained, identical refresh keeps scroll'

$longText = ('Không thể đồng bộ dữ liệu fleet. Hãy kiểm tra kết nối mạng và quyền truy cập của bạn rồi thử lại. ' * 12).Trim()
$d = New-Dashboard -Width 1024 -Height 260
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    Invoke-ShowStatus $d $longText $toneError
    $statePanel = Get-StatePanel $d
    $scrollHost = Get-ScrollHost $d
    Assert-Check ($statePanel.Visible -and -not $scrollHost.Visible) 'status: ShowStatus switches to the status view'
    Assert-Check ($statePanel.AccessibleDescription -eq $longText) 'status: status text is displayed'
    Assert-Check ((Get-Views $d).Count -eq 4) 'status: bound data is retained while the status view shows'

    # Explicit visibility under the hidden parent: reveal the chain manually (probe only,
    # no recompute runs) and re-read the button - its OWN state must be false, not merely
    # inherited from the hidden scroll host.
    $probeView = Get-View $d 'esp32s3-01'
    $probeRotate = Get-ViewField $probeView 'Rotate'
    $probeCard = Get-ViewField $probeView 'Card'
    $scrollHost.Visible = $true
    $probeCard.Actions.Visible = $true
    $ownState = $probeRotate.Visible
    $probeCard.Actions.Visible = $false
    $scrollHost.Visible = $false
    Assert-Check (-not $ownState) `
        'status: action button own state is explicitly false under the hidden parent' `
        "ownVisible=$ownState"

    $innerScroll = Get-InstanceField $statePanel 'scrollHost'
    Assert-Check ($innerScroll.DisplayRectangle.Height -gt $innerScroll.ClientSize.Height) `
        'status: long message overflows the status viewport (scrollable)' `
        "display=$($innerScroll.DisplayRectangle.Height) client=$($innerScroll.ClientSize.Height)"
    $innerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 40)
    $offsetBefore = Get-ScrollOffsetY $innerScroll

    Invoke-ShowStatus $d $longText $toneError
    $offsetAfter = Get-ScrollOffsetY $innerScroll
    Assert-Check ($offsetAfter -eq $offsetBefore -and $offsetBefore -gt 0) `
        'status: identical ShowStatus refresh keeps the scroll offset (01 R3 delegation)' "before=$offsetBefore after=$offsetAfter"

    Invoke-ShowStatus $d ('Khác: ' + $longText) $toneError
    Assert-Check ((Get-ScrollOffsetY $innerScroll) -eq 0) 'status: changed text resets scroll to the top'
}
finally { $d.Dispose() }

# ===================== 11. Empty fleet: normal empty state =====================
Write-Output ''
Write-Output '[11] Empty fleet: normal empty state with zeroed summary'

$d = New-Dashboard
try {
    $emptyFleet = New-FleetEx $server @()
    Invoke-Bind $d $techAccess $emptyFleet $transport
    $statePanel = Get-StatePanel $d
    $scrollHost = Get-ScrollHost $d
    Assert-Check ($statePanel.Visible -and -not $scrollHost.Visible) 'empty: empty fleet shows the status view'
    Assert-Check ($statePanel.AccessibleDescription -eq 'Không có thiết bị trong phạm vi được cấp.') `
        'empty: explicit empty-state message' "text=$($statePanel.AccessibleDescription)"
    Assert-Check ((Get-CardsFlow $d).Controls.Count -eq 0) 'empty: no device cards'
    $totalCard = Get-InstanceField $d 'totalCard'
    $valueLabel = Get-InstanceField $totalCard 'value'
    Assert-Check ($valueLabel.Text -eq '0') 'empty: summary total shows 0' "value=$($valueLabel.Text)"
    $ff = Get-DashFreshness $d
    Assert-Check ($ff.Tone -eq 'Neutral' -and $ff.Text -eq 'Chưa có dữ liệu') 'empty: fleet indicator neutral no-data'
}
finally { $d.Dispose() }

# ===================== 12. Scope change clears prior data immediately =====================
Write-Output ''
Write-Output '[12] Scope change: different appointment clears prior cards inside Bind'

$d = New-Dashboard
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $oldCard = Get-ViewField (Get-View $d 'esp32s3-01') 'Card'
    $otherAccess = New-Access -Appointment '06a00000-0000-4000-8000-000000000099'
    Invoke-Bind $d $otherAccess $fleet2 $transport
    $flow = Get-CardsFlow $d
    Assert-Check ($flow.Controls.Count -eq 1) 'scope: new scope shows only the new fleet (1 node)' "count=$($flow.Controls.Count)"
    Assert-Check ($oldCard.IsDisposed) 'scope: prior-scope card disposed immediately on scope change'
    Assert-Check ($null -ne (Get-View $d 'esp32-03') -and $null -eq (Get-View $d 'esp32s3-01')) `
        'scope: views reflect only the new fleet snapshot'
}
finally { $d.Dispose() }

# ===================== 13. Offscreen rendering and narrow-layout overflow =====================
Write-Output ''
Write-Output '[13] Offscreen render: DrawToBitmap at 1024/800/780/700 px, no horizontal overflow'

$outDir = Join-Path ([IO.Path]::GetTempPath()) ('csi06-fleet-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $outDir
Write-Output "PNG evidence: $outDir"

foreach ($width in @(1024, 800, 780, 700)) {
    $d = New-Dashboard -Width $width -Height 700
    try {
        Invoke-Bind $d $techAccess $fleet1 $transport
        $bmp = [System.Drawing.Bitmap]::new($width, 700)
        try {
            $d.DrawToBitmap($bmp, [System.Drawing.Rectangle]::new(0, 0, $width, 700))
            $white = 0
            for ($x = 0; $x -lt $width; $x += 8) {
                for ($y = 0; $y -lt 700; $y += 8) {
                    $c = $bmp.GetPixel($x, $y)
                    if ($c.R -gt 250 -and $c.G -gt 250 -and $c.B -gt 250) { $white++ }
                }
            }
            Assert-Check ($white -gt 200) "render: ${width}px offscreen render paints card surfaces (white samples=$white)"
            $png = Join-Path $outDir ("fleet-$width.png")
            $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally { $bmp.Dispose() }

        $flow = Get-CardsFlow $d
        $scrollHost = Get-ScrollHost $d
        $overflow = $false
        foreach ($card in $flow.Controls) {
            if ($card.Bounds.Right -gt $flow.ClientSize.Width + 1) { $overflow = $true }
        }
        Assert-Check (-not $overflow) "render: ${width}px cards stay inside the flow width (no clipping)"
        Assert-Check ($scrollHost.DisplayRectangle.Width -le $scrollHost.ClientSize.Width + 1) `
            "render: ${width}px needs no horizontal scrollbar" `
            "display=$($scrollHost.DisplayRectangle.Width) client=$($scrollHost.ClientSize.Width)"
    }
    finally { $d.Dispose() }
}

# ===================== 14. Scope fail-closed (R1 P1) =====================
Write-Output ''
Write-Output '[14] Scope fail-closed: fleet flag, room list, assignment destinations'

# Fleet=false: nothing displayed, counted or actionable.
$d = New-Dashboard
try {
    Invoke-Bind $d (New-Access -Fleet $false) $fleet1 $transport
    Assert-Check ((Get-CardsFlow $d).Controls.Count -eq 0 -and (Get-Views $d).Count -eq 0) `
        'scope: Fleet=false displays zero cards (fail-closed fleet validation)'
    $totalValue = Get-InstanceField (Get-InstanceField $d 'totalCard') 'value'
    Assert-Check ($totalValue.Text -eq '0') 'scope: Fleet=false counts zero devices' "value='$($totalValue.Text)'"
    $st = Get-StatePanel $d
    Assert-Check ($st.Visible -and -not (Get-ScrollHost $d).Visible -and
        $st.AccessibleDescription -eq 'Không có thiết bị trong phạm vi được cấp.') `
        'scope: Fleet=false shows the empty-scope status view'
}
finally { $d.Dispose() }

# WardA-101-only: cross-scope roomed nodes are neither displayed nor counted, and no
# event can be raised for them; in-scope technician actions still work.
$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
try {
    Invoke-Bind $d (New-Access -Rooms @('WardA-101')) $fleet1 $transport
    $views = Get-Views $d
    Assert-Check (-not $views.ContainsKey('esp32-04') -and $views.ContainsKey('esp32s3-01') -and $views.ContainsKey('esp32-03')) `
        'scope: WardA-101-only hides the WardA-102 node, keeps in-scope + room-less nodes' `
        "keys=$($views.Keys -join ',')"
    Assert-Check ((Get-CardsFlow $d).Controls.Count -eq 3) `
        'scope: WardA-101-only displays exactly the 3 in-scope cards'
    $totalValue = Get-InstanceField (Get-InstanceField $d 'totalCard') 'value'
    Assert-Check ($totalValue.Text -eq '3') 'scope: summary counts only in-scope nodes' "value='$($totalValue.Text)'"
    $errValue = Get-InstanceField (Get-InstanceField $d 'errorCard') 'value'
    Assert-Check ($errValue.Text -eq '2') `
        'scope: error total excludes cross-scope nodes (2, not 3)' "value='$($errValue.Text)'"

    # A cross-scope node that would be action-eligible on paper (roomed, not retired,
    # not pending) still gets no view, no button and no event.
    $inScopeNode = New-NodeEx 'esp32s3-01' 'ESP32-S3' 'WardA-101' $false 120 0 ($server.AddSeconds(-2)) 1.0 $false
    $crossNode = New-NodeEx 'esp32-05' 'ESP32' 'WardA-102' $false 5 0 ($server.AddSeconds(-2)) 1.0 $false
    $crossFleet = New-FleetEx $server @($inScopeNode, $crossNode)
    Invoke-Bind $d (New-Access -Rooms @('WardA-101')) $crossFleet $transport
    Assert-Check (-not (Get-Views $d).ContainsKey('esp32-05') -and (Get-CardsFlow $d).Controls.Count -eq 1) `
        'scope: action-eligible cross-scope node gets no view and no button'
    Assert-Check ($sink.Raised.Count -eq 0) 'scope: no event raised for cross-scope nodes'
    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate')
    Assert-Check ($sink.Raised.Count -eq 1 -and $sink.Raised[0] -like 'esp32s3-01|rotate|*') `
        'scope: in-scope technician action still raises after room filtering' `
        "raised=$($sink.Raised -join ';')"
}
finally { $d.Dispose() }

# Zero authorized rooms: fail-closed everywhere; assign requires a valid destination.
$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
try {
    Invoke-Bind $d (New-Access -Rooms @()) $fleet1 $transport
    Assert-Check ((Get-CardsFlow $d).Controls.Count -eq 0 -and (Get-Views $d).Count -eq 0) `
        'scope: zero authorized rooms displays zero cards (fail-closed)'
    Assert-Check ($sink.Raised.Count -eq 0) 'scope: zero rooms raises no action'
    # Room-less node WITH a valid destination room still gets assign.
    Invoke-Bind $d (New-Access -Rooms @('WardA-101')) $fleet1 $transport
    $v3 = Get-View $d 'esp32-03'
    Assert-Check ($null -ne $v3 -and (Get-ViewField $v3 'Assign').Visible) `
        'scope: room-less node gets assign only when an authorized destination exists'
    Invoke-ButtonClick (Get-ViewField $v3 'Assign')
    Assert-Check ($sink.Raised.Count -eq 1 -and $sink.Raised[0] -like 'esp32-03|assign|*') `
        'scope: assign raises for room-less node with a valid destination' `
        "raised=$($sink.Raised -join ';')"
}
finally { $d.Dispose() }

# ===================== 15. Expiry clearing at the 30 s cap (R1 P2) =====================
Write-Output ''
Write-Output '[15] Expiry: cap clears cards + totals + actions on Bind and UpdateFreshness'

$d = New-Dashboard
try {
    # Boundary: 29.9 s still displays; 30.0 s clears immediately.
    Invoke-Bind $d $techAccess $fleet1 ([TimeSpan]::FromMilliseconds(29900))
    Assert-Check ((Get-Views $d).Count -eq 4) 'expiry: 29.9 s age still displays the fleet'
    $capCard = Get-ViewField (Get-View $d 'esp32s3-01') 'Card'
    Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(30.0))
    Assert-Check ((Get-Views $d).Count -eq 0 -and (Get-CardsFlow $d).Controls.Count -eq 0 -and $capCard.IsDisposed) `
        'expiry: UpdateFreshness at 30.0 s clears and disposes all cards'
    $totalValue = Get-InstanceField (Get-InstanceField $d 'totalCard') 'value'
    $liveValue = Get-InstanceField (Get-InstanceField $d 'liveCard') 'value'
    Assert-Check ($totalValue.Text -eq '' -and $liveValue.Text -eq '') `
        'expiry: cap clears the summary totals' "total='$($totalValue.Text)' live='$($liveValue.Text)'"
    $st = Get-StatePanel $d
    Assert-Check (-not (Get-ScrollHost $d).Visible -and $st.Visible -and
        $st.AccessibleDescription -eq 'Đã hết thời hạn hiển thị') `
        'expiry: cap hides inventory and shows the expired status view'
    $ff = Get-DashFreshness $d
    Assert-Check ($ff.Tone -eq 'Warning' -and $ff.Text -eq 'Đã hết thời hạn hiển thị') `
        'expiry: cap sets the expired fleet indicator' "tone=$($ff.Tone) text=$($ff.Text)"

    # Bind already at/past the cap never displays the snapshot.
    Invoke-Bind $d $techAccess $fleet1 ([TimeSpan]::FromSeconds(30.0))
    Assert-Check ((Get-Views $d).Count -eq 0 -and (Get-CardsFlow $d).Controls.Count -eq 0) `
        'expiry: Bind at exactly 30 s never displays the snapshot'
    Assert-Check ((Get-StatePanel $d).AccessibleDescription -eq 'Đã hết thời hạn hiển thị') `
        'expiry: Bind at cap shows the expired status view'
    Invoke-Bind $d $techAccess $fleet1 ([TimeSpan]::FromSeconds(45))
    Assert-Check ((Get-Views $d).Count -eq 0) 'expiry: Bind at 45 s also stays cleared'

    # After expiry UpdateFreshness is a safe no-op; a fresh Bind recovers.
    $threw = $false
    try { Invoke-UpdateFreshness $d ([TimeSpan]::FromSeconds(60)) } catch { $threw = $true }
    Assert-Check (-not $threw -and (Get-Views $d).Count -eq 0) `
        'expiry: UpdateFreshness after expiry is a safe no-op'
    Invoke-Bind $d $techAccess $fleet1 $transport
    Assert-Check ((Get-Views $d).Count -eq 4 -and (Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate').Visible) `
        'expiry: fresh Bind after expiry restores display and eligible actions'
}
finally { $d.Dispose() }

# ===================== 16. Hidden actions and stale rebind (R1 P2) =====================
Write-Output ''
Write-Output '[16] Hidden actions: ShowStatus click refusal, explicit own state, rebind'

$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $rotate = Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate'
    Assert-Check ($rotate.Visible) 'hidden: rotate visible before ShowStatus'
    Invoke-ShowStatus $d 'Đang tải…' $toneNeutral
    Assert-Check (-not $rotate.Visible) 'hidden: rotate not effectively visible while status view shows'
    Invoke-ButtonClick $rotate
    Assert-Check ($sink.Raised.Count -eq 0) `
        'hidden: programmatic click on a hidden action raises nothing' `
        "raised=$($sink.Raised -join ';')"

    # Explicit own-state probe: reveal the chain manually (no recompute) and re-read.
    $probeView = Get-View $d 'esp32s3-01'
    $probeCard = Get-ViewField $probeView 'Card'
    $scrollHost = Get-ScrollHost $d
    $scrollHost.Visible = $true
    $probeCard.Actions.Visible = $true
    $ownState = $rotate.Visible
    $probeCard.Actions.Visible = $false
    $scrollHost.Visible = $false
    Assert-Check (-not $ownState) `
        'hidden: button own state is explicitly false under hidden parents' "ownVisible=$ownState"
    Assert-Check ((Get-Views $d).Count -eq 4) 'hidden: ShowStatus retains bound data'

    # Rebind fixture 1 -> fixture 2 across the hidden parent: esp32-03 becomes roomed in
    # WardA-102, so Rotate+Remap must show and NO stale Assign may survive.
    Invoke-Bind $d $techAccess $fleet2 $transport
    $v3 = Get-View $d 'esp32-03'
    Assert-Check ($null -ne $v3) 'hidden: rebind fixture 2 shows esp32-03'
    $a = (Get-ViewField $v3 'Assign').Visible
    $r = (Get-ViewField $v3 'Rotate').Visible
    $m = (Get-ViewField $v3 'Remap').Visible
    Assert-Check (-not $a -and $r -and $m) `
        'hidden: rebind after hidden parent shows Rotate+Remap only, no stale Assign' `
        "assign=$a rotate=$r remap=$m"

    # Inverse direction: fixture 2 -> fixture 1 (roomed -> room-less) via ShowStatus.
    Invoke-ShowStatus $d 'Đang tải…' $toneNeutral
    Invoke-Bind $d $techAccess $fleet1 $transport
    $v3 = Get-View $d 'esp32-03'
    $a = (Get-ViewField $v3 'Assign').Visible
    $r = (Get-ViewField $v3 'Rotate').Visible
    $m = (Get-ViewField $v3 'Remap').Visible
    Assert-Check ($a -and -not $r -and -not $m) `
        'hidden: rebind back to room-less node shows Assign only, no stale Rotate/Remap' `
        "assign=$a rotate=$r remap=$m"

    # Hidden click is still refused after the rebind cycle.
    Invoke-ShowStatus $d 'Đang tải…' $toneNeutral
    Invoke-ButtonClick (Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate')
    Assert-Check ($sink.Raised.Count -eq 0) 'hidden: click refused again after rebind cycle'
}
finally { $d.Dispose() }

# ===================== 17. Keyboard reachability and read-only scrolling (R1 P2) =====================
Write-Output ''
Write-Output '[17] Keyboard: parent Tab stop, action reachability, read-only scroll target'

# Structural tab-order walk (GetNextControl): descends into plain panels but treats a
# child UserControl as ONE stop (01 R3). It applies no TabStop/Visible filtering, so
# callers assert those flags separately - together this models what real Tab checks.
function Walk-TabChain($Root, [int]$Guard = 80) {
    $chain = @()
    $ctl = $Root.GetNextControl($null, $true)
    $g = 0
    while ($null -ne $ctl -and $g -lt $Guard) {
        $chain += $ctl
        $ctl = $Root.GetNextControl($ctl, $true)
        $g++
    }
    return ,$chain
}
function Test-ContainRef($Chain, $Control) {
    foreach ($c in $Chain) { if ([object]::ReferenceEquals($c, $Control)) { return $true } }
    return $false
}
# Deterministic key simulation through the protected ProcessCmdKey (no real keys).
function Send-ScrollKey($Panel, $ProcessCmdKey, [int]$Vk, $Key) {
    $msg = [System.Windows.Forms.Message]::Create($Panel.Handle, 0x0100, [IntPtr]::new($Vk), [IntPtr]::Zero)
    $args = @($msg, $Key)
    return $ProcessCmdKey.Invoke($Panel, $args)
}

# Parent walk + internal walk in manage mode. The root is a parentless (therefore
# visible) panel so folded Visible getters reflect own states offscreen.
$root = [System.Windows.Forms.Panel]::new()
$root.ClientSize = [System.Drawing.Size]::new(1024, 700)
$d = New-Dashboard -Width 1024 -Height 700
$root.Controls.Add($d)
$root.CreateControl()
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    Assert-Check ($d.TabStop -and $d.CanSelect) `
        'keyboard: dashboard is a Tab stop reachable from the parent (TabStop+CanSelect)'
    $chain = Walk-TabChain $root
    Assert-Check ($chain.Count -ge 1 -and [object]::ReferenceEquals($chain[0], $d)) `
        'keyboard: parent tab walk stops at the dashboard (UserControl = one stop, 01 R3)'
    $inner = Walk-TabChain $d
    $rotate = Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate'
    Assert-Check (Test-ContainRef $inner $rotate) `
        'keyboard: dashboard-internal tab walk reaches the technician rotate action'
    Assert-Check ($rotate.TabStop -and $rotate.Visible -and $rotate.CanSelect) `
        'keyboard: rotate action is an effective tab stop (TabStop+Visible+CanSelect)'
    $assignHidden = Get-ViewField (Get-View $d 'esp32s3-01') 'Assign'
    Assert-Check (-not $assignHidden.Visible) `
        'keyboard: ineligible action stays hidden (not an effective tab stop)'
}
finally { $d.Dispose(); $root.Dispose() }

# Read-only overflowing fleet: the scroll region must be the keyboard target and scroll.
$root = [System.Windows.Forms.Panel]::new()
$root.ClientSize = [System.Drawing.Size]::new(1024, 360)
$d = New-Dashboard -Width 1024 -Height 360
$root.Controls.Add($d)
$root.CreateControl()
try {
    $manyFleet = New-ManyNodeFleet $server 12
    Invoke-Bind $d (New-Access -Role 'ItManager') $manyFleet $transport # read-only, Fleet=true
    $scrollHost = Get-ScrollHost $d
    Assert-Check ($scrollHost.DisplayRectangle.Height -gt $scrollHost.ClientSize.Height) `
        'keyboard: read-only fleet overflows the viewport' `
        "display=$($scrollHost.DisplayRectangle.Height) client=$($scrollHost.ClientSize.Height)"
    $anyVisible = $false
    foreach ($v in (Get-Views $d).Values) {
        foreach ($b in @((Get-ViewField $v 'Assign'), (Get-ViewField $v 'Rotate'), (Get-ViewField $v 'Remap'))) {
            if ($b.Visible) { $anyVisible = $true }
        }
    }
    Assert-Check (-not $anyVisible) 'keyboard: read-only mode shows no action buttons'
    Assert-Check ($scrollHost.TabStop -and $scrollHost.CanSelect) `
        'keyboard: overflowing read-only scroll region is a keyboard target (TabStop+CanSelect)'
    $inner = Walk-TabChain $d
    Assert-Check (Test-ContainRef $inner $scrollHost) `
        'keyboard: dashboard-internal tab walk reaches the scroll region'
    $pcp = $scrollHost.GetType().GetMethod('ProcessCmdKey', $instanceFlags)
    $y0 = -$scrollHost.AutoScrollPosition.Y
    $rDown = Send-ScrollKey $scrollHost $pcp 0x28 ([System.Windows.Forms.Keys]::Down)
    $y1 = -$scrollHost.AutoScrollPosition.Y
    Assert-Check ($rDown -and $y1 -gt $y0) 'keyboard: Down arrow scrolls the read-only fleet list' "y=$y0->$y1"
    $rPage = Send-ScrollKey $scrollHost $pcp 0x22 ([System.Windows.Forms.Keys]::PageDown)
    $y2 = -$scrollHost.AutoScrollPosition.Y
    Assert-Check ($rPage -and $y2 -gt $y1) 'keyboard: PageDown scrolls a full page' "y=$y1->$y2"
    $rHome = Send-ScrollKey $scrollHost $pcp 0x24 ([System.Windows.Forms.Keys]::Home)
    $y3 = -$scrollHost.AutoScrollPosition.Y
    Assert-Check ($rHome -and $y3 -eq 0) 'keyboard: Home returns to the top' "y=$y2->$y3"
    $rEnd = Send-ScrollKey $scrollHost $pcp 0x23 ([System.Windows.Forms.Keys]::End)
    $y4 = -$scrollHost.AutoScrollPosition.Y
    Assert-Check ($rEnd -and $y4 -gt 0) 'keyboard: End jumps to the bottom' "y=$y4"
}
finally { $d.Dispose(); $root.Dispose() }

# Content that fits adds no extra tab stop.
$root = [System.Windows.Forms.Panel]::new()
$root.ClientSize = [System.Drawing.Size]::new(1024, 700)
$d = New-Dashboard -Width 1024 -Height 700
$root.Controls.Add($d)
$root.CreateControl()
try {
    Invoke-Bind $d (New-Access -Role 'ItManager') $fleet1 $transport
    $scrollHost = Get-ScrollHost $d
    Assert-Check ($scrollHost.DisplayRectangle.Height -le $scrollHost.ClientSize.Height) `
        'keyboard: small fleet fits the viewport (no overflow)'
    Assert-Check (-not $scrollHost.TabStop -and -not $scrollHost.CanSelect) `
        'keyboard: non-overflowing scroll region adds no extra tab stop'
}
finally { $d.Dispose(); $root.Dispose() }

# ===================== 18. Responsive header: scroll viewport + actual bounds (R1 P2 + R2 P2) =====================
Write-Output ''
Write-Output '[18] Responsive header: capped header scrolls; every metric + freshness has real bounds'

foreach ($size in @(@(640, 360), @(800, 480), @(1024, 700))) {
    $w = $size[0]; $h = $size[1]
    $d = New-Dashboard -Width $w -Height $h
    try {
        Invoke-Bind $d $techAccess $fleet1 $transport
        $headerScroll = Get-HeaderScroll $d
        $body = Get-InstanceField $d 'body'
        $scrollHost = Get-ScrollHost $d
        $cap = [Math]::Max(64, $h - 120) # 96 DPI: minBody 120 logical, sàn header 64 logical
        Assert-Check ($headerScroll.Height -gt 0 -and $headerScroll.Height -le $cap) `
            "header: ${w}x${h} header viewport stays within the cap (body keeps height)" `
            "headerScroll=$($headerScroll.Height) cap=$cap"
        Assert-Check ($body.Height -gt 0 -and $scrollHost.Height -gt 0) `
            "header: ${w}x${h} inventory keeps nonzero height" `
            "body=$($body.Height) scroll=$($scrollHost.Height)"

        $heading = Get-InstanceField $d 'heading'
        $metrics = [ordered]@{
            total     = Get-InstanceField $d 'totalCard'
            live      = Get-InstanceField $d 'liveCard'
            error     = Get-InstanceField $d 'errorCard'
            freshness = Get-InstanceField $d 'fleetFreshness'
        }
        foreach ($k in $metrics.Keys) {
            $b = Get-ViewBounds $metrics[$k] $headerScroll
            Assert-Check ($b.Width -gt 0 -and $b.Height -gt 0) `
                "header: ${w}x${h} metric '$k' has real bounds (not collapsed)" `
                "bounds=$($b.Width)x$($b.Height)"
        }

        if ($headerScroll.DisplayRectangle.Height -gt $headerScroll.ClientSize.Height) {
            # Nội dung header tràn khung: mọi chỉ số phải TỚI ĐƯỢC bằng cuộn (R2: trần
            # MaximumSize trước đây cắt mất thẻ "Lỗi gửi" ở y244-286 và freshness ở y345-368).
            Assert-Check ($headerScroll.TabStop -and $headerScroll.CanSelect) `
                "header: ${w}x${h} overflowing header viewport is a keyboard target (TabStop+CanSelect)"
            $inner = Walk-TabChain $d
            Assert-Check (Test-ContainRef $inner $headerScroll) `
                "header: ${w}x${h} dashboard-internal tab walk reaches the header scroll viewport"

            $pcp = $headerScroll.GetType().GetMethod('ProcessCmdKey', $instanceFlags)
            $rEnd = Send-ScrollKey $headerScroll $pcp 0x23 ([System.Windows.Forms.Keys]::End)
            $yEnd = -$headerScroll.AutoScrollPosition.Y
            Assert-Check ($rEnd -and $yEnd -gt 0) `
                "header: ${w}x${h} End key scrolls the overflowing header" "y=$yEnd"
            $rHome = Send-ScrollKey $headerScroll $pcp 0x24 ([System.Windows.Forms.Keys]::Home)
            Assert-Check ($rHome -and (-$headerScroll.AutoScrollPosition.Y) -eq 0) `
                "header: ${w}x${h} Home key returns the header to the top"

            # Bounds THẬT: cuộn từng chỉ số vào khung nhìn rồi assert nó hiện TRỌN trong viewport.
            foreach ($k in $metrics.Keys) {
                $headerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 0)
                $b0 = Get-ViewBounds $metrics[$k] $headerScroll # offset 0 -> toạ độ nội dung
                $need = [Math]::Max(0, $b0.Bottom - $headerScroll.ClientSize.Height)
                $headerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, $need)
                $b = Get-ViewBounds $metrics[$k] $headerScroll
                Assert-Check (Test-FullyInside $b $headerScroll.ClientSize) `
                    "header: ${w}x${h} metric '$k' fully visible when scrolled into view (R2 actual bounds)" `
                    "y=$($b.Y)..$($b.Bottom) client=$($headerScroll.ClientSize.Height) scroll=$need"
            }
            $headerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 0)
            $hb = Get-ViewBounds $heading $headerScroll
            Assert-Check (Test-FullyInside $hb $headerScroll.ClientSize) `
                "header: ${w}x${h} heading fully visible at scroll top" `
                "y=$($hb.Y)..$($hb.Bottom) client=$($headerScroll.ClientSize.Height)"
        }
        else {
            # Nội dung vừa khung: mọi chỉ số + freshness hiện trọn KHÔNG cần cuộn, không thêm tab stop.
            Assert-Check (-not $headerScroll.TabStop -and -not $headerScroll.CanSelect) `
                "header: ${w}x${h} fitting header viewport adds no extra tab stop"
            $headerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 0)
            foreach ($k in $metrics.Keys) {
                $b = Get-ViewBounds $metrics[$k] $headerScroll
                Assert-Check (Test-FullyInside $b $headerScroll.ClientSize) `
                    "header: ${w}x${h} metric '$k' fully visible without scrolling" `
                    "y=$($b.Y)..$($b.Bottom) client=$($headerScroll.ClientSize.Height)"
            }
        }

        Invoke-ShowStatus $d ('Thông báo trạng thái dài cần cuộn. ' * 20).Trim() $toneWarning
        $statePanel = Get-StatePanel $d
        Assert-Check ($statePanel.Height -gt 0) `
            "header: ${w}x${h} status view keeps nonzero height" `
            "state=$($statePanel.Height)"
        if ($w -eq 640) {
            # Trạng thái ở layout compact: thông báo dài phải cuộn được bằng bàn phím (01 R3).
            $innerScroll = Get-InstanceField $statePanel 'scrollHost'
            Assert-Check ($innerScroll.DisplayRectangle.Height -gt $innerScroll.ClientSize.Height) `
                "header: ${w}x${h} long status text overflows the compact status viewport" `
                "display=$($innerScroll.DisplayRectangle.Height) client=$($innerScroll.ClientSize.Height)"
            Assert-Check ($statePanel.TabStop -and $statePanel.CanSelect) `
                "header: ${w}x${h} overflowing status view is a keyboard target (01 R3)"
            $pcp2 = $innerScroll.GetType().GetMethod('ProcessCmdKey', $instanceFlags)
            $rEnd2 = Send-ScrollKey $innerScroll $pcp2 0x23 ([System.Windows.Forms.Keys]::End)
            Assert-Check ($rEnd2 -and (-$innerScroll.AutoScrollPosition.Y) -gt 0) `
                "header: ${w}x${h} End key scrolls the compact status message to its end"
            $bmp = [System.Drawing.Bitmap]::new($w, $h)
            try {
                $d.DrawToBitmap($bmp, [System.Drawing.Rectangle]::new(0, 0, $w, $h))
                $white = 0
                for ($x = 0; $x -lt $w; $x += 8) {
                    for ($y = 0; $y -lt $h; $y += 8) {
                        $c = $bmp.GetPixel($x, $y)
                        if ($c.R -gt 250 -and $c.G -gt 250 -and $c.B -gt 250) { $white++ }
                    }
                }
                Assert-Check ($white -gt 0) "header: ${w}x${h} offscreen render paints surfaces (white samples=$white)"
                $bmp.Save((Join-Path $outDir "fleet-${w}x${h}.png"), [System.Drawing.Imaging.ImageFormat]::Png)
            }
            finally { $bmp.Dispose() }
        }
    }
    finally { $d.Dispose() }
}

# Regrowth: 640x360 -> 1024x700 bỏ tràn và hiện trọn mọi chỉ số; thu nhỏ lại -> cuộn lại tới được.
$d = New-Dashboard -Width 640 -Height 360
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $headerScroll = Get-HeaderScroll $d
    $metrics = [ordered]@{
        total     = Get-InstanceField $d 'totalCard'
        live      = Get-InstanceField $d 'liveCard'
        error     = Get-InstanceField $d 'errorCard'
        freshness = Get-InstanceField $d 'fleetFreshness'
    }
    Assert-Check ($headerScroll.DisplayRectangle.Height -gt $headerScroll.ClientSize.Height) `
        'header: 640x360 header content overflows (scrollable)' `
        "display=$($headerScroll.DisplayRectangle.Height) client=$($headerScroll.ClientSize.Height)"
    $d.ClientSize = [System.Drawing.Size]::new(1024, 700)
    Assert-Check ($headerScroll.DisplayRectangle.Height -le $headerScroll.ClientSize.Height + 1) `
        'header: regrowth to 1024x700 removes the header overflow' `
        "display=$($headerScroll.DisplayRectangle.Height) client=$($headerScroll.ClientSize.Height)"
    Assert-Check (-not $headerScroll.TabStop) 'header: regrown header adds no tab stop'
    $headerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 0)
    foreach ($k in $metrics.Keys) {
        $b = Get-ViewBounds $metrics[$k] $headerScroll
        Assert-Check (Test-FullyInside $b $headerScroll.ClientSize) `
            "header: after regrowth metric '$k' fully visible without scrolling (R2)" `
            "y=$($b.Y)..$($b.Bottom) client=$($headerScroll.ClientSize.Height)"
    }
    $d.ClientSize = [System.Drawing.Size]::new(640, 360)
    Assert-Check ($headerScroll.DisplayRectangle.Height -gt $headerScroll.ClientSize.Height) `
        'header: shrinking back to 640x360 restores the scrollable header' `
        "display=$($headerScroll.DisplayRectangle.Height) client=$($headerScroll.ClientSize.Height)"
    foreach ($k in $metrics.Keys) {
        $headerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, 0)
        $b0 = Get-ViewBounds $metrics[$k] $headerScroll
        $need = [Math]::Max(0, $b0.Bottom - $headerScroll.ClientSize.Height)
        $headerScroll.AutoScrollPosition = [System.Drawing.Point]::new(0, $need)
        $b = Get-ViewBounds $metrics[$k] $headerScroll
        Assert-Check (Test-FullyInside $b $headerScroll.ClientSize) `
            "header: after re-shrink metric '$k' still reachable by scrolling (R2)" `
            "y=$($b.Y)..$($b.Bottom) client=$($headerScroll.ClientSize.Height)"
    }
}
finally { $d.Dispose() }

# ===================== 19. Malformed rooms fail closed (R2 P2) =====================
Write-Output ''
Write-Output '[19] Malformed rooms: null/blank entries rejected for scope and action eligibility'

# 19a. Rooms chỉ chứa khoảng trắng: không còn phạm vi fleet -> không hiển thị, đếm hay assign
# (trước R2: Rooms=[" "] vẫn bật assign cho node chưa gán phòng và click nâng sự kiện).
$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
try {
    Invoke-Bind $d (New-AccessRawRooms (New-RoomArray @(' '))) $fleet1 $transport
    Assert-Check ((Get-CardsFlow $d).Controls.Count -eq 0 -and (Get-Views $d).Count -eq 0) `
        'rooms: whitespace-only room list displays zero cards (fail-closed scope)'
    $totalValue = Get-InstanceField (Get-InstanceField $d 'totalCard') 'value'
    Assert-Check ($totalValue.Text -eq '0') 'rooms: whitespace-only room list counts zero devices'
    Assert-Check ($sink.Raised.Count -eq 0) 'rooms: whitespace-only room list raises no action'
    $st = Get-StatePanel $d
    Assert-Check ($st.Visible -and $st.AccessibleDescription -eq 'Không có thiết bị trong phạm vi được cấp.') `
        'rooms: whitespace-only room list shows the empty-scope status view'
}
finally { $d.Dispose() }

# 19b. Đích đến rỗng/khoảng trắng/null KHÔNG được tính cho remap; assign vẫn có đích hợp lệ
# (trước R2: Rooms=["WardA-101",""] vẫn bật remap với đích rỗng và click nâng sự kiện).
foreach ($case in @(
    @{ Name = 'empty string'; Rooms = (New-RoomArray @('WardA-101', '')) },
    @{ Name = 'whitespace';   Rooms = (New-RoomArray @('WardA-101', '   ')) },
    @{ Name = 'null entry';   Rooms = (New-RoomArray @('WardA-101', $null)) },
    @{ Name = 'blank extra';  Rooms = (New-RoomArray @('WardA-101', ' ')) })) {
    $d = New-Dashboard
    $sink = [FleetActionSink]::new()
    $eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
    try {
        Invoke-Bind $d (New-AccessRawRooms $case.Rooms) $fleet1 $transport
        $v1 = Get-View $d 'esp32s3-01'
        Assert-Check ($null -ne $v1) "rooms: $($case.Name) - WardA-101 node still displayed"
        $rotate = Get-ViewField $v1 'Rotate'
        $remap = Get-ViewField $v1 'Remap'
        Assert-Check ($rotate.Visible -and -not $remap.Visible) `
            "rooms: $($case.Name) - rotate allowed but remap has no usable destination (fail-closed)" `
            "rotate=$($rotate.Visible) remap=$($remap.Visible)"
        Invoke-ButtonClick $remap
        Assert-Check ($sink.Raised.Count -eq 0) `
            "rooms: $($case.Name) - programmatic remap click refused (no blank destination)"
        Invoke-ButtonClick $rotate
        Assert-Check ($sink.Raised.Count -eq 1 -and $sink.Raised[0] -like 'esp32s3-01|rotate|*') `
            "rooms: $($case.Name) - rotate still raises for the in-scope node" `
            "raised=$($sink.Raised -join ';')"
        $v3 = Get-View $d 'esp32-03'
        Assert-Check ($null -ne $v3 -and (Get-ViewField $v3 'Assign').Visible) `
            "rooms: $($case.Name) - room-less node keeps assign with a valid destination"
        Assert-Check (-not (Get-Views $d).ContainsKey('esp32-04')) `
            "rooms: $($case.Name) - cross-scope WardA-102 node stays hidden"
        $totalValue = Get-InstanceField (Get-InstanceField $d 'totalCard') 'value'
        Assert-Check ($totalValue.Text -eq '3') `
            "rooms: $($case.Name) - summary counts only the 3 well-formed in-scope nodes" `
            "value='$($totalValue.Text)'"
    }
    finally { $d.Dispose() }
}

# 19c. Node có phòng sai định dạng (rỗng/khoảng trắng) fail-closed: không hiển thị, không đếm,
# không thao tác (trước R2: node Room=" " khớp với mục " " trong Rooms nên vẫn được hiển thị).
$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
try {
    $blankRoomNode = New-NodeEx 'esp32-blank' 'ESP32' ' ' $false 5 1 ($server.AddSeconds(-2)) 1.0 $false
    $emptyRoomNode = New-NodeEx 'esp32-empty' 'ESP32' '' $false 5 1 ($server.AddSeconds(-2)) 1.0 $false
    $okNode = New-NodeEx 'esp32-ok' 'ESP32' 'WardA-101' $false 5 0 ($server.AddSeconds(-2)) 1.0 $false
    $mixedFleet = New-FleetEx $server @($blankRoomNode, $emptyRoomNode, $okNode)
    Invoke-Bind $d (New-AccessRawRooms (New-RoomArray @('WardA-101', ' '))) $mixedFleet $transport
    $views = Get-Views $d
    Assert-Check (-not $views.ContainsKey('esp32-blank') -and -not $views.ContainsKey('esp32-empty') -and $views.ContainsKey('esp32-ok')) `
        'rooms: nodes with blank/empty room are not displayed (fail-closed malformed room)' `
        "keys=$($views.Keys -join ',')"
    Assert-Check ((Get-CardsFlow $d).Controls.Count -eq 1) 'rooms: only the well-formed node is displayed'
    $totalValue = Get-InstanceField (Get-InstanceField $d 'totalCard') 'value'
    $errValue = Get-InstanceField (Get-InstanceField $d 'errorCard') 'value'
    Assert-Check ($totalValue.Text -eq '1' -and $errValue.Text -eq '0') `
        'rooms: malformed-room nodes are not counted in totals or errors' `
        "total='$($totalValue.Text)' errors='$($errValue.Text)'"
    Assert-Check ($sink.Raised.Count -eq 0) 'rooms: no action raised for malformed-room nodes'
}
finally { $d.Dispose() }

# ===================== 20. Ancestor reveal recomputes eligible actions (R2 P2) =====================
Write-Output ''
Write-Output '[20] Ancestor reveal: hidden bind then reveal shows eligible actions without a freshness tick'

# 20a. Bind fixture 2 khi dashboard đang ẩn -> reveal -> Rotate/Remap hiện NGAY (không tick).
# Trước R2: getter scrollHost.Visible gộp cả cha ẩn nên bind lúc ẩn ẩn tường minh mọi nút,
# và nút đủ điều kiện chỉ hiện lại sau tick freshness tiếp theo.
$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
try {
    $d.Visible = $false
    Invoke-Bind $d $techAccess $fleet2 $transport
    $v3 = Get-View $d 'esp32-03'
    Assert-Check ($null -ne $v3) 'reveal: fixture 2 bound while hidden still builds the view'
    $rotate = Get-ViewField $v3 'Rotate'
    Invoke-ButtonClick $rotate
    Assert-Check ($sink.Raised.Count -eq 0) `
        'reveal: programmatic click stays refused while the dashboard is hidden'
    # Reveal KHONG kem UpdateFreshness: nut du dieu kien phai hien ngay.
    $d.Visible = $true
    $a = (Get-ViewField $v3 'Assign').Visible
    $r = $rotate.Visible
    $m = (Get-ViewField $v3 'Remap').Visible
    Assert-Check (-not $a -and $r -and $m) `
        'reveal: eligible Rotate+Remap show immediately on reveal, no freshness tick (R2)' `
        "assign=$a rotate=$r remap=$m"
    Invoke-ButtonClick $rotate
    Assert-Check ($sink.Raised.Count -eq 1 -and $sink.Raised[0] -eq 'esp32-03|rotate|44') `
        'reveal: rotate raises after reveal with the current node snapshot' `
        "raised=$($sink.Raised -join ';')"
}
finally { $d.Dispose() }

# 20b. Bind fixture 1 luc an -> reveal: node chua gan phong hien Assign, node co phong hien Rotate+Remap.
$d = New-Dashboard
try {
    $d.Visible = $false
    Invoke-Bind $d $techAccess $fleet1 $transport
    $d.Visible = $true
    $v3 = Get-View $d 'esp32-03'
    $a = (Get-ViewField $v3 'Assign').Visible
    $r = (Get-ViewField $v3 'Rotate').Visible
    Assert-Check ($a -and -not $r) `
        'reveal: hidden bind of room-less node shows Assign only after reveal, no tick' `
        "assign=$a rotate=$r"
    $v1 = Get-View $d 'esp32s3-01'
    Assert-Check ((Get-ViewField $v1 'Rotate').Visible -and (Get-ViewField $v1 'Remap').Visible) `
        'reveal: hidden bind of roomed node shows Rotate+Remap after reveal'
}
finally { $d.Dispose() }

# 20c. ShowStatus lúc ẩn rồi reveal: nút vẫn ẩn (vùng nội dung không được chọn), click vẫn bị từ chối.
$d = New-Dashboard
$sink = [FleetActionSink]::new()
$eventInfo.AddEventHandler($d, $sink.MakeHandler($eventInfo.EventHandlerType, $nodeType))
try {
    Invoke-Bind $d $techAccess $fleet1 $transport
    $rotate = Get-ViewField (Get-View $d 'esp32s3-01') 'Rotate'
    $d.Visible = $false
    Invoke-ShowStatus $d 'Đang tải…' $toneNeutral
    $d.Visible = $true
    Assert-Check (-not $rotate.Visible) `
        'reveal: status view shown while hidden keeps actions hidden after reveal'
    Invoke-ButtonClick $rotate
    Assert-Check ($sink.Raised.Count -eq 0) `
        'reveal: click refused after reveal while the status view owns the body'
    Invoke-Bind $d $techAccess $fleet1 $transport
    Assert-Check ($rotate.Visible) 'reveal: rebind after status restores eligible actions'
}
finally { $d.Dispose() }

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
