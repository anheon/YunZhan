[CmdletBinding()]
param([string]$MakeNSIS, [switch]$DownloadNSIS)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    & .\build.ps1 -Test
    $binary = Get-Item -LiteralPath '.\build\YunZhan.exe'
    if ($binary.VersionInfo.FileVersion -ne '2.0.3.0') { throw 'Release version mismatch' }
    if ($DownloadNSIS) {
        if ($MakeNSIS) { throw 'Select either -DownloadNSIS or -MakeNSIS.' }
        $MakeNSIS = & .\scripts\get-nsis.ps1
    }
    if (!$MakeNSIS) { $MakeNSIS = (Get-Command makensis.exe -CommandType Application).Source }
    $MakeNSIS = (Resolve-Path -LiteralPath $MakeNSIS).Path
    New-Item -ItemType Directory -Force -Path 'dist' | Out-Null
    & python.exe -X utf8 scripts\portable.py --source
    if ($LASTEXITCODE) { throw 'Source archive creation failed.' }
    & $MakeNSIS /V3 /INPUTCHARSET UTF8 installer\YunZhan.nsi
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
    & python.exe -X utf8 scripts\portable.py
    if ($LASTEXITCODE) { throw 'Portable archive verification failed.' }
} finally {
    Pop-Location
}
