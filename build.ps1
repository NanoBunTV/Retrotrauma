<#
.SYNOPSIS
    Runs the emulator self-tests, then builds Retrotrauma for every platform into dist\.

.DESCRIPTION
    Deliberately never touches the game install (D21). To try the build, copy the staged
    content package into the game's LocalMods folder yourself:

        Copy-Item -Recurse -Force '.\dist\Retrotrauma' 'H:\Programs\Steam Library\steamapps\common\Barotrauma\LocalMods\'

.PARAMETER SkipTests
    Build without running the headless emulator tests first.

.PARAMETER WindowsOnly
    Build only the Windows client and server (faster while iterating).
#>
param(
    [switch]$SkipTests,
    [switch]$WindowsOnly
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) { throw "$Name failed (exit code $LASTEXITCODE)" }
}

if (-not $SkipTests) {
    Invoke-Step 'Building the emulator test harness' {
        dotnet build .\tests\CoreHarness\CoreHarness.csproj -c Release -nologo -v q
    }
    Invoke-Step 'Running the emulator tests' {
        dotnet .\tests\CoreHarness\bin\Release\net8.0\CoreHarness.dll
    }
}

# A clean stage, so files removed from the mod do not linger in dist\.
if (Test-Path .\dist\Retrotrauma) { Remove-Item -Recurse -Force .\dist\Retrotrauma }

$projects = @(
    '.\ClientProject\WindowsClient.csproj',
    '.\ServerProject\WindowsServer.csproj'
)
if (-not $WindowsOnly) {
    $projects += @(
        '.\ClientProject\LinuxClient.csproj',
        '.\ServerProject\LinuxServer.csproj',
        '.\ClientProject\MacClient.csproj',
        '.\ServerProject\MacServer.csproj'
    )
}

foreach ($project in $projects) {
    Invoke-Step "Building $project" {
        dotnet build $project -c Release -nologo -v q
    }
}

Copy-Item .\README.md .\dist\Retrotrauma\README.md -Force
Copy-Item .\THIRD-PARTY-NOTICES.md .\dist\Retrotrauma\THIRD-PARTY-NOTICES.md -Force
Copy-Item .\LICENSE.md .\dist\Retrotrauma\LICENSE.md -Force

Write-Host ''
Write-Host 'Staged dist\Retrotrauma. Copy it into the game yourself:' -ForegroundColor Green
Write-Host "  Copy-Item -Recurse -Force '.\dist\Retrotrauma' '<Barotrauma>\LocalMods\'"
