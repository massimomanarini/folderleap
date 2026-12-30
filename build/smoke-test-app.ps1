<#
.SYNOPSIS
  Starts the published FolderLeap.exe for a few seconds with one small archive configured and checks
  that it keeps running, indexes the archive and writes its log. Meant for the CI runner.

.DESCRIPTION
  It writes %LOCALAPPDATA%\FolderLeap\config.json for the current user and removes that folder at the end.
  Do not run it on a PC where FolderLeap is in use. It cannot check anything that needs eyes:
  the window, the tray icon and the hotkey are covered by the manual checklist in docs/testing.md.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ExePath
)

$ErrorActionPreference = 'Stop'

$exe = (Resolve-Path -LiteralPath $ExePath).Path
$dataDir = Join-Path $env:LOCALAPPDATA 'FolderLeap'
$archive = Join-Path ([System.IO.Path]::GetTempPath()) ("folderleap-smoke-" + [System.Guid]::NewGuid().ToString('N'))

if (Test-Path -LiteralPath (Join-Path $dataDir 'config.json')) {
    throw "There is already a FolderLeap configuration in ${dataDir}: this test would overwrite it."
}

New-Item -ItemType Directory -Force -Path (Join-Path $archive 'Rossi\Contratti') | Out-Null
Set-Content -LiteralPath (Join-Path $archive 'Rossi\Contratti\Contratto.pdf') -Value '' -Encoding ascii
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
$config = @{
    roots = @(@{ id = 'smoke'; label = 'Smoke'; path = $archive; kind = 'local' })
    hotkey = 'Ctrl+Shift+F12'
    language = 'en'
}
Set-Content -LiteralPath (Join-Path $dataDir 'config.json') -Value ($config | ConvertTo-Json -Depth 5) -Encoding utf8

$process = Start-Process -FilePath $exe -PassThru
try {
    $index = Join-Path $dataDir 'index-smoke.bin'
    $log = Join-Path $dataDir 'log.txt'
    $deadline = (Get-Date).AddSeconds(60)
    while (-not ((Test-Path -LiteralPath $index) -and (Test-Path -LiteralPath $log))) {
        if ($process.HasExited) { throw "FolderLeap.exe ended by itself with exit code $($process.ExitCode)." }
        if ((Get-Date) -gt $deadline) { throw 'FolderLeap.exe did not write its index and log within 60 s.' }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Seconds 3
    if ($process.HasExited) { throw "FolderLeap.exe ended by itself with exit code $($process.ExitCode)." }

    $text = Get-Content -LiteralPath $log -Raw
    Write-Host $text
    if ($text -notmatch 'root smoke: scan Updated, 3 entries') { throw 'The log does not report the scan of the 3 test entries.' }
    if ($text -match 'ui error') { throw 'The log reports an error in the user interface.' }
    if ($text -match 'Rossi|Contratt') { throw 'The log contains file or folder names.' }
    Write-Host 'Application smoke test passed: the program stays up, indexes and logs.'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    Start-Sleep -Seconds 1
    Remove-Item -LiteralPath $dataDir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $archive -Recurse -Force -ErrorAction SilentlyContinue
}
