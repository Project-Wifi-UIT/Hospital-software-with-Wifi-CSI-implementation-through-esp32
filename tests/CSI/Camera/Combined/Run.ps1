# From the repository root: pwsh -NoProfile -File tests/CSI/Camera/Combined/Run.ps1
# The parent CameraChecks project recursively includes *.cs, including nested obj files.
# Keep the executable, generated sources and all project outputs outside that tree.
$ErrorActionPreference = 'Stop'
$studio = (Resolve-Path "$PSScriptRoot/../../../../src/CSI/ResearchStudio").Path
$work = [IO.Directory]::CreateTempSubdirectory('CsiCombined-').FullName
$original = @{}
try {
    $offline = @{
        DOTNET_CLI_HOME = $work
        DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
        DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
        DOTNET_NOLOGO = '1'
    }
    foreach ($key in $offline.Keys) {
        $original[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $offline[$key])
    }
    $project = Join-Path $work 'Combined.csproj'
    Copy-Item -LiteralPath "$PSScriptRoot/Combined.csproj.in" -Destination $project
    foreach ($name in 'Checks', 'SyntheticSession') {
        Copy-Item -LiteralPath "$PSScriptRoot/$name.cs.in" -Destination "$work/$name.cs"
    }
    dotnet build $project -c Release -m:1 -nr:false --artifacts-path "$work/out" `
        "-p:Studio=$studio" -p:NuGetAudit=false --source "$HOME/.nuget/packages" `
        "-p:RestorePackagesPath=$work/packages"
    if ($LASTEXITCODE -ne 0) { throw "Combined build failed ($LASTEXITCODE)" }
    dotnet "$work/out/bin/Combined/release/Csi.Research.CombinedCameraChecks.dll"
    if ($LASTEXITCODE -ne 0) { throw "Combined checks failed ($LASTEXITCODE)" }
}
finally {
    foreach ($key in $original.Keys) {
        [Environment]::SetEnvironmentVariable($key, $original[$key])
    }
    $target = Get-Item -LiteralPath $work
    if ($target.Parent.FullName -ne [IO.DirectoryInfo]::new([IO.Path]::GetTempPath()).FullName.TrimEnd('\', '/') -or
        $target.Name -notlike 'CsiCombined-*' -or $target.LinkType) {
        throw 'Unexpected temporary project path'
    }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
