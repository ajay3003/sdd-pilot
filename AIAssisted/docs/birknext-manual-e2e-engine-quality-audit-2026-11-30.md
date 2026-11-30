# BirkNext — revisjon av Manual Testing E2E scenario engine

**Dato:** 2026-11-30  
**Branch / revisjonsgrunnlag:** 008-traceability-first, HEAD 6d145452  
**Konklusjon:** E2E-motoren gir nyttig, kildebasert oppdagelse og skiller kandidat, scenario, logisk flyt, testtilfelle og kjøring. Den er ikke nøyaktighetsvalidert mot en uavhengig menneskemerket fasit, og flere Skolenærvær-reiser mangler observerbare sluttresultater. Readiness betyr arbeidsstatus/kildegrunnlag, ikke at virksomhetsreisen er bestått. V4-status er uendret.

## De fem viktigste funnene

1. **Klassifiseringsnøyaktighet er ikke målt uavhengig.** Round 11 B31 sammenlignet identiteter med en referanse generert av samme classifier. Det viser determinisme/paritet, ikke precision/recall. Benchmark-fixturens humanReview-felt er not reviewed.
2. **«Bekreftet E2E» betyr at kildebevis oppfyller en regel, ikke at reisen er kjørt eller bestått.** Koden holder disse begrepene atskilt; labelen kan likevel tolkes sterkere enn beviset tilsier. Ingen automatisk Passed-overgang fra funn/kandidat er funnet.
3. **Skolenærvær-reiser mangler observerbare sluttresultater.** Journey packen observerer Altinn/TT02-segmentet; MU, MM, Skoletjenesten, Person og Bufdata mangler observatører/read-endpoints for flere trinn. Trinnene forblir NotAssessed.
4. **Oppdagelsen er bred, men begrenset av støttede kildeformater.** Spesifikasjoner, guider, journey-pakker, API-kontrakter, enkelte UI-ruter og xUnit-kilder støttes. React/Angular-ruter analyseres ikke av UI-provider; andre testframeworks dekkes ikke av xUnit-provider.
5. **Manuell arbeidsflyt og identitetskontinuitet er forbedret.** Finn og forstå → klargjør → plan → kjøring finnes. D3 i 56f7568d lar AQR/FQR/IQR-funn eksplisitt forberede testtilfelle med opprinnelseslenke og idempotens. Dette oppretter ikke automatisk requirement/scenario-identitet fra funnet og beviser ikke E2E-kjøring.

## 1. Baseline, avgrensning og sikkerhet

| Kontroll | Resultat |
|---|---|
| git status --short | Tre eksisterende endringer: BirkNext-V4-manuell-akseptansetest.md, BirkNext-V4-release-notes.md, birknext-consolidated-readiness-round-11.md. Bevart. |
| branch | 008-traceability-first |
| HEAD / siste logg | HEAD 6d145452; D3 finding→test i 56f7568d, D1 dashboard 43a6f36a, D2/D4/D5 i HEAD. |
| worktrees | Flere eksisterende worktrees; ingen endret eller ryddet. |

Under auditten ble også en ny endring observert i `AIAssisted/frontend/BirkNext.Web.Tests/Pages/ProjectImportMultiImportTests.cs` (renderer-timet assertions). Den var ikke i initial status og er ikke del av denne auditten; den er bevart urørt. Dette bekrefter samtidig at en annen sesjon redigerer repoen.

Ingen produksjonskode, OpenSpec, normal App_Data, database, testplaner, kjøringshistorikk eller konfigurasjon er endret. Ingen tester, imports, build eller browser journeys ble startet. To aktive dotnet-prosesser ble observert; kommandolinjene kunne ikke leses med tilgjengelige rettigheter. Eksisterende testresultater nedenfor er dokumentasjon, ikke kjøringer utført av denne revisjonen. Rapporten er eneste nye artefakt og skal stå ucommittet.

Dokumentgrunnlaget omfatter V4 reliability, Round 11 consolidated readiness, tidligere cross-module audit, Manual Testing discovery/grouping, Planlegg og klargjør, Critical E2E, canonical source context og Phase 2-beslutningene. Tidligere funn er kontrollert mot gjeldende kode; D3 gjør eldre påstander om fraværende finding→test-støtte foreldet.

