#Requires -Version 7.4
# Runs only against the named synthetic database. Manual mode reads AUDIT_TEST_HOSPITAL_SQL,
# AUDIT_TEST_HOSPITAL_WRITER_SQL, AUDIT_TEST_HOSPITAL_READER_SQL, AUDIT_TEST_EVIDENCE_SQL,
# and AUDIT_TEST_HMAC from the environment. -UseProvisionedDev imports DPAPI XML credentials
# from %LOCALAPPDATA%\HospitalAuditDev\sql. No machine-wide TLS trust changes.
using namespace System.Security.Cryptography
using namespace System.Security.Cryptography.X509Certificates
[CmdletBinding()]
param([ValidateRange(1024,65535)][int]$EvidencePort = 18463, [switch]$UseProvisionedDev)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
function Get-DevConnection($name, $database, $port) {
    $cred = Import-Clixml -LiteralPath (Join-Path $credentialDir "$name.xml")
    $builder = [Data.SqlClient.SqlConnectionStringBuilder]::new()
    $builder['Data Source'] = "tcp:127.0.0.1,$port"
    $builder['Initial Catalog'] = $database
    $builder['User ID'] = $cred.UserName
    $builder['Password'] = $cred.GetNetworkCredential().Password
    $builder['Encrypt'] = $true
    $builder['TrustServerCertificate'] = $true
    $builder['Connect Timeout'] = 5
    return $builder
}

if ($UseProvisionedDev) {
    $credentialDir = Join-Path $env:LOCALAPPDATA 'HospitalAuditDev/sql'
    $hospital = Get-DevConnection 'hospital-admin' 'HospitalAuditSynthetic' 22433
    $writer = Get-DevConnection 'hospital-writer' 'HospitalAuditSynthetic' 22433
    $reader = Get-DevConnection 'hospital-verifier' 'HospitalAuditSynthetic' 22433
    $independent = Get-DevConnection 'evidence-writer' 'HospitalEvidenceDev' 22434
    $key = Import-Clixml -LiteralPath (Join-Path $credentialDir 'receipt-local1.xml')
    $hmac = $key.GetNetworkCredential().Password
} else {
    $hospital = [Data.SqlClient.SqlConnectionStringBuilder]::new($env:AUDIT_TEST_HOSPITAL_SQL)
    $writer = [Data.SqlClient.SqlConnectionStringBuilder]::new($env:AUDIT_TEST_HOSPITAL_WRITER_SQL)
    $reader = [Data.SqlClient.SqlConnectionStringBuilder]::new($env:AUDIT_TEST_HOSPITAL_READER_SQL)
    $independent = [Data.SqlClient.SqlConnectionStringBuilder]::new($env:AUDIT_TEST_EVIDENCE_SQL)
    $hmac = $env:AUDIT_TEST_HMAC
}
if ($hospital.InitialCatalog -ne 'HospitalAuditSynthetic' -or
    $hospital.DataSource -notin '.', 'localhost', '(local)', $env:COMPUTERNAME, 'tcp:127.0.0.1,22433') {
    throw 'AUDIT_TEST_HOSPITAL_SQL must point to HospitalAuditSynthetic on the local default instance or test port 22433.'
}
foreach ($credential in $writer, $reader) {
    if ($credential.InitialCatalog -ne $hospital.InitialCatalog -or $credential.DataSource -ne $hospital.DataSource) {
        throw 'Set dedicated writer and reader SQL connections for the same named local test database.'
    }
}
if ($independent.InitialCatalog -ne 'HospitalEvidenceDev' -or
    $independent.DataSource -notmatch '^(?:tcp:)?(?:localhost|127\.0\.0\.1),22434$|^\(localdb\)\\[\w-]+$') {
    throw 'AUDIT_TEST_EVIDENCE_SQL must point to the separate local HospitalEvidenceDev test instance.'
}
if (-not $hmac -or [Convert]::FromBase64String($hmac).Length -ne 32) {
    throw 'AUDIT_TEST_HMAC must contain the local test key (32 bytes, Base64).'
}

function Start-TestProgram($dll, [string[]]$arguments, [hashtable]$settings) {
    $info = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $info.WorkingDirectory = $repoRoot
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    # Isolate credentials: verifier and API processes must never inherit the HMAC key.
    $info.Environment.Clear()
    foreach ($name in 'SystemRoot','WINDIR','PATH','TEMP','TMP','USERPROFILE','APPDATA','LOCALAPPDATA','DOTNET_ROOT','COMSPEC','ProgramFiles') {
        if ($value = [Environment]::GetEnvironmentVariable($name)) { $info.Environment[$name] = $value }
    }
    foreach ($pair in $settings.GetEnumerator()) { $info.Environment[$pair.Key] = $pair.Value }
    $info.ArgumentList.Add($dll)
    foreach ($arg in $arguments) { $info.ArgumentList.Add($arg) }
    $proc = [Diagnostics.Process]::Start($info)
    [pscustomobject]@{ Process=$proc; Output=$proc.StandardOutput.ReadToEndAsync(); Errors=$proc.StandardError.ReadToEndAsync() }
}

