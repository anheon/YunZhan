# This smoke test installs only on a disposable GitHub-hosted Windows runner.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'Use the GitHub-hosted Windows workflow for installer tests.'
}
$root = Split-Path -Parent $PSScriptRoot
$setup = Join-Path $root 'dist\YunZhan-v2.0.5-Setup-x64.exe'
$portable = Join-Path $root 'dist\YunZhan-v2.0.5-win-x64.zip'
$program = Join-Path $env:LOCALAPPDATA 'Programs\YunZhan'
$binary = Join-Path $program 'YunZhan.exe'
$uninstaller = Join-Path $program 'Uninstall.exe'
$profileDir = Join-Path $env:LOCALAPPDATA 'YunZhanVPS'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) '云栈 VPS 助手.lnk'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) '云栈 VPS 助手.lnk'
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\YunZhan'
foreach ($p in @($program,$profileDir,$arp,$link,$desktopLink)) {
    if (Test-Path -LiteralPath $p) { throw "Refusing to touch an existing installation: $p" }
}
function Invoke-YunZhanSetup([string]$Path, [bool]$ExpectSuccess = $true, [string]$Options = '') {
    $proc = Start-Process -FilePath $Path -ArgumentList ("/S $Options".TrimEnd()) -WindowStyle Hidden -PassThru -Wait
    if (($proc.ExitCode -eq 0) -ne $ExpectSuccess) { throw "Unexpected installer exit code $($proc.ExitCode)" }
}
function Confirm-YunZhanShortcut([string]$Path, [bool]$Selected) {
    if ((Test-Path -LiteralPath $Path -PathType Leaf) -ne $Selected) { throw "Unexpected shortcut state: $Path" }
    if (!$Selected) { return }
    # Inspect through an ASCII file name on non-Chinese Windows runners.
    $inspection = Join-Path $root 'build\inspect.lnk'
    Copy-Item -LiteralPath $Path -Destination $inspection -Force
    $shell = New-Object -ComObject WScript.Shell
    $target = $shell.CreateShortcut($inspection).TargetPath
    if ($target -ne $binary) { throw "Invalid shortcut target '$target' (expected '$binary')" }
}
function Confirm-YunZhanInstall([bool]$StartMenu = $true, [bool]$Desktop = $false) {
    $info = Get-ItemProperty -LiteralPath $arp
    if ($info.InstallLocation -ne $program -or $info.DisplayVersion -ne '2.0.5' -or
        $info.UninstallString -ne ('"' + $uninstaller + '"')) { throw 'Invalid uninstall registration' }
    if (!(Test-Path -LiteralPath $uninstaller)) { throw 'Uninstaller missing' }
    if ($info.STARTMENU -ne [int]$StartMenu -or $info.DESKTOP -ne [int]$Desktop) { throw 'Shortcut selections not saved' }
    Confirm-YunZhanShortcut $link $StartMenu
    Confirm-YunZhanShortcut $desktopLink $Desktop
    if ($info.DisplayName -ne '云栈 VPS 助手') { throw 'Localized app name missing' }
    foreach ($file in (Get-ChildItem -LiteralPath $unpacked -File)) {
        $installed = Join-Path $program $file.Name
        if ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
            throw "Different file in portable ZIP and installer: $($file.Name)"
        }
    }
}
$unpacked = Join-Path $root 'build\portable-check'
Expand-Archive -LiteralPath $portable -DestinationPath $unpacked
New-Item -ItemType Directory -Path $profileDir | Out-Null
$marker = Join-Path $profileDir 'nodes.v1'
Set-Content -LiteralPath $marker -Value 'test-profile' -NoNewline
Invoke-YunZhanSetup $setup
Confirm-YunZhanInstall
Write-Host 'Fresh install, matching payload, shortcut and registration passed'
$extra = Join-Path $program 'unrelated.txt'
Set-Content -LiteralPath $extra -Value 'keep' -NoNewline
$mutex = [System.Threading.Mutex]::new($false,'Local\YunZhanDesktopA92')
try { Invoke-YunZhanSetup $setup $false } finally { $mutex.Dispose() }
Set-ItemProperty -LiteralPath $arp -Name DisplayVersion -Value '99.0.0'
Invoke-YunZhanSetup $setup $false
if ((Get-ItemProperty -LiteralPath $arp).DisplayVersion -ne '99.0.0') { throw 'Downgrade guard failed' }
Set-ItemProperty -LiteralPath $arp -Name DisplayVersion -Value '1.3.0'
# Older installations have no shortcut preferences.
Remove-ItemProperty -LiteralPath $arp -Name STARTMENU,DESKTOP
Invoke-YunZhanSetup $setup
Confirm-YunZhanInstall
Invoke-YunZhanSetup $setup
Confirm-YunZhanInstall
Write-Host 'Running-app guard, downgrade guard, simulated upgrade and reinstall passed'
Invoke-YunZhanSetup $uninstaller
foreach ($p in @($binary,$uninstaller,$link,$arp) + @(Get-ChildItem -LiteralPath $unpacked -File | ForEach-Object {Join-Path $program $_.Name})) {
    if (Test-Path -LiteralPath $p) { throw "Uninstall left a registered file: $p" }
}
if ((Get-Content -Raw -LiteralPath $marker) -ne 'test-profile' -or
    (Get-Content -Raw -LiteralPath $extra) -ne 'keep') { throw 'Unrelated content modified' }
Write-Host 'Uninstall and preservation of profile and unrelated files passed'

# NSIS requires /D to appear last with an unquoted absolute path.
Invoke-YunZhanSetup $setup $false "/D=$program"
if ((Get-Content -Raw -LiteralPath $extra) -ne 'keep') { throw 'Non-empty directory modified' }
$program = Join-Path $root 'build\My Apps\YunZhan'
$binary = Join-Path $program 'YunZhan.exe'
$uninstaller = Join-Path $program 'Uninstall.exe'
New-Item -ItemType Directory -Path $program | Out-Null
Invoke-YunZhanSetup $setup $true "/STARTMENU=0 /DESKTOP=1 /D=$program"
Confirm-YunZhanInstall $false $true
Invoke-YunZhanSetup $setup
Confirm-YunZhanInstall $false $true
Invoke-YunZhanSetup $setup $true '/STARTMENU=1 /DESKTOP=1'
Confirm-YunZhanInstall $true $true
Invoke-YunZhanSetup $setup $true '/STARTMENU=0 /DESKTOP=0'
Confirm-YunZhanInstall $false $false
Invoke-YunZhanSetup $setup $true '/DESKTOP=1'
Confirm-YunZhanInstall $false $true
Invoke-YunZhanSetup $uninstaller
foreach ($p in @($binary,$uninstaller,$link,$desktopLink,$arp)) {
    if (Test-Path -LiteralPath $p) { throw "Custom uninstall left $p" }
}
Write-Host 'Custom directory, all four shortcut combinations and upgrade preferences passed'
