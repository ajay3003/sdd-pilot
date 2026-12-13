# Status honesty audit — 2026-12-13

**Rule.** A green, «OK» or «Ready» headline, pill, badge, tile or alert must never sit next to details that show a limitation, a partial
scope, something unavailable, not configured, stale, skipped, not run or blocked. The reverse also counts: nothing is red unless something
failed. Each summary below is now computed from the same data as its details. Readiness-type summaries are decided by the shared readiness
engine (`AIAssisted/shared/ReadinessEngine.cs`, facts → Not ready / Ready with limits / Ready).

**Out of scope.** The six Verktøy readiness cards and pills (AQR, IQR, FQR, PTR, Pipeline Review, Dependency Review) are handled by
`ToolReadinessPresentation.cs` on `fix/readiness-limits`.

Severity: **H** = the page claims ready/passed while it is not; **M** = a visible contradiction on the same card; **L** = minor or edge case.
**Engine** = the summary now goes through `ReadinessEngine`.

## Header

| # | Page / element | What it showed | Contradiction | Sev | Fix |
|---|---|---|---|---|---|
| S1 | Sign-in pill | Green «Attended» once the proxy binding is bound | Authentication tab: «Session detected — not verified», «1 of 3 APIs signed in» (runs refused) | M | **Engine**: «Session not verified» and «N APIs not signed in» are limits → amber «Attended · verify session» / «Attended · N APIs not signed in», linking to the step (`SignInStatusLight.razor`) |
| S2 | Authentication tab status box | Green whenever the session is verified | The per-API step was partial (Current, not Blocked) | M | **Engine** (`AuthenticationWorkflow.Readiness`): green only when Ready; the title adds «· N APIs not signed in» |
| S3 | Activity pill | Neutral «Activity» | The panel lists a failed operation | L | Amber «Activity · N failed» when nothing runs and one failed (`ActivityCenter.razor`) |

## System Settings

| # | Page / element | What it showed | Contradiction | Sev | Fix |
|---|---|---|---|---|---|
| S4 | Overview → Configuration tile | «All clear» | Configuration Health could not be loaded, was still loading, or had only Unavailable checks | H | «Checking…», «Could not be read», amber «Some checks unavailable» (`SettingsOverview.razor`) |
| S5 | Same tile | Red «Required configuration is failing» | Only optional warnings (AI provider, Azure DevOps) | M | Red only for failures; warnings only → amber «N warnings» |
| S6 | Overview → Database tile | Green | «schema not checked» | L | Amber when the schema was not checked |
| S7 | Configuration Health overall | «Warning» with no Warnings pill | Only Unavailable checks; unknown backend statuses read as Pass | L | Unavailable only → neutral «Some checks unavailable»; unknown status → Info (`ConfigurationHealthService`) |
| S8 | Diagnostics → Environment message | Green alert | The message lists «N failed» | M | Colour follows the counts (failed → red, warnings → amber, unavailable → neutral) |
| S9 | Diagnostics → ReviewContext message | Always green | «nothing was evaluated», or Fail findings | M | Info when nothing was evaluated; otherwise from the counts |
| S10 | Diagnostics → System / Runtime rows | «Passed» rows whose value was «Not configured» / «Not available»; «Empty workspace reset works» Passed with nothing verified | The same value is a Warning on Maintenance / Configuration Health | M | Unavailable for empty values; Info for the reset row |
| S11 | Documentation Health | «Unavailable» counted as Warning in the nav badge | The guide source was unreadable: checks did not run | L | Unavailable is shown as Unavailable and not counted |
| S12 | Target Environments → Integration Catalog pill | Green «Sources configured · read during review» | Rows say «Not configured» (no or unknown platform) | M | Computed from the row runtime list → «Partly set up» |
| S13 | Same pill | Green | Azure runtime off: «no Azure call is made» | M | Amber «Sources configured · Azure reading off» |
| S14 | Service Bus evidence headline | Green «Consistent» | Stale, metrics not read, routes decided at runtime, entities not referenced | M | «Consistent with limits» (amber), naming them |
| S15 | Service Bus route chip | Green «Matched» | «0 of N match; N decided at runtime»; «Pass · Properties: 0 match» | M | «Matched» only when every route matched; else «Partly matched» / «Not assessed» |
| S16 | SCIM overall | Green «End-to-end verified» | A High finding («answered without a valid token») | M | IssueDetected is decided first; Medium+ findings keep it Partial (`ScimEvidenceService.Overall`) |
| S17 | Altinn → contract | Green «Contract complete» | Deployed contract «Refresh recommended» / «Not read» | L | Amber «Contract complete · refresh recommended», «Complete from source only» |
| S18 | Data Quality result pill | Strong green «Passed · some not verified» | «Not verified N» never counts as passed | M | Amber «Passed with N not verified»; the tooltip names every limit (`DataQualityCenter.razor`) |
| S19 | Data Quality check group | Green «No differences» | Every check in the group Not verified | M | Neutral «N not verified»; amber when only warnings |
| S20 | Data Quality run pill / next line | Green «Completed» next to «N failed»; «Nothing to do» with warnings / not verified | The run pill is a lifecycle state | L | Run pill neutral; «Nothing to do» only when every check passed |
| S21 | Specification format | Valid OpenSpec choice amber | Nothing is wrong | L | Neutral pill |
| S22 | Target Environment state | Green «Reachable (last check)» | An earlier check, not now | L | Muted with a tooltip |

