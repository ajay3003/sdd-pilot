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

---

# V4 Round 3 (2026-11-28 – 2026-11-29): exact drill-down identities

Status: **NO-GO** (see R3.10). From this round on, the report is written in English at the user's request.

## R3.1 Interruption and recovery
- The PC restarted at 00:44 on 2026-11-29 while Round 3 was running. Windows System log: event **1074**, `MoUsoCoreWorker.exe` (Windows Update), *"Operating system: update package (planned)"*, reason code 0x80020010, followed by 109 / 13 / 12 (clean reboot). There is **no** Kernel-Power 41, 6008 or BugCheck 1001. Free memory was about 7.4 GB at the restart.
- The test run that was going at the time (`r3-m2lb4`) was interrupted without any evidence and is **not** counted.
- Nothing was lost. Round 2 was committed, and the 6 Round 3 files were intact and uncommitted. The PostgreSQL container recovered from the unclean stop by itself (WAL redo, end-of-recovery checkpoint).
- **Correction to the recovery audit:** the Round 2 commits were not pushed by a Claude session. Neither session's log contains a `git push`. Both remotes (`ado`, then `origin`) were updated about 30–50 s after each commit, which matches the user's manual `git push -u ado …` / `git push -u origin …` habit. The same happened after the Round 3 commits (01:27:01 / 01:27:15). Claude has not pushed.

## R3.2 Round 2 checkpoint commits
| Commit | Change |
|---|---|
| `d6b59966` | `fix(discover)`: complete project-wide counts using shared server-side filtering |
| `05cf509e` | `fix(import)`: keep newest package version current (DEF-V4-02) |
| `f0c4977b` | `test(browser)`: verify version switching and import selection |
| `040f9797` | `test(backend)`: resolve source paths across build locations |
| `3a794e7b` | `docs(v4)`: record Round 2 verification and remaining gaps |

## R3.3 Test environment isolation (verified before every run)
- **PostgreSQL:** `birknext-studio-local_postgres_1` (postgres:16, compose project `birknext-studio-local`, volume `birknext-studio-local_postgres_data`, port 5432). This was the container running for all Round 2/3 runs (started 2026-11-27 17:27). `aiassisted_postgres_1` uses the same port and was **not** started.
- **Effective connection:** `ConnectionStrings__Default` is not set at Process, User or Machine level. The tests therefore use `localhost:5432`, the development server, but only its maintenance database `postgres` and their own `birknext_testrun_<12 hex>`.
  - Each run's database has the comment `birknext-test-run pid=… started=…`.
  - `DatabaseConnection.TestDatabaseGuard` refuses every other database, including the user's `birknext`.
  - The run database is dropped at exit.
  - Stale run databases are dropped by the next run only when they have the marker, their owner process is gone and they have no connections.
- **Leftover from the interruption:** `birknext_testrun_88e25b664253`, comment `pid=38952 started=2026-11-28T23:19:02Z`, which matches the interrupted run's temp folder `38952-db790…`. It had 0 connections and its PID was gone after the reboot. The next test run's marker-based cleanup dropped it. Afterwards **0** `birknext_testrun_*` databases were left.
  - The user database `birknext` was not opened.
  - Several hundred older temporary databases of other suites (`birknext_adox_*`, `birknext_tps_*`, …) were found and **not touched**.
- **App_Data:** each test process gets a fresh folder under `%TEMP%\birknext-test-content` (see R3.4). The interrupted run's folder `38952-db790…` was left in place.
- **Build:** the isolated artifacts folder in the scratchpad is used, never the API/Web `bin`. No BirkNext development instance was running.

## R3.4 Test App_Data isolation: fail-closed (`88284c13`)
- **Finding:** when neither `MvcTestingAppManifest.json` nor a walk up from the binaries found the API project, `TestAppDataIsolation` **returned silently**. No redirect was set, so a host could have written to the developer's real `App_Data`.
- **Change (test code only):**
  - The API folder is resolved from three independent sources: the manifest, the walk-up, and `[CallerFilePath]`.
  - The run **stops** with the reason (`TestAppDataIsolation.Unavailable`) when:
    - no source resolves;
    - two sources disagree;
    - a candidate folder has no `BirkNext.Api.csproj`;
    - the redirect target is inside the API project, outside temp, or already exists.
- **Verified:** `TestAppDataIsolation|TestIsolationTests|TestPostgresGuard` **35/35** (run `r3r-iso`, 20 s, build output outside the repository).

## R3.5 Root cause of the Manual E2E timeout, and fix (`e41e93d8`)
- **Symptom:** runs `r3-m2lb` to `r3-m2lb3` each failed after 21–27 min. The cause was `Timeout 180000ms exceeded` waiting for `[data-testid=mto-e2e-figure][data-key=m-e2e-flows]`.
- **Evidence:**
  - The failure screenshot shows Testoversikt on module **SkoleService**, although Teknisk testoversikt had just reported «Hele prosjektet» after clearing the module.
  - In SkoleService every manual E2E figure is 0, so the band is deliberately **not rendered** (`ManualTesting.razor`: the band is shown only when `_manualE2E` is loaded and some figure is > 0).
  - `_manualE2E` loads in the same round as the overview, so once `mto-loading` is gone, waiting longer changes nothing.
  - **Not** the cause: the selector, a missing discovery request, a slow backend, or initialisation.
- **Root cause:** `SpecificationScopePicker.ApplyAsync` shows the new choice (`_busy = false`) **before** `IWorkspaceAutoSaveService.FlushAsync()` has saved it. This is by design, because the save took seconds on a large workspace.
  - There was no signal for that window.
  - The test reloaded (`GotoAsync`) right after the page showed the clear. The save had not finished, so the reload restored SkoleService.
  - The same applies to a tester who reloads or closes the tab in that window: the choice silently reverts.
- **Fix (product):**
  - The picker carries `data-saving="true"` / `aria-busy="true"` from the change until the save has finished or failed.
  - It shows «Lagrer valget …» once the new choice is displayed.
  - A failed save ends the saving state and shows the existing warning.
- **Tests:**
  - bUnit: `A_change_is_marked_as_saving_until_the_workspace_save_has_finished` (held until the flush completes, cleared afterwards) and `A_failed_save_ends_the_saving_state_and_says_the_choice_is_not_kept`. `SpecificationScopePickerTests` **18/18**.
  - bUnit suites for every page that renders the picker (`ManualTesting`, `ManualTestingDiscover`, `TechnicalDashboard`/`TechnicalTesting`, `TestPlanSuggestions`, filter `ManualTesting|Discover|TechnicalTesting|TechnicalDashboard|TestPlanSuggestions|SpecificationScopePicker`): **837/839** from the isolated build, plus **2/2** for the remaining two from a repository-depth build, so **839/839**.
    - The 2 tests fail only from a build output outside the repository. They read `manual-testing.css` via `AppContext.BaseDirectory/../../../..`. This affects about 40 frontend test files, is not related to Round 3, and is not fixed.
  - Browser helper `WaitForScopeSavedAsync`: `ssp-busy` gone **and** no `[data-testid=ssp][data-saving=true]`. It replaces every fixed sleep in the scope journeys. `WaitForFiguresAsync` also waits for the saved state.
  - The bUnit tests prove the component's state machine. Asynchronous scope transitions in a real browser are verified separately in R3.6 and R3.8.

## R3.6 Scope persistence in the browser (`ScopePersistenceJourneys`, isolated fixture)
Run `r3r-scope2`: **PASS** (1/1, 42 s, exit 0). Each step ends with an explicit saved-state wait, then a reload or a page change.

| Step | Shown after reload / navigation |
|---|---|
| Testoversikt: choose Ordering | `Eridanus/Ordering — 1 spesifikasjon` |
| Testoversikt: clear | `Alle moduler` |
| Technical: choose Ordering | `Modul Eridanus/Ordering` |
| Technical: clear | `Hele prosjektet` |
| Testoversikt after the technical clear | `Alle moduler` |
| Technical: module + pack 001-orders (its only document) | `Dokument Eridanus/Ordering/specs/001-orders/spec.md` |
| Technical: clear module after a document | `Hele prosjektet` |
| Testoversikt after that clear | `Alle moduler`, no specification |

- **Earlier fixed-sleep version:** with explicit waits, the module + pack step first returned `Modul Eridanus/Ordering`. The test chose the pack while the module change was still being applied, and the picker disables its dropdowns in that state.
  - The old 5 s sleep had hidden that race.
  - The pack is now chosen after the module is saved, and the document scope is **asserted** across reload.
  - This was a test race, not a product defect.
- **Specification (pack) level on its own:** **NOT VERIFIED.** In both the fixture and M2LB, choosing the pack selects its only document, so only document level is reached. A pack with several documents and contracts is not available.

## R3.7 KPI inventory and independent oracle
| KPI | Page | Count definition | Destination |
|---|---|---|---|
| `e2e-flows` | Teknisk testoversikt | distinct `E2EFlows.KeyOf` of confirmed and candidate E2E scenarios in scope | Finn og analyser `?work=e2e-flows`, every scenario of those flows |
| `e2e-confirmed` / `e2e-candidate` | same | scenarios by E2E status | `?work=…` |
| `api` / `graphql` | same | contract operations | `?work=api` / `?work=graphql` |
| `integration` | same | category TechnicalIntegration | `?work=integration` |
| `m-e2e-flows` / `-confirmed` / `-candidate` / `-missing` | Testoversikt | complete manual E2E population: flows, scenarios by status, scenarios without a case | Finn og forstå (identity selection) |
| `m-e2e-cases` / `-ready` / `-source`, case-state KPIs, `automated`/`clarify`/`deviation` | both | cases / states | 0 on a fresh M2LB import, nothing to open |

- **REST/API vs GraphQL:** the candidate's own contract file (`.graphql`/`.graphqls`/`.gql` = GraphQL, otherwise REST/API). Neither the classifier nor the dashboard is used.
- **Scope membership:** evidence file paths. Module = first folder, pack = `{module}/specs/{pack}/`, document = the exact file.
- **E2E and integration:** the domain rule (`TestWorkClassifier` → `E2ERules`) applied per stored candidate, never the dashboard aggregation or the destination list. This is the weakest part of the oracle: it shares the rule with production, so it proves aggregation, scope and navigation, not the rule itself.
- **Identity:** `SourceIdentity`. Finn og forstå rows are mapped from candidate id to identity. Titles are never used.
- **Effective scope:** the oracle follows the scope the page states it applies (`data-scope`), and both values are recorded.
- **Destination:** every page is collected (`twl-more` / «vis flere» until exhausted, all groups expanded). Equal counts with different identities fail.

## R3.8 Real M2LB drill-down results (run `r3r-m2lb`)
- **Command** (run from `AIAssisted`, isolated artifacts built from `e41e93d8` + the drill-down test):
  `scripts\run-testoverview-browser-verification.ps1 -NoBuild -ArtifactsPath <scratchpad>\art -ResultsPath <scratchpad>\results-r3r-m2lb -Filter FullyQualifiedName~M2lbTechnicalImportJourney -M2lbArchive "M2LB (9).zip"`
- **Result:** **PASS**.
  - TRX `total=1 executed=1 passed=1 failed=0`, test duration 9 min 38 s, process tree 594 s.
  - `m2lb-drilldowns.json`: **28/28 rows pass, 0 failures, 0 diagnostics**.
  - One source baseline for every figure: discovery snapshot `3a4cc925-4438-47b7-8725-bcfd7368d7f9`.

