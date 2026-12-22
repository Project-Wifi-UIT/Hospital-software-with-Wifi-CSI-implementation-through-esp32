# Dong goi launcher va client de tai len GitHub Release khi can.
param(
    [string]$OutputDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/launcher/win-x64'),
    [ValidatePattern('^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$')]
    [string]$ReleaseRepository = 'Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32'
)

$ErrorActionPreference = 'Stop'
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$clientDirectory = Join-Path $OutputDirectory 'client'
& (Join-Path $PSScriptRoot 'Publish-Client.ps1') -OutputDirectory $clientDirectory

$client = Join-Path $clientDirectory 'HospitalUsers.exe'
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($client)
$clientVersion = "$($version.FileMajorPart).$($version.FileMinorPart).$($version.FileBuildPart)"
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src/Launcher/HospitalLauncher/HospitalLauncher.csproj'
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false "-p:BundledClient=$client" "-p:Version=$clientVersion" "-p:ReleaseRepository=$ReleaseRepository" -o $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw 'Launcher publish failed.' }
$launcher = Join-Path $OutputDirectory 'HospitalLauncher.exe'
# Doi chieu client nhung trong launcher voi client vua dong goi.
$bundleJson = & $launcher --verify-bundle
if ($LASTEXITCODE -ne 0) { throw 'Launcher bundle verification failed.' }
$bundle = $bundleJson | ConvertFrom-Json
$clientHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $client).Hash
if ($bundle.Version -ne $clientVersion -or $bundle.Sha256 -ne $clientHash) {
    throw 'Bundled client version or SHA-256 does not match the published client.'
}
Get-FileHash -Algorithm SHA256 -LiteralPath $launcher
