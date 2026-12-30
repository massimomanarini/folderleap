<#
.SYNOPSIS
  Installs FolderLeap silently for the current user, checks what was installed, uninstalls it
  silently and checks what was removed and what was kept. Meant for a throwaway machine (the CI runner).

.DESCRIPTION
  It changes the current user's profile: the program folder, the Start menu shortcut, the
  "FolderLeap" value under HKCU\...\Run and the data folder %LOCALAPPDATA%\FolderLeap.
  Do not run it on a PC where FolderLeap is in use.
#>
[CmdletBinding()]
param(
    # The FolderLeap-<version>-setup.exe to test.
    [Parameter(Mandatory = $true)]
    [string]$SetupPath,

    # Folder for the install and uninstall logs of Inno Setup. Default: a folder under the temp folder.
    [string]$LogDir
)

$ErrorActionPreference = 'Stop'

$setup = (Resolve-Path -LiteralPath $SetupPath).Path
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\FolderLeap'
$dataDir = Join-Path $env:LOCALAPPDATA 'FolderLeap'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\FolderLeap.lnk'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not $LogDir) { $LogDir = Join-Path ([System.IO.Path]::GetTempPath()) 'folderleap-installer-test' }
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$logDir = (Resolve-Path -LiteralPath $LogDir).Path

function Assert-That([bool]$Condition, [string]$What) {
    if ($Condition) { Write-Host "  ok    $What" }
    else { throw "FAILED: $What" }
}

function Get-RunValue {
    $properties = Get-ItemProperty -LiteralPath $runKey -ErrorAction SilentlyContinue
    if ($null -eq $properties) { return $null }
    $property = $properties.PSObject.Properties['FolderLeap']
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Wait-Until([scriptblock]$Condition, [int]$Seconds, [string]$What) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while (-not (& $Condition)) {
        if ((Get-Date) -gt $deadline) { throw "Timed out after $Seconds s waiting for: $What" }
        Start-Sleep -Milliseconds 500
    }
}

$silent = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-')

# --- Install ----------------------------------------------------------------------------------------

Write-Host "Installing $setup"
$install = Start-Process -FilePath $setup -ArgumentList ($silent + "/LOG=`"$logDir\install.log`"") -Wait -PassThru
Assert-That ($install.ExitCode -eq 0) "the installer ends with exit code 0 (was $($install.ExitCode))"
Assert-That (Test-Path -LiteralPath (Join-Path $installDir 'FolderLeap.exe')) 'FolderLeap.exe is in %LOCALAPPDATA%\Programs\FolderLeap'
Assert-That (Test-Path -LiteralPath (Join-Path $installDir 'LICENSE.txt')) 'LICENSE.txt is installed'
Assert-That (Test-Path -LiteralPath (Join-Path $installDir 'NOTICE.txt')) 'NOTICE.txt is installed'
Assert-That (Test-Path -LiteralPath $shortcut) 'the Start menu shortcut exists'
$uninstaller = Join-Path $installDir 'unins000.exe'
Assert-That (Test-Path -LiteralPath $uninstaller) 'the uninstaller exists'
Assert-That ($null -eq (Get-Process -Name 'FolderLeap' -ErrorAction SilentlyContinue)) 'a silent install does not start the program'

# --- What the program would have left behind: the autostart value and its data -------------------------

if (-not (Test-Path -LiteralPath $runKey)) { New-Item -Path $runKey -Force | Out-Null }
New-ItemProperty -LiteralPath $runKey -Name 'FolderLeap' -PropertyType String -Force `
    -Value ('"' + (Join-Path $installDir 'FolderLeap.exe') + '"') | Out-Null
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
$marker = Join-Path $dataDir 'installer-test-marker.txt'
Set-Content -LiteralPath $marker -Value 'user data must survive an uninstall' -Encoding ascii
Assert-That ($null -ne (Get-RunValue)) 'test setup: the Run value is there'

# --- Uninstall ----------------------------------------------------------------------------------------
# unins000.exe copies itself to the temp folder, starts that copy and exits at once:
# waiting for the first process is not enough, so wait for the result instead.

Write-Host 'Uninstalling'
Start-Process -FilePath $uninstaller -ArgumentList ($silent + "/LOG=`"$logDir\uninstall.log`"") -Wait
Wait-Until { -not (Test-Path -LiteralPath $installDir) } 120 'the program folder to be removed'
Wait-Until { $null -eq (Get-Process -Name '_iu*' -ErrorAction SilentlyContinue) } 60 'the uninstaller to end'

Assert-That (-not (Test-Path -LiteralPath $installDir)) 'the program folder is gone'
Assert-That (-not (Test-Path -LiteralPath $shortcut)) 'the Start menu shortcut is gone'
Assert-That ($null -eq (Get-RunValue)) 'the Run value FolderLeap is gone'
Assert-That (Test-Path -LiteralPath $marker) 'the data folder %LOCALAPPDATA%\FolderLeap and its content are still there'

Remove-Item -LiteralPath $marker -Force
Write-Host 'Installer smoke test passed.'
