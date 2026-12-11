# Chay bai thu giao dien voi container SQL thu da mo rieng.
# Khong tu tao container; can chuan bi bo thu truoc khi chay.
# Requires the explicitly started isolated fixture; never controls hospital-sql.
$ErrorActionPreference = 'Stop'
$sshOptions = @('-o','BatchMode=yes','-o','ConnectTimeout=10','-o','StrictHostKeyChecking=yes','-o','HostKeyAlias=192.168.1.42')
$repoRoot = Split-Path -Parent $PSScriptRoot
# Build ung dung roi kiem tra container thu co lap (run-isolated-sql-test.sh) da san sang chua.
& dotnet build (Join-Path $repoRoot 'UI\HospitalUsers.csproj') -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$state = & ssh @sshOptions khim@100.125.141.13 'cat /home/khim/hospital-sql-test/state'
if ($LASTEXITCODE -ne 0 -or $state -ne 'ready') { throw 'Start the isolated fixture first.' }
$secret = & ssh @sshOptions khim@100.125.141.13 'cat /home/khim/hospital-sql-test/password.txt'
if ($LASTEXITCODE -ne 0 -or -not $secret) { throw 'Missing fixture credentials.' }
# Mo tunnel SSH toi cong 15433 cua container thu, chay --ui-test roi don sach tunnel va mat khau tam.
$tunnelArgs = @('-N') + $sshOptions + @('-o','ExitOnForwardFailure=yes','-L','127.0.0.1:12434:127.0.0.1:15433','khim@100.125.141.13')
$tunnel = Start-Process -FilePath 'ssh.exe' -ArgumentList $tunnelArgs -WindowStyle Hidden -PassThru
$previous = $env:HOSPITAL_DB_CONNECTION
try {
    Start-Sleep -Seconds 2
    if ($tunnel.HasExited) { throw 'Fixture tunnel failed.' }
    $env:HOSPITAL_DB_CONNECTION = 'Server=tcp:127.0.0.1,12434;Database=QuanLyNguoiDung;User ID=sa;Password="' + $secret.Replace('"','""') + '";Encrypt=True;TrustServerCertificate=True;Connect Timeout=3;ConnectRetryCount=0;Pooling=False;'
    Push-Location -LiteralPath $repoRoot
    try { $run = Start-Process -FilePath (Join-Path $repoRoot 'UI\bin\Release\net10.0-windows\HospitalUsers.exe') -ArgumentList '--ui-test','test-output/ui-report' -WindowStyle Hidden -Wait -PassThru }
    finally { Pop-Location }
    Get-Content -LiteralPath (Join-Path $repoRoot 'test-output\ui-report\ui-test.txt')
    if ($run.ExitCode -ne 0) { throw 'UI integration tests failed.' }
} finally {
    $env:HOSPITAL_DB_CONNECTION = $previous
    $secret = $null
    if (-not $tunnel.HasExited) { Stop-Process -Id $tunnel.Id }
}
