# Builds the installable screensaver: one self-contained file, artifacts\FamilyScreensaver.scr.
# It needs no .NET install on the PC it runs on.
#
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1            # test, then publish
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -SkipTests
#   powershell -ExecutionPolicy Bypass -File tools\publish.ps1 -SkipTests -Install
#
# -Install copies it to %LOCALAPPDATA%\Programs\FamilyScreensaver and makes it the screensaver (what
# right-click → Install does; that menu item is missing when an app like AutoCAD owns .scr files).
# Or copy it to C:\Windows\System32 (needs admin) and pick "FamilyScreensaver" in Screen Saver Settings.

param([switch]$SkipTests, [switch]$Install)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\FamilyScreensaver\FamilyScreensaver.csproj'
# dotnet publish always writes an .exe; it goes to a scratch folder under obj\ and only the renamed
# copy, artifacts\FamilyScreensaver.scr, is kept.
$publishDir = Join-Path $root 'src\FamilyScreensaver\obj\publish-scr'
$artifacts = Join-Path $root 'artifacts'
$scr = Join-Path $artifacts 'FamilyScreensaver.scr'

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
Copy-Item (Join-Path $publishDir 'FamilyScreensaver.exe') $scr -Force
Remove-Item -Recurse -Force $publishDir
# Older versions of this script left a publish folder in artifacts.
$oldPublish = Join-Path $artifacts 'publish'
if (Test-Path $oldPublish) { Remove-Item -Recurse -Force $oldPublish }
$size = (Get-Item $scr).Length / 1MB
Write-Host ('Done: {0} ({1:N0} MB)' -f $scr, $size)

if ($Install) {
    # Same as right-click → Install, which another app (e.g. AutoCAD) may have taken over for .scr files.
    # The screensaver runs from where it's installed, so put it somewhere permanent first.
    $installDir = Join-Path $env:LOCALAPPDATA 'Programs\FamilyScreensaver'
    New-Item -ItemType Directory -Force $installDir | Out-Null
    $installed = Join-Path $installDir 'FamilyScreensaver.scr'
    Copy-Item $scr $installed -Force
    Write-Host "Installed to $installed; opening Screen Saver Settings..."
    & rundll32.exe desk.cpl,InstallScreenSaver $installed
}
