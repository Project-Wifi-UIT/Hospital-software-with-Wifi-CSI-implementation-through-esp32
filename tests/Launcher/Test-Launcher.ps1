# Run in a fresh PowerShell 7.6+ process after scripts/Publish-Launcher.ps1.
# No installation, network requests, shortcut creation or sign-in.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$assembly = Join-Path $root 'src/Launcher/HospitalLauncher/bin/Release/net10.0-windows/win-x64/HospitalLauncher.dll'
$policy = [Reflection.Assembly]::LoadFrom($assembly).GetType('LauncherPolicy', $true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$select = $policy.GetMethod('SelectAsset', $flags)
$matchesFile = $policy.GetMethod('Matches', $flags)
$releaseType = $policy.Assembly.GetType('Release', $true)
$assetType = $policy.Assembly.GetType('Asset', $true)
$upgrade = $policy.GetMethod('IsUpgrade', $flags)
$script:checks = 0
function Assert-Launcher([bool]$condition, [string]$description) {
    if (!$condition) { throw $description }
    $script:checks++
}
function Test-Asset([bool]$expected, [array]$assets, [string]$tag = 'v1.0.1') {
    $list = [Array]::CreateInstance($assetType, $assets.Length)
    $assets.CopyTo($list, 0)
    $release = [Activator]::CreateInstance($releaseType, @($tag, $list))
    $selected = $select.Invoke($null, @($release,'example/repo',$name,[version]'1.0.1'))
    Assert-Launcher (($null -ne $selected) -eq $expected) "Unexpected update choice for $name $tag"
}
function Check-Upgrade([bool]$expected, [version]$candidate, [version]$installed, [version]$bundle) {
    if ($upgrade.Invoke($null, @($candidate,$installed,$bundle)) -ne $expected) {
        throw "Unexpected update decision for $candidate with installed $installed and bundled $bundle"
    }
    $script:checks++
}
$dir = Join-Path $root 'artifacts/launcher/win-x64'
foreach ($audience in 'Patient','Worker') {
    $name = "Hospital${audience}Launcher.exe"
    $launcher = Join-Path $dir $name
    $client = Join-Path $dir "build/$audience/client/HospitalUsers.exe"
    $bundle = & $launcher --verify-bundle | ConvertFrom-Json
    Assert-Launcher ($LASTEXITCODE -eq 0 -and $bundle.Audience -eq $audience) "Wrong audience $name"
    Assert-Launcher ($bundle.Sha256 -eq (Get-FileHash $client).Hash) "Wrong embedded client $name"
    Assert-Launcher ($matchesFile.Invoke($null, @([string]$launcher,"Hospital $audience Launcher",[version]$bundle.Version))) 'Launcher metadata'
    Assert-Launcher ($matchesFile.Invoke($null, @([string]$client,"Hospital $audience",[version]$bundle.Version))) 'Client metadata'
    Assert-Launcher (!$matchesFile.Invoke($null, @([string]$client,"Hospital $audience Launcher",[version]$bundle.Version))) 'Client accepted as launcher'
    & $launcher --admin http://100.64.0.1:18082
    Assert-Launcher ($LASTEXITCODE -eq 2) 'Public launcher accepted private arguments'
    $url = "https://github.com/example/repo/releases/download/v1.0.1/$name"
    $digest = 'sha256:' + ('A' * 64)
    $good = [Activator]::CreateInstance($assetType,@($name,$url,$digest))
    $wrong = [Activator]::CreateInstance($assetType,@('Other.exe',$url,$digest))
    Test-Asset $true @($wrong,$good)
    Test-Asset $false @($wrong)
    Test-Asset $false @($good,$good)
    Test-Asset $false @($good) 'v1.0.0'
    Test-Asset $false @([Activator]::CreateInstance($assetType,@($name,$url.Replace('example','other'),$digest)))
    Test-Asset $false @([Activator]::CreateInstance($assetType,@($name,$url.Replace('https','http'),$digest)))
    Test-Asset $false @([Activator]::CreateInstance($assetType,@($name,$url,'sha256:bad')))
    Test-Asset $false @([Activator]::CreateInstance($assetType,@($name,$url,$digest.Replace('A','Z'))))
}
Check-Upgrade $false '0.9.3' $null '1.0.0'
Check-Upgrade $false '1.0.0' '0.9.5' '1.0.0'
Check-Upgrade $true '1.0.1' '0.9.5' '1.0.0'
Check-Upgrade $false '1.0.1' '1.0.2' '1.0.0'
Check-Upgrade $true '1.0.0' $null $null
Check-Upgrade $false '1.0.0' '1.0.0' $null
Write-Output "$checks Launcher checks passed."

# Check the clinical allowlist with synthetic identities. Never contact an API.
Add-Type -AssemblyName System.Windows.Forms
$uiDir = Join-Path $root 'src/UI/bin/Release/net10.0-windows/win-x64'
$shared = [Reflection.Assembly]::LoadFrom("$uiDir/HospitalApp.Shared.dll")
$ui = [Reflection.Assembly]::LoadFrom("$uiDir/HospitalUsers.dll")
$userType = $shared.GetType('HospitalUsers.Models.User', $true)
$allow = $ui.GetType('HospitalUsers.Program', $true).GetMethod('CanOpenWorker', $flags)
$script:checks = 0
foreach ($role in @('Doctor','Nurse','Edge_Engineer','DeviceTechnician','Administrator','Owner',$null)) {
    foreach ($status in 'PENDING','APPROVED','REJECTED') {
        foreach ($admin in $true,$false) {
            $user = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($userType)
            $user.IsAdmin = $admin
            $user.ApprovalStatus = $status
            $user.ApprovedRole = $role
            $expected = !$admin -and $status -eq 'APPROVED' -and $role -in 'Nurse','Doctor'
            Assert-Launcher ($allow.Invoke($null,@($user)) -eq $expected) "Access mismatch for $role $status admin=$admin"
        }
    }
}
Write-Output "$checks worker role checks passed."
