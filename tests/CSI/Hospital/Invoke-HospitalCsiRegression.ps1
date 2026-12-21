#Requires -Version 7.5
# Run in a fresh pwsh -NoProfile -STA process after the Release build.
# Synthetic offline regression suite for Hospital CSI ticket 09.
# No credentials, sockets, visible windows, hardware, SQL or real records.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Application]::SetUnhandledExceptionMode('ThrowException')
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text;

public sealed class HospitalClock : TimeProvider {
    public long Milliseconds;
    public override long GetTimestamp() => Milliseconds;
    public override long TimestampFrequency => 1000;
}
public sealed class HospitalHandler : HttpMessageHandler {
    public Dictionary<string,string> Replies = new();
    public List<string> Calls = new();
    public List<string> Writes = new();
    public string Delay;
    public int Active, AllTimePeak;
    public CancellationToken Blocked;
    private TaskCompletionSource<bool> gate;
    public void Release() { gate?.SetResult(true); }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        string path = request.RequestUri.PathAndQuery;
        string method = request.Method.Method;
        string appt = request.Headers.TryGetValues("X-Authority-Appointment", out var values) ? values.Single() : "";
        string bearer = request.Headers.Authorization?.Parameter ?? "";
        Calls.Add(method + " " + path + "|" + appt + "|" + bearer);
        if (request.Method != HttpMethod.Get) Writes.Add(method + " " + path);
        Active++;
        AllTimePeak = Math.Max(AllTimePeak, Active);
        try {
            if (!Replies.TryGetValue(path, out string body)) throw new Exception("Unexpected route " + path);
            if (path == Delay) {
                Delay = null;
                Blocked = token;
                gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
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
$staticFlags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$apiType = $ui.GetType('HospitalUsers.Services.HospitalApiClient', $true)
$accessType = $shared.GetType('Hospital.Csi.ConsoleAccess', $true)
$formType = $ui.GetType('HospitalUsers.Forms.CsiForm', $true)
$navType = $ui.GetType('HospitalUsers.Forms.CsiNavigation', $true)
$handler = [HospitalHandler]::new()
$clock = [HospitalClock]::new()
$http = [Net.Http.HttpClient]::new($handler)
$http.BaseAddress = [uri]'https://synthetic.invalid/'
$http.Timeout = [Threading.Timeout]::InfiniteTimeSpan
$api = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($apiType)
$apiType.GetField('http', $flags).SetValue($api, $http)
$tokenField = $apiType.GetField('token', $flags)

$clinicAId = '11111111-1111-1111-1111-111111111111'
$clinicBId = '22222222-2222-2222-2222-222222222222'
$confirmId = '33333333-3333-3333-3333-333333333333'
$techId = '44444444-4444-4444-4444-444444444444'
$itId = '55555555-5555-5555-5555-555555555555'

function New-AccessJson([string]$Id, [string]$Role, [bool]$Fleet, [bool]$Manage,
    [string[]]$Rooms, [string]$Scope = 'Khoa A') {
    $r = ($Rooms | ForEach-Object { '"' + $_ + '"' }) -join ','
    $f = if ($Fleet) { 'true' } else { 'false' }
    $m = if ($Manage) { 'true' } else { 'false' }
    return '{"appointment":"' + $Id + '","role":"' + $Role + '","scope":"' + $Scope +
        '","rooms":[' + $r + '],"fleet":' + $f + ',"manage":' + $m + '}'
}
function New-GrantJson([string]$Id, [string]$Role, [string]$Scope = 'Khoa A',
    [string]$Powers = 'ApproveNursing, ConfirmRoomRemap', [bool]$Effective = $true) {
    $e = if ($Effective) { 'true' } else { 'false' }
    return '{"effective":' + $e + ',"grant":{"id":"' + $Id + '","role":"' + $Role +
        '","scope":"' + $Scope + '","powers":"' + $Powers + '"}}'
}

$clinicA = New-AccessJson $clinicAId 'StaffNurse' $false $false @('A','B')
$clinicB = New-AccessJson $clinicBId 'WardNurseManager' $false $false @('C') 'Khoa B'
$tech = New-AccessJson $techId 'DeviceTechnician' $true $true @('A','B') 'PRIVATE_TEST'
$itMgr = New-AccessJson $itId 'ItManager' $true $false @('A','B') 'PRIVATE_TEST'
$confirmAccess = New-AccessJson $confirmId 'WardNurseManager' $false $false @('A')

$clinicalPath = '/api/csi/access'
$fleetAccessPath = '/api/admin/devices/access'
$fleetPath = '/api/admin/devices/fleet'
$roomAPath = '/api/csi/rooms/A?summary=true&limit=20'
$roomBPath = '/api/csi/rooms/B?summary=true&limit=20'
$roomCPath = '/api/csi/rooms/C?summary=true&limit=20'
$grantA = "/api/admin/authority/appointments/$clinicAId"
$grantB = "/api/admin/authority/appointments/$clinicBId"
$grantConfirm = "/api/admin/authority/appointments/$confirmId"
$grantTech = "/api/admin/authority/appointments/$techId"
$grantIt = "/api/admin/authority/appointments/$itId"

$roomA = '{"room":"A","fromUtc":"2025-01-01T00:00:00Z","untilUtc":"2025-01-01T00:10:00Z","serverUtc":"2025-01-01T00:00:22Z","history":[{"effectiveUtc":"2025-01-01T00:00:22Z","state":"motion"},{"effectiveUtc":"2025-01-01T00:00:20Z","state":"quiet"}]}'
$roomB = '{"room":"B","fromUtc":"2025-01-01T00:00:00Z","untilUtc":"2025-01-01T00:01:02Z","serverUtc":"2025-01-01T00:00:22Z","history":[]}'
$roomC = '{"room":"C","fromUtc":"2025-01-01T00:00:00Z","untilUtc":"2025-01-01T00:10:00Z","serverUtc":"2025-01-01T00:00:22Z","history":[{"effectiveUtc":"2025-01-01T00:00:21Z","state":"quiet"}]}'
$fleetNodes = '{"serverUtc":"2025-01-01T00:00:22Z","nodes":[{"device":"esp32-synthetic-01","room":"A","model":"ESP32-S3","retired":false,"uploads":10,"errors":0,"seenUtc":null,"rateHz":null,"pending":false},{"device":"esp32-synthetic-02","room":"B","model":"ESP32-S3","retired":false,"uploads":12,"errors":1,"seenUtc":"2025-01-01T00:00:20Z","rateHz":0.0,"pending":false}]}'
$r = $handler.Replies

$tests = 0
function Assert-Hospital([bool]$ok, [string]$name) {
    if (!$ok) { throw "Failed $name" }
    $script:tests++
    Write-Output "PASS $name"
}
function Read-Field($obj, $name) {
    return ,$obj.GetType().GetField($name, $flags).GetValue($obj)
}
function Own-Visible($control) {
    $m = [Windows.Forms.Control].GetMethod('GetState', $flags)
    $enumType = $m.GetParameters()[0].ParameterType
    $state = [Enum]::ToObject($enumType, 2)
    return [bool]$m.Invoke($control, [object[]]@($state))
}
function Wait-Result($task) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!$task.IsCompleted) {
        if ($watch.Elapsed.TotalSeconds -gt 5) { throw 'Offscreen continuation timed out' }
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 5
    }
    $task.GetAwaiter().GetResult() | Out-Null
}
function Wait-Until([scriptblock]$condition, [string]$what) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (-not [bool](& $condition)) {
        if ($watch.Elapsed.TotalSeconds -gt 5) { throw "Timed out waiting for $what" }
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 5
    }
    [Windows.Forms.Application]::DoEvents()
}
function Invoke-Refresh($change = $null) {
    return $formType.GetMethod('RefreshAsync', $flags).Invoke($form, (,$change))
}
function Invoke-Tick {
    return $formType.GetMethod('TickAsync', $flags).Invoke($form, $null)
}
function New-Console([string]$json, [bool]$fleetOnly = $false) {
    $choices = [Text.Json.JsonSerializer]::Deserialize($json, $accessType.MakeArrayType(),
        [Text.Json.JsonSerializerOptions]::Web)
    $ctor = $formType.GetConstructors($flags) | Where-Object { $_.GetParameters().Count -eq 4 }
    return $ctor.Invoke(@($api, $choices, $clock, $fleetOnly))
}
function Reset-Replies {
    if ($handler.Active -ne 0) { throw "Previous request still active: $($handler.Active)" }
    $r.Clear()
    $handler.Calls.Clear()
    # Keep the non-GET ledger for the final suite-wide assertion.
    $handler.Delay = $null
    $handler.Blocked = [Threading.CancellationToken]::None
    $clock.Milliseconds = 0
    $r[$clinicalPath] = "[$clinicA]"
    $r[$fleetAccessPath] = "[$tech]"
    $r[$fleetPath] = $fleetNodes
    $r[$roomAPath] = $roomA
    $r[$roomBPath] = $roomB
    $r[$roomCPath] = $roomC
    foreach ($g in $grantA, $grantB, $grantConfirm, $grantTech, $grantIt) { $r[$g] = '404' }
}
function New-Harness {
    $state = @{ Layout = 0 }
    $owner = [Windows.Forms.Form]::new()
    $container = [Windows.Forms.Panel]::new()
    $button = [Windows.Forms.Button]::new()
    $layout = [Action]{ $state.Layout++ }.GetNewClosure()
    $navType.GetMethod('Attach', $staticFlags).Invoke($null, @($owner, $container, $button, $api, $layout))
    return @{ Owner = $owner; Container = $container; Button = $button; State = $state }
}
function Invoke-Shown($h) {
    # Match the message loop that dispatches Shown in the application.
    $previous = [Threading.SynchronizationContext]::Current
    try {
        [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Forms.WindowsFormsSynchronizationContext]::new())
        [Windows.Forms.Form].GetMethod('OnShown', $flags).Invoke($h.Owner, @([EventArgs]::Empty))
    } finally { [Threading.SynchronizationContext]::SetSynchronizationContext($previous) }
}
function Wait-DelayConsumed {
    Wait-Until { $null -eq $handler.Delay } 'request to reach the delayed route'
}
$form = $null
try {
    # ===== 1. Role matrix: discovery boundaries and independent confirmation =====
    $roleCases = @(
        @{ Id = $clinicAId; Role = 'StaffNurse'; Fleet = $false; Confirm = $false; Rooms = @('A') },
        @{ Id = '66666666-6666-6666-6666-666666666666'; Role = 'AttendingDoctor'; Fleet = $false; Confirm = $false; Rooms = @('A') },
        @{ Id = $confirmId; Role = 'WardNurseManager'; Fleet = $false; Confirm = $true; Rooms = @('A') },
        @{ Id = '77777777-7777-7777-7777-777777777777'; Role = 'DirectorOfNursing'; Fleet = $false; Confirm = $true; Rooms = @('A') },
        @{ Id = $techId; Role = 'DeviceTechnician'; Fleet = $true; Confirm = $false; Rooms = @('A','B') },
        @{ Id = '88888888-8888-8888-8888-888888888888'; Role = 'ChargeNurse'; Fleet = $false; Confirm = $false; Rooms = @('A') },
        @{ Id = '99999999-9999-9999-9999-999999999999'; Role = 'ServerAdministrator'; Fleet = $true; Confirm = $false; Rooms = @('A','B') },
        @{ Id = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'; Role = 'DatabaseAdministrator'; Fleet = $true; Confirm = $false; Rooms = @('A','B') },
        @{ Id = $itId; Role = 'ItManager'; Fleet = $true; Confirm = $false; Rooms = @('A','B') }
    )
    foreach ($case in $roleCases) {
        Reset-Replies
        $scope = if ($case.Fleet) { 'PRIVATE_TEST' } else { 'Khoa A' }
        $accessJson = New-AccessJson $case.Id $case.Role $case.Fleet ($case.Role -eq 'DeviceTechnician') $case.Rooms $scope
        $grantPath = "/api/admin/authority/appointments/$($case.Id)"
        if ($case.Fleet) {
            $r[$clinicalPath] = '[]'
            $r[$fleetAccessPath] = "[$accessJson]"
            $r[$fleetPath] = $fleetNodes
        } else {
            $r[$clinicalPath] = "[$accessJson]"
            $r[$fleetAccessPath] = '[]'
            $r[$roomAPath] = $roomA
            if ($case.Confirm) {
                $r[$grantPath] = New-GrantJson $case.Id $case.Role 'Khoa A'
            } else {
                $r[$grantPath] = '404'
            }
        }
        $form = New-Console "[$accessJson]" $false
        try {
            Wait-Result (Invoke-Refresh)
            $selector = Read-Field $form 'appointments'
            $data = Read-Field $form 'displayed'
            $can = [bool](Read-Field $form 'canConfirm')
            if ($case.Fleet -and $case.Role -ne 'DeviceTechnician') {
                Assert-Hospital ($selector.Items.Count -eq 0 -and $null -eq $data -and -not $can -and
                    -not ($handler.Calls -like "GET $fleetPath|*")) "role matrix: $($case.Role) cannot discover or request fleet"
                continue
            }
            Assert-Hospital ($selector.Items.Count -eq 1 -and $null -ne $data -and
                $data.Access.Role -eq $case.Role -and $data.Access.Fleet -eq $case.Fleet -and $data.Access.Manage -eq ($case.Role -eq 'DeviceTechnician') -and
                $can -eq $case.Confirm -and (Read-Field $form 'retryNotice').Text.Length -eq 0) "role matrix: $($case.Role) discovery, boundary and confirm=$($case.Confirm)"
        } finally { $form.Dispose(); $form = $null }
    }

    # The server returns 403 on both routes for a ClinicalLeader without another eligible grant.
    Reset-Replies
    $r[$clinicalPath] = '403'
    $r[$fleetAccessPath] = '403'
    $stale = New-AccessJson $clinicAId 'ClinicalLeader' $false $false @('A')
    $form = New-Console "[$stale]" $false
    try {
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            ($handler.Calls -join ',') -ceq "GET $clinicalPath||,GET $fleetAccessPath||") 'ClinicalLeader has no standalone CSI discovery grant'
    } finally { $form.Dispose(); $form = $null }

    # Deliberately inconsistent response, separate from the valid fleet matrix.
    Reset-Replies
    $r[$clinicalPath] = '403'
    $forged = New-AccessJson $itId 'ItManager' $true $true @('A','B') 'PRIVATE_TEST'
    $r[$fleetAccessPath] = "[$forged]"
    $form = New-Console "[$forged]" $false
    try {
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            -not ($handler.Calls -like "GET $fleetPath|*")) 'forged Manage flag cannot grant ItManager fleet access'
    } finally { $form.Dispose(); $form = $null }

    # Independent confirmation is only for non-fleet non-manage nursing grants
    # whose effective server grant carries ConfirmRoomRemap for the same scope.
    $confirmCases = @(
        @{ Name = 'DirectorOfNursing valid'; Role = 'DirectorOfNursing'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'DirectorOfNursing'); Expect = $true },
        @{ Name = 'WardNurseManager valid'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'WardNurseManager'); Expect = $true },
        @{ Name = 'StaffNurse denied'; Role = 'StaffNurse'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'StaffNurse'); Expect = $false },
        @{ Name = 'DeviceTechnician denied'; Role = 'DeviceTechnician'; Fleet = $true; Manage = $true; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'DeviceTechnician'); Expect = $false },
        @{ Name = 'manage flag denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $true; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'WardNurseManager'); Expect = $false },
        @{ Name = 'fleet flag denied'; Role = 'WardNurseManager'; Fleet = $true; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'WardNurseManager'); Expect = $false },
        @{ Name = 'empty rooms denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @(); Grant = (New-GrantJson $confirmId 'WardNurseManager'); Expect = $false },
        @{ Name = 'ineffective grant denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'WardNurseManager' 'Khoa A' 'ApproveNursing, ConfirmRoomRemap' $false); Expect = $false },
        @{ Name = 'missing confirm power denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'WardNurseManager' 'Khoa A' 'ApproveNursing'); Expect = $false },
        @{ Name = 'substring power denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'WardNurseManager' 'Khoa A' 'ConfirmRoomRemapExtra'); Expect = $false },
        @{ Name = 'grant role mismatch denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'DirectorOfNursing'); Expect = $false },
        @{ Name = 'grant scope mismatch denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $confirmId 'WardNurseManager' 'Khoa B'); Expect = $false },
        @{ Name = 'grant id mismatch denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = (New-GrantJson $clinicAId 'WardNurseManager'); Expect = $false },
        @{ Name = 'grant 404 denied'; Role = 'WardNurseManager'; Fleet = $false; Manage = $false; Rooms = @('A'); Grant = '404'; Expect = $false }
    )
    $confirmMethod = $apiType.GetMethod('CanConfirmAsync', $flags)
    foreach ($case in $confirmCases) {
        Reset-Replies
        $r[$grantConfirm] = $case.Grant
        $accessJson = New-AccessJson $confirmId $case.Role $case.Fleet $case.Manage $case.Rooms
        $access = [Text.Json.JsonSerializer]::Deserialize($accessJson, $accessType, [Text.Json.JsonSerializerOptions]::Web)
        $task = $confirmMethod.Invoke($api, @($access, [Threading.CancellationToken]::None))
        Wait-Result $task
        Assert-Hospital ([bool]$task.Result -eq [bool]$case.Expect) "confirm matrix: $($case.Name)"
    }

    # Server responses that cross the requested boundary or duplicate authority are rejected.
    Reset-Replies
    $r[$clinicalPath] = "[$tech]"
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            (Read-Field $form 'status').AccessibleDescription -like '*không hợp lệ*') 'role matrix: wrong discovery boundary rejected as invalid data'
    } finally { $form.Dispose(); $form = $null }
    Reset-Replies
    $dupFleet = $clinicA.Replace('"fleet":false', '"fleet":true')
    $r[$clinicalPath] = "[$clinicA]"
    $r[$fleetAccessPath] = "[$dupFleet]"
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            (Read-Field $form 'status').AccessibleDescription -like '*không hợp lệ*') 'role matrix: duplicate appointment across clinical and fleet rejected'
    } finally { $form.Dispose(); $form = $null }

    # A role or capability change invalidates an already mounted fleet, even with the same ID.
    foreach ($role in 'DeviceTechnician','ItManager') {
        Reset-Replies
        $r[$clinicalPath] = '[]'
        $form = New-Console "[$tech]" $true
        try {
            Wait-Result (Invoke-Refresh)
            $dashboard = Read-Field $form 'fleet'
            Assert-Hospital ((Read-Field $dashboard 'views').Count -eq 2) "fleet populated before downgrade to $role"
            $old = New-AccessJson $techId $role $true $false @('A','B') 'PRIVATE_TEST'
            $r[$fleetAccessPath] = "[$old]"
            $handler.Calls.Clear()
            Wait-Result (Invoke-Refresh)
            Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and
                (Read-Field $form 'appointments').Items.Count -eq 0 -and
                (Read-Field $dashboard 'views').Count -eq 0 -and -not ($handler.Calls -like "GET $fleetPath|*")) "no stale fleet after downgrade to $role"
        } finally { $form.Dispose(); $form = $null }
    }
    Reset-Replies
    $r[$clinicalPath] = '[]'
    $r[$fleetAccessPath] = "[$tech]"
    $form = New-Console "[$tech]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $views = Read-Field (Read-Field $form 'fleet') 'views'
        $techView = $views['esp32-synthetic-01']
        Assert-Hospital ((Own-Visible (Read-Field $techView 'Rotate')) -and
            (Own-Visible (Read-Field $techView 'Remap')) -and -not (Own-Visible (Read-Field $techView 'Assign'))) 'role matrix: DeviceTechnician receives only eligible node actions'
    } finally { $form.Dispose(); $form = $null }

    # A legacy fleet grant cannot be selected after an independent clinical refresh.
    Reset-Replies
    $r[$fleetAccessPath] = "[$itMgr,$tech]"
    $form = New-Console "[$tech]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form 'appointments'
        Assert-Hospital ($selector.Items.Count -eq 2 -and $selector.SelectedItem.Role -eq 'DeviceTechnician') 'mixed legacy discovery retains only engineer and clinical appointments'
        $r[$fleetAccessPath] = "[$itMgr]"
        $handler.Calls.Clear()
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($selector.Items.Count -eq 1 -and $selector.SelectedIndex -eq -1 -and
            $null -eq (Read-Field $form 'displayed') -and -not ($handler.Calls -like "GET $fleetPath|*")) 'losing engineer access clears fleet without switching to a nurse'
        $selector.SelectedIndex = 0
        Wait-Until { $null -ne (Read-Field $form 'displayed') } 'clinical selection after downgrade'
        Assert-Hospital (-not (Read-Field $form 'displayed').Access.Fleet -and
            -not ($handler.Calls -like "GET $fleetPath|*")) 'clinical access remains independently usable'
    } finally { $form.Dispose(); $form = $null }

    # ===== 2. Appointment selection =====
    Reset-Replies
    $r[$clinicalPath] = "[$clinicA,$clinicB]"
    $r[$fleetAccessPath] = "[$tech]"
    $allChoices = "[$clinicA,$clinicB,$tech]"
    $form = New-Console $allChoices $false
    try {
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form 'appointments'
        $data = Read-Field $form 'displayed'
        Assert-Hospital ($selector.Items.Count -eq 3 -and $selector.Items[0].Appointment -eq [guid]$clinicAId -and
            $selector.Items[1].Appointment -eq [guid]$clinicBId -and $selector.Items[2].Appointment -eq [guid]$techId -and
            $data.Access.Appointment -eq [guid]$clinicAId -and $data.Access.Fleet -eq $false) 'selection: staff categories are listed clinical first then fleet and default to first'
        Assert-Hospital (($handler.Calls | Where-Object { $_ -like "* $roomAPath|$($clinicAId.Replace('-',''))|*" }).Count -eq 1 -and
            ($handler.Calls | Where-Object { $_ -like "* $fleetPath|*" }).Count -eq 0) 'selection: only the selected clinical appointment is read'
        $clinical = Read-Field $form 'clinical'
        $oldA = (Read-Field $clinical 'cards')['A'].Card
        $oldB = (Read-Field $clinical 'cards')['B'].Card

        $selector.SelectedIndex = 1
        Wait-Until { $d = Read-Field $form 'displayed'; $null -ne $d -and $d.Access.Appointment -eq [guid]$clinicBId } 'clinical appointment switch'
        $data = Read-Field $form 'displayed'
        Assert-Hospital ($oldA.IsDisposed -and $oldB.IsDisposed -and $data.Rooms.Count -eq 1 -and
            $data.Rooms[0].Room -eq 'C' -and (Read-Field $clinical 'cards').Count -eq 1) 'selection: switching appointment clears old cards before showing the new scope'
        Assert-Hospital (($handler.Calls | Where-Object { $_ -like "* $roomCPath|$($clinicBId.Replace('-',''))|*" }).Count -eq 1 -and
            ($handler.Calls | Where-Object { $_ -like "* $roomAPath|$($clinicBId.Replace('-',''))|*" }).Count -eq 0 -and
            ($handler.Calls | Where-Object { $_ -like "* $fleetPath|*" }).Count -eq 0) 'selection: the second clinical appointment carries its own authority header'
        $selector.SelectedIndex = 2
        Wait-Until { $d = Read-Field $form 'displayed'; $null -ne $d -and $d.Access.Fleet } 'fleet appointment switch'
        Assert-Hospital ((Read-Field $clinical 'cards').Count -eq 0 -and
            (Read-Field $form 'displayed').Rooms.Count -eq 0 -and
            $handler.Calls[-1] -like "* $fleetPath|$($techId.Replace('-',''))|*") 'selection: switching from clinical to fleet clears clinical cards and reads fleet only'
        $selector.SelectedIndex = 0
        Wait-Until { $d = Read-Field $form 'displayed'; $null -ne $d -and $d.Access.Appointment -eq [guid]$clinicAId } 'clinical return switch'
        Assert-Hospital ((Read-Field (Read-Field $form 'fleet') 'views').Count -eq 0 -and
            (Read-Field $clinical 'cards').Count -eq 2 -and
            $handler.Calls[-1] -like "* $roomBPath|$($clinicAId.Replace('-',''))|*") 'selection: returning to clinical clears fleet and restores fresh rooms'
    } finally { $form.Dispose(); $form = $null }

    # ===== 3. Server-side denial =====
    Reset-Replies
    $r[$clinicalPath] = '403'
    $r[$fleetAccessPath] = '404'
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Không có quyền truy cập.' -and
            ($handler.Calls | Where-Object { $_ -like "* $roomAPath*" }).Count -eq 0) 'denial: discovery 403/404 yields a safe empty state with no room reads'
    } finally { $form.Dispose(); $form = $null }

    Reset-Replies
    $r[$clinicalPath] = "[$clinicA,$clinicB]"
    $form = New-Console "[$clinicA,$clinicB]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $clinical = Read-Field $form 'clinical'
        $card = (Read-Field $clinical 'cards')['A'].Card
        $r[$roomBPath] = '403'
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($card.IsDisposed -and (Read-Field $clinical 'cards').Count -eq 0 -and
            $null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Không có quyền truy cập.' -and
            (Read-Field $form 'appointments').Items.Count -eq 1 -and
            (Read-Field $form 'appointments').Items[0].Appointment -eq [guid]$clinicBId -and
            (Read-Field $form 'appointments').SelectedIndex -eq -1) 'denial: a denied room clears all prior cards and offers no automatic fallback'
    } finally { $form.Dispose(); $form = $null }

    # ===== 4. Expired authorization =====
    Reset-Replies
    $r[$clinicalPath] = "[$clinicA,$clinicB]"
    $r[$fleetAccessPath] = '[]'
    $form = New-Console "[$clinicA,$clinicB]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $clinical = Read-Field $form 'clinical'
        $card = (Read-Field $clinical 'cards')['A'].Card
        $r[$clinicalPath] = "[$clinicB]"
        $handler.Delay = $clinicalPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $handler.Release()
        Wait-Result $work
        Assert-Hospital ($card.IsDisposed -and (Read-Field $clinical 'cards').Count -eq 0 -and
            $null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 1 -and
            (Read-Field $form 'appointments').SelectedIndex -eq -1 -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Hãy chọn nhiệm vụ còn hiệu lực.') 'expiry: a selected appointment that disappears from discovery clears data with no fallback'
    } finally { $form.Dispose(); $form = $null }

    Reset-Replies
    $r[$clinicalPath] = "[$clinicA]"
    $r[$fleetAccessPath] = "[$tech]"
    $form = New-Console "[$clinicA,$tech]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form 'appointments'
        $selector.SelectedIndex = 1
        Wait-Until { $d = Read-Field $form 'displayed'; $null -ne $d -and $d.Access.Fleet } 'fleet selection'
        $views = Read-Field (Read-Field $form 'fleet') 'views'
        $r[$fleetAccessPath] = '404'
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($views.Count -eq 0 -and $null -eq (Read-Field $form 'displayed') -and
            $selector.Items.Count -eq 1 -and $selector.Items[0].Appointment -eq [guid]$clinicAId -and
            $selector.SelectedIndex -eq -1 -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Hãy chọn nhiệm vụ còn hiệu lực.') 'expiry: private fleet disappearance clears fleet data and keeps no cached labels'
    } finally { $form.Dispose(); $form = $null }

    # ===== 5. Shift handover =====
    # A late deadline from an abandoned selection must not clear or replace the new one.
    Reset-Replies
    $r[$clinicalPath] = "[$clinicA,$clinicB]"
    $r[$fleetAccessPath] = "[$tech]"
    $form = New-Console "[$clinicA,$clinicB,$tech]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form 'appointments'
        $clinical = Read-Field $form 'clinical'
        $oldA = (Read-Field $clinical 'cards')['A'].Card
        $r[$roomAPath] = $roomA.Replace('00:10:00', '00:00:23')
        $handler.Delay = $roomBPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $selector.SelectedIndex = 1
        Assert-Hospital ($oldA.IsDisposed -and (Read-Field $clinical 'cards').Count -eq 0) 'handover: switching during a pending refresh clears old cards immediately'
        $clock.Milliseconds = 2000
        $handler.Release()
        Wait-Result $work
        $data = Read-Field $form 'displayed'
        Assert-Hospital ($null -ne $data -and $data.Access.Appointment -eq [guid]$clinicBId -and
            $data.Rooms.Count -eq 1 -and $data.Rooms[0].Room -eq 'C' -and
            $data.Lifetime.TotalSeconds -gt 5 -and (Read-Field $clinical 'cards').Count -eq 1) 'handover: abandoned selection deadline never clears or replaces the new selection'
        $clock.Milliseconds = 7000
        Wait-Result (Invoke-Tick)
        $data = Read-Field $form 'displayed'
        Assert-Hospital ($null -ne $data -and $data.Access.Appointment -eq [guid]$clinicBId -and
            (Read-Field $clinical 'cards').Count -eq 1) 'handover: new selection stays live past the old shortened deadline'
    } finally { $form.Dispose(); $form = $null }

    # A longer deadline cannot extend the old display before complete revalidation.
    Reset-Replies
    $r[$roomAPath] = $roomA.Replace('00:10:00', '00:00:24')
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $clinical = Read-Field $form 'clinical'
        $oldA = (Read-Field $clinical 'cards')['A'].Card
        $r[$roomAPath] = $roomA
        $handler.Delay = $roomBPath
        $clock.Milliseconds = 1000
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $clock.Milliseconds = 2001
        Wait-Result (Invoke-Tick)
        Assert-Hospital ($oldA.IsDisposed -and $handler.Blocked.IsCancellationRequested -and
            $null -eq (Read-Field $form 'displayed') -and (Read-Field $clinical 'cards').Count -eq 0 -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Đã hết thời hạn hiển thị.') 'handover: a longer new deadline cannot extend old display during incomplete refresh'
        $handler.Release()
        Wait-Result $work
        Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and (Read-Field $clinical 'cards').Count -eq 0) 'handover: cancelled refresh reply after old deadline is ignored'
    } finally { $form.Dispose(); $form = $null }

    # ===== 6. Missing telemetry =====
    Reset-Replies
    $r[$clinicalPath] = "[$(New-AccessJson $clinicAId 'StaffNurse' $false $false @('B'))]"
    $form = New-Console "[$(New-AccessJson $clinicAId 'StaffNurse' $false $false @('B'))]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $clinical = Read-Field $form 'clinical'
        $card = (Read-Field $clinical 'cards')['B'].Card
        Assert-Hospital ($null -ne (Read-Field $form 'displayed') -and
            $card.Freshness.AccessibleDescription -eq 'Chưa có dữ liệu' -and
            $clinical.AccessibleDescription -like '0/1 phòng*') 'telemetry: clinical room with empty history shows a neutral missing state, not live'
    } finally { $form.Dispose(); $form = $null }

    Reset-Replies
    $r[$clinicalPath] = '[]'
    $r[$fleetAccessPath] = "[$tech]"
    $form = New-Console "[$tech]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $fleet = Read-Field $form 'fleet'
        $views = Read-Field $fleet 'views'
        $cardMissing = (Read-Field $views['esp32-synthetic-01'] 'Card')
        $cardLive = (Read-Field $views['esp32-synthetic-02'] 'Card')
        Assert-Hospital ($views.Count -eq 2 -and
            $cardMissing.Freshness.AccessibleDescription -eq 'Chưa có dữ liệu' -and
            $cardLive.Freshness.AccessibleDescription -like 'Đang đồng bộ*' -and
            (Read-Field $fleet 'fleetFreshness').AccessibleDescription -like 'Cập nhật một phần*1/2*') 'telemetry: fleet node without seen/rate shows missing state alongside a live node'
    } finally { $form.Dispose(); $form = $null }

    Reset-Replies
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $clinical = Read-Field $form 'clinical'
        $old = (Read-Field $clinical 'cards')['A'].Card
        $r[$roomAPath] = '{"room":"A","fromUtc":"2025-01-01T00:00:00Z","untilUtc":"2025-01-01T00:10:00Z","serverUtc":"2025-01-01T00:00:22Z","history":null}'
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($old.IsDisposed -and (Read-Field $clinical 'cards').Count -eq 0 -and
            $null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Dữ liệu không hợp lệ.') 'telemetry: null history is rejected as malformed data and clears prior cards'
    } finally { $form.Dispose(); $form = $null }

    # ===== 7. Error handling and mixed role discovery in navigation =====
    $harnesses = [System.Collections.Generic.List[object]]::new()
    try {
        Reset-Replies
        $h = New-Harness
        $harnesses.Add($h)
        Invoke-Shown $h
        Wait-Until { $h.State.Layout -ge 1 } 'navigation discovery layout'
        Assert-Hospital ($h.Button.Visible -and $h.Container.Controls.Contains($h.Button) -and
            ($handler.Calls | Where-Object { $_ -like "* $clinicalPath|*" }).Count -eq 1 -and
            ($handler.Calls | Where-Object { $_ -like "* $fleetAccessPath|*" }).Count -eq 1) 'error: mixed clinical and fleet discovery shows the CSI entry point'
        Assert-Hospital ($handler.Calls.IndexOf('GET ' + $clinicalPath + '||') -lt $handler.Calls.IndexOf('GET ' + $fleetAccessPath + '||')) 'error: attached discovery reads clinical before fleet'
        $h.Owner.Dispose()

        foreach ($variant in @(
            @{ Name = 'legacy manager entry denied'; Clinical = '403'; Fleet = "[$itMgr]"; Visible = $false },
            @{ Name = 'manager does not suppress clinical access'; Clinical = "[$clinicA]"; Fleet = "[$itMgr]"; Visible = $true },
            @{ Name = 'clinical 403 keeps fleet entry'; Clinical = '403'; Fleet = "[$tech]"; Visible = $true },
            @{ Name = 'fleet 404 keeps clinical entry'; Clinical = "[$clinicA]"; Fleet = '404'; Visible = $true },
            @{ Name = 'both denied hides entry'; Clinical = '403'; Fleet = '404'; Visible = $false },
            @{ Name = 'clinical 503 hides entry'; Clinical = '503'; Fleet = "[$tech]"; Visible = $false },
            @{ Name = 'fleet 503 hides entry'; Clinical = "[$clinicA]"; Fleet = '503'; Visible = $false },
            @{ Name = 'clinical malformed hides entry'; Clinical = '{'; Fleet = "[$tech]"; Visible = $false },
            @{ Name = 'fleet malformed hides entry'; Clinical = "[$clinicA]"; Fleet = '{'; Visible = $false }
        )) {
            Reset-Replies
            $r[$clinicalPath] = $variant.Clinical
            $r[$fleetAccessPath] = $variant.Fleet
            $h = New-Harness
            $harnesses.Add($h)
            Invoke-Shown $h
            Wait-Until { $h.State.Layout -ge 1 } 'navigation outage layout'
            if ($variant.Name -eq 'clinical 403 keeps fleet entry') {
                Assert-Hospital ($h.Button.Text -ceq 'Thiết bị ESP32') 'engineer-only navigation label'
            }
            Assert-Hospital ([bool]$h.Button.Visible -eq [bool]$variant.Visible) "error: $($variant.Name)"
            $h.Owner.Dispose()
        }

        # Never combine responses from different logins, even when the old entry was visible.
        foreach ($blockedPath in $clinicalPath, $fleetAccessPath) {
            Reset-Replies
            $tokenField.SetValue($api, 'synthetic-login-A')
            $h = New-Harness
            $harnesses.Add($h)
            Invoke-Shown $h
            Wait-Until { $h.State.Layout -eq 1 } 'initial login discovery'
            Assert-Hospital $h.Button.Visible "navigation: authorized before blocking $blockedPath"

            Reset-Replies
            $handler.Delay = $blockedPath
            Invoke-Shown $h
            Wait-DelayConsumed
            $tokenField.SetValue($api, 'synthetic-login-B')
            $handler.Release()
            Wait-Until { $h.State.Layout -eq 2 } 'discarding stale navigation discovery'
            $expectedCalls = if ($blockedPath -eq $clinicalPath) { 1 } else { 2 }
            Assert-Hospital (-not $h.Button.Visible -and $handler.Calls.Count -eq $expectedCalls -and
                @($handler.Calls | Where-Object { $_ -notlike '*|synthetic-login-A' }).Count -eq 0) "navigation: discard changed login at $blockedPath"
            Reset-Replies
            Invoke-Shown $h
            Wait-Until { $h.State.Layout -eq 3 } 'fresh login discovery'
            Assert-Hospital ($h.Button.Visible -and $handler.Calls.Count -eq 2 -and
                @($handler.Calls | Where-Object { $_ -notlike '*|synthetic-login-B' }).Count -eq 0) 'navigation: fresh discovery uses the new login only'
            # A login can change after discovery, before the next periodic refresh.
            $tokenField.SetValue($api, 'synthetic-login-C')
            $h.Owner.StartPosition = 'Manual'
            $h.Owner.Location = [Drawing.Point]::new(-32000, -32000)
            $guard = [Windows.Forms.Timer]::new()
            $guard.Interval = 50
            $guard.add_Tick({
                foreach ($open in @([Windows.Forms.Application]::OpenForms)) {
                    if ($open.GetType().Name -eq 'CsiForm') { $open.Close() }
                }
            })
            try {
                $guard.Start()
                $h.Button.PerformClick()
                Assert-Hospital (-not $h.Button.Visible -and $handler.Calls.Count -eq 2 -and
                    $h.State.Layout -eq 4) 'navigation: stale click hides entry without opening or requesting data'
            } finally { $guard.Dispose() }
            $h.Owner.Dispose()
            $tokenField.SetValue($api, $null)
        }


        # Owner disposal cancels a blocked discovery without touching fleet or showing the entry point.
        Reset-Replies
        $handler.Delay = $clinicalPath
        $h = New-Harness
        $harnesses.Add($h)
        Invoke-Shown $h
        Wait-DelayConsumed
        $h.Owner.Dispose()
        Assert-Hospital ($handler.Blocked.IsCancellationRequested) 'disposal: owner disposal cancels blocked navigation discovery'
        $handler.Release()
        Wait-Until { $handler.Active -eq 0 } 'navigation cancellation to settle'
        Assert-Hospital ($h.State.Layout -eq 0 -and $h.Owner.IsDisposed -and
            ($handler.Calls | Where-Object { $_ -like "* $fleetAccessPath*" }).Count -eq 0) 'disposal: cancelled navigation discovery issues no fleet request or layout'
    } finally {
        foreach ($h in $harnesses) { $h.Owner.Dispose() }
    }

    Assert-Hospital ($harnesses.TrueForAll([Predicate[object]]{param($item) $item.Owner.IsDisposed})) 'navigation owners tolerate repeated disposal'

    $appointment = $clinicAId.Replace('-', '')
    $discovery = "GET $clinicalPath||synthetic-login-A"
    $cycle = @($discovery, "GET $fleetAccessPath||synthetic-login-A",
        "GET $roomAPath|$appointment|synthetic-login-A", "GET $roomBPath|$appointment|synthetic-login-A")
    function Assert-Calls([string[]]$expected, [string]$case) {
        [Windows.Forms.Application]::DoEvents()
        Assert-Hospital (($handler.Calls -join "`n") -ceq ($expected -join "`n")) "exact requests and bearer for $case"
    }
    # ===== 8. Unauthorized data isolation and stale login during blocked requests =====
    Reset-Replies
    $tokenField.SetValue($api, 'synthetic-login-A')
    $form = New-Console "[$clinicA]" $false
    try {
        $handler.Delay = $clinicalPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $tokenField.SetValue($api, 'synthetic-login-B')
        $handler.Release()
        Wait-Result $work
        Assert-Hospital ($null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Phiên đăng nhập đã thay đổi. Hãy mở lại bảng CSI.' -and
            ($handler.Calls | Where-Object { $_ -like "* $roomAPath*" }).Count -eq 0) 'isolation: stale login during blocked discovery rejects the old-token result'
        Assert-Calls @($discovery) 'isolation: stale login during blocked discovery rejects the old-token result'
        $tokenField.SetValue($api, 'synthetic-login-A')
        Wait-Result (Invoke-Refresh)
        $data = Read-Field $form 'displayed'
        Assert-Hospital ($null -ne $data -and $data.Access.Appointment -eq [guid]$clinicAId -and
            $data.Rooms.Count -eq 2) 'isolation: returning to the original login requires fresh discovery'
        Assert-Calls (@($discovery) + $cycle) 'isolation: returning to the original login requires fresh discovery'
    } finally { $form.Dispose(); $form = $null; $tokenField.SetValue($api, $null) }

    Reset-Replies
    $tokenField.SetValue($api, 'synthetic-login-A')
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $clinical = Read-Field $form 'clinical'
        $old = (Read-Field $clinical 'cards')['A'].Card
        $handler.Delay = $roomBPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $tokenField.SetValue($api, 'synthetic-login-B')
        $handler.Release()
        Wait-Result $work
        Assert-Hospital ($old.IsDisposed -and (Read-Field $clinical 'cards').Count -eq 0 -and
            $null -eq (Read-Field $form 'displayed') -and
            (Read-Field $form 'appointments').Items.Count -eq 0 -and
            (Read-Field $form 'status').AccessibleDescription -eq 'Phiên đăng nhập đã thay đổi. Hãy mở lại bảng CSI.') 'isolation: stale login during a blocked room read clears prior data and binds nothing'
        Assert-Calls ($cycle + $cycle) 'isolation: stale login during a blocked room read clears prior data and binds nothing'
        $tokenField.SetValue($api, 'synthetic-login-A')
        Wait-Result (Invoke-Refresh)
        Assert-Hospital ($null -ne (Read-Field $form 'displayed') -and
            (Read-Field $clinical 'cards').Count -eq 2) 'isolation: fresh original-login refresh recovers without replaying the blocked read'
        Assert-Calls ($cycle + $cycle + $cycle) 'isolation: fresh original-login refresh recovers without replaying the blocked read'
    } finally { $form.Dispose(); $form = $null; $tokenField.SetValue($api, $null) }

    # ===== 9. Form disposal =====
    Reset-Replies
    $form = New-Console "[$clinicA]" $false
    try {
        $timer = Read-Field $form 'timer'
        $handler.Delay = $clinicalPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $form.Dispose()
        Assert-Hospital ($handler.Blocked.IsCancellationRequested) 'disposal: disposal cancels blocked discovery'
        $handler.Release()
        Wait-Result $work
        Assert-Hospital ($form.IsDisposed -and $null -eq (Read-Field $form 'displayed') -and
            -not $timer.Enabled -and ($handler.Calls | Where-Object { $_ -like "* $roomAPath*" }).Count -eq 0) 'disposal: disposed form ignores late discovery and reads no room'
    } finally { if (-not $form.IsDisposed) { $form.Dispose() }; $form = $null }

    Reset-Replies
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $clinical = Read-Field $form 'clinical'
        $old = (Read-Field $clinical 'cards')['A'].Card
        $handler.Delay = $roomBPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $form.Dispose()
        Assert-Hospital ($handler.Blocked.IsCancellationRequested) 'disposal: disposal cancels blocked room read'
        $handler.Release()
        Wait-Result $work
        Assert-Hospital ($old.IsDisposed -and $clinical.IsDisposed -and
            $null -eq (Read-Field $form 'displayed')) 'disposal: disposed form ignores late room reply'
        $calls = $handler.Calls.Count
        Wait-Result (Invoke-Tick)
        Assert-Hospital ($handler.Calls.Count -eq $calls) 'disposal: tick after disposal issues no request'
    } finally { if (-not $form.IsDisposed) { $form.Dispose() }; $form = $null }

    Reset-Replies
    $r[$clinicalPath] = '[]'
    $r[$fleetAccessPath] = "[$tech]"
    $form = New-Console "[$tech]" $false
    $prompt = $null
    try {
        Wait-Result (Invoke-Refresh)
        $data = Read-Field $form 'displayed'
        $node = $data.Fleet.Nodes[0]
        $dialogType = $formType.GetNestedType('DeviceDialog', 'NonPublic')
        $ctor = $dialogType.GetConstructors($flags) | Where-Object { $_.GetParameters().Count -eq 4 } | Select-Object -First 1
        $prompt = $ctor.Invoke(@($data.Access, $node, 'rotate', $form.Font))
        $prompt.StartPosition = 'Manual'
        $formType.GetField('dialog', $flags).SetValue($form, $prompt)
        $form.Dispose()
        Assert-Hospital ($prompt.IsDisposed -and $handler.Writes.Count -eq 0) 'disposal: disposing the form closes an open action dialog without dispatch'
    } finally {
        if ($null -ne $prompt -and -not $prompt.IsDisposed) { $prompt.Dispose() }
        if (-not $form.IsDisposed) { $form.Dispose() }
        $form = $null
    }

    # ===== 10. Refresh cancellation =====
    Reset-Replies
    $form = New-Console "[$clinicA]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $handler.Delay = $roomBPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $calls = $handler.Calls.Count
        $second = Invoke-Refresh
        Assert-Hospital ($second.IsCompleted -and $handler.Calls.Count -eq $calls) 'cancellation: manual refresh during an active request starts no second request'
        $handler.Release()
        Wait-Result $work
        Assert-Hospital (($handler.Calls | Where-Object { $_ -like "* $roomAPath|*" }).Count -eq 2 -and
            (Read-Field $form 'displayed').Rooms.Count -eq 2) 'cancellation: active refresh completes once with no duplicate read'
        Wait-Result (Invoke-Refresh)
        Assert-Hospital (($handler.Calls | Where-Object { $_ -like "* $roomAPath|*" }).Count -eq 3) 'cancellation: refresh works again after the active request settles'
    } finally { $form.Dispose(); $form = $null }

    Reset-Replies
    $r[$clinicalPath] = "[$clinicA,$clinicB]"
    $r[$fleetAccessPath] = "[$tech]"
    $form = New-Console "[$clinicA,$clinicB,$tech]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form 'appointments'
        $clinical = Read-Field $form 'clinical'
        $oldA = (Read-Field $clinical 'cards')['A'].Card
        $handler.Delay = $roomBPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $selector.SelectedIndex = 1
        $selector.SelectedIndex = 2
        $calls = $handler.Calls.Count
        $handler.Release()
        Wait-Result $work
        $data = Read-Field $form 'displayed'
        $newCalls = @()
        for ($i = $calls; $i -lt $handler.Calls.Count; $i++) { $newCalls += $handler.Calls[$i] }
        Assert-Hospital ($oldA.IsDisposed -and $null -ne $data -and $data.Access.Fleet -and
            $data.Access.Appointment -eq [guid]$techId -and
            (Read-Field $clinical 'cards').Count -eq 0) 'cancellation: rapid selection changes settle on the latest appointment only'
        $newRoomCalls = @($newCalls | Where-Object { $_ -like '* /api/csi/rooms/*' })
        Assert-Hospital ($newCalls.Count -eq 3 -and $newCalls[0] -like "* $fleetAccessPath|*" -and
            $newCalls[1] -like "* $clinicalPath|*" -and
            $newCalls[2] -like "* $fleetPath|$($techId.Replace('-',''))|*" -and $newRoomCalls.Count -eq 0) 'cancellation: intermediate selections are coalesced into one latest-generation refresh'
    } finally { $form.Dispose(); $form = $null }

    Reset-Replies
    $r[$clinicalPath] = "[$clinicA,$clinicB]"
    $r[$fleetAccessPath] = "[$tech]"
    $form = New-Console "[$clinicA,$clinicB,$tech]" $false
    try {
        Wait-Result (Invoke-Refresh)
        $selector = Read-Field $form 'appointments'
        $handler.Delay = $roomBPath
        $work = Invoke-Refresh
        Wait-DelayConsumed
        $selector.SelectedIndex = 2
        $form.Dispose()
        $calls = $handler.Calls.Count
        $handler.Release()
        Wait-Result $work
        $extra = @()
        for ($i = $calls; $i -lt $handler.Calls.Count; $i++) { $extra += $handler.Calls[$i] }
        Assert-Hospital ($handler.Blocked.IsCancellationRequested -and $form.IsDisposed -and $extra.Count -eq 0 -and
            ($handler.Calls | Where-Object { $_ -like "* $fleetPath|*" }).Count -eq 0) 'cancellation: close during a blocked refresh cancels queued selection without replay'
    } finally { if (-not $form.IsDisposed) { $form.Dispose() }; $form = $null }

    # ===== 11. Offscreen header sizes and suite-wide invariants =====
    Reset-Replies
    $form = New-Console "[$clinicA]" $false
    try {
        $form.CreateControl()
        $selector = Read-Field $form 'appointments'
        $button = Read-Field $form 'refresh'
        $sizes = @()
        foreach ($width in 540, 779, 780, 799, 800, 1020) {
            $form.ClientSize = [Drawing.Size]::new($width, 540)
            $form.PerformLayout()
            $achieved = $form.ClientSize
            $sizes += "$($achieved.Width)x$($achieved.Height)"
            Assert-Hospital ($selector.Width -gt 200 -and $selector.Right -le $button.Left -and
                $button.Right -le $achieved.Width) "layout: header usable at achieved $($achieved.Width)x$($achieved.Height) px at $($form.DeviceDpi) DPI"
        }
        $work = [Windows.Forms.Screen]::FromControl($form).WorkingArea
        Write-Output "EVIDENCE DeviceDpi=$($form.DeviceDpi) WorkingArea=$($work.Width)x$($work.Height) requested=540/779/780/799/800/1020 achieved=$($sizes -join ',')"
    } finally { $form.Dispose(); $form = $null }

    Assert-Hospital ($handler.Writes.Count -eq 0) 'invariant: all hospital regression flows issued GET only (no mutation or replay)'
    Assert-Hospital ($handler.AllTimePeak -eq 1) 'invariant: at most one synthetic HTTP request was in flight across the suite'
    Assert-Hospital ($handler.Active -eq 0) 'invariant: no outstanding synthetic request remains'
    Write-Output "$tests passed"
} finally {
    if ($form) { $form.Dispose() }
}