Lokalt finnes AIAssisted/testdata/M2LB.zip (8,24 MB) og Skolenærvær-guide/journey pack. Arkivet ble inspisert uten å skrive ut innhold. Ingen import ble gjort. Benchmark-fixturen er ikke en uavhengig fasit.

## 2. Faktisk E2E-motor og dataflyt

| Trinn | Eier/oppførsel | Identitet og begrensning |
|---|---|---|
| Import/baseline | Import- og source-context-tjenester velger applikasjon og eksplisitt baseline. | SourceBaselineService avgrenser import/snapshot; historisk inspeksjon flytter ikke current pointer. |
| Discovery | TestScenarioDiscoveryService samler specification, system guide, UI, API contract, integration journey og existing-test providers. | Kildedekning er format-/providerbegrenset. Testreferanse er ikke testkjøring. |
| Scenario identity | TestScenarioDiscoveryEngine lager prosjektspesifikk CandidateId, prosjektuavhengig SourceIdentity og fingerprint. | Identity er ikke plan case-ID. Fingerprint endres med kildeinnhold. |
| Klassifisering | E2ERules kombinerer evidenskilde, trigger, forventet utfall og scenariotype. TestWorkClassifier skiller kategori fra utførelsesmetode. | Confirmed/Candidate/NotE2E/NeedsClarification. Manual/Technical/Both endrer ikke E2E-status. |
| Logisk flyt | E2EFlows.KeyOf grupperer journey-scenarier etter pack/journey når nøkkelen er deklarert slik. | Beregnes ved lesing, ikke separat lagret delt flow-entitet; ikke samme entitet som Critical E2E. |
| Plan/utførelse | Manual Testing skiller oppdaget scenario, case, planforekomst, execution og resultat. | Candidate/funn blir ikke bestått alene. |
| Critical E2E | Egen eksplisitt flow- og regression-run-modell. | Ingen felles persistente flow-ID-er med Manual Testing per Phase 2-beslutning. |

    flowchart LR
      A[Import / source baseline] --> B[Specs og dokumenter]
      A --> C[System guide]
      A --> D[API-kontrakt]
      A --> E[UI-kilder]
      A --> F[Journey packs]
      A --> G[xUnit-kilder]
      B --> H[Discovery providers]
      C --> H
      D --> H
      E --> H
      F --> H
      G --> H
      H --> I[Identity, fingerprint, consolidation]
      I --> J[E2E rules og work classifier]
      J --> K[Manual / Technical valg]
      K --> L[Finn og forstå]
      L --> M[Forbered test case]
      M --> N[Testplan]
      N --> O[Execution, evidence, resultat]
      F -. separat modell .-> P[Critical E2E flow/run]

Viktige kodeankere:
- AIAssisted/shared/TestWorkClassification.cs: E2ERules.EvidenceOf (101), Assess (115), E2EFlows.KeyOf (201), TestWorkClassifier.Classify (omkring 262).
- AIAssisted/backend/BirkNext.Api/Services/TestPlanning/TestScenarioDiscoveryService.cs: providerklasser (26 ff.), discovery/scope/baseline (rundt 300–365).
- AIAssisted/backend/BirkNext.Api/Services/TestPlanning/TestScenarioDiscoveryEngine.cs: ManualE2EPopulation (68), Window (102), identity/fingerprint (177–194), FromSpecification (249), FromDeclaredJourneys (618), FromPackJourneys (643).
- ScenarioDecisionIdentity.cs og TestKindContinuityResolver.cs: eksakt identitetsoppløsning og kontinuitet uten gjetting.
- AIAssisted/frontend/BirkNext.Web/Services/FindingTestPreparation.cs: PrepareAsync (50), CaseHref, OriginHref.
- PrepareTestFromFinding.razor: eksplisitt forberedelse, plan/kind, eksisterende case og ikke-kjørt status.

## 3. Uavhengig oracle og klassifiseringsmåling

