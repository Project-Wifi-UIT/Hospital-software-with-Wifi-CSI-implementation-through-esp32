#Requires -Version 7.0
<#
.SYNOPSIS
    Offline, offscreen regression checks for the CSI ticket 01 controls
    (RoomStatusCard freshness binding, StatePanel wrap/shrink/height reachability,
    StatePanel keyboard access and scroll preservation (R3), RoomStatusCard rebind).

.DESCRIPTION
    Isolated synthetic harness. It loads the built Release DLLs by reflection only
    (no project references, no project file changes), creates the internal controls
    without showing any window, and asserts:

      1. Fresh vs neutral - RoomStatusCard.Bind must bind a NEUTRAL freshness state and
         must not claim "Đang đồng bộ"/"Dữ liệu cũ"; the elapsed-aware host decides via
         SyncStatus.Live(sample, server, elapsedTransport) and overwrites Freshness.
      2. Shrink           - StatePanel content must stay inside the actual client width
         minus adaptive margins when SetWrapWidth exceeds the panel and when the panel
         shrinks with a stale wrap width.
      3. Rebind           - 50 repeated Bind calls keep host actions alive, dispose old
         timeline rows, and re-bind heading/freshness to the new room.
      4. Height           - StatePanel wrapped text taller than the viewport must stay
         reachable (R2 clipping fix): the final line is either fully visible or
         scrollable into view, asserted after shrink and regrowth in the width matrix.
      5. R3 keyboard      - the scroll region must be genuinely keyboard reachable:
         Selectable + TabStop only while the message overflows (no unnecessary tab
         stops), container-level and panel-level SelectNextControl walks, ProcessCmdKey
         preprocessing for arrows/Home/End/PageUp/PageDown with the final line
         reachable by key, and a visible focus cue ring rendered while focused.
      6. R3 scroll keep   - repeating an identical SetStatus preserves the scroll
         offset; changed text or tone resets sensibly to the top.

    Synthetic fixtures only: no network, no services, no data access, no hardware.
    Offscreen checks are NOT interactive evidence: native focus, physical keyboard,
    screen reader, monitor transitions and GDI stress remain unverified. Key
    preprocessing is checked by invoking the real ProcessCmdKey override via
    reflection with a synthesized WM_KEYDOWN, and the focus cue by invoking the real
    OnGotFocus/OnLostFocus/OnPaint via reflection and rendering to an offscreen
    bitmap; no real key injection and no visible UI are used.

.EXAMPLE
    pwsh -NoProfile -File tests/CSI/Controls/Invoke-CsiControlRegression.ps1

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
        throw "Build output not found: $dll`nRun first: dotnet build src/UI/HospitalUsers.csproj -c Release -m:1 -nr:false"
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
    return $field.GetValue($Object)
}

# ---- reflected types and methods (controls are internal) ----
$assessmentType     = $shared.GetType('Hospital.Csi.Assessment', $true)
$roomSummaryType    = $shared.GetType('Hospital.Csi.RoomSummary', $true)
$syncStatusType     = $shared.GetType('Hospital.Csi.SyncStatus', $true)
$cardType           = $ui.GetType('HospitalUsers.Forms.CsiControls.RoomStatusCard', $true)
$panelType          = $ui.GetType('HospitalUsers.Forms.CsiControls.StatePanel', $true)
$indicatorType      = $ui.GetType('HospitalUsers.Forms.CsiControls.StatusIndicator', $true)
$toneType           = $ui.GetType('HospitalUsers.Forms.CsiControls.CsiTone', $true)
$liveMethod         = $syncStatusType.GetMethod('Live', $staticFlags)
$bindMethod         = $cardType.GetMethod('Bind')
$setWrapMethod      = $panelType.GetMethod('SetWrapWidth')
$panelSetStatus     = $panelType.GetMethod('SetStatus')
$indicatorSetStatus = $indicatorType.GetMethod('SetStatus')

function New-Assessment([DateTimeOffset]$At, [string]$State) {
    [System.Activator]::CreateInstance($assessmentType, [object[]]@($At, $State))
}

function New-Room([string]$Name, [DateTimeOffset]$Server, [array]$History) {
    $arr = [System.Array]::CreateInstance($assessmentType, $History.Count)
    for ($i = 0; $i -lt $History.Count; $i++) { $arr.SetValue($History[$i], $i) }
    [System.Activator]::CreateInstance($roomSummaryType, [object[]]@(
        $Name, $Server.AddHours(-1), $Server.AddHours(1), $Server, $arr))
}

function Test-Live($Sample, [DateTimeOffset]$Server, [TimeSpan]$Elapsed) {
    [bool]$liveMethod.Invoke($null, [object[]]@($Sample, $Server, $Elapsed))
}

function Get-Freshness($Card) {
    $freshness = $cardType.GetProperty('Freshness').GetValue($Card)
    $dot = Get-InstanceField $freshness 'dot'
    $toneProperty = $dot.GetType().GetProperty('Tone', $instanceFlags)
    return @{
        Indicator = $freshness
        Text      = $freshness.AccessibleDescription
        Tone      = $toneProperty.GetValue($dot).ToString()
    }
}

