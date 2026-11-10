param([string]$ApiUrl = '')
$ErrorActionPreference = 'Stop'
if (-not $ApiUrl) { $ApiUrl = $env:HOSPITAL_API_URL }
if (-not $ApiUrl) {
    $urlFile = Join-Path $PSScriptRoot 'api-url.local.txt'
    if (Test-Path -LiteralPath $urlFile) { $ApiUrl = (Get-Content -LiteralPath $urlFile -Raw).Trim() }
}
if (-not $ApiUrl) { $ApiUrl = 'https://api.uitenglishclub.link' }
$uri = $null
if (-not [Uri]::TryCreate($ApiUrl, [UriKind]::Absolute, [ref]$uri) -or $uri.Scheme -ne 'https' -or
    $uri.UserInfo -or $uri.Query -or $uri.Fragment) {
    throw 'Specify your HTTPS API address: .\Start-InternetApp.ps1 -ApiUrl https://your-api-address'
}
$project = Join-Path $PSScriptRoot 'HospitalUsers\HospitalUsers.csproj'
& dotnet build $project -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Build failed. Install the .NET 10 SDK, then retry.' }
$previousApi = $env:HOSPITAL_API_URL
$previousDatabase = $env:HOSPITAL_DB_CONNECTION
try {
    $env:HOSPITAL_API_URL = $ApiUrl
    $env:HOSPITAL_DB_CONNECTION = $null
    Write-Host "Connecting to hospital API: $ApiUrl"
    & dotnet run --no-build -c Release --project $project
} finally {
    $env:HOSPITAL_API_URL = $previousApi
    $env:HOSPITAL_DB_CONNECTION = $previousDatabase
}
