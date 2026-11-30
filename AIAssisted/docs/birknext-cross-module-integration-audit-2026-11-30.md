# BirkNext V4 – revisjon av integrasjon mellom QA-moduler

**Dato:** 2026-11-30  
**Branch:** `008-traceability-first`  
**Status:** V4 forblir **NO-GO**. Dette er en kode- og dokumentrevisjon; ingen produksjonslogikk, database, OpenSpec eller normal `App_Data` er endret.

## Sammendrag

BirkNext er delvis en integrert QA-plattform: flere moduler leser samme importerte scenario- og kildepopulasjon, kildebaseline-tjenesten deler valgt autoritativ kildeversjon, og Critical E2E sin gate blir mappet inn i Release Readiness. Samtidig finnes det separate domenemodeller, persistence og readiness-regler for API, frontend, integrasjon, tekniske tester, manuelle tester, deklarerte integrasjonsreiser og Critical E2E. Det finnes ikke én ende-til-ende relasjon som fra et FQR/AQR/IQR-funn garanterer krav → scenario → forberedt test → plan → utførelse → defect → release.

Bekreftede styrker: append-only kildeimporter; eksplisitt kildebaseline; felles scenariodiscovery; tydelige forskjeller mellom kandidat, bekreftelse, kjørbarhet og resultat; funksjonelle scenariokoblinger inn i kanonisk `Verifies`-graf; uforanderlige frosne release-rapporter; Critical E2E gate med miljø-/build-scope.

Bekreftede gap: Release Readiness leser ikke manuell/teknisk kjøringsresultat, API-, integrasjons-, frontend- eller ytelsesresultater (de blir «Not assessed»); FQR/AQR/IQR funn har egne modeller uten påvist generisk konvertering til delte testtilfeller; legacy `TraceLink`/scenario-`Covers` og kanonisk `Relation`/`Verifies` er parallelle sannhetskilder uten synk; Critical E2E, manuell/teknisk testing og integrasjonsreiser har ulike flow-/run-identiteter. Produktet er derfor ikke én fullstendig sammenhengende QA-kjede ennå.

Ingen automatiserte tester eller browserkjøringer ble startet i denne revisjonen. Dokumenterte testnavn nedenfor er dekning som finnes i repositoryet, ikke bevis på at de ble kjørt ved HEAD i denne revisjonen. FQR/AQR/IQR-omvendt navigasjon til eksakt funn, isolert V1→V2 gjennom alle review- og planmoduler og full Skolenærvær-scenarioinventering er ikke verifisert i nettleser.

## Baseline og metode

- Repository er `C:\Users\ajaan\source\sdd-repos\BirkNext` (parent-mappen er ikke git-root).
- `git status --short`: kun `?? AIAssisted/docs/birknext-consolidated-readiness-round-11.md`; den filen ble ikke endret.
- `git branch --show-current`: `008-traceability-first`.
- HEAD: `45ca8d01` (`Browser harness: confirm an application change on Target Application; wait for a stable import list`).
- `git worktree list` viste aktiv arbeidskopi og flere eksterne scratch worktrees. Ingen av dem ble endret.
- Lest siste V4-reliability-verifikasjon, source-context- og ownership-arkitektur samt sider, API-kontrollere, EF-modeller og relevante services/tests.
- Readiness-baseline, 2026-11-28, sier NO-GO: server-side håndheving av versjonskompatibilitet mangler; endelig full browser-regresjon og positive integrasjons-E2E er ikke verifisert; stor discovery-visning er treg. Den dokumenterte execution-blokkeringen er klientbasert.

## Arkitektur og dataflyt

```mermaid
flowchart LR
  Import[Importpakke / kildeversjon] --> Source[AppDbContext: kilde snapshots, schema, review runs]
  Source --> Base[SourceBaselineService: valgt analysebaseline]
  Base --> FQR[FQR: egne funn og evidens]
  Base --> AQR[AQR: operationer, kontrakter og run]
  Base --> IQR[IQR: miljø, grenser, meldingsflyt og run]
  Source --> Discovery[Scenario discovery / Scenario records]
  Discovery --> Manual[Manual testing / plan / run]
  Discovery --> Technical[Technical testing / plans / review]
  Discovery --> Critical[Critical E2E definitions / executions]
  Discovery --> School[Skolenærvær journeys / domain pack]
  Canon[CanonicalInterpretationDbContext: entities, relations, decisions] --> Release[Release Readiness]
  Critical -->|ReleaseGate mapping| Release
  Delivery[DeliveryReportingDbContext: requirements, scope, reports] --> Canon
  Manual -. execution is not ingested .-> Release
  FQR -. Not read .-> Release
  AQR -. Not read .-> Release
  IQR -. Not read .-> Release
  Registry[Snapshot registry: metadata projection] -. indexes owner records .-> Source
  Registry -. indexes .-> Delivery
```

Fire EF-kontekster deler databaseforbindelse, men eier hver sine skjema: `public`, `delivery_reporting`, `canonical_interpretation`, `snapshot_registry`. Det er ingen cross-schema FK. To host-lokale filregistre (kanoniske testdata-fixtures og Test Data registry) ligger utenfor Postgres. Dette er dokumentert i `docs/architecture/data-ownership-and-consistency-2026-11-06.md`; det skal ikke tolkes som en transaksjonell felles modell.

## Faktisk moduloversikt (Matrise A)

Status betyr status i implementasjon som lest i kode, ikke full produksjonsverifikasjon. Ruter er frontend-ruter; tilhørende API-kontroller/rute er i parentes. «Implementert» viser side, modeller og backend-eier finnes. «Delvis» betyr at den navngitte modulens data ikke følger hele QA-kjeden.

