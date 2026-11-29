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