function Finish-TestProgram($job, $expectedExit) {
    if (-not $job.Process.WaitForExit(120000)) {
        $job.Process.Kill($true)
        throw 'Test process exceeded its two-minute deadline.'
    }
    $stdout = $job.Output.GetAwaiter().GetResult()
    $stderr = $job.Errors.GetAwaiter().GetResult()
    if ($job.Process.ExitCode -ne $expectedExit) {
        throw "Test process exited with $($job.Process.ExitCode). $stderr $stdout"
    }
    return $stdout
}

function New-Leaf($subject, $usage, $issuer, $directory, $password) {
    $rsa = [RSA]::Create(2048)
    try {
        $req = [CertificateRequest]::new("CN=$subject",$rsa,[HashAlgorithmName]::SHA256,[RSASignaturePadding]::Pkcs1)
        $oids = [OidCollection]::new()
        [void]$oids.Add([Oid]::new($usage))
        $req.CertificateExtensions.Add([X509EnhancedKeyUsageExtension]::new($oids,$true))
        $req.CertificateExtensions.Add([X509KeyUsageExtension]::new([X509KeyUsageFlags]::DigitalSignature,$true))
        if ($subject -eq 'localhost') {
            $san = [SubjectAlternativeNameBuilder]::new()
            $san.AddDnsName('localhost')
            $san.AddIpAddress([Net.IPAddress]::Loopback)
            $req.CertificateExtensions.Add($san.Build())
        }
        $cert = $req.Create($issuer,[DateTimeOffset]::UtcNow.AddMinutes(-2),[DateTimeOffset]::UtcNow.AddHours(2),[RandomNumberGenerator]::GetBytes(16))
        $keyed = [RSACertificateExtensions]::CopyWithPrivateKey($cert,$rsa)
        try {
            $path = Join-Path $directory "$subject.pfx"
            [IO.File]::WriteAllBytes($path,$keyed.Export([X509ContentType]::Pfx,$password))
            return @{ Path=$path; Pin=$keyed.GetCertHashString([HashAlgorithmName]::SHA256) }
        } finally { $keyed.Dispose(); $cert.Dispose() }
    } finally { $rsa.Dispose() }
}