| Modul / rute | Formål og rolle | Kilde / input → autoritativ output | Persistence / API | Scope, avhengighet og verifikasjon |
|---|---|---|---|---|
| Kildeimport `/project-import`, `/sources`, `/source-analysis` | Kildeansvarlig analyserer importer | archive, branch/commit, schema → source snapshot og evidence | `iqr_source_snapshots`, schema/contract artifacts, source decisions; project-import, source-context, source-analysis API | App/logisk repository og valgt baseline; delte API-tester finnes. Importversjon = snapshot Guid + hash; ikke lik deployed build. |
| Manuell testing `/manual-testing`, `/manual-testing/discover`, `/manual-testing/plan`, `/manual-testing/run`, `/manual-testing/plan-execution` | Tester finner, forbereder, planlegger og registrerer manuell utførelse | scenario discovery, testplan draft, execution steps/evidence | `Scenario`, `TestPlanDraftRecord`, revisions/snapshots, `ManualTestRunRecord`, attachments; `/api/test-plan-suggestions`, `/api/manual-test-runs` | applikasjon + source version; workflow Playwright: `ManualTestingWorkflowTests`, `ScenarioCentricManualTestingWorkflowTests`, `ManualTestingReloadTests`. API versjonsblokkering er ikke autoritativ iht. V4 doc. |
| Teknisk testing `/technical-testing/*` | Teknisk tester vurderer API/GraphQL/teknisk scenario, forbereder planer | scenariodiscovery + API/schema/source evidence → technical review/case drafts | `TechnicalFindingRecord`, `TechnicalReviewRunRecord`, test-plan drafts; `/api/api-quality`, test-plan API | source snapshot og target scope; `TechnicalTestingWorkflowTests`, targeted V4 frontend/backend suites; end-to-end result integration ikke bevist. |
| FQR `/frontend-quality-review` | Frontend QA: runtime, DOM, accessibility, performance, source findings | target environment, browser/DOM and source evidence → FQR report/findings | frontend engine runs and evidence stores (flere stores); `/api/frontend-quality*`, `/api/frontend-accessibility`, lighthouse | target environment/profile, ikke automatisk requirement ID; Playwright `FrontendQualityReviewWorkflowTests`, bUnit freshness/evidence tests. Kobling til shared tests ikke funnet. |
| AQR `/api-quality-review`, `/api/api-quality-review/contracts` | API tester vurderer REST/GraphQL, auth, kontrakter, fuzz/security | API operation, OpenAPI/GraphQL, target env, source + runtime → finding/run | `ApiReviewRunRecord`, contract/schema rows, findings in run JSON; `/api/api-quality`, `/api/contract-testing` | target API/profile/contract; `ApiQualityReviewWorkflowTests`, many backend tests; test-plan shared-link not established. |
| Integration Review `/integration-quality-review` | Integrasjonsansvarlig vurderer integrasjoner, bindings, kontrakter, observability og journeys | target env, integration definition, source binding/evidence, contracts → review run/findings | integration review runs, evidence bindings, contracts/flows; `/api/integration-review`, `/api/integration-review/evidence-bindings` | environment/profile + explicit source snapshot; `IntegrationTestingWorkflowTests`, `IntegrationJourneyBrowserAcceptanceTests`. Findings separate from journey execution. |
| Integrasjonsreiser `/integration-journeys`, `/integration-journeys/declare`, `/integration-suites` | Test lead kjører deklarerte og pack-baserte service flows | declared journey revision, source guidance, runtime config → journey run/step evidence | `IntegrationJourneyRunRecord`, declared journey store, suite rows; `/api/integration-journeys`, `/api/integration-suites` | miljø + valgt kildekontekst; workflows and Skolenærvær chain tests exist. Separate from Manual Test Run. |
| Critical E2E `/critical-e2e-regression` | Release/test lead kjører kritiske definerte flows | E2E flow definitions, environment/build, steps/data → Critical E2E run and gate | Critical E2E store/run records (se `CriticalE2EStore`); `/api/critical-e2e` | environment/profile/build. `CriticalE2ECompanionWorkflowTests`; shared identity with manual/technical cases not proven. |
| Skolenærvær `/extensions/skolenaervaer` | Domeneorientert tilgang til rapport/journey/regler | domain journey pack + test data + Altinn/source/runtime evidence → journey result | shared integration journey run + domain pack/executors/observers and Test Data fixture; not a second general scenario DB found | `SkoleNaervaerJourneyPack`; `SkolenaervaerChainWorkflowTests`; specific cases are partly verified as journeys, not unified across every QA module. |
| Test Data `/test-data` | Data steward for canonical fixture/profile/approval | schema, fixture, aliases/capabilities → fixture registry and readiness | `Test Data registry.json` (host-local), canonical fixtures + services; `/api/test-data` | environment/project + fixture version; test-data API/UI tests; no evidence that all test case inputs reference exact fixture version. |
| Requirements / specification `/specification-explorer`, `/traceability`, `/traceability/suggestions` | Analyst manages requirements and scenario/design trace | delivery docs/spec/workspace → canonical entities/relations and legacy scenario links | `delivery_reporting` snapshots; canonical entity/relation stores; `TraceLinks` legacy; delivery reporting & canonical APIs | scope + snapshot/interpretation; traceability suite. Parallel relation systems intentionally separate today, but readiness consumes only canonical. |
| Change impact `/impact-analysis`, `/task-deltas`, `/compare` | Lead examines source/spec change | baseline/current snapshot, trace graph → impact candidates/reports | `ImpactAnalysisRunRecord`, legacy links; `/api/impact-analysis*` | application/source snapshots; unit and workflow coverage partial. Canonical impact differs from legacy impact. |
| Release Readiness `/release-readiness` (redirect) and Delivery Reporting `/delivery-reporting` | PM/test lead assesses requirements, scope and governance | latest canonical interpretation, relations, governance; optional build context → assessment/frozen report | `ReleaseReadinessReportRecord` in canonical schema; `/api/canonical/{scope}/release-readiness` | target environment scope, optional module/build; tests for service/rules. Static analysis dominates; execution dimensions intentionally Not assessed except Critical E2E gate. |
| Performance Review `/performance-test-review` | Performance tester configures/runs benchmark | source/config/environment/data profiles → performance runs/baselines | performance definitions/runs/baselines in AppDbContext; performance API | target environment/profile; `PerformanceTestReviewWorkflowTests`, service tests. Release dimension not integrated. |
| Security reviews `/security-classification-review`, `/dependency-review`, `/api-quality-review`, FQR | Security/technical reviewer assesses identity/access/dependencies/API | config, source and runtime evidence → domain findings/runs | separate stores: classification evidence, dependency inventories/runs, API/FQR run records; respective APIs | target and source scopes differ by engine; dedicated workflows exist; no unified defect/test relationship demonstrated. |
| Delivery modules `/delivery-overview`, `/delivery-reporting`, `/delivery-snapshots` | PM manages delivery evidence, scopes, reports | project/repo/task/spec inputs → delivery snapshot, scope, report | `DeliveryReportingDbContext`; DeliveryReporting/FunctionalQualityScope APIs | project + delivery snapshot; service tests; not equivalent to runtime quality review. |
| Shared Test Plans / suggestions `/test-plan-suggestions`, `/technical-testing/plans` | Test lead prepares/exports plan candidates | scenario/test candidates, requirement links → draft/revision/snapshot/export | TestPlanDraft + Revision + Snapshot; test-plan suggestions/ADO APIs | application/source scope; test workflow tests. Review findings do not generically enter candidate pipeline. |
| Test Execution `/execution-results`, `/manual-testing/run`, `/manual-testing/plan-execution` | Tester reviews imported/executed results | manual steps, external test results or test evidence imports → immutable-ish run/result records | manual runs/attachments, `ExternalTestResultRecord`; `/api/manual-test-runs`, test evidence/ADO APIs | execution environment and source version; execution tests exist; release consumer incomplete. |
| Evidence / source management `/snapshots`, `/sources`, `/artifact-traceability`, `/project-import` | Source steward tracks imported documents/contracts/evidence | imports, docs, source selection → snapshot/evidence refs | owner records + snapshot registry projection; source-context APIs | owner identity and fingerprints, not a universal finding entity; source management has test coverage. |

