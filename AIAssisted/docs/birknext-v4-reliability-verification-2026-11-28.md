# BirkNext V4: pålitelighet, fullstendighet og verifikasjon (2026-11-28)

Status: **NO-GO**. Første V4-runde er gjennomført. Se avsnitt 9.

Alle resultater her er kjørt i denne runden. Ingen V3-resultater er brukt som bevis på nytt.

## 1. Git-utgangspunkt

- Gren `008-traceability-first`. V3-sjekkpunktet er committet (`a1bc34d3`, `3ffb5a92`, `5162674c`, `628a73cc`, `636e0561`), og arbeidstreet var rent ved start.
- Commit 1 og 2 er bygget hver for seg i en midlertidig worktree (backend og frontend uten feil). Worktreen er fjernet igjen.
- OpenSpec, normal App_Data og den normale M2LB-applikasjonen er ikke rørt. Ingenting er pushet.

## 2. Revisjon av datafullstendighet (vinduet på 2 000)

`TestScenarioDiscoveryEngine.Window` (`MaxCandidates` = 2000, spesifikasjon først) er den eneste avkuttingen av populasjonen i discovery-kjeden. Hver forbruker:

| Forbruker | Bruk | Funn | Status |
|---|---|---|---|
| Teknisk testoversikt, Finn og analyser | tall og drill-down | Fullstendig populasjon siden V3 (`focus=technical`) | PASS (V3) |
| `TechnicalCandidateSummary` (Teknisk testing) | fordeling per kilde og modul | Leste vinduet | **RETTET** (V4: teknisk populasjon) |
| `TechnicalTestingPlans` | tekniske testtilfeller | Klassifiserte mot vinduet | **RETTET** (V4) |
| Testoversikt, «Manuell E2E» | KPI-er og drill-down | **DEF-V4-01:** regnet ut fra vinduet, og ble i praksis ikke vist ved vanlig besøk, fordi Testoversikt leser arbeidsområdet uten discovery | **RETTET** (V4: `focus=manual-e2e`) |
| Testoversikt, øvrige KPI-er, oppfølging og diagrammer | server-oversikt (`project/overview`) | Bruker ikke kandidatvinduet | PASS (V12-reisene) |
| Testoversikt, «N forslag · M trenger avklaring» | totaler | Bruker `TotalCandidates` og `TotalNeedsClarification` (vinduet + `NotKept`) | PASS (eksakt) |
| Finn og forstå, scenarioliste | liste | Vinduet + søk på serveren utover vinduet; avkutting vises (`mtd-not-kept`) | Legitim UI-paginering |
| Finn og forstå, **telling av Manuell/Teknisk/Alle**, kortenes fordeling og **køtall** | tall | Regnes ut fra `_items`, altså vinduet (`S.QueueCounts`, `KindViewSwitch`, `KindCounts`) | **ÅPEN (FAIL på store importer)**. Se 2.1 |
| Legg til scenarioer i plan (`AddScenariosToPlan`) | liste og søk | Vinduet + søk utover; avkutting vises | Legitim UI-paginering |
| `TestPlanSuggestions` | liste | Vinduet + avkutting vises | Legitim UI-paginering |
| Testoversikt `Take(6)` / `Take(8)` / oppfølgingssider | visning | UI-grenser med «vis flere», sider eller lenke til alle | Legitim |

### 2.1 Gjenstår: tall i Finn og forstå på prosjektnivå

- Tallene i Finn og forstå bruker et filter med rundt 20 felt (`ScenarioBrowserPresentation.Apply`), og det finnes bare i frontend.
- Når vinduet er avkuttet (M2LB, hele prosjektet: 2 000 av 2 260), gjelder tallene bare de innlastede scenarioene. Siden sier at listen er avkuttet, men tallene i seg selv er ikke fullstendige.
- **Riktig rettelse:** flytte filteret og tellingen til `shared` og gi serveren et tellekall med samme filter (eksakte tall per kø og type), uten å laste alt inn i nettleseren. Det er ikke gjort i denne runden.
- Med valgt modul eller spesifikasjon er vinduet ikke avkuttet på M2LB.

