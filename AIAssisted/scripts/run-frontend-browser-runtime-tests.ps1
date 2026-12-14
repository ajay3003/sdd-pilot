param(
    [string]$TestFilter = "Category=FrontendBrowserRuntimeIntegration"
)

$ErrorActionPreference = "Stop"
Import-Module (Join-Path $PSScriptRoot "..\..\scripts\BirkNextDotnetTest.psm1") -Force
$project = Join-Path $PSScriptRoot "..\backend\BirkNext.Api.Tests\BirkNext.Api.Tests.csproj"
$resultArgs = @{}
if ($env:TEST_RESULTS_DIRECTORY) { New-Item -ItemType Directory -Force -Path $env:TEST_RESULTS_DIRECTORY | Out-Null; $resultArgs = @{ Trx = $true; ResultsDirectory = $env:TEST_RESULTS_DIRECTORY } }

$discovery = Invoke-BirkNextDotnetTest -Project $project -Configuration Release -NoBuild -ListTests -Filter $TestFilter
$discovery | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$selected = @($discovery | Where-Object { $_ -match '^\s+BirkNext\.Api\.Tests\.' }).Count
Write-Host "Selected $selected"
if ($selected -eq 0) {
    Write-Host "ERROR: Browser Runtime gate selected 0 tests for filter '$TestFilter'." -ForegroundColor Red
    exit 2
}

Invoke-BirkNextDotnetTest -Project $project -Configuration Release -NoBuild -Filter $TestFilter @resultArgs
exit $LASTEXITCODE
