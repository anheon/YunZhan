# This smoke test installs only on a disposable GitHub-hosted Windows runner.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'Use the GitHub-hosted Windows workflow for installer tests.'
}
$root = Split-Path -Parent $PSScriptRoot
$setup = Join-Path $root 'dist\YunZhan-v2.0.4-Setup-x64.exe'
$portable = Join-Path $root 'dist\YunZhan-v2.0.4-win-x64.zip'
$program = Join-Path $env:LOCALAPPDATA 'Programs\YunZhan'
$binary = Join-Path $program 'YunZhan.exe'
$uninstaller = Join-Path $program 'Uninstall.exe'
$profileDir = Join-Path $env:LOCALAPPDATA 'YunZhanVPS'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) '云栈 VPS 助手.lnk'
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\YunZhan'
foreach ($p in @($program,$profileDir,$arp,$link)) {
    if (Test-Path -LiteralPath $p) { throw "Refusing to touch an existing installation: $p" }
}
function Invoke-YunZhanSetup([string]$Path, [bool]$ExpectSuccess = $true) {
    $proc = Start-Process -FilePath $Path -ArgumentList '/S' -WindowStyle Hidden -PassThru -Wait
    if (($proc.ExitCode -eq 0) -ne $ExpectSuccess) { throw "Unexpected installer exit code $($proc.ExitCode)" }
}
function Confirm-YunZhanInstall {
    $info = Get-ItemProperty -LiteralPath $arp
    if ($info.InstallLocation -ne $program -or $info.DisplayVersion -ne '2.0.4' -or
        $info.UninstallString -ne ('"' + $uninstaller + '"')) { throw 'Invalid uninstall registration' }
    if (!(Test-Path -LiteralPath $uninstaller)) { throw 'Uninstaller missing' }
    if (!(Test-Path -LiteralPath $link -PathType Leaf)) {
        Get-ChildItem -LiteralPath ([Environment]::GetFolderPath('Programs')) -Filter *.lnk | Select-Object Name | Out-Host
        throw "Missing Start menu shortcut: $link"
    }
    # WScript.Shell may convert a Unicode shortcut name through the runner's ANSI codepage.
    # Verify the original name above, then inspect the exact same bytes at an ASCII name.
    $inspection = Join-Path $root 'build\inspect.lnk'
    Copy-Item -LiteralPath $link -Destination $inspection -Force
    $shell = New-Object -ComObject WScript.Shell
    $target = $shell.CreateShortcut($inspection).TargetPath
    if ($target -ne $binary) { throw "Invalid Start menu target '$target' (expected '$binary')" }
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
