# Run in a fresh PowerShell 7.6+ process after scripts/Publish-Launcher.ps1.
# No installation, network requests, shortcut creation or sign-in.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$assembly = Join-Path $root 'src/Launcher/HospitalLauncher/bin/Release/net10.0-windows/win-x64/HospitalLauncher.dll'
$policy = [Reflection.Assembly]::LoadFrom($assembly).GetType('LauncherPolicy', $true)
$validate = $policy.GetMethod('ValidArguments', [Reflection.BindingFlags]'Static,NonPublic')
$upgrade = $policy.GetMethod('IsUpgrade', [Reflection.BindingFlags]'Static,NonPublic')
$script:checks = 0
function Check-Launch([bool]$expected, [string[]]$options) {
    if ($validate.Invoke($null, (,$options)) -ne $expected) { throw "Unexpected argument decision for $options" }
    $script:checks++
}
function Check-Upgrade([bool]$expected, [version]$candidate, [version]$installed, [version]$bundle) {
    if ($upgrade.Invoke($null, @($candidate,$installed,$bundle)) -ne $expected) {
        throw "Unexpected update decision for $candidate with installed $installed and bundled $bundle"
    }
    $script:checks++
}
Check-Launch $true @()
Check-Launch $true @('--admin','http://100.64.0.1:18082')
Check-Launch $true @('--admin','https://100.127.255.254:18082/')
Check-Launch $false @('--admin')
Check-Launch $false @('--admin','http://100.64.0.1:18082','--extra')
Check-Launch $false @('--admin-ui-preview')
foreach ($url in 'http://100.63.255.255:18082','http://100.128.0.1:18082','http://100.64.0.1:80',
    'http://localhost:18082','http://name@100.64.0.1:18082','http://100.64.0.1:18082/api',
    'http://100.64.0.1:18082/?a=b','http://100.64.0.1:18082/#x','ftp://100.64.0.1:18082') {
    Check-Launch $false @('--admin',$url)
}
Check-Upgrade $false '0.9.3' $null '1.0.0'
Check-Upgrade $false '1.0.0' '0.9.5' '1.0.0'
Check-Upgrade $true '1.0.1' '0.9.5' '1.0.0'
Check-Upgrade $false '1.0.1' '1.0.2' '1.0.0'
Check-Upgrade $true '1.0.0' $null $null
Check-Upgrade $false '1.0.0' '1.0.0' $null
Write-Output "$checks Launcher checks passed."
