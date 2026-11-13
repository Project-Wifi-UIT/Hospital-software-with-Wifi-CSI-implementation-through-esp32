param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'artifacts/client-download/win-x64'))
$ErrorActionPreference = 'Stop'
dotnet publish (Join-Path $PSScriptRoot 'HospitalUsers/HospitalUsers.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:ClientDistribution=true -p:DebugType=None -p:DebugSymbols=false -o $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw 'Client publish failed.' }
$clientExe = Join-Path $OutputDirectory 'HospitalUsers.exe'
if (!(Test-Path -LiteralPath $clientExe)) { throw 'Published executable is missing.' }
Get-FileHash -Algorithm SHA256 -LiteralPath $clientExe
