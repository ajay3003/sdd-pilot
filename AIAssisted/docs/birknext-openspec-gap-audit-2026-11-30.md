# BirkNext — OpenSpec gap audit after the 008 merge (2026-11-30)

**Status:** read-only source audit at HEAD `7c73c883` of `feature/openspec-isolated-route`. Nothing was built, run or changed for it. The audit was written by a delegated reviewer; the main findings were spot-checked against the code before this report was committed.

**Verified directly in code before committing:**
- **G1 (one scenario, three module labels):**
  - `ModuleStructure.StrongRoot` returns `"openspec"` for `openspec/specs/<cap>/spec.md`. The folders are [openspec, specs, cap], `specs` is at len-2, and `spec.md` is a Spec Kit document name.
  - `TestPlanSuggestionService.Overview.cs:115-123` files OpenSpec paths under «Uten modultilknytning».
  - `PlanStructure.ModuleOf` returns «Prosjektnivå». The project-level label in `57355d60` contributed to this inconsistency; choosing one label is a product decision (G1).
- **G3:** `ScenarioGrouping.SpecificationOf` reads only `Story.SpecificationPath`, so story-less OpenSpec scenarios fall under «Uten spesifikasjon».
- **G6:** the module preset criterion is built as `«… i {module}/specs/»`, which reads «… i Prosjektnivå/specs/» for project level. That's wrong text, from the 008 «Foreslått testplan» feature.

Items marked **UNVERIFIED** below still need a test or a browser check.

---

- **Worktree:** `C:\Users\ajaan\source\sdd-repos\BirkNext-OpenSpec`, HEAD `7c73c883` (the merge of 008 plus `57355d60`, "OpenSpec root is the project level").
- **Paths:** all paths below are relative to `AIAssisted/`. Line numbers are from HEAD.
- **Method:** source reading only. Nothing was built, run, or changed.
- **Labels:**
  - **CODE**: the code proves this.
  - **DOC**: the implementation report claims this.
  - **UNVERIFIED**: an inference from code paths that needs a browser or test check.

---

## 0. Headline findings

1. **Three different module answers for the same OpenSpec scenario (CODE).**
   - **Testoversikt says «Uten modultilknytning».** `backend/BirkNext.Api/Services/TestPlanning/TestPlanSuggestionService.Overview.cs:115-123` has an explicit guard keyed on the catalog marker.
   - **Finn og forstå, plan suites and «Foreslått testplan» say «Prosjektnivå».** They call `shared/TestPlanStructure.cs:156,163-168,178-185`, where `ModuleOf(string)` returns "Prosjektnivå" when `SpecificationModule` is null. `E2EFollowUpDecisionTests.cs:105` pins this.
   - **Teknisk testoversikt and every explorer say «openspec».** The cause is `ModuleStructure.StrongRoot` at `shared/ModuleStructure.cs:32-44`:
     - For `openspec/specs/auth/spec.md` the folders are [openspec, specs, auth], "specs" is at index len-2, and the file name `spec` is a Spec Kit name, so the root is `"openspec"`.
     - `TechnicalTestingDashboard.Classify` (`frontend/BirkNext.Web/Services/TechnicalTestingDashboard.cs:88-99`) and `ArtifactModules` (`frontend/.../Explorers/ArtifactModules.cs:29-32`) use this rule and have no OpenSpec guard.
     - Commit `57355d60` fixed only `PlanStructure.SpecificationModule` and `TestScenarioDiscoveryEngine.PathModule`.
2. **Each OpenSpec change proposal becomes an explorer "module" (CODE, same rule).** `openspec/changes/<id>/specs/<cap>/spec.md` gives `StrongRoot = "openspec/changes/<id>"`, and every archived change gets the same treatment. These modules appear in the shared module/specification picker that Manual Testing also uses.
3. **Drilling from Testoversikt to Finn og forstå is likely broken for OpenSpec (UNVERIFIED, strong code signal).**
   - `ManualTestingDrillNavigation.ExplorerModule` (`frontend/.../ManualTestingDrillNavigation.cs:19-20`) maps «Uten modultilknytning» to the explorers' project level "".
   - The explorer files `openspec/specs/...` under module "openspec" (point 1).
   - So `SelectSpecificationAsync` (lines 40-41) will most likely return «Spesifikasjonen … finnes ikke i modulen …».
