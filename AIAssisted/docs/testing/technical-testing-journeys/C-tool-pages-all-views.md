# C — Tool and common pages, every view

2026-12-11. Browser journeys (Playwright, Chromium) for the Technical Testing sidebar pages that had no journey yet: Integration Quality
Review, Dependency Review and Pipeline Review on the **real M2LB** (with its component M2LB.Common), and the common pages (All Modules,
System Settings, Logging) reached from the Technical Testing sidebar. Every step takes a screenshot, every test fails on any page error, and
each page's main view is checked for horizontal scroll at 390 px (with the elements that stick out named in the failure).

## Classes (new files)

| Class | Gate | What it covers |
|---|---|---|
| `IntegrationQualityReviewRealM2lbTests` | real M2LB + components | IQR views Review / Setup & evidence / Skolenærvær, subject selector, readiness, legacy `?view=`, `/extensions/skolenaervaer` redirect, reload keeps view, read-only run → report → export → back |
| `DependencyAndPipelineReviewRealM2lbTests` | real M2LB + components | Dependency Review landing, run, KPIs, all 12 sections, export, `?section=`; Pipeline Review 8 section tabs, export menu, `?view=security`, Testplans view + reload |
| `LoggingAndCommonPagesWorkflowTests` | plain `[BrowserFact]` | Technical Testing sidebar Verktøy/Felles order; All Modules, System Settings, Logging from the sidebar (workspace stays Technical Testing); Logging levels/live/trace by tab and `?view=`; level change stored after reload, then restored |

Both real-M2LB classes share `RealM2lb.EnsureCurrentAsync`: when M2LB is not the current project, it imports M2LB + M2LB.Common through
Project Sources in one go (same flow as `RealM2lbProjectSourcesTests`); otherwise it reuses the current M2LB.

## Runs

Runner command (run 1, test files only, after a publish-only run):

```
powershell -NoProfile -File C:\Users\ajaan\source\sdd-repos\BirkNext\scripts\run-workflow-tests.ps1 -OutDir "$env:TEMP\birknext-wf-C" -NoPublish
  -Filter "FullyQualifiedName~LoggingAndCommonPagesWorkflowTests|FullyQualifiedName~IntegrationQualityReviewRealM2lbTests|FullyQualifiedName~DependencyAndPipelineReviewRealM2lbTests"
  -M2lbArchive C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.zip
  -M2lbComponentArchives C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.Common.zip
```

`-Filter` (not `-Classes`) runs the three classes in one test process on one database, so M2LB is imported once (by whichever real-M2LB
class runs first) and the runner does not also run the long `RealM2lbManualTestingTests` first. `BIRKNEXT_PLAYWRIGHT_SHOTS` was set to
`%TEMP%\birknext-wf-C\shots` (run 1 copied to `shots-run1`).

| Run | What | Duration | trx outcome |
|---|---|---|---|
| 0 | Publish only (`-Filter FullyQualifiedName~ZzzNoSuchTestZzz`): publish + test build (the three new files compile) | 18:09–18:43 (34 min, publish 25 min on a loaded machine) | no tests, exit 0 |
| 1 | The three classes, `-NoPublish` | 18:44–19:06 (tests 11 min 44 s) | **1 passed, 2 failed** (both only on the 390 px horizontal-scroll check; every functional step passed) |
| 2 | Same, with a new publish after the two CSS fixes below | started 19:08 | see «Run 2» at the end |

## 1. IntegrationQualityReviewRealM2lbTests (run 1: FAILED on 390 px only, 4 min 00 s)

