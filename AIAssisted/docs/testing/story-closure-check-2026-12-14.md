# Story closure check — design and audit (2026-12-14)

**Question it answers:** «Can this user story be closed?» A test lead did this by hand for an M2LB story (pipeline fixes plus a NuGet
vulnerability fix). The page gathers the same facts and gives **one verdict**: Ready to close / Ready with limits / Not ready.

## Where it lives

- **Route:** `/implementation-traceability/story-closure`, the second view of **Change Traceability**. Both pages show the kit `Tabs` as links:
  «Work items and changes» | «Story closure check».
- **Menu:** Traceability & Impact → **Story Closure Check**, right below Change Traceability. It is also in the shared Traceability & Impact
  workspace.
- **Why here:** the check reads the same Azure DevOps chain as Change Traceability (work item → pull request → commit → files) and then adds
  what decides closure. It gets its own sidebar row because Change Traceability is off by default. The check is useful with a System Settings
  connection alone, so hiding it behind that switch would hide it from most testers.
- **Feature Visibility:** core switch `StoryClosureCheck` («Story Closure Check»), **on by default**.
  - Registered in: `AdminService.CoreFeatures`, `FeatureVisibilityInfo`, `appsettings.json`, `FeatureVisibilityDto`/`FeatureVisibilityService`,
    the `NavigationCatalog` row, and the guard tests (inventory 30 switches / 61 entries, taxonomy, defaults).
  - Switched off, the row disappears and the Change Traceability tab is hidden. A deep link shows only «Story closure check is turned off» with
    *Open Feature Visibility*, and nothing is read.
- **Language:** the page is in English, like Change Traceability. The Azure DevOps comment and the Teknisk testing cases are in Norwegian. The
  user guide is in Norwegian: the GuideProject card `#story-closure` and the GuideHowTo journey 20 `#tt-story-closure` «Sjekk om en brukerhistorie
  kan lukkes».

## The verdict

`StoryClosureVerdict.Evaluate` = the shared `ReadinessEngine` over **exactly the listed checks**.

| Check status | Kit state | Readiness fact | Counts as |
|---|---|---|---|
| Verified | Passed | Ok | green |
| Failed | Failed | **Blocker** | Not ready |
| Limited | Warning | **Limit** | Ready with limits |
| Not verified | Unavailable | **Limit** | Ready with limits (never green) |
| Reported (developer) | Info | Info | never verified |
| Info (context) | Info | Info | neutral |

The page headline is computed from the same evaluation (`StoryClosurePresentation.Headline`), so it is never greener than its rows. Every row
shows its **source** and **Checked** time, and the StatusSummary note shows the overall «Checked» time.

## Facts and sources

| # | Group | Facts | Source | Not known → |
|---|---|---|---|---|
| 1 | Implementation in source | Changed/deleted files of merged PRs vs the newest imported snapshot's file index. «Changed lines»: does the snapshot commit contain the merge commit (ADO merge base)? | ADO PR iterations/changes; `IReviewSourceEvidenceProvider` snapshot; ADO `mergebases` | No ADO / no merged PR / no snapshot / no file index → Not verified. Snapshot older than merge → Limit. ZIP without commit → «Changed lines» Not verified. |
| 2 | Pull requests | Merged + approved (vote ≥ 5) → Verified; merged without approval → Limit; open → Failed; abandoned → Info. The description stays collapsed; claims such as «43/43 tests passed» are a separate **Reported** row. | ADO `git/pullrequests/{id}` | Not readable → Not verified. No linked PR → Failed. |
| 3 | Pipeline runs after merge | Expected pipelines = Pipeline Review `ProbeAsync` per changed path (no templates, no PR validation). Plus builds on the merge commit. Newest run on the target branch since the merge. | ADO `build/definitions` (yamlFilename) + `build/builds` | Succeeded → Verified; Partial / In progress / Not run since merge → Limit; Failed / Canceled → Failed; definitions unreadable or unknown result → Not verified; no ADO → «Not verified: Azure DevOps not connected» + *Open Azure DevOps settings*. |
| 4 | Automated tests | Test projects per pipeline (Runs → Info; built only / opt-in → Limit). Imported TRX counted only when run **after** the merge. | Pipeline Review test steps (`IClosurePipelineTestFacts`); workspace TRX (sent by the page) | No test steps / no TRX after merge → Not verified; failed tests → Failed. |
| 5 | Vulnerabilities and dependencies | Packages declared in changed files, their open advisories, other modules on other versions, indirect packages. | Dependency Review declared dependencies + newest Dependency Health runs (`IClosureDependencyFacts`) | Open advisory → Failed; no run checked the version → Not verified; indirect not checked → Not verified; **other modules** → Limit «PersonService and MeldingsutvekslerReceiver still use M2LB.Common 6.3.0/6.2.0: check separately». It becomes Info when the scope is limited (user confirm, or the acceptance criteria say «kun/only/begrenset til …» and name a pipeline). |
| 6 | Manual testing needed? | Classification of the changed paths. | Path rules | Pipeline/build/dependency only → Info «technical verification only». Build/package change in a deployable project → Limit «Smoke test of the affected flows». Application source → Limit. Nothing read → Not verified. |
| 7 | Suggested technical test cases | TC01… from the facts (pipeline green after merge, TRX published, built-only projects, vulnerability scan, other modules, smoke test, functional). | — | Created only after a kit confirm, in one technical testplan «Lukkesjekk US {id} – {title}» (idempotent `CreationRequestId story-closure:{id}`). Each case has Origin `story-closure|{key}`, so it is **never duplicated**; a re-check marks it «In Teknisk testing». |
| 8 | Comment for Azure DevOps | Norwegian: Vurdering, «Bekreftet:», «Rapportert av utvikler (ikke verifisert av BirkNext):», «Åpne punkter:», Manuell testing, the suggested cases, Omfang. | — | Copy only (kit `CopyText`); never posted. |

