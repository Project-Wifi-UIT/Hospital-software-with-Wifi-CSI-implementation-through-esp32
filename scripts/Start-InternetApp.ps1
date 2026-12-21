# Chon dia chi HTTPS, build roi mo ung dung Windows.
# Tam bo cau hinh SQL truc tiep de ung dung ket noi dung API.
param([string]$ApiUrl = '')
$ErrorActionPreference = 'Stop'
# Uu tien dia chi API tu tham so, bien moi truong, tep api-url.local.txt roi moi den mac dinh.
if (-not $ApiUrl) { $ApiUrl = $env:HOSPITAL_API_URL }
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $ApiUrl) {
    $urlFile = Join-Path $repoRoot 'api-url.local.txt'
    if (Test-Path -LiteralPath $urlFile) { $ApiUrl = (Get-Content -LiteralPath $urlFile -Raw).Trim() }
}
if (-not $ApiUrl) { $ApiUrl = 'https://api.uitenglishclub.link' }
# Chi chap nhan URL HTTPS sach, khong chua userinfo, query hay fragment.
$uri = $null
if (-not [Uri]::TryCreate($ApiUrl, [UriKind]::Absolute, [ref]$uri) -or $uri.Scheme -ne 'https' -or
    $uri.UserInfo -or $uri.Query -or $uri.Fragment) {
    throw 'Specify your HTTPS API address: .\scripts\Start-InternetApp.ps1 -ApiUrl https://your-api-address'
}
# Build ban Release, dat bien moi truong API va khoi phuc lai trang thai cu sau khi dong ung dung.
$project = Join-Path $repoRoot 'src\UI\HospitalUsers.csproj'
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