## 3. E2E-telling: flyter er ikke scenarioer

`E2EFlows` (`shared/TestWorkClassification.cs`, `e2e-flows/1`) regner ut en logisk flyt ved lesing, ut fra stabil kildenøkkel og aldri ut fra tittel:
- Scenarioene i én testpakkereise (`journey:{pakke}:{reise}:{scenario}`) er én flyt.
- Et guidescenario, en deklarert reise, en dokumentert E2E-test eller et spesifikasjonsscenario er hver sin flyt.
- Ingen identitet lagres eller migreres.

| Mål | Hvor | Definisjon |
|---|---|---|
| A. Logiske E2E-flyter | `e2e-flows`, `m-e2e-flows` (ny) | Unike `E2EFlows.KeyOf` blant E2E-scenarioene (bekreftet eller kandidat). Detaljen sier hvor mange som har minst ett bekreftet scenario |
| B. E2E-kandidater (scenarioer) | `e2e-candidate`, `m-e2e-candidate` | Scenarioer med E2E-status Kandidat |
| C. Bekreftede E2E-scenarioer | `e2e-confirmed`, `m-e2e-confirmed` | Scenarioer med E2E-status Bekreftet (etiketten het tidligere «flyter») |
| D/E. Manuelle og tekniske utførelsesvarianter | Manuell E2E i Testoversikt og Teknisk testoversikt | Samme scenario kan finnes i begge (Begge). Tallene legges aldri sammen |
| F. Forberedte E2E-testtilfeller | `m-e2e-cases` | Testtilfeller hvis scenarioidentitet er et manuelt E2E-scenario |
| G. E2E i planer | (ikke eget tall) | IKKE VERIFISERT |
| H. Faktiske E2E-utførelser | (ikke eget tall) | IKKE VERIFISERT |

Målt på M2LB (avsnitt 4): 30 E2E-scenarioer (13 bekreftet, 17 kandidater) i **14 logiske flyter**. 4 av flytene har minst ett bekreftet scenario. Før V4 het tallet 13 «bekreftede E2E-flyter», men det var 13 scenarioer.

## 4. Testresultater (V4)

Alle kjøringene gikk gjennom minnevakten (én tung kjøring om gangen, bygging på én node). Laveste ledige minne var 5,2 GB, og ingen kjøring ble stoppet av vakten.

| Kjøring | Resultat | Varighet | Laveste ledige |
|---|---|---|---|
| Målrettet backend (populasjonsfiltre, revalidering) | 13/13 | 194 s | 5,2 GB |
| Målrettet frontend (Manuell E2E, teknisk oppsummering) | 5/5 (første forsøk: 1 test hadde utdatert mock, rettet) | 36 s | 7,5 GB |
| **Frontend, hele suiten** | **10 002/10 002** | 239 s | 6,3 GB |
| **Backend, hele suiten** (kjøring 1, byggemappe i scratchpad) | 7 619 bestått, 95 feilet, 67 hoppet over, av 7 781 | 19 min 19 s | ca. 8 GB |
| Backend: de 39 klassene med feil, på nytt (byggemappe i repotreet) | 773/783 (10 feilet) | 431 s | 5,7 GB |
| Backend: de siste 10 i en speilet worktree med standard `bin` | 10/10 | 239 s | 6,5 GB |
| Isolert: M2LB + TECH + B23 | 2/3 (TECH feilet på B12, se DEF-V4-02) | 9 min 58 s | – |
| Isolert: TECH alene | 1/1 | 95 s | 9,5 GB |