4. **Finn og forstå's default groupings collapse an OpenSpec project into one bucket each (CODE).**
   - **Brukerhistorie:** every scenario goes to «Scenarioer uten brukerhistorie» (`frontend/.../ScenarioGrouping.cs:39-41`).
   - **Spesifikasjon:** every scenario goes to «Uten spesifikasjon», because `SpecificationOf` reads only `Story.SpecificationPath` (`ScenarioGrouping.cs:49-52,71-72`).
   - **Modul:** one group, «Prosjektnivå».
   - Capability and requirement, the natural OpenSpec hierarchy, are not a grouping axis anywhere.
5. **Planlegg og klargjør shows false requirement-link warnings (CODE for the logic; UNVERIFIED in the browser).**
   - Case requirements are `os:` keys (`OpenSpecModelBuilder.cs:322,326`).
   - The link options come from the browser's Spec Kit parse (`RequirementLinkPresentation.cs:27-31`), which finds no `os:` ids. The parse is wrong for OpenSpec because OpenSpec requirements have no FR ids.
   - So `Rows` (lines 126-133) marks each automatic link «Not found in the current specification — removed or renamed; not counted» (warn, line 182) when a specification is selected, otherwise «Not checked».
   - Manual linking has no options at all.
6. **Implementation-gap evaluation at import is not routed (CODE).**
   - `ProjectImportService.cs:115,~190` runs `ImplementationGapService.EvaluateDocumentsAsync` with the Spec Kit `ImplementationGapExtractor`.
   - `ImplementationGapExtractor.cs:82-83` classifies by file name only, so `openspec/changes/*/tasks.md` and delta or archived `spec.md` files are read as Spec Kit documents.
   - The format consumer table does not list this path, and nothing on screen marks it.
7. **«Ikke støttet / Ikke verifisert» appears only in System Settings (CODE vs DOC).**
   - The markings live in `SpecificationFormatConsumers.All` (`Controllers/SpecificationFormatController.cs:140-155`), rendered by `SpecificationFormatSettingsCard`.
   - No explorer or review page shows an OpenSpec notice. Only `ManualTesting.razor:53-54` (`OpenSpecSourcePanel`), the settings card and System Settings reference OpenSpec.
   - The report's §2 and §14.3 wording («markert … for OpenSpec») is true only for the settings table.
8. **Dashboard ensure-discovery does read the OpenSpec catalog (CODE).** No gap here, apart from the problem case below.
   - `ProjectDiscoveryEnsurer.cs:25-29` posts `Workspace=null`. The resolver (`ScenarioSourceBasisResolver.cs:121-126`) then reads `catalogs.EvidenceAsync(...)`, which is format-neutral stored evidence and so includes OpenSpec, and adds the OpenSpec limitation (lines 149-153).
   - `OpenSpecIntegrationTests.M01` exercises the same `Workspace=null` request shape.
   - **Gap:** when the route stored no catalog (`OPENSPEC_ROOT_MISSING` / `OPENSPEC_NO_CURRENT_SPECIFICATION`), `browser` is null, so the lines 157-158 note is never added. The ensurer reports success and Teknisk testoversikt shows 0 scenarios instead of «ikke beregnet» or the route problem.

---

## 1. Consumer inventory

**How each consumer reads OpenSpec:**
- **R**: through the router or the catalog marker (format-aware).
- **N**: reads the stored, format-neutral catalog or evidence, so it gets the OpenSpec evidence without knowing it.
- **SK**: Spec Kit parse (browser or backend) with no OpenSpec handling.
- **M**: marked in the System Settings consumer table only.

### 1a. Backend

