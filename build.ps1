[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw 'Install .NET Framework 4.8 on x64 Windows.' }

Push-Location -LiteralPath $PSScriptRoot
try {
    $flags = @(
        '/nologo','/platform:x64','/optimize+','/codepage:65001',
        '/resource:docs\guide.md,guide.md','/resource:src\remote.py,remote.py','/resource:src\Art.xaml,Art.xaml',
        '/win32icon:src\YunZhan.ico','/r:System.Web.Extensions.dll',
        '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Security.dll','/r:System.Xaml.dll','/r:System.IO.Compression.dll',
        "/r:$framework\WPF\WindowsBase.dll",
        "/r:$framework\WPF\PresentationCore.dll",
        "/r:$framework\WPF\PresentationFramework.dll"
    )
    New-Item -ItemType Directory -Force -Path 'build' | Out-Null
    & $csc @flags /target:winexe /out:build\YunZhan.exe src\*.cs
    if ($LASTEXITCODE) { throw 'Application compilation failed.' }
    if ($Test) {
        New-Item -ItemType Directory -Force -Path 'build\test' | Out-Null
        & $csc @flags /target:exe /define:TEST /main:YunZhan.Test /out:build\test\Verify.exe src\*.cs tests\Test.cs
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        & .\build\test\Verify.exe
        if ($LASTEXITCODE) { throw 'Windows verification failed.' }
        if (!(Test-Path -LiteralPath 'build\test\dummy-install.py')) { throw 'Missing test payload.' }
        & python.exe -X utf8 tests\test_remote.py
        if ($LASTEXITCODE) { throw 'Remote script tests failed.' }
    }
} finally {
    Pop-Location
}