Forventede klasser, definert etter forretningsmening og uavhengig av classifier-reglene:

| Kode | Forventet betydning |
|---|---|
| A | Genuine business E2E: virksomhetsreise med start, relevante overganger og observerbart forretningsresultat. |
| B | Technical E2E/integrasjonsreise: teknisk kjede/grense, ikke automatisk virksomhetsreise. |
| C | Funksjonelt scenario i én modul, også når teksten nevner eksterne aktører. |
| D | API-/komponenttest uten dokumentert full reise. |
| E | E2E-kandidat som krever avklaring av scope, boundary eller utfall. |
| F | Ikke E2E / ikke relevant scenario. |

Logisk reise, scenario, test case, planforekomst og execution er ulike enheter. Eksempler fra lokalt kildemateriale:

| Eksempel | Oracle | Begrunnelse |
|---|---|---|
| M2LB SkoleService US1-1 gyldig rapport, US1-9 duplikat, US2-1 retting, US4-2 kode 6/7, US5-1 barn opprettet senere | C | Acceptance criteria beskriver modul-/regelutfall, ikke alene Altinn→MU→MM→Skoletjenesten. |
| Skolenærvær guide gyldig rapport | A | Kilden beskriver virksomhetsreisen Altinn→MU→MM→Skoletjenesten. |
| Skolenærvær pack valid-report | B | Teknisk integrasjonsreise; observerbarhet dekker bare deler av kjeden. |
| TEST-E user flow uten bekreftet boundary | E | Koden behandler deklarert flow som kandidat uten proof. |
| Enkelt API-kontraktoperasjon | D | API-kall alene beviser ikke business E2E. |

Dette er reviewbare referanseeksempler, men ikke adjudikert av uavhengige fagpersoner. TP/FP/FN/TN, precision, recall og F1 kan derfor ikke beregnes uten falsk presisjon. Round 11 B31 sin 13/13 confirmed og 17/17 candidate-identitetsparitet er ikke accuracy fordi referansen ble generert fra samme classifier. AIAssisted/backend/BirkNext.Api.Tests/Services/TestPlanning/Fixtures/test-design-benchmark.json har humanReview=not reviewed.

| Måling | Business E2E | Technical E2E | Confirmed | Candidate |
|---|---|---|---|---|
| TP/FP/FN/TN | Ikke målbar | Ikke målbar | Ikke målbar | Ikke målbar |
| Precision/recall/F1 | Ikke målbar | Ikke målbar | Ikke målbar | Ikke målbar |
| Mangler | Uavhengig representativt labelsett | Uavhengig skille business/technical | Menneskelig definisjon av confirmed | Adjudikering av tvetydighet |

Forvirringsmatrise mot uavhengig fasit (tomt målegrunnlag, ikke null-feil):

| Fasit \ Engine | E2E/confirmed | Candidate | NotE2E | NeedsClarification |
|---|---:|---:|---:|---:|
| E2E | N/A | N/A | N/A | N/A |
| Ikke E2E | N/A | N/A | N/A | N/A |
| Uavklart | N/A | N/A | N/A | N/A |

E2ERules.EvidenceOf behandler IntegrationJourneys som proven og SystemGuide som proven når kandidaten er BusinessE2E. TestSpecification BusinessE2E, UiSource BusinessE2E, DeveloperTests Integration og ExistingTests BusinessE2E/Integration gir deklarert evidens. Confirmed krever trigger, forventet utfall og kildeevidens. Dette er deterministisk evidensregel, ikke runtime-verifikasjon.

**Bekreftet styrke:** enkelt API-kall er ikke nok til business E2E; BusinessFunctional-scenarier skilles; metodevalg promoterer ikke kandidat.  
**Rule-risk, ikke påvist falsk positiv:** proven-status følger capability/type/provider; EvidenceOf verifiserer ikke selv at hvert scenario har minst to konkrete systemer eller endeutfall. Feil provider-metadata kan derfor gi sterk klassifisering. Faktisk feilklassifisering er ikke demonstrert.

## 4. Grouping og duplicate-flows