| Consumer | How it reads | OpenSpec handling | Evidence |
|---|---|---|---|
| `ProjectImportService.SpecificationCatalogAsync` | R | Router; falls back to a direct Spec Kit capture only when no router is registered | `Services/ProjectImport/ProjectImportService.cs:154-176` |
| `SpecificationProcessingRouter` / `OpenSpecProcessingRoute` | R | The single format decision; no fallback | `Services/Specifications/SpecificationProcessingRouter.cs:30-43,49-83` |
| `ScenarioSourceBasisResolver` | R + N | `FormatFor(primaryKey ?? projectKey)`; rejects a working draft (400); marker-aware limitations; no browser fallback for OpenSpec | `Services/TestPlanning/ScenarioSourceBasisResolver.cs:102-112,145-159` |
| `TestScenarioDiscoveryService` | N (via resolver) | `MarkModulesWithoutUi` runs on all candidates | `TestScenarioDiscoveryService.cs:300-307,358` |
| `TestScenarioDiscoveryEngine.FromSpecification` | N | Uses `SourceIdentityKey` when present; a requirement-only title starts with `r.Id` (an `os:` key) | `TestScenarioDiscoveryEngine.cs:250-304` (title at 297) |
| `TestScenarioDiscoveryEngine.SpecModule` / PD-3 | N | Root OpenSpec counts as project level (null, never marked); `M/openspec/specs` counts as module M | `TestScenarioDiscoveryEngine.cs:888-908` |
| `TestPlanSuggestionService.Overview` (Testoversikt) | R (marker) | OpenSpec paths become «Uten modultilknytning» | `TestPlanSuggestionService.Overview.cs:113-124` |
| `OpenSpecStatusService` / `SpecificationFormatController` | R | Status, source changes, reconciliation | `Controllers/SpecificationFormatController.cs` |
| `AdoTestPlanTransferService` | R (marker) | Preview only; transfer refused with 409 and logged | `AdoTestPlanTransferService.cs:52-66,191-196` |
| `AdoTestPlanExporter` (file) | N | Allowed; `os:` keys appear under «Requirements (BirkNext ids)» | `AdoTestPlanExporter.cs:98,209-213,372` |
| `AdoTestResultsService` | – | Read-only from ADO; no OpenSpec guard needed | `AdoTestResultsService.cs:10-17` |
| `DataQualityEngine` | R (marker) | OpenSpec reconciliation replaces the Spec Kit reference checks | `Services/DataQuality/DataQualityEngine.cs:51-55,126-150` |
| `SystemGuideGenerationService.RunAsync` | N | Reads stored evidence (OpenSpec included); marked «Ikke verifisert» (M) | `SystemUnderstanding/SystemGuideGenerationService.cs:48-50` |
| `SystemGuideService.GenerateSpecificationCandidatesAsync` | SK | Compatibility entry; only test caller is `SystemGuideTests.cs:121` | `SystemGuideService.Generation.cs:358-360` |
| `UserStoryStatusService` | N | OpenSpec has `Stories=[]`, so the result is empty (correct, silent) | `UserStoryStatusService.cs:32-42` |
| `SpecificationCatalogController` (Current/Check) | N | `os:` ids normalised to upper case by `NormalizeId` | `SpecificationCatalogController.cs:14-22`, `shared/SpecificationCatalogContracts.cs:85` |
| `JourneyRequirementLinkStore`, `IntegrationSuiteService` | N | Resolve ids against the catalog; `os:` works only if typed exactly; not verified | `JourneyRequirementLinkStore.cs:45-50`, `IntegrationSuiteService.cs:787` |
| `StoryGroupingService` | N | Story-based; nothing to group for OpenSpec | `StoryGroupingService.cs:61-66` |
| `PreparedCaseTraceability` / `TestCoverageReviewService` | SK (browser requirement ids) | `os:` requirement gets «not a requirement of the reviewed specification»; Test Coverage marked «Ikke verifisert» (M) | `PreparedCaseTraceability.cs:136,153,174`; `TestCoverageReviewService.cs:125` |
| `ImplementationGapService` / `ImplementationGapExtractor` (import time) | SK | **Not routed, not marked.** OpenSpec change `tasks.md` and delta specs are read as Spec Kit | `ImplementationGapExtractor.cs:79-88,234-237`; `ProjectImportService.cs:186-195` |
| `DeliverySnapshotParser` / `DeliveryReportingImportService` / `WeeklyReportBuilder` | SK | Separate upload; marked «Ikke verifisert» (M) | `DeliveryReportingImportService.cs:88` |
| `DotNetXunitTestDiscoveryProvider`, `TestBehaviorSourceAnalyzer`, `SourceUiExtractor` | SK (FR ids in code) | No test can reference an OpenSpec requirement, so automatic test↔requirement links are always 0 for OpenSpec | `DotNetXunitTestDiscoveryProvider.cs:183-209`; `TestBehaviorSourceAnalyzer.cs:61`; `SourceUiExtractor.cs:286` |
| `SuggestedPlanBuilder` / `SuggestedTestPlans` (008) | N | Uses `PlanStructure.ModuleOf`, so the preset is «Modul Prosjektnivå» | `SuggestedPlanBuilder.cs:15-33`; `shared/SuggestedTestPlans.cs:77,107,132-149` |

### 1b. Frontend

