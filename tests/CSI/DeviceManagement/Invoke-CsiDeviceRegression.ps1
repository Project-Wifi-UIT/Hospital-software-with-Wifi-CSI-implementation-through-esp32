#Requires -Version 7.5
# Run in a fresh pwsh -NoProfile -STA process. No credentials, visible windows or network.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
[Windows.Forms.Application]::SetUnhandledExceptionMode('ThrowException')
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text;

public sealed class DeviceClock : TimeProvider {
    public long Now;
    public override long GetTimestamp() => Now;
    public override long TimestampFrequency => 1000;
}
public sealed class DeviceHandler : HttpMessageHandler {
    public Dictionary<string,string> Replies = new();
    public List<string> Posts = new();
    public string Delay;
    public DeviceClock Clock;
    public int GetMilliseconds;
    public CancellationToken Blocked;
    private TaskCompletionSource<bool> gate;
    public void Release() => gate.SetResult(true);
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        string path = request.RequestUri.PathAndQuery;
        if (!Replies.TryGetValue(path, out string reply)) throw new Exception("Unexpected route " + path);
        if (request.Method == HttpMethod.Post) {
            string id = request.Headers.GetValues("X-Authority-Appointment").Single();
            Posts.Add(path + "|" + id + "|" + await request.Content.ReadAsStringAsync(token));
        } else if (request.Method != HttpMethod.Get) throw new Exception("Unexpected method");
        else Clock.Now += GetMilliseconds;
        if (path == Delay) {
            Delay = null;
            Blocked = token;
            gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await gate.Task.ConfigureAwait(false);
        }
        if (reply == "cancel") throw new OperationCanceledException(token);
        if (int.TryParse(reply, out int status)) return new HttpResponseMessage((HttpStatusCode)status);
        return new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(reply,Encoding.UTF8,"application/json")
        };
    }
}
'@
$bin = Join-Path $PSScriptRoot '../../../src/UI/bin/Release/net10.0-windows'
$ui = [Reflection.Assembly]::LoadFrom((Join-Path $bin HospitalUsers.dll))
$shared = [Reflection.Assembly]::LoadFrom((Join-Path $bin HospitalApp.Shared.dll))
$flags = [Reflection.BindingFlags]'Instance,Public,NonPublic'
$apiType = $ui.GetType('HospitalUsers.Services.HospitalApiClient',$true)
$accessType = $shared.GetType('Hospital.Csi.ConsoleAccess',$true)
$formType = $ui.GetType('HospitalUsers.Forms.CsiForm',$true)
$handler = [DeviceHandler]::new()
$clock = [DeviceClock]::new()
$handler.Clock = $clock
$http = [Net.Http.HttpClient]::new($handler)
$http.BaseAddress = [uri]'https://synthetic.invalid/'
$http.Timeout = [Threading.Timeout]::InfiniteTimeSpan
$api = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($apiType)
$apiType.GetField('http',$flags).SetValue($api,$http)
$techId = '11111111-1111-1111-1111-111111111111'
$nurseId = '22222222-2222-2222-2222-222222222222'
$proposal = '33333333-3333-3333-3333-333333333333'
$tech = '[{"appointment":"' + $techId + '","role":"DeviceTechnician","scope":"Test","rooms":["A","B"],"fleet":true,"manage":true}]'
$nurse = '[{"appointment":"' + $nurseId + '","role":"WardNurseManager","scope":"Test","rooms":["B"],"fleet":false,"manage":false}]'
$power = '{"effective":true,"grant":{"id":"' + $nurseId + '","role":"WardNurseManager","scope":"Test","powers":"ApproveNursing, ConfirmRoomRemap"}}'
$nodes = '{"serverUtc":"2025-01-01T00:00:00Z","nodes":[{"device":"demo","room":"A","model":"test","retired":false,"uploads":0,"errors":0,"seenUtc":null,"rateHz":null,"pending":false}]}'
$grantPath = "/api/admin/authority/appointments/$nurseId"
$confirm = "/api/admin/devices/demo/remaps/$proposal/confirm"
$console = '/api/admin/devices/demo/console'
$fleet = '/api/admin/devices/fleet'
$r = $handler.Replies
$r['/api/csi/access'] = $nurse
$r['/api/admin/devices/access'] = $tech
$r[$grantPath] = $power
$r['/api/csi/rooms/B?summary=true&limit=20'] = '{"room":"B","fromUtc":"2025-01-01T00:00:00Z","untilUtc":"2025-01-01T00:10:00Z","serverUtc":"2025-01-01T00:00:00Z","history":[]}'
$r["$console/assign"] = '204'
$r["$console/rotate"] = '204'
$r["$console/remap"] = '{"id":"' + $proposal + '","effectiveAt":"2025-01-01T00:15:00Z"}'
$accepted = '{"deviceId":"demo","remapId":"' + $proposal + '","destinationRoom":"B","effectiveAt":"2025-01-01T00:15:00Z"}'
$r[$confirm] = $accepted
$tests = 0
function Assert-Device([bool]$ok,[string]$name) {
    if (!$ok) { throw "Failed $name" }
    $script:tests++
    Write-Output "PASS $name"
}
function Read-Field($obj,$name) {
    return ,$obj.GetType().GetField($name,$flags).GetValue($obj)
}
function Invoke-Refresh($change = $null) {
    return $formType.GetMethod('RefreshAsync',$flags).Invoke($form,(,$change))
}
function Wait-Result($task) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!$task.IsCompleted) {
        if ($watch.Elapsed.TotalSeconds -gt 5) { throw 'Offscreen continuation timed out' }
        [Windows.Forms.Application]::DoEvents()
    }
    $task.GetAwaiter().GetResult() | Out-Null
}
function New-Console($json, $client = $api) {
    $choices = [Text.Json.JsonSerializer]::Deserialize($json,$accessType.MakeArrayType(),[Text.Json.JsonSerializerOptions]::Web)
    $ctor = $formType.GetConstructors($flags).Where({$_.GetParameters().Count -eq 4})[0]
    return $ctor.Invoke(@($client,$choices,$clock,$false))
}
function New-Prompt($operation) {
    $data = Read-Field $form displayed
    $node = $null
    if ($data.Fleet) { $node = $data.Fleet.Nodes[0] }
    return $formType.GetNestedType('DeviceDialog','NonPublic').GetConstructors($flags)[0].Invoke(
        @($data.Access,$node,$operation,$form.Font))
}
function Read-Request($prompt) {
    return $prompt.GetType().GetMethod('Request',$flags).Invoke($prompt,$null)
}
function Test-Layout($prompt) {
    # Measure the dialog itself at its achieved client size and DPI. The form is
    # never shown: CreateControl settles the handle and DPI scaling first, and
    # every requested width is read back because MinimumSize and working-area
    # caps can coerce it on small or high-DPI screens.
    $prompt.CreateControl()
    $maxHeight = [Math]::Max(240, [Windows.Forms.Screen]::FromControl($prompt).WorkingArea.Height - 120)
    foreach ($width in 320,540,779,780,799,800) {
        $prompt.ClientSize = [Drawing.Size]::new($width, [Math]::Min(340, $maxHeight))
        $prompt.PerformLayout()
        $achieved = $prompt.ClientSize
        $scroll = $prompt.Controls[0]
        $scroll.PerformLayout()
        $rows = $scroll.Controls[0]
        $rows.PerformLayout()
        $viewport = $scroll.ClientSize
        $last = 0
        foreach ($item in $rows.Controls) {
            if ($item.Top -lt $last -or $item.Right -gt $viewport.Width -or $item.Height -lt $item.Font.Height) {
                throw "Layout failed at achieved $($achieved.Width) for $($item.GetType().Name) $($item.Bounds)"
            }
            $last = $item.Bottom
        }
        Assert-Device ($last -le $rows.Height -and $rows.Width -le $viewport.Width + 1) "$($prompt.Text) achieved $($achieved.Width) px at $($prompt.DeviceDpi) DPI"
    }
    # Narrow, short dialogs must keep every row ordered inside the scroll width.
    # Read back the achieved client size: MinimumSize, the native frame, DPI and
    # the working area can all coerce the requested 320x200 size.
    $requested = [Drawing.Size]::new(320, 200)
    $prompt.ClientSize = $requested
    $prompt.PerformLayout()
    $achieved = $prompt.ClientSize
    $scroll = $prompt.Controls[0]
    $scroll.PerformLayout()
    $rows = $scroll.Controls[0]
    $rows.PerformLayout()
    $viewport = $scroll.ClientSize
    $last = 0
    foreach ($item in $rows.Controls) {
        if ($item.Top -lt $last -or $item.Right -gt $viewport.Width -or $item.Height -lt $item.Font.Height) {
            throw "Small-height layout failed at achieved $($achieved.Width)x$($achieved.Height) for $($item.GetType().Name) $($item.Bounds)"
        }
        $last = $item.Bottom
    }
    Assert-Device ($achieved.Width -gt 0 -and $achieved.Height -gt 0 -and
        $scroll.AutoScroll -and $last -le $rows.Height) "$($prompt.Text) requested $($requested.Width)x$($requested.Height), achieved $($achieved.Width)x$($achieved.Height) at $($prompt.DeviceDpi) DPI keeps content reachable"
}
$form = New-Console $tech
try {
    $digest = 'A'*64
    foreach ($op in 'assign','rotate','remap') {
        $r[$fleet] = if ($op -eq 'assign') { $nodes.Replace('"room":"A"','"room":null') } else { $nodes }
        Wait-Result (Invoke-Refresh)
        $prompt = New-Prompt $op
        try {
            Test-Layout $prompt
            $submit = Read-Field $prompt submit
            Assert-Device (!$submit.Enabled -and $prompt.CancelButton.Text -eq 'Hủy' -and !$prompt.AcceptButton) "$op explicit action only"
            $rooms = Read-Field $prompt destination
            $hash = Read-Field $prompt fingerprint
            if ($op -ne 'rotate') {
                Assert-Device ($rooms.SelectedIndex -eq -1 -and $rooms.AccessibleName -and
                    ($op -eq 'assign' -or !$rooms.Items.Contains('A'))) "$op no implicit destination"
                $rooms.SelectedItem = 'B'
            }
            if ($op -ne 'remap') {
                foreach ($bad in 'test',('g'*64),('A'*63),('B'*65)) {
                    $hash.Text = $bad
                    Assert-Device ($hash.UseSystemPasswordChar -and $hash.AccessibleName -and !$submit.Enabled -and
                        !(Read-Request $prompt)) "$op fingerprint validation"
                }
                $hash.Text = $digest
            }
            Assert-Device ($submit.Enabled -and !(Read-Field $form canConfirm)) "$op technician may submit but never confirm"
            $request = Read-Request $prompt
        } finally { $prompt.Dispose() }
        $count = $handler.Posts.Count
        Wait-Result (Invoke-Refresh $request)
        $room = if ($op -eq 'rotate') {'null'} else {'"B"'}
        $sha = if ($op -eq 'remap') {'null'} else {'"' + $digest + '"'}
        $expected = "$console/$op|$($techId.Replace('-',''))|" + '{"room":' + $room + ',"sha256":' + $sha + '}'
        Assert-Device ($handler.Posts.Count -eq $count+1 -and $handler.Posts[-1] -ceq $expected -and
            (Read-Field $form receipt).Text -like 'Đã*') "$op one exact private request and success"
    }
    Assert-Device ((Read-Field $form receipt).Text.Contains($proposal)) 'proposal handoff ID, no implicit confirmation'
    $clock.Now += 20000
    Wait-Result (Invoke-Refresh)
    $clock.Now += 10000
    Wait-Result ($formType.GetMethod('TickAsync',$flags).Invoke($form,$null))
    Assert-Device (!(Read-Field $form receipt).Text -and (Read-Field $form displayed)) 'routine refresh does not extend receipt lifetime'
    $count = $handler.Posts.Count
    $r[$fleet] = $nodes.Replace('"pending":false','"pending":true')
    Wait-Result (Invoke-Refresh $request)
    Assert-Device ($handler.Posts.Count -eq $count -and !(Read-Field $form receipt).Text) 'pending on recheck blocks duplicate proposal and clears receipt'
    $r[$fleet] = $nodes
    Wait-Result (Invoke-Refresh)
    $handler.Delay = "$console/remap"
    $work = Invoke-Refresh $request
    $r['/api/admin/devices/access'] = $tech.Replace('"manage":true','"manage":false')
    $handler.Release()
    Wait-Result $work
    $count++
    Assert-Device ($handler.Posts.Count -eq $count -and !(Read-Field $form receipt).Text -and
        !(Read-Field $form displayed).Access.Manage) 'proposal ID withheld when scope changes during dispatch'
    $r['/api/admin/devices/access'] = $tech
    Wait-Result (Invoke-Refresh)
    $prompt = New-Prompt 'rotate'
    try {
        (Read-Field $prompt fingerprint).Text = $digest
        $rotate = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $r["$console/rotate"] = '{}'
    Wait-Result (Invoke-Refresh $rotate)
    Wait-Result (Invoke-Refresh)
    $count++
    Assert-Device ($handler.Posts.Count -eq $count -and !(Read-Field $form receipt).Text -and
        (Read-Field $form retryNotice).Text -like '*kiểm tra*') 'unexpected 200 instead of 204 never implies success or replays'
    $form.Dispose()
    $form = New-Console $nurse
    foreach ($invalid in '404','403',$power.Replace('true','false'),$power.Replace('ConfirmRoomRemap','ApproveNursing'),
        $power.Replace('Test','Different'),$power.Replace($nurseId,$techId)) {
        $r[$grantPath] = $invalid
        Wait-Result (Invoke-Refresh)
        Assert-Device (!(Read-Field $form canConfirm) -and (Read-Field $form displayed).Rooms.Count -eq 1) 'no approval without effective private power for selected scope'
    }
    $r[$grantPath] = $power
    Wait-Result (Invoke-Refresh)
    Assert-Device (Read-Field $form canConfirm) 'verified destination power'
    $prompt = New-Prompt 'confirm'
    try {
        Test-Layout $prompt
        $device = Read-Field $prompt device
        $code = Read-Field $prompt proposal
        $reviewed = Read-Field $prompt reviewed
        $button = Read-Field $prompt submit
        $device.Text = 'demo'
        $code.Text = $proposal
        Assert-Device (!$button.Enabled -and $device.TabIndex -lt $code.TabIndex -and
            $code.TabIndex -lt $reviewed.TabIndex) 'independent review required in tab order'
        $reviewed.Checked = $true
        $device.Text = '../demo'
        Assert-Device (!$button.Enabled) 'invalid device path denied'
        $device.Text = 'demo'
        $code.Text = [guid]::Empty.ToString()
        Assert-Device (!$button.Enabled) 'empty proposal denied'
        $code.Text = $proposal
        Assert-Device (!$reviewed.Checked -and !$button.Enabled) 'changed identifiers require another review'
        $reviewed.Checked = $true
        Assert-Device $button.Enabled 'valid handoff identifiers'
        $approval = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $r[$grantPath] = '404'
    Wait-Result (Invoke-Refresh $approval)
    Assert-Device ($handler.Posts.Count -eq $count -and !(Read-Field $form displayed)) 'private power revoked before dispatch'
    $r[$grantPath] = $power
    foreach ($status in '403','409',$accepted) {
        Wait-Result (Invoke-Refresh)
        $r[$confirm] = $status
        Wait-Result (Invoke-Refresh $approval)
        $count++
        Assert-Device ($handler.Posts.Count -eq $count -and
            $handler.Posts[-1] -ceq "$confirm|$($nurseId.Replace('-',''))|{}" -and
            !(Read-Field $form retryNotice).Text -and
            ((Read-Field $form receipt).Text.StartsWith('Đã xác nhận') -eq ($status -eq $accepted))) "independent POST response $count"
    }
    foreach ($phase in 'preflight','dispatched','malformed','transport') {
        $form.Dispose()
        $form = New-Console $nurse
        Wait-Result (Invoke-Refresh)
        $r[$confirm] = switch ($phase) {
            'malformed' { $accepted.Replace($proposal,$techId) }
            'transport' { '503' }
            default { $accepted }
        }
        if ($phase -in 'preflight','dispatched') {
            $handler.Delay = if ($phase -eq 'preflight') { $grantPath } else { $confirm }
            $work = Invoke-Refresh $approval
            $clock.Now += 30000
            Wait-Result ($formType.GetMethod('TickAsync',$flags).Invoke($form,$null))
            Assert-Device ($handler.Blocked.IsCancellationRequested -and !(Read-Field $form canConfirm)) "$phase cancellation at private expiry"
            $handler.Release()
            Wait-Result $work
        } else { Wait-Result (Invoke-Refresh $approval) }
        Wait-Result (Invoke-Refresh)
        $sent = $phase -ne 'preflight'
        $count += [int]$sent
        $notice = (Read-Field $form retryNotice).Text
        Assert-Device ($handler.Posts.Count -eq $count -and !$notice.Contains('demo') -and
            !$notice.Contains($proposal) -and (($notice -like '*kiểm tra*') -eq $sent) -and
            !(Read-Field $form receipt).Text) "$phase scope-free uncertainty and no replay"
    }
    # ===== CSI 08 secondary-review regressions =====
    # Reset fake HTTP to the known-good technician state.
    $r[$grantPath] = $power
    $r[$confirm] = $accepted
    $r["$console/assign"] = '204'
    $r["$console/rotate"] = '204'
    $r["$console/remap"] = '{"id":"' + $proposal + '","effectiveAt":"2025-01-01T00:15:00Z"}'
    $r[$fleet] = $nodes
    $r['/api/admin/devices/access'] = $tech
    $form.Dispose()
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)

    function Set-DialogField($value) {
        $formType.GetField('dialog',$flags).SetValue($form, $value)
    }
    function Assert-NoticeVisible($name) {
        # Control.Visible is only effective when the parent chain is visible, so
        # park the header on a visible-by-state panel (console-suite pattern).
        $notice = Read-Field $form retryNotice
        $viewport = [Windows.Forms.Panel]::new()
        $header = $notice.Parent
        try {
            $viewport.Size = [Drawing.Size]::new(540,200)
            $viewport.Controls.Add($header)
            $viewport.CreateControl()
            $viewport.PerformLayout()
            Assert-Device ($notice.Visible -and $notice.Text.Length -gt 0 -and
                $notice.Top -ge 0 -and $notice.Bottom -le $header.Height -and $notice.Right -le $viewport.Width) $name
        } finally {
            $form.Controls.Add($header)
            $viewport.Dispose()
        }
    }
    function Send-EscapeKey($prompt) {
        # Exercise the same protected WinForms preprocessing entry point used for
        # keyboard input. This is synthetic message dispatch inside the offscreen
        # modal only: no global SendKeys, real input, or visible window.
        $message = [Windows.Forms.Message]::Create($prompt.Handle, 0x0100,
            [IntPtr]27, [IntPtr]0x00010001)
        $args = @($message)
        $method = $prompt.GetType().GetMethod('PreProcessMessage', $flags)
        if ($null -eq $method) { throw 'PreProcessMessage not found on DeviceDialog' }
        return [bool]$method.Invoke($prompt, $args)
    }
    function Show-Offscreen($prompt, $onTick) {
        # Real modal loop with the window parked offscreen: no visible window and
        # no real input; a timer drives Cancel/Esc, submit, or revocation inside
        # the loop, and a tick safeguard fails loudly instead of hanging.
        $prompt.StartPosition = 'Manual'
        $prompt.Location = [Drawing.Point]::new(-32000, -32000)
        $prompt.ShowInTaskbar = $false
        $timer = [Windows.Forms.Timer]::new()
        $timer.Interval = 40
        $timer.Add_Tick($onTick)
        $timer.Start()
        try { return $prompt.ShowDialog() } finally { $timer.Stop(); $timer.Dispose() }
    }

    # P3: real hidden modal flow — Escape preprocessing/Cancel never dispatches.
    $prompt = New-Prompt 'remap'
    Set-DialogField $prompt
    $count = $handler.Posts.Count
    $ticks = 0
    $escapeProcessed = $false
    $result = Show-Offscreen $prompt {
        $script:ticks++
        if ($script:ticks -eq 2) { $script:escapeProcessed = Send-EscapeKey $prompt }
        elseif ($script:ticks -gt 100) { $prompt.Close() }
    }
    Set-DialogField $null
    Assert-Device ($result -eq 'Cancel' -and $escapeProcessed -and $ticks -lt 100 -and
        $prompt.CancelButton.DialogResult -eq 'Cancel') 'modal Escape preprocessing closes with Cancel offscreen'
    Assert-Device ($handler.Posts.Count -eq $count) 'cancelled modal never dispatches'
    $prompt.Dispose()

    # P3: real hidden modal flow — scope revocation closes the open dialog.
    $prompt = New-Prompt 'remap'
    Set-DialogField $prompt
    $count = $handler.Posts.Count
    $ticks = 0
    $revive = $null
    $result = Show-Offscreen $prompt {
        $script:ticks++
        if ($script:ticks -eq 2) {
            $r['/api/admin/devices/access'] = $tech.Replace('"manage":true','"manage":false')
            $script:revive = Invoke-Refresh
        } elseif ($script:ticks -gt 100) { $prompt.Close() }
    }
    Set-DialogField $null
    Assert-Device ($result -eq 'Cancel' -and $ticks -lt 100) 'scope revocation closes the open modal'
    Wait-Result $revive
    Assert-Device ($handler.Posts.Count -eq $count) 'revoked open modal never dispatches'
    Assert-Device ($null -eq (Read-Field $form displayed) -and
        (Read-Field $form appointments).Items.Count -eq 1 -and
        (Read-Field $form appointments).Items[0].Appointment -eq [guid]$nurseId -and
        (Read-Field $form appointments).SelectedIndex -eq -1 -and
        (Read-Field (Read-Field $form fleet) views).Count -eq 0) 'revoked engineer modal clears fleet and leaves only the unselected nurse appointment'
    $prompt.Dispose()
    $r['/api/admin/devices/access'] = $tech
    Wait-Result (Invoke-Refresh)

    # P3: real hidden modal flow — valid input returns OK and dispatches once.
    $prompt = New-Prompt 'rotate'
    Set-DialogField $prompt
    $count = $handler.Posts.Count
    $ticks = 0
    $result = Show-Offscreen $prompt {
        $script:ticks++
        if ($script:ticks -eq 2) {
            (Read-Field $prompt fingerprint).Text = $digest
            (Read-Field $prompt submit).PerformClick()
        } elseif ($script:ticks -gt 100) { $prompt.Close() }
    }
    Set-DialogField $null
    Assert-Device ($result -eq 'OK' -and $ticks -lt 100) 'modal submit returns OK on valid input'
    $request = Read-Request $prompt
    Assert-Device ($null -ne $request) 'modal OK produces a valid request'
    $prompt.Dispose()
    Wait-Result (Invoke-Refresh $request)
    $expected = "$console/rotate|$($techId.Replace('-',''))|" + '{"room":null,"sha256":"' + $digest + '"}'
    Assert-Device ($handler.Posts.Count -eq $count + 1 -and $handler.Posts[-1] -ceq $expected) 'modal-approved request dispatches exactly once'

    # P3: a stale dialog registration blocks a duplicate prompt instead of
    # stealing focus; a safeguard timer fails loudly rather than hanging.
    $prompt = New-Prompt 'remap'
    Set-DialogField $prompt
    $count = $handler.Posts.Count
    $guardFired = $false
    $guard = [Windows.Forms.Timer]::new()
    $guard.Interval = 1500
    $guard.Add_Tick({
        $script:guardFired = $true
        $stale = Read-Field $form dialog
        if ($stale) { $stale.Close() }
        $guard.Stop()
    })
    $guard.Start()
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $formType.GetMethod('Prompt',$flags).Invoke($form, @($null, 'confirm'))
    $sw.Stop()
    $guard.Stop()
    $guard.Dispose()
    Assert-Device (!$guardFired -and $sw.ElapsedMilliseconds -lt 1500 -and $handler.Posts.Count -eq $count -and
        (Read-Field $form dialog) -eq $prompt) 'stale dialog guard blocks a duplicate prompt'
    Set-DialogField $null
    $prompt.Dispose()

    # P2-1: a confirmed POST whose follow-up refresh fails must keep a generic
    # known-outcome notice instead of only a connection error.
    $prompt = New-Prompt 'remap'
    try {
        (Read-Field $prompt destination).SelectedItem = 'B'
        $remapRequest = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $handler.Delay = "$console/remap"
    $work = Invoke-Refresh $remapRequest
    $r['/api/admin/devices/access'] = '503'
    $handler.Release()
    Wait-Result $work
    $notice = Read-Field $form retryNotice
    Assert-Device ($notice.Text -like '*xác nhận*' -and $notice.Text -like '*kiểm tra*trước khi thử lại*' -and
        $notice.AccessibleName -eq $notice.Text) 'confirmed POST with failed rediscovery keeps a known-outcome notice'
    Assert-NoticeVisible 'known-outcome notice is genuinely visible in a visible parent'
    Assert-Device (!$notice.Text.Contains('demo') -and !$notice.Text.Contains($proposal) -and !$notice.Text.Contains('phòng')) 'known-outcome notice stays scope-free'
    Assert-Device (!(Read-Field $form receipt).Text) 'no receipt is shown without a fresh same-scope refresh'
    $count = $handler.Posts.Count

    # P2-2: the generic notice survives console close/reopen within the same
    # authenticated session and stays isolated from other sessions.
    $form.Dispose()
    $form = New-Console $tech
    $notice = Read-Field $form retryNotice
    Assert-Device ($notice.Text -like '*xác nhận*' -and $notice.AccessibleName -eq $notice.Text) 'known-outcome notice survives close and reopen in the same session'
    Assert-Device ($notice.AccessibleRole -eq 'Alert' -and $notice.LiveSetting -eq 'Assertive') 'reopened notice keeps accessible alert semantics'
    Assert-Device (!$notice.Text.Contains('demo') -and !$notice.Text.Contains($proposal)) 'reopened notice stays scope-free'
    Assert-NoticeVisible 'reopened notice is genuinely visible in a visible parent'
    $otherHandler = [DeviceHandler]::new()
    $http2 = [Net.Http.HttpClient]::new($otherHandler)
    $http2.BaseAddress = [uri]'https://synthetic.invalid/'
    $http2.Timeout = [Threading.Timeout]::InfiniteTimeSpan
    $api2 = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($apiType)
    $apiType.GetField('http',$flags).SetValue($api2,$http2)
    try {
        $form2 = New-Console $tech $api2
        try {
            Assert-Device (!(Read-Field $form2 retryNotice).Text) 'a different session never inherits the pending notice'
        } finally { $form2.Dispose() }
    } finally { $http2.Dispose() }

    # A fresh same-scope refresh is the check the notice asks for: it resolves
    # the session state without replaying the command; the label stays put.
    $r['/api/admin/devices/access'] = $tech
    Wait-Result (Invoke-Refresh)
    Assert-Device ($handler.Posts.Count -eq $count) 'resolution refresh never replays the confirmed command'
    Assert-Device ((Read-Field $form displayed).Access.Manage) 'fresh same-scope view is restored'
    Assert-Device ((Read-Field $form retryNotice).Text -like '*xác nhận*') 'notice label stays visible on the current form'
    $form.Dispose()
    $form = New-Console $tech
    Assert-Device (!(Read-Field $form retryNotice).Text) 'resolved outcome does not propagate to a later console'

    # P2-2: closing the console mid-dispatch must not erase the only
    # uncertain-outcome warning; reopening in the same session shows it.
    Wait-Result (Invoke-Refresh)
    $prompt = New-Prompt 'rotate'
    try {
        (Read-Field $prompt fingerprint).Text = $digest
        $rotateRequest = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $handler.Delay = "$console/rotate"
    $work = Invoke-Refresh $rotateRequest
    $form.Dispose()
    Assert-Device ($handler.Blocked.IsCancellationRequested) 'close cancels the in-flight dispatch'
    $handler.Release()
    Wait-Result $work
    $form = New-Console $tech
    $notice = Read-Field $form retryNotice
    Assert-Device ($notice.Text -like '*kiểm tra*trước khi thử lại*' -and !$notice.Text.Contains('xác nhận')) 'uncertain outcome survives close during dispatch and reopen'
    Assert-Device (!$notice.Text.Contains('demo') -and !$notice.Text.Contains($proposal)) 'reopened uncertain notice stays scope-free'
    Assert-NoticeVisible 'reopened uncertain notice is genuinely visible in a visible parent'
    $count = $handler.Posts.Count
    Wait-Result (Invoke-Refresh)
    Assert-Device ($handler.Posts.Count -eq $count) 'reopen and refresh never replay the dispatched command'

    # P2-1 variant: a confirmed POST followed by a scope change exposes no
    # proposal data, only the generic known-outcome notice.
    $form.Dispose()
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)
    $prompt = New-Prompt 'remap'
    try {
        (Read-Field $prompt destination).SelectedItem = 'B'
        $remapRequest = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $handler.Delay = "$console/remap"
    $work = Invoke-Refresh $remapRequest
    $r['/api/admin/devices/access'] = $tech.Replace('"rooms":["A","B"]','"rooms":["B"]')
    $handler.Release()
    Wait-Result $work
    $notice = Read-Field $form retryNotice
    Assert-Device ($notice.Text -like '*xác nhận*' -and !$notice.Text.Contains($proposal) -and !$notice.Text.Contains('demo') -and
        !(Read-Field $form receipt).Text) 'scope change after confirmed POST keeps only a generic notice'
    $r['/api/admin/devices/access'] = $tech
    Wait-Result (Invoke-Refresh)

    # Negative control: an explicit server rejection is definitive and leaves
    # no pending notice, now or after reopen.
    $form.Dispose()
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)
    $prompt = New-Prompt 'rotate'
    try {
        (Read-Field $prompt fingerprint).Text = $digest
        $rotateRequest = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $r["$console/rotate"] = '403'
    $count = $handler.Posts.Count
    Wait-Result (Invoke-Refresh $rotateRequest)
    Assert-Device ($handler.Posts.Count -eq $count + 1 -and !(Read-Field $form retryNotice).Text) 'explicit rejection shows no uncertainty notice'
    $form.Dispose()
    $form = New-Console $tech
    Assert-Device (!(Read-Field $form retryNotice).Text) 'explicit rejection leaves no notice after reopen'
    $r["$console/rotate"] = '204'

    function New-RemapRequest {
        $prompt = New-Prompt 'remap'
        try {
            (Read-Field $prompt destination).SelectedItem = 'B'
            $request = Read-Request $prompt
            if ($null -eq $request) { throw 'Expected a valid synthetic remap request' }
            return $request
        } finally { $prompt.Dispose() }
    }
    function Complete-ConfirmedRemap($accessReply) {
        # Change discovery only after the valid POST has been dispatched, so the
        # preflight cannot accidentally turn these into pre-dispatch denials.
        $request = New-RemapRequest
        $before = $handler.Posts.Count
        $handler.Delay = "$console/remap"
        $work = Invoke-Refresh $request
        $r['/api/admin/devices/access'] = $accessReply
        $handler.Release()
        Wait-Result $work
        Assert-Device ($handler.Posts.Count -eq $before + 1) 'confirmed remap dispatched exactly once'
    }

    # P2: 403, 404 and an empty access array are unsuccessful rediscovery, not
    # definitive rejection of the already-confirmed POST. None may skip or erase
    # the generic known-outcome notice.
    foreach ($reply in @('403','404','[]')) {
        $r['/api/admin/devices/access'] = $tech
        $r[$fleet] = $nodes
        $form.Dispose()
        $form = New-Console $tech
        Wait-Result (Invoke-Refresh)
        Complete-ConfirmedRemap $reply
        $notice = Read-Field $form retryNotice
        Assert-Device ($notice.Text -like '*xác nhận*' -and $notice.Text -like '*kiểm tra*trước khi thử lại*' -and
            $notice.AccessibleName -eq $notice.Text -and !$notice.Text.Contains('demo') -and
            !$notice.Text.Contains($proposal) -and !(Read-Field $form receipt).Text) "confirmed POST followed by $reply rediscovery shows only a generic known-outcome notice"
        Assert-NoticeVisible "confirmed notice remains visible after $reply rediscovery"
        $form.Dispose()
        $form = New-Console $tech
        Assert-Device ((Read-Field $form retryNotice).Text -like '*xác nhận*') "confirmed notice survives reopen after $reply rediscovery"
        $r['/api/admin/devices/access'] = $tech
        $count = $handler.Posts.Count
        Wait-Result (Invoke-Refresh)
        Assert-Device ($handler.Posts.Count -eq $count -and !(Read-Field $form receipt).Text) "original-scope resolution after $reply is GET-only and shows no stale receipt"
        $form.Dispose()
        $form = New-Console $tech
        Assert-Device (!(Read-Field $form retryNotice).Text) "resolved $reply outcome does not propagate to a later console"
    }

    # P2: a valid changed-scope refresh can bind successfully while the receipt
    # is correctly suppressed. It must not resolve or hide the original scope's
    # confirmed notice, including on subsequent changed-scope refreshes.
    $changedTech = $tech.Replace('["A","B"]','["A"]')
    $form.Dispose()
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)
    Complete-ConfirmedRemap $changedTech
    $notice = Read-Field $form retryNotice
    Assert-Device ($notice.Text -like '*xác nhận*' -and !$notice.Text.Contains('demo') -and
        !$notice.Text.Contains($proposal) -and !(Read-Field $form receipt).Text -and
        (Read-Field $form displayed).Access.Manage -and ((Read-Field $form displayed).Access.Rooms -join ',') -ceq 'A') 'valid changed-scope bind preserves the confirmed generic notice and withholds the receipt'
    $form.Dispose()
    $form = New-Console $changedTech
    Assert-Device ((Read-Field $form retryNotice).Text -like '*xác nhận*') 'changed-scope confirmed notice survives close and reopen'
    $count = $handler.Posts.Count
    Wait-Result (Invoke-Refresh)
    Assert-Device ($handler.Posts.Count -eq $count -and
        (Read-Field $form retryNotice).Text -like '*xác nhận*' -and
        (Read-Field $form displayed).Access.Manage -and ((Read-Field $form displayed).Access.Rooms -join ',') -ceq 'A' -and !(Read-Field $form receipt).Text) 'another valid changed-scope refresh neither resolves nor replays the original command'
    $r['/api/admin/devices/access'] = $tech
    Wait-Result (Invoke-Refresh)
    Assert-Device ($handler.Posts.Count -eq $count -and (Read-Field $form displayed).Access.Manage -and ((Read-Field $form displayed).Access.Rooms -join ',') -ceq 'A,B') 'returning to the original scope resolves by GET only'
    $form.Dispose()
    $form = New-Console $tech
    Assert-Device (!(Read-Field $form retryNotice).Text) 'original-scope resolution clears the changed-scope pending state'

    # P3: session isolation must work when the token changes on the SAME client,
    # not only when a second uninitialized client happens to have no state.
    $form.Dispose()
    $tokenField = $apiType.GetField('token',$flags)
    $tokenField.SetValue($api,'synthetic-session-A')
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)
    Complete-ConfirmedRemap '503'
    Assert-Device ((Read-Field $form retryNotice).Text -like '*xác nhận*') 'same-client token fixture begins with a confirmed pending notice'
    $form.Dispose()
    $tokenField.SetValue($api,'synthetic-session-B')
    $form = New-Console $tech
    Assert-Device (!(Read-Field $form retryNotice).Text) 'changing the token on the same client isolates the previous login notice'
    $form.Dispose()
    $tokenField.SetValue($api,'synthetic-session-A')
    $form = New-Console $tech
    Assert-Device (!(Read-Field $form retryNotice).Text) 'a cleared login notice never reappears when the old synthetic token returns'
    $tokenField.SetValue($api,$null)

    # Keep the same form and appointment open across logins. A receipt can
    # outlive the pending API state, so exercise both kinds of UI separately.
    $r['/api/admin/devices/access'] = $tech
    $tokenField.SetValue($api,'synthetic-session-A')
    Wait-Result (Invoke-Refresh)
    Complete-ConfirmedRemap $tech
    $receiptLabel = Read-Field $form receipt
    Assert-Device ($receiptLabel.Text.Contains($proposal)) 'open console starts with private remap receipt'
    $count = $handler.Posts.Count
    $tokenField.SetValue($api,'synthetic-session-B')
    Wait-Result (Invoke-Refresh)
    $receiptCleared = !$receiptLabel.Text -and !$receiptLabel.Visible -and !$receiptLabel.AccessibleName
    $tokenField.SetValue($api,'synthetic-session-A')
    Wait-Result (Invoke-Refresh)
    $receiptStayedClear = !$receiptLabel.Text -and $handler.Posts.Count -eq $count
    Complete-ConfirmedRemap '503'
    $notice = Read-Field $form retryNotice
    Assert-Device ($notice.Text -like '*xác nhận*') 'open console starts with pending notice'
    $count = $handler.Posts.Count
    $tokenField.SetValue($api,'synthetic-session-B')
    Wait-Result ($formType.GetMethod('TickAsync',$flags).Invoke($form,$null))
    $noticeCleared = !$notice.Text -and !$notice.Visible -and !$notice.AccessibleName
    $tokenField.SetValue($api,'synthetic-session-A')
    $r['/api/admin/devices/access'] = $tech
    Wait-Result (Invoke-Refresh)
    Write-Output "Open session switch: receipt cleared=$receiptCleared notice cleared=$noticeCleared"
    Assert-Device ($receiptCleared -and $receiptStayedClear) 'same-scope login switch removes receipt without replay or revival'
    Assert-Device ($noticeCleared -and !$notice.Text -and !$notice.AccessibleName -and
        $handler.Posts.Count -eq $count) 'timer clears notice on login change without replay or revival'
    $tokenField.SetValue($api,$null)

    # A same-scope view is not enough to show a clinical receipt when the
    # independent confirmation power was revoked while the POST was in flight.
    # The confirmed outcome must remain as a generic notice instead.
    $r['/api/admin/devices/access'] = $tech
    $r['/api/csi/access'] = $nurse
    $r[$grantPath] = $power
    $r[$confirm] = $accepted
    $form.Dispose()
    $form = New-Console $nurse
    Wait-Result (Invoke-Refresh)
    $prompt = New-Prompt 'confirm'
    try {
        (Read-Field $prompt device).Text = 'demo'
        (Read-Field $prompt proposal).Text = $proposal
        (Read-Field $prompt reviewed).Checked = $true
        $approval = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $before = $handler.Posts.Count
    $handler.Delay = $confirm
    $work = Invoke-Refresh $approval
    $r[$grantPath] = $power.Replace('true','false')
    $handler.Release()
    Wait-Result $work
    $notice = Read-Field $form retryNotice
    Assert-Device ($handler.Posts.Count -eq $before + 1 -and $notice.Text -like '*xác nhận*' -and
        !$notice.Text.Contains('demo') -and !$notice.Text.Contains($proposal) -and
        !(Read-Field $form receipt).Text -and !(Read-Field $form canConfirm)) 'same-scope power revocation withholds the receipt and preserves the confirmed notice'
    $form.Dispose()
    $form = New-Console $nurse
    Assert-Device ((Read-Field $form retryNotice).Text -like '*xác nhận*') 'receipt-withheld confirmed notice survives reopen'
    $count = $handler.Posts.Count
    Wait-Result (Invoke-Refresh)
    Assert-Device ($handler.Posts.Count -eq $count) 'denied refresh never replays the confirmed command'
    Assert-Device (!(Read-Field $form canConfirm)) 'revoked power remains ineffective after denied refresh'
    Assert-Device ((Read-Field $form retryNotice).Text -like '*xác nhận*' -and !(Read-Field $form receipt).Text) 'denied refresh retains the confirmed notice and withholds the receipt'
    $form.Dispose()
    $form = New-Console $nurse
    Assert-Device ((Read-Field $form retryNotice).Text -like '*xác nhận*' -and !(Read-Field $form receipt).Text) 'revoked power retains the confirmed notice across repeated denied refresh and reopen'
    $r[$grantPath] = $power
    $count = $handler.Posts.Count
    # Four GETs at eight seconds each. The clinical shift is valid, the private power has expired.
    $start = $clock.Now
    $handler.GetMilliseconds = 8000
    try { Wait-Result (Invoke-Refresh) } finally { $handler.GetMilliseconds = 0 }
    Assert-Device ($clock.Now - $start -eq 32000 -and (Read-Field $form displayed) -and
        !(Read-Field $form canConfirm)) 'slow clinical refresh exceeds private lifetime only'
    $form.Dispose()
    $form = New-Console $nurse
    $expiredPreserved = (Read-Field $form retryNotice).Text -like '*xác nhận*'
    Wait-Result (Invoke-Refresh)
    Assert-Device ($handler.Posts.Count -eq $count -and (Read-Field $form canConfirm) -and
        !(Read-Field $form receipt).Text) 'restored power resolves by GET only without a stale receipt'
    $form.Dispose()
    $form = New-Console $nurse
    Assert-Device (!(Read-Field $form retryNotice).Text) 'receipt-withheld outcome resolves only after a fresh authorized view'

    # Negative control: changing tokens while the POST is blocked must neither
    # rebind its outcome to the new login nor show the old session's receipt.
    $r[$grantPath] = $power
    $r['/api/admin/devices/access'] = $tech
    $form.Dispose()
    $tokenField.SetValue($api,'synthetic-session-C')
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)
    $request = New-RemapRequest
    $before = $handler.Posts.Count
    $handler.Delay = "$console/remap"
    $work = Invoke-Refresh $request
    $tokenField.SetValue($api,'synthetic-session-D')
    $handler.Release()
    Wait-Result $work
    Assert-Device ($handler.Posts.Count -eq $before + 1 -and !(Read-Field $form receipt).Text -and
        !(Read-Field $form retryNotice).Text) 'token change during dispatch cannot inherit the confirmed outcome or receipt'
    $form.Dispose()
    $tokenField.SetValue($api,'synthetic-session-C')
    $form = New-Console $tech
    Assert-Device (!(Read-Field $form retryNotice).Text) 'a dispatch-time login change never rebinds pending state to either token'
    $tokenField.SetValue($api,$null)

    # A matching appointment under a new login must not authorize an old request.
    $form.Dispose()
    $tokenField.SetValue($api,'synthetic-session-A')
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)
    $before = $handler.Posts.Count
    $request = New-RemapRequest
    $handler.Delay = $fleet
    $work = Invoke-Refresh $request
    $tokenField.SetValue($api,'synthetic-session-B')
    Wait-Result ($formType.GetMethod('TickAsync',$flags).Invoke($form,$null))
    $cleared = $handler.Blocked.IsCancellationRequested -and !(Read-Field $form displayed) -and
        !(Read-Field $form appointments).Items.Count
    $handler.Release()
    Wait-Result $work
    $isolated = $cleared -and $handler.Posts.Count -eq $before -and !(Read-Field $form displayed) -and
        !(Read-Field $form receipt).Text -and !(Read-Field $form retryNotice).Text

    Assert-Device $isolated 'login change cancels preflight, clears selection and forbids cross-login dispatch'
    Assert-Device $expiredPreserved 'expired power cannot resolve a pending confirmation on reopen'

    # No tick between token replacement and the late response.
    foreach ($phase in 'read','preflight') {
        $form.Dispose()
        $tokenField.SetValue($api,'synthetic-session-A')
        $form = New-Console $tech
        Wait-Result (Invoke-Refresh)
        $change = if ($phase -eq 'preflight') { New-RemapRequest }
        $handler.Delay = $fleet
        $work = Invoke-Refresh $change
        $tokenField.SetValue($api,'synthetic-session-B')
        $handler.Release()
        Wait-Result $work
        Assert-Device ($handler.Posts.Count -eq $before -and !(Read-Field $form displayed) -and
            !(Read-Field $form appointments).Items.Count -and !(Read-Field $form receipt).Text) "$phase rejects late result without timer"
    }

    $form.Dispose()
    $form = New-Console $tech
    Wait-Result (Invoke-Refresh)
    $prompt = New-Prompt 'remap'
    Set-DialogField $prompt
    try {
        $tokenField.SetValue($api,'synthetic-session-C')
        $formType.GetMethod('OnActivated',$flags).Invoke($form,@([EventArgs]::Empty))
        Assert-Device ($prompt.IsDisposed -and !(Read-Field $form displayed) -and
            !(Read-Field $form appointments).Items.Count) 'activation closes old login dialog and clears private view'
    } finally { Set-DialogField $null; $prompt.Dispose() }

    # Test private navigation up to ShowDialog, including account discovery.
    function Start-PrivateConsole($ct = [Threading.CancellationToken]::None) {
        $navigation = $ui.GetType('HospitalUsers.Forms.CsiNavigation',$true)
        $factory = $navigation.GetMethod('PrivateConsoleAsync',[Reflection.BindingFlags]'Static,NonPublic')
        return $factory.Invoke($null,@($api,$ct))
    }
    function New-PrivateConsole {
        $task = Start-PrivateConsole
        Wait-Result $task
        return $task.Result
    }
    $r['/api/admin/account-access?includeAssistantAudit=true'] = '{"scoped":true,"appointments":[]}'
    $form.Dispose()
    $form = New-PrivateConsole
    Wait-Result (Invoke-Refresh)
    $selector = Read-Field $form appointments
    Assert-Device ($selector.Items.Count -eq 2 -and (Read-Field $form displayed).Access.Fleet -and
        !(Read-Field $form canConfirm)) 'private dual appointment includes nursing and keeps fleet separate'
    $selector.SelectedIndex = 0
    Assert-Device ((Read-Field $form canConfirm) -and (Read-Field $form displayed).Access.Appointment -eq [guid]$nurseId -and
        $handler.Posts.Count -eq $before) 'explicit nursing selection rechecks independent power without automatic POST'
    $prompt = New-Prompt 'confirm'
    try {
        (Read-Field $prompt device).Text = 'demo'
        (Read-Field $prompt proposal).Text = $proposal
        (Read-Field $prompt reviewed).Checked = $true
        $approval = Read-Request $prompt
    } finally { $prompt.Dispose() }
    $r[$confirm] = '403'
    Wait-Result (Invoke-Refresh $approval)
    Assert-Device ($handler.Posts.Count -eq $before+1 -and $handler.Posts[-1] -ceq "$confirm|$($nurseId.Replace('-',''))|{}" -and
        !(Read-Field $form receipt).Text -and !(Read-Field $form retryNotice).Text) 'dual role respects server refusal of self-confirmation'
    $form.Dispose()
    $r[$grantPath] = '404'
    $form = New-PrivateConsole
    Wait-Result (Invoke-Refresh)
    Assert-Device ((Read-Field $form appointments).Items.Count -eq 1 -and
        (Read-Field $form displayed).Access.Fleet -and !(Read-Field $form canConfirm)) 'denied private nursing power retains fleet only'
    $r['/api/admin/devices/access'] = '[]'
    Assert-Device ($null -eq (New-PrivateConsole)) 'no private entry without fleet or effective nursing power'
    $r[$grantPath] = $power
    $form.Dispose()
    $form = New-PrivateConsole
    Wait-Result (Invoke-Refresh)
    Assert-Device ((Read-Field $form appointments).Items.Count -eq 1 -and (Read-Field $form canConfirm)) 'private nursing entry remains available without fleet'
    # Private entry must isolate optional discovery outages without relaxing the mandatory gates.
    $accountPath = '/api/admin/account-access?includeAssistantAudit=true'
    $fleetPath = '/api/admin/devices/access'
    $clinicalPath = '/api/csi/access'
    $r[$fleetPath] = $tech
    $before = $handler.Posts.Count
    $failures = @()
    foreach ($path in $clinicalPath,$grantPath) {
        $good = $r[$path]
        foreach ($bad in '503','{') {
            $r[$path] = $bad
            $case = if ($bad -eq '503') { '503' } else { 'malformed JSON' }
            $form.Dispose()
            try {
                $form = New-PrivateConsole
            } catch [Net.Http.HttpRequestException],[Text.Json.JsonException] {
                $failures += "$case at $path blocked fleet"
                continue
            }
            Wait-Result (Invoke-Refresh)
            $items = (Read-Field $form appointments).Items
            Assert-Device ($items.Count -eq 1 -and $items[0].Appointment -eq [guid]$techId -and
                (Read-Field $form displayed).Access.Fleet -and !(Read-Field $form canConfirm) -and
                $handler.Posts.Count -eq $before) "$case at $path keeps revalidated fleet alone"
        }
        $r[$path] = $good
    }
    if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }

    # Dual-role entry succeeded. A later nursing outage must leave only fresh fleet data.
    foreach ($phase in 'initial','subsequent') {
        foreach ($bad in '503','{') {
            $form.Dispose()
            $form = New-PrivateConsole
            $selector = Read-Field $form appointments
            if ($phase -eq 'subsequent') {
                Wait-Result (Invoke-Refresh)
                Assert-Device ($selector.Items.Count -eq 2 -and (Read-Field $form displayed).Access.Fleet) 'healthy dual-role fleet before outage'
            }
            $r[$clinicalPath] = $bad
            $scope = if ($phase -eq 'initial') { 'Updated' } else { 'Test' }
            $r[$fleetPath] = $tech.Replace('Test',$scope)
            $r[$fleet] = $nodes.Replace('demo','updated-device')
            Wait-Result (Invoke-Refresh)
            $snapshot = Read-Field $form displayed
            $case = if ($bad -eq '503') { '503' } else { 'malformed JSON' }
            $name = "$phase private refresh with nursing $case shows only fresh fleet"
            Assert-Device ($selector.Items.Count -eq 1 -and $selector.SelectedItem.Appointment -eq [guid]$techId -and
                $snapshot.Access.Fleet -and $snapshot.Access.Scope -eq $scope -and
                $snapshot.Fleet.Nodes[0].Device -eq 'updated-device' -and !(Read-Field $form canConfirm) -and
                $handler.Posts.Count -eq $before) $name
            $r[$clinicalPath] = $nurse
            $r[$fleetPath] = $tech
            $r[$fleet] = $nodes
        }
    }
    Wait-Result (Invoke-Refresh)
    Assert-Device ($selector.Items.Count -eq 2 -and $selector.SelectedItem.Fleet -and
        !(Read-Field $form canConfirm)) 'recovered nursing lookup restores the choice without switching roles'

    foreach ($gate in '401','cancel','change login','missing fleet','fleet outage','nursing selected','ordinary console') {
        $form.Dispose()
        $form = if ($gate -eq 'ordinary console') { New-Console $tech } else { New-PrivateConsole }
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form appointments
        if ($gate -eq 'nursing selected') { $selector.SelectedIndex = 0 }
        $r[$clinicalPath] = '503'
        switch ($gate) {
            '401' { $r[$clinicalPath] = '401' }
            'cancel' { $r[$clinicalPath] = 'cancel' }
            'missing fleet' { $r[$fleetPath] = '[]' }
            'fleet outage' { $r[$fleetPath] = '503' }
            'change login' { $handler.Delay = $clinicalPath }
        }
        $work = Invoke-Refresh
        if ($gate -eq 'change login') {
            if ($work.IsCompleted -or $handler.Delay) { throw 'Expected a blocked nursing lookup' }
            $tokenField.SetValue($api,'synthetic-session-D')
            $handler.Release()
        }
        Wait-Result $work
        Assert-Device (!$selector.Items.Count -and !(Read-Field $form displayed) -and
            !(Read-Field $form canConfirm) -and $handler.Posts.Count -eq $before) "$gate prevents fleet fallback"
        $tokenField.SetValue($api,'synthetic-session-C')
        $r[$clinicalPath] = $nurse
        $r[$fleetPath] = $tech
    }

    # A broken grant may occur before or after a valid one.
    $otherId = '44444444-4444-4444-4444-444444444444'
    $otherGrant = "/api/admin/authority/appointments/$otherId"
    $other = $nurse.Replace($nurseId,$otherId)
    foreach ($first in $true,$false) {
        $r[$clinicalPath] = if ($first) { $other.TrimEnd(']') + ',' + $nurse.TrimStart('[') }
            else { $nurse.TrimEnd(']') + ',' + $other.TrimStart('[') }
        $r[$otherGrant] = if ($first) { '503' } else { '{' }
        $form.Dispose()
        $form = New-PrivateConsole
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form appointments
        Assert-Device ($selector.Items.Count -eq 2 -and $selector.Items[0].Appointment -eq [guid]$nurseId -and
            (Read-Field $form displayed).Access.Fleet -and !(Read-Field $form canConfirm)) "retain only validated nursing grant, failed first=$first"
        $selector.SelectedIndex = 0
        Assert-Device ((Read-Field $form canConfirm) -and (Read-Field $form displayed).Access.Appointment -eq [guid]$nurseId -and
            $handler.Posts.Count -eq $before) "explicit nursing choice still revalidates, failed first=$first"
    }

    # PrivateConsoleAsync throws request failures to FleetOnly, which returns false.
    # Check this boundary without ever showing the form.
    function Assert-PrivateClosed($task,[string]$name) {
        try { Wait-Result $task }
        catch [Net.Http.HttpRequestException],[Text.Json.JsonException],[InvalidOperationException],[OperationCanceledException] {
            # Expected failures are handled by FleetOnly. Any other exception fails the test.
        }
        if ($task.IsCompletedSuccessfully -and $null -ne $task.Result) {
            $task.Result.Dispose()
            throw "Unexpected private console for $name"
        }
        Assert-Device ($handler.Posts.Count -eq $before) "$name blocks private entry without POST"
    }
    $r[$otherGrant] = '401'
    Assert-PrivateClosed (Start-PrivateConsole) '401 after a verified nursing grant'
    $r[$clinicalPath] = $nurse
    foreach ($path in $clinicalPath,$grantPath,$accountPath,$fleetPath) {
        $good = $r[$path]
        $denials = if ($path -in $accountPath,$fleetPath) { '401','503','{' } else { '401' }
        foreach ($bad in $denials) {
            $r[$path] = $bad
            Assert-PrivateClosed (Start-PrivateConsole) "$bad at $path"
        }
        $r[$path] = $good
    }
    $emptyAccount = $r[$accountPath]
    $r[$accountPath] = '{"scoped":true,"appointments":[{"id":"' + $otherId + '","role":"Admin","scope":"Test"}]}'
    Assert-PrivateClosed (Start-PrivateConsole) 'existing account appointment'
    $r[$accountPath] = $emptyAccount
    $r[$fleetPath] = '[]'
    $r[$grantPath] = '503'
    Assert-PrivateClosed (Start-PrivateConsole) 'no verified authority during grant outage'
    $r[$fleetPath] = $tech
    foreach ($phase in 'cancel','change login') {
        $source = [Threading.CancellationTokenSource]::new()
        try {
            $handler.Delay = $grantPath
            $task = Start-PrivateConsole $source.Token
            if ($task.IsCompleted -or $handler.Delay) { throw 'Expected a blocked private grant' }
            if ($phase -eq 'cancel') { $source.Cancel() }
            else { $tokenField.SetValue($api,'synthetic-session-D') }
            $handler.Release()
            Assert-PrivateClosed $task "$phase during grant outage"
        } finally { $source.Dispose() }
    }
    Write-Output "$tests passed"
} finally {
    $form.Dispose()
    $http.Dispose()
}
