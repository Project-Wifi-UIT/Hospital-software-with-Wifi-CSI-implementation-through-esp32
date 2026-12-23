#Requires -Version 7.5
# Run in a fresh pwsh -NoProfile -STA process after the Release build.
# No credentials, sockets, visible windows or physical devices.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Application]::SetUnhandledExceptionMode('ThrowException')
Add-Type -TypeDefinition @'
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public sealed class CsiClock : TimeProvider {
    public long Milliseconds;
    public override long GetTimestamp() => Milliseconds;
    public override long TimestampFrequency => 1000;
}
public sealed class CsiHandler : HttpMessageHandler {
    public Dictionary<string,string> Replies = new();
    public List<string> Calls = new();
    public string Delay;
    public int Peak, Writes, Active;
    public CancellationToken BlockedToken;
    private TaskCompletionSource<bool> gate;
    public void Release() => gate.SetResult(true);
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        var path = request.RequestUri.PathAndQuery;
        if (request.Method != HttpMethod.Get) {
            // Only explicitly stalled synthetic remaps are permitted.
            if (request.Method != HttpMethod.Post || path != "/api/admin/devices/synthetic/console/remap" ||
                Delay != path) throw new Exception("Unexpected write");
            Writes++;
        }
        var id = request.Headers.TryGetValues("X-Authority-Appointment", out var values) ? values.Single() : "";
        Calls.Add(path + "|" + id);
        Peak = Math.Max(Peak, ++Active);
        try {
            string body = Replies[path];
            if (path == Delay) {
                Delay = null;
                BlockedToken = token;
                gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await gate.Task.ConfigureAwait(false); // ignore cancellation deliberately
            }
            if (body == "offline") throw new HttpRequestException("INTERNAL_DIAGNOSTIC");
            if (int.TryParse(body, out int status)) return new HttpResponseMessage((HttpStatusCode)status);
            return new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        } finally { Active--; }
    }
}
'@
$bin = Join-Path $PSScriptRoot '../../../src/UI/bin/Release/net10.0-windows'
$ui = [Reflection.Assembly]::LoadFrom((Join-Path $bin HospitalUsers.dll))
$shared = [Reflection.Assembly]::LoadFrom((Join-Path $bin HospitalApp.Shared.dll))
$flags = [Reflection.BindingFlags]'Instance,Public,NonPublic'
$apiType = $ui.GetType('HospitalUsers.Services.HospitalApiClient', $true)
$accessType = $shared.GetType('Hospital.Csi.ConsoleAccess', $true)
$formType = $ui.GetType('HospitalUsers.Forms.CsiForm', $true)
$handler = [CsiHandler]::new()
$clock = [CsiClock]::new()
$http = [Net.Http.HttpClient]::new($handler)
$http.BaseAddress = [uri]'https://synthetic.invalid/'
$http.Timeout = [Threading.Timeout]::InfiniteTimeSpan
$api = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($apiType)
$apiType.GetField('http',$flags).SetValue($api,$http)
$clinicalPath = '/api/csi/access'
$privatePath = '/api/admin/devices/access'
$fleetPath = '/api/admin/devices/fleet'
$roomA = '/api/csi/rooms/A?summary=true&limit=20'
$roomB = '/api/csi/rooms/B?summary=true&limit=20'
$idA = '11111111-1111-1111-1111-111111111111'
$idB = '22222222-2222-2222-2222-222222222222'
$grant = '{"appointment":"' + $idA + '","role":"StaffNurse","scope":"Khoa thử nghiệm","rooms":["A","B"],"fleet":false,"manage":false}'
$technician = '{"appointment":"' + $idB + '","role":"DeviceTechnician","scope":"PRIVATE_TEST","rooms":["A","B"],"fleet":true,"manage":true}'
$history = 0..22 | ForEach-Object { '{"effectiveUtc":"2025-01-01T00:00:' + $_.ToString('00') + 'Z","state":"motion"}' }
$summary = '{"room":"A","fromUtc":"2025-01-01T00:00:00Z","untilUtc":"2025-01-01T00:10:00Z","serverUtc":"2025-01-01T00:00:22Z","history":[' + ($history -join ',') + ']}'
$second = '{"room":"B","fromUtc":"2025-01-01T00:00:00Z","untilUtc":"2025-01-01T00:01:02Z","serverUtc":"2025-01-01T00:00:22Z","history":[]}'
$nodes = '{"serverUtc":"2025-01-01T00:00:22Z","nodes":[{"device":"synthetic","room":"A","model":"test","retired":false,"uploads":0,"errors":0,"seenUtc":null,"rateHz":null,"pending":false}]}'
$r = $handler.Replies
$r[$clinicalPath] = "[$grant]"
$r[$privatePath] = "[$technician]"
$r[$fleetPath] = $nodes
$r[$roomA] = $summary
$r[$roomB] = $second
$tests = 0
function Assert-Console([bool]$ok, [string]$name) {
    if (!$ok) { throw "Failed $name" }
    $script:tests++
    Write-Output "PASS $name"
}
function Read-Field($obj, $name) {
    return ,$obj.GetType().GetField($name,$flags).GetValue($obj)
}
function Invoke-Refresh($change = $null) {
    return $formType.GetMethod('RefreshAsync',$flags).Invoke($form, (,$change))
}
function Invoke-Tick {
    Wait-Result ($formType.GetMethod('TickAsync',$flags).Invoke($form, $null))
}
function Wait-Result($task) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!$task.IsCompleted) {
        if ($watch.Elapsed.TotalSeconds -gt 5) { throw 'Offscreen continuation timed out' }
        [Windows.Forms.Application]::DoEvents()
    }
    $task.GetAwaiter().GetResult() | Out-Null
}
function New-ConsoleForm([bool]$fleetOnly) {
    $json = if ($fleetOnly) { "[$technician]" } else { "[$grant]" }
    $choices = [Text.Json.JsonSerializer]::Deserialize($json,$accessType.MakeArrayType(),[Text.Json.JsonSerializerOptions]::Web)
    $ctor = $formType.GetConstructors($flags) | Where-Object { $_.GetParameters().Count -eq 4 }
    return $ctor.Invoke(@($api,$choices,$clock,$fleetOnly))
}