**Backend, de 95 feilene:**
- 88 var miljøfeil. Arkitekturtester leter etter kildekode og XSD-filer oppover fra byggemappen, og den lå i scratchpad (`DirectoryNotFound`, `SourceRoot()` null, `RuntimeSourceDetector`).
- 7 var tids- eller lastavhengige: 6 timeouts på HTTP-klienten eller «Unreachable», og ett tidspunkt for avbrudd i en ytelseskjøring (`Cancelled` i stedet for `Cancelling`).
- Alle 95 besto ved ny kjøring. Det finnes **ingen uforklarte feil**, men heller **ingen kjøring der hele backendsuiten gikk ren i én omgang**. Standard `bin` kan ikke brukes mens brukerens utviklingsinstans kjører fra den.
- Ustabile backendtester: `ApiReviewEngineTests.CI_DEF_3…`, `TopologyIntegrationTests.TheRealHost…`, `ProjectImportPipelineTests.DocumentsOnlyImport…`, `LocalTrustedExecutionTests.TheAuthenticatedPath…`, `IntegrationJourneyAuthorizationTests.MessageFlowConfigurationWrites…`, `IntegrationTemplateApplyGuardTests.ATrustedEnvironmentRecord…` og `PerformanceExecutionEvidenceTests.User_cancellation…`. Ingen av dem er rettet.

**Frontend:** de to ustabile bUnit-testene fra V3 feilet ikke i denne kjøringen. De er ikke rettet, og én grønn kjøring beviser ikke at de er stabile.

**Ekte M2LB (isolert, nytt import, SHA-256 `bbc3ec2b…1eea` kontrollert):**
- Lagrede kandidater: 2 260. Teknisk populasjon: 502. Manuell E2E-populasjon: **30** (`manual-e2e-population-v1`, ingen avkutting).
- Testoversikt «Manuell E2E» i nettleseren: logiske flyter 14, bekreftede scenarioer 13, kandidater 17 og testtilfeller 0. Alle er **like** fasiten, som er regnet ut i testen fra den lagrede populasjonen.
- Teknisk testoversikt: `e2e-flows` 14, `e2e-confirmed` 13, `e2e-candidate` 17, API 138 og GraphQL 319. Alle er like den lagrede klassifiseringen.
- **De 14 flytene:**
  - Testpakkereiser: Periodeavslutning (6 scenarioer, bekreftet), Rapportmottak (12 scenarioer, bekreftet og kandidat) og Utdanningsdata (1).
  - Guide: Gyldig rapport (bekreftet), Utdanningsendring (bekreftet) og Bufdata-fil (kandidat).
  - Dokumenterte tester: 8, alle kandidater.
  - 4 flyter har minst ett bekreftet scenario.
- De 30 E2E-scenarioene er Hybrid og vises derfor i både Manuell E2E og teknisk E2E. Tallene legges aldri sammen.
- Tidsbruk (samme som i V3): import 179 s, Finn og forstå 23 s, Teknisk testoversikt 13 s.

**DEF-V4-02 (ny, åpen):**
- TECH-B12 (import av v2 som ny versjon) feilet når reisen kjørte etter M2LB-importen i samme isolerte vert. Arbeidsområdet viste fortsatt v1-importen etter rundt 60 s.
- Alene består reisen, også i V3. Det er ikke avklart om dette er en produktfeil (bytte av arbeidsområde etter «ny versjon» når flere applikasjoner er importert, eller under last) eller en feil i testen. Det må undersøkes med Playwright-tracen (`tech-journeys-…-trace.zip`).

## 5. Ytelse

- Det er ikke gjort nye målinger eller endringer i V4. Grunnlinjen fra V3 (M2LB, kjøring 2) er import 182 s, Finn og forstå 23 s og Teknisk testoversikt 13 s.
- Flaskehalsene er kildeanalysen på serveren (129 s), 11,5 MB dokumentpakke som hentes flere ganger, 10 MB discovery-svar og tid i nettleseren (WASM).
- **Status:** ÅPEN. Ingen ytelsesrettelse er gjort, og målene på ≤ 3 s er ikke nådd.

