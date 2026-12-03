<#
.SYNOPSIS
    Builds the QueryDesk installer: publishes the app (ReadyToRun, win-x64), then compiles
    installer\QueryDesk.iss with Inno Setup.

.EXAMPLE
    .\installer\build-installer.ps1 -Version 0.1.0

.NOTES
    Requires the .NET SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).
#>
param(
    [string]$Version = "0.1.0"
)

$ErrorActionPreference = 'Stop'
$root       = Split-Path $PSScriptRoot -Parent
$project    = Join-Path $root 'QueryDesk\QueryDesk.csproj'
$publishDir = Join-Path $root 'QueryDesk\bin\publish\win-x64'
$script     = Join-Path $PSScriptRoot 'QueryDesk.iss'

# 1. Find the Inno Setup compiler (machine-wide or per-user/winget install).
$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    throw "Inno Setup 6 not found. Install it with:  winget install JRSoftware.InnoSetup"
}

# 2. Publish a clean copy (stale files from older builds would end up in the installer).
Write-Host "Publishing QueryDesk $Version..." -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $project -p:PublishProfile=win-x64 -p:Version=$Version
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$appSize = (Get-ChildItem $publishDir -Recurse | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Published app: {0:N1} MB" -f $appSize)

# 3. Compile the installer.
Write-Host "Building installer..." -ForegroundColor Cyan
& $iscc "/DAppVersion=$Version" $script
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }

$setup = Join-Path $PSScriptRoot "output\QueryDesk-Setup-$Version-x64.exe"
$setupSize = (Get-Item $setup).Length / 1MB
Write-Host ("Done: {0}  ({1:N1} MB)" -f $setup, $setupSize) -ForegroundColor Green
if ($setupSize -gt 25) {
    Write-Warning "Installer is over the 25 MB budget."
}