Skipped: the Altinn environment pane's Blocked shown amber is correct (Blocked is orange under the kit rule). The ReviewContext severity
enum has only Pass/Warning/Fail, so no other severity can become Passed.

## Manual Testing and Technical Testing

| # | Page / element | What it showed | Contradiction | Sev | Fix |
|---|---|---|---|---|---|
| T1 | Testoversikt, Testplaner, Planlegg og klargjør: testplan status | Green «Klar for kjøring» once every case is approved and none hindered | Approved cases without test data or verification method, changed or removed sources, scenarios without a test case («Planlagt – ikke klargjort») | H | **Engine** (`shared/TestPlanReadiness.cs`): new state «Godkjent – ikke klar · N mangler» (amber), tooltip lists them |
| T2 | Testoversikt key figure «Klar til testing», «Neste steg» | Guide-sourced cases counted ready | The same case counted under «Hindring registrert» / «Venter på svar» | H | Guide cases add hindrance, clarification, conflict and removed as blockers (`TestPlanSuggestionEngine.cs`) |
| T3 | Planlegg og klargjør preview | «Godkjent for kjøring … ingen kjente mangler» | «Testdata: Kreves – ikke koblet», hindrance, changed source | M | «Godkjent for kjøring – ikke klar» with the problems listed (`PlanPreparePresentation.PreviewProblems`) |
| T4 | Testgjennomføring, testplan cards, Testplaner rows, Testrapport | «Gjennomført» ✓ | Case chips «Ikke kjørt»: one failed case decided the scenario | M | «Kjøres · X av Y testtilfeller» until every case has a result (`PlanExecutionCounts.Cases/CasesRun`) |
| T5 | Testplaner run chip | Green on «Kjørt 1 av 10 scenarioer» | 9 not run | M | Green only when every scenario ran; blue otherwise |
| T6 | Brukerhistorier tag | Green «Ferdig og bestått» | «Uten testtilfelle» segment, «Klargjør N scenarioer uten testtilfelle» | H | Green only with no uncovered scenarios; else amber |
| T7 | Brukerhistorier tag (reverse) | Red «Må følges opp» | No case failed; nothing run | M | Red only on a failure; nothing run → grey «Ikke vurdert» |
| T8 | Finn og forstå source basis dot | Green | «N trenger oppmerksomhet», «Bare dokumenter» | M | Amber unless complete with no member needing attention |
| T9 | Delivery readiness tab (Quality Review) | Skipped checks listed as passed (✓); 100 % compliance without a constitution; 50 for unassessed traceability; Ready at score ≥ 80 with High blockers; «not loaded» listed as failed | — | H | **Engine**: new «Not Assessed» column; score over assessed parts only; Ready needs no blocker or limit; «No failed checks» / «No checks evaluated» |
| T10 | Teknisk testing «Siste kjøring» chip | Green | «kan være utdatert» | L | Passed + stale → amber |
| T11 | TT «Valgte tekniske tester» check | «Klar» with 1 of N cases ready | «X av N er klare» | L | «Klar» only when all are ready |
| T12 | Relationship Review governance gate | «Ready — No policy needs attention» | «Analysis limitation … limits conclusions» listed below; NotAssessed decided before Blocking | M | «Ready with limitations» with the reason; Blocking decided first (`shared/Governance.cs`) |
| T13 | Dashboard «Release evidence by owner» | Red «Could not be read» | Nothing failed | L | Amber |
| T14 | Testrapport «Ingen testtilfeller feilet eller ble blokkert.» | Green with nothing run | «Kjørt 0 av y» | M | «Ingen resultater registrert ennå.» / «… så langt · N ikke kjørt.» |
| T15 | Testoversikt «Neste steg» | «Alle N testtilfeller er klare til kjøring» | Non-P1 scenarios without a test case | L | Adds «N scenarioer mangler fortsatt testtilfelle» |