## 6. B23

- Ingen endring. Mekanismen er bekreftet i V3: tre `popstate` per steg, men riktig sluttadresse, ingen ny lasting og ingen nye historikkinnslag.
- Det er ikke påvist noen feil brukeren kan se. Observasjonen er dokumentert.

## 7. Akseptansematrise

| Område | Status | Bevis |
|---|---|---|
| Fullstendige data: teknisk | PASS | V3 + V4 M2LB: populasjonen avstemt mot alle 2 260; 406/406 operasjoner (V3) |
| Fullstendige data: Manuell E2E | PASS | DEF-V4-01 rettet; `ManualTestingManualE2ETests`; M2LB i nettleseren |
| Fullstendige data: tall i Finn og forstå (prosjektnivå) | **FAIL** (åpen) | Avsnitt 2.1 |
| Riktig utvalg (S01–S04, nullstilling, ugyldig, applikasjonsbytte) | Delvis | V12 Testoversikt 44/44 (V3); teknisk: prosjekt og modul (TECH-B05–07, B11). Spesifikasjon, dokument og ugyldig utvalg i teknisk testing er IKKE VERIFISERT |
| Skille mellom manuell og teknisk | PASS | Populasjonsfiltre; Hybrid vises i begge og legges aldri sammen |
| E2E-klassifisering og flyttelling | PASS (lesemodell) | `E2EFlowCountingTests`; M2LB 14 flyter |
| KPI-beregninger | PASS for teknisk, Manuell E2E og Testoversikt | Tall = lagret klassifisering eller fasit |
| Eksakte drill-downs: testdata | PASS | TECH-B03/04/09 (identitetssett) |
| Eksakte drill-downs: M2LB | **IKKE VERIFISERT** | Bare tall og lagrede identiteter |
| Forberedelse av tekniske testtilfeller i nettleseren | IKKE VERIFISERT | Ingen reise |
| Utførelse per testtilfelle i nettleseren | IKKE VERIFISERT | Backend: IMP-15–20 (V3) |
| Kontinuitet ved ny import | PASS (alene) / **FAIL** (etter M2LB, DEF-V4-02) | TECH-B12 |
| Ytelse | **FAIL** (åpen) | 179/23/13 s; målet er ≤ 3 s |
| Hele backendsuiten | Ingen uforklarte feil; ingen ren kjøring i én omgang | Avsnitt 4 |
| Hele frontendsuiten | PASS | 10 002/10 002 |
| Nettleser-E2E, TECH-B01–B68 | Delvis | 12 steg av en plan på 68 |

## 8. Endrede filer (V4, ikke committet)

- **Produktkode:**
  - `backend/BirkNext.Api/Services/TestPlanning/TestScenarioDiscoveryEngine.cs`: `ManualE2EPopulation` og felles `Population`.
  - `backend/BirkNext.Api/Controllers/TestPlanSuggestionsController.cs`: `focus=manual-e2e`.
  - `shared/TestScenarioDiscoveryContracts.cs` (dokumentasjon) og `shared/TestWorkClassification.cs` (`E2EFlows`).
  - `frontend/BirkNext.Web/Services/TestPlanSuggestionsApiService.cs`: `ManualE2EDiscoveryAsync`.
  - `frontend/BirkNext.Web/Pages/ManualTesting.razor`: Manuell E2E fra den fullstendige populasjonen.
  - `frontend/BirkNext.Web/Services/TechnicalTestingDashboard.cs`: flyttall og nye etiketter.
  - `frontend/BirkNext.Web/Components/TechnicalCandidateSummary.razor` og `frontend/BirkNext.Web/Pages/TechnicalTestingPlans.razor`: teknisk populasjon.
- **Tester:**
  - `TechnicalDiscoveryWindowTests` (+1), `ManualTestingManualE2ETests` (ny), `E2EFlowCountingTests` (ny)
  - `TechnicalTestingSeparationTests` og `TechnicalCandidateSummaryTests` (oppdatert)
  - `M2lbTechnicalImportJourney` (flyter, Manuell E2E i nettleseren)