| Consumer | How it reads | OpenSpec handling | Evidence |
|---|---|---|---|
| `ManualTesting.razor` (Testoversikt) + `OpenSpecSourcePanel` | R (server) | Panel shown only for OpenSpec; ensure-discovery | `Pages/ManualTesting.razor:53-54,1288` |
| `ProjectDiscoveryEnsurer` (008) | N | `Workspace=null`, so the server reads the OpenSpec catalog | `Services/ProjectDiscoveryEnsurer.cs:15-30` |
| `TechnicalDashboard.razor` / `TechnicalTestingDashboard` (008) | N + SK module rule | **No guard: module "openspec"** | `TechnicalTestingDashboard.cs:57-99`; `TechnicalDashboard.razor:148` |
| `ManualTestingWorkspace` (Finn og forstå / Planlegg inputs) | SK (browser) | Browser Spec Kit evidence is sent; the server ignores its scenarios for OpenSpec but uses its path and `ArtifactScope` | `ManualTestingWorkspace.cs:57-58,117-127`; `TestCoveragePresentation.cs:18-56` |
| `ScenarioGrouping` (Finn og forstå axes) | N | **Story and Specification axes collapse; Module = Prosjektnivå** | `ScenarioGrouping.cs:35-52,68-72` |
| `ManualTestingDiscover.razor` default grouping | – | Default is Story-first, so one bucket for OpenSpec | `ManualTestingDiscover.razor:2544-2547` |
| `TestPlanSuggestionsPresentation.DefaultGrouping` | N | No stories, so falls back to Area (= capability path, or null with one capability) | `TestPlanSuggestionsPresentation.cs:352` |
| `SuggestedPlanPanel.razor` (008) | N | Shows «Modul Prosjektnivå» with criterion «…i Prosjektnivå/specs/» (wrong text) | `shared/SuggestedTestPlans.cs:107` |
| `RequirementLinkPresentation` / `LinkedRequirementsPresentation` (Planlegg) | SK (browser options) | **False «Not found» / «Not checked»** | `RequirementLinkPresentation.cs:27-31,122-133,181-183` |
| `ManualTestingDrillNavigation` | SK module rule | **Testoversikt module does not match the explorer module** | `ManualTestingDrillNavigation.cs:19-20,27-45` |
| `ArtifactModules` / `ArtifactExplorerContext` / `SpecificationScopePicker` | SK | Module "openspec" plus one module per change; marked «Ikke støttet» (M, Specifications Explorer only) | `Explorers/ArtifactModules.cs:29-32`; `shared/ModuleStructure.cs:32-44` |
| `SpecExplorerService` / `SpecificationExplorer.razor` / `SpecExplorerPanel` | SK | Parses `#### Scenario:` headings as BDD scenarios (regex at line 59) and finds no FR ids; M = Ikke støttet | `SpecExplorerService.cs:59-71` |
| `TestCoverageReview.razor` / `TestCoveragePresentation` | SK | M = Ikke verifisert | `TestCoveragePresentation.cs:18-56` |
| `ArtifactTraceability.razor`, `Traceability.razor`, `TraceabilityView`, `SddTraceabilityMatrix`, `TraceabilityModelBuilder`, `SddEvidenceGraphService` | SK | **Not in the consumer table**; no marking | – |
| `TaskExplorer.razor` / `TaskExplorerService`, `PlanExplorer.razor`, `TaskToSpecAlignment.razor` / `TaskSpecAlignmentService`, `ImplementationReview.razor` | SK | **Not in the consumer table**; `openspec/changes/*/tasks.md` would be parsed as Spec Kit tasks (UNVERIFIED in the UI) | – |
| `DocumentationDrift` (`RootsOf`) | SK module rule | **Not in the consumer table**; module "openspec" | `Services/DocumentationDrift.cs:242` |
| `SpecificationReviewProjection`, `QualityReview.razor`, `Dashboard.razor` / `DashboardPresentation`, `QAReadinessService`, `WorkflowReadinessService`, `DeliveryReadinessService` | SK | **Not in the consumer table** (Release Readiness and Delivery are listed); figures come from the Spec Kit parse of OpenSpec files | – |
| `SpecificationFormatSettingsCard` | R | Format choice, impact, consumer table, reconciliation | `Components/Admin/SpecificationFormatSettingsCard.razor` |

---

## 2. Gap matrix

**Severity:**
- **BP**: blocks the pilot (the GO conditions in §15 cannot be met, or a tester is misled on a pilot page).
- **DG**: degrades.
- **CO**: cosmetic.

**PD** = the fix needs a product decision.

