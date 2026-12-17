#Requires -Version 7.4
# Run interactively from Windows. SSH prompts in the terminal if needed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9._-]+@[A-Za-z0-9._-]+$')][string]$SshTarget,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9._-]+\.bak$')][string]$BackupName
)
$ErrorActionPreference = 'Stop'
$name = $BackupName
$dir = Join-Path $env:LOCALAPPDATA 'HospitalAuditDev/private-backups'
$null = New-Item -ItemType Directory -Path $dir -Force
$item = Get-Item -LiteralPath $dir
if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'A physical backup directory is required.' }
$acl = Get-Acl -LiteralPath $dir
$acl.SetAccessRuleProtection($true,$false)
foreach ($rule in @($acl.Access)) { $null = $acl.RemoveAccessRuleSpecific($rule) }
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
foreach ($owner in $sid,[Security.Principal.SecurityIdentifier]::new('S-1-5-18')) {
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($owner,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
}
Set-Acl -LiteralPath $dir -AclObject $acl
$target = Join-Path $dir $name
if (Test-Path -LiteralPath $target) { throw "Backup already exists at $target" }
$partial = Join-Path $dir ([Guid]::NewGuid().ToString('N') + '.partial')
# Stream only the named backup. SQL Server can run on Ubuntu or in a container.
$remote = @'
set -eu
name='__BACKUP_NAME__'
for dir in /var/opt/mssql /var/backups/mssql; do
    path=$(find "$dir" -type f -name "$name" -print -quit 2>/dev/null || true)
    if [ -n "$path" ] && [ -r "$path" ]; then exec cat "$path"; fi
done
for c in $(docker ps -q --filter ancestor=mcr.microsoft.com/mssql/server 2>/dev/null; docker ps --format '{{.ID}} {{.Image}}' 2>/dev/null | awk 'tolower($2) ~ /mssql/ {print $1}'); do
    path=$(docker exec "$c" find /var/opt/mssql -type f -name "$name" -print -quit 2>/dev/null || true)
    if [ -n "$path" ]; then exec docker exec "$c" cat "$path"; fi
done
echo 'Named backup unavailable in the standard SQL directories visible to this login.' >&2
exit 1
'@
$remote = $remote.Replace('__BACKUP_NAME__', $name)
$info = [Diagnostics.ProcessStartInfo]::new("$env:SystemRoot/System32/OpenSSH/ssh.exe")
$info.UseShellExecute = $false
$info.RedirectStandardOutput = $true
foreach ($argValue in '-T','-o','StrictHostKeyChecking=yes',$SshTarget,$remote.Replace("`r",'')) {
    $info.ArgumentList.Add($argValue)
}
try {
    $stream = [IO.File]::Open($partial,'CreateNew','Write','None')
    try {
        $ssh = [Diagnostics.Process]::Start($info)
        try {
            $ssh.StandardOutput.BaseStream.CopyTo($stream)
            $ssh.WaitForExit()
            if ($ssh.ExitCode -ne 0 -or $stream.Length -eq 0) { throw 'SSH did not finish the backup transfer.' }
        } finally { $ssh.Dispose() }
    } finally { $stream.Dispose() }
    [IO.File]::Move($partial,$target)
    "Copied $target. Next, verify with Restore-AuditDevBaseline.ps1."
} finally { if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial } }
