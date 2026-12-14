<#
.SYNOPSIS
  Builds Shop-resilience-synthetic.zip for the Resilience overview journey (ResilienceOverviewWorkflowTests).
.DESCRIPTION
  Zips the hand-written, synthetic multi-service source under .\source (OrderService, PaymentService, StockService, BankService and a
  Proxy; example.test hosts; appsettings for Default, QA and Production). Nothing comes from a real project. The journey builds the same
  ZIP itself at test time, in memory; this script is for trying the files by hand in Source Analysis. The output (git-ignored) goes next to
  this script unless -OutDir says otherwise.
#>
# -Source is accepted (and ignored) because scripts\run-workflow-tests.ps1 passes M2LB.zip to every journey builder; nothing here reads it.
param([string]$Source, [string]$OutDir = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$source = Join-Path $PSScriptRoot 'source'
$zip = Join-Path $OutDir 'Shop-resilience-synthetic.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem $source -Recurse -File | Sort-Object FullName | ForEach-Object {
        $entry = $_.FullName.Substring($source.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry) | Out-Null
    }
} finally { $archive.Dispose() }
Write-Host "Built $zip"
