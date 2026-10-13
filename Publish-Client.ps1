param(
    [Parameter(Mandatory = $true)][string]$ApiUrl,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version = '0.1.0'
)
$ErrorActionPreference = 'Stop'
$endpoint = $null
if (-not [Uri]::TryCreate($ApiUrl, [UriKind]::Absolute, [ref]$endpoint) -or
    $endpoint.Scheme -ne 'https' -or $endpoint.UserInfo -or $endpoint.Query -or $endpoint.Fragment) {
    throw 'ApiUrl must be an HTTPS base URL without credentials, query or fragment.'
}
$releaseRoot = Join-Path $PSScriptRoot ('artifacts\client-' + $Version + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
$package = Join-Path $releaseRoot 'HospitalUsers-win-x64'
New-Item -ItemType Directory -Path $package -Force | Out-Null
& dotnet publish (Join-Path $PSScriptRoot 'HospitalUsers\HospitalUsers.csproj') -c Release -r win-x64 --self-contained true -p:ClientDistribution=true -p:PublishTrimmed=false -p:Version=$Version -p:DebugType=None -o $package
if ($LASTEXITCODE -ne 0) { throw 'Publish failed; no release ZIP was created.' }
@{ ApiUrl = $ApiUrl.TrimEnd('/') } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $package 'hospital-client.json') -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs\CLIENT-QUICKSTART.txt') -Destination (Join-Path $package 'README.txt')
$commit = & git -C $PSScriptRoot rev-parse HEAD
if ($LASTEXITCODE -ne 0) { $commit = 'unknown' }
$changes = & git -C $PSScriptRoot status --porcelain
@{ Version = $Version; SourceCommit = "$commit"; UncommittedChanges = [bool]$changes; BuiltAtUtc = [DateTime]::UtcNow.ToString('o'); Runtime = 'win-x64' } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $package 'release-info.json') -Encoding UTF8
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $releaseRoot ('HospitalUsers-' + $Version + '-win-x64.zip')
[System.IO.Compression.ZipFile]::CreateFromDirectory($package, $zip)
$checksum = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText($zip + '.sha256', $checksum + '  ' + [System.IO.Path]::GetFileName($zip) + [Environment]::NewLine)
Write-Host "Release ZIP: $zip"
Write-Host "SHA256: $checksum"