## Pipeline Review and Dependency Review facts (wired after rebase onto 224002cb)

### Pipeline Review: `PipelineReviewClosureTestFacts.FromTestRuns`

- Reads `PipelineReviewResult.TestRuns` (`PipelineTestRunSummary`) for each pipeline that touches the change. Runs → Info; BuiltNotRun → Limit
  «Built only»; NotBuiltOrRun → Limit «Neither built nor run»; OptIns → Limit «Runs only on opt-in (VAR=value)».
- TRX publishing comes from `ResultsPublished` and the results-not-published/not-produced observations.
- The other `PipelineTestRunReadiness.Facts` become rows in «Automated tests». «Test step likely fails» is a Blocker → **Failed** → Not ready.
  Results not published / unresolved targets / a solution without tests → Limit.
- Evidence analysed before CI/CD v5 falls back to the review's test steps.

### Dependency Review: `DependencyReviewClosureFacts.WithSupplyChain`

- Reads the newest Dependency Review run for the imported snapshot (`PrimarySnapshotId`, otherwise the newest run).
- `DependencySupplyChainFacts.For(result)` becomes rows in «Vulnerabilities and dependencies»: in-source versions, indirect packages, build
  settings (NoWarn / TreatWarningsAsErrors / NuGetAudit) and ignore files. These are never a Blocker; «not known» is a Limit.
- The review's indirect-packages fact replaces the Dependency Health «Indirect packages» row.
- With the scope limited, in-source version differences become Info.
- No review run gives one «Supply-chain checks: Not verified» row with *Open Dependency Review*.
- Both sources stay interfaces (`IClosurePipelineTestFacts`, `IClosureDependencyFacts`) registered in `Program.cs`.

### Messaging Review: `MessagingReviewClosureFacts` (`IClosureMessagingFacts`, 2026-12-14)

- `MessagingClosureHook.Evaluate(changed files, touched packages, review of the imported snapshot, latest stand-in run)` decides whether the story
  touches messaging: a handler or endpoint file, a `WolverineFx*` package, or the library the services register Wolverine through (M2LB.Common).
- When it does, «Automated tests» gets «Run Meldinger røyktest in QA»: Verified by a passed result recorded in a QA testmiljø after the merge in
  the project's «Meldinger røyktest»; Failed when the latest such result failed; otherwise a Limit (no project chosen = it cannot read results).
  A stand-in result names no testmiljø and never counts. BirkNext never sends a message to QA.
