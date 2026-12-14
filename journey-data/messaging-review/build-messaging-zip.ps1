<#
.SYNOPSIS
  Builds Messaging-shop-synthetic.zip for the Messaging Review journey (MessagingReviewWorkflowTests).
.DESCRIPTION
  Zips the hand-written, synthetic source under .\source: two services that use Wolverine over Azure Service Bus (fluent routes and
  policies, retry attributes, a handler's own Configure method, a configured and a computed queue name, an outbox, a send without one,
  dead-lettering turned off, a retry without limit) and their Service Bus in Terraform (qa, tt02 and prod; a production-only queue under
  infra/prod). Nothing comes from a real project. The journey builds the same ZIP itself at test time in memory; this script is for trying
  the files by hand in Prosjektkilder or Source Analysis. The output (git-ignored) goes next to this script unless -OutDir says otherwise.
#>
# -Source is accepted (and ignored) because scripts\run-workflow-tests.ps1 passes M2LB.zip to every journey builder; nothing here reads it.
param([string]$Source, [string]$OutDir = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$source = Join-Path $PSScriptRoot 'source'
$zip = Join-Path $OutDir 'Messaging-shop-synthetic.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem $source -Recurse -File | Sort-Object FullName | ForEach-Object {
        $entry = 'Shop/' + $_.FullName.Substring($source.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry) | Out-Null
    }
} finally { $archive.Dispose() }
Write-Host "Built $zip"
