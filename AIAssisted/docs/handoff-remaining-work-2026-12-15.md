# Handoff: the remaining BirkNext work (for another AI coding tool)

**Written:** 15 December 2026, at `49ca71e9` on `feature/openspec-isolated-route`.

**Audience:** an AI coding agent (for example Codex) that continues the work Claude Code was coordinating. Everything below is self-contained. Read it fully before you change anything.

---

## The command to give the agent

Paste this into the other tool:

```text
You are continuing BirkNext work in C:\Users\ajaan\source\sdd-repos\BirkNext (branch feature/openspec-isolated-route).

Read, in this order:
1. AGENTS.md
2. AIAssisted/docs/ui-rules.md
3. AIAssisted/docs/ui-rules-checklist.md
4. AIAssisted/docs/handoff-remaining-work-2026-12-15.md (this handoff)
5. AIAssisted/docs/birknext-remaining-2026-12-15.md

Then do the jobs in section 3 of the handoff, in order, one job per branch in its own git worktree:
- Follow the working rules in section 2 exactly.
- After each job, push it to BOTH remotes (ado and origin), using the push procedure in section 2.6.
- Report per job using the template in section 6.
- Section 1 lists what Claude finished after this handoff was written: reuse it, don't rebuild it.
```

---

## 1. Where things stand

### Built and pushed (reuse them, do not rebuild)
- **Four kit page templates** in `AIAssisted/frontend/BirkNext.Ui/Components/`:

  | Template | For | Reference migration |
  |---|---|---|
  | `ReadinessPage.razor` | A page with an action that has prerequisites | `Pages/HeadlessE2e.razor` + `Services/HeadlessE2ePresentation.Readiness` |
  | `ReviewPage.razor` | Every review page; it composes ReadinessPage | `Pages/DependencyReview.razor` + `Services/DependencyReviewFindings.cs`, and `Pages/GatewayReview.razor` + `Services/GatewayReviewFindings.cs` |
  | `ExplorerPage.razor` | Import + browse | `Components/Explorers/ArtifactExplorerHost.razor`, `Pages/DpiaExplorer.razor` |
  | `DashboardPage.razor` | Overviews | `Pages/ManualTesting.razor` (Testoversikt), `Pages/AllModules.razor` |

- **Shared models and engines:**
  - `AIAssisted/shared/ReviewFindings.cs` (namespace `BirkNext.Reviews`): `ReviewFinding`, `ReviewCoverage`, `ReviewFindings.Merge`, `ReviewFindings.Summarize`.
  - The ReadinessEngine (`AIAssisted/shared`) + `BirkNext.Ui/Readiness.cs` (`ReadinessReport.Evaluate`, `WithNorwegianLines`).
  - `AIAssisted/shared/PublicRouteFirewallRules.cs` (the G-WAF check, shared by Gateway and Infrastructure).
  - The kit `Diagram`, `ContextBar`, `EnvironmentPicker` (it has a «base» kind), `NumberInput` (it has `Unit`/`Placeholder`), `CodeChip`, `ClampText`, `SourceRef`, `BarChart`, `Tree`.
- **Guards** in `AIAssisted/frontend/BirkNext.Web.Tests/UiTemplate/`:
  - `UiRulesGuardTests` (+ `ui-rules-baseline.json` and `Ceilings`), `UiTemplateSourceScanTests` (+ `ui-template-baseline.json`);
  - `ReadinessPageTests`, `ReviewPageTests` (G-RV1/G-RV2, `NotMigratedCeiling`), `ExplorerPageTests`, `DashboardPageTests`.
  - **The baselines and Ceilings may only go DOWN.**
- **Inventories:** `AIAssisted/docs/readiness-page-inventory.md`, `review-inventory.md`, `explorer-inventory.md`, `dashboard-inventory.md`.