function Set-Freshness($Card, [string]$Text, [string]$ToneName) {
    $freshness = $cardType.GetProperty('Freshness').GetValue($Card)
    $tone = [System.Enum]::Parse($toneType, $ToneName)
    $indicatorSetStatus.Invoke($freshness, [object[]]@($Text, $tone))
}

$server    = [DateTimeOffset]::new(2026, 12, 17, 0, 1, 0, [TimeSpan]::Zero)
$transport = [TimeSpan]::FromMilliseconds(200)
$longError = 'Không thể đồng bộ dữ liệu phòng. Hãy kiểm tra kết nối mạng và quyền truy cập của bạn rồi thử lại sau ít phút.'
$shortError = 'Không thể đồng bộ dữ liệu phòng. Vui lòng thử lại.'
$errorTone = [System.Enum]::Parse($toneType, 'Error')

Write-Output 'CSI control regression harness (offline, offscreen, synthetic fixtures only)'
Write-Output "BinDir: $BinDir"
Write-Output ''

# ===================== 1. Fresh vs neutral (RoomStatusCard.Bind) =====================
Write-Output '[1] Fresh vs neutral: Bind must not claim live/stale; the elapsed-aware host decides'

$staleSample = $server.AddSeconds(-29.9)
Assert-Check (Test-Live $staleSample $server ([TimeSpan]::Zero)) `
    'helper: 29.9s sample IS live with zero elapsed (documents the old Bind assumption)'
Assert-Check (-not (Test-Live $staleSample $server $transport)) `
    'helper: 29.9s sample is NOT live once 200 ms transport is included'