| # | Area/page | Current OpenSpec behaviour (evidence) | Gap | Sev | Suggested fix | PD |
|---|---|---|---|---|---|---|
| G1 | Module attribution, all pages | Testoversikt says «Uten modultilknytning» (`Overview.cs:123`); Finn og forstå, plans and presets say «Prosjektnivå» (`TestPlanStructure.cs:156`); Teknisk testoversikt and explorers say «openspec» (`ModuleStructure.cs:32-44`, `TechnicalTestingDashboard.cs:89-90`) | Three answers for one scenario; scope filters and drills do not line up | BP | Pick one label for root OpenSpec. Make `ModuleStructure.StrongRoot` ignore `openspec/specs` and `openspec/changes/**` (or treat `<M>/openspec` as root M), so Overview, Technical, explorers and `PlanStructure` share one rule. Update `M01` (asserts Unassigned) and `E2EFollowUpDecisionTests:105` (asserts Prosjektnivå) together | Yes («Prosjektnivå» or «Uten modultilknytning») |
| G2 | Testoversikt → Finn og forstå drill | «Uten modultilknytning» maps to explorer project level, but the file is in explorer module "openspec" (`DrillNavigation.cs:19-20,40-41`) | Drill likely fails with «finnes ikke i modulen» (UNVERIFIED) | BP | Fixed by G1, or make the drill fall back to a path-only lookup across modules; add a bUnit or Playwright drill test | No |
| G3 | Finn og forstå grouping | Story axis gives one bucket; Spesifikasjon gives «Uten spesifikasjon» (`ScenarioGrouping.cs:49-52,71-72`); Module gives one group | No way to browse by capability or requirement; the default view is a flat list in one group | BP for usability in the pilot browser check | `SpecificationOf` falls back to the evidence file (as `PlanStructure.ModuleOf` already does at 178-185); for OpenSpec, default to Spesifikasjon (capability) → requirement; optionally add a «Krav» axis | Yes (axis and default) |
| G4 | Planlegg og klargjør requirement links | `os:` key shown as «Not found … removed or renamed» or «Not checked» (`RequirementLinkPresentation.cs:126-133,182-183`); manual link search is empty | False warning on every OpenSpec case; testers cannot link requirements | BP | For OpenSpec projects, take options from the server catalog (`SpecificationCatalogController.Current`) instead of the browser parse, or suppress validity with an explanatory label | Partly (should `os:` keys be shown at all?) |
| G5 | `os:` key visibility | Requirement-only title is `"{r.Id}: …"`, so it reads «os:auth/session-timeout: Session timeout: …» (`TestScenarioDiscoveryEngine.cs:297`); case requirement ids, ADO file export and `TestCaseRequirement(id,id)` also carry the key | DOC §6.7 says `os:` keys are «forklart i UI»; no explanation found outside the settings and consumer text | DG | Show the requirement name as the title and the key as a secondary, labelled BirkNext key | Yes |
| G6 | Suggested plan presets (008) | One preset «Modul Prosjektnivå»; criterion text «…spesifikasjonene i Prosjektnivå/specs/» (`SuggestedTestPlans.cs:77,107`); requirement-only candidates are excluded by default (132,143), which is correct | No per-capability preset; wrong criterion text (also wrong for Spec Kit root specs) | DG | Add a «Capability» preset kind for OpenSpec, or reuse the Spesifikasjon value from G3; fix the criterion text for project level | Yes |
| G7 | Teknisk testoversikt module (008) | `PathsOf` gives `openspec/specs/x/spec.md`, which `StrongRoot` maps to module "openspec" (`TechnicalTestingDashboard.cs:57-99`); `ApplicationLevel` (43) does not count them | Module list shows an «openspec» module; module scope does not match Testoversikt | DG | Fixed by G1 | No |
| G8 | Explorer modules for changes and archive | Each `openspec/changes/<id>` and archived change becomes a module in the shared picker | Testers can select a proposal "module" in the Manual Testing picker; the resolver then falls back to all current specs with a limitation (`Resolver.cs:150-152`) | DG | Exclude `openspec/changes/**` from module roots (G1) | No |
| G9 | Plan suites / plan structure | Modul gives one suite; Brukerhistorie gives «Uten brukerhistorie»; Area = full spec path (or none when there is a single capability; `Resolver.cs:136`) | Plans cannot be structured by capability or requirement | DG | Capability axis usable for plans (Specification is excluded by `UsableForPlan`, `TestPlanStructure.cs:323-325`) | Yes |
| G10 | ADO export | Transfer blocked (CODE, tested); file export allowed with `os:` ids and suites «Prosjektnivå» / «Uten brukerhistorie» | Acceptable for the pilot; suite names poor | CO | Follows G3/G9 | No |
| G11 | Ensure-discovery with no OpenSpec catalog | Route problem: no catalog, `browser` null, so no limitation (`Resolver.cs:157-158`); ensurer returns success | Teknisk testoversikt shows 0 instead of the route problem | DG | Add a limitation or problem whenever `openSpecConfigured && imported is null`, independent of `browser`; dashboards show «ikke beregnet» | No |
| G12 | Implementation gaps at import | Spec Kit extractor over `openspec/changes/*/tasks.md` and delta specs (`ImplementationGapExtractor.cs:82-83`) | Silent Spec Kit fallback, against the §2 principle; Implementation Review and Task Alignment show proposal data | DG | Gate `ImplementationGapsAsync` on the router format (skip or mark for OpenSpec); add it to the consumer table | Yes (skip or support) |
| G13 | Consumer table completeness | 11 rows (`SpecificationFormatController.cs:144-154`) | Missing: Teknisk testoversikt, Foreslått testplan, Implementation Review / Task Alignment / Task & Plan Explorer, Artifact Traceability / Traceability views, Documentation Drift, Specification Review, Quality Review, Dashboard | DG | Add rows with an honest status | No |
| G14 | On-page marking | Explorer and review pages show nothing for an OpenSpec project | A tester outside System Settings sees Spec Kit-parsed OpenSpec data without a warning | DG | Shared banner component driven by `GET api/specification-format` for the active application | Yes (which pages) |
| G15 | Test↔requirement links from code | FR-id extraction only (`DotNetXunitTestDiscoveryProvider.cs:183-209`) | Existing automated tests never cover an OpenSpec requirement; coverage is always «uten test» | DG | Accept as a known limitation for the pilot; later allow `os:` keys or a requirement-name trait | Yes |
| G16 | Identity: one root vs several | Scope is empty for one root and a slug of the root folders for more (`OpenSpecSourceDiscovery.cs:72`) | Adding a second `openspec/` root (e.g. a module gets its own) changes **every** existing `os:` key, so all cases show as removed + new. Same for an archive wrapper folder that changes between imports (UNVERIFIED: common-folder handling at 52,93-96 removes only a shared first folder) | DG (P2, but part of the §15 identity review) | Decide this rule explicitly in the identity review; consider always scoping by root path relative to the repository | Yes |
| G17 | Wrapped ZIP («repo-main/openspec/specs/…») | Import keeps the archive root in paths (`ProjectImportService.cs:303-307` uses it for the name), so `PlanStructure.SpecificationModule` returns module "repo-main" and `StrongRoot` returns "repo-main/openspec" (UNVERIFIED end to end) | Module labels differ again; PD-3 may mark «repo-main» as without UI | DG | Normalise the OpenSpec root in the shared rule (G1); add a test with `root: "demo-main/"` through `PlanStructure` and `TechnicalTestingDashboard` | No |
| G18 | CandidateId vs scope | Limitation §14.9: `CandidateId` includes `ArtifactScope` (path, or the browser's «Module openspec»); `SourceIdentity` is stable | A suggested-plan id from a complete discovery is not the same id as in a scoped Finn og forstå result (same as Spec Kit) | CO | None for the pilot; identity-based matching already exists (`D.Pick`) | No |
| G19 | Testoversikt module text | Generic Spec Kit explanation (DOC §13b observation; `ModuleStructure.cs:79`, `ManualTestingOverviewPresentation.cs:254`) | Misleading text | CO | OpenSpec-specific explanation | No |

---

## 3. Interaction risks from the 008 merge

1. **Suggested-plan presets.**
   - OpenSpec scenarios get exactly one preset, «Modul Prosjektnivå» (CODE: `PresetsOf` at `SuggestedTestPlans.cs:77` → `PlanStructure.ModuleOf` → "Prosjektnivå").
   - The preset is usable but coarse, and its criterion text is wrong (G6).
   - Requirement-only candidates have canonical key `requirement:`, so they are flagged and excluded by default (CODE 132-143). This matches Spec Kit behaviour and is correct.
   - Story-less scenarios pass, since nothing in `Evaluate` needs a story.
   - Scenarios without WHEN get `NoSteps`. Scenarios without THEN probably get `NeedsClarification` and are then excluded by default (UNVERIFIED: depends on how `Finish` sets `NeedsClarification`).
   - No test runs `SuggestedTestPlans` with OpenSpec candidates.
2. **Finn og forstå grouping** (G3): Brukerhistorie gives one group, Spesifikasjon gives «Uten spesifikasjon», Modul gives «Prosjektnivå». Requirement-only items correctly get their own «krav» group (`ScenarioGrouping.cs:40`).
3. **PD-3 method proposal.**
   - Root OpenSpec gives `SpecModule` null, so `ModuleWithoutUi` is never set and Teknisk is not proposed. CODE plus a test (`E2EFollowUpDecisionTests.cs:95-114`).
   - `<M>/openspec/specs` gives module M, which is marked when M has no UI page. Tested.
   - A wrapped ZIP gives module "repo-main" (G17), which is untested.
4. **Dashboard ensure-discovery.** It works for OpenSpec (point 8 in §0). The no-catalog case silently shows zeros (G11).
   - The format lookup key is `primaryKey ?? projectKey` (`Resolver.cs:105`). That is the same key space the settings controller uses (`SourceBaselineService.KeyOf`, controller lines 40,106). For a documents-only application, `projectKey` (`import:…`) is not an application key, so the lookup returns Spec Kit; the marker-based branches still apply (UNVERIFIED; DOC §14.5 says such applications cannot choose a format anyway).
5. **Teknisk testoversikt module attribution:** module «openspec» (G7). It is not covered by any test.
6. **Test plan suites and ADO.**
   - Suites collapse (G9).
   - ADO transfer is blocked by the catalog marker and tested (`OpenSpecIntegrationTests.ADO_transfer_is_preview_only_for_an_OpenSpec_project`).
   - The guard reads the project's **latest** catalog revision (`AdoTestPlanTransferService.cs:63`). A project re-imported as Spec Kit after OpenSpec becomes transferable again, which is probably intended (UNVERIFIED as a product rule).
7. **Identity across reimport.**
   - Unchanged reimport keeps the same revision and the same identity. A wording edit keeps the identity and bumps the revision. Both are tested (M04/O09/L07).
   - Rename or move gives a new key (by design).
   - Root-count and wrapper changes are untested (G16/G17).

---

## 4. Test coverage gaps

**Existing OpenSpec tests:**
- **Backend:** `OpenSpecRouteTests`, `OpenSpecIntegrationTests` (C/S/M/D/ADO, all using `Workspace=null` discovery), `ProjectImportSpecificationRoutingTests`, `DataQualityOpenSpecTests`, `SpecKitRegressionBaselineTests`, and `E2EFollowUpDecisionTests.OpenSpec_paths_…`.
- **Frontend bUnit:** `SpecificationFormatUiTests`, which covers the settings card and `OpenSpecSourcePanel` only.
- **Playwright:** one test, `SpecificationFormatWorkflowTests`: settings, Testoversikt panel, reconciliation.
- **BrowserVerification journeys** (`backend/BirkNext.Api.Tests/BrowserVerification`): none mention OpenSpec.

**No test exists for:**
- G1: cross-page module consistency. The existing tests actually pin the inconsistency: M01 asserts Unassigned, while the E2EFollowUp test asserts Prosjektnivå.
- G2: Testoversikt → Finn og forstå drill for OpenSpec. Neither bUnit nor Playwright covers it.
- G3: `ScenarioGrouping` with story-less OpenSpec candidates.
- G4: `RequirementLinkPresentation.Rows` with `os:` requirements.
- G6: `SuggestedTestPlans.Catalog` / `Evaluate` / `SuggestedPlanBuilder.Preview` with OpenSpec candidates.
- G7: `TechnicalTestingDashboard.Classify` / `InScope` with `openspec/specs/...` paths.
- G8: `ModuleStructure.StrongRoot` / `ArtifactModules` with `openspec/changes/...`.
- G11: ensurer / resolver with OpenSpec configured and no catalog.
- G12: import of an OpenSpec ZIP containing `changes/*/tasks.md`, checked against `ImplementationGapService`.
- G16/G17: identity under two roots, and a wrapped ZIP through the Manual Testing pages. Route-level tests for `root:"demo-main/"` do exist (`OpenSpecRouteTests.cs:182`).
- Browser checks for Finn og forstå, Planlegg og klargjør, Testplaner, Foreslått testplan and Teknisk testoversikt with OpenSpec data. This is §15 GO condition 1 and is still open.

---

## 5. Prioritised list

### P1: needed for the internal pilot

1. **One module rule for OpenSpec (G1, G7, G8; also the base for G2).**
   - **Acceptance:** for root `openspec/specs/<cap>/spec.md`, Testoversikt, Finn og forstå (Modul), plan suites, suggested-plan presets, Teknisk testoversikt and the explorer picker all show the same label.
   - **Acceptance:** `openspec/changes/**` is never a module.
   - **Acceptance:** M01 and `E2EFollowUpDecisionTests` assert the same label.
   - **Acceptance:** the Spec Kit golden test still passes.
2. **The Testoversikt → Finn og forstå drill works for OpenSpec (G2).**
   - **Acceptance:** a bUnit or Playwright test opens a scenario selection from an OpenSpec specification in Testoversikt and lands in Finn og forstå with exactly those identities. No «finnes ikke i modulen» error.
3. **Capability grouping in Finn og forstå (G3).**
   - **Acceptance:** for an OpenSpec project, the Spesifikasjon axis groups scenarios by capability spec file (from evidence when there is no story), and the default grouping is not a single bucket.
   - **Acceptance:** Spec Kit grouping output is unchanged (regression test).
4. **No false requirement-link warnings in Planlegg og klargjør (G4).**
   - **Acceptance:** an OpenSpec case shows its requirement(s) as current, checked against the server catalog (or explicitly «ikke kontrollert – OpenSpec»), never «removed or renamed».
   - **Acceptance:** manual linking either offers the catalog requirements or is visibly disabled with a reason.
5. **The §15 browser checks, run and recorded.**
   - **Acceptance:** a Playwright workflow covers Finn og forstå → Planlegg og klargjør → Testplaner (plus Foreslått testplan and Teknisk testoversikt) on the OpenSpec fixture, with no page errors or 5xx responses.
   - **Acceptance:** counts match Testoversikt (5 + 1).
6. **Identity-rule review decision (§15 condition 2, including G16/G17).**
   - **Acceptance:** a written decision by the product owner or test lead covering: single vs multi-root scope, wrapper folders, rename = new key, and `os:` key visibility (G5).
   - **Acceptance:** a test for each decided rule (including a two-root import and a wrapped ZIP through discovery).

### P2

7. **G11:** the ensurer and dashboards show the OpenSpec route problem or «ikke beregnet» when there is no catalog. Acceptance: a resolver test where OpenSpec is configured, there is no catalog and `Workspace=null`, which yields a limitation.
8. **G12:** gate import-time implementation-gap evaluation on the format. Acceptance: an OpenSpec import creates no gap evaluation from `openspec/changes/**`, or the evaluation is marked OpenSpec / not supported.
9. **G6:** a per-capability suggested-plan preset and correct criterion text. Acceptance: `SuggestedTestPlans.Catalog` over the OpenSpec fixture yields one preset per capability with counts that sum to the candidates.
10. **G13/G14:** a complete consumer table and an on-page OpenSpec notice on the Spec Kit-parsed pages. Acceptance: each page from §1b's SK rows either supports OpenSpec or shows the notice when the active application is OpenSpec.
11. **G5:** requirement titles without the `os:` prefix, and the key explained where it is shown.
12. **G9:** a capability axis usable for plan structure.

### P3

13. **G15:** a way for automated tests to reference OpenSpec requirements.
14. **G10/G19:** suite and export naming, and the Testoversikt module explanation text for OpenSpec.
15. **G18:** document CandidateId vs SourceIdentity behaviour for scoped and complete discoveries.

---

## 6. Doc claims vs code

| Report claim | What the code shows |
|---|---|
| §2: browser explorers are «markert «Ikke støttet» for OpenSpec» | Only in the System Settings consumer table; the pages themselves show nothing (G14). |
| §2: Testoversikt «OpenSpec-capabilities blir «Uten modultilknytning»» | True for Testoversikt only. Since `57355d60`, the other Manual Testing pages say «Prosjektnivå» and Teknisk testoversikt says «openspec» (G1). |
| §6.7: `os:` keys «forklart i UI» | Explained in settings and status text; they appear unexplained in discovery titles and case requirement rows (G4/G5). |
| §9: Finn og forstå and Planlegg og klargjør «Støttet» | True at service level (M01/M03). The browser presentation has the gaps G2–G4. |
| §2: entry-point audit | Lists no import-time implementation-gap path (G12). |
