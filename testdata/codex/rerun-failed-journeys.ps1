param(
    [string]$FirstOutDir = (Join-Path $env:TEMP 'birknext-wf-journeys-batchA'),
    [string]$SecondOutDir = (Join-Path $env:TEMP 'birknext-wf-journeys-batchB'),
    [string]$OutDir = (Join-Path $env:TEMP ('birknext-wf-journeys-serial-' + [guid]::NewGuid().ToString('N'))),
    [string]$PublishedOutDir = '',
    [string]$JourneyNames = '',
    [switch]$FreshPublish
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$runner = Join-Path $repo 'scripts\run-workflow-tests.ps1'
$reportUpdater = Join-Path $PSScriptRoot 'update-report.ps1'
$runLogs = Join-Path $env:TEMP 'birknext-wf-journeys-serial-rerun-logs'
$stopFile = Join-Path $env:TEMP ('birknext-journeys-awake-' + [guid]::NewGuid().ToString('N') + '.stop')
New-Item -ItemType Directory -Force $runLogs | Out-Null
New-Item -ItemType Directory -Force $OutDir | Out-Null
if (-not $FreshPublish) {
    # Reuse the already-published local app from Batch A, excluding its old file-backed state.
    # The earlier batch directory can contain a protected local-session folder, so the rerun gets fresh App_Data.
    $publishedRoot = if ($PublishedOutDir) { (Resolve-Path $PublishedOutDir).Path } else { $FirstOutDir }
    foreach ($part in @('api', 'web')) {
        $source = Join-Path $publishedRoot $part
        $destination = Join-Path $OutDir $part
        if (-not (Test-Path (Join-Path $source $(if ($part -eq 'api') { 'BirkNext.Api.dll' } else { 'wwwroot\index.html' })))) {
            throw "The previous batch's published $part app is missing at $source."
        }
        robocopy $source $destination /E /XD App_Data /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Copying the published $part app failed (robocopy $LASTEXITCODE)." }
    }
} else {
    Write-Host 'Fresh API/web publish enabled for this serial rerun.'
}
$awake = Start-Process -FilePath 'powershell.exe' -WindowStyle Hidden -PassThru -ArgumentList @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'keep-awake.ps1'), '-StopFile', $stopFile
)

$journeys = @(
    @{ Name = 'AqrRealCallsWorkflowTests'; Batch = 'A'; Frontend = $false; Performance = $false },
    @{ Name = 'ContractTestingWorkflowTests'; Batch = 'A'; Frontend = $false; Performance = $false },
    @{ Name = 'HeadlessE2eWorkflowTests'; Batch = 'A'; Frontend = $false; Performance = $false },
    @{ Name = 'Kode67StandInTests'; Batch = 'A'; Frontend = $false; Performance = $false },
    @{ Name = 'ProjectEvidenceWorkflowTests'; Batch = 'B'; Frontend = $false; Performance = $false },
    @{ Name = 'ToolTabsStandInTests'; Batch = 'B'; Frontend = $true; Performance = $true },
    @{ Name = 'ToolViewsWorkflowTests'; Batch = 'B'; Frontend = $false; Performance = $false },
    @{ Name = 'FrontendQualityReviewWorkflowTests'; Batch = 'A'; Frontend = $true; Performance = $false },
    @{ Name = 'PerformanceTestReviewWorkflowTests'; Batch = 'B'; Frontend = $false; Performance = $true }
)
if ($JourneyNames) {
    $requestedNames = @($JourneyNames -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $unknown = $requestedNames | Where-Object { $_ -notin $journeys.Name }
    if ($unknown) { throw "Unknown journey name: $($unknown -join ', '). Known: $($journeys.Name -join ', ')" }
    $journeys = @($journeys | Where-Object { $_.Name -in $requestedNames })
}
$databaseRunId = [guid]::NewGuid().ToString('N').Substring(0, 8)

$overall = 0
try {
    for ($i = 0; $i -lt $journeys.Count; $i++) {
        $journey = $journeys[$i]
        $log = Join-Path $runLogs ("{0:D2}-{1}.log" -f ($i + 1), $journey.Name)
        $runnerParams = @{
            OutDir = $OutDir
            Database = ("birknext_wf_codex_{0}_r{1:D2}" -f $databaseRunId, ($i + 1))
            Classes = @($journey.Name)
        }
        if (-not ($FreshPublish -and $i -eq 0)) { $runnerParams.NoPublish = $true }
        if ($journey.Frontend) { $runnerParams.FrontendQuality = $true }
        if ($journey.Performance) { $runnerParams.Performance = $true }

        Write-Host "=== Journey $($i + 1)/$($journeys.Count): $($journey.Name) ===" -ForegroundColor Cyan
        & $runner @runnerParams *> $log
        $code = $LASTEXITCODE
        if ($code -ne 0) { $overall = 1; Write-Host "Journey failed; see $log" -ForegroundColor Yellow }

        $reportOut = if ($journey.Batch -eq 'A') { $FirstOutDir } else { $SecondOutDir }
        foreach ($extension in @('.log', '.trx')) {
            $artifact = Join-Path $OutDir ("{0}\tests-{1}{2}" -f $(if ($extension -eq '.log') { 'logs' } else { 'results' }), $journey.Name, $extension)
            if (Test-Path -LiteralPath $artifact) {
                $destinationDir = Join-Path $reportOut $(if ($extension -eq '.log') { 'logs' } else { 'results' })
                New-Item -ItemType Directory -Force $destinationDir | Out-Null
                Copy-Item -LiteralPath $artifact -Destination $destinationDir -Force
            }
        }

        & $reportUpdater -FirstOutDir $FirstOutDir -SecondOutDir $SecondOutDir
        if ($LASTEXITCODE -ne 0) { $overall = 1 }
        Write-Host "Report updated after $($journey.Name)."
    }
}
finally {
    New-Item -ItemType File -Force -Path $stopFile | Out-Null
    if (-not $awake.HasExited) { $awake.WaitForExit(10000) | Out-Null }
}

exit $overall