Andre implementerte sider oppdaget i route inventory: Dashboard, Quality Review, Schema Studio, Project Scopes, Plan Explorer, Data Model Explorer, Technical Coverage, Azure Environment, Implementation Review/Traceability, Security/Dependency/AI Code Review, Browser Companion, task/spec/delivery explorers. Disse er ikke slått sammen med modulene over bare på grunn av overlappende «review»/«coverage»-navn. Noen sider er redirect/legacy (f.eks. `/release-readiness`, `/quality/source`) og er derfor ikke selvstendige datakilder.

## Delt datamodell og eierskap

| Logisk objekt | Autoritativ lagring / identitet | Relasjoner, API og forbrukere | Reelle skiller / risiko |
|---|---|---|---|
| Application / scope | Frontend `SddApplicationContext`; target env profile id for miljøbundet review; delivery project id for rapportering | workspace-context + controllers per domene | Application, repository, project og environment er ulike scopebegreper. Ingen universell FK mellom dem. |
| Source registration/import package/source version | `iqr_source_snapshots` (`IqrSourceSnapshotRecord`), snapshot Guid, archive SHA-256 og content fingerprint; Git branch/commit når verifisert | source analysis, review scopes, source baseline/context, snapshot registry | Kildeidentitet er ikke automatisk verified repo identity. Importpakke er ikke release build. |
| Module/spec/document/requirement/story/task | Delivery snapshots → canonical interpretation `Entity` med `(Scope, Type, IdentityKey)`, snapshot/content fingerprint. Workspace documents har egen persistence. | canonical relations and review decisions; delivery scope; release assessment | Functional requirement, requirement entity, story and task are separate entity types. No global stable ID is asserted across source systems. |
| Scenario / logical E2E flow | AppDbContext `Scenario` key/source identity; E2E flow key is derived by `E2EFlows.KeyOf` (code references below), not persisted canonical flow entity | discovery, manual/technical plan candidates, critical E2E, integration journey | Similar title or same journey is not sufficient identity. Distinct stores and derivation rules cause possible double counting across modules. |
| Technical operation / integration boundary | API run's operations and schema/contract artifacts; integration definitions and message flows | AQR, contract testing, IQR, integration journeys | Operation/endpoint ID, contract ID and integration definition ID are separate identifiers; exact cross-link to requirement/scenario isn't universal. |
| Finding / risk | AQR finding in API run payload, FQR finding in FQR evidence/run, IQR finding in integration review run, canonical governance finding derived from relations/policies | module-specific follow-up, release gate (governance only), source evidence | No one `QualityFinding` owner across reviews. Severity/risk vocab and persistence differ. A defect is not a shared entity across all findings. |
| Test candidate / prepared test / plan / execution | `Scenario` discovery + `TestPlanDraftRecord`, revision/snapshot; manual run records; technical review/candidate records; external results | test suggestions, Manual/Technical pages, ADO | Candidate ≠ prepared case ≠ plan occurrence ≠ execution. Different records and APIs; generic finding-to-test FK absent. |
| Evidence | owner-specific source records and evidence JSON, attachments, external result, canonical source references/fingerprints | review pages, snapshot registry (metadata projection), evidence browser | Evidence refs are not uniformly version-aware or navigable to an exact finding. Source references should not be described as executed evidence. |
| Defect | External ADO link / technical follow-up / review-specific actions; no shared QA defect DbSet found in `AppDbContext` | test plan ADO export/results and follow-up components | Finding↔Defect shared lifecycle is not demonstrated; may be external/manual. |
| Release decision | canonical assessment calculated at request time; frozen JSON/sign-off stored by report id and scope | `/api/canonical/{scope}/release-readiness*`, Release page | Immutable report snapshot; dimensions may be unassessed. This is not a roll-up of all module execution stores. |

`AppDbContext` declares `Scenario`, source snapshots, test plans, manual runs, API/integration runs, integration suites, evidence bindings, performance and security records among others (`AIAssisted/backend/BirkNext.Api/Data/AppDbContext.cs`, `DbSet` declarations). Canonical entities and delivery entities are separate contexts. `docs/architecture/data-ownership-and-consistency-2026-11-06.md` explicitly records no cross-schema foreign key and owner→registry pull projection. Registry is metadata, not authoritative payload storage.

### Matrise C – Cross-module traceability

| Fra → til | Identity mapping / forward | Reverse | Version aware | Status / bevis |
|---|---|---|---|---|
| Requirement ↔ scenario | canonical `Verifies` relation can express candidate/confirmed test association; scenario discovery uses source identities | canonical relation query can locate requirement; UI exact reverse tested only in traceability-specific coverage | interpretation and source fingerprints exist; not one cross-store version FK | Partially integrated. Release uses canonical relation only. |
| Scenario ↔ FQR finding | No shared finding→Scenario relation located | none demonstrated | FQR target/evidence scope may be versioned separately | Missing/unknown; code inspection, not browser-confirmed. |
| Scenario ↔ AQR finding / operation | AQR operation/finding identity in run; no universal canonical scenario link established | finding follow-up within AQR | API run/request target-specific; source evidence reference not equivalent to test case version | Partial within AQR, missing cross-link. |
| Scenario ↔ IQR finding / boundary | IQR finding uses integration subject/topic; journey uses pack/journey/scenario ID | journeys link from IQR page to pack and tab; exact finding-to-run link not established | source binding has snapshot Guid; journey runtime uses environment | Partial links to journeys/evidence, not canonical requirement trace. |
| Scenario ↔ Critical E2E | flow/definition and source scenario can be shown in E2E page; `KeyOf` identity is derived | release gate links module page, not necessarily exact scenario/run | build/environment bound for gate | Same gate code reused by Release; shared logical flow with manual execution not established. |
| Scenario ↔ Skolenærvær | pack's own stable Pack/Journey/Scenario IDs and domain-specific test data aliases | IQR opens pack by tab; extension entry point | run and environment aware; cross-module release lineage incomplete | Domain journey integrated with IQR and test-data interfaces, not fully shared test case. |
| Scenario ↔ prepared test case | test-plan suggestion/draft uses scenario identity for discovered candidates | plan/execution can open scenario scope | source identity continuity is tested for method choices and plans; not all review findings | Supported for discovery-originated candidates; not findings generically. |
| Case ↔ plan ↔ execution | draft/revisions/snapshot then manual/technical execution API | execution-results and plan pages; exact origin links vary | version explicitly selected; client currently blocks mismatch; server enforcement open | Partial; server defect is documented P1. |
| Finding ↔ defect / release | review-specific follow-up; governance findings to canonical gate; release only reads Critical E2E gate plus canonical requirements | module links usually route to overview/list | mixed | No generic finding-defect-release chain. |