| Kontroll | Observasjon |
|---|---|
| Flere scenarioer i journey | Pack/journey canonical key kan samle scenario-ID-er til én logisk flow. |
| Forskjellige reiser | Separate journey keys forblir adskilt; title brukes ikke som grouping identity. |
| Dupliserte display-ID-er | Source/canonical identity brukes; consolidation slår bare sammen eksakte duplikater. |
| Samme forretningsreise i flere packs | Ingen universell alias-ID beviser at de er samme reise; mulig duplikat vs legitim separat testflate er produktdefinisjon. |
| Delvis discovery | Flow key bygger på journey identity, ikke antall funn. Full versjonskontroll for alle pack-varianter ble ikke kjørt. |
| Critical E2E | Separat modell; tellerne skal ikke summeres eller tolkes som samme flows. |

TestScenarioDiscoveryEngine.MaxCandidates er 2 000 for klientvindu; server-side full population/count/filter finnes. Round 11 LARGE_5000 verifiserer søk/filter utenfor vinduet. Dette er ikke en hard grense for authoritative population.

## 5. Case-kvalitet og manuell testeropplevelse

Rubrikk: 0 mangler, 1 delvis/tolkning kreves, 2 konkret/utførbart. Ni dimensjoner: formål; forutsetning/rolle; testdata; steg; observerbart forventet resultat; negativ-/feilhåndtering; ferdigkriterium; kilde/evidens; versjons-/endringsindikator. Maks 18. Ingen menneskelig score er samlet inn.

US1-1 i benchmark-fixturen har forståelig Given/When/Then og forventning om aksept/lagring/personvern, men konkret rolle, dataoppsett, utførbare steg, observasjonsflate og endringsindikator mangler i fixturen. Vurdering: delvis forberedt; ikke bevist ferdig manuelt case.

Faktiske routes: /manual-testing (Testoversikt), /manual-testing/discover (Finn og forstå), /manual-testing/plan (Planlegg og klargjør), /manual-testing/plans, /manual-testing/run, /manual-testing/plan-execution. Round 11 har dokumentert browser-verifisert lifecycle, men denne audit kjørte ikke browser.

| Arbeidsflyt | Nåværende støtte | Gap |
|---|---|---|
| Manuell tester: finn→forstå→case→plan→kjør→evidens | Støttet; source identity/fingerprint og run-status finnes. | Testdata, rolle, steg og observasjon kan kreve komplettering. |
| Teknisk tester: API/integrasjon→case→plan→resultat | D3 lar review finding forberedes i valgt plan; origin-link og idempotens. | Finding får ikke automatisk requirement/scenario identity. Ekstern teknisk test må registreres som faktisk evidens. |
| Testleder: coverage/E2E/gap/assign/execution | Units er separate og etiketter er forbedret; case/readiness følger Manual-modellen. | Critical E2E har separat flow/run-modell. |
| Prosjektleder: risiko/readiness/drilldown | Round 11 D1 owner evidence dashboard er read-only med kildelenker. | Krever skille static source finding fra execution; automatisk GO støttes ikke. |

## 6. Skolenærvær og negative/edge-case dekning

Lokale kilder beskriver Altinn→MU→MM→Skoletjenesten og period lock→Tjeneste/Person→Bufdata; Person og utdanningsdata er støttende avhengigheter. Guide dekker gyldig/ugyldig rapport, manglende barn, senere opprettet barn, duplikat, korrigering, beskyttet identitet/kode 6/7, CDC, period lock, feilet integrasjon/retry/dead letter og receipt. Kildene har kontrakt-/versjonskonflikter. Packens NotAssessed-tekst viser at Altinn kan kjøres via TT02 synthetic TestID, mens MU/MM/report/Person/Bufdata mangler observerbar read endpoint i flere steg. Service Bus-aksept er ikke bevis på downstream-prosessering.

