<#
.SYNOPSIS
  Builds Shop-infrastructure-review.zip for the Infrastructure Review journey (InfrastructureReviewWorkflowTests).
.DESCRIPTION
  The synthetic Terraform of journey-data/infrastructure-workspace/terraform (qa, tt02 and prod; «shop», example.test hosts) with this
  folder's terraform/ laid over it (review.tf; qa.tfvars and tt02.tfvars replace the workspace's), under Shop/. Nothing comes from a real
  project. The journey builds the same files itself at test time in memory (with a small synthetic shop around them); this script is for
  trying the Terraform by hand in Prosjektkilder. The output (git-ignored) goes next to this script unless -OutDir says otherwise.
#>
# -Source is accepted (and ignored) because scripts\run-workflow-tests.ps1 passes M2LB.zip to every journey builder; nothing here reads it.
param([string]$Source, [string]$OutDir = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$base = Join-Path (Split-Path $PSScriptRoot -Parent) 'infrastructure-workspace\terraform'
$overlay = Join-Path $PSScriptRoot 'terraform'
$files = [ordered]@{}
foreach ($root in @($base, $overlay)) {
    Get-ChildItem $root -Recurse -File | Sort-Object FullName | ForEach-Object {
        $files[$_.FullName.Substring($root.Length + 1).Replace('\', '/')] = $_.FullName   # the overlay replaces a file of the same path
    }
}
$zip = Join-Path $OutDir 'Shop-infrastructure-review.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $files.Keys) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $files[$entry], "Shop/$entry") | Out-Null
    }
} finally { $archive.Dispose() }
Write-Host "Built $zip"
