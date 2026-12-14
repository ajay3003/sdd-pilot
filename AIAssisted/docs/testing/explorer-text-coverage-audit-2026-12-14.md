# Explorer Text Coverage: code and UX audit (2026-12-14)

User request: «This page needs an overhaul like System Diagnostics… Maybe we will also need to see if the code behind it needs changes.»
System Settings › Diagnostics › Explorer Text Coverage. Model: the System Diagnostics overhaul (448b1699) and Frontend Testing Capabilities (e48bf97f).

## Code behind the page

| Piece | Where |
| --- | --- |
| Endpoint | `backend/BirkNext.Api/Controllers/MarkdownDiagnosticsController.cs`: `POST api/system-diagnostics/markdown/explorer-coverage/run` and (new) `…/run-current-project` |
| Service | `backend/BirkNext.Api/Services/MarkdownDiagnosticsService.cs`: `RunExplorerCoverage`, `AnalyzeCoverage` (per block: tokenizer, production role parser, projection provenance), `AnalyzeConfiguredCoverage` (acceptance ZIP) and (new) `AnalyzeCurrentProject` |
| Contracts and shared classification | `shared/MarkdownDiagnosticsContracts.cs`: `CoverageClassification`, `CoverageEvidenceStatus` per stage (source, parser, extractor, page model, render), `ExplorerCoverageRenderEvidence.Apply` (browser evidence) and (new) `ExplorerCoverageAssessment` |
| Page | `frontend/BirkNext.Web/Components/Admin/ExplorerTextCoveragePanel.razor` (new) and `Services/ExplorerTextCoveragePresentation.cs` (new), hosted by `Pages/Admin/SystemSettings.razor` |

## Findings and fixes

| # | Finding | Severity | Fix | Test |
| --- | --- | --- | --- | --- |
| F1 | **«Partial» with 0 missing.** `AnalyzeCoverage` set `Partial` whenever a structured block had no browser evidence. The backend never has browser evidence, so every document, and the run, said «Partial» beside «0 missing». The status was redder than its details. | Status honesty | One shared `ExplorerCoverageAssessment` decides through the readiness engine. Missing, not shown in the browser, or shown twice is a Blocker (`Fail`). Render not checked and unexpected elements in the page are a Limit, and the new `DiagnosticStatus.Limited` is appended, so the older numbers are unchanged. Unsupported and ignored blocks are Info. The UI says «Passed with limits» and names the limit. | `ExplorerCoverageAssessmentTests`, `MarkdownDiagnosticsServiceTests.ExplorerCoverage_NothingMissingWithRenderNotChecked_IsLimitedNeverPartial` |
| F2 | **Unsupported blocks made a file «Partial».** Unsupported has its own reason and is not a coverage gap. | Status honesty | Unsupported and Ignored are Info facts and never lower a pass. | `Unsupported_and_ignored_are_information_and_do_not_lower_a_pass` |
| F3 | **Inconsistent render rule.** Only structured blocks counted as render-unverified. Direct blocks (which never have block-level DOM identity) were ignored, so a document with only direct blocks said Pass with no evidence. | Status honesty | The assessment counts every represented block whose render stage is not checked. | `Nothing_missing_with_render_not_checked_is_limited…` |
| F4 | **Stale status after browser evidence.** `ExplorerCoverageRenderEvidence.Apply` kept the old status unless a block failed. A document whose every block was then seen in the browser still said «Partial». | Defect | `Apply` decides the status again from the updated blocks. | `ExplorerRenderEvidenceTests` (intent kept: classifications and counts are unchanged; the status is now `Pass`) |
| F5 | **The acceptance-ZIP status was judged over the built-in samples too.** `missing` and the «any Partial» check ran over the whole document list (samples and ZIP). | Defect | The ZIP status is judged on the ZIP documents only. | `ExplorerCoverage_TheZipStatusIsJudgedOnTheZipDocumentsOnly` |
| F6 | **A ZIP with no Explorer document passed.** Analysing 0 candidates reported `Pass` («Analyzed 0 …»). | Status honesty | Now `NotRun` with «nothing was measured». | `ExplorerCoverage_AConfiguredZipWithoutExplorerDocumentsIsNotRunNotPass` |
| F7 | **Half-analysed ZIP left in the run.** ZIP documents were added one by one. A failure half-way left some of them in the run beside a «failed safely» note. | Defect | They are collected first and added only after the whole ZIP was analysed. | By inspection; the failure path needs a parser exception, which the fixtures cannot provoke. |
| F8 | **«across 5 Explorer roles» counted documents, not roles.** With a ZIP, the line said «across 37 Explorer roles». | Wording | The headline says «5 Explorer roles checked», or «12 files in 5 Explorer roles checked», from distinct roles. | `A_checked_current_project_is_its_own_group_and_row` |
| F9 | **Raw enum names on screen.** Examples: `NotRun`, `RepresentedDirectly`, `NotVerified`, `NotApplicable` (render label). | Wording | Plain labels: «Shown as is», «Shown as structure», «Ignored (separator line)», «Not supported (code block in a tasks file)», «Missing (no place in the Explorer)». Raw names appear only in tooltips and the collapsed Technical details. | `Labels_are_plain_words…`, `Real_projects_say_what_to_do…` |
| F10 | **«Real-project candidate coverage: NotRun» gave no next step.** | Wording | «Acceptance ZIP: Not configured: only the built-in samples were checked», with where to set it: `ProjectCompatibility:AcceptanceArchivePath`, for example `AIAssisted\testdata\M2LB.zip`. A new «Current project» row has «Check the current project». | `Real_projects_say_what_to_do…`, `Without_an_imported_project_the_fix_is_to_import_one` |
| F11 | **773 rows rendered at once per file, in every file.** The default filter was «Missing», so the default view showed empty tables. | Performance | The filter defaults to «Needs attention». Rows render only while a group is open, problems come first, and pages hold 25 rows (kit Pagination). Files are paged too, 10 per source, for large ZIPs. | `The_default_filter_is_needs_attention`, `Long_lists_are_paginated`, `Missing_blocks_fail…` (a closed group renders no rows) |
| F12 | **A failed or empty rerun cleared the results** (`_coverageRun = null` on an empty answer). | Flicker | A rerun keeps the shown results until new ones arrive; an error shows a kit Alert above them. | `A_rerun_keeps_the_shown_results…` |