## Overlapp og eierskap (Matrise B)

| Capability | Moduler | Klassifisering | Evidens, inkonsistens og anbefaling | Prioritet |
|---|---|---|---|---|
| Scenario discovery/classification | Manual, Technical, test-plan suggestions, dashboard/E2E summaries | A: shared capability with different views | Shared `Scenario`/discovery service; V4 reliability doc records 2,000-window consumer fixes, exact full count issue in Finn og forstå still open for large unscoped projects. Keep shared service and explicit population metadata. | P1/P2 |
| Requirement mapping | legacy traceability/Impact Analysis vs canonical Relationship Review/Release | D: duplicated persistence (semantically related, not equivalent) | legacy `TraceLink`/Covers vs canonical `Relation`/Verifies. Ownership decision says no sync; impact can differ from release. Make UI label and provenance obvious; product decision required before migration/sync. | P1 |
| E2E discovery/counts | Critical E2E, Manual/Technical, Integration Journeys, Skolenærvær | B: legitimate perspectives plus C: duplicate derivation risk | Critical E2E gate owns environment/build execution; manual/technical own scenario method; journeys own service-boundary step runs. `E2EFlows.KeyOf` derives flows but doesn't create one execution model. Do not merge pages; define shared flow reference. | P1 |
| Risk/readiness | FQR, AQR, IQR, Critical E2E, Performance, Test Data, Release | B: legitimate domain rules; C: multiple readiness formulas | Ownership doc documents intentionally non-universal readiness semantics. Confusion possible if UI calls all “readiness”; retain domain rules, label evidence basis, map to release dimensions. | P0/P1 |
| Test recommendations/case creation | specialist findings vs discovery suggestions | C: separated implementations; no universal finding-to-case conversion found | `TestPlanDraftRecord` is shared for suggestions but specialist finding IDs aren't shown as persisted source refs in created case. Add explicit opt-in conversion and origin linkage only after product approval. | P1 |
| API contract analysis | AQR, Contract Testing, Schema Studio, Integration Review | B: separate perspectives | AQR tests runtime contract behavior; contract testing persists contract/test revisions; IQR evaluates integration boundary. Related concepts but separate source and execution owners. Share contract reference, not result formulas. | P2 |
| Source version handling | source analysis, review runs, test planning, release | A: intended shared baseline contract, but some execution domains scope differently | `SourceBaselineService.Resolve` used by several cross-source consumers; explicit selection and no silent fallback documented. Target environment/build still independent. Enforce server-side execution scope first. | P0 |
| Evidence | each review module, snapshot registry, attachments, external results | D: multiple stores by evidence type, intentionally owner-specific; disconnected links | Registry is metadata projection only. Keep evidence owner and use shared provenance contract (owner id, fingerprint, freshness) already proposed in data ownership doc. | P1 |
| Defect follow-up | AQR technical follow-up, manual execution, ADO | C: separate | No shared defect DbSet; no universal finding backlink. Keep domain findings independent but support common external defect reference and status projection. | P2 |
| Release readiness | canonical relation gate + Critical E2E | A/B with a deliberate boundary | Release code explicitly does not read run stores; execution dimensions are Not assessed rather than green. This is safe but incomplete for V4 release decision. Connect authoritative evidence only with approved contracts. | P0 |

## FQR, AQR og Integration Review

FQR, AQR og IQR er egne reviewprodukter, ikke forskjellige skins over samme finding entity. FQR har frontend-engine/evidence-domener og egne finding identities. AQR `ApiReviewEngine.RunAsync` vurderer REST/GraphQL operationer og lagrer `ApiReviewRunRecord`; AQR viser source findings og module-specific technical follow-up. IQR kjører `IntegrationReviewService` med miljødefinisjoner, source bindings, kontrakter/meldingsflyt og separate review runs. Disse forskjellene er legitime.

Trace-kjeden kan ikke bekreftes komplett:

| Kjeden | Faktisk støtte i kode | Resultat |
|---|---|---|
| FQR finding → frontend evidence | Funn presenteres med evidence/detail i FQR; engine result drives av source/DOM/runtime context | Implementert lokalt. Evidence owner identity kan være modul-/engine-spesifikk. |
| FQR → requirement → scenario → prepared/manual case → execution | Ingen generisk finding/requirement/scenario relation eller finding origin i test-plan draft påvist | Ikke støttet/bevist som workflow; manuell kopiering er sannsynlig, men UI-test mangler. |
| AQR finding → operation/contract/source | Run inneholder operation/finding; contract pages og endpoint discovery er linket | Implementert innen AQR, links kan åpne andre verktøy. |
| AQR → requirement/scenario → technical case → execution | Technical testing og AQR har egne findings/plans; shared direct trace not located | Delvis/ukjent; ikke komplett evidens. |
| IQR finding → boundary/source/contract | IQR UI viser topic, evidence, recommendation; explicit source-analysis links by snapshot; journey links by pack/tab | Implementert delvis. |
| IQR → requirement/scenario → integration test → execution | Journey/pack has its own execution store; no generic finding-to-shared-test-case edge verified | Delvis og data-separated. |

Ingen cross-application leakage eller stale-reference defect ble reproduert. Det foreligger identitetsrisiko der scope er environment/project/source, og version pointers er ulike; dette er hypotese inntil isolert browser/API-test. FQR/AQR/IQR exact finding reverse navigation is unverified. Source test-code references remain source evidence, never execution evidence; `AiCodeReviewEngine` explicitly treats missing imported runs as NotAssessed and test files as not executed.

## Findings → actionable tests (Matrise D)