$card = [System.Activator]::CreateInstance($cardType, $true)
try {
    # 1a. 29.9 s old sample must bind neutral, not "Đang đồng bộ".
    $room = New-Room 'WardA-101' $server @((New-Assessment $staleSample 'motion'))
    $bindMethod.Invoke($card, [object[]]@($room))
    $f = Get-Freshness $card
    Assert-Check ($f.Tone -eq 'Neutral') `
        'bind: 29.9s sample binds NEUTRAL tone (not Live/Warning)' "tone=$($f.Tone) text=$($f.Text)"
    Assert-Check ($f.Text -notmatch 'Đang đồng bộ|Dữ liệu cũ') `
        'bind: 29.9s sample binds no live/stale claim' "text=$($f.Text)"

    # 1b. Elapsed-aware host overwrites with the stale status (29.9 s + 200 ms > 30 s).
    $live = Test-Live $staleSample $server $transport
    $stamp = $staleSample.ToLocalTime().ToString('dd/MM HH:mm:ss')
    Set-Freshness $card "$(if ($live) { 'Đang đồng bộ' } else { 'Dữ liệu cũ' }) · $stamp" `
        $(if ($live) { 'Live' } else { 'Warning' })
    $f = Get-Freshness $card
    Assert-Check ((-not $live) -and $f.Tone -eq 'Warning' -and $f.Text -match 'Dữ liệu cũ') `
        'host: 29.9s + 200ms transport shows stale (Warning)' "tone=$($f.Tone) text=$($f.Text)"

    # 1c. Fresh sample: bind neutral first, host then shows live.
    $freshSample = $server.AddSeconds(-2)
    $room2 = New-Room 'WardA-101' $server @((New-Assessment $freshSample 'quiet'))
    $bindMethod.Invoke($card, [object[]]@($room2))
    $f = Get-Freshness $card
    Assert-Check ($f.Tone -eq 'Neutral') `
        'bind: fresh sample also binds neutral first' "tone=$($f.Tone) text=$($f.Text)"
    $live = Test-Live $freshSample $server $transport
    $stamp = $freshSample.ToLocalTime().ToString('dd/MM HH:mm:ss')
    Set-Freshness $card "$(if ($live) { 'Đang đồng bộ' } else { 'Dữ liệu cũ' }) · $stamp" `
        $(if ($live) { 'Live' } else { 'Warning' })
    $f = Get-Freshness $card
    Assert-Check ($live -and $f.Tone -eq 'Live' -and $f.Text -match 'Đang đồng bộ') `
        'host: 2s sample + 200ms transport shows live (Live)' "tone=$($f.Tone) text=$($f.Text)"

    # 1d. Empty history keeps the explicit no-data state.
    $emptyRoom = New-Room 'WardA-102' $server @()
    $bindMethod.Invoke($card, [object[]]@($emptyRoom))
    $f = Get-Freshness $card
    Assert-Check ($f.Tone -eq 'Neutral' -and $f.Text -eq 'Chưa có dữ liệu') `
        'bind: empty history shows "Chưa có dữ liệu" (Neutral)' "tone=$($f.Tone) text=$($f.Text)"

    # 1e. Future sample is never live.
    $future = $server.AddSeconds(5)
    Assert-Check (-not (Test-Live $future $server $transport)) 'helper: future sample is not live'
    $futureRoom = New-Room 'WardA-103' $server @((New-Assessment $future 'motion'))
    $bindMethod.Invoke($card, [object[]]@($futureRoom))
    $f = Get-Freshness $card
    Assert-Check ($f.Tone -eq 'Neutral' -and $f.Text -notmatch 'Đang đồng bộ') `
        'bind: future sample binds neutral, never live' "tone=$($f.Tone) text=$($f.Text)"
}
finally { $card.Dispose() }

# ===================== 2. Shrink (StatePanel wrap width) =====================
Write-Output ''
Write-Output '[2] Shrink: content stays inside client width minus adaptive margins; overflowing height stays reachable'

function New-Panel([int]$Width, [int]$Height = 200) {
    $panel = [System.Activator]::CreateInstance($panelType, $true)
    $panel.CreateControl() # offscreen handle so the real Resize -> LayoutContent path runs
    $panel.ClientSize = [System.Drawing.Size]::new($Width, $Height)
    return $panel
}

function Get-ContentRight($Panel) {
    $content = Get-InstanceField $Panel 'content'
    return $content.Bounds.Right
}

function Assert-PanelFits($Panel, [string]$Case) {
    $width = $Panel.ClientSize.Width
    $margin = [Math]::Min($Panel.LogicalToDeviceUnits(24), [int]($width / 2))
    $right = Get-ContentRight $Panel
    Assert-Check ($right -le $width) `
        "$Case : content right edge ($right) within client width ($width)"
    if ($width -ge 100) {
        Assert-Check ($right -le ($width - $margin)) `
            "$Case : content right edge ($right) within client width minus adaptive margin ($($width - $margin))"
    }
}

function Get-ScrollHost($Panel) {
    return Get-InstanceField $Panel 'scrollHost'
}

function Get-MessageBottom($Panel) {
    # Bottom of the final message line in panel coordinates at the current scroll offset.
    $scrollHost = Get-ScrollHost $Panel
    $content = Get-InstanceField $Panel 'content'
    $message = Get-InstanceField $Panel 'message'
    return $scrollHost.Bounds.Top + $content.Bounds.Top + $message.Bounds.Bottom
}

function Assert-MessageReachable($Panel, [string]$Case) {
    # R2: the final line must be visible or scrollable into view, never clipped away.
    $scrollHost = Get-ScrollHost $Panel
    $height = $Panel.ClientSize.Height
    $bottom = Get-MessageBottom $Panel
    if ($bottom -le $height) {
        Assert-Check ($bottom -gt 0) `
            "$Case : final line visible without scrolling (bottom=$bottom, client height=$height)"
        Assert-Check (-not $scrollHost.VerticalScroll.Visible) `
            "$Case : no vertical scrollbar when the message fits"
        Assert-Check (-not $scrollHost.TabStop) `
            "$Case : no tab stop when the message fits (R3: no unnecessary tab stops)"
        return
    }
    Assert-Check ($scrollHost.AutoScroll) `
        "$Case : scroll host AutoScroll enabled for overflowing message (bottom=$bottom, client height=$height)"
    Assert-Check ($scrollHost.TabStop) `
        "$Case : scroll region keyboard-focusable while overflowing"
    Assert-Check ($scrollHost.CanSelect) `
        "$Case : scroll region CanSelect while overflowing (R3: TabStop alone was not enough)"
    $content = Get-InstanceField $Panel 'content'
    Assert-Check ($content.Bounds.Right -le $scrollHost.ClientSize.Width) `
        "$Case : content right edge ($($content.Bounds.Right)) clear of the vertical scrollbar (viewport width=$($scrollHost.ClientSize.Width))"
    # Scroll to the bottom; the setter clamps to the valid scroll range.
    $scrollHost.AutoScrollPosition = [System.Drawing.Point]::new(0, $bottom + $height)
    $scrolledBottom = Get-MessageBottom $Panel
    $viewport = $scrollHost.ClientSize.Height
    Assert-Check ($scrollHost.VerticalScroll.Visible) `
        "$Case : vertical scrollbar visible for overflowing message"
    Assert-Check ($scrolledBottom -le $viewport -and $scrolledBottom -gt 0) `
        "$Case : final line visible after scrolling to bottom (bottom=$scrolledBottom, viewport=$viewport)"
    $scrollHost.AutoScrollPosition = [System.Drawing.Point]::new(0, 0)
}

