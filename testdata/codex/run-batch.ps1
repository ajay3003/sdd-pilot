param(
    [Parameter(Mandatory = $true)][ValidateSet('A', 'B')][string]$Batch,
    [Parameter(Mandatory = $true)][string]$Repo,
    [Parameter(Mandatory = $true)][string]$Archive
)

$ErrorActionPreference = 'Stop'
$repoPath = (Resolve-Path $Repo).Path
$sourceDir = Join-Path $repoPath 'AIAssisted\frontend\BirkNext.Web.PlaywrightTests\Tests\Workflows'
$sourceClasses = Get-ChildItem $sourceDir -Filter '*.cs' -File |
    Where-Object { (Get-Content $_.FullName -Raw) -match '\[Browser(Fact|Theory)' } |
    ForEach-Object { $_.BaseName } | Where-Object { $_ -ne 'RealM2lbManualTestingTests' } | Sort-Object
$allClasses = @('RealM2lbManualTestingTests') + @($sourceClasses)
$half = [Math]::Ceiling($allClasses.Count / 2)
$classes = if ($Batch -eq 'A') { @($allClasses | Select-Object -First $half) } else { @($allClasses | Select-Object -Skip $half) }
$outDir = Join-Path $env:TEMP "birknext-wf-journeys-batch$Batch"
$consoleLog = Join-Path $outDir 'batch-console.log'
$exitFile = Join-Path $outDir 'batch-exit-code.txt'
New-Item -ItemType Directory -Force $outDir | Out-Null
Remove-Item $exitFile -Force -ErrorAction SilentlyContinue
$env:GIT_CONFIG_COUNT = '1'
$env:GIT_CONFIG_KEY_0 = 'safe.directory'
$env:GIT_CONFIG_VALUE_0 = $repoPath.Replace('\', '/')

try {
    & (Join-Path $repoPath 'scripts\run-workflow-tests.ps1') `
        -OutDir $outDir `
        -Database "birknext_wf_codex_$($Batch.ToLower())" `
        -M2lbArchive $Archive `
        -FrontendQuality `
        -Performance `
        -Classes $classes *> $consoleLog
    $code = $LASTEXITCODE
    if ($null -eq $code) { $code = 0 }
} catch {
    $_ | Out-String | Add-Content -LiteralPath $consoleLog
    $code = 1
}
Set-Content -LiteralPath $exitFile -Value $code -NoNewline
exit $code