Left alone: «Kjør testene» still shows when every case already has a result. The figures carry no executed count, and the text claims nothing.

## Prosjektkilder, Document Quality Review, Test Plan Suggestions

| # | Page / element | What it showed | Contradiction | Sev | Fix |
|---|---|---|---|---|---|
| P1 | Prosjektkilder import result | Green «Importert» | Same card: «OpenSpec: ingen spesifikasjon ble lest», «Importer også kilden X», XML test data not created, workspace not saved; a failed source analysis without a server message | H | `ProjectImportPresentation.Outcome(…, pageNotes)`: any of them → «Importert med merknader»; the tooltip lists them |
| P2 | Prosjektkilder folder import queue | Green «Importert» per row | Format mismatch note, partial source analysis, skipped documents, OpenSpec problem | M | New queue state `ImportedWithNotes` («Importert med merknader», amber) |
| P3 | Prosjektkilder «Trenger oppfølging» | «ingenting å løse … Du kan begynne gjennomgangen» | Kildeanalyse badge red «Feilet» / amber «Delvis» | M | `Attention(…, analysis)` adds the partial/failed analysis with a link |
| P4 | Prosjektkilder Testmiljø badge | «Ikke valgt» when selected but unreadable; green «Ikke valgt» with no name | — | L | Uses `ProjectImportPresentation.TargetEnvironment` («Ikke tilgjengelig», «Valgt») |
| P5 | Document Quality Review → QA readiness | ✅ «Ready for Release» and «Ready» overall with «Tasks not loaded» / 1 of 5 categories assessed | — | H | **Engine**: Release needs the Implementation and Testing gates; not-assessed categories are limits (⚠ «Ready with limits» card); overall capped at «Mostly Ready» |
| P6 | Test Plan Suggestions → Testability | «Ready» | Checklist: environment, access, dependencies «Not assessed»; steps without expected result | M | `ScenarioCentricPresentation.TestabilityState`: «Ready» / «Prepared · N not assessed» / «Needs action», with a tooltip |
| P7 | Test Plan Suggestions «Not in source» (reverse) | Red | An absence, not a failure | L | Amber |

## Other tools and panels