- The latest stand-in check run is an Info row («Messaging stand-in checks»). Tests: `StoryClosureMessagingFactsTests`.
- `POST api/story-closure/check` carries `[ProductionNotShown]`. Snapshot-derived names, versions and pipelines go through the production rule.
- Proposal keys never carry a name: `story-{id}:{kind}:{12 hex}`, a SHA-256 of stable ids (the pipeline's YAML file, else its definition id; the package id; the test project), computed server-side before the scrub. The scrub cannot change a key, so a re-check finds the case it created even when a name holds a production word. `POST test-cases` accepts only keys of that shape for the story (`StoryClosureRules.IsProposalKey`). Test: `A_production_word_in_a_name_never_changes_a_key_so_a_recheck_never_creates_a_case_twice`.

## M2LB example mapping (the manual review → the check)

This is the closure review of a pipeline + NuGet vulnerability story. The names are the review's own. The tests use synthetic data only.

| Manual review | Check row / proposal |
|---|---|
| PR merged and approved | Pull request {id}: Verified |
| PR text «43/43 tests passed» | Reported in pull request {id}: **Reported** (not verified) |
| Proxy pipeline green after merge, deploy to DEV | Pipeline «…»: Verified, tag «Deploys to DEV»; **TC01** «… kjører grønt etter merge, inkludert deploy til DEV» |
| Test results published | **TC02** «Testresultater (TRX) fra … er publisert»; TRX row Verified when imported after merge |
| Built-only / opt-in test projects (E2E, Aspire) | Test project row Limit; **TC03–TC04** «… bygges, men kjøres ikke i …» |
| `dotnet list package --vulnerable` clean | Package row (no open advisories) Verified; **TC05** «Sårbarhetsskanning i … er ren» |
| Other pipelines (e.g. Release) not run since merge | Pipeline row Limit «Not run since the merge»; TC06 for that pipeline |
| PersonService 6.3.0 / MeldingsutvekslerReceiver 6.2.0 | Limit «… still use M2LB.Common 6.3.0/6.2.0: check separately»; **TC07** «Sjekk PersonService og MeldingsutvekslerReceiver …» (dropped when the scope is limited) |
| Shared library upgrade → smoke test | Manual testing: Limit «Smoke test of the affected flows»; **TC08–TC09** «Røyktest av …» |
| Verdict «klar for teknisk verifisering» | «Ready with limits», with the comment «Vurdering: Klar for teknisk verifisering. Lukk når de åpne punktene er sjekket.» |

## Kit additions

- `CopyText` (BirkNext.Ui, UiGallery entry): read-only wrapped text plus a Copy button and a status line («Copied» / why not). It never sends the
  text anywhere.
- `ChangeTraceabilityTabs` (Web component): the two views as link tabs, shown only when both switches are on.

## Tests

- Backend `backend/BirkNext.Api.Tests/Unit/StoryClosure/StoryClosureRulesTests.cs`:
  - the verdict per combination (all verified → Ready; pipeline not readable → Limited; failed pipeline / open advisory / open PR → Not ready;
    no ADO → Not verified with the settings link);
  - the snapshot is older than the merge; TRX from before the merge does not count;
  - PR claims are Reported;
  - other modules and the scope;
  - the acceptance criteria scope;
  - classification;
  - proposals have stable keys, no duplicates and AlreadyCreated;
  - the Norwegian comment;
  - `RunState` mapping;
  - pipeline runs, work item, PRs and changes read through a stub-handler stand-in ADO (GET only);
  - the Feature Visibility default.
- bUnit `frontend/BirkNext.Web.Tests/Pages/StoryClosureCheckTests.cs`:
  - the headline comes from the facts (limits / not ready);
  - Reported rows; problem groups are open;
  - create-cases and scope ask first in the kit dialog (cancel does nothing);
  - the comment is copied, not posted;
  - the disabled check button says why;
  - Feature Visibility off: the page shows nothing but why and where;
  - tabs; kit-only source scan.
- Guard tests updated:
  - FeatureVisibilityInventoryTests (30 switches, 61 entries);
  - FeatureVisibilityTaxonomyTests (row present by default and removed when off);
  - NavMenuLayoutTests;
  - FeatureVisibilityDefaultsTests.
- Playwright `frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/StoryClosureCheckWorkflowTests.cs`, against `AzureDevOpsStandIn` with
  the story endpoints in `AzureDevOpsStandIn.Story.cs`:
  - import, connect, check → «Ready with limits» (a ZIP has no commit);
  - Verified pipeline / PR, Reported claim;
  - no horizontal scroll at 1440/390 px; StableRender;
  - create the cases after the confirm; a re-check shows none twice;
  - copy the comment; 0 writes to ADO;
  - screenshots per step.
