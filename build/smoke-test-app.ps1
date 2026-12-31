<#
.SYNOPSIS
  Starts the published FolderLeap.exe for a few seconds with one small archive configured and checks
  that it keeps running, indexes the archive, picks up a new file and writes its log. Meant for the CI runner.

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
    # Nobody opens the search window here, so the program rests: changes are read together after this time (3 minutes if not set).
    updateWhenClosedSeconds = 5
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

    # A file that arrives while the program runs: Windows reports it, and only its folder is read again,
    # a few seconds later because the search window is closed.
    Set-Content -LiteralPath (Join-Path $archive 'Rossi\Contratti\Arrivato.pdf') -Value '' -Encoding ascii
    $deadline = (Get-Date).AddSeconds(45)
    while (-not ((Get-Content -LiteralPath $log -Raw) -match 'archive 1: folder update Updated, folders 1, added 1, removed 0')) {
        if ($process.HasExited) { throw "FolderLeap.exe ended by itself with exit code $($process.ExitCode)." }
        if ((Get-Date) -gt $deadline) { Write-Host (Get-Content -LiteralPath $log -Raw); throw 'The new file was not picked up by an update of its folder within 45 s.' }
        Start-Sleep -Milliseconds 500
    }

    $text = Get-Content -LiteralPath $log -Raw
    Write-Host $text
    if ($text -notmatch 'start: version \d+\.\d+\.\d+, 1 archives') { throw 'The log does not report the start of the program.' }
    if ($text -notmatch 'archive 1: first indexing started') { throw 'The log does not report the start of the first indexing.' }
    if ($text -notmatch 'archive 1: scan Updated, 3 entries') { throw 'The log does not report the scan of the 3 test entries.' }
    if ($text -match 'ui error') { throw 'The log reports an error in the user interface.' }
    if ($text -match 'worker error|scan Failed|scan thread error') { throw 'The log reports an error while indexing.' }
    # Archives are called by number: neither their name ("Smoke"), nor their id, nor anything inside them.
    if ($text -match 'Rossi|Contratt|Arrivato|smoke') { throw 'The log contains file, folder or archive names.' }
    if (Test-Path -LiteralPath (Join-Path $dataDir 'partial-smoke.bin')) { throw 'The file of the unfinished indexing was left behind after the indexing ended.' }
    if (-not (Test-Path -LiteralPath (Join-Path $dataDir 'scan-state.json'))) { throw 'The time of the last complete scan was not saved.' }
    if ($text -match 'parts put together') { throw 'One new file made the program build the whole index again.' }
    Write-Host 'Application smoke test passed: the program stays up, indexes, follows a change and logs without names.'
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    Start-Sleep -Seconds 1
    Remove-Item -LiteralPath $dataDir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $archive -Recurse -Force -ErrorAction SilentlyContinue
}