- **Dokumentasjon:** dette dokumentet.

## 9. GO/NO-GO

**NO-GO.** Se matrisen og de gjenstående punktene i avsnitt 2.1 og 5.


---

# V4 runde 2 (2026-11-28)

Status: **NO-GO** (se R2.9).

## R2.1 Utgangspunkt og sikkerhet
- V4-runde 1 er committet som sjekkpunkt (`b0dc9ff1`, `935d9496`, `9b55b1a5`, `3d46d20c`), og arbeidstreet var rent ved start.
- **Midlertidige testdatabaser:** skrivebeskyttet SELECT mot vedlikeholdsdatabasen `postgres` fant **0** `birknext_testrun_*`. Ingenting ble slettet av meg.
  - Testoppsettet sletter selv run-databaser med markøren `birknext-test-run`, når eierprosessen er borte og ingen er koblet til. Databaser uten markøren røres aldri.
  - Den normale BirkNext-databasen ble ikke åpnet.

## R2.2 Tallene i Finn og forstå på prosjektnivå: RETTET
- **Én motor:**
  - `ScenarioBrowserPresentation.cs` (filter `Apply`, beriking `Enrich`, telling `CountsOf`) og avhengighetene `ScenarioWorkspacePresentation.cs`, `TechnicalCoveragePresentation.cs` og `DeveloperTestCoveragePresentation.cs` lenkes nå inn i `BirkNext.Api.csproj`.
  - Serveren kjører **samme kildefil** som siden, så det finnes ikke to filtermotorer.
  - UI-hjelpere som trenger saksredigereren (`CaseHref`, `RelationLabel`/`SuggestionLabel`, `Suggested`, `Objectives`) er flyttet til `ScenarioWorkspacePresentation.Objectives.cs`, som bare kompileres i nettleseren. Oppførselen er uendret.
- **`POST discover/counts`:**
  - Tellingen går over **alle** lagrede kandidater i nøyaktig det discovery-resultatet siden viser, med sidens filter og berikingsverdier. Berikingen omfatter valg av Manuell/Teknisk/Begge og scenariotype, kravtekster, status for brukerhistorier og testkoblinger.
  - Svaret inneholder bare tall, aldri kandidater.
  - Et annet discovery-resultat enn sidens avvises med 409, slik at tall fra en annen kildeversjon aldri vises.
- **Siden:**
  - Når vinduet er avkuttet (`NotKept > 0`), kommer alle tallene fra serveren: «Viser N av M», skjulte tekniske, køer, «Alle scenarioer», Manuell/Teknisk/Alle og kortene for brukerhistoriene.
  - Listen er fortsatt en side av vinduet pluss søk på serveren (legitim sidedeling).
  - Merknaden sier «Tallene gjelder hele utvalget» (`data-counts="complete"`). Feiler kallet, sier den at tallene bare gjelder de innlastede scenarioene (`partial`).
- **Tester:**
  - `V4_R2_project_counts_cover_the_complete_population_beyond_the_page_window`, gjennom hele kjeden mot PostgreSQL med **2 300** akseptansescenarioer:
    - Fasit er størrelsene på historiene i testdataene, og den siste historien ligger helt utenfor vinduet.
    - Testen sjekker at filteret virker før sidedeling.
    - Den sjekker paritet med sidemotoren over alle kandidatene, at vinduets egne tall er mindre, og at et annet discovery-resultat gir 409.
  - `DiscoverCompleteCountsTests` (3 tester): køer og «av 2507» fra serveren, ny forespørsel ved nytt filter, og merkingen «partial» når kallet feiler.