| Review | Candidate | Prepared case | Plan | Execution | feedback / gap |
|---|---|---|---|---|---|
| Discovery-originated Manual | Supported via scenario identity → test-plan suggestion draft | Supported | Supported | Supported by manual run workflow | Source scenario continuity is covered; run/version server validation is open. |
| Discovery-originated Technical | Supported via technical population/plans | Supported in draft/plans | Supported | Execution evidence exists through technical/API or imported test results depending on mode | Do not equate external test discovery or source test files with execution. |
| FQR finding | No generic converter located | No direct finding-origin link verified | Manual copy/link only or absent | No automatic result link | Original finding traceback and duplicate prevention absent/unknown. |
| AQR finding | Operation-oriented finding + local follow-up | No generic shared-case bridge verified | Separate contract/test tools exist | AQR run is actual review execution, not necessarily test execution | No finding→case provenance verified. |
| IQR finding | finding and journey are separate data | Pack journey can run; not equivalent to preparing manual/technical test | suite/journey plans separate from shared test plan | integration journey run records step execution | Finding→journey linkage and return-to-finding not proven. |
| Critical E2E candidate | Critical E2E suggestions store | Critical E2E flow editor/definition, not necessarily Manual/Technical case | Critical E2E run batch | Critical E2E run | Candidate/confirmed distinctions exist; no shared case conversion established. |

Repeated import recommendation dedupe is covered for discovery/source identity continuity in the V4 reliability report, but not verified across review-module finding recommendations. Finding status, recommendation, prepared test and executed result remain visually distinct in some local modules; no single cross-module vocabulary is demonstrated.

## E2E consistency (Matrise E)

| Modul | Flow/scenario identity | candidate/confirmed | executions and counting | audit |
|---|---|---|---|---|
| Critical E2E | explicit critical flow definitions and derived logical key for cross-source candidate associations | own flow readiness/gate | own run and environment/build gate | release consumes same `ICriticalE2EService.ReleaseGate`; no shared execution count with Manual. |
| Manual Testing | scenario identity from source/discovery; E2E tags/classification | candidate/confirmed scenario labels | manual test cases/runs are separate | V4 doc measured 30 scenarios / 14 derived logical flows in M2LB; not a universal current-state guarantee. |
| Technical Testing | same discovery population, technical work classification | candidate status | technical plans and review evidence separate | hybrid E2E appears in manual and technical views by design; do not sum. |
| Integration Review/Journeys | pack+journey+scenario IDs / declared journey revisions | configured, source verified, executable, runtime verified are distinct | journey run/steps | IQR explicitly says execution-ready does not mean passed. |
| Skolenærvær | stable domain pack IDs and journey IDs | pack scenario and domain test data | integration journey runtime | Separate domain semantics retained. |
| Release Readiness | Critical E2E gate only for release dimension | gate state | environment/build-specific gate | No manual/technical execution roll-up. |

V4 reliability report records `E2EFlows.KeyOf` flow counts: journey scenarios grouped by `journey:{pack}:{journey}:{scenario}`, guides, declared journeys, documented tests and spec scenarios can be different flows; no E2E identity is stored/migrated. It explicitly marked E2E in plans and actual E2E executions not verified then. **Confirmed risk:** scenario counts, logical flow counts, prepared cases and executions are different units and have multiple counters. **Not confirmed:** actual accidental merging/double counting at current HEAD. Method-choice state does not define E2E eligibility in the documented classifier; do not change that classifier during audit.

## Skolenærvær-integrasjon

Implementasjonen er en kombinasjon: domain-specific `SkoleNaervaerJourneyPack`, executors, observers and canonical fixture aliases operate on the shared Integration Journeys run and Test Data interfaces; it is not shown as a second general scenario repository or shared Manual Test Plan. Representative backend evidence includes `SkoleNaervaerAltinnSubmission.cs`, `SkoleNaervaerAltinnInstanceObserver.cs`, `SkoleNaervaerCanonicalFixtures.cs`, and `SkoleNaervaerJourneyPack` references. UI route `/extensions/skolenaervaer` and `SkolenaervaerChainWorkflowTests` exist.

| Domain case | Skolenærvær pack/journey | Manual | Technical | Critical E2E | IQR/API/Test Data | Shared plan / shared execution / release |
|---|---|---|---|---|---|---|
| Valid report | Pack has canonical fixture `skolenaervaer-valid-report`; submission flow code exists | Not verified as shared case | Technical payload checks may be available; no stable shared case link verified | Candidate mapping not verified | IQR journey and Test Data integration present; AQR operation link not proven | Journey execution supported; shared test plan and release coverage not verified |
| Missing child / created later | Not established from source inventory | Unknown | Unknown | Unknown | No canonical source identity found | Not verified; don't fabricate link |
| Protected identity/code 6 or 7 | identity security domain exists elsewhere, but exact pack scenario link not confirmed | Unknown | Security/AQR review exists separately | Unknown | security classification route separate | Not verified |
| Duplicate/corrected report | Not found as stable named scenario in inspected pack references | Unknown | Unknown | Unknown | Unknown | Not verified |
| CDC, period lock, failed integration, retry/recovery | lifecycle/event and integration capabilities exist generally; exact Skolenærvær scenario identity not established | Unknown | CDC technical reviews separate | Unknown | IQR/runtime flows separate | Not verified |

Manual expected-results readability and technical evidence access need browser review. Do not infer a domain scenario from source methods or fixtures. The only safe assertion is that Skolenærvær has domain-specific executable journey plumbing on shared integration journey runtime and fixture/catalog support.

## Release Readiness data lineage (Matrise F)

The authoritative calculation is `CanonicalInterpretationService.AssessReleaseAsync` (`AIAssisted/backend/BirkNext.Api/Services/CanonicalInterpretation/CanonicalInterpretationService.Release.cs`). It reads the latest canonical interpretation entities, canonical relations, governance findings and Critical E2E gate. It does **not** fetch review run or manual execution stores. Frozen reports serialize the complete assessment JSON and sign-off separately.

| Metric | Source/query/formula | Version/scope / drilldown | Risk and verification |
|---|---|---|---|
| Scope/modules | latest `SnapshotEntities` joined to `Entities`, Feature/Requirement/Task; module from attributes/identity | interpretation id, selected modules; Delivery scope | stale latest interpretation is possible until refresh; service tests exist. |
| Requirements | count Requirement entities in scope | canonical interpretation; specification explorer | presence ≠ requirement quality. Count does not mean tested. |
| Requirement test design / coverage | canonical active non-rejected `Verifies`; `Established` is confirmed review or explicit/derived/confirmed; suggested-only and untested split | interpretation; delivery functional scope | no runtime execution. candidate relation not counted as confirmed. |
| Traceability | governance policy finding counts for removed/unresolved/ambiguous stories and relation checks | relationship review | canonical only; legacy `TraceLink` impact can disagree. |
| Implementation | tasks with established `References` links to code, compared with task count; checked task text separately | traceability page | code reference ≠ implemented behavior or test. UI text explicitly warns. |
| Governance/open decisions | `GovernanceAsync` findings and human-review owner counts | relationship review | no findings is not proof review completed unless rule execution is represented; assessment's gate controls. |
| Critical E2E | `criticalE2E.ReleaseGate(request)` mapped via `CriticalE2EReleaseReadiness` | exact environment/scope and optional BuildId | intentional reuse of authoritative gate; service/unit tests exist, current browser cross-module attribution not run. |
| Functional test execution | no execution query; always optional NotAssessed with copy explaining a linked test is not executed/passed | delivery scope drilldown | False green avoided; release decision cannot certify actual functional execution. |
| API / IQR / FQR / Performance | not read; dimension NotAssessed with link to module | module overview route | open P1 incompleteness; no aggregate of high severity findings. |
| Open defects / blocked tests / stale evidence / unverified scenarios | no common defect or all-module execution query in this service | no exact entity drilldown | metrics absent, not zero. GO recommendation cannot mean executed QA. |

