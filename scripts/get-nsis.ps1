# Unpack the portable compiler in an isolated directory, never into Program Files.
$ErrorActionPreference = 'Stop'
$tools = Join-Path $PSScriptRoot ("..\build\tools-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tools | Out-Null
$archive = Join-Path $tools 'nsis.zip'
$expected = 'BA63DFFC4410EE89193E1CB5A41989991BD77C61068DA17E3156D136B7B0B3D8'
$servers = @('downloads.sourceforge.net', 'netix.dl.sourceforge.net',
             'pilotfiber.dl.sourceforge.net', 'phoenixnap.dl.sourceforge.net')
foreach ($server in $servers) {
    $url = "https://$server/project/nsis/NSIS%203/3.13/nsis-3.13.zip"
    & curl.exe -q -fLsS --proto '=https' --proto-redir '=https' --connect-timeout 10 --max-time 45 -o $archive $url
    if ($LASTEXITCODE -ne 0) { continue }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { continue }
    Expand-Archive -LiteralPath $archive -DestinationPath $tools
    return (Join-Path $tools 'nsis-3.13\Bin\makensis.exe')
}
throw 'Could not obtain a verified NSIS 3.13 ZIP. Specify a local compiler with -MakeNSIS.'
