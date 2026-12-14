# Content Integrity: code and UX audit (2026-12-14)

Request: overhaul System Settings › Diagnostics › Content Integrity and review the code behind it, the same way Explorer Text Coverage was done (078d3627, `explorer-text-coverage-audit-2026-12-14.md`). Model: the System Diagnostics overhaul (448b1699) and the Explorer Text Coverage panel.

## Code behind the page

| Piece | Where |
| --- | --- |
| Endpoint | `backend/BirkNext.Api/Controllers/MarkdownDiagnosticsController.cs`: `POST api/system-diagnostics/markdown/content-integrity/run` and (new) `…/content-integrity/run-current-project` |
| Service | `backend/BirkNext.Api/Services/MarkdownDiagnosticsService.cs`: `RunContentIntegrity`, (new) `AnalyzeIntegrity` (one file: ZIP bytes against the imported text, the shared tokenizer to the last line, the role's Explorer), `AppendConfiguredArchive` (acceptance ZIP) and (new) `AnalyzeCurrentProjectIntegrity` |
| Contracts | `shared/MarkdownDiagnosticsContracts.cs`: `ContentIntegrityDocument` (appended: `SourceOrigin`, `ReadByImport`, `ArchiveCompared`, `ExtractorCompleted`), `ContentIntegrityRun` (appended: `CurrentProjectStatus`, `CurrentProjectNote`), (new) `ContentIntegrityRequest` and `ContentIntegrityAssessment` |
| Page | `frontend/BirkNext.Web/Components/Admin/ContentIntegrityPanel.razor` (new) and `Services/ContentIntegrityPresentation.cs` (new), hosted by `Pages/Admin/SystemSettings.razor` |
| Acceptance | `BirkNext.Web.PlaywrightTests/RealProjectAcceptance/Features/QualityAndSecurityFeatures.cs` (`diag-content-integrity`) |

## Status rule

`ContentIntegrityAssessment` decides every document, source and run status through the shared readiness engine (`shared/ReadinessEngine.cs`):

| Fact | Kind | Status |
| --- | --- | --- |
| The imported text differs from the ZIP text (after line-ending and BOM normalisation) | Blocker | Fail |
| The tokenizer or the role's Explorer stopped before the last line | Blocker | Fail |
| The bounded import reader skipped the file (size or count limit) | Limit; the file is «Not checked» and its source «Partly checked» (warning) | never Pass |
| No ZIP to compare with (current project) | Limit | Limited («Passed with limits», named) |
| Unclosed code fence (read to the end, the rest read as code) | Limit | Limited |
| Same text in other bytes (line endings, BOM, Windows-1252 stored as UTF-8) | Info | Pass |
| No file checked | Limit | never Pass |

## Findings and fixes

| # | Finding | Severity | Fix | Test |
| --- | --- | --- | --- | --- |
| C1 | **«Partial» for the same text.** A file whose bytes differed only in line endings, BOM or Windows-1252 → UTF-8 was `Partial`, and so was the run. Redder than its details: the text is the same. | Status honesty | Info fact; the file passes with «Same text (line endings or BOM differ)» / «Same text (stored as UTF-8)». | `ContentIntegrityAssessmentTests.The_same_text_in_other_bytes_is_information_not_partial`, `ContentIntegrityServiceTests.The_same_text_in_other_bytes_is_information_not_partial`, `ContentIntegrityPanelTests.The_same_text_in_other_bytes_passes…` |
| C2 | **A file the import reader skipped was «Partial».** Nothing about it was compared; «Partial» did not say so, and it counted as a «Markdown file checked» with a parser warning. | Status honesty | `ReadByImport = false`; a named Limit; the file says «Not checked», its source and the summary «Partly checked» (warning), never a pass and never a failure. | `A_file_the_import_skipped_is_a_named_limit…`, `A_file_the_import_skipped_is_partly_checked_never_a_pass` |
| C3 | **The acceptance-ZIP status was judged over the built-in samples too** (`docs.Any(...)` ran over samples + ZIP). | Defect (samples mixed into real-project results) | Judged on the ZIP's files only; `OverallStatus` stays over everything. The acceptance feature now counts only the ZIP's own files (`sourceOrigin == ConfiguredArchive`); it counted the 5 samples into «markdown files» and a skipped file as a «canonical mismatch». | `The_zip_status_is_judged_on_the_zip_files_only…` |
| C4 | **A ZIP without Markdown passed** (status computed over the samples only). | Status honesty (empty input as Pass) | `NotRun` with «nothing was compared»; the row says «Nothing to check». | `A_zip_without_markdown_is_not_run_not_pass`, `A_zip_without_markdown_is_nothing_to_check_not_a_pass` |
| C5 | **Half-analysed ZIP left in the run.** ZIP documents were added one by one; an exception half-way left some beside a «failed safely» note. | Defect | Collected first, added only when the whole ZIP was analysed. | `An_unreadable_zip_fails_and_adds_no_half_results` (rejection path); the mid-archive path by inspection |
| C6 | **A data model in the ZIP was never run through its Explorer.** Roles came from `WorkspaceArtifactType.ToString()` («DataModel»), which matched no Explorer, so an Explorer crash could not show. Files the classifier only guessed («needs review») were run through an Explorer they may not be. | Defect | Role «Data Model»; only DETECTED roles get an Explorer; others are «Not an Explorer document». New `ExtractorCompleted` (null when not an Explorer document). | `A_data_model_in_the_zip_is_read_by_its_explorer` |
| C7 | **Wrong count: «warnings».** The run's `ParserWarnings` counted the Windows-1252 note and the «not captured» reason as parser warnings. | Wrong count | Counts reader/Explorer warnings of read files only. | `A_windows_1252_note_is_not_counted_as_a_parser_warning`, `A_windows_1252_note_and_a_skipped_file_are_not_parser_warnings…` |
| C8 | **Wrong label: «potential truncations»** lumped «changed by the import» and «not read to the end». | Wording | Separate facts and labels; the count tag is «N changed or cut off»; the label says which («Changed by the import», «Not read to the end (stopped at line N)», «Plan Explorer stopped»). | `Labels_are_plain_words…` |
| C9 | **Sample markers on real files.** «START no · MIDDLE no · END no» showed on every ZIP file (the markers exist only in the samples). | Wording (redder than details) | Markers only in the samples' technical details («start kept · middle kept · end kept»). | `ContentIntegrity_RendersRawCanonicalAndParserEvidence` (updated) |
| C10 | **Raw enum names on screen:** `Pass`, `Partial`, `NotRun`, `Exact`, `NormalizedEquivalent`, `Mismatch`, `NotCapturedByImportReader`, `DataModel`, `Unclassified`. | Wording | Plain labels; raw names only in tooltips («(Mismatch · Fail)») and the collapsed Technical details. | `Labels_are_plain_words…`, `Real_projects_say_what_to_do…` |
| C11 | **«Real-project acceptance: NotRun» gave no next step.** | Wording | «Acceptance ZIP: Not configured…» with where to set `ProjectCompatibility:AcceptanceArchivePath`; a new «Current project» row with «Check the current project» / «Import a project». | `Real_projects_say_what_to_do…` |
| C12 | **Huge unpaginated table.** Every file of an acceptance ZIP (hundreds) rendered at once, seven columns wide (horizontal scroll at 390 px). | Performance / layout | One kit Details per source, rows only while open, kit Table (Compact) 25 per page, problems first; stacked rows at 390 px. | `Long_lists_are_paginated`, Playwright `ContentIntegrityWorkflowTests` |
| C13 | **An empty or unreadable answer cleared the results** (`_contentIntegrityRun = null` on an empty answer; a JSON error or timeout escaped unhandled). | Flicker / defect | A rerun keeps the shown results; an empty, failed or unreadable answer shows a kit Alert above the previous results. | `A_failed_rerun_keeps_the_previous_results_and_says_so`, `A_rerun_keeps_the_shown_results…` |
| C14 | **Default filter.** There was no filter; a list of passing files hid the few problems. | UX | Kit Select defaulting to «Needs attention» (failed, not checked, passed with a limit); a healthy source says so and offers «Show all files». | `The_default_filter_is_needs_attention…`, `A_healthy_source_says_nothing_needs_attention…` |

Checked and not a defect: the samples' parser-EOF check used the source line count rather than the stored one (equal for the samples, which match byte for byte); it now uses the stored text, which is what the reader reads, in one shared `AnalyzeIntegrity`.

## UI

One plain line, a closed «How to read this page» (five stages as a kit StageChain legend, the labels as a kit DescriptionList), a kit StatusSummary with the headline from the counts and count tags, «Run check» (kit Button, busy, tooltip, disabled with its reason) under it, «Real projects» kit CheckRows with fixes, kit Select + SearchInput, one kit Details per source, kit Table (Compact) with kit Pagination, kit Tag labels with tooltips, a kit StageChain per file and the hashes/sizes/raw statuses in a collapsed kit DescriptionList, «Technical details» of the run last and closed. English. The UI-template baseline went down (SystemSettings raw-button 10 → 9).

Kit addition: **DescriptionList** (terms and values; Mono values wrap anywhere; Dense; stacks at 560 px) with a UiGallery entry and `DescriptionListTests`.

## Not run

The full suites and the Playwright journey `ContentIntegrityWorkflowTests` were written, not run (only the new and affected unit/bUnit classes ran). No real environment was called.