**Conclusion:** Release Readiness is a canonical requirements/governance and Critical E2E assessment, not a holistic execution dashboard. It correctly avoids treating no execution as pass and zero in-scope entities as readiness. It cannot support a release claim about the omitted specialist findings or general manual/technical executions.

## Navigation og brukerarbeidsflyt (Matrise G)

UI code inspection only; browser behavior/back stack and selected application/version were not run.

| Origin → destination | Expected → actual entity | Scope/version/back | Result |
|---|---|---|---|
| Release → FQR/AQR/IQR/Performance | module overview, not exact finding/run | `href` is route; release scope query preservation not verified | filtered/module navigation, not exact-record traceability. |
| IQR → Source Analysis | `source-analysis?snapshot={SnapshotId}` | explicit snapshot retained; browser back not tested | direct snapshot link in code. |
| IQR → journey | pack page with journey ID in `tab` and setup continuation | environment context may be retained by component; exact browser selection unverified | filtered/direct journey navigation. |
| AQR → endpoint discovery/contracts/authorization | specialist page or focused profile/query | AQR UI carries profile refs in href helpers; exact source version/back unverified | direct module/entity-ish links, not generic finding target. |
| FQR → evidence | finding detail expands evidence; exact external owner record route not established | version and browser return unverified | in-page source evidence, not proven reverse link. |
| Scenario → requirement | canonical/legacy relation views | app/interpretation scope exists; exact originating scenario query unverified | partial link model, dual identity systems. |
| Test case → plan → execution | manual/technical pages and run routes | source version explicit in workflows; server-side enforcement missing per reliability report | workflow navigates, but wrong-version result remains server risk. |
| Finding → defect | local follow-up or ADO link | external scope varies | no shared defect target identity. |

Role workflow assessment: Manual tester can discover, prepare, plan, execute and record in Manual Testing, but specialist finding handoff and business-readable cross-trace are gaps. Technical tester can inspect operation/contract and use AQR/Technical/Integration tools, but must switch among independently scoped pages; no generic finding-origin-to-case trace verified. Test lead can inspect scenario counts and Critical E2E, but release misses general execution and review findings. PM can view release dimensions, but several domains explicitly remain Not assessed; drilldown opens modules rather than supporting evidence record. Avoid using API/GraphQL details as the primary manual UI.

## Prioritert backlog (Matrise H)

Complexities: S = small, M = medium, L = large. Acceptance tests are proposals; none were added or run. Risk to existing data is stated explicitly.

| ID / group | Problem, users, current → expected | Modules / approach / deps | Acceptance criteria / regression / data risk |
|---|---|---|---|
| P0-01 Quick fix / execution contract | Wrong version can be blocked only in browser; tester/API can still post a run against incompatible environment/source (confirmed by V4 reliability doc). | Manual, plan suggestions, execution APIs. Server validates authoritative environment/source binding; requires environment/version relationship decision and API endpoints enforce. M/L. | Negative API tests for create and update reject incompatible source with no persisted execution; compatible and unknown relation semantics explicit. Risk: existing runs untouched; no automatic reassignment. |
| P0-02 Shared contract / release status | Release assessment omits execution and specialist results; users could read overall decision without understanding that these are unassessed (copy already states this; concern is presentation/product semantics). | Release + execution/evidence owners. First display explicit “not assessed/not included” prominently; later approved aggregation over owner APIs with provenance/freshness. M/L. | No omitted domain appears green; no findings ≠ review complete; recommendation is blocked/not assessed when required evidence absent. Requires product choice on required dimensions. No data migration. |
| P1-01 Shared contract / finding trace | FQR/AQR/IQR findings do not have verified origin references to requirement/scenario/prepared test. | specialist review + shared test plans. Introduce versioned `FindingReference` contract (owner, run, finding key, fingerprint, application/source/environment), opt-in “prepare test” command. L; needs model/API approval. | New case has exact origin reference; finding backlink opens exact case; duplicate conversion idempotent; recommendation never sets pass. Historical findings unchanged. |
| P1-02 Shared contract / E2E identity | Logical E2E flow, scenario, case, plan occurrence and run are counted in different modules and units. | Critical E2E, Manual, Technical, IQR, Skolenærvær, Release. Shared read contract for flow identity/source provenance; preserve module-specific execution. L; approve identity and alias policy. | Counters label unit; same scenario is not summed across method views; distinct flows stay distinct; baseline change marks evidence stale; gate derives from actual Critical E2E run. No identity migration without approval. |
| P1-03 Data model / traceability authority | Legacy `TraceLink/Covers` and canonical `Relation/Verifies` are independent; impact/release may disagree (confirmed). | Traceability, Impact Analysis, Release. Clearly label models and publish comparison/provenance; decide whether any controlled bridge is warranted. M/L, product decision. | UI reveals owner and interpretation; no silent copy/auto-confirm; test documents intentional divergence. Existing records untouched unless separately approved. |
| P1-04 Navigation UX | links route to module/list rather than exact referenced record and may lose context. | FQR/AQR/IQR, E2E, release, Manual/Technical. context envelope (application, source version, env, owner id, return URL) and exact record route. M. | Each link lands on exact entity and displays scope/version; back returns origin; stale/missing target shown unavailable, never substituted. Browser journey coverage. |
| P1-05 Quick fix / freshness | source evidence/report freshness isn't uniform across owners; mixed baselines possible by inference. | FQR/AQR/IQR, planning, E2E, release. adopt existing owner-reference/fingerprint freshness contract from ownership decision. M. | changed/removed source reports Stale/Missing; no reassignment; tests isolate V1→V2; no historical mutation. |
| P2-01 UX / role workflows | Specialist modules require page switching and terminology differs. | Manual, Technical, Test lead, PM. Role-oriented “prepare test from finding” and exact drilldowns; do not merge pages. M. | Manual workflow has business wording; technical evidence retains operation/contract; route/context round-trip tests. |
| P2-02 Quick fix / counters | Large unscoped scenario browser counts loaded 2,000 window, not full filtered population (open item in V4 doc). | discovery / manual view. server counts matching same filter. M. | 5,000+ test verifies total and queue counts; exact search results, no full population transfer. |
| P2-03 Shared contract / defect | no shared Finding↔Defect association established. | Review modules, tests, ADO. External defect reference DTO + local state view, without duplicating external source of truth. M. | one defect can link to several findings/cases; status refresh freshness visible; no fake defect from finding. |
| P3-01 Optional / domain extension | Skolenærvær domain matrix not uniformly surfaced across general test workflows. | Skolenærvær, shared test plan, Test Data, Release. Add only confirmed domain identities to test catalog; preserve fixtures and expected outcomes. M. | each domain case has explicit owner ID, manual expected result and technical evidence link; no guessed scenario links. |

