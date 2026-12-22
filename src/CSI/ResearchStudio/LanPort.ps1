# Embedded in ResearchStudio. No file paths, port numbers or commands from the caller.
param([switch]$Repair)
$ErrorActionPreference = 'Stop'
$netsh = [IO.Path]::Combine([Environment]::SystemDirectory, 'netsh.exe')

function Test-AutomaticRange($lines) {
    foreach ($line in $lines) {
        # Administered exclusions have a trailing star. Never alter them.
        if ($line -match '^\s*([0-9]+)\s+([0-9]+)\s*$' -and
            [int]$Matches[1] -le 55101 -and [int]$Matches[2] -ge 55101) { return $true }
    }
    return $false
}

function Get-PortState {
    $socket = [Net.Sockets.UdpClient]::new()
    try {
        $socket.ExclusiveAddressUse = $true
        $socket.Client.Bind([Net.IPEndPoint]::new([Net.IPAddress]::Parse('192.168.1.100'), 55101))
        return 0
    } catch {
        $cause = $_.Exception.GetBaseException()
        if ($cause.SocketErrorCode -ne 'AccessDenied') { return 1 }
    } finally { $socket.Dispose() }

    $listeners = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveUdpListeners()
    if ($listeners.Port -contains 55101) { return 1 }
    $ranges = & $netsh interface ipv4 show excludedportrange protocol=udp store=active
    if ($LASTEXITCODE -eq 0 -and (Test-AutomaticRange $ranges)) { return 2 }
    return 1
}

function Add-PortExclusion {
    & $netsh interface ipv4 add excludedportrange protocol=udp startport=55101 numberofports=1 store=persistent | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Reservation failed' }
}

function Invoke-PortCheck {
    $state = Get-PortState
    if ($state -ne 2 -or !$Repair) { return $state }

    $service = Get-Service -Name WinNat
    if ($service.Status -ne 'Running') { return 1 }
    try {
        # Do not force-stop dependents or delete any existing range.
        Stop-Service -Name WinNat -ErrorAction Stop
        if ((Get-PortState) -ne 0) { return 1 }
        Add-PortExclusion
    } finally {
        try {
            Start-Service -Name WinNat -ErrorAction Stop
            if ((Get-Service -Name WinNat).Status -ne 'Running') { throw 'WinNat restart failed' }
        } catch { throw 'WinNat restart failed' }
    }
    return Get-PortState
}

if ($MyInvocation.InvocationName -ne '.') {
    try { exit (Invoke-PortCheck) } catch {
        if ($_.Exception.Message -eq 'WinNat restart failed') { exit 3 }
        exit 1
    }
}