$form = New-ConsoleForm $false
try {
    $selector = Read-Field $form appointments
    $refresh = Read-Field $form refresh
    Assert-Console ($form.BackColor.Name -eq 'fff4f7fa' -and $selector.Parent.BackColor.ToArgb() -eq [Drawing.Color]::White.ToArgb()) '0.9.5 canvas and appointment header'
    Assert-Console ($selector.ForeColor.Name -eq 'ff1e293b' -and $selector.Font.SizeInPoints -eq 9.75) '0.9.5 appointment typography'
    Assert-Console ($refresh.BackColor.Name -eq 'ff0f52ba' -and $refresh.FlatAppearance.MouseOverBackColor.Name -eq 'ff0b3f91' -and
        $refresh.FlatAppearance.BorderSize -eq 0 -and $refresh.Font.Bold -and $refresh.Font.SizeInPoints -eq 9.5) '0.9.5 primary action'
    $clinical = Read-Field $form clinical
    $fleet = Read-Field $form fleet
    $status = Read-Field $form status
    Assert-Console ($selector.Items.Count -eq 0) 'no cached authority labels on open'
    $handler.Delay = $roomB
    $work = Invoke-Refresh
    Assert-Console (!$work.IsCompleted -and $null -eq (Read-Field $form displayed)) 'no partial room publication'
    $clock.Milliseconds = 7000
    $handler.Release()
    Wait-Result $work
    $data = Read-Field $form displayed
    Assert-Console ($data.Rooms.Count -eq 2 -and $data.Rooms[1].History.Count -eq 0) 'empty history allowed'
    $rows = $data.Rooms[0].History
    Assert-Console ($rows.Count -eq 20 -and $rows[0].EffectiveUtc.Second -eq 22 -and $rows[19].EffectiveUtc.Second -eq 3) '20 newest only'
    Assert-Console ($handler.Calls[2] -eq "$roomA|$($idA.Replace('-',''))" -and $handler.Calls[3] -eq "$roomB|$($idA.Replace('-',''))") 'exact summary query and single authority'
    Assert-Console ($selector.Items.Count -eq 2 -and $data.Lifetime.TotalSeconds -eq 40) 'both choices and earliest room deadline'
    foreach ($width in 540,779,780,799,800,1020) {
        $form.ClientSize = [Drawing.Size]::new($width,540)
        $form.PerformLayout()
        $button = Read-Field $form refresh
        Assert-Console ($selector.Width -gt 200 -and $selector.Right -le $button.Left -and $button.Right -le $form.ClientSize.Width) "offscreen header $width px at $($form.DeviceDpi) DPI"
    }
    $handler.Delay = $roomA
    $clock.Milliseconds = 17000
    $work = $formType.GetMethod('TickAsync',$flags).Invoke($form,$null)
    Assert-Console (!$work.IsCompleted) '10 second timer refresh'
    Wait-Result (Invoke-Refresh)
    $clock.Milliseconds = 29900
    Invoke-Tick
    Assert-Console ($clinical.AccessibleDescription -like '1/2*') '29.9 seconds including transport'
    $clock.Milliseconds = 30000
    Invoke-Tick
    Assert-Console ($clinical.AccessibleDescription -like '0/2*') '30 seconds becomes stale'
    $clock.Milliseconds = 40000
    Invoke-Tick
    Assert-Console ($handler.BlockedToken.IsCancellationRequested -and (Read-Field $clinical cards).Count -eq 0 -and $status.AccessibleDescription -like '*hết*') 'shift expiry clears during blocked refresh'
    $handler.Release()
    Wait-Result $work
    Assert-Console ($null -eq (Read-Field $form displayed)) 'late expired reply ignored'
    Wait-Result (Invoke-Refresh)
    $original = (Read-Field $clinical cards)['A'].SelectButton
    Wait-Result (Invoke-Refresh)
    Assert-Console ($original -eq (Read-Field $clinical cards)['A'].SelectButton) 'identical clinical refresh retains focus target'

    $handler.Delay = $roomA
    $work = Invoke-Refresh
    $selector.SelectedIndex = 1
    $selector.SelectedIndex = 0
    $selector.SelectedIndex = 1
    Assert-Console ($original.IsDisposed -and $handler.BlockedToken.IsCancellationRequested -and $handler.Active -eq 1) 'rapid switches clear and cancel immediately'
    $handler.Release()
    Wait-Result $work
    Assert-Console ((Read-Field $form displayed).Access.Fleet -and (Read-Field $clinical cards).Count -eq 0 -and $handler.Calls[-1] -eq "$fleetPath|$($idB.Replace('-',''))") 'latest selection wins without stale rooms'
    $rotate = Read-Field (Read-Field $fleet views)['synthetic'] Rotate
    Wait-Result (Invoke-Refresh)
    Assert-Console ($rotate -eq (Read-Field (Read-Field $fleet views)['synthetic'] Rotate)) 'fleet focus target survives identical refresh'
    $data = Read-Field $form displayed
    $changeType = $formType.GetNestedType('DeviceChange','NonPublic')
    $change = $changeType.GetConstructors($flags).Where({$_.GetParameters().Count -eq 5})[0].Invoke(@($data.Access,$data.Fleet.Nodes[0],'rotate',$null,('A'*64)))
    $r[$privatePath] = "[$technician]".Replace('"manage":true','"manage":false')
    Wait-Result (Invoke-Refresh $change)
    Assert-Console ($rotate.IsDisposed -and $handler.Calls[-1] -eq "$privatePath|" -and $handler.Writes -eq 0) 'revoked management stops before write'
    $r[$privatePath] = "[$technician]"
    Wait-Result (Invoke-Refresh)
    $r[$fleetPath] = $nodes.Replace('"retired":false','"retired":true')
    Wait-Result (Invoke-Refresh $change)
    Assert-Console ($handler.Calls[-1] -like "$fleetPath|*" -and $null -eq (Read-Field $form displayed) -and !$handler.Writes) 'fresh node retirement stops write'
    $r[$fleetPath] = $nodes
    Wait-Result (Invoke-Refresh)
    $r[$privatePath] = '404'
    $handler.Delay = $clinicalPath
    $work = Invoke-Refresh
    Assert-Console ($selector.Items.Count -eq 0 -and (Read-Field $fleet views).Count -eq 0) 'private revocation clears before slow clinical lookup'
    $handler.Release()
    Wait-Result $work
    Assert-Console ($selector.Items.Count -eq 1 -and $selector.SelectedIndex -eq -1 -and $status.AccessibleDescription -notmatch 'PRIVATE_TEST|fleet|thiết bị') 'private 404 and no automatic appointment fallback'
    $selector.SelectedIndex = 0
    Wait-Result (Invoke-Refresh)
    Assert-Console ((Read-Field $form displayed).Rooms.Count -eq 2) 'clinical recovery'
    $r[$clinicalPath] = "[$grant]".Replace('["A","B"]','["A"]')
    $handler.Delay = $roomA
    $work = Invoke-Refresh
    Assert-Console ((Read-Field $clinical cards).Count -eq 0) 'narrowed scope cleared before loading'
    $handler.Release()
    Wait-Result $work
    Assert-Console ((Read-Field $form displayed).Rooms.Count -eq 1 -and $handler.Calls[-1] -like "$roomA|*") 'forbidden room omitted'
    $r[$clinicalPath] = "[$grant]".Replace('["A","B"]','[]')
    Wait-Result (Invoke-Refresh)
    Assert-Console ($status.AccessibleDescription -like 'Không có phòng*' -and $null -eq (Read-Field $form displayed)) 'empty scope'
    $r[$clinicalPath] = "[$grant]"
    foreach ($bad in @('403','offline','{',$second,$summary.Replace('00:00:22Z","state','00:00:23Z","state'),$summary.Replace('00:10:00','00:00:22'))) {
        $r[$roomA] = $summary
        Wait-Result (Invoke-Refresh)
        $r[$roomA] = $bad
        Wait-Result (Invoke-Refresh)
        Assert-Console ($null -eq (Read-Field $form displayed) -and (Read-Field $clinical cards).Count -eq 0 -and $status.AccessibleDescription -notlike '*INTERNAL*') "safe failure $($status.AccessibleDescription)"
    }
    $r[$roomA] = $summary
    $handler.Delay = $roomB
    $work = Invoke-Refresh
    $clock.Milliseconds += 40000
    $handler.Release()
    Wait-Result $work
    Assert-Console ($null -eq (Read-Field $form displayed) -and $status.AccessibleDescription -like '*hết*') 'expired in transport rejected'
    # Put the same status control in a tiny unattached viewport to force overflow
    # without creating or showing the top-level window.
    $viewport = [Windows.Forms.Panel]::new()
    try {
        $viewport.Size = [Drawing.Size]::new(110,48)
        $viewport.Controls.Add($status)
        $viewport.CreateControl()
        $r[$clinicalPath] = '403'
        Wait-Result (Invoke-Refresh)
        $scroll = Read-Field $status scrollHost
        $scroll.AutoScrollPosition = [Drawing.Point]::new(0,20)
        $before = $scroll.AutoScrollPosition.Y
        Wait-Result (Invoke-Refresh)
        Assert-Console ($before -lt 0 -and $scroll.AutoScrollPosition.Y -eq $before) 'identical denial keeps status scroll'
    } finally {
        $form.Controls.Add($status)
        $viewport.Dispose()
    }
    $r[$clinicalPath] = "[$technician]"
    Wait-Result (Invoke-Refresh)
    Assert-Console (!$selector.Items.Count -and $status.AccessibleDescription -like '*không hợp lệ*') 'wrong discovery boundary rejected'
    $form.Dispose()
    $form = New-ConsoleForm $true
    $r[$privatePath] = "[$technician]"
    $handler.Delay = $fleetPath
    $work = Invoke-Refresh
    $clock.Milliseconds += 12000
    $handler.Release()
    Wait-Result $work
    Assert-Console ($handler.Calls[-2] -eq "$privatePath|" -and (Read-Field $form displayed).Access.Fleet) 'private only discovery'
    $handler.Delay = $privatePath
    $work = Invoke-Refresh
    $clock.Milliseconds += 17900
    Invoke-Tick
    Assert-Console ($null -ne (Read-Field $form displayed)) 'fleet visible at 29.9 seconds'
    $clock.Milliseconds += 100
    Invoke-Tick
    Assert-Console ($null -eq (Read-Field $form displayed) -and (Read-Field $form appointments).Items.Count -eq 0) 'fleet expires at 30 seconds including request'
    $handler.Release()
    Wait-Result $work
    $r[$fleetPath] = $nodes.Replace('"room":"A"','"room":"forbidden"')
    Wait-Result (Invoke-Refresh)
    Assert-Console ($null -eq (Read-Field $form displayed) -and !(Read-Field $form appointments).Items.Count) 'cross-scope fleet cleared'
    $r[$fleetPath] = $nodes
    $handler.Delay = $fleetPath
    $work = Invoke-Refresh
    $clock.Milliseconds += 30000
    $handler.Release()
    Wait-Result $work
    Assert-Console ($null -eq (Read-Field $form displayed)) 'fleet expires in transit'
    $handler.Delay = $privatePath
    $work = Invoke-Refresh
    $closed = [Windows.Forms.FormClosedEventArgs]::new('UserClosing')
    $formType.GetMethod('OnFormClosed',$flags).Invoke($form,@($closed))
    $handler.Release()
    Wait-Result $work
    Assert-Console ($handler.BlockedToken.IsCancellationRequested -and $handler.Calls[-1] -eq "$privatePath|") 'close cancels discovery before reading data'
    $form.Dispose()
    $form = New-ConsoleForm $true
    $handler.Delay = $fleetPath
    $work = Invoke-Refresh
    $form.Dispose()
    $handler.Release()
    Wait-Result $work
    Assert-Console ($handler.BlockedToken.IsCancellationRequested -and $form.IsDisposed -and $null -eq (Read-Field $form displayed)) 'disposal during blocked request'
    Assert-Console ($handler.Peak -eq 1 -and !$handler.Writes -and !$handler.Active) 'serialized, no writes, no outstanding requests'
    $form.Dispose()

    $r[$clinicalPath] = "[$grant]"
    $form = New-ConsoleForm $false
    Wait-Result (Invoke-Refresh)
    $clinical = Read-Field $form clinical
    $r[$roomA] = $summary.Replace('00:10:00','00:00:23')
    $handler.Delay = $roomB
    $work = Invoke-Refresh
    $clock.Milliseconds += 999
    Invoke-Tick
    Assert-Console (!$work.IsCompleted -and (Read-Field $clinical cards).Count -eq 2) 'old rooms retained just before shortened handover'
    $clock.Milliseconds++
    Invoke-Tick
    $expired = $handler.BlockedToken.IsCancellationRequested -and !(Read-Field $clinical cards).Count -and
        $null -eq (Read-Field $form displayed) -and !(Read-Field $form appointments).Items.Count
    $clock.Milliseconds += 1000
    $handler.Release()
    Wait-Result $work
    Assert-Console $expired 'shortened deadline clears and cancels before second room returns'
    Assert-Console ($null -eq (Read-Field $form displayed) -and !(Read-Field $clinical cards).Count) 'late handover reply ignored'
    $r[$roomA] = $summary
    Wait-Result (Invoke-Refresh)
    $clock.Milliseconds += 2000
    Invoke-Tick
    Assert-Console ((Read-Field $clinical cards).Count -eq 2) 'shortened deadline cannot expire next generation'
    $form.Dispose()

    $remapPath = '/api/admin/devices/synthetic/console/remap'
    foreach ($race in 'before dispatch','rejected','expiry','switch') {
        $r[$remapPath] = if ($race -eq 'rejected') { '403' } else { '503' }
        $form = New-ConsoleForm $false
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form appointments
        $selector.SelectedIndex = 1
        Wait-Result (Invoke-Refresh)
        $data = Read-Field $form displayed
        $remap = $changeType.GetConstructors($flags).Where({$_.GetParameters().Count -eq 5})[0].Invoke(
            @($data.Access,$data.Fleet.Nodes[0],'remap','B',$null))
        $prior = $handler.Writes
        $submitted = $race -ne 'before dispatch'
        $handler.Delay = if ($submitted) { $remapPath } else { $fleetPath }
        $clock.Milliseconds += 28000
        $work = Invoke-Refresh $remap
        Assert-Console (!$work.IsCompleted -and $handler.Writes -eq ($prior + [int]$submitted)) "$race stalls at intended request"
        $notice = Read-Field $form retryNotice
        if ($race -eq 'rejected') {
            $handler.Release()
            Wait-Result $work
            Assert-Console (!$notice.Text -and $null -eq (Read-Field $form displayed)) 'definitive server refusal is not an uncertain outcome'
            $form.Dispose()
            continue
        }
        if ($race -eq 'switch') {
            $selector.SelectedIndex = 0
        } else {
            $clock.Milliseconds += 2000
            Invoke-Tick
        }
        $canceled = $handler.BlockedToken.IsCancellationRequested -and $null -eq (Read-Field $form displayed)
        $immediate = $notice.Text
        $handler.Release()
        Wait-Result $work
        Assert-Console ($canceled -and $handler.Writes -eq ($prior + [int]$submitted)) "$race cancels with no replay"
        if ($submitted) {
            Assert-Console ($immediate -like '*kiểm tra*trước khi thử lại*' -and $notice.Text -eq $immediate -and
                $notice.AccessibleName -eq $immediate -and $notice.AccessibleRole -eq 'Alert' -and
                $notice.LiveSetting -eq 'Assertive' -and $immediate -notmatch 'synthetic|PRIVATE_TEST|thiết bị|phòng|fleet|[0-9]') "$race preserves accessible scope-free verification notice"
            if ($race -eq 'switch') {
                Assert-Console ((Read-Field $form displayed).Rooms.Count -eq 2) 'new scope renders beside warning'
            }
            Wait-Result (Invoke-Refresh)
            Assert-Console ($notice.Text -eq $immediate -and $handler.Writes -eq $prior + 1) "$race warning survives refresh without replay"
            # Give the header an offscreen parent whose own visibility is true.
            $viewport = [Windows.Forms.Panel]::new()
            $header = $notice.Parent
            try {
                $viewport.Size = [Drawing.Size]::new(540,200)
                $viewport.Controls.Add($header)
                $viewport.CreateControl()
                $viewport.PerformLayout()
                Assert-Console ($notice.Visible -and $notice.Top -ge $selector.Bottom -and
                    $notice.Height -ge $notice.Font.Height -and $notice.Bottom -le $header.Height -and
                    $notice.Right -le $viewport.Width) "$race alert fits below the selector at 540 px"
            } finally {
                $form.Controls.Add($header)
                $viewport.Dispose()
            }
        } else {
            Assert-Console (!$immediate -and !$notice.Text) 'pre-dispatch cancellation shows no warning'
        }
        $form.Dispose()
    }
    Assert-Console ($handler.Peak -eq 1 -and $handler.Writes -eq 3 -and !$handler.Active) 'exactly three fake remaps, no overlapping or pending requests'
    # Exercise the real Studio composition without opening a visible window or the user profile.
    $hosted = [Reflection.Assembly]::LoadFrom((Join-Path $bin HostedStudio.dll))
    Assert-Console ($hosted.GetManifestResourceNames() -contains "LanPort.ps1") "hosted LAN repair is packaged"
    $scratch = [IO.Directory]::CreateTempSubdirectory('studio-console-')
    $store = [Activator]::CreateInstance($hosted.GetType('Csi.Research.Studio.StudioSettingsStore'), @($scratch.FullName))
    $prepare = $formType.GetMethod('PrepareStudioAsync',$flags)
    $tokenField = $apiType.GetField('token',$flags)
    $r[$privatePath] = "[$technician]"
    $r[$clinicalPath] = "[$grant]"
    $r[$fleetPath] = $nodes
    try {
        foreach ($scenario in 'anonymous','nurse','revoked','scope','expiry','logout','late','close','pair') {
            if ($scenario -eq 'pair') {
                $r[$privatePath] = "[$technician]".Replace('"A","B"','"WardA-101"')
                $pair = $nodes.Replace('"A"','"WardA-101"').Replace('synthetic','esp32s3-01')
                $node = ($pair | ConvertFrom-Json).nodes[0]
                $second = ($node | ConvertTo-Json -Compress).Replace('esp32s3-01','esp32s3-02')
                $r[$fleetPath] = $pair.Replace(']}',",$second]}")
            }
            $tokenField.SetValue($api, $(if ($scenario -ne 'anonymous') { 'synthetic-login' }))
            $form = New-ConsoleForm ($scenario -ne 'nurse')
            try {
                Wait-Result ($prepare.Invoke($form,@($store)))
                Assert-Console ($null -eq (Read-Field $form studio)) "$scenario no cached Studio entry"
                Wait-Result (Invoke-Refresh)
                if ($scenario -eq 'revoked') { $r[$privatePath] = '403' }
                if ($scenario -eq 'late') { $handler.Delay = $fleetPath }
                $start = $handler.Calls.Count
                if ($scenario -eq 'pair') {
                    $fake = [Csi.Research.Studio.StudioSession].GetConstructors($flags)[0].Invoke(
                        @([Threading.SynchronizationContext]::new(),[Csi.Research.ResearchMode]::Live,$null))
                    $formType.GetField('receiver',$flags).SetValue($form,$fake)
                    Wait-Result ($formType.GetMethod('ToggleRadioAsync',$flags).Invoke($form,@()))
                    Assert-Console ($fake.State -eq 'Stopped' -and $null -eq (Read-Field $form receiver)) 'stop drains the dashboard receiver'
                    $other = [Csi.Research.Studio.StudioSession].GetConstructors($flags)[0].Invoke(
                        @([Threading.SynchronizationContext]::new(),[Csi.Research.ResearchMode]::Live,$null))
                    $formType.GetField('receiver',$flags).SetValue($form,$other)
                }
                $open = $prepare.Invoke($form,@($store))
                if ($scenario -eq 'late') {
                    Assert-Console (!$open.IsCompleted) 'Studio waits for fresh fleet result'
                    Assert-Console (!(Read-Field $form research).Enabled) 'blocked refresh disables Studio action'
                    $tokenField.SetValue($api,'replacement-login')
                    Invoke-Tick
                    $handler.Release()
                }
                Wait-Result $open
                Assert-Console ((Read-Field $form research).Enabled) "$scenario refresh releases busy state"
                $studio = Read-Field $form studio
                if ($scenario -in 'anonymous','nurse','revoked','late') {
                    Assert-Console ($null -eq $studio) "$scenario cannot launch Studio"
                    continue
                }
                Assert-Console ($handler.Calls.Count -eq $start + 2 -and $studio.RegisteredPageIds.Count -eq 10 -and
                    $studio.CurrentPageId -eq 'overview') 'fresh engineer fleet read opens all Studio pages'
                $null = $studio.Handle
                $factory = Read-Field $studio factory
                if ($scenario -eq 'pair') {
                    Assert-Console (Read-Field $form studioHasPair) 'both assigned receivers qualify for LAN'
                    Assert-Console (!$factory.IsAvailable('Offline')) 'LAN cannot browse recordings'
                    Assert-Console ($other.State -eq 'Stopped' -and $null -eq (Read-Field $form receiver)) 'Studio handoff releases dashboard session'
                    Assert-Console (!$studio.IsLanLive) 'synthetic session cannot report live device readings'
                    # Inject the actual Studio contract. No physical receiver or camera.
                    $panel = Read-Field $form fleet
                    $meter = [Activator]::CreateInstance($ui.GetType('HospitalUsers.Forms.FleetRadio'),$flags,$null,@($clock),$null)
                    $property = $panel.GetType().GetProperty('Radio',$flags)
                    $property.SetValue($panel,$meter)
                    $cards = Read-Field $panel views
                    $one = Read-Field $cards['esp32s3-01'] Card
                    $two = Read-Field $cards['esp32s3-02'] Card
                    $session = [guid]::NewGuid()
                    $link1 = [Csi.Research.LinkSample]::new('esp32s3-02','esp32s3-01',10,$null,-42,2,50)
                    $link2 = [Csi.Research.LinkSample]::new('esp32s3-01','esp32s3-02',11,$null,-55,3,48)
                    function Add-RadioSample($seq,$links) {
                        $batch = [Collections.Immutable.ImmutableArray]::CreateRange[Csi.Research.LinkSample]([Csi.Research.LinkSample[]]$links)
                        $frame = [Csi.Research.Studio.StudioSignal]::new($session,$seq,$seq*1000000L,$batch,$null,'CSI',$null)
                        $meter.GetType().GetMethod('Add',$flags).Invoke($meter,@($frame))
                    }
                    Add-RadioSample 0 @($link1,$link2)
                    $clock.Milliseconds += 1000
                    Add-RadioSample 1 @($link1,$link2)
                    Add-RadioSample 1 @($link1,$link2)
                    $panel.UpdateFreshness([timespan]::FromSeconds(1))
                    Assert-Console ($one.Freshness.AccessibleDescription -match 'LAN · 100 gói' -and
                        $one.AccessibleDescription -match '50[.,]0 gói/s · -42[.,]0 dBm') 'first receiver counts unique batches and shows its rate'
                    Assert-Console ($two.Freshness.AccessibleDescription -match 'LAN · 96 gói' -and
                        $two.AccessibleDescription -match '48[.,]0 gói/s · -55[.,]0 dBm') 'second receiver has independent readings'
                    Wait-Result (Invoke-Refresh)
                    Assert-Console ($one.AccessibleDescription -match 'Máy chủ: 0' -and
                        $one.Freshness.AccessibleDescription -match 'LAN') 'refresh preserves live data without inventing uploads'
                    $clock.Milliseconds += 1000
                    Add-RadioSample 2 @($link2)
                    $clock.Milliseconds += 1000
                    $panel.UpdateFreshness([timespan]::FromSeconds(2))
                    Assert-Console ($one.Freshness.AccessibleDescription -notmatch 'LAN' -and
                        $one.AccessibleDescription -notmatch 'dBm' -and
                        $two.Freshness.AccessibleDescription -match 'LAN') 'silence expires each receiver independently'
                    $session = [guid]::NewGuid()
                    Add-RadioSample 0 @($link1)
                    $panel.UpdateFreshness([timespan]::FromSeconds(2))
                    Assert-Console ($one.Freshness.AccessibleDescription -match 'LAN · 50 gói' -and
                        $two.Freshness.AccessibleDescription -notmatch 'LAN') 'new session discards previous totals'
                    $r[$fleetPath] = $pair
                    Wait-Result (Invoke-Refresh)
                    Assert-Console ($studio.IsDisposed -and $null -eq (Read-Field $form studio)) 'loss of one receiver closes Studio'
                    Assert-Console ($null -eq $property.GetValue($panel)) 'losing pair clears LAN measurements'
                    continue
                }
                Assert-Console ($factory.IsAvailable('Synthetic') -and !$factory.IsAvailable('Live') -and
                    !$factory.IsAvailable('Offline')) 'hosted Studio cannot start a hardware or dataset bridge'
                Wait-Result ($prepare.Invoke($form,@($store)))
                Assert-Console ($studio -eq (Read-Field $form studio)) 'one Studio per console'
                switch ($scenario) {
                    scope { $r[$privatePath] = "[$technician]".Replace('PRIVATE_TEST','OTHER'); Wait-Result (Invoke-Refresh) }
                    expiry { $clock.Milliseconds += 30000; Invoke-Tick }
                    logout { $tokenField.SetValue($api,$null); Invoke-Tick }
                    close { $form.Dispose() }
                }
                Assert-Console ($studio.IsDisposed -and $null -eq (Read-Field $form studio)) "$scenario disposes Studio"
            } finally {
                $r[$privatePath] = "[$technician]"
                $form.Dispose()
            }
        }
    } finally { $scratch.Delete($true) }
    Write-Output "$tests passed"
} finally {
    $form.Dispose()
    $api.Dispose()
}