### Backlog in implementation buckets

- **Quick fixes:** P0-01 server-side validation; P0-02 visible not-included statuses; P2-02 exact server counts.
- **Shared contracts:** P1-01 finding origin, P1-02 logical flow reference, P1-05 provenance/freshness, P2-03 defect reference.
- **Data model changes:** any persistent finding↔case or cross-store identity requires explicit approval; P1-03 remains product decision, not automatic migration.
- **UX/navigation:** P1-04, P2-01, P3-01.

## Anbefalt målarkitektur

1. Del read-only contracts for application/source scope, owner identity, stable scenario/logical flow identity and evidence freshness. La domenene eie sine review rules.
2. Behold FQR, AQR, IQR, Performance, Security, Test Data, Critical E2E and Skolenærvær as distinct specialist modules; their evidence and execution semantics differ.
3. Konsolider bare discovery population/count semantics and provenance interpretation. Keep canonical relation graph separate from legacy scenario coverage until product chooses migration/bridge.
4. Expose explicit `Prepare test from finding` for FQR and AQR into Manual or Technical case, and IQR into integration journey or technical case. Store origin reference and return link; require user acceptance; never auto-pass.
5. Use a shared logical flow reference read model for E2E across modules while preserving separate execution adapters and result owners. Critical E2E remains the release-gate authority for its defined flows.
6. Keep Skolenærvær domain pack/executors and fixture aliases; publish confirmed scenario identity and expected outcome to common catalog, not a new scenario database.
7. Release Readiness consumes owner-authored, versioned assessment evidence (completion state, freshness, scope, exact run refs); required dimensions need an explicit product policy. It must distinguish Not assessed, Not applicable, blocked, findings, executed, passed, waived.
8. Every relation carries owner id, stable key, fingerprint/version, application/scope and freshness. Source change creates stale/unavailable link, never silent reassignment.
9. Navigation carries application, source/version, environment/build, exact entity key and origin return route. If owner record is gone, show unavailable and retain origin.

Dette er ikke en anbefaling om å slå sammen alle QA-sidene. Det er en anbefaling om delte referanser og lesekontrakter over separate, tydelige eiere.

## Verifikasjon og test-evidens

| Krav / påstand | Evidens i repo | Klasse |
|---|---|---|
| Manual/Technical workflow routes and plan/run lifecycle | Playwright `ManualTestingWorkflowTests`, `ScenarioCentricManualTestingWorkflowTests`, `TechnicalTestingWorkflowTests` | B: test finnes, ikke kjørt i denne revisjonen |
| FQR/AQR/IQR UI flows | `FrontendQualityReviewWorkflowTests`, `ApiQualityReviewWorkflowTests`, `IntegrationTestingWorkflowTests` | B: test finnes, ikke kjørt ved current audit |
| Critical E2E and Skolenærvær journey flows | `CriticalE2ECompanionWorkflowTests`, `SkolenaervaerChainWorkflowTests` | B: test finnes, no current execution |
| Release does not claim functional run as pass | Comments and explicit `NotAssessed` dimensions in `CanonicalInterpretationService.Release.cs` | D: code inspection; service tests exist but not executed here |
| Exact Critical E2E gate reused | `CriticalE2EDimension` calls `ReleaseGate` and mapping helper | D: code inspection |
| Source baseline shared/no fallback | `SourceBaselineService.Resolve`, `SourceContextController`; canonical source-context doc and source baseline tests | B/D: test source and code read, not current run |
| Same E2E logical flow counters across all modules | no cross-module test identified | E: missing verification |
| FQR/AQR/IQR finding→case→run reverse trace | no end-to-end linking tests located in reviewed suite | E: missing verification |
| V1 import→V2 stale propagation across all review domains | specific source version/execution tests exist; no complete cross-domain journey located | C/E: implementation/tests partial; full scenario unverified |
| Browser navigation target/back and project isolation | navigation/workflow tests exist; not run and no exact referenced-record proof | C: partially implemented, end-to-end not verified |

### TOP 10 viktigste funn

