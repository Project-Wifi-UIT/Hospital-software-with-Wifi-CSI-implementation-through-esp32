# Mo duong SSH va chay bai thu SQL cua ung dung Windows.
# Bai thu tao tai khoan; chi chay khi da chon dung moi truong thu.
$ErrorActionPreference = 'Stop'
$sshOptions = @('-o','BatchMode=yes','-o','ConnectTimeout=10','-o','StrictHostKeyChecking=yes','-o','HostKeyAlias=192.168.1.42')
$repoRoot = Split-Path -Parent $PSScriptRoot
# Build ung dung, doc mat khau DB tu may chu qua SSH voi HostKeyAlias co dinh.
& dotnet build (Join-Path $repoRoot 'UI\HospitalUsers.csproj') -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$lines = & ssh @sshOptions khim@100.125.141.13 'cat /home/khim/.config/hospital-sql/app.env'
if ($LASTEXITCODE -ne 0) { throw 'Cannot read SQL connection configuration.' }
$line = $lines | Where-Object { $_.StartsWith('DB_PASSWORD=') } | Select-Object -First 1
if (-not $line) { throw 'Missing database configuration.' }
# Mo tunnel SSH cuc bo cong 12433 -> 1433, chay --sql-test roi luon dong tunnel va xoa bien moi truong.
$tunnelArgs = @('-N') + $sshOptions + @('-o','ExitOnForwardFailure=yes','-L','127.0.0.1:12433:127.0.0.1:1433','khim@100.125.141.13')
$tunnel = Start-Process -FilePath 'ssh.exe' -ArgumentList $tunnelArgs -WindowStyle Hidden -PassThru
$previous = $env:HOSPITAL_DB_CONNECTION
try {
    Start-Sleep -Seconds 2
    if ($tunnel.HasExited) { throw 'Test tunnel did not start.' }
    $secret = $line.Substring(12).Replace('"','""')
    $env:HOSPITAL_DB_CONNECTION = 'Server=tcp:127.0.0.1,12433;Database=QuanLyNguoiDung;User ID=hospital_app;Password="' + $secret + '";Encrypt=True;TrustServerCertificate=True;Connect Timeout=5;'
    $exe = Join-Path $repoRoot 'UI\bin\Release\net10.0-windows\HospitalUsers.exe'
    Push-Location -LiteralPath $repoRoot
    try { $run = Start-Process -FilePath $exe -ArgumentList '--sql-test','test-output/sql-report' -WindowStyle Hidden -Wait -PassThru }
    finally { Pop-Location }
    Get-Content -LiteralPath (Join-Path $repoRoot 'test-output\sql-report\sql-test.txt')
    if ($run.ExitCode -ne 0) { throw 'SQL integration test failed; see sanitized log.' }
} finally {
    $env:HOSPITAL_DB_CONNECTION = $previous
    $lines = $line = $secret = $null
    if (-not $tunnel.HasExited) { Stop-Process -Id $tunnel.Id }
}
