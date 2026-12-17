# Creates two loopback-only SQL Server instances for synthetic audit acceptance tests.
# Uses the local Windows user's DPAPI to protect development-only login credentials.
# Requires PowerShell 7, sqlcmd, and a local Linux-container Docker Desktop engine.
# Existing hospital databases and backups are outside the scope of this fixture.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Run this development fixture with PowerShell 7 on Windows.' }
if ($env:DOCKER_HOST -or $env:DOCKER_CONTEXT) { throw 'Select a local Docker Desktop context without environment overrides.' }
$endpoint = & docker context inspect --format '{{.Endpoints.docker.Host}}'
if ($LASTEXITCODE -ne 0 -or $endpoint -notmatch '^npipe:/{4}\./pipe/(docker_engine|dockerDesktopLinuxEngine)$') {
    throw 'A local Docker Desktop engine is required.'
}
$image = 'mcr.microsoft.com/mssql/server:2022-latest'
$fixtureLabel = 'hospital.audit.synthetic-v1'
$credentialDir = Join-Path $env:LOCALAPPDATA 'HospitalAuditDev/sql'
$null = New-Item -ItemType Directory -Path $credentialDir -Force

function Get-FixtureCredential([string]$file, [string]$user) {
    $path = Join-Path $credentialDir "$file.xml"
    if (-not (Test-Path -LiteralPath $path)) {
        $password = 'aA1!' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
        $credential = [pscredential]::new($user, (ConvertTo-SecureString $password -AsPlainText -Force))
        $credential | Export-Clixml -LiteralPath $path -NoClobber
    }
    $credential = Import-Clixml -LiteralPath $path
    if ($credential.UserName -cne $user) { throw "Unexpected user in $path" }
    return $credential
}

function Invoke-FixtureSql([int]$port, [pscredential]$credential, [string]$database, [string]$sql) {
    $saved = $env:SQLCMDPASSWORD
    try {
        $env:SQLCMDPASSWORD = $credential.GetNetworkCredential().Password
        # Do not echo input or print login/password SQL on failure.
        $result = $sql | & sqlcmd -I -x -S "tcp:127.0.0.1,$port" -U $credential.UserName -C -l 3 -t 60 -b -d $database -W 2>&1
        if ($LASTEXITCODE -ne 0) { throw "SQL operation failed on local port $port in $database. $($result -match '^Msg [0-9]+, Level [0-9]+' -replace 'Line [0-9]+.*','')" }
    } finally { $env:SQLCMDPASSWORD = $saved }
}

function Start-FixtureInstance([string]$name, [int]$port, [pscredential]$admin) {
    $existing = & docker ps -a --filter "name=^/${name}$" --format '{{.Names}}'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot list local Docker containers.' }
    if ($existing -ceq $name) {
        $label = & docker inspect --format '{{index .Config.Labels "hospital.audit.fixture"}}' $name
        if ($LASTEXITCODE -ne 0 -or $label -cne $fixtureLabel) { throw "Refusing to reuse unrelated container $name." }
        $null = & docker start $name
    } else {
        $saved = $env:MSSQL_SA_PASSWORD
        try {
            $env:MSSQL_SA_PASSWORD = $admin.GetNetworkCredential().Password
            $null = & docker run -d --name $name --label "hospital.audit.fixture=$fixtureLabel" --publish "127.0.0.1:${port}:1433" --volume "${name}-data:/var/opt/mssql" --env 'ACCEPT_EULA=Y' --env 'MSSQL_PID=Developer' --env 'MSSQL_MEMORY_LIMIT_MB=1024' --env MSSQL_SA_PASSWORD $image
        } finally { $env:MSSQL_SA_PASSWORD = $saved }
    }
    if ($LASTEXITCODE -ne 0) { throw "Could not start $name." }
    $binding = & docker port $name 1433/tcp
    if ($LASTEXITCODE -ne 0 -or $binding -cne "127.0.0.1:$port") { throw "Unexpected port binding for $name." }
    for ($i=0; $i -lt 30; $i++) {
        try { Invoke-FixtureSql $port $admin 'master' 'SELECT 1'; return } catch {
            $running = & docker inspect --format '{{.State.Running}}' $name
            if ($running -ne 'true' -or $i -eq 29) { throw }
            Start-Sleep -Seconds 2
        }
    }
}

function Add-FixtureDatabase([int]$port, [pscredential]$admin, [string]$database) {
    Invoke-FixtureSql $port $admin 'master' "IF DB_ID(N'$database') IS NULL CREATE DATABASE [$database];"
}

