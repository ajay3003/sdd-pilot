<#
.SYNOPSIS
  Builds the two small M2LB ZIPs the «Brukerhistorier» journey (StoryStatusRealM2lbTests) imports, from the real M2LB.zip.

.DESCRIPTION
  M2LB-storystatus-v1.zip: a small cut of M2LB.zip with the same root layout and the same application identity (the archive is imported as
  «M2LB.zip», there is no root .sln), so the second import continues the first:
    - the root files README.md, CLAUDE.md, .gitignore, .order, nuget.config;
    - Frontend: M2LB.Frontend.slnx, README.md, CLAUDE.md, .order and the specifications 002-child-search-profile, 008-school-child-reports-page
      and 009-school-overview-page (spec.md, tasks.md and their other documents; 008 since 2026-12-13 so Manual Testing's board has more than
      10 stories and the section's pagination is exercised on real data);
    - Proxy: M2LB.Proxy.slnx, README.md, CLAUDE.md, .order, the source src/M2LB.Proxy.Api (so the import has a source analysis) and the
      specification 001-proxy-initial-setup.
    Everything else (other modules, pipelines, Terraform, tests, binaries) is left out. The stories keep their real, mixed task status.
  M2LB-storystatus-v2.zip: the same cut with the next version's task progress and one new story in each of two specifications:
    - Frontend/specs/009-school-overview-page (Manual Testing): every open task line («- [ ]») tagged [US1] or [US4] in tasks.md is ticked
      («- [X]»), so US1 and US4 become «US-oppgaver fullført»; a new «User Story 6 - Print the overview» with one acceptance scenario is added
      to spec.md (before «### Edge Cases») with one open task T045 [US6] in a new phase of tasks.md (before «## Dependencies»): a «Ny» story.
    - Proxy/specs/001-proxy-initial-setup (Technical Testing: M2LB's classification rule «Proxy/specs/*» is Teknisk): the open [US1] task
      (T012) and the Phase 2 task it depends on (T006) are ticked, so US1 becomes «US-oppgaver fullført»; a new «User Story 4 - Operator reloads the routes» with one acceptance scenario
      and one open task T030 [US4] is added the same way: a «Ny» story.
  Each file's line endings are kept. Rerunnable: the output files are replaced. The ZIPs contain real M2LB source: they are written next to
  this script (journey-data/story-status/, where only *.zip is git-ignored) and never committed. journey-data/ holds the .birknext-ignore
  marker, so Prosjektkilder never offers these ZIPs as Forslag (2026-12-13: before, they were written to AIAssisted/testdata/story-status/,
  inside the project folder BirkNext suggests ZIPs from). scripts/run-workflow-tests.ps1 runs this script itself when the ZIPs are missing or
  older than the M2LB.zip it was given.

.EXAMPLE
  .\build-storystatus-zips.ps1
.EXAMPLE
  .\build-storystatus-zips.ps1 -Source C:\src\BirkNext\AIAssisted\testdata\M2LB.zip -OutDir C:\src\BirkNext\journey-data\story-status
#>
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\..\AIAssisted\testdata\M2LB.zip'),
    [string]$OutDir = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (-not (Test-Path $Source)) { throw "M2LB.zip not found: $Source (pass -Source)." }
$Source = (Resolve-Path $Source).Path
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

$keepFiles = @('README.md', 'CLAUDE.md', '.gitignore', '.order', 'nuget.config',
    'Frontend/M2LB.Frontend.slnx', 'Frontend/README.md', 'Frontend/CLAUDE.md', 'Frontend/.order',
    'Proxy/M2LB.Proxy.slnx', 'Proxy/README.md', 'Proxy/CLAUDE.md', 'Proxy/.order')
$keepFolders = @('Frontend/specs/002-child-search-profile/', 'Frontend/specs/008-school-child-reports-page/', 'Frontend/specs/009-school-overview-page/',
    'Proxy/specs/001-proxy-initial-setup/', 'Proxy/src/M2LB.Proxy.Api/')
# The v2 edits per specification folder: the stories whose open tasks are ticked, and the new story (spec.md text, tasks.md phase).
$edits = @(
    @{ Folder = 'Frontend/specs/009-school-overview-page/'; Tick = '1|4'
       Story = @('### User Story 6 - Print the overview (Priority: P3)', '', 'A caseworker prints the overview of the month to bring it to a meeting.', '',
                 '**Why this priority**: Useful, but the page works without it.', '', '**Independent Test**: Open the overview, print it, and check the printout.', '',
                 '**Acceptance Scenarios**:', '',
                 '1. **Given** the overview of a month, **When** the caseworker prints it, **Then** the printout shows every row of the list without the filters', '', '---', '')
       Phase = @('## Phase 10: User Story 6 - Print the overview (Priority: P3)', '', '- [ ] T045 [US6] Print view of the overview with every row of the list', '', '---', '') },
    @{ Folder = 'Proxy/specs/001-proxy-initial-setup/'; Tick = '1'; Also = @('T006')
       Story = @('### User Story 4 - Operator reloads the routes (Priority: P3)', '', 'An operator changes a route and the proxy uses it without a restart.', '',
                 '**Why this priority**: Saves a redeploy, but the proxy works without it.', '', '**Independent Test**: Change a route in configuration and call it.', '',
                 '**Acceptance Scenarios**:', '',
                 '1. **Given** the running service, **When** an operator changes a route in configuration, **Then** the next request uses the new route without a restart', '', '---', '')
       Phase = @('## Phase 7: User Story 4 - Operator reloads the routes (Priority: P3)', '', '- [ ] T030 [US4] Reload the YARP routes when the configuration changes', '', '---', '') }
)
$utf8 = [System.Text.UTF8Encoding]::new($false)

function Test-Keep([string]$name) {
    if ($name.EndsWith('/')) { return $false }
    if ($keepFiles -contains $name) { return $true }
    foreach ($f in $keepFolders) { if ($name.StartsWith($f, [StringComparison]::Ordinal)) { return $true } }
    return $false
}

function Edit-V2([string]$name, [string]$text) {
    $nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
    foreach ($e in $edits) {
        if ($name -eq ($e.Folder + 'tasks.md')) {
            $ticked = [regex]::Replace($text, "(?m)^(\s*- )\[ \](?=.*\[US(?:$($e.Tick))\])", '$1[X]')
            if ($ticked -eq $text) { throw "No open task of the stories $($e.Tick) found in $name." }
            # An open task the ticked stories depend on (Proxy T012 'depends on T006'): without it the story is DependencyPending, not completed.
            foreach ($id in @($e.Also | Where-Object { $_ })) {
                $before = $ticked
                $ticked = [regex]::Replace($ticked, "(?m)^(\s*- )\[ \](?= $id )", '$1[X]')
                if ($ticked -eq $before) { throw "No open task $id found in $name." }
            }
            $at = $ticked.IndexOf('## Dependencies', [StringComparison]::Ordinal)
            if ($at -lt 0) { throw "'## Dependencies' not found in $name." }
            return $ticked.Insert($at, ($e.Phase -join $nl))
        }
        if ($name -eq ($e.Folder + 'spec.md')) {
            $at = $text.IndexOf('### Edge Cases', [StringComparison]::Ordinal)
            if ($at -lt 0) { throw "'### Edge Cases' not found in $name." }
            return $text.Insert($at, ($e.Story -join $nl))
        }
    }
    return $null
}

function New-Cut([string]$target, [bool]$v2) {
    if (Test-Path $target) { Remove-Item $target -Force }
    $src = [System.IO.Compression.ZipFile]::OpenRead($Source)
    $dst = [System.IO.Compression.ZipFile]::Open($target, [System.IO.Compression.ZipArchiveMode]::Create)
    $count = 0
    try {
        foreach ($e in $src.Entries | Sort-Object FullName) {
            if (-not (Test-Keep $e.FullName)) { continue }
            $reader = $e.Open(); $ms = [System.IO.MemoryStream]::new(); $reader.CopyTo($ms); $reader.Dispose()
            $bytes = $ms.ToArray()
            if ($v2) {
                $edited = Edit-V2 $e.FullName ($utf8.GetString($bytes))
                if ($null -ne $edited) { $bytes = $utf8.GetBytes($edited) }
            }
            $out = $dst.CreateEntry($e.FullName, [System.IO.Compression.CompressionLevel]::Optimal)
            $out.LastWriteTime = $e.LastWriteTime
            $w = $out.Open(); $w.Write($bytes, 0, $bytes.Length); $w.Dispose()
            $count++
        }
    }
    finally { $dst.Dispose(); $src.Dispose() }
    [pscustomobject]@{ File = $target; Entries = $count; Bytes = (Get-Item $target).Length }
}

New-Cut (Join-Path $OutDir 'M2LB-storystatus-v1.zip') $false
New-Cut (Join-Path $OutDir 'M2LB-storystatus-v2.zip') $true