- **Ikke gjort:**
  - Paritetsmatrise per filterfelt mot uavhengig fasit med mer enn 2 000 poster (20 felt × S01–S04).
  - Antallet i gruppevisningen (`mtd-plan-summary`) regnes fortsatt ut fra innlastede rader.

## R2.3 DEF-V4-02: RETTET (rotårsak bekreftet i kode og nettleser)
- **Rotårsak:**
  - Etter en import kjører `ProjectImportActivation.SettleDocuments`. Den flytter gjeldende import til det `ApplicationContexts.DocumentImport` kaller applikasjonens primære dokumenter.
  - `PrimaryOf` falt uten ankernavn tilbake til den **eldste** primære pakken. To importer av samme pakke («Ny versjon av eksisterende applikasjon») ble da behandlet som to applikasjoner, og v1 vant.
  - Når kildeoppsettet hadde rukket å klassifisere det nye øyeblikksbildet, ble arbeidsområdet derfor byttet tilbake til v1 rett etter importen.
  - Hadde klassifiseringen ikke rukket å bli ferdig, var v2 «NotClassified» og ble beholdt. Det forklarer hvorfor feilen avhang av tidspunkt og rekkefølge.
  - Tracen viser: commit fullført (`baselineSelected: true`), autolagring OK, ingen melding om beholdt valg, men Finn og forstå brukte v1-nøkkelen.
- **Rettelse:** versjoner av samme pakke (samme visningsnavn) representeres av den nyeste importen. Valget mellom ulike pakker er uendret.
- **Tester:** `ApplicationContextsTests.DEF_V4_02_*` (2 tester, med og uten klassifisert ny versjon, og uendret regel for ulike pakker).
- **Nettleser** (`VersionSwitchingJourneys`, kjørt **etter M2LB i samme vert**). Fasiten er `import:import-` + SHA-256[..16] av arkivbytene testen selv bygget, og den sammenlignes med nøkkelen i nettleserens API-kall, lest to ganger med 5 s mellomrom:

| VSW | Resultat |
|---|---|
| 01: v1 → v2 | PASS |
| 07: ny lasting | PASS |
| 02: annen applikasjon | PASS |
| 02/05/06: tilbake etter Teknisk og Manuell testing | PASS |
| 12: Teknisk testoversikt spør etter v2s populasjon | PASS |
| 08: v2 → v1 → v2 | PASS |
| 03: hele reisen etter M2LB-import | PASS |
| 04 ulagret UI-tilstand, 09 raske gjentatte valg | IKKE LAGET |
| 10 metodevalg, 11 planer og testtilfeller | Dekket av TECH-B12 og IMP-15–20, ikke av VSW |

- TECH-B12 sjekker nå den eksakte nøkkelen for v2 og består etter M2LB.
- **Testhjelper rettet:** `ImportArchiveAsync` venter nå til applikasjonsvalget er vist. Etter M2LB kom valget etter at hjelperen hadde sett etter det, og «Import project» forble deaktivert.

## R2.4 Isolert nettleser (samme vert, rekkefølgen som avdekket DEF-V4-02)
- B23, M2LB, TECH-B01–B12 og VSW: **4/4 PASS** (17 min 27 s).
- Første forsøk feilet på testhjelperen (R2.3) og ble ikke regnet som bestått.
- M2LB-tider: import 532 s (forrige kjøring 179 s), Finn og forstå 24,6 s og Teknisk testoversikt 14,9 s. Tidsbruken varierer mye.

## R2.5 Stabilitet i backendtestene: rettet i testkode
- `Infrastructure/SourceTree` finner nå repoet oppover fra byggemappen, og ellers fra kildefilens kompileringssti (`[CallerFilePath]`).
- `SourceTree.SearchStart` erstatter `AppContext.BaseDirectory` i 31 testfiler der den bare ble brukt til å finne kildekode (relative `..`-stier og løkker som leter oppover). Linjeskiftene er beholdt.
- Ikke endret med vilje: `TestAppDataIsolation` (beskytter App_Data) og `RuntimeSourceDetectorTests` (tester selve byggemappen).
- Koblingsmappen fra runde 1 er fjernet.
- Resultatet av én hel kjøring står i R2.6.