foreach ($project in 'Audit_Evidence/HospitalEvidence/HospitalEvidence.csproj','SmokeTest/HospitalApi.SmokeTests.csproj') {
    & dotnet build (Join-Path $repoRoot $project) -c Release
    if ($LASTEXITCODE) { throw "Build failed for $project." }
}
$evidenceDll = Join-Path $repoRoot 'Audit_Evidence/HospitalEvidence/bin/Release/net10.0/HospitalEvidence.dll'
$apiDll = Join-Path $repoRoot 'SmokeTest/bin/Release/net10.0/HospitalApi.SmokeTests.dll'
$url = "https://127.0.0.1:$EvidencePort"
$temp = [IO.Directory]::CreateTempSubdirectory('hospital-audit-tls-')
$password = [Convert]::ToBase64String([RandomNumberGenerator]::GetBytes(32))
$rootKey = [RSA]::Create(2048)
$connection = [Data.SqlClient.SqlConnection]::new($hospital.ConnectionString)
$service = $null
try {
    $request = [CertificateRequest]::new('CN=Local Audit Test CA',$rootKey,[HashAlgorithmName]::SHA256,[RSASignaturePadding]::Pkcs1)
    $request.CertificateExtensions.Add([X509BasicConstraintsExtension]::new($true,$false,0,$true))
    $request.CertificateExtensions.Add([X509KeyUsageExtension]::new([X509KeyUsageFlags]::KeyCertSign,$true))
    $issuer = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-5),[DateTimeOffset]::UtcNow.AddDays(1))
    $ca = Join-Path $temp.FullName 'ca.cer'
    [IO.File]::WriteAllBytes($ca,$issuer.Export([X509ContentType]::Cert))
    $server = New-Leaf localhost '1.3.6.1.5.5.7.3.1' $issuer $temp.FullName $password
    $client = New-Leaf HospitalApi '1.3.6.1.5.5.7.3.2' $issuer $temp.FullName $password
    $auditor = New-Leaf Auditor '1.3.6.1.5.5.7.3.2' $issuer $temp.FullName $password
    $service = Start-TestProgram $evidenceDll @() @{
        ASPNETCORE_URLS=$url; Kestrel__Certificates__Default__Path=$server.Path; Kestrel__Certificates__Default__Password=$password
        Evidence__SubmitterPins__0=$client.Pin; Evidence__AuditorPins__0=$auditor.Pin; Evidence__Sql=$independent.ConnectionString
        Evidence__ActiveKey='local1'; EVIDENCE_HMAC_local1=$hmac
        Evidence__Keys__local1__FromUtc='2020-01-01T00:00:00Z'; Evidence__Keys__local1__UntilUtc='2100-01-01T00:00:00Z'
    }
    $ready = $false
    for ($i=0; $i -lt 50 -and !$service.Process.HasExited; $i++) {
        $probe = [Net.Sockets.TcpClient]::new()
        try { $probe.Connect('127.0.0.1',$EvidencePort); $ready=$true; break }
        catch [Net.Sockets.SocketException] { Start-Sleep -Milliseconds 200 }
        finally { $probe.Dispose() }
    }
    if (!$ready -or $service.Process.HasExited) { throw 'Local evidence service did not start.' }
    # Verify that TLS, both SQL instances and the auditor's restricted login are ready
    # before timing a clinical request. This read-only probe inserts no fixture rows.
    $verifier = @{
        EVIDENCE_VERIFY_HOSPITAL_SQL=$reader.ConnectionString; EVIDENCE_VERIFY_URL=$url
        EVIDENCE_VERIFY_PFX=$auditor.Path; EVIDENCE_VERIFY_PFX_PASSWORD=$password; EVIDENCE_VERIFY_SERVER_PIN=$server.Pin
    }
    $beforeFixture = @('verify','2000-01-01T00:00:00.0000000+00:00','2000-01-01T00:00:00.0000001+00:00')
    [void](Finish-TestProgram (Start-TestProgram $evidenceDll $beforeFixture $verifier) 0)
    $cryptoTool = Join-Path $repoRoot 'artifacts/hospital-abe.exe'
    if (!(Test-Path -LiteralPath $cryptoTool -PathType Leaf)) { throw 'Build artifacts/hospital-abe.exe for the encrypted Observation acceptance test.' }
    $run = Start-TestProgram $apiDll @('--audit-live','--clinical-tool',$cryptoTool) @{
        HOSPITAL_DB_CONNECTION=$writer.ConnectionString; Audit__EvidenceUrl=$url
        Audit__CertificatePath=$client.Path; Audit__CertificatePassword=$password; Audit__TrustedCaPath=$ca
    }
    $report = Finish-TestProgram $run 0
    if ($report -notmatch '(?m)^AUDIT_LIVE_EVENT_ID=([a-fA-F0-9-]{36})\s*$') { throw "Missing live fixture event ID. $report" }
    $eventId = [Guid]$Matches[1]
    $connection.Open()
    $cmd = $connection.CreateCommand()
    $cmd.CommandText = 'SELECT RecordedAtUtc FROM dbo.ClinicalRecordAccessEvents WHERE EventId=@id AND EvidenceAcknowledged=1 AND EventId=(SELECT TOP(1) EventId FROM dbo.ClinicalRecordAccessEvents ORDER BY RecordedAtUtc DESC, EventId DESC)'
    [void]$cmd.Parameters.Add('@id',[Data.SqlDbType]::UniqueIdentifier)
    $cmd.Parameters['@id'].Value = $eventId
    $at = $cmd.ExecuteScalar()
    if ($at -isnot [DateTimeOffset]) { throw 'Expected the latest SQL event to be the acknowledged synthetic event from this run.' }
    $range = @('verify',$at.ToUniversalTime().ToString('o'),$at.ToUniversalTime().AddTicks(1).ToString('o'))
    [void](Finish-TestProgram (Start-TestProgram $evidenceDll $range $verifier) 0)
    # Delete only the verified, synthetic event generated by this invocation.
    $cmd.CommandText = 'DELETE dbo.ClinicalRecordAccessEvents WHERE EventId=@id AND EvidenceAcknowledged=1'
    if ($cmd.ExecuteNonQuery() -ne 1) { throw 'Expected one synthetic event for the deletion test.' }
    $finding = Finish-TestProgram (Start-TestProgram $evidenceDll $range $verifier) 1
    $found = $finding -split '\r?\n' | Where-Object { $_.StartsWith('{') } | ConvertFrom-Json |
        Where-Object { $_.finding -eq 'sql_copy_missing' -and $_.eventId -eq "$eventId" }
    if (!$found) { throw "Verifier did not identify the missing fixture event. $finding" }
    Write-Output $report
    Write-Output "PASS Independent auditor detected missing SQL event $eventId."
} finally {
    if ($service -and !$service.Process.HasExited) { $service.Process.Kill($true); $service.Process.WaitForExit() }
    $connection.Dispose()
    if ($issuer) { $issuer.Dispose() }
    $rootKey.Dispose()
    # The directory is newly created, and holds only these throwaway certificates.
    foreach ($file in 'ca.cer','localhost.pfx','HospitalApi.pfx','Auditor.pfx') {
        $path = Join-Path $temp.FullName $file
        if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    }
    $temp.Delete()
}
