# Page layout audit — setup above the action (2026-12-13)

Rule (user, 2026-12-13): on every page or panel with a main action (Run, Import, Record, Check, Prepare, Export …), everything that
configures or explains the action — target, sign-in, what will be checked, readiness, what will not be covered and why, scope — is
ABOVE the action button. Only progress, results, history and findings come after it. Long or advanced setup is collapsed with a
one-line summary so it does not bury the action.

Shared pattern added: **`ActionBar`** in BirkNext.Ui (listed in UiGallery, `data-ui-component="ActionBar"`): the main button(s), a one-line
summary of what pressing it does, and «why it is disabled» next to the button. It marks the boundary: setup above it, results below it.
`DiagnosticPageRenderer` got `ContentAfterStatus` so a settings card whose status explains the action (Maintenance) can show the status first.
Collapsing uses the existing kit `Details` / `ReviewDisclosure`.

Status: **fixed here** = changed in this round · **left for X** = another agent owns the file now · **OK** = already complies (or the
remaining text is a one-line note beside the button, the ActionBar pattern) · **open** = needs a product decision.

## Tool pages

| Page / panel | Problem | Fix | Status |
|---|---|---|---|
| API Quality Review › Review real calls (`ApiQualityReview.razor`) | ~270 lines of setup after «Run API Quality Review»: target/API targets/access strip, API target cards, Review coverage, Known limitations, Optional active checks, Technical setup & diagnostics; «View readiness details», readiness help and the fix link after the run row | Order now: steps → target/scope/access → API targets → coverage → known limitations → optional active checks → technical setup (collapsed) → run decision (readiness, sign-in, capabilities, help, readiness details) → Run row → error/results | fixed here |
| AQR › Review real calls — «Real calls» workspace and «Seen in real use» above the run decision | They are their own tool (captured calls, verdicts), placed first on purpose (user, 2026-12-10, «captured and saved calls first»); not setup for Run | Kept at the top | open (user decision: keep first, or move below the results) |
| AQR › duplicated «what is limited» (readiness sentence, readiness details, target cards, coverage details, Known limitations) | Said up to five times | Not changed (content, not order) | open |
| AQR › Automated testplans (`ApiTestPlansPanel.razor`) | «Run all cases that can run» was inside the collapsible case list (closed when no case can run yet); «Last run» summary above the button; «cases that cannot run» after it (kept there: it is part of the case list, and the journey picks the runnable copy first) | Run all in a kit `ActionBar` (summary + why disabled) outside the case list; progress, «Last run» and the case list (with its own filter/search) after it | fixed here |
| AQR › Contract checks › Tests (`ContractTesting.razor`) | Sign-in per API area and Run options after «Run selected» | Moved above the run bar; test table (selection) stays below the bar (selection-list pattern) | fixed here |
| AQR › Contract checks › Import from Source Analysis | Versioning note after «Import selected» | Moved above the bar | fixed here |
| AQR › Contract checks › Import file/URL, Chains, Configure | — | — | OK |
| AQR › Contract checks — duplicates («Runs against» twice; base-path override in two places) | Duplicate explanation | Not changed | open |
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
| Finn og forstå › scenario drawer (`ManualTestingDiscover.razor`) | «Forbered testtilfelle» first on purpose (V9 «next step first»); expected result, cases, classification, readiness, «Klargjør AC» after it | Not changed: the content describes the scenario rather than set up the action; file has another agent's hunk | open (design decision) |
| Planlegg og klargjør › case action bar (`ManualTestingPlan.razor`) | «Hindrer godkjenning» list after the sticky bar | Moved above the bar | fixed here |
| Planlegg og klargjør › «Kontekst» after the bar | Reference for the case, collapsible | — | OK |
| Kjør (case run), Testgjennomføring, Testrapport | — | — | OK (one-line «why» beside the buttons) |
| Overfør › Excel/CSV (`AdoExportWizard.razor`) | Package note, import guide (prerequisites) and «BirkNext lager bare filen» after the download bar | Moved above the bar; «downloaded» stays after | fixed here |
| Overfør — «planned only» and «suite must exist» said 2–4 times (AdoTransferPanel + wizard) | Duplicate | Not changed | open |
| Overfør › direct transfer, Importer testplan | — | — | OK |
| Technical Testing «Neste steg» | Why-text after the button | Swapped | fixed here |
| Test Data › Next step, Approve | One-line note beside the button | — | OK |

## System Settings and other pages

| Page / panel | Problem | Fix | Status |
|---|---|---|---|
| System Settings › Maintenance | «Reset capability» / database mode after «Reset data…»; «Manage local BirkNext data.» twice | `ContentAfterStatus` on the card: status first, then the Danger Zone; duplicate lead removed from `DataResetPanel` | fixed here |
| System Settings › Azure DevOps, Project Compatibility, Content Integrity, Explorer Text Coverage, Runtime/Environment Diagnostics, ReviewContext, Seeded content, Data Quality, Package info | — | — | OK |
| System Settings › Git Sources | Connected list before «Add repository» | List is history with its own row actions | OK |
| System Settings › Specification format / Translation | Collapsed «Support in modules» / «Advanced» after the sticky Save | Edits the same settings; sticky footer | open (minor) |
| System Settings › Frontend quality engines (`BrowserAutomationDiagnosticCard`) | One-line target help under «Run diagnostic» | — | OK (beside the button) |
| System Settings › Target Environments, Authentication / sign-in per API, Logging | — | — | left for the sign-in / Logging agents (not audited) |
| Code Risk Review (`AiGeneratedCodeReview.razor`) | «Review readiness» after the input card with «Run Code Risk Review» | Readiness card moved above the inputs | fixed here |
| Azure Environment Analysis | «What is read» boundary after the button and results | Moved above the scope | fixed here |
| Correlation Review › Overview | «Customize sources» and the source list after «Analyze relationships» | Source choice moved above the button; the one-line what/blocked note stays beside it | fixed here |
| Correlation Review › Overview — results above the Sources section | Result-first dashboard | Not changed | open |
| Delivery Reporting › Generate | Preview (Baseline → Current), suggestion, period after «Generate» | Button moved after them (`dlr-generate-actions`) | fixed here |
| Schema Studio › Run generated tests | Pass rule and «How generated tests work» after Run | Moved above the run scope line | fixed here |
| Parquet Viewer › Validation | Rule editor / rule approval after «Run validation» | — | left (file has another agent's uncommitted hunk) |
| UI Test Automation › «Choose for automation» | Button in a toolbar above the selection tree | Selection-list toolbar pattern | open (minor) |
| Test Plan Suggestions (not in navigation) | Earlier discovery summary above the scope picker | — | open (hidden page) |
| Implementation Traceability | Two Primary buttons in the header | — | open (minor) |
| AI Change Auditor, Artifact Traceability, Quality Review (document), Task alignment, Test Coverage, Integration Topology/Suites, Sample Projects, Workspace Transfer | — | — | OK |
