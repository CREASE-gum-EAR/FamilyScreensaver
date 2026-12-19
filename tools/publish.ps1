# Builds the one file people download: artifacts\FamilyScreensaverSetup.exe.
# It installs the screensaver to System32 and needs no .NET install on the PC it runs on.
#
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1            # test, then build
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -SkipTests
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -Install   # then start the setup program
#
# The setup program and the screensaver are the same program. It works as setup when its name
# contains "Setup" (see src\FamilyScreensaver\Modes\SetupMode.cs).

param([switch]$SkipTests, [switch]$Install)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\FamilyScreensaver\FamilyScreensaver.csproj'
# dotnet publish writes to a scratch folder under obj\; only the renamed copy in artifacts is kept.
$publishDir = Join-Path $root 'src\FamilyScreensaver\obj\publish-scr'
$artifacts = Join-Path $root 'artifacts'
$setup = Join-Path $artifacts 'FamilyScreensaverSetup.exe'

if (-not $SkipTests) {
    Write-Host 'Running tests...'
    dotnet test (Join-Path $root 'FamilyScreensaver.sln') -c Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed; nothing was published.' }
}

if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

Write-Host 'Publishing...'
dotnet publish $project -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none `
    -o $publishDir --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

New-Item -ItemType Directory -Force $artifacts | Out-Null
Copy-Item (Join-Path $publishDir 'FamilyScreensaver.exe') $setup -Force
Remove-Item -Recurse -Force $publishDir
# Earlier versions of this script made a .scr to install by hand.
$oldScr = Join-Path $artifacts 'FamilyScreensaver.scr'
if (Test-Path $oldScr) { Remove-Item -Force $oldScr }
Write-Host ('Done: {0} ({1:N0} MB)' -f $setup, ((Get-Item $setup).Length / 1MB))

if ($Install) { Start-Process $setup }
