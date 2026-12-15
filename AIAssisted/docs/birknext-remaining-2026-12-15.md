# BirkNext: what is left (15 December 2026)

This lists what is still open as of `f3de5713`, grouped by who has to act. It follows on from [birknext-missing-things-2026-12-14.md](birknext-missing-things-2026-12-14.md).

## Pushed today
| Commit | Change |
|---|---|
| `276369c4` | One Azure DevOps connection for every feature (provider-neutral) |
| `fc362a3f` | GitHub support v1, read-only, off by default |
| `da3c9464` | Context bar in the header (project and test environment) + Headless E2E readiness |
| `4da5c750` | UI rules (`ui-rules.md`, `CLAUDE.md`, `AGENTS.md`), guards and the ReadinessPage template |
| `bac9b4a7` | The ExplorerPage template and 10 explorers |
| `03a2fe32` | MU / Terraform audit (from the other AI tool) |
| `fcdba7dc` | The DashboardPage template and 6 overviews |
| `22c89b3b` | ReadinessPage migration of the remaining pages, part A (19 pages and tabs) |
| `4ed6b544` | The ReviewPage template, the kit Diagram, shared review findings, and Dependency Review |
| `75b5ed65` | The 9 remaining explorers |
| `f3de5713` | Gateway Review on ReviewPage, plus the shared firewall check (G-WAF) |

## 1. Jobs

> **Queue cleared on the user's request (15 Dec):** only rows 1–2, which were already running, continue. Rows 3–6 are removed from the queue and won't start unless they are asked for again. Their briefs and the journey list are kept.