### Finished by Claude after this handoff was written (pushed, head `cbad5298`)
- **Messaging Review and Infrastructure Review are on ReviewPage.** Nothing is off-limits any more. Use them, with Gateway and Dependency Review, as references.
- **Don't rebuild these; they already exist:**
  - **Checks:** M-PBC «publish before commit» (High) and M-NOC «topic with no consumer» (Medium) in Messaging; I-ALERT «alert described but not deployed» in Infrastructure (`shared/AlertDeploymentRules.cs`).
  - **Kit:** `SourcePicker` (use it for every «Analysed source (filter)»), `BadgeRow` (a wrapping row of Tags: use it instead of a page-local `…-badges` span, which the `local-pill` guard rejects), and a new EnvironmentPicker kind «all».
  - **Shared rules:** the pill rule (section 4) is in `ReviewPage` + the `ReadinessPage.ActionReport` parameter. `ReviewFindings.Summarize` says «Partly reviewed» (never green) when a detected framework was not reviewed.
- **Counts now:** `NotMigratedCeiling` = 20, and 6 tool pages are left (API, Integration, Frontend, Performance, Pipeline and Resilience Review). Read the guard Ceilings from the files; never from this document.
- **Lessons from the last two jobs (both failed tests after the push):**
  - Run the guards before each commit (section 2.4), especially `UiTemplateSourceScanTests`. A new page-local pill/badge class fails it.
  - In bUnit, a parameter set by a shared test helper can't be added again by the test: pass it as a helper argument instead.
  - A test fixture must match what the rule means. «Save before publish» must publish after the transaction commits, not only after `SaveChanges`.
- **Re-import first:** app sources imported before these checks show M-PBC, M-NOC and I-ALERT as «not checked» until they are imported again. That's expected and not a bug.
- **Open follow-ups from Infrastructure (fit into job 3.2):**
  - the privacy receipt-shape check: there is no privacy-family detector yet;
  - the I-ALERT «no Terraform» limit is only visible in the rule, because the page shows its empty state without Terraform;
  - its text-budget test uses 650 words without a measured run, so lower it to the measured count plus a small margin.

---

## 2. Working rules (all are mandatory)

### 2.1 UI rules
- **Follow `AIAssisted/docs/ui-rules.md` (rules 0–18) and fill in `ui-rules-checklist.md` in every report.** The most-violated rules:
  1. **Templates:** every page uses one of the four templates (rule 0). Reuse before you build.
  2. **Kit only:** BirkNext.Ui components only, icons included. A missing component is created in the kit (generic, with a `UiGallery.razor` card), never raw HTML in a page.
  3. **Text budget:** a purpose line of at most 15 words. No explanatory paragraphs. Rows and cards are a short title (≤ 6 words), a badge and one action. Explanations go in a tooltip or fold-out. Long text lives in the user guide behind «Slik gjør du».
  4. **No file names, file:line, code or variable names in visible text.** Use SourceRef, CodeChip, a tooltip or «Where this comes from».
  5. **Generic titles:** M2LB, YARP, Terraform, Wolverine, Azure Service Bus and similar are evidence badges, never title words.
  6. **Status is never greener than its details.** Readiness comes only from the shared engine: one pill and one card per page, and the disabled reason is `RunDisabledReason`.
  7. **Severity (user decision):** «needs review»/«warning» = Medium/Low = a LIMIT («Ready with limits»). Only real High/Critical block (`ReviewFindings.Summarize`).
  8. **Pickers:** the ContextBar owns project and test environment. Other pickers are labelled «(filter)». QA in capitals. **Production is never shown.**
  9. **No flicker:** set the reported state once; kit Details with the reported open state.
  10. **Language split:** English on tool pages and System Settings; Norwegian on Manual/Technical Testing, Headless E2E, Prosjektkilder, Skolenærvær and the user guide. Manual Testing says «testplan/testplaner», never a bare «plan».
  11. **Every changed page:** update its user guide section (`Components/Guide/*.razor`) and the how-to steps (`GuideHowTo.razor`). A new page must also be registered in Feature Visibility.

### 2.2 Git and worktrees
- **One job = one branch = one worktree:** `git worktree add -b <branch> ../BirkNext-wt-<name> <current head of ado/feature/openspec-isolated-route>`.
- **Never build in the main checkout** `C:\Users\ajaan\source\sdd-repos\BirkNext`. The user's app serves from it.
- **Never commit `AIAssisted/backend/BirkNext.Api/appsettings.Local.json`.** It has the user's local change.
- **Every commit message ends with your tool's attribution line, if it has one.**

