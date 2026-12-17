param(
    [Parameter(Mandatory = $true)][string]$FirstOutDir,
    [Parameter(Mandatory = $true)][string]$SecondOutDir,
    [string]$StopFile,
    [int]$IntervalSeconds = 10,
    [switch]$Watch
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$sourceDir = Join-Path $repo 'AIAssisted\frontend\BirkNext.Web.PlaywrightTests\Tests\Workflows'
$reportPath = Join-Path $PSScriptRoot 'full-workflow-journey-report.md'
$sourceClasses = Get-ChildItem $sourceDir -Filter '*.cs' -File |
    Where-Object { (Get-Content $_.FullName -Raw -Encoding UTF8) -match '\[Browser(Fact|Theory)' } |
    ForEach-Object { $_.BaseName } | Where-Object { $_ -ne 'RealM2lbManualTestingTests' } | Sort-Object
$classes = @('RealM2lbManualTestingTests') + @($sourceClasses)
$half = [Math]::Ceiling($classes.Count / 2)
$records = [System.Collections.Generic.List[object]]::new()

for ($i = 0; $i -lt $classes.Count; $i++) {
    $name = $classes[$i]
    $batch = if ($i -lt $half) { 'A' } else { 'B' }
    $path = Join-Path $sourceDir "$name.cs"
    $source = if (Test-Path $path) { Get-Content $path -Raw -Encoding UTF8 } else { '' }
    $summaryMatch = [regex]::Match($source, '(?s)///\s*<summary>\s*(.*?)///\s*</summary>')
    $summary = if ($summaryMatch.Success) {
        $plain = $summaryMatch.Groups[1].Value -replace '(?m)^\s*///\s?', ''
        $plain = $plain -replace '<see cref="([^"]+)"\s*/>', '$1'
        $plain = $plain -replace '<[^>]+>', ''
        [System.Net.WebUtility]::HtmlDecode(($plain -replace '\s+', ' ')).Trim()
    } else { 'No class-level summary is present in the test source.' }
    $methodMatches = [regex]::Matches($source, '(?s)\[Browser(?:Fact|Theory)(?:[^\]]*)\]\s*public\s+(?:(?:async|virtual|sealed)\s+)*Task(?:<[^>]+>)?\s+(\w+)\s*\(')
    $methods = @($methodMatches | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    if ($name -eq 'RealM2lbManualTestingTests' -and $methods.Count -eq 0) { $methods = @('A_tester_goes_from_the_M2LB_archive_to_an_Azure_DevOps_import_file') }
    $stepMatches = [regex]::Matches($source, 'RunAsync\(\s*"([^"]+)"')
    $steps = @($stepMatches | ForEach-Object { [System.Net.WebUtility]::HtmlDecode($_.Groups[1].Value) } | Select-Object -Unique)
    $records.Add([pscustomobject]@{ Name = $name; Batch = $batch; OutDir = $(if ($batch -eq 'A') { $FirstOutDir } else { $SecondOutDir }); Summary = $summary; Methods = $methods; Steps = $steps })
}

function Get-JourneyStatus($record) {
    $logName = if ($record.Name -eq 'RealM2lbManualTestingTests') { 'tests-real-m2lb.log' } else { "tests-$($record.Name).log" }
    $log = Join-Path $record.OutDir "logs\$logName"
    $batchExit = Join-Path $record.OutDir 'batch-exit-code.txt'
    if (-not (Test-Path $log)) {
        if (Test-Path $batchExit) { return [pscustomobject]@{ State = 'Not run'; Detail = 'Batch ended before this journey started'; Log = $log } }
        return [pscustomobject]@{ State = 'Pending'; Detail = 'Not started'; Log = $log }
    }
    $tail = (Get-Content $log -Tail 160 -Encoding UTF8 -ErrorAction SilentlyContinue) -join "`n"
    $total = [regex]::Match($tail, 'Total:\s*(\d+),\s*Errors:\s*(\d+),\s*Failed:\s*(\d+),\s*Skipped:\s*(\d+)')
    if ($total.Success) {
        $count = [int]$total.Groups[1].Value; $errors = [int]$total.Groups[2].Value
        $failed = [int]$total.Groups[3].Value; $skipped = [int]$total.Groups[4].Value
        $state = if ($failed -gt 0 -or $errors -gt 0) { 'Failed' } elseif ($count -gt 0 -and $skipped -eq $count) { 'Skipped' } else { 'Passed' }
        return [pscustomobject]@{ State = $state; Detail = "$count total; $failed failed; $skipped skipped"; Log = $log }
    }
    if (Test-Path $batchExit) { return [pscustomobject]@{ State = 'Incomplete'; Detail = 'Batch ended without final xUnit totals'; Log = $log } }
    return [pscustomobject]@{ State = 'Running'; Detail = 'Log created; result pending'; Log = $log }
}

function Write-Report {
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('# Full Playwright workflow run - manual repeat guide')
    $lines.Add('')
    $lines.Add("Updated: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')")
    $lines.Add('')
    $lines.Add('## Run setup'); $lines.Add('')
    $lines.Add("- Scope: $($records.Count) workflow journey classes, including the opt-in archive journey in Batch A.")
    $lines.Add('- Data: `testdata/codex/M2LB.zip`, a local copy; the supplied archive remains in AIAssisted/testdata.')
    $lines.Add('- Execution: isolated local API and web instances, independent databases, and local stand-ins. No real QA or external identity/provider service is called.')
    $lines.Add('- Sleep handling: system sleep is temporarily held off while the batches run; the helper restores normal sleep when both batches exit.')
    $lines.Add('- Manual use: follow each class summary and complete its ordered JourneySteps checklist with synthetic accounts and local stand-ins.')
    $lines.Add('- Run note: the initial parallel batches produced 102 cases: 62 passed, 9 failed, 31 skipped. Batch A/B overlapped and competed for CPU, so the recorded timeouts must be checked in a serial rerun before treating them as product defects.')
    $lines.Add('- Opt-in note: Frontend Quality and Performance were skipped because the batch launcher omitted `-FrontendQuality` and `-Performance`. The runner has local stand-ins for both; the corrected launcher now passes both switches.')
    $lines.Add('')
    foreach ($batchName in 'A', 'B') {
        $batchRecords = @($records | Where-Object Batch -eq $batchName)
        $lines.Add("## Batch $batchName"); $lines.Add('')
        $lines.Add('| Journey | Status | Result |'); $lines.Add('|---|---|---|')
        foreach ($record in $batchRecords) {
            $status = Get-JourneyStatus $record
            $lines.Add("| $($record.Name) | $($status.State) | $($status.Detail) |")
        }
        $lines.Add('')
        foreach ($record in $batchRecords) {
            $status = Get-JourneyStatus $record
            $lines.Add("### $($record.Name)"); $lines.Add('')
            $lines.Add(('**Run status:** {0} - {1}.' -f $status.State, $status.Detail))
            $lines.Add(('**Log:** `{0}`' -f $status.Log)); $lines.Add('')
            $lines.Add('**Test method(s):**')
            if ($record.Methods.Count -gt 0) { foreach ($method in $record.Methods) { $lines.Add(('- `{0}`' -f $method)) } }
            else { $lines.Add('- No BrowserFact method signature was extracted; follow the class summary and steps below.') }
            $lines.Add(''); $lines.Add('**What this journey covers:**'); $lines.Add(''); $lines.Add($record.Summary); $lines.Add('')
            $lines.Add('**Manual repeat steps:**')
            if ($record.Name -eq 'RealM2lbManualTestingTests') {
                foreach ($step in @(
                    'Import the local M2LB ZIP into the isolated app; confirm the import completes and leads to Manual Testing.',
                    'Open Finn og forstaa. Confirm the monorepo requires an explicit module choice and has no silently selected module.',
                    'Choose SkoleService (or set BIRKNEXT_M2LB_MANUAL_MODULE); choose a feature/specification if the module offers several.',
                    'Read the discovered requirements, expanding the requirements section if it is folded; confirm requirement text is rendered as readable text.',
                    'Confirm scenarios appear for the selected specification.',
                    'Open advanced test plan suggestions and discover candidates; confirm discovery completes and does not repeat on reload.',
                    'Select three scenarios and prepare them as test cases.',
                    'Open the first prepared case; add a Norwegian test step, fill expected results, and record the observation method.',
                    'Save the draft and approve the case; confirm the approved state is shown.',
                    'Open the draft transfer view, set the area path to M2LB\\Manuell test, and confirm export readiness.',
                    'Download the XLSX and inspect it locally; confirm the test step and area path are present. Do not upload it to Azure DevOps.'
                )) { $lines.Add("- [ ] $step") }
            }
            elseif ($record.Steps.Count -gt 0) { foreach ($step in $record.Steps) { $lines.Add("- [ ] $step") } }
            else { $lines.Add('- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.') }
            $lines.Add('')
        }
    }
    $lines.Add('## Results notes'); $lines.Add('')
    $lines.Add('- Status updates as each test log is written and xUnit records final totals.')
    $lines.Add('- Failure assertions and screenshot paths are available in each linked per-class log.')
    [System.IO.File]::WriteAllText($reportPath, ($lines -join "`n") + "`n", [System.Text.UTF8Encoding]::new($false))
}

do {
    Write-Report
    if (-not $Watch) { break }
    $finished = @($records | Where-Object { (Get-JourneyStatus $_).State -in @('Passed', 'Failed', 'Skipped', 'Not run', 'Incomplete') }).Count
    if (($StopFile -and (Test-Path $StopFile)) -or $finished -ge $records.Count) { break }
    Start-Sleep -Seconds ([Math]::Max(5, $IntervalSeconds))
} while ($true)