| # | Step | URL | Asserted | Observed | Screenshot | Result |
|---|---|---|---|---|---|---|
| 0 | M2LB current | /project-import | `pi-current-application` contains M2LB | already current (imported by the DR class 3 min earlier) | — | PASS |
| 1 | Review (default view) | /integration-quality-review | `iqr-views` visible, no `iqr-integrations-loading`, `iqr-view-review` aria-current=page, `iqr-group-coverage` visible, first two tabs review, setup-evidence | tabs: Review · Setup & evidence · Skolenærvær (pack applies to M2LB: yes). Active Target Environment QA (seeded) — no local environment had to be injected | c-iqr-01-review.png | PASS |
| 1b | 390 px | same | no horizontal scroll | none | — | PASS |
| 2 | Readiness | same | `iqr-readiness` or `iqr-zero-integrations` shown | state «Partially reviewable», headline «Can run with limitations», review «Partially reviewable», active tests «Blocked» | c-iqr-02-readiness.png | PASS |
| 3 | Subject selector | ?integration=… | ≥3 options; choosing one puts `integration=` in the URL; value kept after reload; «All» selectable | 17 options (1 catalog integration «Skolenærvær – Altinn report intake · HTTP/API» + 15 discovered HTTP/API + Service Bus relations + «All enabled integrations»). Chose the Skolenærvær integration → `?integration=7f44…%3Ahttpapi%3Askolen-rv-r-altinn-report-intake`, kept after reload; then «all» | c-iqr-03-subject.png | PASS |
| 4 | Setup & evidence | ?view=setup-evidence | URL has view=setup-evidence; `iqr-group-evidence`, `iqr-group-active-tests-view` visible; stages contain integration/binding/contracts/runtime; reload keeps the tab | stages integration: Configured · binding: «Source evidence: Available · needs binding» · contracts: Partially reviewable · runtime: (no pill); active execution «Not allowed»; reload kept the view | c-iqr-04-setup-evidence.png | PASS |
| 4b | 390 px | same | no horizontal scroll | **scrollWidth 613 > 390**: `button[iqr-delivery-toggle]` 613 px, its label + `disclosure-hint`, `button[iqr-test-data-toggle]` 570 px — the ReviewDisclosure toggles («Delivery readiness (pipeline source) · Integration and contract checks…», «Test data readiness · …») do not wrap because the kit `.ui-btn` is `white-space: nowrap` | c-390-iqr-setup-evidence.png | **FAIL → fixed (see Defects)** |
| 5 | Skolenærvær tab | ?view=skolenaervaer | `iqr-view-skolenaervaer` aria-current; `iqr-group-skolenaervaer` visible; reload keeps it | 1 936 characters of pack content; reload kept the view | c-iqr-05-skolenaervaer.png | PASS |
| 5b | 390 px | same | no horizontal scroll | none | — | PASS |
| 6 | Legacy `?view=` | ?view=… | the mapped tab is aria-current | overview→review, coverage→review, test-verify→setup-evidence, integrations→setup-evidence, extensions→setup-evidence, skolenærvær→skolenaervaer, no-such-view→review | — | PASS (7/7) |
| 7 | Old Skolenærvær route | /extensions/skolenaervaer?tab=historikk | redirects to `integration-quality-review?view=skolenaervaer&tab=historikk`, tab selected | exactly that URL | c-iqr-06-legacy-redirect.png | PASS |
| 8 | Run the read-only review | /integration-quality-review | `iqr-run` enabled; `iqr-result` visible | «Run review» → outcome «Completed with limitations», systems 2, topics 0, domains 6 of 10, findings 0, checks not assessed 9, runtime «Not verified» | c-iqr-07-report.png | PASS |
| 8b | Report at 390 px | same | no horizontal scroll | none | — | PASS |
| 9 | Export | same | download *.html containing «Integration» | integration-quality-review-2026-12-11.html, 19 246 characters | — | PASS |
| 10 | Back to setup | same | `iqr-views` back, no `iqr-result` | views back | c-iqr-08-back.png | PASS |
| — | Page errors | — | none | none | — | PASS |

## 2. DependencyAndPipelineReviewRealM2lbTests (run 1: PASSED, 5 min 54 s)