| Scope (page says) | KPI | Shown | Expected identities | Actual (all pages) | Missing / extra |
|---|---|---|---|---|---|
| S01 «Hele prosjektet» | e2e-flows | 14 | 14 flows / 30 scenarios | 30 (2 pages) | 0 / 0 |
| S01 | e2e-confirmed | 13 | 13 | 13 (1 page) | 0 / 0 |
| S01 | e2e-candidate | 17 | 17 | 17 (1 page) | 0 / 0 |
| S01 | api (REST) | 138 | 138 | 138 (6 pages) | 0 / 0 |
| S01 | graphql | 319 | 319 | 319 (13 pages) | 0 / 0 |
| S01 | integration | 0 | 0 | — | — |
| S02 «Modul SkoleService» | api | 47 | 47 | 47 (2 pages) | 0 / 0 |
| S02 | graphql | 18 | 18 | 18 (1 page) | 0 / 0 |
| S02 | e2e-flows / confirmed / candidate / integration | 0 | 0 | — | — |
| S03 (pack 001-skoleservice → its only document) | all six | 0 | 0 | — | — |
| S04 «Dokument SkoleService/specs/001-skoleservice/spec.md» | all six | 0 | 0 | — | — |
| Testoversikt, «Alle moduler» | m-e2e-flows | 14 flows | 30 scenarios | 30 (banner «30 av 30») | 0 / 0 |
| Testoversikt | m-e2e-confirmed | 13 | 13 | 13 («13 av 13») | 0 / 0 |
| Testoversikt | m-e2e-candidate | 17 | 17 | 17 («17 av 17») | 0 / 0 |
| Testoversikt | m-e2e-missing | 30 | 30 | 30 («30 av 30») | 0 / 0 |

- **Back navigation:** after each of the 7 drill-downs the dashboard showed the same figure again (`backValue` = shown).
- **Shared scope:** after the saved technical clear, Teknisk testoversikt showed «Hele prosjektet» and Testoversikt opened on «Alle moduler». This is the browser-level proof of R3.5. Finn og forstå never reported missing scenarios in the selection.
- **Weak evidence:** S03 and S04 compare 0 with 0. No contract lies in `spec.md`, and the E2E flows have no module paths (R3.9). They prove that the scope does not broaden, not that non-empty identities match at those levels.
- **Console errors and manual-e2e responses:** recorded in a **second, independent run** (`r3r-m2lb2`, the same build plus evidence capture; fresh import and fresh run database). It was **PASS** again: TRX `total=1 executed=1 passed=1 failed=0`, **28/28** rows with identical identity sets, 0 failures, 0 diagnostics.
  - **Browser console errors: 0** over the whole technical and Testoversikt part.
  - The manual E2E population was requested 4 times (one `200`, three `304`). Every request named discovery snapshot `8811f4f3-…`, the same baseline as every technical figure of that run, so manual and technical figures come from one source version.
  - The shared scope note was again «Alle moduler» after the saved technical clear.
- **Runtime and memory:**
  - Run 1 took 9 min 38 s and run 2 took 26 min 30 s (the M2LB import time varies widely, as in R2.4).
  - Peak process tree was 3.9 GB, minimum free physical memory 10.75 GB, and the memory guard never stopped a run.
  - Heavy jobs ran one at a time.

## R3.9 Observations (open)
- **E2E module attribution:** in module scope every E2E figure is 0. The flows come from test-pack journeys and the system guide, whose evidence names no file path. Whether journey-based E2E should be attributed to the modules it crosses is an **open product question**. Cross-module E2E membership is not verified.
- **Pre-existing test fragility:** about 40 frontend test files resolve source files via `AppContext.BaseDirectory/../../../..` and fail from a build output outside the repository (R3.5). Not fixed.

## R3.10 GO/NO-GO
**NO-GO** for V4 as a whole. Round 3 is committed as a development checkpoint.
- **Verified in Round 3:**
  - fail-closed App_Data isolation;
  - the stale-scope defect, fixed with tests;
  - scope persistence for project, module and document;
  - exact M2LB drill-down identities for every actionable technical KPI in S01–S04 and the Testoversikt manual E2E figures.
- **Still open:**
  - TECH-B13–B68 (technical cases, plans, execution, Begge visibility, duplicate IDs);
  - the filter parity matrix with more than 2,000 records;
  - specification (pack) level with several documents;
  - cross-module E2E attribution;
  - VSW-04/09;
  - the load-dependent backend timeouts and flaky bUnit tests;
  - the out-of-repository path fragility in frontend tests;
  - performance (≤ 3 s target not met).

## R3.11 Round 3 commits (local; the remote is updated only by the user)
| Commit | Change |
|---|---|
| `88284c13` | `test(isolation)`: fail closed when test App_Data isolation cannot be proven |
| `e41e93d8` | `fix(scope)`: mark scope choices as saving until the workspace save finishes |
| `5b36d91d` | `test(browser)`: M2LB KPI drill-down identity verification (checkpoint, committed before its run completed) |
| next | `test(browser)`: record console errors and manual E2E requests in the drill-down evidence |
| next | `docs(v4)`: this Round 3 section |


---

# Round 4 (2026-11-29): technical testing workflow, multi-document scope, scope-save hardening

Baseline: HEAD `72faadcb` (Round 3), clean working tree. Isolation as in R3.3: each browser run used its own `birknext_testrun_*` database and temporary App_Data, dedicated loopback ports, and only `birknext-studio-local_postgres_1`. Every heavy run was started alone under the memory guard; free memory never went below 4.09 GB (that low point came from other processes on the machine during a frontend build; browser runs stayed above 9.8 GB). Nothing in this round is committed (see R4.9).

## R4.1 Scope persistence hardening (`ScopePersistenceJourneys`, H1–H7)

The question: what happens when the tester closes or reloads the browser before the scope choice is saved? The journey holds the workspace save requests in the browser (Playwright route), so the server has not confirmed the choice.

| Step | What was checked | Result |
|---|---|---|
| H1 | Choice made, save held for 6 s: the picker says «Lagrer valget …», workspace reports unsaved | PASS (after fix 2) |
| H2 | Reload during the held save: browser asks before leaving; tester stays; picker still saving; save released → kept after reload | PASS |
| H3 | Reload during the held save, leave confirmed, save aborted: page shows the server-confirmed module, not the unsaved one | PASS |
| H4 | Two rapid choices: the last one is kept after reload | PASS |
| H5 | Save fails (503): saving state ends, warning «… forsvinner ved ny innlasting» shown, workspace stays unsaved | PASS (after fix 2) |
| H6 | In-app navigation after the failure saves the unsaved choice; kept after reload | PASS |
| H7 | Tab CLOSED during the held save, leave confirmed; reopened in a new tab: shows exactly the module the server holds | PASS |

In H7 the server held the new choice (Chromium resumes a request paused by interception when its page closes), and the reopened app matched the server. The invariant verified is "the reopened app shows what the server holds", not "the request never arrives".

Final run `r4-scope7`: TRX 1/1 PASS, 3 m 3 s. The existing `beforeunload` guard (`birknextSaveGuard`) already asks before a close or reload while changes are unsaved; no new blocking mechanism was added, and nothing blocks the user indefinitely.

**Defects found and fixed (bUnit regression tests added):**
1. **Saving state ended too early with rapid choices.** The dropdowns are enabled again while a save is pending; the first save's completion cleared «Lagrer valget …» while the second was still unsaved. Fix: the saving state is counted. Test `A_second_choice_during_a_pending_save_stays_marked_as_saving_until_its_own_save_has_finished` fails on the old code (verified) and passes on the new.
2. **Saving state lost when the picker is re-created.** Testoversikt re-creates its picker when the workspace projection changes, and the scope choice itself causes that change. The new picker showed «saved» while the old one's save was still held (H1 failed: `data-saving=false` for 6 s while the request was held), and a failed save's warning was lost the same way (H5). Fix: the pending saves and the warning live in a session-scoped `ScopeSaveTracker`, not in the component. Test `A_picker_created_while_a_choice_is_still_being_saved_shows_that_save_until_it_has_finished`.

Picker bUnit: 21/21.

## R4.2 Multi-document specification scope (`TechnicalWorkflowJourneys`, fixture «Lyra»)

