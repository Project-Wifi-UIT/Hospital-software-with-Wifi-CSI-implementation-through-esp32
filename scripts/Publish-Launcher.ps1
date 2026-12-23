# Build only the two public channels. The private client has a separate distribution path.
param(
    [string]$OutputDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/launcher/win-x64'),
    [ValidatePattern('^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$')]
    [string]$ReleaseRepository = 'Project-Wifi-UIT/Hospital-software-with-Wifi-CSI-implementation-through-esp32'
)
$ErrorActionPreference = 'Stop'
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/Launcher/HospitalLauncher/HospitalLauncher.csproj'
foreach ($audience in 'Patient','Worker') {
    $clientDirectory = Join-Path $OutputDirectory "build/$audience/client"
    & (Join-Path $PSScriptRoot 'Publish-Client.ps1') -Audience $audience -OutputDirectory $clientDirectory
    $client = Join-Path $clientDirectory 'HospitalUsers.exe'
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($client)
    $clientVersion = "$($version.FileMajorPart).$($version.FileMinorPart).$($version.FileBuildPart)"
    if ($version.ProductName -ne "Hospital $audience") { throw "Wrong $audience client" }
    $publish = Join-Path $OutputDirectory "build/$audience/launcher"
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false "-p:LauncherAudience=$audience" "-p:BundledClient=$client" "-p:ReleaseRepository=$ReleaseRepository" -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'Launcher publish failed.' }
    $launcher = Join-Path $publish 'HospitalLauncher.exe'
    $bundleJson = & $launcher --verify-bundle
    if ($LASTEXITCODE -ne 0) { throw 'Launcher bundle verification failed.' }
    $bundle = $bundleJson | ConvertFrom-Json
    if ($bundle.Audience -ne $audience -or $bundle.Version -ne $clientVersion -or
        $bundle.Sha256 -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $client).Hash) {
        throw "Invalid $audience bundle"
    }
    $asset = Join-Path $OutputDirectory "Hospital${audience}Launcher.exe"
    Copy-Item -LiteralPath $launcher -Destination $asset -Force
    Get-FileHash -Algorithm SHA256 -LiteralPath $asset
}
