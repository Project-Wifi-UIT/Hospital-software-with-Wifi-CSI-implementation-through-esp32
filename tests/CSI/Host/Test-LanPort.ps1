# Test only the decision logic. The test never elevates, binds, or calls a service.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../../src/CSI/ResearchStudio/LanPort.ps1" -Repair
function Assert-Result($ok, $description) {
    if (!$ok) { throw $description }
    "PASS $description"
}
Assert-Result (Test-AutomaticRange @('heading', '   55054   55153  ')) 'automatic range'
Assert-Result (Test-AutomaticRange '55101 55110') 'lower boundary'
Assert-Result (Test-AutomaticRange '55000 55101') 'upper boundary'
Assert-Result (!(Test-AutomaticRange @('55101 55101 *','55001 55100','55102 55201','bad'))) 'manual and unrelated ranges'

function Get-PortState { return $states.Dequeue() }
function Get-Service { return @{ Status = $status } }
function Stop-Service { $steps.Add('stop') }
function Start-Service { $steps.Add('start'); if ($failRestart) { throw 'restart' } }
function Add-PortExclusion { $steps.Add('reserve'); if ($failAdd) { throw 'reserve' } }
function Test-Repair($description, [int[]]$probes, $expected, $trace, $status='Running',
                     $failAdd=$false, $failRestart=$false, $Repair=$true) {
    $states = [Collections.Generic.Queue[int]]::new($probes)
    $steps = [Collections.Generic.List[string]]::new()
    try { $actual = Invoke-PortCheck } catch { $actual = $_.Exception.Message }
    Assert-Result ($actual -eq $expected -and ($steps -join ',') -eq $trace -and $states.Count -eq 0) $description
}
Test-Repair 'read-only detection' 2 2 '' -Repair $false
Test-Repair 'reservation gone before elevation' 0 0 ''
Test-Repair 'port occupied' 1 1 ''
Test-Repair 'leave stopped service alone' 2 1 '' -status Stopped
Test-Repair 'still blocked after stop' @(2,1) 1 'stop,start'
Test-Repair 'restart on reservation error' @(2,0) 'reserve' 'stop,reserve,start' -failAdd $true
Test-Repair 'restart error is not success' @(2,0) 'WinNat restart failed' 'stop,reserve,start' -failRestart $true
Test-Repair 'failed bind after restart' @(2,0,1) 1 'stop,reserve,start'
Test-Repair 'repair and recheck' @(2,0,0) 0 'stop,reserve,start'