| # | Page / element | What it showed | Contradiction | Sev | Fix |
|---|---|---|---|---|---|
| O1 | Skolenærvær TT02 contract light row | «Rapportkontrakt: Funnet» | public-metadata / contract-impact open («1 av 4 ikke klare»); a missing row counted Ready | M | **Engine**: rows from every Contract row; missing row → «Not assessed»; header «Ready with limits» lists them |
| O2 | Skolenærvær guided step «Execution readiness» | Done when any one journey can run | Other journeys blocked | M | **Engine**: Done only when all can run; else «N of M journeys executable» |
| O3 | Skolenærvær history | Green «Fullført» with «3 av 5 steg verifisert · 2 begrensninger»; «Alle klare» with 0 scenarioer | — | M | «Fullført · med begrensninger» (amber); «Ingen scenarioer» (neutral) |
| O4 | Contract Testing (reverse) | Red «Failed» for Blocked / Not assessed / Cancelled | The row says «Blocked before sending» | M | New outcomes Blocked (amber) and Not judged (grey); only Failed/Error/TimedOut are Failed |
| O5 | Real Calls compare | Green «Same answer … same 0 fields» / «Same as saved» | The body was not compared (not JSON) | M | Grey «Same status · body not compared» and the note |
| O6 | Call Inspector header | Green «200 OK» | GraphQL «N errors»; «No errors» with no data | M | 2xx + errors → amber; no data → neutral; malformed pill class fixed |
| O7 | API credentials (person group) | «Ready · uses your sign-in» | No sign-in is checked | M | «Nothing to add · uses your sign-in»; Not supported grey, not red |
| O8 | Test Data catalog row | Green «Approved» | «Mapped Test Data changed», Validation «Invalid» | M | «Approved · needs a look» (amber) |
| O9 | Test Data tester readiness | «Missing» for every role | The catalog failed to load | L | Info «could not be read» |
| O10 | Generated Documentation health | Green «Available»; «0 review items» | Module health Partial; discrepancy candidates | L | Partial / Review suggested; candidates are review items |
| O11 | UI Test Automation | Green «Automated» on a confirmation alone | «no passing run is recorded yet»; configuration problem | L | Info until a passing run; configuration problem → Needs check |

Documented only:
- Change Traceability «Verified» leaves out tasks that name no source artifact. The text explains it.
- Contract Testing GraphQL drift «In step» compares root operation names only.

## Readiness engine: who uses it

Moved to the engine here: the sign-in pill (S1), the Authentication box (S2), testplan «Klar for kjøring» (T1), the Delivery readiness gates (T9),
the QA readiness gates (P5) and the Skolenærvær TT02 readiness and execution step (O1, O2).

Should move later. Each has its own state model that does not map 1:1 to the engine today:
- Technical Testing `TechnicalTestingPresentation.Overall` and «Valgte tekniske tester» (T11). There is no «with limits» state.
- Relationship Review governance gate (T12). It has five outcomes, including «Passed with exception» and «Not assessed».
- `AuthenticationReadinessPresentation.Summarize` (Ready / Limited) on the Authentication tab.
- Integration Test Suites «Resolve Readiness» (complete-E2E readiness).
- Test Data `XmlFixturePresentation.Tester` readiness.
- Altinn access readiness (all hops Ready).

## What the Playwright journeys should check

- The header sign-in pill reads `attended-limited` until a verified call is seen and every API is signed in. `Kode67StandInTests` waits for
  `data-state="attended"`, so check the stand-in signs in fully.
- Prosjektkilder queue: a real M2LB ZIP may now be `ImportedWithNotes`. The real-M2LB fixtures accept it; `ProjectSourcesWorkflowTests` still
  expects `Imported` for its synthetic ZIPs.
- Testplan badges read «Godkjent – ikke klar · N mangler» when cases lack test data, a source changed or scenarios have no test case.
- A testplan is not «Gjennomført» until every test case has a result; the Testplaner run chip is blue on a partial run.
- Brukerhistorier: untested scenarios are amber; nothing run is grey, not red.
- Quality Review: the Delivery tab has a «Not Assessed» column; the QA readiness gates show ⚠ when a category is not loaded.
- `AqrRealCallsWorkflowTests` expects `rcw-same` for saved call s-b. If the stand-in's answer is not JSON it is now `rcw-not-compared`.
- Data Quality: «Passed with N not verified» is amber.
