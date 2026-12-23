$ErrorActionPreference = 'Stop'
$studio = (Resolve-Path "$PSScriptRoot/../../../src/CSI/ResearchStudio/ResearchStudio.csproj").Path
$workspace = [IO.Directory]::CreateTempSubdirectory('csi-foundation-')
try {
    $tmp = $workspace.FullName
    $project = Join-Path $tmp 'Foundation.csproj'
    $studioXml = [Security.SecurityElement]::Escape($studio)
    Copy-Item -LiteralPath "$PSScriptRoot/FoundationChecks.cs" -Destination $tmp
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$studioXml" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8
    dotnet build $project -c Release -m:1 -nr:false --source $tmp --artifacts-path "$tmp/artifacts" -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw 'Release build failed' }
    dotnet "$tmp/artifacts/bin/Foundation/release/Foundation.dll" $tmp
    if ($LASTEXITCODE) { throw 'Foundation checks failed' }
}
finally {
    if ($workspace.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $workspace.Name.StartsWith('csi-foundation-')) {
        Remove-Item -LiteralPath $workspace.FullName -Recurse -Force
    }
}