| # | Job | Status | What it covers |
|---|---|---|---|
| 1 | Messaging Review | running | ReviewPage; «Analysed source (filter)»; new checks **publish before commit** (SCIM `ScimUserService`) and **topic with no consumer** (`entra.brukere`) |
| 2 | Infrastructure Review | running | ReviewPage; renders the shared firewall findings; new check **alert defined but not deployed** (MU receiver `docs/alerts/*.kql`); the privacy receipt flow; TT02 wording; the missing-testplan bug |
| 3 | The remaining tool pages | removed from queue | Resilience (+ «ready check doesn't test dependencies», where a deliberate documented exclusion is a limit), Pipeline (+ «QA deploy is manual only»), AQR, IQR (+ «open external dependency in the spec» + Skolenærvær test cases), FQR, PTR, all on ReviewPage |
| 4 | Remaining pages, part B | removed from queue | See the list below |
| 5 | Final step | removed from queue | Remove the skip on G6d: the list of pages not on a template must be empty |
| 6 | Journey run | removed from queue | One targeted Playwright run (section 3) |

**Part B pages:**
- **Reviews:** Code Risk, Relationship (it also has a duplicate heading), Implementation Evidence, Document Quality, Test Coverage, Task Alignment, Parquet Quality, AI Change, Azure Environment Analysis, Developer test review, Change Review, Documentation Drift, Traceability Suggestions.
- **Action pages:** Integration Test Suites, Schema Studio, Integration Topology.
- **Tabs:** AQR › Contract Testing, AQR › Kjør som (Kode 6/7), IQR › Skolenærvær.

**Rules every job follows:**
- **Templates:** use the four kit templates (ReadinessPage, ReviewPage, ExplorerPage, DashboardPage), with the text budget and BirkNext.Ui only.
- **Severity:** «Needs review» / «warning» is a limit («Ready with limits»); only High and Critical block.
- **Testing:** agents build once and commit without running tests. The coordinator pushes, then runs the build and tests after the push and fixes forward.

## 2. Decision waiting on the user
- **The Gateway readiness pill.**
  - **Today:** a High firewall finding makes the findings summary «Not ready», but the pill only shows a limit.
  - **Recommendation:** the pill also shows «Not ready», and Run stays enabled, because running again is how a fix is checked.

## 3. Tests not run yet
- **The final journey run:** about 54 entries collected from today's jobs.
  - **The biggest groups:** all of Headless E2E, the MT/TT journeys (the header bar touched every page), Testoversikt, the explorers, Dependency Review, Gateway, System Settings, Delivery and Story closure.
- **Still open from the last full run:** tester journey 10 (cause not found), tester journey 6, and TechnicalTestingRealM2lb (has never finished a whole run).
- **Manual visual checks** (no journey covers them):
  - Testoversikt tiles (a possible double frame);
  - Delivery Overview;
  - the System Understanding diagram at narrow widths;
  - tree rows and card headers in Plan and Constitution Explorer.

## 4. Cleanup not in any job yet
- **Raw HTML outside the templates:** 4,158 entries on the baseline (raw-button 1,199, local-pill 707, raw-input 715, raw-select 431, raw-details 394, raw-table 294 …). This needs a separate «kit-only sweep» job.
- **Other guard baselines:** long texts 435, paragraphs 642, tiny fonts 1,550, disabled without a reason 418, product names in titles 12, file names in visible text 6.
- **Kit gaps reported by the jobs:**
  - Tabs: no per-tab data attributes;
  - BarChart: no signed values;
  - DescriptionList: no rich content;
  - DashboardAttention: no detail line and no loading state;
  - no generic SourcePicker yet.
- **Leftovers:**
  - old tab buttons in Test Data and UI Test Automation, and old header buttons in System Settings;
  - `PreparedCaseTracePanel` and `SddRequirementTestEvidence` are still raw HTML;
  - dead CSS in `artifact-traceability.css`;
  - empty wrapper divs on Change Traceability in GitHub mode;
  - other pages still use their own environment selects instead of the kit EnvironmentPicker.
- **Firewall facts:** the analyzer version was not bumped, so older imports show «not read» until the project is imported again.
- **UiGallery:** no examples yet for ReadinessPage's three new parameters (`Navigation`, `TitleTestId`, `Notices`).

## 5. User setup in Azure DevOps and QA (unchanged from 14 December)
- **Variable group `M2lbE2eTests`:** the two password secrets, plus «Permit» on the first run.
- **The ID-porten TEST variables and secrets.**
- **From BirkNext:** the first «Godkjenn og send» followed by the pull request. Then create the pipeline (nightly) and mark «Pipelinen er opprettet».
- **«Bypass policies»** on M2lbE2eTests must be Not set / Deny for admins.
- **QA users and roles:**
  - `testbruker-begrenset` must have no Kode 6/7 access;
  - testbruker01 needs `SkoleService:ViewReport`;
  - a dedicated synthetic Skolenærvær child, and a TestID reporter with PRIV in TT02.
- **Then:** approve «Skolenærvær lesing» and «Kode 6 og 7 synlighet», import the TRX from the first green run, and confirm the Skolenærvær form model in TT02.

## 6. Waiting on other teams
- **M2LB:**
  - Henvisning and Handlingsplan have no API;
  - Bufdata delivery is not implemented;
  - should M2LB's PR pipeline trigger M2lbE2eTests?
- **SCIM adapter:**
  - who consumes `entra.brukere`?
  - what removes roles when Entra deactivates a user?
  - should the event be published after the save, or through an outbox? (`ScimUserService.cs`: the publish comes before `SaveChangesAsync`)
- **MU:**
  - there is no message-status API;
  - is the QA channel routing in place?
  - are the receipt and Feilmelding routing confirmed?
  - are the alert rules deployed?
  - **Rotate the credentials and the private key** found in the MU Terraform ZIP (see the MU audit in `docs/audits/`).
- **The other AI tool:** remove its run folder `BirkNext-wt-pwrun` when its run is finished.

## 7. Parked
- **OpenSpec end-to-end:** «not yet». Fixture data and two audits are already pushed.
- **GitHub open decisions:**
  - Test Plans on GitHub (needs write access);
  - Azure DevOps run history in Pipeline Review;
  - more than one GitHub connection;
  - GitHub Enterprise Server;
  - confirmed `AB#` links.
- **Out of scope for now:**
  - flows that change data;
  - UI flows as testflyt;
  - k6/PTR and UI Test Automation as testflyt consumers;
  - more integration chains.