| Edge case | Source | Discovery/classifier | Manuell testbarhet/resultat | Data/evidence |
|---|---|---|---|---|
| Gyldig reise | Guide + pack | Kildedekket; aktuell runtime discovery ikke kjørt | Altinn testbar; sluttutfall ufullstendig observerbart | Synthetic TT02; downstream gap |
| Ugyldig input/schema | Ja | Eksempel i guide/pack | Inngangsavvisning mulig; downstream avhenger av kontrakt | Lokale syntetiske eksempler |
| Manglende barn | Ja | Kildeeksempel | Krever observerbart Person-oppslag | Endpoint/data gap i pack |
| Forsinket barn | Ja | Kildeeksempel | Krever tidsrekkefølge og senere prosessering | Komplett testdataflyt ikke vist |
| Duplikat/gjentatt event | Ja | Guide/pack-eksempler | Idempotens testbar hvis sluttstatus kan leses | Ikke fullstendig verifisert |
| Korrigering/update | Ja | Spec/guide/pack | Må vise korrigert status uten dobbelttelling | Delvis/NotAssessed steg |
| Delvis feil/downstream unavailable | Ja | Guide/pack | Mangler checkpoint for enkelte ledd | Ikke komplett |
| Retry/recovery/dead letter | Ja | Teknisk journey-stoff | Krever brukerforståelig status, ikke intern meldingsinspeksjon | Runtime recovery uverifisert |
| Timeout/uventet rekkefølge | Delvis | Ikke menneskevalidert | Grenser/utfall uklare | Fasit mangler |
| Authorization/protected identity | Ja, kode 6/7 | Kan være modulscenario, ikke automatisk full E2E | Synthetic identity og personvernkontroll trengs | Komplett fixture ikke bekreftet |
| Versjonsendring | Ja | Identity/fingerprint finnes | Gamle kjøringer må ikke bevise ny baseline | Generell V1→V2 test dokumentert; E2E edge ikke kjørt |

Rader betyr ikke at alle scenarioer finnes som ferdig kjørbare cases. NotAssessed må aldri bli Passed.

## 7. Versjon, readiness og performance

SourceIdentity kan overleve innholdsendring mens fingerprint uttrykker endringen. CandidateId er prosjekt-/scope-spesifikk. ScenarioDecisionIdentity/TestKindContinuityResolver viderefører metodevalg bare ved entydig match innen applikasjon/spec path; tvetydighet gjettes ikke. TestPlanSuggestionService.Sources kan markere changed/removed/superseded. Round 11 dokumenterer generell V1→V2 og historisk Manual run lifecycle. Full E2E-flow alias/cross-document/scope continuity er ikke kjørt på HEAD.

Manual E2E-skjermer har separate størrelser for flows, confirmed scenarios, candidates, missing/prepared cases, readiness og changed cases. D4 dokumenterer at tellerne ikke summeres. Prepared/ready er ikke Passed. Critical E2E har egen status/run-modell. Round 11 D1 dashboard viser evidens per eier, read-only, ikke beregnet GO.

Round 11 §20: én måling per steg, samme isolerte Debug-type, maskin og Playwright Chromium. For 5 006 scenarier: Finn og forstå 15 607 ms; Testoversikt cold 6 475 ms; technical dashboard 7 517 ms; discovery reload 25 160 ms; én spec 24 490 ms; import 5 000 var 12 837 ms. Rapporten sier 2 000+ row rendering fortsatt er tregt. Dette er tidligere målinger, ikke reprodusert her. Server, nettverk, browser og rendering er ikke fullt isolert.

## 8. Eksisterende verifikasjon

Relevante eksisterende tester (ikke kjørt i denne audit):
- Backend: TestScenarioDiscoveryTests, DocumentedTestScenarioTests, ScenarioConsolidationTests, ScenarioIdentityScopeTests, TestKindContinuityTests, DiscoveryForManualTestersTests, DiscoveryClarificationTests, PreparedCaseTraceabilityTests, ScenarioCentricPlanningServiceTests.
- Frontend: E2EFlowCountingTests, TechnicalTestingSeparationTests, ManualTestingManualE2ETests, DiscoverScopeAndActionTests, PrepareTestFromFindingTests.
- Browser: ManualTestingWorkflowTests, ScenarioCentricManualTestingWorkflowTests, RealM2lbManualTestingTests, TechnicalTestingWorkflowTests, SkolenaervaerChainWorkflowTests.