# 2a. Reviewer scenario: SetWrapWidth(375) on a 375 px panel (device DPI reported below).
$panel = New-Panel 375
try {
    Write-Output "  (panel DeviceDpi=$($panel.DeviceDpi))"
    $setWrapMethod.Invoke($panel, [object[]]@(375))
    $panelSetStatus.Invoke($panel, [object[]]@($longError, $errorTone))
    Assert-PanelFits $panel 'SetWrapWidth(375) on 375px panel'
    Assert-MessageReachable $panel 'SetWrapWidth(375) on 375px panel'
    Assert-Check ($panel.AccessibleDescription -eq $longError) `
        'SetWrapWidth(375) on 375px panel: full message text exposed via AccessibleDescription'
}
finally { $panel.Dispose() }

# 2b. Shrink from 760 with a stale wrap width (host does not re-call SetWrapWidth).
$panel = New-Panel 760
try {
    $setWrapMethod.Invoke($panel, [object[]]@(760))
    $panelSetStatus.Invoke($panel, [object[]]@($longError, $errorTone))
    Assert-PanelFits $panel 'wide 760px panel before shrink'
    Assert-MessageReachable $panel 'wide 760px panel before shrink'
    $before = Get-ContentRight $panel
    $panel.ClientSize = [System.Drawing.Size]::new(400, 200) # Resize -> LayoutContent
    Assert-PanelFits $panel 'shrink 760 -> 400 with stale wrapWidth=760'
    Assert-MessageReachable $panel 'shrink 760 -> 400 with stale wrapWidth=760'
    Write-Output "  (content right edge before shrink=$before, after=$(Get-ContentRight $panel))"
    $panel.ClientSize = [System.Drawing.Size]::new(760, 200)
    Assert-PanelFits $panel 'grow back 400 -> 760'
    Assert-MessageReachable $panel 'grow back 400 -> 760'
}
finally { $panel.Dispose() }

# 2c. Width matrix with the host wrap width following the panel.
$panel = New-Panel 760
try {
    foreach ($w in @(760, 600, 375, 200, 120, 375, 760)) {
        $panel.ClientSize = [System.Drawing.Size]::new($w, 200)
        $setWrapMethod.Invoke($panel, [object[]]@($w))
        $panelSetStatus.Invoke($panel, [object[]]@($longError, $errorTone))
        Assert-PanelFits $panel "width matrix ${w}px (wrapWidth=$w)"
        Assert-MessageReachable $panel "width matrix ${w}px (wrapWidth=$w)"
    }
}
finally { $panel.Dispose() }

# 2d. Default path: no SetWrapWidth at all, shrink through narrow widths
#     (catches fixed minimum widths that overflow a narrow panel).
$panel = New-Panel 760
try {
    $panelSetStatus.Invoke($panel, [object[]]@($longError, $errorTone))
    foreach ($w in @(760, 375, 200, 120)) {
        $panel.ClientSize = [System.Drawing.Size]::new($w, 200)
        Assert-PanelFits $panel "no wrapWidth, panel ${w}px"
        Assert-MessageReachable $panel "no wrapWidth, panel ${w}px"
    }
}
finally { $panel.Dispose() }

# 2e. R2 reviewer cases: wrapped height exceeds the viewport (independent offscreen
#     measurement put the message bottom at 257 for 200x200, 1388 for 120x200 and
#     302 for the default 150x150 panel with a shorter message). The final line must
#     stay visible or scrollable into view in every case.
Write-Output ''
Write-Output '[2e] Height reachability: overflowing message stays visible or scrollable'

# 2e-i. 200x200 with wrap width 200.
$panel = New-Panel 200 200
try {
    $setWrapMethod.Invoke($panel, [object[]]@(200))
    $panelSetStatus.Invoke($panel, [object[]]@($longError, $errorTone))
    Assert-PanelFits $panel 'R2 200x200 wrap=200'
    Assert-MessageReachable $panel 'R2 200x200 wrap=200'
}
finally { $panel.Dispose() }

# 2e-ii. 120x200 with wrap width 120.
$panel = New-Panel 120 200
try {
    $setWrapMethod.Invoke($panel, [object[]]@(120))
    $panelSetStatus.Invoke($panel, [object[]]@($longError, $errorTone))
    Assert-PanelFits $panel 'R2 120x200 wrap=120'
    Assert-MessageReachable $panel 'R2 120x200 wrap=120'
}
finally { $panel.Dispose() }

# 2e-iii. Default-size panel (no ClientSize set) with a shorter message.
$panel = [System.Activator]::CreateInstance($panelType, $true)
try {
    $panel.CreateControl()
    $panelSetStatus.Invoke($panel, [object[]]@($shortError, $errorTone))
    Write-Output "  (default panel client=$($panel.ClientSize.Width)x$($panel.ClientSize.Height))"
    Assert-PanelFits $panel 'R2 default-size short message'
    Assert-MessageReachable $panel 'R2 default-size short message'
}
finally { $panel.Dispose() }

# ===================== 3. Rebind (RoomStatusCard) =====================
Write-Output ''
Write-Output '[3] Rebind: 50 repeated Bind calls keep host actions, dispose old rows, refresh state'

$card = [System.Activator]::CreateInstance($cardType, $true)
try {
    $actions = $cardType.GetProperty('Actions').GetValue($card)
    $button = [System.Windows.Forms.Button]::new()
    $button.Text = 'Gán phòng'
    $actions.Controls.Add($button)

    $timeline = Get-InstanceField $card 'timeline'
    $heading  = Get-InstanceField $card 'heading'

    $actionOk = $true; $rowsOk = $true; $freshOk = $true; $headingOk = $true
    $previousRows = @()
    $lastName = ''
    for ($i = 1; $i -le 50; $i++) {
        $name  = if ($i % 2 -eq 0) { 'WardA-102' } else { 'WardA-101' }
        $lastName = $name
        $count = if ($i % 2 -eq 0) { 1 } else { 2 }
        $history = @(for ($h = 0; $h -lt $count; $h++) {
            New-Assessment $server.AddSeconds(-(10 + $h * 5)) 'motion'
        })
        $room = New-Room $name $server $history
        $bindMethod.Invoke($card, [object[]]@($room))

        if (-not $actions.Controls.Contains($button) -or $button.IsDisposed) { $actionOk = $false }
        foreach ($row in $previousRows) { if (-not $row.IsDisposed) { $rowsOk = $false } }
        $previousRows = @($timeline.Controls)
        if ($timeline.Controls.Count -ne $count) { $rowsOk = $false }
        $f = Get-Freshness $card
        if ($f.Tone -ne 'Neutral' -or $f.Text -match 'Đang đồng bộ|Dữ liệu cũ') { $freshOk = $false }
        if ($heading.Text -ne "Phòng $name") { $headingOk = $false }
    }
    Assert-Check $actionOk  'rebind x50: host action button preserved and not disposed'
    Assert-Check $rowsOk    'rebind x50: old timeline rows disposed, row count matches new history'
    Assert-Check $freshOk   'rebind x50: freshness re-bound neutral each time (no live/stale claim)'
    Assert-Check $headingOk 'rebind x50: heading follows the bound room'
    Assert-Check ($card.AccessibleName -eq "Phòng $lastName") `
        'rebind x50: accessible name follows the bound room' "name=$($card.AccessibleName)"
}
finally { $card.Dispose() }