1. **P0 – execution version validation is client-side only.** Existing evidence: `AIAssisted/docs/birknext-v4-reliability-verification-2026-11-28.md` §R8.9; write endpoints are `AIAssisted/backend/BirkNext.Api/Controllers/ManualTestRunsController.cs:17` (`ManualTestRunsController`) and `.../TestPlanSuggestionsController.cs:18` (`TestPlanSuggestionsController`). Confirmed/documented blocker; API negative integration test at current HEAD not run.
2. **P0 – Release Readiness omfatter ikke kjøringsresultater eller FQR/AQR/IQR/Performance.** `AIAssisted/backend/BirkNext.Api/Services/CanonicalInterpretation/CanonicalInterpretationService.Release.cs:16-17,118-131` (`AssessReleaseAsync`) builds those as NotAssessed without querying their stores. Confirmed safe-but-incomplete; user-facing effect not browser tested.
3. **P1 – no verified FQR finding→requirement/scenario→case→plan→execution chain.** `AIAssisted/frontend/BirkNext.Web/Pages/FrontendQualityReview.razor:349,1374,2038` (`FilteredFindings`, `DistinctEvidence`) renders finding/evidence views; `AIAssisted/backend/BirkNext.Api/Data/AppDbContext.cs:24-29` owns separate test-plan, manual-run and technical-review records. Confirmed separate persistence/code; whether manual copy UI suffices is partly unverified.
4. **P1 – AQR/IQR findings are not universally linked to shared test cases.** `AIAssisted/backend/BirkNext.Api/Services/ApiQuality/ApiReviewEngine.cs:60` (`RunAsync`), `AIAssisted/backend/BirkNext.Api/Services/Integrations/IntegrationReviewService.cs:108` (review assembly), and `AppDbContext.cs:28-32,70-84` show domain run stores; no common origin reference found. Code inspection confirms separation; hidden conversion in an uninspected extension is a hypothesis.
5. **P1 – two traceability models may disagree.** `AIAssisted/backend/BirkNext.Api/Data/AppDbContext.cs:59-63` (`ReviewedCandidates`, `CandidateLinks`, `QaDeltaReviews`, `TraceLinks`, `TraceabilitySuggestions`) vs canonical entities/relations; `docs/architecture/data-ownership-and-consistency-2026-11-06.md` §4 documents no synchronization and divergence between Impact Analysis and Release. Confirmed model duplication, intentional independence; user confusion is risk.
6. **P1 – E2E objects and counts are not one identity chain.** `AIAssisted/shared/TestWorkClassification.cs` (`E2EFlows.KeyOf`, cited in V4 reliability doc §3); `AIAssisted/backend/BirkNext.Api/Services/CriticalE2E/CriticalE2EService.cs:39,110,410` (`CriticalE2EService.ReleaseGate`, `RunAsync`); and `AppDbContext.cs:10,24-35` show distinct stores. V4 doc explicitly left planned/actual E2E counts unverified. Separation confirmed; actual current double count not proven.
7. **P1 – specialist review readiness differs and isn't rolled into release.** `CanonicalInterpretationService.Release.cs:118-131`; `docs/architecture/data-ownership-and-consistency-2026-11-06.md` §5 says readiness is intentionally domain-specific. Intentional business separation, but release users lack a unified evidence view.
8. **P1 – source baseline handling is shared for source consumers but not a universal version identity.** `AIAssisted/backend/BirkNext.Api/Services/SourceAnalysis/SourceBaselineService.cs` (`Resolve`/`Authoritative`; see also `docs/architecture/birknext-canonical-source-context.md`) has explicit baseline/no-fallback; runtime environment/build and manual execution have separate scope. Shared baseline is confirmed; cross-store stale propagation remains incomplete/unverified.
9. **P2 – exact-record bidirectional navigation is incomplete or unverified.** `AIAssisted/frontend/BirkNext.Web/Pages/IntegrationQualityReview.razor:258,298,514` links source snapshot and journey tabs; `CanonicalInterpretationService.Release.cs:118-131` links release dimensions to module routes. No current browser audit confirms exact target, context and return. Confirmed route granularity in code; broken links are not claimed.
10. **P2 – Skolenærvær journeys use shared journey/test-data runtime but are not shown in common manual/technical/release model.** `AIAssisted/backend/BirkNext.Api/Services/IntegrationJourneys/Packs/SkoleNaervaer/SkoleNaervaerAltinnSubmission.cs:215` (`SkoleNaervaerAltinnExecutor`), `.../SkoleNaervaerCanonicalFixtures.cs:10` and UI route `AIAssisted/frontend/BirkNext.Web/Pages/SkoleNaervaerTesting.razor:1`; end-to-end cross-module classification is not established. Partial integration confirmed; missing expected scenarios remain unknown, not defects.

## Begrensninger og produktbeslutninger

- No database contents, normal App_Data, test imports, endpoint writes or browser tests were used; no destructive actions.
- Report makes no claim that automated tests passed at HEAD. Test names identify repository coverage only.
- No complete per-entity endpoint inventory was built for every unrelated module/API; relevant QA and source controllers were inspected. Route inventory came from all `.razor` `@page` declarations.
- FQR/AQR/IQR exact finding identity semantics and any hidden conversions in shared UI were not proved through live browser interactions.
- Need product decisions: Which release dimensions are mandatory for GO? Is canonical trace graph the only release authority or should legacy scenario matrix bridge? Can FQR/AQR/IQR findings be converted to tests, and which target type? What defines a stable logical E2E flow across source versions and domain packs? Should finding↔defect be locally owned or external ADO only?

## Rapportstatus

This file records audit findings and a proposed backlog only. No backlog item was implemented; no OpenSpec, normal App_Data or development database changed. `V4 remains NO-GO`.

---

## Tillegg: avstemming mot Round 11 (2026-11-30)

Dette tillegget er skrevet etter revisjonen. Revisjonens egne funn over er ikke endret. Revisjonen leste HEAD `45ca8d01`, men brukte reliability-rapporten fra 2026-11-28 som grunnlag for kjøringsvalidering. Den rapporten er eldre enn Round 9–11.

| Revisjonspunkt | Status etter Round 11 | Bevis |
|---|---|---|
| P0-01 / Topp 1: «versjonsvalidering av kjøring skjer bare i klienten» | **Løst.** Serveren validerer start, lagring, fullføring og registrering mot en eksplisitt miljøtilknytning (godkjent migrering `20261129204543_TestEnvironmentBindings`). | `f2f46354`. Verifisert i nettleser på endelig kode: `EXEC_BLOCK` og `MANUAL_RUN_lifecycle` MT-D-10..22 (Round 11-rapporten §10) |
| P2-02: «telling begrenset til de første 2 000 scenarioene» | **Løst** i Round 7/8: fullstendig filter- og tellingsparitet. | `LARGE_5000` PASS på endelig kode (Round 11 §17, §20) |
| P0-02: Release Readiness kan leses som «grønt» | **Delvis feil premiss, risikoen er rettet.** Selve Release Readiness-siden ble avviklet 2026-11-19 (`/release-readiness` sender til Dashboard), og ingen UI-kode kaller `ReleaseReadinessAsync`. Regelen `ReleaseReadinessRules.Decide` gir uansett aldri «Ready» så lenge en valgfri dimensjon ikke er vurdert. Den reelle risikoen var Dashboardets avsnitt «Test and release evidence»: kortene «Testing» og «Release» bygget bare på dokumentasjonsgjennomgangen. | Rettet i DEF-V4-R11-D01: kortene merkes «(documentation)», og avsnittet sier hva som ikke er med, med lenker. bUnit-test med negativ kontroll; frontend 10 065/10 065. |
| «V4 forblir NO-GO» | Round 11 klassifiserer: utvikling COMPLETE, samlet godkjenning PENDING (ikke GO), manuell akseptanse klar når IT har godkjent pakken. | Round 11-rapporten §34 |
| P1-01, P1-02, P1-03, P1-04, P1-05, P2-01, P2-03, P3-01 | Bekreftet som arkitekturgap. Behandles i fase 2 (endringsforespørsel etter Round 11), med produktbeslutninger dokumentert der. | Round 11-rapporten §24–§25 |
| Navigasjon «Release → FQR/AQR/IQR» (Matrise G) | Gjelder et API uten side. Release-lenkene finnes bare i `ReleaseReadinessAssessment` sine dimensjoner. | kode |

Kryssmodul-journeyen `XWS` fant i tillegg at Target Application for et testmiljø kan bli satt automatisk ved en unik, sterk deteksjon (`TargetApplicationInference.Apply`, opprinnelse «Detected automatically»). Dette er dokumentert, tilsiktet oppførsel. Det er ikke det samme som den eksplisitte versjonstilknytningen som kjøringer valideres mot.