### Current project (new, local only)

«Check the current project» sends the Explorer documents imported in this browser session to the local API: at most one per role, each at most 2,000,000 characters, file name only. The API analyses them in memory, adds them to the run as origin `CurrentProject` and stores nothing. Invalid input gets HTTP 400 with the reason, or `CurrentProjectStatus = Fail` with the reason at the service. Previews are kept because the same browser already shows this text. Acceptance-ZIP previews are still suppressed.

## UI changes (Diagnostics layout)

1. One plain line, then a closed **How to read this page**. It covers the five stages (with a StageChain legend), the labels and «Passed with limits». The explanation sits above the action.
2. A kit **StatusSummary**. The headline comes from the counts, for example «5 Explorer roles checked · 2,436 blocks · nothing missing · 1 not supported · render not checked (no browser evidence)». The count tags are files, shown, missing, not supported, ignored and render not checked. **Run check** (kit Button, Busy, tooltip) sits right under them.
3. **Real projects**: kit CheckRows for «Current project» (with «Check the current project», or «Import a project») and «Acceptance ZIP» (where to configure it).
4. Filter (kit Select, default «Needs attention») and kit SearchInput (text, block type or line).
5. Groups by source (Current project, Acceptance ZIP, Built-in samples). There is one kit Details per file with role and status tags and a one-line summary. It is open only when the file fails, and the person's choice survives a rerun. Inside: a CheckRow summary with count tags, then a kit Table (Compact) with columns Lines | Text | Shown as | Stages, plus kit Pagination. Each row has a kit StageChain and a closed «Technical details» (reason, destination, rule, root cause, block id, fingerprint, projection ids).
6. **Technical details** of the run (run id, timings, raw statuses, browser render evidence) are collapsed, last.
7. At 390 px the block table becomes stacked cards (no horizontal scroll).

## Kit additions

- **StageChain** (`BirkNext.Ui/Components/StageChain.razor`, `StageState.cs`, CSS in `ui-kit.css`, UiGallery entry, `StageChainTests`). It shows the stages one item passes through as small kit Icons joined by a line. The states are Done (green tick), Missing (red), Not checked (empty circle) and Not applicable (dash), so a chain is readable without colour. Each icon's accessible name and hover text say the stage and its state. ShowNames turns it into a legend.

## Tests written

- bUnit: `ExplorerTextCoveragePanelTests` (headline from counts; pass with a named limit, never Partial or red; missing fails and opens; default «Needs attention»; empty file with «Show all blocks»; pagination; search; plain labels and raw names only in tooltips; groups open only with problems and choices kept across a rerun; rerun keeps results with disabled-reason tooltip; nothing before the first run; real-project rows; current project as its own group; kit only), `StageChainTests`, `ExplorerCoverageAssessmentTests`. Updated: `SystemSettingsEnvironmentDiagnosticsTests` (two tests, same intent, new markup) and `ExplorerRenderEvidenceTests` (F4).
- Backend: five new `MarkdownDiagnosticsServiceTests` (F1, current project, invalid input, empty ZIP, ZIP scope).
- Playwright (written, not run): `ExplorerTextCoverageWorkflowTests`. It checks the explanation above Run, the headline against the groups, groups open exactly when failing, no «Partial», StableRender, that a rerun keeps the groups, «All blocks» paging, stage chains and technical details, and no horizontal scroll at 1440 and 390 px. It takes screenshots.
- The UI template baseline is lowered: SystemSettings raw-button 11 → 10.

## Left open

- Browser render evidence is still attached only by the Playwright render acceptance (`RealM2lbRenderAcceptance`). The page cannot launch a browser, so «Shown in browser» stays «not checked» here by design.
- Content Integrity (the sibling page) still uses the old card with a raw table. It is a candidate for the same treatment.
