# Page layout audit — setup above the action (2026-12-13)

Rule (user, 2026-12-13): on every page or panel with a main action (Run, Import, Record, Check, Prepare, Export …), everything that
configures or explains the action — target, sign-in, what will be checked, readiness, what will not be covered and why, scope — is
ABOVE the action button. Only progress, results, history and findings come after it. Long or advanced setup is collapsed with a
one-line summary so it does not bury the action.

Shared pattern added: **`ActionBar`** in BirkNext.Ui (listed in UiGallery, `data-ui-component="ActionBar"`): the main button(s), a one-line
summary of what pressing it does, and «why it is disabled» next to the button. It marks the boundary: setup above it, results below it.
`DiagnosticPageRenderer` got `ContentAfterStatus` so a settings card whose status explains the action (Maintenance) can show the status first.
Collapsing uses the existing kit `Details` / `ReviewDisclosure`.

Status: **fixed here** = changed in this round · **fixed (round 2)** = an open row fixed in the second pass the same day (user: «you suggest
and fix») · **left for X** = another agent owns the file now · **OK** = already complies (or the remaining text is a one-line note beside the
button, the ActionBar pattern) · **kept (decision)** = checked and deliberately not changed, with the reason.

## Tool pages

| Page / panel | Problem | Fix | Status |
|---|---|---|---|
| API Quality Review › Review real calls (`ApiQualityReview.razor`) | ~270 lines of setup after «Run API Quality Review»: target/API targets/access strip, API target cards, Review coverage, Known limitations, Optional active checks, Technical setup & diagnostics; «View readiness details», readiness help and the fix link after the run row | Order now: steps → target/scope/access → API targets → coverage → known limitations → optional active checks → technical setup (collapsed) → run decision (readiness, sign-in, capabilities, help, readiness details) → Run row → error/results | fixed here |
| AQR › Review real calls — «Real calls» workspace and «Seen in real use» above the run decision | They are their own tool (captured calls, verdicts), placed first on purpose (user, 2026-12-10, «captured and saved calls first»); not setup for Run | Kept at the top (user, 2026-12-13: keep «real calls / Seen in real use» first) | kept (decision) |
| AQR › duplicated «what is limited» (readiness sentence, readiness details, target cards, coverage details, Known limitations) | Said up to five times | Checked in round 2: the five places carry different facts, not the same text — readiness details hold items no other place has (authenticated-context warning, «unmatched operations need manual review» for GraphQL), the target cards are per target, coverage details per check domain, Known limitations the contract/schema list, the readiness sentence a count. A pointer replacing «Informational» lost those facts (7 bUnit tests caught it), so it was reverted | kept (decision) |
| AQR › Automated testplans (`ApiTestPlansPanel.razor`) | «Run all cases that can run» was inside the collapsible case list (closed when no case can run yet); «Last run» summary above the button; «cases that cannot run» after it (kept there: it is part of the case list, and the journey picks the runnable copy first) | Run all in a kit `ActionBar` (summary + why disabled) outside the case list; progress, «Last run» and the case list (with its own filter/search) after it | fixed here |
| AQR › Contract checks › Tests (`ContractTesting.razor`) | Sign-in per API area and Run options after «Run selected» | Moved above the run bar; test table (selection) stays below the bar (selection-list pattern) | fixed here |
| AQR › Contract checks › Import from Source Analysis | Versioning note after «Import selected» | Moved above the bar | fixed here |
| AQR › Contract checks › Import file/URL, Chains, Configure | — | — | OK |
| AQR › Contract checks — duplicates («Runs against» twice; base-path override in two places) | Duplicate explanation | «Runs against» removed from the stats strip (the Target Environment card right below names it with type and URL); the per-run base path override moved from the Target Environment card into «Run options» beside the other run options (one place, used by test and chain runs); the Configure tab's base path is the saved binding, a different setting | fixed (round 2) |
| AQR › «Kjør som» | Only per-case metadata in the case rows | — | OK |
| AQR › Testplans checked by API review | No main action | — | OK |
| Integration Quality Review › Review (`IntegrationQualityReview.razor`) | Review scope sentence and «What can be reviewed» after «Run review» | New `ReviewCoverage` block above the run bar inside the landing; Previous runs after it; «(below)» link text removed | fixed here |
| IQR › Setup & evidence | Setup only, no run | — | OK |
| IQR › Skolenærvær (`SkoleNaervaerPack.razor`) | «Kjør alle tester» rendered above every sub-view (so each view's own setup/run came after it); default setup and «Ekte kall mot M2LB» after the button | The one-click panel now comes after the current view; inside it: description → default setup → real-call alternative → kit `ActionBar` («Kjør alle tester», «Rydd opp etter kjøring», why disabled) → message and stored dry run → local period lock (own fields before its button) | fixed here |
| IQR › Skolenærvær › Rapportmottak | «Start/Forbered Rapportmottak-kjøring» in the header, before Klargjør, «trenger oppfølging», prerequisites and technical details | New `RapportmottakAction` after status → Klargjør → attention → prerequisites → technical details; then the run panel | fixed here |
| IQR › Skolenærvær › Utdanningsdata | Confirmation note and prerequisites after the Active Event run panel | Moved above the run panel | fixed here |
| IQR › Runtime Message Verification (`MessageVerificationPanel`) | Raw `<button class="btn-primary">` (not kit); order is fine; read-only note said twice | Not changed | OK (kit migration open) |
| Performance Test Review › Run tab | Target/Environment/Load/Duration listed twice | One summary (the real-traffic callout, now with the environment) | fixed here |
| PTR › Readiness tab | «Guided setup» after «Run performance test» CTA | Guided setup moved to the top of the tab (collapsed) | fixed here |
| PTR › Overview | Setup card after «Next step» | Setup card first; the summary tiles (scenario/workload/thresholds and latest run/baseline) stay a dashboard after Next step | fixed here (partly; tiles mix config and results) |
| PTR › Automated testplans | Progress and results above the panel and its «Run all ready» | Moved after the panel | fixed here |
| PTR › header «Run test» | In the page header above all setup; it only opens the Run tab, where setup comes first | Not changed (navigation, not the start) | OK |
| Dependency Review › evidence chooser | Readiness meaning and «Readiness details» after the next-action button | Moved above it | fixed here |
| Dependency Review › landing, Automation | — | — | OK |
| Dependency Review › Rule check › Check one package | «What the check covers» after Check | It is the rule check's result card, not setup for the one-package check | OK |
| Pipeline Review › Changes › Compare | «Different source» warning and compare hint after «Compare» | — | left for the Pipeline Review / flicker agent |
| Pipeline Review › Testplans (`PipelineReviewTestplansPanel`) | Result notice before «Record in testplans» | — | left for the Pipeline Review / flicker agent |
| Pipeline Review — source-only scope explained three times | Duplicate | — | left for the Pipeline Review / flicker agent |
| Frontend Quality Review | «What will be reviewed», readiness, details and engines below «Run Frontend Quality Review» (the trigger) | — | left for the FQR redesign agent |

## Import, Manual Testing, Technical Testing, Test Data

| Page / panel | Problem | Fix | Status |
|---|---|---|---|
| Prosjektkilder › ZIP chooser (`ProjectImport.razor`) | Size limits and «kildearkiv alene» note after «Velg ZIP-fil» | Moved above | fixed here |
| Prosjektkilder › «Importer prosjektet» | «Velg … i steg 2/3/4 først» after the button | Moved above the actions | fixed here |
| Prosjektkilder › header actions, empty state, step «Fortsett» | Page-level header actions; one-line «why» beside Fortsett | — | OK |
| Prosjektkilder › Git import (`GitImportWizard.razor`) | «Ingenting er hentet …» after «Importer» | Moved above | fixed here |
| Source Management | «ZIP or Git — how sources are updated» after the header actions | Moved into the header text (before the actions) | fixed here |
| Manual Testing › Testoversikt «Neste steg» | One-line text beside the button | — | OK |
| Manual Testing › Testoversikt › Brukerhistorier | — | — | left for the Brukerhistorier agent (not audited/edited) |
| Manual Testing › Testplaner launchers, new/E2E plan | — | — | OK |
| Finn og forstå › scenario drawer (`ManualTestingDiscover.razor`) | «Forbered testtilfelle» first on purpose (V9 «next step first»); expected result, cases, classification, readiness, «Klargjør AC» after it | Order now: title → expected result → testplans → existing test cases (what the new case builds on, all short) → «Forbered testtilfelle» / «Velg» → classification, source and traceability (folded) → developer tests and readiness. The button stays near the top because the three blocks above it are short. bUnit order test updated from V9 to the new rule | fixed (round 2) |
| Planlegg og klargjør › case action bar (`ManualTestingPlan.razor`) | «Hindrer godkjenning» list after the sticky bar | Moved above the bar | fixed here |
| Planlegg og klargjør › «Kontekst» after the bar | Reference for the case, collapsible | — | OK |
| Kjør (case run), Testgjennomføring, Testrapport | — | — | OK (one-line «why» beside the buttons) |
| Overfør › Excel/CSV (`AdoExportWizard.razor`) | Package note, import guide (prerequisites) and «BirkNext lager bare filen» after the download bar | Moved above the bar; «downloaded» stays after | fixed here |
| Overfør — «planned only» and «suite must exist» said 2–4 times (AdoTransferPanel + wizard) | Duplicate | «planned only» said once (`atp-sum-planned-only` in the summary; the second `atp-planned-only` line removed); «the test suite must exist» said once in the import guide (`adx-format-note`), with step 1 telling where to create them; removed from the panel intro and from the package note's lead | fixed (round 2) |
| Overfør › direct transfer, Importer testplan | — | — | OK |
| Technical Testing «Neste steg» | Why-text after the button | Swapped | fixed here |
| Test Data › Next step, Approve | One-line note beside the button | — | OK |

## System Settings and other pages

| Page / panel | Problem | Fix | Status |
|---|---|---|---|
| System Settings › Maintenance | «Reset capability» / database mode after «Reset data…»; «Manage local BirkNext data.» twice | `ContentAfterStatus` on the card: status first, then the Danger Zone; duplicate lead removed from `DataResetPanel` | fixed here |
| System Settings › Azure DevOps, Project Compatibility, Content Integrity, Explorer Text Coverage, Runtime/Environment Diagnostics, ReviewContext, Seeded content, Data Quality, Package info | — | — | OK |
| System Settings › Git Sources | Connected list before «Add repository» | List is history with its own row actions | OK |
| System Settings › Specification format / Translation | Collapsed «Support in modules» / «Advanced» after the sticky Save | Specification format: «Support in BirkNext modules» (what each format gives) moved above Save; Save in a kit `ActionBar` with a one-line summary (future imports only) and why it is disabled; the «Saved …» message after the bar; read-only users get no disabled Save (the Format note says why); the OpenSpec reconciliation stays after it (its own read-only tool and button). Translation: «Advanced» (other translators, more languages, glossary — all stored by Save) moved above the sticky Save bar; the Test translation progress/result moved after the bar. 390 px overflow fixed (see below) | fixed (round 2) |
| System Settings › Frontend quality engines (`BrowserAutomationDiagnosticCard`) | One-line target help under «Run diagnostic» | — | OK (beside the button) |
| System Settings › Target Environments, Authentication / sign-in per API, Logging | — | — | left for the sign-in / Logging agents (not audited) |
| Code Risk Review (`AiGeneratedCodeReview.razor`) | «Review readiness» after the input card with «Run Code Risk Review» | Readiness card moved above the inputs | fixed here |
| Azure Environment Analysis | «What is read» boundary after the button and results | Moved above the scope | fixed here |
| Correlation Review › Overview | «Customize sources» and the source list after «Analyze relationships» | Source choice moved above the button; the one-line what/blocked note stays beside it | fixed here |
| Correlation Review › Overview — results above the Sources section | Result-first dashboard | Overview tab order now: Source evidence (sources, Delivery snapshot, «Customize sources») → «Analyze relationships» → its progress, error and confirmation → Latest analysis (metrics, governance attention, packages) → requirement identity follow-up. «from the source evidence below» → «above» | fixed (round 2) |
| Delivery Reporting › Generate | Preview (Baseline → Current), suggestion, period after «Generate» | Button moved after them (`dlr-generate-actions`) | fixed here |
| Schema Studio › Run generated tests | Pass rule and «How generated tests work» after Run | Moved above the run scope line | fixed here |
| Parquet Viewer › Validation | Rule editor / rule approval after «Run validation» | — | left (file has another agent's uncommitted hunk) |
| UI Test Automation › «Choose for automation» | Button in a toolbar above the selection tree | The filter («Only items suited …») stays above the tree; «Choose for automation (n)» moved after the tree into a kit `ActionBar` (summary: adds n items as Planned, the test plan is not changed; why disabled: nothing ticked / plan not active); the confirmation after the bar | fixed (round 2) |
| Test Plan Suggestions (not in navigation) | Earlier discovery summary above the scope picker | Order now: specification scope → «Discover test scenarios / Discover again» → what discovery found (counts, basis, evidence sources) → candidates | fixed (round 2) |
| Implementation Traceability | Two Primary buttons in the header | Header actions removed: «Reanalyse» repeated «Refresh» beside «Load from Azure DevOps» (after the inputs); «Export HTML» is a kit secondary button at the top of the report it exports | fixed (round 2) |
| AI Change Auditor, Artifact Traceability, Quality Review (document), Task alignment, Test Coverage, Integration Topology/Suites, Sample Projects, Workspace Transfer | — | — | OK |

## System Settings › Specification format at 390 px (round 2)

SystemSettingsSectionsWorkflowTests intermittently measured a 401 px page at 390 px on «Specification format» (run `birknext-wf-layout`, step 8).
Root cause, measured in headless Chromium with the published CSS: when an application's format is «Spec Kit + OpenSpec (per module)», the
card's native `<select>` (one option per application, «name — format») does not shrink below its longest option (338 px) and the «Active
format: Spec Kit + OpenSpec (per module)» pill (`white-space: nowrap`) is 351 px, while the card has about 330 px at 390 px. It was
intermittent because it needs such an application in the database (it depends on which journeys ran before) and because the test measured as
soon as the heading showed — while the card still said «Reading the settings …» the page fitted. Fix: the select fills and never exceeds its
field, the pill wraps (measured again: both 300 px in a 300 px box). The test now waits until the card has loaded (Translation likewise) and,
when a page is too wide, names the innermost elements past the right edge.