## R2.6 Regresjon
- **Backend, hele suiten, første kjøring** (byggemappe i scratchpad, ingen koblingsmappe), etter stiomleggingen: 7 695 bestått, **20 feilet**, 68 hoppet over, av 7 783 (22 min 11 s). I runde 1 var det 95 feil.
  - **11 stifeil** i arkitekturtester med et mønster omskrivingen ikke fanget (`var root = AppContext.BaseDirectory`, pluss `RuntimeSourceDetectorTests`). Rettet etterpå: de 10 klassene gir 165/165 fra scratchpad-bygg uten koblingsmappe.
  - **9 tidsavbrudd under last:** HTTP-klienten i testverten bruker over 100 s, i tillegg til én NullRef etter 3,5 min (CriticalE2E, ApiReview CI_DEF_3, PerformanceRequestResponse, TargetEnvironmentContinuationClosure, SourceUploadPipeline, AltinnTestingAuthorization, TopologyIntegration, SkoleNaervaerLocalOneClick, LocalDeploymentBoundary, LocalSessionSecurity). Alene: **14/14 PASS på 9 s**.
  - Disse feiler bare under last eller i bestemt rekkefølge i hele suiten. Årsaken er **ikke funnet**, og de er **ikke rettet**.
- Hele suiten er **ikke** kjørt grønt i én omgang. Frontendsuiten er ikke kjørt på nytt etter runde 2-endringene, bare målrettede deler (494 + 196 + 3).

## R2.7 Ikke gjort i runde 2
- **M2LB, eksakte identiteter i drill-down i nettleseren:** KPI → klikk → alle sider → identitetssett, for Manuell E2E, teknisk E2E, GraphQL, REST, integrasjon og køer. **IKKE VERIFISERT.** Bare tall og lagrede identiteter er sjekket.
- **TECH-B13–B68:** spesifikasjons- og dokumentutvalg, ugyldig utvalg, E2E på tvers av moduler, tekniske testtilfeller (opprette, redigere, revisjon, hemmeligheter), planer, utførelse, Begge-synlighet og duplikate ID-er. **Ikke laget.**
- **VSW-04 og VSW-09:** ikke laget.
- **Ytelse:** ingen endringer. Mål på ≤ 3 s er ikke nådd.
- **De 7 tidsavhengige backendtestene og de to ustabile bUnit-testene:** ikke rettet.

## R2.8 Endrede filer (runde 2, ikke committet)
- **Produktkode:**
  - `ScenarioBrowserPresentation.cs` (felles motor)
  - `ScenarioWorkspacePresentation.cs` og ny `ScenarioWorkspacePresentation.Objectives.cs`
  - `ManualTestingDiscover.razor`, `TestPlanSuggestionsApiService.cs`, `TestPlanSuggestionsController.cs` (`discover/counts`)
  - `BirkNext.Api.csproj` (lenker)
  - `ApplicationContexts.cs` (DEF-V4-02)
- **Tester:**
  - `SourceDrivenPlanningTests.CompleteCounts.cs`, `DiscoverCompleteCountsTests.cs`, `ApplicationContextsTests.cs`
  - `VersionSwitchingJourneys.cs`, `TechnicalTestingBrowserJourneys.cs`, `TestOverviewBrowserSession.cs`
  - `Infrastructure/SourceTree.cs` og 31 testfiler (stier)
- **Dokumentasjon:** dette avsnittet.

## R2.9 GO/NO-GO
**NO-GO.**
- Datagrunnlaget i Finn og forstå og DEF-V4-02 er rettet og verifisert.
- Disse står fortsatt åpne: identitetsavstemming i drill-down på M2LB, nettleserdekning av teknisk testing (TECH-B13+), ytelse og tidsavhengige tester.
