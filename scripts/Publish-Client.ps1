# Dong goi ung dung Windows thanh ban chay duoc va in ma kiem tra tep.
# Khong tu dua ban dong goi len server hay phat hanh cho nguoi dung.
param([ValidateSet('Patient','Worker','Private')][string]$Audience = 'Private',
    [string]$OutputDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/client-download/win-x64'))
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
# Dong goi ban doc lap win-x64 mot tep duy nhat voi co ClientDistribution=true (khong nhung chuoi ket noi DB).
dotnet publish (Join-Path $repoRoot 'src/UI/HospitalUsers.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:ClientDistribution=true "-p:LauncherAudience=$Audience" -p:DebugType=None -p:DebugSymbols=false -o $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw 'Client publish failed.' }
$clientExe = Join-Path $OutputDirectory 'HospitalUsers.exe'
if (!(Test-Path -LiteralPath $clientExe)) { throw 'Published executable is missing.' }
# Tinh ma bam SHA-256 de kiem tra toan ven tep truoc khi gui cho nguoi dung thu.
Get-FileHash -Algorithm SHA256 -LiteralPath $clientExe
