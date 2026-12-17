param(
    [Parameter(Mandatory = $true)][string]$FirstOutDir,
    [Parameter(Mandatory = $true)][string]$SecondOutDir,
    [Parameter(Mandatory = $true)][string]$ReportStopFile,
    [Parameter(Mandatory = $true)][string]$AwakeStopFile
)

$ErrorActionPreference = 'Stop'
while (-not (Test-Path (Join-Path $FirstOutDir 'batch-exit-code.txt')) -or
       -not (Test-Path (Join-Path $SecondOutDir 'batch-exit-code.txt'))) {
    Start-Sleep -Seconds 30
}
& (Join-Path $PSScriptRoot 'update-report.ps1') -FirstOutDir $FirstOutDir -SecondOutDir $SecondOutDir
New-Item -ItemType File -Force -Path $ReportStopFile, $AwakeStopFile | Out-Null