### 2.3 Line endings (byte-exact)
- **Keep each file's existing endings.** These are CRLF: `UserGuideContent.cs`, `GuideTesting.razor`, `GuideHowTo.razor`, `NavigationCatalog.cs`, `BirkNext.Web/Program.cs`, `scripts/run-workflow-tests.ps1`, `TestPackSources.cs`. New files are LF.
- **Never use `sed -i` or a text-mode rewrite** that normalises line endings.
- **Before each commit,** check `git diff --numstat` (no whole-file rewrites) and the CR counts per file.

### 2.4 Build and tests
- **Build, all with 0 errors:**
  - `dotnet build --no-incremental` on `AIAssisted/frontend/BirkNext.Web`. Then check that a new UI string is really in `bin/Debug/net8.0/BirkNext.Web.dll`, because a test-project build can hide a Web compile error.
  - `BirkNext.Web.Tests`, `BirkNext.Web.PlaywrightTests` and `AIAssisted/backend/BirkNext.Api.Tests`.
- **Tests use xUnit v3. Plain `dotnet test` is refused by machine policy.** Run:
  - `dotnet <project>/bin/Debug/net8.0/<Name>.dll -filterVSTest "FullyQualifiedName~X|FullyQualifiedName~Y"`, one run at a time;
  - always include the guards: `UiRulesGuardTests`, `UiTemplateSourceScanTests`, `ReadinessPageTests`, `ReviewPageTests`, `ExplorerPageTests`, `DashboardPageTests`, `UserGuide`, `FeatureVisibility`.
- **Never weaken an assertion or skip a test.** The ONLY allowed skip is G6d (`[Fact(Skip=…)]`) until job 3.3.
- **Playwright journeys run only in job 3.4,** through `scripts/run-workflow-tests.ps1` (never the full suite).

### 2.5 Safety
- **Never call real systems** from tests or code you run: M2LB QA, TT02, Entra, Altinn, ID-porten, Azure, Azure DevOps or GitHub. Use the stand-ins and loopback fakes in the test projects.
- **Never store, log or commit a password, token or secret.**
- **Ports `5099`, `5199`, `5173`, `5000` and `8888` belong to the user's running apps.** Never stop processes you did not start.
- **Test data:**
  - the M2LB ZIPs are in `AIAssisted/testdata`. They are git-ignored; read them without extracting into the repo;
  - never commit M2LB-derived files: unit tests use small synthetic fixtures;
  - real BirkIds are B022-0059 / B022-0098; never invent ids.
- **`Terraform-iac-meldingsutveksler.zip`** contains credentials (see the MU audit). Never copy values out of it.

### 2.6 Push procedure (both remotes)
```bash
set -o pipefail
git fetch ado
git rebase ado/feature/openspec-isolated-route          # in the job worktree
# conflicts in the baselines/Ceilings: for each file take the LOWER count (a file missing on one side was removed);
# then set every Ceiling to the merged total. Inventory/doc conflicts: keep both sides' rows.
cd ../BirkNext && git merge --ff-only <branch>
git push ado HEAD:feature/openspec-isolated-route
git push origin HEAD:feature/openspec-isolated-route
git ls-remote ado feature/openspec-isolated-route        # both must show your head
git ls-remote origin feature/openspec-isolated-route
git worktree remove ../BirkNext-wt-<name> && git branch -d <branch>   # only after ls-remote confirms
```
- **Claude Code also pushes to this branch,** so always fetch and rebase right before the fast-forward.

---

## 3. The jobs, in order

### 3.1 The remaining tool pages → ReviewPage
**Pages:** Resilience, Pipeline, API Quality Review (AQR), Integration Quality Review (IQR), Frontend Quality Review (FQR), Performance Test Review (PTR).
- **Commits:** one commit series per page, and finish whole pages. If time runs out, commit the finished pages and list the rest.
- **Reference:** mirror `GatewayReview.razor` + `GatewayReviewFindings.cs`.

