<#
.SYNOPSIS
  Builds the files of a FolderLeap release from an already published application:
  the zip, the installer and their SHA-256 checksums.

.DESCRIPTION
  Used by both GitHub workflows and usable by hand, so that the packaging of a real release
  is the same code that runs on every push. It does not publish, tag or upload anything.

.EXAMPLE
  dotnet publish src/FolderLeap.App -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:PublishReadyToRun=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish
  ./build/package.ps1 -PublishDir artifacts/publish -OutputDir artifacts/release
#>
[CmdletBinding()]
param(
    # Version to stamp on the files, for example 0.2.0 or 0.2.0-beta.1. Default: <Version> in Directory.Build.props.
    [string]$Version,

    # Folder that contains the published FolderLeap.exe.
    [Parameter(Mandatory = $true)]
    [string]$PublishDir,

    # Folder where the zip, the installer and SHA256SUMS.txt are written.
    [Parameter(Mandatory = $true)]
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not $Version) {
    $node = Select-Xml -LiteralPath (Join-Path $root 'Directory.Build.props') -XPath '/Project/PropertyGroup/Version' |
        Select-Object -First 1
    if (-not $node) { throw 'No <Version> found in Directory.Build.props.' }
    $Version = $node.Node.InnerText.Trim()
}
if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$') {
    throw "The version '$Version' must look like 1.2.3 or 1.2.3-beta.1."
}

$publish = (Resolve-Path -LiteralPath $PublishDir).Path
$exe = Join-Path $publish 'FolderLeap.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "FolderLeap.exe not found in $publish. Publish the application first." }

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$output = (Resolve-Path -LiteralPath $OutputDir).Path

# --- Inno Setup: usually present on the hosted Windows runners, but that is not guaranteed ----------

function Find-Iscc {
    # Version 6 or 7, installed for everybody or (as winget may do) for the current user only.
    $folders = @(${env:ProgramFiles(x86)}, $env:ProgramFiles)
    if ($env:LOCALAPPDATA) { $folders += (Join-Path $env:LOCALAPPDATA 'Programs') }
    foreach ($version in 'Inno Setup 6', 'Inno Setup 7') {
        foreach ($folder in ($folders | Where-Object { $_ })) {
            $candidate = Join-Path (Join-Path $folder $version) 'ISCC.exe'
            if (Test-Path -LiteralPath $candidate) { return $candidate }
        }
    }
    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    if (-not (Get-Command 'choco.exe' -ErrorAction SilentlyContinue)) {
        throw 'Inno Setup 6 is not installed. Install it (winget install JRSoftware.InnoSetup) and run this script again.'
    }
    Write-Host 'Inno Setup not found: installing it with Chocolatey.'
    & choco.exe install innosetup --no-progress --yes
    if ($LASTEXITCODE -ne 0) { throw "Chocolatey could not install Inno Setup (exit code $LASTEXITCODE)." }
    $iscc = Find-Iscc
    if (-not $iscc) { throw 'ISCC.exe was not found even after installing Inno Setup.' }
}
Write-Host "Inno Setup compiler: $iscc"

# --- Zip: the executable with the licence and the attribution notice --------------------------------

$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("folderleap-zip-" + [System.Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $staging | Out-Null
try {
    Copy-Item -LiteralPath $exe -Destination $staging
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $staging 'LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $root 'NOTICE') -Destination (Join-Path $staging 'NOTICE.txt')
    $zip = Join-Path $output "FolderLeap-$Version-win-x64.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip
}
finally {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
}

# --- Installer ------------------------------------------------------------------------------------

$script = Join-Path $root 'installer\folderleap.iss'
& $iscc "/DAppVersion=$Version" "/DSourceDir=$publish" "/O$output" $script
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE." }
$setup = Join-Path $output "FolderLeap-$Version-setup.exe"
if (-not (Test-Path -LiteralPath $setup)) { throw 'The installer was not produced.' }

# --- Checksums, in the format that sha256sum understands ----------------------------------------------

$lines = foreach ($file in @($setup, $zip)) {
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path -Leaf $file)"
}
Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Value $lines -Encoding ascii

Write-Host ''
Write-Host "Release files for version $Version in ${output}:"
Get-ChildItem -LiteralPath $output | ForEach-Object { Write-Host ("  {0,12:N0}  {1}" -f $_.Length, $_.Name) }