Round 11 oppgir 56 browser journeys PASS ved 45ca8d01; frontend 10 064/0/0; backend 7 761 passed / 1 failed / 20 skipped; manual lifecycle 33 PASS / 1 NOT VERIFIED. Dette er tidligere commit, ikke HEAD 6d145452. Round11 addendum har fortsatt {{P2_VERIFICATION}}-placeholder. D3-testkilder finnes, men er ikke kjørt her.

| Påstand | Klasse |
|---|---|
| Classifier/identity/planlogikk finnes | Utledet fra kode |
| Round11 lifecycle/LARGE_5000 passerte ved 45ca8d01 | Tidligere dokumentert testbevis |
| Samme tester passerer ved aktuell HEAD | Ikke verifisert |
| E2E accuracy er kjent | Mangler independent labels |
| Skolenærvær sluttkjede observerbar | Kilden viser begrensninger; ikke fullført |

## 9. Rating

| Egenskap | Rating | Begrunnelse |
|---|---|---|
| Discovery completeness | Needs improvement | Flere providers og full server-population, men scope begrenset og recall ukjent. |
| Business E2E accuracy | Not verified | Ingen independent labels; ingen precision/recall/F1. |
| Technical/business separation | Good | Kategorier adskilt; API alene gir ikke business E2E. Provenance-risk gjenstår. |
| Logical-flow grouping | Good | Canonical journey key, ikke title grouping, teller-enheter adskilt. Cross-module identity mangler. |
| Manual case usability | Needs improvement | Lifecycle finnes; source cases kan mangle rolle/data/steg/observability. |
| Traceability | Good | Source identity/fingerprint og D3 origin link; finding→requirement/scenario ikke komplett. |
| Change stability | Good, partially verified | No-guess identity continuity; tidligere generelle V1→V2 tests. Ikke alle E2E scopes testet. |
| Readiness accuracy | Needs improvement | Tellerskillet godt; prepared ≠ execution; Critical E2E separat. |
| Performance | Needs improvement | 5k filtering målt, men 2k+ rendering treg og målingene ikke lagdelt. |

## 10. Prioritert backlog

| ID / prioritet | Problem/evidence | Anbefalt retting og aksept |
|---|---|---|
| E2E-01 / P1 | Uavhengig labelsett mangler; benchmark humanReview er not reviewed; B31 gjenbruker classifier. | Blindet, adjudikert A–F dataset. Rapporter confusion matrix separat business/technical/confirmed/candidate, uenighet og unknown. |
| E2E-02 / P1 | Skolenærvær pack mangler observers for downstream-steg (SkoleNaervaerJourneyPack.cs, omkring 379–381). | Syntetiske, read-only checkpoints. Alle obligatoriske steg viser expected/observed/NotAssessed; melding mottatt betyr ikke downstream passed. |
| E2E-03 / P1 | Proven-status arves fra provider/type; konkret systemmangfold per scenario sjekkes ikke. Feilklassifisering er ikke demonstrert. | Skille kildebekreftet fra reviewer-confirmed eller kreve boundary/outcome evidence. API/component uten flow-evidence forblir ikke business E2E. |
| E2E-04 / P2 | D3 origin-link oppretter ikke automatisk requirement/scenario identity. | Felles reference contract etter godkjenning; exact origin→case→plan→execution og reverse navigation uten tekstmatching/scope-tap. |
| E2E-05 / P2 | Provider-scope: UI analyserer parameterless Razor/HTML; existing tests xUnit. | Vis analyserte/ikke-støttede kilder; acceptance dekker provider scope. |
| E2E-06 / P2 | Ingen felles logical-flow-ID mellom Manual og Critical E2E; ingen cross-pack alias. | Produktbeslutning før datamodell. Test samme/ulike flows med adjudikerte identiteter. Ingen migrering uten approval. |
| E2E-07 / P2 | Case quality har ingen human scoring. | Bruk 0–2 rubrikk; synliggjør manglende rolle/data/steg/observasjon. Ikke kall klar uten disse eller eksplisitt begrunnelse. |
| E2E-08 / P2 | Finn og forstå 15.6s ved 5k; 2k+ rendering kjent treg. | Mål server/transfer/browser/render separat; behold full authoritative count. |
| E2E-09 / P2 | E2E-spesifikk V1→V2 kontinuitet ikke re-kjørt på HEAD. | Isolerte tests: unchanged link, changed flag, removed historical, new discovered, old execution ikke gyldig for ny source, ambiguity surfaced. |
| E2E-10 / P3 | Switching/engelsk labels i review-moduler kan øke friksjon. | Norske labels, origin breadcrumb, scope/version og tilbakevei; browser test åpner nøyaktig record/case. |