**Per page:**
- Render through `<ReviewPage>` with an adapter in `Services/<Page>Findings.cs`. Do NOT build page-specific layout for the title, evidence, diagram, scope, readiness, summary, findings or history.
- **The title row:** a generic title, with products as evidence badges. A type that can't be read is a limit.
- **The diagram:** the kit `Diagram`, built from the page's analysed data. Clicking a node filters the findings. Never production.
- **Findings:** kit cards (a short title, a severity badge, environment badges, one fix). The evidence goes in «Where this comes from». Identical findings are merged. An empty group is one muted line.
- **Setup:** above the action, with NumberInput units and tooltips; advanced settings folded.
- **Testplans tab:** compact rows, «Manual» as a tag next to the title.
- **Wrap-up:**
  - remove the page from the G-RV1 queue and from `NotMigratedCeiling` (lower by 1 each);
  - remove it from the G6c baseline;
  - mark it `migrated` in `review-inventory.md` and `readiness-page-inventory.md`.
- **Add a bUnit word-count test** on the default view (as Gateway has).

**Resilience (from the user's screenshot):**
- **The green card «No warnings in 1 calls of 1 service (QA)»** shows while readiness is «Ready with limits» (no HttpClient registrations, «0 of 0 paths computed»). This is a BLOCKER bug: the summary must say what was not read.
- **The layer rows** (Gateway, HTTP, Messaging, Infrastructure) have empty grey status pills, which is a bug. Turn them into layer cards with a real status badge, a one-line result and a link to the matching review.
- **«1 calls»:** fix the plural everywhere on these pages.
- **Services:**
  - collapse the 0-call services into one muted line («9 services make no calls in the reviewed layers»);
  - a dependency becomes a card with badges (Timeout, Retries, Circuit breaker, Fallback), with the long text folded.
- **The diagram:** services as nodes and calls/messages as edges, with resilience badges on each edge.
- **New check R-HDEP «Ready endpoint does not check its dependencies» (Medium):**
  - **Flag it:** a readiness endpoint (`MapHealthChecks` «/health/ready», `MapM2LbHealthEndpoints`, …) whose registered checks cover none of the dependencies the service uses (DbContext/SQL, Service Bus, Event Hub, Blob, HTTP clients, detected from DI).
  - **Plain finding:** «Reports ready even if the database or message bus is down».
  - **Deliberate exclusion:** if the code or spec documents one (e.g. an outage pauses listeners and is surfaced through pause monitoring/alerts), report a **limit with that reason** instead.
  - **Real cases** (in `AIAssisted/testdata/M2LB.zip`):
    - `AutorisasjonService/src/M2LB.AutorisasjonService.ScimAdapter/Program.cs` is a finding (`AddHealthChecks()` with no checks, yet it uses `AutorisasjonDbContext` + `ServiceBusClient`);
    - `MeldingsutvekslerReceiver/src/M2LB.MeldingsutvekslerReceiver.Host/Program.cs:91-93` is a limit (mu-queue + mu-storage only; it's deliberate).
  - **Tests:** positive, negative, no-dependencies and deliberate-exclusion fixtures.

**Pipeline:**
- **New check P-MANQA «QA deploy is manual only» (Low, a limit):**
  - **Flag it:** a pipeline that deploys to QA with `trigger: none` AND `pr: none`.
  - **Plain finding:** «QA is only updated when someone starts the pipeline by hand».
  - **Real cases:** `AutorisasjonService/.pipeline/autorisasjon-scim-adapter-qa.yml` and `MeldingsutvekslerReceiver/.pipeline/meldingsutveksler-receiver-qa.yml`.
  - Production pipelines are never shown.
  - **Tests:** trigger none → a finding; a branch trigger → nothing; prod → not shown.

**IQR:**
- **New check I-OPENDEP «Open external dependency in the spec» (always a LIMIT):**
  - **What it reads:** spec/plan/checklist rows marked unconfirmed / awaiting confirmation / avventer / ikke bekreftet / «MU must», or that name another team.
  - **What it produces:** a Limit fact on the integration's IQR tab and in Feature Readiness, with a short title (e.g. «MU-ruting ikke bekreftet») and the item id + SourceRef in the fold-out.
  - **Real case:** `MeldingsutvekslerReceiver/specs/001-meldingsutveksler-receiver/spec.md:686` (OQ-14/DEP-03 at :690) and `docs/mu-bestilling.md`.
  - **Tests:** open → a limit; resolved → nothing; no spec → nothing.
- **Seeded, editable test cases on the Skolenærvær tab** (only what developer tests can't show):
  - a receipt fails → an alert fires, the message completes, no double send;
  - redrive after MU deleted the content → it fails visibly, once per record;
  - the Feilmelding delivery path.

  Mark them «krever QA/MU» where stand-ins can't prove them.

**AQR, FQR, PTR:** the pattern above. Keep every existing capability, including Contract Testing and «Kjør som» as AQR extra tabs.

### 3.2 Remaining pages, part B
**Source:** `review-inventory.md` (rows `next` → «ReviewPage migration — remaining pages») and `readiness-page-inventory.md` (part B rows, with the facts per page in its «Brief» section at the end).
- **Reviews → ReviewPage:** Code Risk (`AiGeneratedCodeReview`), Relationship (`CorrelationReview`: also remove its duplicate h2 above the embedded explorer), Implementation Evidence, Document Quality (`QualityReview`), Test Coverage, Task Alignment (`TaskToSpecAlignment`), Parquet Quality (`ParquetViewer`), AI Change (`AIChangeAuditor`), Azure Environment Analysis, Developer test review (`ManualTestingDeveloperReview`, Norwegian), Change Review, Documentation Drift (`SpecDrift`), Traceability Suggestions.
- **Action pages → ReadinessPage:** Integration Test Suites, Schema Studio, Integration Topology.
- **Tabs (inside AQR/IQR's ReviewPage after job 3.1):** AQR › Contract Testing, AQR › Kjør som (Kode 6/7), IQR › Skolenærvær. Their own prerequisite lists become engine facts.
- **Also fix these leftovers:**
  - empty wrapper divs on Change Traceability in GitHub mode;
  - dead CSS in `wwwroot/css/artifact-traceability.css`;
  - `PreparedCaseTracePanel` and `SddRequirementTestEvidence` to the kit;
  - UiGallery examples for ReadinessPage's `Navigation`, `TitleTestId` and `Notices`.

### 3.3 The final step
- **Remove the skip on G6d** (the G6c baseline must be EMPTY), and set `ReviewPageTests.NotMigratedCeiling` to 0.
- **If anything is left,** migrate it. Don't re-skip.

### 3.4 The journey run (the only Playwright run)
- **Use:** `scripts/run-workflow-tests.ps1 -Classes <Class>` or `-Filter "FullyQualifiedName~<method>"`, with `-OutDir "$env:TEMP\birknext-wf-<name>"`. Use `-NoPublish` only if the binaries are current. Never the full suite.
- **Check each trx for skips.** Report stand-in versus real QA explicitly.
- **Fix real failures** (selectors, waits); never weaken assertions.
- **Run the union of:**
  - **Headless E2E:** `HeadlessE2eWorkflowTests` (whole class).
  - **Azure DevOps / GitHub / System Settings:**
    - `AzureDevOpsTransferWorkflowTests` (all);
    - `StoryClosureCheckWorkflowTests` (all);
    - `SystemSettingsSectionsWorkflowTests.Every_System_Settings_section_and_Target_Environments_tab_opens_by_address`;
    - `SystemSettingsPlaywrightTests_PreStarted`.
    - Then write new journeys: the System Settings GitHub tab (switch on → connection → GCM/token → code-provider switch), the Delivery Reporting GitHub import, and Change Traceability in GitHub mode, against the loopback stand-in (`SourceControl:GitHub:DevelopmentBaseUrl`).
  - **Header bar, MT/TT and dashboards:**
    - `TesterJourneysRealM2lbTests`, `CoreTesterJourneyWorkflowTests`;
    - `TechnicalTestingWorkflowTests`, `TechnicalTestingViewsWorkflowTests`, `TechnicalTestingRealM2lbJourneyTests`;
    - `StoryStatusRealM2lbTests`, `NavigationWorkflowTests`, `LoggingAndCommonPagesWorkflowTests`;
    - `TestOverviewBrowserJourneys` (all), `TestoversiktCompleteFixJourney` (+ Correction), `DirectDashboardJourney`, `M2lbTechnicalImportJourney.Drilldowns`;
    - `TestPlanningSettingsWorkflowTests`, `TestingBoardCountsFeature`, `UiLayoutSmokeJourney`;
    - `IqrLocalVerificationTests`;
    - every journey using `SyntheticProjects.ExpectSelectedProjectAsync`.
  - **Explorers:**
    - `RealM2lbRenderAcceptance`, `ProjectionRenderDomCorrelationTests`;
    - `RealProjectAcceptance` features: ExplorerFeatures, CrossFeatureChecks, ReviewFeatures (incl. RequirementsTraceabilityFeature), ImplementationTraceabilityFeature, SourceReviewFeatures, ProjectInputFeatures, RecommendedWorkflowTests, technology-coverage, BrowserAcceptanceFeatureRegistry (impact-analysis, code-traceability);
    - `SddProjectionResponsiveAccessibilityTests`, `QualityReviewPlaywrightTests_PreStarted`.
  - **Reviews:**
    - `DependencyAndPipelineReviewRealM2lbTests`, `DependencyReviewGapsWorkflowTests`, `FindingDecisionsRealM2lbTests`, `RenderStabilityRealM2lbTests`;
    - `SeededTestplansInToolsRealM2lbTests`, `ToolTabsRealM2lbTests`, `ToolTabsStandInTests`, `AutomatedTestplanToolWorkflowTests`, `ToolReadinessWorkflowTests`;
    - `GatewayReviewWorkflowTests`, `InfrastructureReviewWorkflowTests`, `InfrastructureWorkspaceWorkflowTests`;
    - `ContractTestingWorkflowTests`, `ResilienceOverviewWorkflowTests`, `SkolenaervaerChainWorkflowTests`;
    - plus the journeys of every page migrated in jobs 3.1–3.2.
  - **Still open from the last full run:** tester journey 10 (cause not found; diagnostics are logged), tester journey 6, and `TechnicalTestingRealM2lbJourneyTests` (has never finished a whole run).
  - **Manual visual checks:**
    - Testoversikt tiles (a possible double frame from `.mto-kpi` inside the kit Metric);
    - Delivery Overview (no journey);
    - the System Understanding diagram at medium and narrow widths;
    - tree rows and card headers in Plan and Constitution Explorer.

### 3.5 Optional: the kit-only sweep (only if the user asks)
- **The raw HTML left on `ui-template-baseline.json` is 4,158 entries** (raw-button 1,199, local-pill 707, raw-input 715, raw-select 431, raw-details 394, raw-table 294 …).
- **The kit gaps to build first:**
  - Tabs with per-tab data attributes;
  - BarChart with signed values;
  - DescriptionList with rich content;
  - DashboardAttention with a detail line and a loading state;
  - a generic SourcePicker.
- **Also:** move the other pages' own environment selects to the kit EnvironmentPicker, and bump the analyzer version so older imports re-read the firewall facts.

---

## 4. Decided: findings and the readiness pill
- **The user's decision (15 Dec):** a High/Critical finding makes the pill «Not ready», but the action stays enabled. It is rule 6 in `ui-rules.md`.
- **Already done in the kit** (`ReviewPage.razor` + the `ReadinessPage` parameter `ActionReport`, pushed in `7cc3686f`). Every page on ReviewPage gets it, Gateway included. Don't implement it per page.

## 5. Out of scope (do NOT do these)
- **OpenSpec end-to-end:** the user said «not yet».
- **GitHub write features:** Test Plans on GitHub, multiple connections, GitHub Enterprise Server.
- **Anything for other teams** (M2LB APIs, SCIM consumer, MU routing, the credential rotation): list them; don't work around them.
- **The user's ADO/QA setup** (the variable group, ID-porten variables, QA roles, the pipeline).

## 6. Report template (per job)
```markdown
## <job>
- **Commits:** <hashes> — pushed to ado + origin at <head> (ls-remote confirmed)
- **Pages:** <list>, each «migrated» in the inventories
- **New checks:** <id>: real hit <file:line>, tests <names>
- **Guards:** <guard> before → after (baselines/Ceilings only lowered)
- **Build:** Web --no-incremental 0 errors (DLL string check: <string>), Web.Tests, Api.Tests, PlaywrightTests 0 errors
- **Tests:** <filter> → <passed>/<failed>/<skipped>
- **Checklist:** ui-rules-checklist.md filled in (paste it)
- **Test ids changed:** <old → new>
- **Journeys for 3.4:** <classes/methods>
- **Left undone and why:** <…>
- **Stand-in vs real QA:** <stated per result>
```