function Add-FixtureUser([int]$port, [pscredential]$admin, [string]$database, [pscredential]$credential) {
    $login = $credential.UserName
    $password = $credential.GetNetworkCredential().Password.Replace("'", "''")
    Invoke-FixtureSql $port $admin 'master' "IF SUSER_ID(N'$login') IS NULL CREATE LOGIN [$login] WITH PASSWORD=N'$password', DEFAULT_DATABASE=[$database];"
    Invoke-FixtureSql $port $admin $database "IF DATABASE_PRINCIPAL_ID(N'$login') IS NULL CREATE USER [$login] FOR LOGIN [$login];"
}

$hospitalDb = 'HospitalAuditSynthetic'
$evidenceDb = 'HospitalEvidenceDev'
$hospitalPort = 22433
$evidencePort = 22434
$hospitalAdmin = Get-FixtureCredential 'hospital-admin' 'sa'
$evidenceAdmin = Get-FixtureCredential 'evidence-admin' 'sa'
$api = Get-FixtureCredential 'hospital-writer' 'hospital_app'
$verifier = Get-FixtureCredential 'hospital-verifier' 'hospital_audit_verifier'
$evidence = Get-FixtureCredential 'evidence-writer' 'evidence_service'
$receiptPath = Join-Path $credentialDir 'receipt-local1.xml'
if (-not (Test-Path -LiteralPath $receiptPath)) {
    $key = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    [pscredential]::new('local1', (ConvertTo-SecureString $key -AsPlainText -Force)) | Export-Clixml -LiteralPath $receiptPath -NoClobber
}

Start-FixtureInstance 'hospital-audit-dev-sql' $hospitalPort $hospitalAdmin
Add-FixtureDatabase $hospitalPort $hospitalAdmin $hospitalDb
Add-FixtureUser $hospitalPort $hospitalAdmin $hospitalDb $api
Add-FixtureUser $hospitalPort $hospitalAdmin $hospitalDb $verifier
Invoke-FixtureSql $hospitalPort $hospitalAdmin $hospitalDb @'
IF OBJECT_ID('dbo.Users','U') IS NULL
    CREATE TABLE dbo.Users(UserId int IDENTITY PRIMARY KEY, TenDangNhap nvarchar(20) NOT NULL UNIQUE,
        MatKhauBam nvarchar(64) NOT NULL, Salt nvarchar(32) NOT NULL, HoTen nvarchar(50) NOT NULL,
        Email nvarchar(100), NgayTao datetime2 NOT NULL DEFAULT SYSDATETIME(), LanDangNhapCuoi datetime2);
GRANT SELECT,INSERT ON dbo.Users TO hospital_app;
GRANT UPDATE ON dbo.Users(LanDangNhapCuoi) TO hospital_app;
'@
$migrations = @('002-profile.sql','003-password-reset.sql','004-authenticator.sql','005-account-csi.sql','006-hospital-workflow.sql','007-dicom-release-audit.sql','008-scoped-account-audit.sql','009-authority-audit.sql','010-clinical-record-access-events.sql','011-rate-limit-rejection-audit.sql')
foreach ($migration in $migrations) {
    $sql = Get-Content -LiteralPath (Join-Path $PSScriptRoot $migration) -Raw
    Invoke-FixtureSql $hospitalPort $hospitalAdmin $hospitalDb ($sql.Replace('[QuanLyNguoiDung]', "[$hospitalDb]"))
}
Invoke-FixtureSql $hospitalPort $hospitalAdmin $hospitalDb 'GRANT SELECT ON dbo.ClinicalRecordAccessEvents TO hospital_audit_verifier;'
Invoke-FixtureSql $hospitalPort $verifier $hospitalDb 'SELECT TOP (0) EventId FROM dbo.ClinicalRecordAccessEvents;'

Start-FixtureInstance 'hospital-evidence-dev-sql' $evidencePort $evidenceAdmin
Add-FixtureDatabase $evidencePort $evidenceAdmin $evidenceDb
Add-FixtureUser $evidencePort $evidenceAdmin $evidenceDb $evidence
$sql = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../Audit_Evidence/HospitalEvidence/database/001-evidence.sql') -Raw
Invoke-FixtureSql $evidencePort $evidenceAdmin $evidenceDb $sql
Invoke-FixtureSql $evidencePort $evidenceAdmin $evidenceDb "IF IS_ROLEMEMBER('evidence_writer','evidence_service') <> 1 ALTER ROLE evidence_writer ADD MEMBER evidence_service;"
Invoke-FixtureSql $evidencePort $evidence $evidenceDb 'SELECT TOP (0) EventId FROM dbo.EvidenceEvents;'
Write-Output "Ready: $hospitalDb at 127.0.0.1,$hospitalPort; $evidenceDb at 127.0.0.1,$evidencePort. Current-user protected credentials: $credentialDir"
