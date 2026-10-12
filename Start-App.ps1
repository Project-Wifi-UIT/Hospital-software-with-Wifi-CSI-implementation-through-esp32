param([switch]$UseLegacyDatabase)
$ErrorActionPreference = 'Stop'
if (-not $UseLegacyDatabase -and ($env:HOSPITAL_API_URL -or (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'api-url.local.txt')))) {
    & (Join-Path $PSScriptRoot 'Start-InternetApp.ps1')
    return
}
$project = Join-Path $PSScriptRoot 'HospitalUsers\HospitalUsers.csproj'

& dotnet build $project --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Build failed. Install the .NET 10 SDK, then retry.' }

$configLines = & ssh -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=10 khim@192.168.1.42 'cat /home/khim/.config/hospital-sql/app.env'
if ($LASTEXITCODE -ne 0) { throw 'Cannot read the Ubuntu configuration. Check the PC, network, and SSH key.' }
$passwordLine = $configLines | Where-Object { $_.StartsWith('DB_PASSWORD=') }
if (-not $passwordLine) { throw 'The application password was not found.' }

$probe = [System.Net.Sockets.TcpClient]::new()
$connected = $false
try { $probe.Connect('127.0.0.1', 11433); $connected = $true } catch {} finally { $probe.Dispose() }
if (-not $connected) {
    $sshArgs = @('-N','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes','-o','ExitOnForwardFailure=yes',
        '-o','ServerAliveInterval=30','-o','ServerAliveCountMax=3','-L','127.0.0.1:11433:127.0.0.1:1433','khim@192.168.1.42')
    $tunnel = Start-Process -FilePath 'ssh.exe' -ArgumentList $sshArgs -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 2
    if ($tunnel.HasExited) { throw 'The SSH tunnel could not start.' }
}

# The secret is held only in this process and inherited by the application.
$quotedPassword = $passwordLine.Substring(12).Replace('"', '""')
$previousConnection = $env:HOSPITAL_DB_CONNECTION
$previousApi = $env:HOSPITAL_API_URL
try {
    $env:HOSPITAL_API_URL = $null
    $env:HOSPITAL_DB_CONNECTION = 'Server=tcp:127.0.0.1,11433;Database=QuanLyNguoiDung;User ID=hospital_app;Password="' + $quotedPassword + '";Encrypt=True;TrustServerCertificate=True;Connect Timeout=5;'
    Write-Host 'Opening the application. Passwords are not printed or saved on the laptop.'
    & dotnet run --no-build --project $project
} finally {
    $env:HOSPITAL_DB_CONNECTION = $previousConnection
    $env:HOSPITAL_API_URL = $previousApi
    $configLines = $passwordLine = $quotedPassword = $null
}
