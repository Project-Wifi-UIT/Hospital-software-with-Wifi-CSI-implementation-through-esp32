#Requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BackupPath)

$ErrorActionPreference = 'Stop'
$file = Get-Item -LiteralPath $BackupPath
if ($file.PSIsContainer -or $file.Extension -ne '.bak') { throw 'Supply a local SQL Server .bak file.' }

# The source is a hospital backup; keep both the backup and restored database
# in protected locations. SQL Server's service identity needs read access to the file.
$sql = [Data.SqlClient.SqlConnection]::new('Server=.;Initial Catalog=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Application Name=HospitalAuditDevRestore')
function New-RestoreCommand([string]$statement) {
    $cmd = $sql.CreateCommand()
    $cmd.CommandTimeout = 0
    $cmd.CommandText = $statement
    $null = $cmd.Parameters.Add('@backup',[Data.SqlDbType]::NVarChar,4000)
    $cmd.Parameters['@backup'].Value = $file.FullName
    return $cmd
}
function Read-RestoreMetadata([string]$statement) {
    $cmd = New-RestoreCommand $statement
    try {
        $reader = $cmd.ExecuteReader()
        try { $rows = [Data.DataTable]::new(); $rows.Load($reader); return ,$rows }
        finally { $reader.Dispose() }
    } finally { $cmd.Dispose() }
}
try {
    $sql.Open()
    $hostInfo = (Read-RestoreMetadata @'
SELECT DB_ID('HospitalAuditDev') AS existing,
       CONVERT(nvarchar(260),SERVERPROPERTY('InstanceDefaultDataPath')) AS dataPath,
       CONVERT(nvarchar(260),SERVERPROPERTY('InstanceDefaultLogPath')) AS logPath
'@).Rows[0]
    if ($hostInfo.existing -ne [DBNull]::Value) { throw 'HospitalAuditDev already exists; refusing to overwrite.' }
    $backupSets = (Read-RestoreMetadata 'RESTORE HEADERONLY FROM DISK=@backup').Rows
    $matches = @($backupSets | Where-Object { $_.DatabaseName -eq 'QuanLyNguoiDung' -and $_.BackupType -eq 1 })
    if ($matches.Count -ne 1 -or !$matches[0].HasBackupChecksums) {
        throw 'Expected one checksummed full backup of QuanLyNguoiDung.'
    }
    $position = [int]$matches[0].Position
    $files = (Read-RestoreMetadata "RESTORE FILELISTONLY FROM DISK=@backup WITH FILE=$position").Rows
    $moves = @()
    $suffix = [Guid]::NewGuid().ToString('N')
    foreach ($entry in $files) {
        $id = [int]$entry.FileId
        if ($entry.Type -eq 'L') { $dir=$hostInfo.logPath; $ext='ldf' }
        elseif ($entry.Type -eq 'D') { $dir=$hostInfo.dataPath; $ext=if($id -eq 1){'mdf'}else{'ndf'} }
        else { throw "Unsupported backup file type $($entry.Type)." }
        $destination = Join-Path $dir "HospitalAuditDev_${suffix}_$id.$ext"
        $moves += "MOVE N'$($entry.LogicalName.Replace("'","''"))' TO N'$($destination.Replace("'","''"))'"
    }
    if (!$moves.Count) { throw 'No backup files found.' }
    $options = "FILE=$position, CHECKSUM, " + ($moves -join ', ')
    foreach ($statement in "RESTORE VERIFYONLY FROM DISK=@backup WITH $options",
        "RESTORE DATABASE [HospitalAuditDev] FROM DISK=@backup WITH $options, RECOVERY, RESTRICTED_USER") {
        $cmd = New-RestoreCommand $statement
        try { $null = $cmd.ExecuteNonQuery() } finally { $cmd.Dispose() }
    }
    $result = (Read-RestoreMetadata "SELECT state_desc,user_access_desc FROM sys.databases WHERE name='HospitalAuditDev'").Rows[0]
    if ($result.state_desc -ne 'ONLINE' -or $result.user_access_desc -ne 'RESTRICTED_USER') {
        throw 'The restored baseline requires an online, restricted-access database.'
    }
    'Verified the full backup and restored HospitalAuditDev with restricted access. Review retention and open holds before reopening.'
} finally { $sql.Dispose() }