# ===================== 4. R3 keyboard accessibility & scroll preservation =====================
Write-Output ''
Write-Output '[4] R3: genuine keyboard traversal, focus cue, key preprocessing, scroll preservation'

# Reflected members of the nested ScrollHostPanel (internal control, offscreen checks only).
$hostNestedType  = $panelType.GetNestedType('ScrollHostPanel', [System.Reflection.BindingFlags]::NonPublic)
$controlGetStyle = [System.Windows.Forms.Control].GetMethod('GetStyle', $instanceFlags)
$selectableStyle = [System.Windows.Forms.ControlStyles]::Selectable
$processCmdKeyM  = $hostNestedType.GetMethod('ProcessCmdKey', $instanceFlags)
$onGotFocusM     = $hostNestedType.GetMethod('OnGotFocus', $instanceFlags)
$onLostFocusM    = $hostNestedType.GetMethod('OnLostFocus', $instanceFlags)
$onPaintM        = $hostNestedType.GetMethod('OnPaint', $instanceFlags)
$drawFocusCueM   = $hostNestedType.GetMethod('DrawFocusCue', $instanceFlags)
$focusCueField   = $hostNestedType.GetField('focusCueVisible', $instanceFlags)
$designType      = $ui.GetType('HospitalUsers.Forms.CsiControls.CsiDesign', $true)
$focusBlue       = $designType.GetField('Blue', $staticFlags).GetValue($null)
$warningTone     = [System.Enum]::Parse($toneType, 'Warning')
# At 96 DPI the original paragraph fits in 200 px. Keep it in the width
# matrix above. Use three paragraphs here to exercise real overflow and
# leave room for a full page step after the first line scroll.
$overflowText = (@($longError, $longError, $longError) -join [Environment]::NewLine)
$overflowText2      = $overflowText + ' Vui lòng liên hệ quản trị viên nếu sự cố tiếp diễn.'

function Get-ScrollOffsetY($ScrollHost) {
    # Positive pixels scrolled down from the content top (AutoScrollPosition.Y reads negative).
    return -$ScrollHost.AutoScrollPosition.Y
}

function Send-ScrollKey($ScrollHost, [System.Windows.Forms.Keys]$Key) {
    # Offscreen key preprocessing check: synthesize WM_KEYDOWN and invoke the real
    # ProcessCmdKey override via reflection. No real key injection, no visible UI.
    $msg = [System.Windows.Forms.Message]::new()
    $msg.Msg = 0x0100 # WM_KEYDOWN
    $msg.HWnd = $ScrollHost.Handle
    $msg.WParam = [IntPtr]::new([int]$Key)
    $args = [object[]]::new(2)
    $args[0] = $msg
    $args[1] = $Key
    return [bool]$processCmdKeyM.Invoke($ScrollHost, $args)
}

function New-HostedPanel([int]$Width, [string]$Text) {
    # Panel hosted in a parentless container built in final tree order: the container-level
    # SelectNextControl walk is the offscreen analog of form-level Tab traversal.
    # Note: standalone MethodInfo.Invoke of a void method emits $null to the pipeline,
    # so every invoke is captured with $null = to keep the function output clean.
    $container = [System.Windows.Forms.Panel]::new()
    $container.Size = [System.Drawing.Size]::new(500, 400)
    $panel = [System.Activator]::CreateInstance($panelType, $true)
    $container.Controls.Add($panel)
    $container.CreateControl()
    $panel.ClientSize = [System.Drawing.Size]::new($Width, 200)
    $null = $setWrapMethod.Invoke($panel, [object[]]@($Width))
    $null = $panelSetStatus.Invoke($panel, [object[]]@($Text, $errorTone))
    return @{ Container = $container; Panel = $panel }
}

function Render-ScrollHostPaint($ScrollHost) {
    # Invoke the real OnPaint override into an offscreen bitmap via reflection.
    $w = $ScrollHost.ClientSize.Width
    $h = $ScrollHost.ClientSize.Height
    $bmp = [System.Drawing.Bitmap]::new($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $pe = [System.Windows.Forms.PaintEventArgs]::new($g, [System.Drawing.Rectangle]::new(0, 0, $w, $h))
        $null = $onPaintM.Invoke($ScrollHost, @($pe))
    }
    finally { $g.Dispose() }
    return $bmp
}

function Test-CuePixel($Bmp, [int]$X, [int]$Y) {
    return $Bmp.GetPixel($X, $Y).ToArgb() -eq $focusBlue.ToArgb()
}

# 4a. Overflowing panel hosted in a container: selection enabled, genuine traversal.
Write-Output '  [4a] overflow: selection enabled and traversal reaches the scroll region'
$hosted = New-HostedPanel 200 $overflowText
try {
    $panel = $hosted.Panel
    $scrollHost = Get-ScrollHost $panel
    Assert-Check ([bool]$controlGetStyle.Invoke($scrollHost, @($selectableStyle))) `
        'R3 overflow: scroll host Selectable style enabled (the R3 blocker)'
    Assert-Check ($scrollHost.CanSelect) `
        'R3 overflow: scroll host CanSelect=true (focusable)'
    Assert-Check ($scrollHost.TabStop) `
        'R3 overflow: scroll host TabStop=true'
    Assert-Check ([bool]$controlGetStyle.Invoke($panel, @($selectableStyle))) `
        'R3 overflow: StatePanel Selectable (parent tab walk stops at the UserControl)'
    Assert-Check ($panel.TabStop -and $panel.CanSelect) `
        'R3 overflow: StatePanel is the single tab stop for the whole panel'
    $content = Get-InstanceField $panel 'content'
    $message = Get-InstanceField $panel 'message'
    $dot = Get-InstanceField $panel 'dot'
    Assert-Check ((-not $content.TabStop) -and (-not $message.TabStop) -and (-not $dot.TabStop)) `
        'R3 overflow: inner content, label and dot create no extra tab stops'
    Assert-Check ($hosted.Container.SelectNextControl($null, $true, $true, $true, $false)) `
        'R3 traversal: container-level walk (form Tab analog) reaches the StatePanel stop'
    Assert-Check ($panel.SelectNextControl($null, $true, $true, $true, $false)) `
        'R3 traversal: panel-internal walk reaches the scroll host (focus forward target)'
    Assert-Check (-not $panel.SelectNextControl($scrollHost, $true, $true, $true, $false)) `
        'R3 traversal: no tabbable control after the scroll host inside the panel'
}
finally { $hosted.Container.Dispose() }

# 4b. Fitting panel: no unnecessary tab stops anywhere, scroll keys pass through.
Write-Output '  [4b] fit: no unnecessary tab stops; scroll keys pass through'
$hosted = New-HostedPanel 760 $shortError
try {
    $panel = $hosted.Panel
    $scrollHost = Get-ScrollHost $panel
    Assert-Check ((-not $panel.TabStop) -and (-not $panel.CanSelect)) `
        'R3 fit: StatePanel creates no tab stop when the message fits'
    Assert-Check ((-not $scrollHost.TabStop) -and (-not $scrollHost.CanSelect)) `
        'R3 fit: scroll host creates no tab stop when the message fits'
    Assert-Check (-not $hosted.Container.SelectNextControl($null, $true, $true, $true, $false)) `
        'R3 traversal: container-level walk finds no stop when the message fits'
    Assert-Check (-not $panel.SelectNextControl($null, $true, $true, $true, $false)) `
        'R3 traversal: panel-internal walk finds no stop when the message fits'
    Assert-Check (-not (Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Down))) `
        'R3 keys: Down passes through when there is nothing to scroll'
}
finally { $hosted.Container.Dispose() }