P0 — data corruption/false status: ingen bekreftet automatisk false-pass eller historikk-korrupsjon funnet. Regression-test bør bevare Candidate/NotAssessed/NotRun forskjellig fra Passed.  
P1 — accuracy, downstream observability og confirmed-semantikk.  
P2 — traceability, provider visibility, identity-definition, test-case quality, performance og version checks.  
P3 — UX-forbedringer og flere providers.

Ingen tiltak ble implementert. Eventuelle shared contracts/schema changes må godkjennes; ingen giant merged module anbefales.

## 11. Svar på revisjonsspørsmål

1. Motoren er nyttig og har god status-/identitetsdisiplin, men accuracy er **ikke verifisert**.
2. Ja, den kan oppdage meningsfulle guide-/pack-deklarerte reiser; recall er ukjent.
3. Provider-/formatgrenser kan gi miss; antall er ukjent.
4. Koden skiller BusinessFunctional og API/component; faktiske FP/FN er ikke målt.
5. Title-based merge er ikke indikert. Cross-pack duplisering er mulig, men ikke bevist feil uten produktdefinisjon.
6. Case er delvis forståelige, men rolle/data/steg/observasjon kan mangle.
7. Testere kan forberede og kjøre gjennom shared lifecycle; ikke alle business sluttresultater kan observeres.
8. Source identity/fingerprint og no-guess continuity finnes; generell V1→V2 er dokumentert, full E2E-continuity på HEAD ikke kjørt.
9. Counts beskriver discovery/preparation; ikke bestått execution. Manual og Critical E2E deler ikke run-modell.
10. Høyest verdi: uavhengige labels; downstream observers; confirmed-semantikk; finding→scenario→case→execution links; case-quality/provider coverage.

**Confirmed begrensninger:** downstream NotAssessed; independent accuracy labels mangler; D3 lenker finding, ikke automatisk canonical scenario/requirement.  
**Testdekning:** ingen tester kjørt på aktuell HEAD i denne audit; E2E-spesifikk cross-scope stability mangler bekreftelse.  
**Åpne produktvalg:** delt journey identity mellom packs/Critical E2E; definisjon av confirmed; minste observerbarhet før manual-ready.  
**Hypoteser, ikke defects:** konkrete FP/FN, faktiske cross-pack duplicates og current false-green.

## Akseptansekriterier for senere arbeid

1. Blindet, versjonert, faglig adjudikert labelsett dekker positive/negative business og technical tilfeller.
2. UI skiller source-confirmed, reviewer-confirmed, candidate, prepared, planned, executed, passed/failed/blocked/not verified uten implisitte overganger.
3. Hvert obligatorisk journey-checkpoint viser expected og observed evidence; mangler står NotAssessed.
4. Finding links beholder exact origin, source baseline og scope; scenario/requirement identity lenkes når tilgjengelig.
5. V1→V2 tester viser unchanged/changed/removed/new og gjør ikke gammel execution gyldig for ny baseline.
6. Storskala discovery beholder full server-side counts/filtering med lagdelte ytelsesmålinger.

## Begrensninger

Rapporten vurderer kode ved HEAD 6d145452, lokale source fixtures og dokumenterte tester på tidligere HEAD. Den kan ikke gi accuracy-score uten adjudikert fasit; aktuell HEADs tester og UI er ikke kjørt; ingen claim om at alle guide-scenarier er kjørbare. V4 forblir NO-GO som instruert.
