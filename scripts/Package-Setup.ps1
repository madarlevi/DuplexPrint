[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.1.0',
    [string]$OutputDirectory = '',
    [switch]$FrameworkDependent,
    [string[]]$MSBuildArguments = @(),
    [string]$InnoSetupCompiler = '',
    [string]$CatalogFile = ''
)
# Builds the Windows installer: the published app, the installed.mode marker and
# installer/setup-helper.ps1, which creates the "DuplexPrint" printer during setup.
# See docs/INSTALLED_EDITION.md for what the installer changes on a computer.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/packages' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

if (!$InnoSetupCompiler) {
    $candidates = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6/ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs/Inno Setup 6/ISCC.exe')
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) }
    $InnoSetupCompiler = @($candidates)[0]
}
if (!$InnoSetupCompiler) { throw 'Inno Setup 6 is required (winget install JRSoftware.InnoSetup), or pass -InnoSetupCompiler.' }

# Reuse the validated publish pipeline. No portable.mode marker: the installed
# app keeps settings in %LOCALAPPDATA%\DuplexPrint, not in its program folder.
# DuplexPrint.iss adds installed.mode and setup-helper.ps1 from installer/.
$published = @(& (Join-Path $PSScriptRoot 'Package.ps1') -Version $Version -NoPortableMarker -FrameworkDependent:$FrameworkDependent -CatalogFile $CatalogFile `
    -MSBuildArguments $MSBuildArguments -OutputDirectory (Join-Path $repo 'artifacts/setup-publish')) |
    Where-Object { $_ -is [pscustomobject] -and $_.PSObject.Properties['Root'] } | Select-Object -Last 1
if (!$published) { throw 'The application publish did not return a staging directory.' }
if (Test-Path -LiteralPath (Join-Path $published.Root 'portable.mode')) { throw 'Setup payload must not contain portable.mode.' }
foreach ($file in @('installed.mode', 'setup-helper.ps1')) {
    if (!(Test-Path -LiteralPath (Join-Path $repo "installer/$file"))) { throw "Missing installer/$file." }
}

$suffix = if ($FrameworkDependent) { '-framework-dependent' } else { '' }
$name = "DuplexPrint-v$Version-win-x64$suffix-setup"
$setup = Join-Path $OutputDirectory "$name.exe"
& $InnoSetupCompiler /Q "/DAppVersion=$Version" "/DSourceDir=$($published.Root)" "/DOutputDir=$OutputDirectory" "/DOutputName=$name" `
    (Join-Path $repo 'installer/DuplexPrint.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }
if (!(Test-Path -LiteralPath $setup)) { throw "Setup was not created: $setup" }

$info = (Get-Item -LiteralPath $setup).VersionInfo
if ($info.ProductVersion -notlike "$Version*") { throw "Setup version is '$($info.ProductVersion)', expected $Version." }
Get-FileHash -Algorithm SHA256 -LiteralPath $setup | ForEach-Object { "$($_.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($setup))" } |
    Set-Content -Encoding ascii -LiteralPath "$setup.sha256"
Write-Host "Validated setup: $setup"
[pscustomobject]@{ Setup = $setup; Name = $name }