# 4c. Key preprocessing: arrows, PageUp/PageDown, Home/End move the scroll offset and
#     the final line is reachable by key.
Write-Output '  [4c] key preprocessing: arrows/PageUp/PageDown/Home/End scroll; End reaches the final line'
$panel = New-Panel 120 200
try {
    $setWrapMethod.Invoke($panel, [object[]]@(120))
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    $scrollHost = Get-ScrollHost $panel
    $lineStep = [Math]::Max(1, $scrollHost.LogicalToDeviceUnits(16))
    $viewport = $scrollHost.ClientSize.Height
    $maxScroll = $scrollHost.DisplayRectangle.Height - $scrollHost.ClientSize.Height
    Write-Output "  (lineStep=$lineStep viewport=$viewport maxScroll=$maxScroll dpi=$($panel.DeviceDpi))"
    Assert-Check ($maxScroll -gt ($lineStep + $viewport)) `
        'R3 keys: fixture overflows enough to observe full line and page steps' "maxScroll=$maxScroll"

    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Down)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq $lineStep) `
        'R3 keys: Down scrolls one line step' "offset=$(Get-ScrollOffsetY $scrollHost) expected=$lineStep"
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Down)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq (2 * $lineStep)) `
        'R3 keys: second Down accumulates' "offset=$(Get-ScrollOffsetY $scrollHost)"
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Up)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq $lineStep) `
        'R3 keys: Up scrolls back one line step' "offset=$(Get-ScrollOffsetY $scrollHost)"
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::PageDown)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq ($lineStep + $viewport)) `
        'R3 keys: PageDown scrolls one viewport page' "offset=$(Get-ScrollOffsetY $scrollHost) expected=$($lineStep + $viewport)"
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::PageUp)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq $lineStep) `
        'R3 keys: PageUp scrolls back one viewport page' "offset=$(Get-ScrollOffsetY $scrollHost)"
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::End)
    $offsetAfterEnd = Get-ScrollOffsetY $scrollHost
    $bottomAfterEnd = Get-MessageBottom $panel
    Assert-Check ($handled -and $offsetAfterEnd -eq $maxScroll) `
        'R3 keys: End scrolls to the maximum offset' "offset=$offsetAfterEnd max=$maxScroll"
    Assert-Check ($bottomAfterEnd -le $viewport -and $bottomAfterEnd -gt 0) `
        'R3 keys: final line reachable by End key' "bottom=$bottomAfterEnd viewport=$viewport"
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Down)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq $maxScroll) `
        'R3 keys: Down at the bottom clamps at the maximum offset'
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Home)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq 0) `
        'R3 keys: Home returns to the top'
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::PageDown)
    Assert-Check ($handled -and (Get-ScrollOffsetY $scrollHost) -eq $viewport) `
        'R3 keys: PageDown from top scrolls exactly one viewport' "offset=$(Get-ScrollOffsetY $scrollHost)"
    $before = Get-ScrollOffsetY $scrollHost
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::A)
    Assert-Check ((-not $handled) -and (Get-ScrollOffsetY $scrollHost) -eq $before) `
        'R3 keys: unrelated key is not swallowed and does not scroll'
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Tab)
    Assert-Check (-not $handled) `
        'R3 keys: Tab falls through to normal tab handling'
}
finally { $panel.Dispose() }

# 4d. Reviewer scenario 200x200: the End key brings the final line exactly into view.
Write-Output '  [4d] 200x200 reviewer scenario: final line reachable by key'
$panel = New-Panel 200 200
try {
    $setWrapMethod.Invoke($panel, [object[]]@(200))
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    $scrollHost = Get-ScrollHost $panel
    $viewport = $scrollHost.ClientSize.Height
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::End)
    $bottom = Get-MessageBottom $panel
    Assert-Check ($handled -and $bottom -le $viewport -and $bottom -gt 0) `
        'R3 keys 200x200: End brings the final line into view' "bottom=$bottom viewport=$viewport offset=$(Get-ScrollOffsetY $scrollHost)"
    $handled = Send-ScrollKey $scrollHost ([System.Windows.Forms.Keys]::Home)
    Assert-Check ($handled -and (Get-MessageBottom $panel) -gt $viewport) `
        'R3 keys 200x200: Home hides the final line again (scroll really moved)'
}
finally { $panel.Dispose() }

# 4e. Visible focus cue: focus events toggle the cue and OnPaint renders the ring.
Write-Output '  [4e] focus cue: visible ring while focused, gone when focus leaves'
$panel = New-Panel 200 200
try {
    $setWrapMethod.Invoke($panel, [object[]]@(200))
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    $scrollHost = Get-ScrollHost $panel
    $w = $scrollHost.ClientSize.Width
    $h = $scrollHost.ClientSize.Height

    $onGotFocusM.Invoke($scrollHost, @([System.EventArgs]::Empty))
    Assert-Check ([bool]$focusCueField.GetValue($scrollHost)) `
        'R3 cue: GotFocus turns the focus cue on'
    $bmp = Render-ScrollHostPaint $scrollHost
    try {
        $ringOk = (Test-CuePixel $bmp 1 1) -and (Test-CuePixel $bmp ($w - 2) 1) -and `
                  (Test-CuePixel $bmp 1 ($h - 2)) -and (Test-CuePixel $bmp ($w - 2) ($h - 2)) -and `
                  (Test-CuePixel $bmp ([int]($w / 2)) 1) -and (Test-CuePixel $bmp 1 ([int]($h / 2)))
        Assert-Check $ringOk `
            'R3 cue: OnPaint renders the design-system blue ring on all four edges while focused'
        Assert-Check (-not (Test-CuePixel $bmp ([int]($w / 2)) ([int]($h / 2)))) `
            'R3 cue: ring is a border, not a fill (center stays clear)'
    }
    finally { $bmp.Dispose() }

    $onLostFocusM.Invoke($scrollHost, @([System.EventArgs]::Empty))
    Assert-Check (-not ([bool]$focusCueField.GetValue($scrollHost))) `
        'R3 cue: LostFocus turns the focus cue off'
    $bmp = Render-ScrollHostPaint $scrollHost
    try {
        Assert-Check (-not (Test-CuePixel $bmp 1 1)) `
            'R3 cue: no ring pixels once focus leaves'
    }
    finally { $bmp.Dispose() }

    # The drawing routine itself, rendered directly offscreen.
    $bmp = [System.Drawing.Bitmap]::new($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $drawFocusCueM.Invoke($scrollHost, @($g))
    }
    finally { $g.Dispose() }
    try {
        Assert-Check ((Test-CuePixel $bmp 1 1) -and (Test-CuePixel $bmp ($w - 2) ($h - 2))) `
            'R3 cue: DrawFocusCue paints the blue ring directly'
    }
    finally { $bmp.Dispose() }
}
finally { $panel.Dispose() }

# 4f. Scroll preservation: identical SetStatus keeps the offset; changed content resets.
Write-Output '  [4f] scroll preservation across SetStatus calls'
$panel = New-Panel 200 200
try {
    $setWrapMethod.Invoke($panel, [object[]]@(200))
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    $scrollHost = Get-ScrollHost $panel
    $content = Get-InstanceField $panel 'content'
    $viewport = $scrollHost.ClientSize.Height

    # Bottom of the overflow range (the R3 finding: offset was reset from -57 to 0).
    $scrollHost.AutoScrollPosition = [System.Drawing.Point]::new(0, 1000)
    $offsetBottom = Get-ScrollOffsetY $scrollHost
    $topBottom = $content.Bounds.Top
    Assert-Check ($offsetBottom -gt 0) `
        'R3 preserve: fixture scrolled to a non-zero offset' "offset=$offsetBottom"
    Assert-Check ($scrollHost.AutoScrollPosition.Y -lt 0) `
        'R3 preserve: scrolled offset reads negative via AutoScrollPosition (finding: -57 to 0)' "Y=$($scrollHost.AutoScrollPosition.Y)"

    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    Assert-Check ((Get-ScrollOffsetY $scrollHost) -eq $offsetBottom) `
        'R3 preserve: identical SetStatus keeps the scroll offset' "offset=$(Get-ScrollOffsetY $scrollHost) expected=$offsetBottom"
    Assert-Check ($content.Bounds.Top -eq $topBottom) `
        'R3 preserve: identical SetStatus keeps the content position' "top=$($content.Bounds.Top) expected=$topBottom"
    Assert-Check ((Get-MessageBottom $panel) -le $viewport) `
        'R3 preserve: final line stays visible after identical SetStatus'

    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    Assert-Check ((Get-ScrollOffsetY $scrollHost) -eq $offsetBottom) `
        'R3 preserve: repeated identical SetStatus x3 keeps the scroll offset'

    # Mid-range offset is preserved too.
    $scrollHost.AutoScrollPosition = [System.Drawing.Point]::new(0, 20)
    $offsetMid = Get-ScrollOffsetY $scrollHost
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $errorTone))
    Assert-Check ((Get-ScrollOffsetY $scrollHost) -eq $offsetMid -and $offsetMid -gt 0 -and $offsetMid -lt $offsetBottom) `
        'R3 preserve: mid-range offset also survives identical SetStatus' "offset=$(Get-ScrollOffsetY $scrollHost) mid=$offsetMid"

    # Changed tone with the same text resets to the top (still overflowing: a real reset).
    $scrollHost.AutoScrollPosition = [System.Drawing.Point]::new(0, 1000)
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText, $warningTone))
    Assert-Check ((Get-ScrollOffsetY $scrollHost) -eq 0) `
        'R3 reset: changed tone resets scroll to the top'
    Assert-Check (($scrollHost.DisplayRectangle.Height - $scrollHost.ClientSize.Height) -gt 0) `
        'R3 reset: tone-change fixture still overflows (reset, not clamping)'

    # Changed text resets to the top and shows the new message.
    $scrollHost.AutoScrollPosition = [System.Drawing.Point]::new(0, 1000)
    $panelSetStatus.Invoke($panel, [object[]]@($overflowText2, $errorTone))
    Assert-Check ((Get-ScrollOffsetY $scrollHost) -eq 0) `
        'R3 reset: changed text resets scroll to the top'
    Assert-Check (($scrollHost.DisplayRectangle.Height - $scrollHost.ClientSize.Height) -gt 0) `
        'R3 reset: changed-text fixture still overflows (reset, not clamping)'
    Assert-Check ((Get-InstanceField $panel 'message').Text -eq $overflowText2) `
        'R3 reset: changed text is actually displayed'
}
finally { $panel.Dispose() }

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