| # | Step | URL | Asserted | Observed | Screenshot | Result |
|---|---|---|---|---|---|---|
| 0 | Import M2LB + components | /project-import (Project Sources) | queue all Imported/AlreadyImported; current = M2LB | 172 s: M2LB.zip=Imported · M2LB.Common.zip=Imported | — | PASS |
| DR1 | Landing | /dependency-review | `dr-landing` visible, primary contains M2LB | snapshot 4ea2902f…; primary «M2LB project»; included []; offered to add: M2LB.Common (component); state «Not reviewed yet» | c-dr-01-landing.png | PASS |
| DR2 | Review M2LB | same | `dr-result` + `dr-landing-reviewed` visible | «Review M2LB's dependencies» → stored result in 10 s. KPIs: 1 repository · 617 dependency declarations · 94 NuGet packages · 51 Renovate rules · 3 need review | c-dr-02-result.png | PASS |
| DR3 | KPIs | same | rules KPI → section rules aria-current; findings KPI → findings | both | — | PASS |
| DR4 | Every section | same | sections exactly summary, automation, rules, findings, mapping, simulation, usage, versions, policy, scope, technical, history; each click → aria-current=true; automation shows `dr-automation`, summary `dr-summary` | labels: Summary · Automation · Update flow 14 · Findings 3 · Dependency mapping · Rule check · Usage · Version differences · Policy & updates · Source scope · Technical details · History. Result text per section: summary 1 023, automation 767, rules 14 982, findings 1 580, mapping 1 093, simulation 77 207, usage 20 068, versions 746, policy 1 877, scope 798, technical 1 869, history 497 characters | c-dr-03-section-{summary…history}.png (12) | PASS |
| DR4b | 390 px (summary) | same | no horizontal scroll | none | — | PASS |
| DR5 | Export | same | dependency-review-*.html containing M2LB | dependency-review-2026-12-11.html, 119 727 characters | — | PASS |
| DR6 | Deep link | /dependency-review?section=automation | automation aria-current, `dr-automation` visible on the stored review | yes | — | PASS |
| PR1 | Review view | /pipeline-review | `pr-page` aria-busy=false; page view review aria-current; `pr-tabs` visible | source «M2LB», status Partial, readiness Partial, provider Azure Pipelines | c-pr-01-review.png | PASS |
| PR1b | 390 px | same | no horizontal scroll | none | — | PASS |
| PR2 | Every section tab | same | tabs exactly overview, flow, gaps, tests, security, environments, dependencies, changes; each aria-selected=true; no placeholder; security shows `pr-security` | characters: overview 3 716, flow 7 439, gaps 2 756, tests 44 718, security 2 506, environments 10 311, dependencies 21 024, changes 1 877; no placeholder | c-pr-02-tab-{key}.png (8) | PASS |
| PR3 | Export menu | same | menu has ≥1 item | «HTML» | — | PASS |
| PR4 | ?view=security | /pipeline-review?view=security | security tab aria-selected | yes, 6 security checks | — | PASS |
| PR5 | Testplans view | /pipeline-review?view=testplans | URL, testplans aria-current, no `pr-tabs`, panel content shown | 0 plans · 0 cases (the panel's empty state). Note: the seeded «M2LB – Sikkerhetsskanning i pipelines» plan is not listed after a Project Sources import of M2LB in this fresh database — Part B (seeded testplans) owns that check | c-pr-03-testplans.png | PASS |
| PR5b | 390 px | same | no horizontal scroll | none | — | PASS |
| PR6 | Reload | same | testplans still aria-current, panel shown | kept | — | PASS |
| PR7 | Back to Review | /pipeline-review | `pr-tabs` visible | yes | — | PASS |
| — | Page errors | — | none | none | — | PASS |

## 3. LoggingAndCommonPagesWorkflowTests (run 1: FAILED on 390 px only, 1 min 26 s)

| # | Step | URL | Asserted | Observed | Screenshot | Result |
|---|---|---|---|---|---|---|
| 1 | Sidebar | /technical-testing (workspace Technical Testing) | Verktøy links in order api-quality-review, integration-quality-review, frontend-quality-review, performance-test-review, pipeline-review, dependency-review; Felles = all-modules, admin/system-settings, logging | exactly so | c-common-01-sidebar.png | PASS |
| 2 | All Modules (sidebar click) | /all-modules | URL; `am` visible; workspace select still Technical Testing; Felles link aria-current=page; no `nav-outside-view`; `am-workspace` says Technical Testing; Verktøy section = the same six tools in order | 61 of 61 modules; Verktøy section identical order | c-common-02-all-modules.png | PASS |
| 2b | 390 px | same | no horizontal scroll | none | — | PASS |
| 3 | System Settings (sidebar click) | /admin/system-settings | h1 visible; Technical Testing kept; link aria-current | «System Settings» | c-common-03-system-settings.png | PASS |
| 3b | 390 px | same | no horizontal scroll | none | — | PASS |
| 4 | Logging (sidebar click) | /logging | `logging-workspace`; Technical Testing kept; `lg-tab-levels` selected; default level shown; ≥1 area | default «Information», 7 areas, 0 stored entries | c-common-04-logging-levels.png | PASS |
| 4b | 390 px | same | no horizontal scroll | **scrollWidth 473 > 390**: `label.ui-select-field` / `select[lg-default-level].ui-select` 473 px — the kit Select is as wide as its longest option («Information — …description») | c-390-logging-levels.png | **FAIL → fixed (see Defects)** |
| 5 | Live log (tab) | /logging | `lg-live` visible; entries table or empty state | 0 entries, empty state; source line empty | c-common-05-logging-live.png | PASS |
| 5b | 390 px | same | no horizontal scroll | none | — | PASS |
| 6 | Unattended login trace (tab) | /logging | `lg-trace` visible; lines or empty state | no run yet | c-common-06-logging-trace.png | PASS |
| 6b | 390 px | same | no horizontal scroll | none | — | PASS |
| 7 | `?view=live`, `?view=trace` | /logging?view=… | tab selected, section visible, kept after reload, Technical Testing kept | both | — | PASS |
| 8 | Change a level | /logging?view=levels | Save enabled after change; «saved» notice; after reload the new value and Save disabled; restore + reload shows the original | Information → Debug: «Saved. The new levels apply now.»; after reload Debug; restored to Information (verified after reload) | c-common-07-logging-saved.png | PASS |
| — | Page errors | — | none | none | — | PASS |

Note: Logging tab clicks do not put `?view=` in the URL (the tabs are buttons), so a reload after a tab *click* returns to Log levels; a
reload of a `?view=` link keeps the view. Reported as an observation, not changed.

**Update 2026-12-13 (user: move Logging into System Settings).** Logging has no sidebar row any more: it is System Settings → Logging
(`/admin/system-settings?section=logging&tab=levels|live|trace`), and a tab click now puts `&tab=` in the address, so a reload keeps the
view. The old `/logging` (with `?view=`) redirects to the same section and tab. `LoggingAndCommonPagesWorkflowTests` now expects Felles =
all-modules, admin/system-settings, opens Logging from the System Settings menu, checks the address after each tab click and the old-address
redirects; `SystemSettingsSectionsWorkflowTests` opens each Logging tab by address and by `/logging?view=`. The rows above record the
2026-12-11 runs.

**Update 2026-12-13 (user-approved split of Logging).** The Logging section has no tabs any more; its parts live where they are used:

| Part | Address | Notes |
|---|---|---|
| Log levels (levels, seeded levels, stored logs) | `/admin/system-settings?section=logging` | link «Live log» to the Live log section |
| Live log | `/admin/system-settings?section=live-log` (Diagnostics group) | shown even when «Show Diagnostic Information» hides the Diagnostics group; link «Change log levels» |
| Unattended login trace | `/admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace` | «Last run — steps and screenshots», right below «Validate unattended login»; follows the unattended login, not the Logging switch |

Redirects: `/logging`, `/logging?view=levels` and `…section=logging&tab=levels` → Logging; `/logging?view=live`, `?tab=live` and
`…section=logging&tab=live` → Live log; `view=trace`, `tab=trace` → the unattended login trace. The Logging switch in Feature Visibility
shows or hides Logging and Live log. The sidebar search finds «Logging», «Live log» and «Unattended login trace» and opens each place.
`LoggingAndCommonPagesWorkflowTests` and `SystemSettingsSectionsWorkflowTests` cover the three places and every redirect.

## Defects found and fixed

1. **IQR Setup & evidence scrolls horizontally at 390 px.** `ReviewDisclosure`'s toggle is a kit `Button` (`.ui-btn { white-space: nowrap }`),
   so a long text + hint («Delivery readiness (pipeline source) · Integration and contract checks configured in pipelines · …») made the page
   613 px wide. Fix: `AIAssisted/frontend/BirkNext.Web/wwwroot/css/components.css` — `.ui-btn.disclosure-toggle` gets
   `white-space: normal; max-width: 100%` (affects every ReviewDisclosure: they wrap instead of widening the page).
2. **Logging → Log levels scrolls horizontally at 390 px.** The kit `Select` sized to its longest option (473 px).
   Fix: `AIAssisted/frontend/BirkNext.Ui/wwwroot/ui-kit.css` — `.ui-select-field { max-width: 100% }` and
   `.ui-text-input, .ui-select { max-width: min(40rem, 100%) }` (token-only CSS; desktop unchanged, never wider than its container).

No behaviour changed, so the user guide is unchanged.

## Changed files

- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/IntegrationQualityReviewRealM2lbTests.cs` (new; also holds the shared `RealM2lb` helper and the 390 px check)
- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/DependencyAndPipelineReviewRealM2lbTests.cs` (new)
- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/LoggingAndCommonPagesWorkflowTests.cs` (new)
- `AIAssisted/frontend/BirkNext.Web/wwwroot/css/components.css` (disclosure toggle wraps)
- `AIAssisted/frontend/BirkNext.Ui/wwwroot/ui-kit.css` (Select / text input never wider than their container)
- `AIAssisted/docs/testing/technical-testing-journeys/C-tool-pages-all-views.md` (this report)

## Run 2 (after the CSS fixes)

Command: as run 1 without `-NoPublish` (product CSS changed). Started 19:08.

Run 2: 19:08–19:49 (publish 22 min, tests 13 min). trx: **2 passed, 1 failed**.

| Class | Result | Notes |
|---|---|---|
| IntegrationQualityReviewRealM2lbTests | **PASSED** (4 min 10 s) | all steps as in run 1; the 390 px check of Setup & evidence now passes (fix 1 verified) |
| LoggingAndCommonPagesWorkflowTests | **PASSED** (1 min 22 s) | all steps as in run 1; the 390 px check of Log levels now passes (fix 2 verified) |
| DependencyAndPipelineReviewRealM2lbTests | **FAILED** (6 min 52 s) at DR4, section «usage» | see defect 3 — not caused by the CSS fixes (run 1 passed the same steps) |

Run 2 DR observations up to the failure: Project Sources import 307 s (M2LB + M2LB.Common Imported); landing «Not reviewed yet»; review in 4 s with
the same KPIs (1 repository, 617 declarations, 94 NuGet packages, 51 Renovate rules, 3 need review); KPI clicks PASS; sections summary,
automation, rules, findings, mapping, simulation opened (simulation now 80 552 characters vs 77 207 in run 1); the click on «Usage» timed out
(30 s). Screenshot: c-drpr-failure.png.

### Defect 3 (open, not fixed — reported)

**Dependency Review: after opening «Rule check» (section `simulation`), an invisible file input covers the section tabs.** Playwright:
`<input type="file" class="dr-file-input" data-testid="rc-log-file" aria-label="Choose a Renovate log file"> from <section data-testid="dr-policy-simulation"> subtree intercepts pointer events`
on `[data-testid=dr-section][data-section=usage]`. `DependencyReview.razor.css` line 12: `::deep .dr-file-input { position: absolute; inset: 0; opacity: 0; width: 100% }`
— the new Renovate-log input (`rc-log-file`) has no positioned (`position: relative`) wrapper of its own, so the transparent input stretches
over the nearest positioned ancestor and swallows clicks on the section nav (a user cannot switch sections by clicking either). Run 1
(publish at 18:09) passed the same step; the input appeared in the run 2 publish (19:08) from a concurrent change in the working tree that is
not mine. Suggested fix (owner of the Renovate-log upload): wrap the input in an element with `position: relative` (like the other
`dr-file-input` pickers) or use the kit file picker. Not fixed here: outside this journey's files and found at 19:50, after which no further
publish fitted before the deadline.

### Final status

- IQR (all views, run, report, export, legacy routes): PASSED in run 2.
- Logging + All Modules + System Settings from the Technical Testing sidebar: PASSED in run 2.
- Dependency Review + Pipeline Review: PASSED in run 1 (all 12 DR sections, all 8 Pipeline Review tabs, Testplans view, exports); FAILED in run 2
  on defect 3 (Dependency Review section tabs blocked by the `rc-log-file` input). Pipeline Review steps were not reached in run 2.
- Results: `%TEMP%\birknext-wf-C\results-run1.trx` (run 1), `%TEMP%\birknext-wf-C\results\selected.trx` (run 2); screenshots
  `%TEMP%\birknext-wf-C\shots-run1\` (run 1, 43 files) and `%TEMP%\birknext-wf-C\shots\` (run 2).

## 2026-12-12 — final hardening

| Class | Result | Notes |
|---|---|---|
| IntegrationQualityReviewRealM2lbTests | **PASSED** (run 2, 6 m 0 s) | run 1 failed in setup (M2LB chip not preselected) — fixed through `RealM2lbImport`; «already current» now checks the import's name |
| DependencyAndPipelineReviewRealM2lbTests | **PASSED** (run 2, 3 m 55 s) | same setup fix; DR-2 (file input over the tabs) verified fixed |
| LoggingAndCommonPagesWorkflowTests | **PASSED** (run 1) | Logging 390 px verified (kit CSS) |
| **IntegrationQualityReviewRecordRealM2lbTests (new)** | **PASSED** (run 1, 4 m 38 s) | below |

### IntegrationQualityReviewRecordRealM2lbTests — real recording against a local stand-in

Real M2LB + M2LB.Common imported through Project Sources; a Local Target Environment `pw-iqr-record-local` whose M2LB address is an
`HttpListener` stand-in for `POST /api/skole/v1/local/periods/{period}/lock-now` (first call 200 with `effectiveLockAt`, then 409).

| Step | Asserted | Observed | Screenshot |
|---|---|---|---|
| 1 | import; plan «Skolenærvær – API-kall ende til ende» exists with no IQR result yet | as asserted | — |
| 2 | «Kjør alle» is a dry run: `snt-record` inside `snt-dry-run` disabled, title mentions «tørrkjøring» (P4) | as asserted | `snt-dry-run.png` |
| 3 | lock period 2026-11 → `snt-lock-entry` `data-outcome=Locked`; the stand-in ledger holds the POST | as asserted | `iqr-rec-4-locked.png` |
| 4 | History → «Periodelås» row → Registrer → «Registrert 1», button disabled «Allerede registrert»; API: exactly 1 event by Integration Quality Review, Passed, origin Tool | as asserted | `iqr-rec-5-recorded.png` |
| 5 | reload → still 1 event; the button is restored from the server: disabled, «Allerede registrert» (2026-12-13, F2 in TEST-REPORT; before: enabled again and the server answered «allerede registrert») | as asserted (run 2026-12-13 10:48, birknext_wf_20261213_103845) | `iqr-rec-6-after-reload.png` |
| 6 | lock against a dead port (2026-10) → Failed; registered → 2 events, one Failed — an unreachable target is never a pass | as asserted | — |
| 7 | Testrapport: «kjørt av Integration Quality Review», never «kjørt i QA» | as asserted | `iqr-rec-8-report.png` |

Verification level: UI, Funksjonell, Data (API read-back, reload), Integrasjon against a **stand-in** only.