New deterministic fixture `TechnicalWorkflowFixture`: module Orders with specification 001-checkout holding two documents (D1 `spec.md`, D2 `payments.md`) with different scenarios and a REST contract inside the specification folder; 002-returns with a GraphQL schema; module Billing with a module-level REST contract; the same scenario text (LYR-DUP) in D1 and D2. Six scenarios are marked «Teknisk» through the story-grouping API (Finn og forstå's supported call); they form the «Valg avviker fra forslag» (deviation) figure. Every figure and drill-down is compared with the fixture oracle as exact identity sets (missing/extra), never counts alone.

| Id | Scope (as the dashboard names it) | Deviation | REST | GraphQL | Drill-down identities | Result |
|---|---|---|---|---|---|---|
| B16 | Hele prosjektet | 6 | 3 | 2 | 0 missing / 0 extra | PASS |
| B18 | Modul Lyra/Orders | 5 | 2 | 2 | 0 / 0 | PASS |
| B19 | Choosing 001-checkout selects its `spec.md` → Dokument D1 | 2 | 0 | 0 | 0 / 0 | PASS |
| B20 | Dokument D2 | 2 | 0 | 0 | 0 / 0 | PASS |
| B21 | Reload keeps D2 | 2 | 0 | 0 | – | PASS |
| B22 | «Alle dokumenter» → Spesifikasjon 001-checkout (D1 + D2 + its contract) | 4 | 2 | 0 | 0 / 0 | PASS |
| B23 | Dokument D1 | 2 | 0 | 0 | 0 / 0 | PASS |
| B24 | Clear document → back to D1 + D2 | 4 | 2 | 0 | – | PASS |
| B25 | Clear specification → all Orders specifications | 5 | 2 | 2 | – | PASS |
| B17 | Duplicate display identifier: LYR-DUP in D1 and D2 = same title, two identities | – | – | – | both present | PASS |
| B26 | Invalid document/specification combination | – | – | – | – | N/A in the browser (the picker cannot produce one); unit test added: a document outside the chosen specification gives an empty scope, never a broader one |

This closes the Round 3 gap "specification level with several documents NOT VERIFIED".

## R4.3 Technical workflow: find → prepare → plan → execute → re-import

Final run `r4-wf9` (5 m 55 s). 60 recorded rows: **45 PASS, 4 FAIL, 7 NOT VERIFIED, 4 N/A**. Evidence: `tech-workflow.json` (test id, action, expected, actual, identities, scope, result) plus trace and screenshot on failure.

| Area | Ids | Result |
|---|---|---|
| Find: every declared scenario of 4 documents discovered; every REST/GraphQL operation exactly one candidate | B13, B14 | PASS |
| Finn og analyser: list total = figure; source evidence names the contract file; rule explanation present; back returns to the same figure; 0-figures not clickable | B27–B30 | PASS |
| Prepare (browser, plan editor): plan from 5 scenarios across 4 documents; REST case: Teknisk + REST template + 7 fields saved; values and template kept after reload; edit → new revision and history entry | B35–B38 | PASS |
| Secret-like input: warning in the editor, save refused, and the server refuses the same save through the API (`secret-value`); stored value unchanged | B39 | PASS |
| GraphQL, integration and technical E2E templates stored per case (incl. test-data prerequisite); manual-only case has no technical section and saves as Manuell | B40, B41 | PASS |
| Each case keeps its scenario identity and document (5/5) | B42 | PASS |
| Plans: Teknisk testoversikt → Testplaner shows exactly the technical cases; adding to the EXISTING plan creates no second plan; membership survives reload; plan spans 4 documents and 2 modules; one shared plan | B43–B46 | PASS |
| Execute (browser): Passed / Failed / Blocked recorded; secret in the actual result refused (case stays not run); history holds status, environment, actual result, evidence, defect, executor, timestamp and plan revision; kept after reload; others stay «ikke kjørt»; plan summary «1 bestått · 1 feilet · 1 blokkert · 3 ikke kjørt»; dashboard prepared 5 / executed 3 / passed 1 / failed 1 / blocked 1; automated 0 never counted as executed | B47–B53 | PASS |
| «Feilet» opens exactly the failed case in the plan; back returns to the dashboard with the same figures | B54 | PASS |
| Import V2 as a new version: exactly V2 shown; 6/6 Teknisk choices carried by source identity; same plan and 6 cases, no duplicate; technical details unchanged; execution history unchanged (same event ids); the changed scenario's case marked «Changed»; dashboard figures unchanged; D2 identities unchanged | B55–B62 | PASS |

Regression: TECH-B01–B12 (`TechnicalTestingBrowserJourneys`) re-run on the changed code: TRX 1/1 PASS.

## R4.4 Defects found in Round 4

| Id | Defect | Status |
|---|---|---|
| DEF-V4-R4-01 | Picker saving state ended early with rapid choices | **Fixed** (R4.1), regression test |
| DEF-V4-R4-02 | Picker saving state and failure warning lost when the picker is re-created | **Fixed** (R4.1), regression test |
| DEF-V4-R4-03 | A plan's recorded scenario results («occ:» rows in `manual_test_runs`) were read as manual runs: the plan page's run list got a bogus run, and in the browser the request failed without CORS headers (TECH-B67, 2 runs in a row). `DefectsAsync`, the traceability read and get-by-id read the same rows. | **Fixed**: every run read in `ManualTestRunService` skips scenario-result rows. Regression test `Recorded_scenario_results_never_break_or_join_the_manual_run_list` failed before the fix (2 runs listed, 1 real) and passes after. Backend run/persistence/execution tests 298/298. The browser error is gone in `r4-wf9`. |
| DEF-V4-R4-04 | **Teknisk/Begge choices disappear from the technical figures after Finn og forstå runs on one document** (TECH-B15a/B15b: project deviation 0 instead of 6). Two causes, both seen in the trace: (a) every selection's discovery becomes the project's latest, so the dashboards then read a one-document discovery (8 candidates instead of 13); (b) a scenario's candidate id depends on the discovery's breadth when scenario numbers repeat across documents of a module (`scenario:{module}\|{id}` is file-scoped only on a collision), while method choices are stored by candidate id, so `MethodDecisionsAsync` cannot resolve them after another discovery. Returning to «Alle moduler» does not restore the figures (no new project discovery is stored). Repeating US/AC numbers across documents is normal in Spec Kit projects. | **Open.** It is a design-level identity issue (candidate identity across discoveries, which discovery the dashboards read). It was not half-fixed in this round. A fix needs a decision: store and match choices by source identity, and/or let the dashboards read the project-scope discovery. |
| DEF-V4-R4-05 | After a newer import, the document list of a specification shows a CHANGED document twice (V1 and V2 revisions of `spec.md`, identical labels); unchanged documents appear once (TECH-B62a) | **Open**, root cause not yet analysed |

## R4.5 Not verified / not applicable (with reason)

- **B15** «Begge» chosen in the browser on Finn og forstå: NOT VERIFIED. The journey could not locate the scenario row of D1 after the scope change (row ids follow the discovery of the selection, see DEF-V4-R4-04); whether this is a product or a test limitation is not determined. B56b (Begge continuity) depends on it.
- **B31/B32**: positive confirmed-E2E / candidate / integration identities need a fixture with journeys; the positive sets were verified on M2LB in Round 3; integration candidates are not produced by any fixture.
- **B33**: search in Finn og analyser does not exist (gap).
- **B34**: paging needs more than 25 items per figure; exercised on M2LB in Round 3.
- **B63** executor identity: Local Tester Mode only (stored, non-empty).
- **B64** cross-module technical E2E; **B65** revision shown in the plans page (stored, not shown: gap); **B66** filter parity with more than 2,000 records.
- **B67** console: one `blazor.boot.json` "Failed to fetch" during a page reload in `r4-wf9` (the run's only unexpected console error; the boot fetch was interrupted by the journey's reload). Not filtered out; counted as FAIL.

## R4.6 Automated test results (this round, each run alone)

| Run | Result |
|---|---|
| Picker bUnit (`SpecificationScopePickerTests`) | 21/21; the rapid-choice test fails on the old code (verified) |
| Frontend suites for picker / Manual Testing / Technical Testing / Test plan pages | 401/402. The 1 failure is the pre-existing out-of-repo path issue (`manual-testing.css`, R3), not a regression |
| Backend `ManualTestRun*`, `ManualRunPersistence*`, `*Execution*` | 298/298 |
| Browser `ScopePersistenceJourneys` (incl. H1–H7) | PASS (`r4-scope7`) |
| Browser `TechnicalWorkflowJourneys` | FAIL as designed for NO-GO: 45 PASS / 4 FAIL / 7 NOT VERIFIED / 4 N/A (`r4-wf9`) |
| Browser `TechnicalTestingBrowserJourneys` (TECH-B01–B12) | PASS |

## R4.7 Changed files (uncommitted)

- `frontend/BirkNext.Web/Components/SpecificationScopePicker.razor`: saving state counted and kept in `ScopeSaveTracker`.
- `frontend/BirkNext.Web/Services/ScopeSaveTracker.cs` (new), `frontend/BirkNext.Web/Program.cs` (scoped registration).
- `backend/BirkNext.Api/Services/TestPlanning/ManualTestRunService.cs`: scenario-result rows excluded from every run read.
- Tests: `SpecificationScopePickerTests.cs` (+3), `TechnicalTestingSeparationTests.cs` (+1 assertion), `ManualTestRunServiceTests.cs` (+1), `ScopePersistenceJourneys.cs` (H1–H7), `TechnicalWorkflowFixture.cs` (new), `TechnicalWorkflowJourneys.cs` (new).
- This report section.

## R4.8 GO/NO-GO

**NO-GO** for V4.

The technical workflow itself works in the browser end to end on a multi-document fixture: prepare, plan, execute (Passed/Failed/Blocked with full history), and carry everything into a newer import. Multi-document specification scope is verified with exact identities, and scope saves are now honest during pending saves, failures, reloads and closes.

Blocking: DEF-V4-R4-04 (method choices drop out of the technical figures after a document-scoped discovery, and a project-scope view keeps showing one document's work) and DEF-V4-R4-05 (duplicate document after re-import). Still open from earlier rounds: filter parity over 2,000 records, cross-module E2E attribution, search in Finn og analyser, performance.

## R4.9 Proposed commits (not made; the user decides)

1. `fix(scope): keep the saving state until the last pending scope save finishes, across re-created pickers`: picker, `ScopeSaveTracker`, `Program.cs`, picker bUnit tests.
2. `fix(runs): never read recorded scenario results as manual runs`: `ManualTestRunService.cs`, `ManualTestRunServiceTests.cs`.
3. `test(browser): scope save hardening H1–H7 (pending, failed, reload, close)`: `ScopePersistenceJourneys.cs`.
4. `test(browser): technical workflow TECH-B13–B68 on a multi-document fixture`: `TechnicalWorkflowFixture.cs`, `TechnicalWorkflowJourneys.cs`, `TechnicalTestingSeparationTests.cs`.
5. `docs(v4): Round 4 verification (NO-GO)`: this section.


---

# Round 5 (2026-11-29): scenario identity and discovery population (DEF-V4-R4-04), duplicate document after import (DEF-V4-R4-05)

Baseline: the five Round 4 checkpoint commits were made first (`085a37d8`, `ca177118`, `525ac6e8`, `8d7f100c`, `694066bc`; local, not pushed). Round 5 is uncommitted. Isolation as before (own `birknext_testrun_*` database and App_Data per run, only `birknext-studio-local_postgres_1`, each heavy run alone under the memory guard).

## R5.1 Root cause A: a one-document discovery replaced the project's population

Every stored discovery result became the project's «latest» (`ScenarioDiscoveryCache.Store`), whatever its selection. Finn og forstå computes a discovery per selection; with one document selected, the specification input is that document only (`ScenarioSourceBasisResolver`: `selected` → only that file). The project-wide read models — `discover/last?focus=technical` (Teknisk testoversikt, Finn og analyser, Testplaner), `focus=manual-e2e` (Testoversikt «Manuell E2E») and the identity map of `MethodDecisionsAsync` — all read «latest», so after one document was opened every project-wide figure shrank to that document (Round 4 TECH-B15a: 13 candidates → 8, deviation 6 → 0). Returning to «Alle moduler» did not help: Finn og forstå reuses the stored result of that selection, which does not become «latest» again. The store also kept only the 5 newest results per project, so a few document discoveries could prune the complete one away.

**Contract now:** a discovery is *complete* when no document is selected (`DiscoveryScope.IsComplete`: specification part `*`; the module part only labels it; results without a scope predate scopes and were project-wide). The cache keeps a separate pointer to the newest complete current result per project (and per snapshot). `ProjectPopulation(...)` returns it — or, when the newest result is of another SOURCE version (other snapshot or content), that newer result, so new source is never hidden behind old data; with no complete result at all it falls back to the latest. The project-wide populations and the decision identities read `ProjectPopulation`. A scoped caller (Finn og forstå, Planlegg with `scope=`) is unchanged and still gets its own selection's result. The store never prunes the newest complete result and restores it after a restart (read from the stored `selectionScope` field only, never the whole 8 MB result).

## R5.2 Root cause B: the same scenario had another candidate id in each scope, and choices were stored by candidate id

A specification scenario's canonical key is `scenario:{ArtifactScope}|{US/AC id}`. In a complete discovery `ArtifactScope` is the scenario's FILE (several files, each its own scope); with one document selected it is the browser's MODULE label (deliberately, «keeps candidate identities as the browser had them»). The candidate id is a hash of that key, so the same scenario has a different candidate id in a project-wide and in a document discovery — always, not only on collisions. In a one-document discovery, US1/AC1 of D1 and US1/AC1 of D2 even get the SAME candidate id (same module label, same number). Manuell/Teknisk/Begge choices were stored by candidate id and resolved through «latest» only, so a choice made in one scope was not found from another, and the work dropped out of both populations.

The scenario's **source identity** (`DiscoveredScenario.SourceIdentity`, `tss-…`; for a specification scenario a hash of file + Given + When — never a title, never a US/AC number alone) does not depend on the selection; import continuity already used it.

## R5.3 Stable method-choice identity (no migration)

- **Write:** a choice now also stores the scenario's source identity (`ScenarioTestKindDecision.SourceIdentity`). The server resolves it from the discovery the candidate id belongs to, constrained to the choice's own specification file; the browser's value (Finn og forstå sends it) is used only when the server cannot resolve one.
- **Read, compatibility layer for existing choices** (`ScenarioDecisionIdentity`): an older choice without an identity is resolved read-time over the project's known discoveries — candidate id within its OWN specification file — exactly one identity → used; several → marked `IdentityAmbiguous` and never applied by guess; none → unresolved and kept as it is. Nothing is rewritten: canonical ids, candidate ids, prepared cases, plans and history are untouched (a test asserts the stored JSON is byte-identical after reading).
- **Lookups by identity everywhere:** the shared engine (`StoryGroupingEngine.TestKindDecision(doc, id, identity)`, `TestKindDecisionsByIdentity`, including a return to the suggestion so an older choice under another candidate id is never revived), Finn og forstå's enrichment, Planlegg's per-case decision, `MethodDecisionsAsync` (newest choice per identity; ambiguous ones excluded), and the import continuity resolver (choices of an earlier import resolved by stored identity or within their file; «ambiguous» now means several SCENARIOS, no longer several candidate ids of one scenario — which had made a choice fail to carry once an import had both a project and a document discovery).
- Rules unchanged: an explicit choice decides the execution method; E2E eligibility still comes from the source rules (Teknisk does not make a candidate a confirmed E2E); Begge places one scenario identity in both workspaces; a different application never inherits; a removed scenario keeps its historical choice (continuity «NotInThisImport»); a changed expected result keeps the identity, the choice, and flags the case «Changed».

## R5.4 Root cause and fix of the duplicate document after a newer import (DEF-V4-R4-05)

Every import of the same application joins the project corpus (`ExplorerSourceAssociation.SameApplication`). After V2 was imported, V1's documents were part of V2's view too; `Distinct` removes only identical content, so a CHANGED document appeared twice (V2's and V1's revision, identical labels) while unchanged ones collapsed. Not duplicate records, not two documents: the previous version shown as if current.

**Fix:** a document of a same-application import whose path the current (main) import also holds is that document's earlier version and is left out of the current lists. Nothing is deleted; the earlier import stays readable on its own (Single source view, import history). Explicitly bound packages (documentation, project roles) keep their behaviour (different text at the same path there is still shown as a conflict). Not fixed by display name.

## R5.5 Tests

Backend `ScenarioIdentityScopeTests` (new, candidates built by the production specification parser and finalisation as a complete and a one-document discovery build them; expectations written from the fixture):

| Id | Test | Result |
|---|---|---|
| ID-01, ID-02, ID-17 | Same source identity in every scope; candidate id differs by scope; D1/D2 US1/AC1 share a candidate id in one-document discoveries but stay two identities | PASS |
| ID-13 | An old choice resolves only within its own document; an ambiguous one is marked and never applied | PASS |
| – | A choice is found by identity under any candidate id; a later reset under another id wins | PASS |
| ID-03, ID-04, ID-08, ID-09, ID-10 | A document discovery never replaces the population (all 3 documents of 2 modules kept); repeated partial discoveries change nothing; a newer complete one takes over | PASS |
| ID-24 | A newer source version is never hidden behind an older complete population | PASS |
| ID-18 | Only a scope without a selected document is complete | PASS |
| ID-05, ID-06, ID-07 | Teknisk (chosen in D1), Begge (in D2, same candidate id) and Manuell (at project level) are stored with their identity and hold from the complete discovery's ids | PASS |
| – | An old choice gets its unique identity when read; the stored document is unchanged | PASS |

Frontend: `ScenarioTestKindTests` +1 (identity-aware enrichment, reset, other identity under the same id).

| Run | Result |
|---|---|
| Backend: identity, continuity (incl. all existing `TestKindContinuityTests`), story grouping, discovery, discovery window, manual runs | 127/127 |
| Frontend: scenario kinds, scenario browser, Manual/Technical Testing, explorers, picker, test plans, story grouping, artifact scope, project import | 1270/1284 from the scratch build; the 14 others are the known out-of-repository path tests (`examples/personSpec.md`, page source files, `manual-testing.css`) and pass 68/68 (their whole classes) from a build at repository depth (temporary, git-ignored, removed) → 1284/1284 |

## R5.6 Browser evidence (`TechnicalWorkflowJourneys`, run `r5-wf3`): TRX 1/1 PASS, 62 rows — 53 PASS, 0 FAIL, 5 NOT VERIFIED, 4 N/A

Identity reconciliation (expected identities from the fixture; compared with the dashboard drill-down and the server read model as exact sets):

| Id | State | Expected | Actual |
|---|---|---|---|
| B15 | «Begge» chosen in Finn og forstå's UI with D1 selected (stored under the one-document id `tsc-dd4ac3a4…`; the project discovery calls the scenario `tsc-6def36e3…`) | Both stored | Both stored |
| B15a | Project scope right after the D1 discovery (latest discovery: 1 document) | 7 (6 Teknisk + 1 Begge), 0 missing / 0 extra; population 4 documents | 7, 0 / 0; population 4 documents |
| B15c | After a second one-document discovery (D2) | 7, 0 / 0 | 7, 0 / 0 |
| B15b | Back to «Alle moduler» | 7, 0 / 0 | 7, 0 / 0 |
| B15d | Server read model (`MethodDecisions`) | 7 choices, each identity once, kinds Technical ×6 / Both ×1 | identical, 0 missing / 0 extra |
| B56, B56b | Newer import (V2) | 6 Teknisk + the browser «Begge» carried by identity | 6/6 carried; Begge carried from V1 |
| B61 | Dashboard after V2 | deviation 7, executed 3 | deviation 7, executed 3 |
| B62a | Document list of 001-checkout after V2 | 2 options (spec.md, payments.md) | 2 options |
| B67 | Browser console | 0 unexpected | 0 |

All multi-document scope rows (B16–B25), case preparation, plans, execution and re-import rows pass as in Round 4. Two test-side fixes in this round: the method buttons are inside the collapsed «Klassifisering, kilde og sporbarhet» section and the rows inside collapsed story groups (opened as a person would); and the journey no longer leaves a page 0.2 s into a reload (that aborted the app's boot — the `blazor.boot.json` console error of Round 4 was caused by the test, shown by the trace).

## R5.7 Remaining gaps

- A document REMOVED in the newer import is still offered from the previous same-application import (only same-path documents are treated as earlier versions); needs an explicit «version of» link between imports to decide safely.
- The candidate id itself stays selection-dependent (by design, for existing links); everything that must survive a scope change now uses the source identity, but new code must not key person-made decisions by candidate id.
- Still NOT VERIFIED from Round 4: positive integration / E2E identities in the multi-document fixture (M2LB-verified in Round 3), paging on this fixture, search (not implemented), cross-module E2E attribution, filter parity over 2,000 records, performance.
- ID-12, ID-14, ID-15, ID-20, ID-21 are covered by the existing continuity tests and the browser journey (B55–B60), ID-16/ID-22/ID-23 by the browser journey (B62a, every drill-down, B09/B21/B29/B54); there is no separate unit test named for each.

## R5.8 Changed files (uncommitted)

- `shared/StoryGrouping.cs` — decision `SourceIdentity` / `IdentityAmbiguous`, operation `SourceIdentity`, identity-aware lookups.
- `shared/TestScenarioDiscoveryContracts.cs` — `DiscoveryScope.IsComplete`.
- `backend/.../ScenarioDecisionIdentity.cs` (new) — resolution and read-time compatibility.
- `backend/.../TestScenarioDiscoveryService.cs` — complete-population pointer, `ProjectPopulation(Async)`.
- `backend/.../ScenarioDiscoveryStore.cs` — keep and restore the newest complete result.
- `backend/.../StoryGroupingService.cs` — store identity on write, resolve older choices on read.
- `backend/.../TestPlanSuggestionService.Overview.cs` — `MethodDecisionsAsync` by identity.
- `backend/.../TestKindContinuityResolver.cs` — identity-based continuity, scenario-level ambiguity.
- `backend/Controllers/TestPlanSuggestionsController.cs` — project-wide populations read `ProjectPopulationAsync`.
- `frontend/.../ScenarioBrowserPresentation.cs`, `Pages/ManualTestingDiscover.razor`, `Pages/ManualTestingPlan.razor` — identity-aware enrichment, display and lookup; Finn og forstå sends the identity.
- `frontend/.../Explorers/ArtifactExplorerContext.cs` — earlier same-application versions left out of current lists.
- Tests: `ScenarioIdentityScopeTests.cs` (new), `ScenarioTestKindTests.cs` (+1), `TechnicalWorkflowJourneys.cs` (B15a–d, groups/sections, reload fix).

## R5.9 Full isolated browser regression (all journeys except the real-M2LB one), run `r5-browser-all4`

**48/49 passed** (42 m 39 s, TRX `testoverview-browser-20261129-132716.trx`). The one failure is `TechnicalWorkflowJourneys` on its console row only (TECH-B67): one `409 draft-changed` — «The proposal was changed by someone else at the same time (another save or an automatic translation)». A tester's save in Planlegg og klargjør met the server's automatic machine translation writing the same plan. The server refuses rather than overwrites (no data loss) and every preparation step passed; it is intermittent (not in the standalone run `r5-wf3`, 0 console errors there). Recorded as an open product observation (DEF-V4-R5-01), unrelated to the identity changes. All other 61 rows of that journey: 52 PASS, 5 NOT VERIFIED, 4 N/A (as in R5.6).

Earlier combined runs exposed test-isolation problems that only appear when every journey shares one host; all were in the tests, each with its root cause:

| Symptom | Root cause | Fix |
|---|---|---|
| STALE-02: document dropdown never visible | The test selected the OLD duplicate option, documented there as DEF-V12-03; with the fix the pack has one document, chosen automatically, picker collapsed | The test now asserts the fix: the current document exactly once |
| TECH-B01–B12: import of «Eridanus» cannot start | The scope journey also imported an application named «Eridanus»; a second import under an existing name waits for the «new version?» decision | The scope journey uses the same documents as application «Corvus» |
| VSW: import of «Lyra» cannot start | The new workflow fixture was also named «Lyra» | Renamed to «Vega» (every fixture application name is now unique) |
| VSW: «Import project» disabled when clicked | The button is enabled for a moment BEFORE the server's application check answers; the choice then appears and disables it | The import helper treats «enabled without a choice» as settled only after 3 s unchanged (also a minor UX observation) |
| READY-01: back navigation timed out | After `history.go(-1)` the address changed 0.2 s later (trace), but Playwright's `WaitForURL(Commit)` did not resolve for Blazor's in-document popstate navigation | The journeys wait for the page's address itself |
| Workflow B67: 409 (first occurrence) | The journey added a case through the API while the plan editor had the plan open, then saved from the editor | The journey reopens the plan after the API change |

## R5.10 GO/NO-GO

**DEF-V4-R4-04 (critical) and DEF-V4-R4-05 are fixed and verified**: in the unit tests, in the browser with exact identities, and in the full browser regression. No canonical id, candidate id, case, plan or history record was migrated or rewritten; older choices are resolved read-time and an ambiguous one is never applied.

**V4: still NO-GO**, now without a known critical defect. Open: DEF-V4-R5-01 (save vs. automatic translation conflict, intermittent, no data loss); a document removed in a newer import still offered from the previous same-application import (R5.7); positive integration/E2E identities and paging not verified on the multi-document fixture; search in Finn og analyser not implemented; cross-module E2E attribution; filter parity over 2,000 records; performance (≤ 3 s target); the out-of-repository path dependence of about 40 frontend tests.

## R5.11 Proposed commits (not made)

1. `fix(discovery): a one-document discovery never replaces the project's population` — `TestScenarioDiscoveryContracts.cs` (IsComplete), `TestScenarioDiscoveryService.cs`, `ScenarioDiscoveryStore.cs`, `TestPlanSuggestionsController.cs`.
2. `fix(method-choice): match Manuell/Teknisk/Begge choices by stable source identity, read older ones safely` — `StoryGrouping.cs`, `ScenarioDecisionIdentity.cs`, `StoryGroupingService.cs`, `TestPlanSuggestionService.Overview.cs`, `TestKindContinuityResolver.cs`, `ScenarioBrowserPresentation.cs`, `ManualTestingDiscover.razor`, `ManualTestingPlan.razor`, `ScenarioIdentityScopeTests.cs`, `ScenarioTestKindTests.cs`.
3. `fix(explorers): show each logical document of the current version once after a newer import` — `ArtifactExplorerContext.cs`.
4. `test(browser): partial-discovery identity checks and isolation-safe journeys` — `TechnicalWorkflowJourneys.cs`, `TechnicalWorkflowFixture.cs`, `ScopePersistenceJourneys.cs`, `TestOverviewBrowserJourneys.cs`, `TestOverviewBrowserSession.cs`.
5. `docs(v4): Round 5 verification (NO-GO, critical defect fixed)` — this section.


---

# Round 6 (2026-11-29): data integrity and concurrency

## R6.1 Round 5 checkpoint (local commits, not pushed)

| Commit | Change |
|---|---|
| `32dd6b07` | `fix(discovery)`: preserve the complete project discovery population |
| `7a7b6c3b` | `fix(method-choice)`: match Manuell/Teknisk/Begge choices by stable source identity |
| `9c0d29b7` | `fix(explorers)`: show each current document once across imports of one application |
| `0a6da860` | `test(browser)`: partial-discovery identity regression and isolation-safe journeys |
| `3b800b75` | `docs(v4)`: Round 5 findings (critical defect fixed, still NO-GO) |

Reviewed before committing: 18 modified + 2 new files, all Round 5; no secrets (scan hits were `CancellationToken` parameters only), no generated files, no databases.

## R6.2 Plan save vs. automatic translation (DEF-V4-R5-01) — root cause and fix

**Who owns the revision:** both the editor's save (`PUT drafts/{id}`, with the base revision the editor holds) and «translate all» (`TranslatePlanAsync`, started by Planlegg og klargjør by itself) write the WHOLE plan document as the next revision. Translation reads revision N, waits seconds for the translator, then writes N+1.

**What each writes:** translation writes only translation fields (case translations, story and requirement translations, an edit-history line) and keeps texts a person wrote unless asked to overwrite; it never touches the tester's fields (`Edits`). The editor's save is a full-plan snapshot at its base revision (every case's human part, all case and story translations).

**Why the conflict:** a save from base N while translation was running met the stale-base check or the unique `(plan, revision)` index → 409 «draft-changed». Optimistic concurrency worked (nothing overwritten). The editor already recovers when the translation was started by its OWN page (waits, takes the new revision, sends the change again) — that is why every step still passed in Round 5 while the first refused request showed in the console. When the translation came from elsewhere (another tab, already finished), every further save failed on the old revision and the only way on was a reload, which **discards the unsaved edit**.

**Fix (optimistic concurrency kept; any other intervening change is still a 409):**
- **Save:** when every revision after the save's base is a machine translation, the save is applied onto the newest plan by a three-way merge: the tester's fields from the save; a translation text the tester changed (differs from the base revision) is the tester's; a text the tester left alone keeps the newest (machine) text; translations added meanwhile stay; a story translation the tester removed (and nobody changed since) stays removed.
- **Translation:** re-reads the plan right before writing; if someone saved meanwhile, it writes onto the newest plan and adds its results only where the item is still exactly as it was when translation started (compared on generated content, the tester's fields and translations — not on derived flags a save recomputes). It never overwrites a newer edit.
- Every write is still one revision with its reason; the history stays complete and ordered.

## R6.3 Tests for concurrency (deterministic: the translator blocks on a gate until the test has saved — no sleeps)

| Id | Test | Result | Without the fix |
|---|---|---|---|
| C01, C03, C04 | Save while the translation runs: the save is kept, the translation finishes without 409, adds its result only to the unchanged case; history: «Translated to …» (N+2), «Saved» (N+1) | PASS | FAIL — the production message «changed by someone else at the same time (another save or an automatic translation)» |
| C02, C05 | Save made before a finished translation: rebased; the tester's edit AND all machine translations (cases and stories) kept; new revision «Saved» | PASS | FAIL — «reload it; your change was not saved» |
| C02 | A translation text the tester changed wins over the machine text saved meanwhile | PASS | FAIL |
| C03 | Two people saving from the same revision: still 409, the first save stands | PASS | PASS (was already right) |
| C06 | No false «saved»: the editor sets «Lagret.» only on success; a refused save keeps the form and shows the error | existing behaviour, unchanged | – |

Backend planning/translation suites: **128/128** (`ScenarioCentricPlanningServiceTests`, `TestPlanSuggestion*`, `HierarchicalTestPlan*`, `SourceDrivenPlanning*`).

## R6.4 Documents removed in a newer import (C07/C08): explicit import versioning per source line

**Analysis.** The workspace's import records carried an application id but no «version of» relationship. An import joins an application either as a **new version** or as **more evidence** (a complementary package — `ApplicationContexts.MoveImport` documents M2LB.Common under Tiltak 2; older workspaces had all imports assigned to one application). The explorer read model could not tell the two apart (the package role needs the server's source setup; a supporting source package also has a snapshot), so hiding every document of an older same-application import would have hidden complementary packages. Round 5's rule (an earlier version of a document at the same path is not offered) covered changed documents only; a document removed in the newer version was still offered from the older import.

**Decision (approved by the user):** a forward-only extension of the data model with an explicit relation per **source line**, not per application:

| Relation | Meaning | Behaviour |
|---|---|---|
| New version | Replaces the earlier import of the same source line | The current view shows this version's documents |
| Supplementary source | Supplements the application (another source line) | Shown together with the other active sources |
| Historical version (derived, not stored) | An earlier version of a source line | Readable when opened explicitly |

**Implementation.** `SddProjectImportRecord` gets three optional fields — `Relation`, `SourceLineKey` (the server's application key for the import) and `SupersedesImportId`. They are set only from the tester's EXPLICIT choice at import (`ProjectImportApplicationOutcome.Explicit`): «Ny versjon av eksisterende applikasjon» of line K → new version replacing the newest earlier import of line K the workspace knows (none known → nothing replaced); «Ny applikasjon» joining an existing project → supplementary. No explicit choice (documents only, the first application, older clients) → unknown. The explorer's current lists leave out every import of the current import's version line other than the one shown (earlier and, when an earlier version is opened, later versions); supplementary sources and unknown relations keep Round 5's behaviour.

Requirements: existing imports keep today's behaviour (no relation is inferred); nothing is deleted; a new version replaces only within its source line; supplementary sources stay visible; unknown is never read as «new version»; plans, scenario identities, method choices and execution history are not touched (the relation is read only by the document lists). The backend stores the workspace lifecycle as JSON without a typed copy, so the new fields pass through unchanged.

Tests: `ImportVersioningTests` (C07, C08, C10, version chains, unknown relations, re-import keeps the relation) and the browser journey `ImportLifecycleJourneys` (C07, C08, C09, C13) — results in R6.6.

## R6.5 «Import project» enabled before the application choice is known (C11/C12)

**Root cause:** `ImportApplicationChoice` loads the imported applications from the server; until the answer arrived it reported nothing, so the page kept its previous «no choice required» and «Import project» was enabled — then disabled when the choice appeared (seen in the browser in Round 5).

**Fix:** the component reports «a choice may be required» as soon as the load starts and the real answer when it ends; the button stays disabled meanwhile and the component shows «Henter importerte applikasjoner …». The deliberate fallback is unchanged (if the applications cannot be read, the archive's own name is used). **C12:** a second submission was already impossible (`ProjectImportSession.StartImportAsync` returns the running import).

bUnit `C11_the_import_waits_while_the_applications_are_loading_and_is_released_only_by_the_answer`: PASS. Frontend import/plan/translation/hardening suites: **322/322**.

**Correction found in the browser (before the journey passed):** the first version of the rule recorded the source line only on an EXPLICIT choice. In the real flow the first import of a line has no choice to make (no application exists yet), so V1 had no line and V2's «Ny versjon» found nothing to replace — the browser journey showed V1's removed specification next to V2. The source line is a fact the server states for every import with a snapshot (the snapshot's application identity, which an explicit choice declares); it is now recorded for every such import, while the RELATION is still set only from an explicit choice. The first import keeps an unknown relation; an implicit «same identity» import never replaces anything; imports from before this change have no line and are never replaced. Unit tests updated to the real flow (the first import is implicit) plus a dedicated test for implicit imports.

## R6.6 Browser verification (isolated host, PostgreSQL test database, test App_Data)

| Journey | Checks | Result |
|---|---|---|
| `ImportLifecycleJourneys` (Lynx: V1 = 001-a + 002-b; V2 «Ny versjon» changes 001-a, removes 002-b) | C07/C09 current V2 offers only `001-a`, once; C13 a chosen specification survives a reload; C08 V1 opened explicitly still offers `001-a` + `002-b`; back to V2: `001-a` | PASS (evidence `import-lifecycle.json`) |
| `VersionSwitchingJourneys` run ALONE | V1 ↔ V2 switching | PASS after the test-isolation fix below |
| Full isolated regression after the versioning change (incl. Round 7 code) | 50 journeys (all except M2LB) | 49/50 PASS, 23 min 25 s; the one failure — `TECH_B13_B68` navigation timeout (60 s) in its drill-down — PASSES rerun alone on the same build (4 min 29 s) and passed in the previous full run: a timing flake, not a regression |
| Full isolated regression before the versioning change (concurrency + C11 only) | 49 journeys | 49/49 PASS, 21 min 25 s |

**Finding DEF-V4-R6-02 (pre-existing, not caused by Round 6; product rule needed):** the explorers' scope prefers the active Target Environment's bound project (`ArtifactExplorerContext.CurrentScope`: selected sample → explicit Explorer source → **environment's main import** → current import). The environment adopts the first application WITH source and its main import follows the analysis baseline, so after «Ny versjon … bruk som gjeldende» it is the newest version. Then «Show this package» on an older version of the SAME application changes the current import but not what Testoversikt/Explorers show, and nothing says so (`EnvironmentBoundElsewhere` covers only another application). It surfaced because `VersionSwitchingJourneys` fails when run alone (it was written to run after the M2LB journey, which binds the environment to another application). Proof that Round 6 is not the cause: with `ImportVersioning.Record` disabled, the journey fails alone the same way. Not changed (which of «environment binding» and «chosen package» wins is a product decision); tests made order-independent by importing an anchor application with source first (`TestOverviewBrowserSession.ImportEnvironmentAnchorAsync`, once per host). Recommendation: either show «Miljøet QA viser Lynx (versjon …); du har valgt en eldre versjon» or let an explicit «Show this package» win.

**Product decision (2026-11-29, after Round 7):** the tester's explicit version selection controls which source version is displayed; the Target Environment controls where tests can be executed and must not silently override what the tester is viewing. When the chosen version is incompatible with the selected environment, BirkNext shows a clear warning instead of ignoring the selection. Not implemented yet — planned for Round 8.

## R6.7 Regression (unit/component)

| Suite | Result |
|---|---|
| Backend planning/translation (incl. C01–C05) | 128/128 |
| Frontend import/plan/translation/hardening (incl. C11) | 322/322 |
| Frontend versioning, import, explorer, discover (incl. `ImportVersioningTests` 6/6) | 154/154 and 998/1009 — the 11 are path-dependent tests that look for repository files from the test output folder (outside the repository in the isolated run: `examples/personSpec.md`, page sources); unrelated to the change |

## R6.8 Remaining risks

- Relations exist only for imports made from now on; older workspaces keep Round 5 behaviour (a document removed in a newer version stays offered from the older import of the same application) until a new explicit «Ny versjon» import.
- A «Ny versjon» whose earlier import in the workspace has no recorded line (imported before this change) replaces nothing — by design (unknown is never read as «new version»).
- DEF-V4-R6-02 (above): product rule decided 2026-11-29 (explicit version selection wins, the environment warns); implementation pending.

## R6.9 Status: still NO-GO

All Round 6 defects found are fixed and verified; DEF-V4-R6-02 is open and the release criteria of the V4 plan are not all met.

## R6.10 Commits (local checkpoint 2026-11-29, not pushed)

1. `fix(planning): apply a save onto concurrent machine translations instead of refusing it` — `TestPlanSuggestionService.cs`, `TestPlanSuggestionService.Concurrency.cs`, `ScenarioCentricPlanningServiceTests.cs`
2. `fix(import): keep «Import project» disabled until the application choice is known` — `ImportApplicationChoice.razor`, `ManualTestingHardeningTests.cs`
3. `feat(import): record explicit import relations per source line; the current version hides its earlier versions` — `SddLifecycleModels.cs`, `ImportVersioning.cs`, `ProjectImportActivation.cs`, `ArtifactExplorerContext.cs`, `ImportVersioningTests.cs`
4. `test(browser): import lifecycle journey and order-independent version switching` — `ImportLifecycleJourneys.cs`, `TestOverviewBrowserSession.cs`, `VersionSwitchingJourneys.cs`
5. `docs(v4): Round 6 findings (still NO-GO)` — the report

---

# Round 7 (2026-11-29): large dataset, filter parity and scalability

Scope rules kept: import version relationships, the document-lifecycle data model, canonical identities, historical import semantics and cross-module E2E classification were NOT changed; no historical data was deleted; no persistent migration.

## R7.1 Limit audit (before any edit)

Every hard limit on the scenario path from source to page, read in code. «Silent» = the user is not told that something was left out.

| # | Where | Limit | Origin | What it bounds | Silent? | Verdict |
|---|---|---|---|---|---|---|
| L1 | `TestScenarioDiscoveryEngine.MaxCandidates` (window) | 2,000 candidates sent to a page | 2026-11-27 | the page's loaded window; the rest is `NotKept` | No: «n ikke lastet», complete server counts (`discover/counts`), server search beyond the window (`discover/search`), fetch by id | Intended. Kept |
| **D1** | `TestScenarioDiscoveryService.cs:105` `ApiContractScenarioProvider` | `.Take(600)` contract operations | 1acb8b58, 2026-11-15 — **before the window existed** | the POPULATION itself (operations 601+ were never candidates) and the capability's count | **Yes** | **Defect. Removed** (the window and server counts now bound the page) |
| **D2** | `TestPlanSuggestionsApiService.DiscoveryCandidatesAsync` `ids.Take(200)` + `TestScenarioDiscoveryEngine.Pick` `Take(200)`; caller `ManualTestingWorkspace.WithScenariosAsync` sent ALL missing ids in one call | 200 ids per fetch | 2026-11-27 | scenarios fetched by id beyond the window (a plan's scenarios, `?scenario=`, a Testoversikt selection) | **Yes**: ids 201+ were dropped, the plan simply showed fewer scenarios | **Defect. Fixed**: the client sends chunks of 150; the server's 200 per request stays as a documented per-request bound |
| L2 | `discover/search` filters | area, type, story, requirement, priority, level, module, plannable | 2026-11-27 | which page filters reach beyond the window | No: `mtd-beyond-unfiltered` names the filters that cannot be applied beyond the window (queue, status, scenario type, implementation status, approach, tech, plan status, Manuell/Teknisk view) | Known limitation, disclosed. Not changed in Round 7 (see R7.6) |
| L3 | `TestScenarioDiscoveryEngine.Search` `take` | 1–200 per page | 2026-11-27 | page size of a server search | No (paging: `HasMore`) | Intended. Kept |
| **U1** | `ManualTestingDiscover.razor` `Limitations.Take(6)` | 6 limitations shown | – | the discovery's limitations — the window notice could be the 7th | **Yes** | **Fixed**: the rest open on demand («n flere begrensninger») |
| **U2** | `ManualTesting.razor` sprint plans `Take(5)` | 5 open plans | – | Testoversikt card «Sprintplaner med gjenstående AC-er» | **Yes** | **Fixed**: «og n sprintplaner til — se alle testplaner» |
| **U3** | `TechnicalTestingIntegrations.razor` `Take(20)` | 20 integrations | – | Technical Testing → integrations list | **Yes** | **Fixed**: «Showing 20 of n — see all in Integration Quality Review» |
| L4 | `AddScenariosToPlan` count «x av {window}» | window size | – | the add dialog's count | No (says «av» the loaded window; the server search reaches the rest) | Kept; noted |

## R7.2 Fixes

- **D1** — `.Take(600)` removed with an explanatory comment. Test `ApiContractCandidateLimitTests` (0/1/599/600/601/2,500 operations): every documented operation is a candidate and the capability counts all of them. **Negative check:** with `Take(600)` restored, exactly 601 and 2,500 fail.
- **D2** — `ManualTestingWorkspace.WithScenariosAsync` sends the missing ids in chunks of `DiscoveryIdChunk` = 150. Test `ManualTestingWorkspaceLargePlanTests` (0/1/150/151/200/201/450 ids; the fake server answers at most 200 like the real one): every requested scenario is added once, the population stays counted (`NotKept` drops by exactly the added), every request ≤ 150, a held id is never requested. **Negative check:** without chunking, 201 and 450 fail («found 201» — exactly the defect).
- **U1–U3** — the lists keep their length but say how many more exist and where to see them. bUnit: 8 limitations → all 8 reachable, «2 flere begrensninger»; 6 → no extra link.

## R7.3 5,000-scenario fixture and independent oracle

`SourceDrivenPlanningTests.LargeDataset.cs`, through the real pipeline on a fresh migrated PostgreSQL test database (`birknext_sdp_*`): Source Analysis snapshot → specification catalog → discovery → discovery store → controller. The generator is the oracle; nothing in the oracle uses the code under test.

| Module | Specification | User stories (scenarios) | Priority |
|---|---|---|---|
| Alpha | 001-intake | 1, 24, 25, 26, 99, 100, 101 | P1, P2, P3, P1, P2, P3, P1 |
| Alpha | 002-review | 2,124 | P2 |
| Beta | 001-billing | 2,000 | P3 |
| Gamma | 001-archive | 500 | P1 |

Requirements by global position: FR-001 = 2,001, FR-002 = 1,999, FR-003 = 1,000; FR-999 = 0. Every boundary 0/1/24/25/26/99/100/101/1999/2000/2001/2500/5000 is the exact answer of at least one filter (asserted).

Results (`V4_R7_5000_…`): **PASS**. Asserted for every filter of the oracle (requirements FR-001/002/003/999, modules Alpha/Beta/Gamma, each of the 10 stories, priorities P1–P3, and the hierarchical combinations module × story and module × requirement):
- the shared filter over all 5,000 equals the oracle;
- **window + server search beyond the window = the complete population** (what the page composes), every page of the server search is full until the last, no match appears twice, none is from the window;
- **KPI = backend = drill-down:** the server count the page shows (`discover/counts`) equals the oracle; the complete counts equal the page engine over every stored candidate; per story Manual + Technical + Both = its size;
- the population is exactly 5,000 scenarios + 6 «uncovered requirement» candidates (a requirement a specification declares that none of its scenarios names — derived from the generator; the first run's 2,003 ≠ 2,001 was this, i.e. the oracle was incomplete, not the product);
- **paging/sorting:** the 500 scenarios of Gamma come back in the identical order at page sizes 1, 24, 25, 26, 99, 100, 101 and 200, a page after the last is empty, two identical searches give the same order;
- **fetch by id beyond the window:** 450 ids in chunks of 150 → all 450; 201 ids in one request → 200 (the documented server bound); by source identity → found.

Method-choice stability at scale: not re-run at 5,000 in Round 7 — the identity matching is unchanged since Round 5 (`7a7b6c3b`, covered by `SourceDrivenPlanningTests.MethodContinuity`, which passes); Round 7 changed no identity code.

## R7.4 Performance (isolated PostgreSQL, Debug build, this workstation; guard thresholds, not benchmarks)

| Measurement | 2,000 scenarios | 5,000 scenarios | 5,000 (multi-module fixture) |
|---|---|---|---|
| Discovery (PostgreSQL, store) | 691 ms | 1,478 ms | 831 ms |
| Complete counts (`discover/counts`, with work queues) | 271 ms | 395 ms | 369 ms |
| Server search (one page) | 1 ms | 7 ms | ≤ 3 ms (max over all filters) |
| Read stored discovery (`LastAsync`) | < 1 ms (cache) | < 1 ms (cache) | – |

Growth from 2,000 to 5,000 is roughly linear in discovery and sub-linear in counts; nothing approaches the guard thresholds (120 s / 30 s / 10 s).

## R7.5 Regression

| Suite | Result |
|---|---|
| Backend: 5,000 fixture, performance 2,000/5,000, D1, all `SourceDrivenPlanningTests` | 45/45 |
| Backend: discovery, scenario-centric planning, plan suggestions, hierarchical plans | 106/106 |
| Frontend: discover, Manual/Technical Testing, import, versioning, large plan (incl. U1 tests) | 503/504 — the 1 is a path-dependent stylesheet test (reads `wwwroot` relative to the test output, outside the repository in the isolated run) |
| Isolated browser regression (built with the Round 7 code) | 49/50, the one a timing flake that passes alone (see R6.6) |

## R7.6 Remaining risks and limitations

- **L2 (disclosed, not fixed):** filters other than area/type/story/requirement/priority/level/module do not reach beyond the 2,000 window in the scenario list; the page says which. The server already runs the page's engine for `discover/counts`, so a full-filter server search is possible; it needs the work-queue/plan enrichment on the server for the queue/status/plan filters (larger change — proposed as a follow-up, not done in Round 7).
- **Server per-request id limit (200)** stays; the only client caller now chunks below it. A new caller must chunk too (documented on `Pick` and `DiscoveryIdChunk`).
- Performance figures are from a Debug build on one workstation; they guard against pathological growth, not production latency.
- Browser large-data journey: **not run in Round 7.** A dedicated browser journey over a 5,000-scenario import (KPI tile → drill-down → paging in the real UI) is not yet written; the large-data behaviour is verified through the controller on PostgreSQL above, and the window/beyond-window UI paths by the existing browser journeys (2,300 scenarios, Round 2). Proposed as the first task of the next round.

## R7.7 Commits (local checkpoint 2026-11-29, not pushed)

1. `fix(discovery): fetch every scenario beyond the window, in chunks below the server limit` — `ManualTestingWorkspace.cs`, `ManualTestingWorkspaceLargePlanTests.cs`
2. `fix(discovery): remove the silent 600-operation cap on API contract candidates` — `TestScenarioDiscoveryService.cs`, `ApiContractCandidateLimitTests.cs`
3. `fix(ui): say how many more when a list is cut (limitations, sprint plans, integrations)` — `ManualTestingDiscover.razor`, `ManualTesting.razor`, `TechnicalTestingIntegrations.razor`, `DiscoverScopeAndActionTests.cs`
4. `test(scale): 5,000-scenario fixture with an independent oracle; performance at 2,000/5,000` — `SourceDrivenPlanningTests.LargeDataset.cs`
5. `docs(v4): Round 7 findings (still NO-GO)` — the report

Round 6 and Round 7 touch disjoint files and can be committed separately in either order.

## R7.8 Status: still NO-GO

Round 7's silent-loss defects (D1, D2, U1–U3) are fixed and verified with negative checks; open: DEF-V4-R6-02 (rule decided, implementation pending), L2 (disclosed limitation), the large-data browser journey.

---

# Round 8 (2026-11-29): version selection, complete filter parity and the 5,000-scenario browser journey

Scope rules kept: no persistent migration, no canonical-identity change, no historical data rewritten, no change to import-version relations or the document-lifecycle model, OpenSpec and normal App_Data untouched, nothing committed, pushed or merged.

## R8.1 Baseline and repository state

- Branch `008-traceability-first`, HEAD `05d9b801` (Round 7 docs), working tree clean at start; Rounds 6 and 7 are the local checkpoint commits `e1c8f1bf..fb20eb18` and `bc7ede70..05d9b801` (not pushed).
- Worktrees: the main checkout plus older scratch worktrees of other sessions and `BirkNext-OpenSpec` (not touched).
- All runs: isolated PostgreSQL databases (`birknext_sdp_*` for backend, `birknext_testrun_*` for the browser host), test App_Data under %TEMP%, own ports, own browser profile, builds in the session scratchpad (never the running development build).

## R8.2 DEF-V4-R6-02 — root cause and fix

**Product rule (2026-11-29):** the tester's explicit source-version selection decides which version is shown; the Target Environment decides where tests run and never silently overrides the selection.

**Root cause.** `ArtifactExplorerContext.CurrentScope` resolved: selected sample → explicit Explorer source → **the active environment's main import** → the current import. Once the environment was bound to an application, «Show this package» (`ProjectImportActivation.UseAsCurrent`, which sets `CurrentProjectImportId`) changed nothing the testing pages read: every page (Testoversikt, Finn og forstå, Technical Testing, the plan pages, `ManualTestingWorkspace.ProjectKey`) reads `CurrentScope`, which stayed on the environment's import. The existing notice (`EnvironmentBoundElsewhere`) covers only another APPLICATION, so a different VERSION of the same application was overridden silently.

**Fix (`ArtifactExplorerContext`).**
- When the current import is another version of the environment's main import — the explicit «Ny versjon» links of Round 6 (`ImportVersioning.VersionLine`) — it takes the main import's place in the environment project. The project's other sources (documentation bindings, supplementary packages) stay as they are, and other versions of the line still contribute nothing (Round 6 `CurrentVersions`).
- Keys are import ids; names are never compared (every version of the test fixture has the same package name).
- A package whose relation is unknown is never read as a version (Round 6 requirement). The environment's version stays shown, and the page says so.
- New `EnvironmentVersionConflict` (environment, shown import, environment import, chosen import, `SelectionShown`). It is null when the versions agree, no environment is bound, another application is current (`EnvironmentBoundElsewhere` covers that), or a Sample Project / single-source view is shown.

**Warning (Norwegian, `TestingWorkspaceHeader`, on every Manual/Technical Testing page):**
- `twh-version-conflict` (role alert): «Du ser versjonen du valgte: … Testmiljøet … er knyttet til en annen versjon: … Tester kan ikke kjøres i dette miljøet før versjonene stemmer», with links to Project Import and to the environment settings.
- `twh-version-unknown` (role status): the chosen package's relation is unknown, so the environment's version is shown.

**No execution against the wrong source:** «Start testkjøring» (`ManualTestingRun`) and «Registrer resultat» (`TechnicalTestingPlans`) are disabled while the shown version differs from the environment's. The start and save handlers refuse too, so a stale click cannot bypass the check.

**Unchanged:** imports, relations, the environment binding, plans, cases, method choices and execution history. Reading the state writes nothing (asserted).

Tests (`EnvironmentVersionSelectionTests`, 11), all pass:
- explicit older version;
- explicit current version;
- compatible environment;
- newer version chosen while the environment runs the older one;
- environment switch (bound to the other version, to none, back);
- application switch;
- unknown relation (no silent override);
- supplementary source;
- single-source view;
- no data change;
- `UseAsCurrent` plus a saved-workspace round trip (reload).

Negative check: with the rule disabled, 5 of the 11 fail. `TestingWorkspaceHeaderTests` has 3 new tests for the Norwegian notices.

## R8.3 Remaining 2,000-window filter inventory (audit before editing)

Finn og forstå's actual filters (`ScenarioBrowserPresentation.Filter`, the controls `mtd-*` on `ManualTestingDiscover.razor`). The complete stored population is always available on the server (`ScenarioDiscoveryStore`); the page holds the first 2,000 (`MaxCandidates`) plus anything fetched by id.

| Page | Filter | Backend before | Filtering before | Total semantics expected | Truncation before | Fix | Regression test |
|---|---|---|---|---|---|---|---|
| Finn og forstå | text, area, type, story, requirement, priority, test level | `GET discover/search` (`ScenarioSearchFilter`) | server, beyond the window | every match in the population | none (Round 7 verified) | now the same engine as the rest (`discover/query`) | R8 backend, browser H/I |
| Finn og forstå | work queue (arbeidskø) | none | window only | every scenario of the queue | **silent beyond the window (named «not applied»)** | server: page engine with work queues | backend states; bUnit `V4_R8_a_plan_status_or_queue…` |
| Finn og forstå | status (forberedt …) | none | window only | per scenario status | **beyond: not applied** | server | backend (engine parity) |
| Finn og forstå | Manuell / Teknisk / Alle view (method choices) | none | window only | relevance after the reviewers' choices | **beyond: «skjuling av tekniske forslag» not applied** | server with the page's enrichment (choices by source identity) | backend views; browser R/M/L |
| Finn og forstå | scenario type, implementation status, approach, automatic tests | none | window only | per scenario | **beyond: not applied** | server with enrichment | backend (engine parity) |
| Finn og forstå | test plan status (in/not in a plan, archived, in/not in the chosen plan) | none | window only | from saved plans (work queues) | **beyond: not applied** | server with work queues | backend plan states; browser I |
| Finn og forstå | «Velg testplan» choices | – | plans of window items only | every active plan of the discovery | **a plan whose scenarios all lie beyond the window was not offered** | from the complete work-queue view | backend (plan beyond the window) |
| Finn og forstå | Testoversikt identities (KPI/drill-down hand-over) | `discover/candidates` (by id) | fetched by id, filtered locally | exactly the handed-over identities | none since Round 7 (chunked) | server query leaves held ones out (no duplicates) | backend identities state |
| Finn og forstå (without a filter) | default view | none | the beyond section appeared only with words or a property filter | the rest of what the current view shows | **the default view (queue + hidden technical) showed only the window** | the rest is always queried when the population is larger | bUnit `V4_R8_an_incomplete_population_always…` |
| Testoversikt | KPI tiles, bars, rows, drill-downs | `project/overview`, `discover/counts` | complete on the server | complete | none | – | browser B/K |
| Technical Testing | technical population | `discover/last?focus=technical` | complete (no window) | complete | none | – | browser C |
| Manuell E2E | population | `focus=manual-e2e` | complete | complete | none | – | existing |
| Plan → «Legg til scenarioer» | module, level, priority, text | `discover/search` | complete for these filters (the dialog has no others) | complete | none | – | existing |

## R8.4 Server-side filter design

- **One engine:** `POST discover/query` runs the page's own `ScenarioBrowserPresentation` (Items → Enrich → Apply; the same source file is compiled into the API) over every scenario beyond the window (`TestScenarioDiscoveryEngine.Beyond`, the window's stable order). `discover/counts` and `discover/query` now share one item builder (`PageItemsAsync`), so a KPI and its list cannot read different things.
- **Request:** the discovery the page shows (another one gets 409, never another version's scenarios), the complete filter, the page's enrichment (method choices by source identity, scenario types, requirement texts, story status, test-link decisions), whether work queues are used, `Skip`/`Take` (1–200), and `Held` (scenarios beyond the window the page already holds, left out so nothing is listed twice).
- **Response:** one page of scenarios plus the exact total. Predicates run before paging, the total never depends on the page size, and only the page's scenarios are returned (40 per «Vis flere»).
- **No cache:** each request reads the stored discovery and the work queues afresh, so nothing can mix applications, versions, scopes, method choices or users.
- **Database filtering:** not used. The population is one stored discovery document, read once per request (already a single DB read); per-scenario predicates depend on enrichment that does not exist in the database. A database-side design would need a persistent migration (not done; not needed at 5,000, see R8.9).
- The page always queries the rest when the population exceeds the window. The «Ikke brukt på disse treffene» notice is gone; it now says «Alle filtrene gjelder også her».

## R8.5 Backend oracle (5,000 scenarios, extended)

`SourceDrivenPlanningTests.CompleteFilter.cs`, through the real pipeline on a fresh migrated PostgreSQL test database. Round 7's generator, extended with:
- Teknisk choices for the first 1,999 review scenarios, Begge for the next 2, explicit Manuell for the next 50 (Teknisk view = 2,001, straddling the window);
- a saved plan with Gamma scenarios beyond the window and review scenarios in it;
- a Testoversikt identity subset on both sides of the window.

Expected identities come from the text the generator wrote. PASS for the 11 states:
- the three views;
- plan status in, not in, and in the chosen plan;
- identities;
- Teknisk × in plan;
- Manuell × Gamma story × not in plan;
- text in the Teknisk and Manuell views.

Each state was checked for 0 missing, 0 extra and 0 duplicate identities across window plus server query. Further checks:
- paging at 1/40/199/200 returns the same order, and a page after the last is empty;
- held scenarios are never returned again;
- a different discovery is refused with 409;
- KPI = window + query for each state.

Negative check: with the server ignoring the formerly window-only filters, the test fails at its first state with an extra identity.

## R8.6 5,000-scenario browser evidence

`LargeDatasetBrowserJourney.LARGE_5000_scenario_browser_journey_with_exact_identities` runs in the isolated host (test PostgreSQL `birknext_testrun_*`, test App_Data, own ports and browser profile).
- **Fixture:** the Round 7 generator's shape, imported through the real Project Import page:
  - Alpha/001-intake: stories of 1, 24, 25, 26, 99, 100, 101;
  - Alpha/002-review: 2,124;
  - Beta/001-billing: 2,000;
  - Gamma/001-archive: 500.
- **Tokens:** every scenario carries a unique token («KEP-R1-2123»).
- **Comparison:** every check compares the exact token sets read from the page (window list plus the matches beyond it, every «Vis flere» page) against the generator. That means 0 missing, 0 extra and 0 duplicate identities; counts alone are never accepted.
- **Readiness:** waits on the page's own markers and the `discover/query` response, never on fixed sleeps.
- **Evidence:** `large-journey.json` in the run's evidence folder.

| Step | Result |
|---|---|
| A Import of 5,000 scenarios | PASS |
| B Testoversikt KPI = 5,006 (5,000 + 6 uncovered requirements); priority bars P1/P2/P3 = the generator | PASS |
| G Scope: module Gamma (502) → module Alpha (2,502) → specification Alpha/002-review (2,125) → back to the project (5,006) | PASS |
| H Text filters on Finn og forstå: Gamma (500, all beyond the window), review 2000–2123 (124), billing 1900–1999 (100) | PASS, exact |
| I Combined filters: Gamma × P2 = 0, Gamma × P1 = 500; plan status «in an active plan» = 0 (beyond and in the window); «not in a plan» × text = 100 beyond the window | PASS, exact |
| N One specification (partial discovery of 2,125 > the window); review 2100–2123 = 24, all beyond the window | PASS, exact |
| D/E/F Teknisk, Begge and an explicit Manuell chosen on three scenarios beyond the window | PASS |
| R Teknisk view = exactly the Teknisk + Begge choices, never the Manuell one | PASS |
| M After a full reload: the same | PASS |
| C Technical Testing's project-wide technical population holds both technical choices, not the Manuell one | PASS |
| L Back (browser history) to Finn og forstå: the same | PASS |
| K Testoversikt P2 bar and drill-down = 2,123 (2,124 minus the Teknisk-only choice: Testoversikt is the manual view, `ManualTestingOverviewPresentation.ForManual`) | PASS |
| P V2 imported as «Ny versjon»: the method choices follow by source identity | PASS |
| Q Environment bound to Kepler; V1 shown explicitly → the requests carry V1's import key and the warning names V1 (`import-16a5b1…`) against the environment's V2 (`import-95318271…`); V2 shown → no warning | PASS |

`LARGE_2000_scenario_browser_measurements` covers one 2,000-scenario specification («Telescopium»): import, Testoversikt cold and warm, Finn og forstå, and one text filter with exact identities. PASS.

**Harness corrections made while getting the journey to pass** (none were product defects):
- «Flere filtre» was not opened by the journey, and the wrapper swallowed the resulting timeout. The action's own timeout now propagates.
- A list control lay under the detail drawer. It is now pressed directly, as in the existing journeys, and the drawer is closed with «Lukk».
- The P2 oracle missed the documented rule that Teknisk-only scenarios leave the manual view.

## R8.7 Exact identity reconciliation

- **Backend** (`SourceDrivenPlanningTests.CompleteFilter`, PASS): 11 filter states, each with window + server query = the generator's identities, scenario for scenario.
  - Further checks: paging at 1/40/199/200 returns the same order; held scenarios are never returned again; another discovery gets 409; the KPI = window + query for each state.
  - Negative check: with the server ignoring the formerly window-only filters, the test fails at its first state.
- **Browser** (R8.6): every filter step compares token sets, never counts. The only count comparison is the P2 bar against its drill-down count; listing 2,123 drill rows was impractical (R8.6 K).

## R8.8 Method-choice persistence

Teknisk/Begge/Manuell choices made on scenarios beyond the 2,000 window persist across:
- the Teknisk view;
- a full reload;
- Technical Testing's population (read on the server from the persisted decisions);
- browser back;
- a new version of the application (V2, by source identity).

Browser R8.6 D–R/M/C/L/P: PASS. Backend: Round 5's `SourceDrivenPlanningTests.MethodContinuity` passes in the 917-test run.

## R8.9 Source-version consistency and execution blocking

- **Version selection:** the explicitly chosen version is shown, and the environment never overrides it silently. Unit tests: R8.2. Browser: R8.6 Q and `VersionSwitchingJourneys` (full regression PASS).
- **Execution blocking in the browser** (`ExecutionBlockingJourney`, its own isolated run with `BIRKNEXT_ISOLATED_MANUAL_EXECUTION=1`, build `d1dbdee1`): **PASS**. Fixture «Lumen» V1 → V2, one plan per version, each with a manual and a technical case.

| State | «Start testkjøring» | Block message | Header warning | «Registrer resultat» |
|---|---|---|---|---|
| V2 shown, environment on V2 | enabled | – | – | offered |
| V1 shown explicitly, environment on V2 | **disabled** | **shown** | **shown** | **replaced by the block notice** |
| Back to V2 | enabled | – | – | (offered) |

In the default isolated run, execution in BirkNext stays off. There the journey reports SKIPPED, which counts as NOT VERIFIED, never PASS.

### P1 RELEASE BLOCKER: execution blocking is not enforced on the server

The block exists only in the browser. The environment binding is held in the browser's own settings (localStorage), so the server has no authoritative environment or version information. A request from another client, or directly to the API (`POST api/manual-test-runs` starts a run, `PUT api/manual-test-runs/{id}` records its steps, `POST api/test-plan-suggestions/drafts/{id}/execution` records a scenario result), can still start a run or record a result against a source version the environment does not run. **This is not a complete solution.** It is recorded as a P1 release blocker and is the first task of Round 9.
- **Server must decide:** with an authoritative environment identifier and version relationship, the server must refuse to create or update an execution result for an incompatible application/source version, whatever the client. It must never trust a browser's claim that two versions are compatible.
- **Required negative API test:** an incompatible execution is rejected, and no execution record is created.

## R8.10 Performance

**Discovery query (backend, PostgreSQL, 5,000 scenarios):** one `discover/query` page takes at most 606 ms; walking every page of a state takes at most 7.3 s (`r8-5000-complete-filter.json`).

**Critical path of the slow specification view** (trace of the run before the fixes, about 70 s of the 85 s step):
- **Server and network:** about 5 s.
- **Browser:** about 59 s:
  - restoring the workspace after a full page load (12 s);
  - reading the 4.56 MB `POST discover` answer (7.4 s), then downloading and reading the identical 3.86 MB result again via `GET discover/last` (6 s);
  - building and rendering the rows and enrichment (33 s).

**Repeated requests (cause found in code, R8.4):**
- `discover/counts` was sent 22 times: `Recompute()` runs after each independent async completion (load, grouping, an opened match, grouping save, story status) and asked again even when nothing it depends on had changed.
- `project/overview` was sent 13 times: Testoversikt reloads everything, including the 2.27 MB overview, on every `ICurrentWorkspaceProjection.Changed` notification (artifacts, scope, saves). One change often notified twice, so identical requests were in flight together.

**Fixed (commit `70f321ac`):**
- Counts and the beyond-window query are requested once per effective request and data revision: in-flight duplicates are shared, older answers dropped, and grouping/status changes still refresh because they change the enrichment.
- A fresh `POST discover` answer is used instead of downloading it again (only for the exact selection scope).
- Adding scenarios to a plan now refreshes the counts and keeps the method choices (they were stale before).
- Tests: `DiscoverCompleteCountsTests`, `DiscoverScopeAndActionTests`.

**Browser timings, 5,000 scenarios** (Debug build, one workstation). The machine's load differed between runs (Testoversikt alone took 4.8–15.9 s), so each run is also normalised to its own Testoversikt load:

| Run (build) | Testoversikt | Finn og forstå, project | One spec, cold | Reload | Same spec, warm (in-app) | Cold ÷ Testoversikt | Reload ÷ Testoversikt |
|---|---|---|---|---|---|---|---|
| Before the fixes | 15.7 s | 57.4 s | 83.5 s | 89.0 s | – | 5.3 | 5.7 |
| After, full regression | 4.8 s | 14.3 s | 22.7 s | 25.5 s | 16.1 s | 4.7 | 5.3 |
| After, rerun `d1dbdee1` | 15.9 s | 15.2 s | 78.8 s | 89.5 s | 54.1 s | 4.9 | 5.6 |

- **Request fixes:** under comparable load, the cold specification view improved by about 6% and the reload did not change. The fixes remove redundant server and network work, but they do not change what the user waits for. (An earlier statement in this round, «85 s → 23 s», compared runs under different load and was wrong.)
- **Warm repeat visit:** the same specification visited in-app (no full page load, no app restart, stored discovery) still takes 3.4× the Testoversikt load. **The dominant cost is browser-side rendering and processing of thousands of rows.** This is recorded as a separate performance task (R8.12).
- **Payload:** the largest single payload is `discover/last` at 3.9 MB for the 2,000-candidate window.
- **Browser memory:** the JS heap was sampled at 254–491 MB.
- **NOT VERIFIED:**
  - server memory;
  - database query time per request (only backend test timings);
  - request counts after the fixes in the browser (proven by the frontend tests only);
  - a Release-build comparison (the isolated browser runner builds Debug only).

## R8.11 Test results

All results name their build.
- **Backend:** planning, discovery and scenario-centric suites at code equal to `70f321ac`, **917/917 PASS**. This includes Round 6 concurrency, Round 7 5,000 and Round 8 complete filter. Product backend code is unchanged since then.
- **Frontend** (complete suite, isolated build outside the repository, `d1dbdee1`): 10,050 runs (`[Theory]` rows counted individually).
  - Run 1: **10,050 PASS**.
  - Run 2: 10,049 PASS and 1 FAIL in `FrontendQualityEvidenceFreshnessTests.While_the_evidence_loads_…`, an existing test with bUnit's default 1 s wait that timed out under load. Unrelated to Round 8. It also failed once earlier in the same way as `SpecComparisonPanelSaveTests` (explicit 1 s wait).
  - Before the test-path fix (`56652140`, cherry-picked from `ff520f66`): 192 of 10,048 runs failed.
    - 190 failed on repository paths when built outside the repository.
    - 1 was an intermittent Round 8 test.
    - 1 showed the same instability.
  - The path fix revealed two inventory gaps, `mto-plan-open-more` (Round 7) and `ssp-saving` (Round 4), now registered with a behaviour test.
  - Three intermittent Round 8 tests now raise events on the renderer's dispatcher (`StableEvents`): 38/38 five times in a row.

## R8.12 Full browser regression

**Full regression**, built from the working tree equal to `70f321ac` plus `56fbd5ce` except the execution-blocking journey, host opt-in and shared binding helper: **50 PASS, 2 FAIL, 1 SKIPPED** (56 min).
- **FAIL `SCOPE_clearing_the_module_persists_across_reload_on_both_overviews`:** a test-isolation defect introduced by Round 8. The new 2,000 journey imported «Corvus», which `ScopePersistenceJourneys` also imports in the shared host. Fixed in `d1dbdee1` (fixture «Telescopium»).
- **FAIL `STALE_01_a_newer_import_is_announced_and_a_stale_selection_never_widens`:** the trace shows «Show this package» clicked and a new page loaded *before* the workspace save. No `auto-save` request was sent, so the older import was restored. Probable cause: the documented DEF-V12-01 save race, exposed by Round 8's slightly heavier pages. A harness defect, not a product defect (the stale notice itself appeared correctly). Fixed in `d1dbdee1` (`ClickAndWaitForSaveAsync`).
- **SKIPPED `M2LB_real_archive_…`:** the real M2LB archive is not available (`BIRKNEXT_M2LB_ARCHIVE` not set): NOT VERIFIED.

**Targeted rerun at `d1dbdee1`:** `SCOPE_…`, `STALE_01_…`, `LARGE_5000_…`, `LARGE_2000_…` **4/4 PASS**. `ExecutionBlockingJourney`, separately: **1/1 PASS**.

**NOT VERIFIED at `d1dbdee1`:** the other 46 journeys. They passed on the full-regression build; since then only test code changed (fixture name, the STALE-01 wait, the execution-blocking journey and its opt-in), with no product code change. A complete regression at the final HEAD remains to be run.

## R8.13 Remaining defects and risks

- **P1 blocker:** no server-side enforcement of execution blocking (R8.9). First task of Round 9.
- **Rendering bottleneck:** about 3–5× the Testoversikt time for a 2,000-row specification, even warm in-app. Most of the time is spent in the browser.
- **Testoversikt invalidation (agreed design, separate task):**
  - reload only when a change affects data the displayed figures use;
  - share identical in-flight requests;
  - never let an older response replace newer data.
- **Unknown relation:** for a chosen package whose relation is unknown, the environment's version is shown with a notice. That is by the Round 6 rule; the tester must re-import it as «Ny versjon» to make it selectable as a version.
- **Positive verification still on the release checklist:**
  - positive REST/GraphQL/integration E2E;
  - cross-module E2E attribution;
  - the remaining Technical Testing journeys.
- **Existing intermittent frontend tests** with fixed 1 s waits: `FrontendQualityEvidenceFreshnessTests`, `SpecComparisonPanelSaveTests`.

## R8.14 Commits (local, `008-traceability-first`, not pushed)

| Commit | Content |
|---|---|
| `ae449e80` | fix(explorers): explicit source version shown; environment never overrides silently; run/record blocked on conflict (DEF-V4-R6-02) |
| `70f321ac` | feat(discovery): complete filter beyond the window (`discover/query`); counts/query once per effective request; POST discover reused |
| `56fbd5ce` | test(browser): 5,000 journey, 2,000 measurements, execution-blocking journey (opt-in) |
| `d448509f` | test(manual-testing): `mto-plan-open-more` in the interaction inventory + behaviour test |
| `6de94e48` | test(discovery): first fix of the intermittent Round 8 tests (replaced by `a9721362`) |
| `56652140` | fix(tests): resolve repository sources from isolated build locations (cherry-pick of `ff520f66`, branch `task/frontend-test-path-hardening`) |
| `a9721362` | test(discovery): StableEvents (events on the renderer's dispatcher); `ssp-saving` in the inventory |
| `d1dbdee1` | test(browser): unique fixture name for the 2,000 journey; STALE-01 waits for the save |
| (this report) | docs(v4): Round 8 findings |

## R8.15 Status: still NO-GO

Round 8's goals are verified. Explicit version selection works, and the environment cannot silently override it. Every Finn og forstå filter uses the complete population, with exact identities at 5,000 in backend and browser. Method choices persist. No silent truncation was found.

V4 stays NO-GO because:
- execution blocking is not enforced on the server (P1);
- the full browser regression has not been run at the final HEAD;
- the rendering bottleneck remains;
- positive integration E2E verification is open.
