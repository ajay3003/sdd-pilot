# Technical Testing V3: verifikasjon (2026-11-28)

Status: **NO-GO**. Se avsnitt 13.

> **Oppdatert i V4:** se `birknext-v4-reliability-verification-2026-11-28.md`.
> - Manuell E2E har nå en fullstendig populasjon (DEF-V4-01).
> - E2E-tallet som het «13 bekreftede flyter», er 13 scenarioer i 4 av i alt 14 logiske flyter.
> - Hele frontendsuiten og hele backendsuiten er kjørt.
> - DEF-V4-02 er åpen.

Alle resultater i dette dokumentet er kjørt på nytt i denne økten. Resultater fra tidligere økter er ikke gjenbrukt som bevis.

## 1. Git-utgangspunkt

- Gren `008-traceability-first`, HEAD `63fa0433`. V2 ligger i fem commits (`20522d0e`, `24bd3deb`, `29ce3e62`, `effdc37c`, `63fa0433`), og ingen av dem er pushet.
- V3 er ikke committet. Endrede og nye filer står i avsnitt 12.
- OpenSpec-worktreen (`BirkNext-OpenSpec`) er ikke rørt.
- Normal App_Data er ikke rørt, og ingen migrering er kjørt mot normale data.

## 2. Minnesikker kjøring

- Hver testkjøring ble startet gjennom `run-guarded.ps1` (ligger i scratchpad, ikke i repoet). Skriptet startet én kommando om gangen og målte ledig fysisk minne og minnet til prosessene kjøringen selv startet, hvert 5.–15. sekund. Hvis ledig minne hadde falt under 2,5 GB, ville bare den kjøringens egen prosesstre blitt stoppet. Det skjedde ikke.
- Byggingen kjørte på én node (`-m:1`), med `xUnit.MaxParallelThreads=2` i backend. Nettleserreisene ble kjørt med `-NoBuild` etter egen bygging.
- Bare én dotnet-test, én nettleser og én isolert vert kjørte om gangen.
- Første målrettede kjøring brukte standard parallell bygging. Da falt ledig minne til 3,3 GB (bygget brukte 6,8 GB), og etter det ble `-m:1` tatt i bruk. Den første B23-kjøringen gjennom løperen bygget også parallelt og falt til 3,75 GB.
- Den delte kompilatorserveren (VBCSCompiler, rundt 3,7 GB) ble ikke stoppet, fordi den deles med andre byggeprosesser.

| Kjøring | Varighet | Ledig ved start | Laveste ledige | Maks i egne prosesser |
|---|---|---|---|---|
| DEF-V3-01 backend (målrettet) | 190 s | 9,4 GB | 5,3 GB | 0,6 GB |
| DEF-V3-01 frontend (målrettet) | 49 s | 7,5 GB | 6,9 GB | 0,4 GB |
| IMP-01–IMP-20 | 41 s | 7,2 GB | 7,1 GB | 0,6 GB |
| Frontend, hele suiten (1) | 152 s | 9,9 GB | 8,1 GB | 1,6 GB |
| Frontend, hele suiten (2, med DEF-V3-02) | 243 s | 9,9 GB | 6,1 GB | 1,7 GB |
| Backend del 1 | 612 s | 10,1 GB | 6,3 GB | 2,3 GB |
| Backend del 2 | 139 s | 10,2 GB | 8,5 GB | 1,8 GB |
| B23 (isolert) | 77 s | 8,5 GB | 7,4 GB | 1,5 GB |
| TECH-B01–B12 (isolert) | 98 s | 8,8 GB | 7,5 GB | 1,8 GB |
| M2LB (isolert), kjøring 1 | 254 s | 10,0 GB | 6,9 GB | 3,1 GB |
| M2LB (isolert), kjøring 2 | 254 s | 8,4 GB | 7,2 GB | 3,3 GB |
| Testoversikt B01–B24 (isolert) | 678 s | 10,3 GB | 8,3 GB | 2,0 GB |

## 3. DEF-V3-01: fullstendig teknisk populasjon

**Status: RETTET for Teknisk testoversikt og Finn og analyser.**

- **Første tiltak (forkastet):** tekniske kilder først innenfor vinduet på 2 000 kandidater. Det er ikke nok, fordi et spesifikasjonsscenario med valget Teknisk/Begge, eller et som må klassifiseres, fortsatt kan falle utenfor vinduet.
- **Rettelse:** `focus=technical` er nå et filter på serveren, ikke et vindu (se arkitekturdokumentet, avsnitt 9.2).
  - Det har ikke noe tak, beholder lagret rekkefølge og gir eksakte tall (`Stored = Included + ExcludedManual`, pluss `IncludedByChoice`).
  - Svaret har ingen `NotKept`.
  - Siden sier fra hvis et svar likevel er avkuttet.
- **Tester:**
  - `TechnicalDiscoveryWindowTests`: 7 tester. De dekker 2 600 operasjoner (mer enn vinduet) i lagret rekkefølge, at Teknisk/Begge tas med uansett plassering, at Manuell på en teknisk kilde fortsatt sendes, og at det nyeste valget per identitet gjelder.
  - Frontend: `DEF_V3_01_*`, 2 tester.
  - `LastDiscoveryRevalidationTests`: 5 tester.
- **Ekte M2LB:** se avsnitt 9. Tallet som er sendt, er avstemt mot alle lagrede kandidater (`Stored` = summen av kildene).
- **Gjenstår:**
  - Manuell testing bruker fortsatt vinduet med spesifikasjon først, og der vises avkutting som før.
  - Manuell E2E i Manuell testing kan på store importer fortsatt mangle hybride flyter fra kilder som ikke er spesifikasjoner. Det er dokumentert, men ikke rettet.

## 4. DEF-V3-02: prosa tolket som scenario

**Status: RETTET, med en dokumentert begrensning.**

- **Rotårsak:** `SpecExplorerService.BddScenarioRe` matchet starten av ordet «Scenarios». Prosalinjen «Scenarios 1 and 2 are replaced by: **Given** …» (en revisjonsnotis i TjenesteService 005) ble dermed en scenario-overskrift med tittelen «s 1 and 2 are replaced by: …».
- **Rettelse:** regelen krever hele ordet `Scenario(?!\p{L})`. Det er ikke lagt inn noe filnavn, og prosa med «Given» blir ikke forkastet generelt.
- **Tester:** `SpecScenarioHeaderProseTests`, 4 tester. Én negativ test, og tre ekte overskriftsformer som fortsatt tolkes.
- **Begrensning:** erstatningsscenarioet i prosa blir ikke importert. Det er ikke et nummerert akseptansepunkt, og BirkNext utleder ikke scenarioer fra revisjonsnotater. Spesifikasjonsforfatteren må skrive det som et nummerert punkt.

## 5. Importkontinuitet, IMP-01 til IMP-20

**15/15 bestått** (`TestKindContinuityTests` 14, `V3_IMP_15_to_20` 1).

| Område | Resultat |
|---|---|
| Uendret scenario beholder Manuell/Teknisk/Begge (IMP-01–03) | Bestått |
| Endret forventet resultat beholder identitet og valg (IMP-04) | Bestått |
| Fjernet scenario forblir historikk; nytt scenario arver ingenting (IMP-05/06) | Bestått |
| Samme tittel eller US/FR med annen identitet arver ikke, og et annet dokument påvirkes ikke (IMP-07/08) | Bestått |
| Flyttet scenario følger bare med via en registrert tidligere identitet (IMP-09) | Bestått, med begrensningen beskrevet |
| Tvetydig identitet arves ikke (IMP-10) | Bestått |
| En annen applikasjon arver aldri (IMP-11) | Bestått |
| Ingen duplikater, ingenting lagres ved lesing (IMP-12) | Bestått |
| Det nyeste eksplisitte valget vinner, også «tilbake til forslaget» (IMP-13) | Bestått |
| Historisk import beholder egen tilstand (IMP-14) | Bestått |
| Kjeden mot PostgreSQL: valg, plan, teknisk testtilfelle, godkjenning og resultat per tilfelle følger med; en annen applikasjon er isolert (IMP-15–20) | Bestått |

I nettleseren (TECH-B12) ble et Teknisk-valg i v1 videreført til v2, der forventet resultat var endret. `InheritedFrom` peker til v1-importen.

## 6. Frontendregresjon

- **Kjøring 1** (uten DEF-V3-02): 9 990 bestått, 1 feilet, av 9 991. Feilen var `AuthenticatedTestingMethodTests.EditingTheEnvironmentPreservesAndLabelsTheOriginalRuntime`, en bUnit-feil (`UnknownEventHandlerIdException`, utdatert hendelseshåndterer).
- **Kjøring 2** (med DEF-V3-02): 9 994 bestått, 1 feilet, av 9 995. Feilen var `ProjectImportAnotherTests.BackFromThePreview_ReturnsToTheCurrentProject_WithoutLosingIt`, der `Find` kjøres uten å vente på rendering.
- Begge feilende testene består i den andre hele kjøringen og 3 av 3 ganger isolert. Ingen av komponentene er endret i V3. De er tidsavhengige og ustabile, og de er ikke rettet.

## 7. Backendregresjon (i deler, ikke hele backendsuiten)

- **Del 1:** TestPlanning, ProjectImport, TestIsolation, TestPostgresGuard, Specifications, ManualTestRun, StoryGrouping, LastDiscovery, TestCoverage og SpecExplorer. **821/821 bestått.**
- **Del 2:** Controllers, SourceAnalysis, TestEvidence, SystemUnderstanding, IntegrationJourneys og CriticalE2E. 976 bestått, 8 feilet og 4 hoppet over, av 988.
  - Alle 8 feilene kom av at kildetreet ikke ble funnet (`DirectoryNotFoundException …\scratchpad\BirkNext.Api`). Arkitekturtestene leter etter `..\..\..\..\BirkNext.Api` ut fra byggemappen.
  - Med en koblingsmappe (junction) til `backend\BirkNext.Api`: 9/9 bestått.
- **Ikke kjørt:** resten av backendsuiten, blant annet Target Environment, proxy, Browser Companion, FQR/AQR/IQR, Altinn og Schema Studio. De er ikke berørt av V3-endringene, men de er ikke verifisert i denne økten.

## 8. B23: tilbake/fram

**Mekanismen er bekreftet og reproduserbar. Det er ingen produktendring.**

- **Bevis:** `b23-navigation.json`. Et init-skript logger hver dokumentlasting og hver `popstate` i `sessionStorage`.
- **Ett tilbake eller fram inne i appen** (`history.go(±1)` og Playwrights `GoBack`/`GoForward`, 5 + 5 ganger):
  - Det kommer alltid **tre** `popstate`-hendelser: mål, tilbake til start og mål igjen.
  - Alt skjer i samme dokument (ingen ny lasting), `history.length` er uendret (3), og sluttadressen er riktig.
  - Alle 10 Playwright-stegene fullførte på 7–10 ms (målt med `WaitUntil=Commit`).
- **Årsak:** Blazor angrer og gjentar historiesteget når en `LocationChangingHandler` er registrert. Det er to registreringer i hele appen som alltid er aktive: `Services/NavigationProgress.cs` (navigasjonsindikatoren, fra oppstart) og `Layout/WorkspaceSaveIndicator.razor`.
- **Konklusjon:** hypotesen om at `WorkspaceSaveIndicator` alene er årsaken, er ufullstendig. Å fjerne bare den registreringen ville ikke endret noe.
  - Brukeren havner på riktig side. Det som synes utenfra, er de mellomliggende historiestegene, som påvirker testverktøy og alt som lytter på `popstate`.
  - En rettelse krever omlegging av `NavigationProgress`. Det bør være en egen oppgave.
- **Regresjonsdekning:** `B23NavigationDiagnostics` sjekker det brukeren ser (riktig adresse, ingen ny lasting, ingen nye historikkinnslag, Playwright fullfører innen 15 s). TECH-B09 kontrollerer tilbake/fram med identitetene i drill-down.

## 9. Ekte M2LB

**Kjørt to ganger i den isolerte verten. Kjøring 2: 1/1 bestått.**

Arkivet: `M2LB (9).zip`, 11 160 063 byte, SHA-256 `bbc3ec2b…1eea`. Arkivet ble kontrollert før start (feiler lukket). Ingenting fra arkivet ble kjørt. Brukerens normale M2LB-applikasjon og App_Data er ikke rørt.

- **Kjøring 1** feilet på en kontroll i selve testen («populasjonen inneholder spesifikasjonsscenarioer»). Den gjelder ikke for den tekniske populasjonen, fordi spesifikasjonsscenarioer er manuelle etter kilden.
- Kontrollen ble rettet til «spesifikasjonskilden har kandidater, og alle er utelatt som manuelle». Kjøring 2 besto.

### 9.1 Populasjoner (holdt fra hverandre, ikke én-til-én)

| Populasjon | Tall |
|---|---|
| Lagrede kandidater (alle kilder) | 2 260: specification 1 691, api-contract 457, ui-source 61, system-guide 24, integration-journeys 19, test-specification 8 |
| Teknisk populasjon (sendt, uten avkutting) | 502 (`Included`). 1 758 utelatt som manuelle etter kilden, 0 inkludert ved valg |
| Klassifisert teknisk | GraphQL 319, REST/API 138, Hybrid 30, Annen teknisk 15 |
| E2E | Bekreftet 13, kandidat 17, ikke E2E 472 |
| Integrasjon (kategori) | 0. Integrasjonsreisene klassifiseres som Hybrid/E2E |

Spesifikasjonsscenarioene er 1 691, mot 1 692 før. DEF-V3-02-rettelsen fjerner prosascenarioet. Tallet stemmer nå med den uavhengige gjennomgangen: 756 nummererte akseptansescenarioer som ikke er strøket, pluss 935 kandidater fra FR-er og dokumenter uten scenario.

### 9.2 Avstemming per lag

- **A. Kilde → import, kontrakter: eksakt på identitet.**
  - Den uavhengige gjennomgangen har 406 GraphQL- og OpenAPI-operasjoner i 31 skjema- og operasjonsfiler pluss OpenAPI-filene. BirkNext har 406 operasjoner, alle 406 er like på (fil, operasjon), 0 mangler og 0 er ekstra (`reconcile.py`).
  - I tillegg har BirkNext 51 kandidater for avvisning uten gyldig tilgang. Det er operasjoner som deklarerer sikkerhet og 401/403.
- **A. Kilde → import, spesifikasjoner:** 1 691 spesifikasjonskandidater. Etter DEF-V3-02 stemmer de nummererte scenarioene med gjennomgangen (756).
- **B. Import → klassifisering:** hver kandidat er skrevet ut med kategori, E2E-status og manglende bevis (`m2lb-discovery.json`).
  - Kontraktoperasjonene er klassifisert som REST/API eller GraphQL ut fra kontrakttypen: 138 + 319 = 457.
- **C. Klassifisering → dashbord:** alle tall på dashbordet er lik tellingen av den lagrede klassifiseringen. Den er beregnet i testen, ikke av sidekoden: E2E bekreftet 13, kandidat 17, API 138, GraphQL 319, integrasjon 0, må avklares 0.
  - Ingen `ttd-partial`, ingen brudd på isolasjonen og ingen 5xx-svar.
- **D. Dashbord → drill-down, identiteter:** verifisert som identitetssett i testdataene (TECH-B03/04). For M2LB er det **ikke** gjort per identitet i nettleseren, bare tall og lagrede identiteter. Dette laget er derfor **IKKE VERIFISERT** for M2LB.
- **E2E på flytnivå:** koblingen er gjort manuelt på titler og er ikke automatisert.
  - BirkNext bekrefter 4 flyter: Periodeavslutning (6 steg), Rapportmottak (5 steg), Gyldig rapport og Utdanningsendring.
  - Gjennomgangen bekrefter 6 flyter. BirkNext bekrefter B2, B3 og B4 av dem.
  - B1 (Inngrep-hendelse) og B5 (Leselogg) står bare som kandidater (TEST-E-01/E-03).
  - A1 (søk etter barn, manuell) er ikke E2E i BirkNext.
  - Ingen flyt er bekreftet av BirkNext uten også å være bekreftet i gjennomgangen. Forskjellen kommer av regelen: bekreftet krever registrert kjøring.

### 9.3 Ytelse (kjøring 2, hvert API-kall målt i nettleseren)

| Fase | Veggtid | API, sum (antall kall) | Største kall | Resten (nettleser, WASM og rendering) |
|---|---|---|---|---|
| Import | 182 s | 145 s (39) | `commit` 129 s (kildeanalyse på serveren), `preview` 7,4 s (13 MB svar) | ca. 37–45 s (sidevent og oppstart) |
| Finn og forstå | 23 s | 5,2 s (27) | dokumentpakke 23 MB (to ganger), `discover` 10 MB svar | ca. 18 s |
| Teknisk testoversikt | 13 s | 3,4 s (31) | `technology-coverage` (3 kall), dokumentpakke 11,5 MB | ca. 10 s (inkludert full oppstart av WASM etter `Goto`) |

- Klassifisering av 502 kandidater i .NET tar under 1 ms. Klassifiseringen er derfor ikke flaskehalsen.
- **Forskjell fra V3-målingen tidligere i dag** (587 s, 88 s og 41 s for samme arkiv): årsaken til forskjellen er ikke fastslått. Den første målingen ble gjort i en tidligere fase av økten, under annen belastning. Målingene varierer mye mellom kjøringer og må gjentas på en rolig maskin før de brukes som grunnlinje.
- **Konklusjon:**
  - Importtiden domineres av kildeanalysen på serveren (`commit`).
  - Sidene domineres av tid i nettleseren (WASM) og store nyttelaster: 11,5 MB dokumentpakke som hentes flere ganger, 10 MB discovery og 13 MB forhåndsvisning.
  - Dette kan ikke løses trygt i V3 og bør bli en **egen ytelsesoppgave**. Mulige tiltak er å bufre dokumentpakken, svare uten dokumentinnhold og ikke laste hele discovery-svaret på hver side.

## 10. Tekniske nettleserreiser

- **Testdata:** `TechnicalTestingFixture`.
  - «Eridanus» (pakket i en mappe, med en minimal .NET-kilde): Ordering har en OpenAPI-kontrakt (3 operasjoner), Shipping et GraphQL-skjema (3 operasjoner), og hver modul har en spesifikasjon.
  - «Eridanus» v2: forventet resultat er endret for ett scenario.
  - «Fornax»: bare dokumenter.
  - Fasiten er operasjonene som er deklarert i kontraktteksten.
- **Resultat:** `TechnicalTestingBrowserJourneys`, **1/1 bestått, 12 steg**. Bevis: `tech-journeys.json`.

| Steg | Kontroll | Resultat |
|---|---|---|
| TECH-B01 | Kilde → import: hver deklarerte operasjon er nøyaktig én kandidat i sin fil, og populasjonen er fullstendig | Bestått |
| TECH-B02 | Dashbord, hele prosjektet: REST 3 og GraphQL 3, ingen «ufullstendig», populasjon vist | Bestått |
| TECH-B03/04 | Drill-down REST og GraphQL: identitetssett lik fasiten | Bestått |
| TECH-B05/06/07 | Modul Ordering (3/0), Shipping (0/3) og nullstilt utvalg (3/3) | Bestått |
| TECH-B08 | Ny lasting av siden gir samme tall | Bestått |
| TECH-B09 | Tilbake/fram: dashbord, deretter samme drill-down-identiteter | Bestått |
| TECH-B10 | Teknisk-valg på et spesifikasjonsscenario: kommer inn i populasjonen (`IncludedByChoice` = 1) | Bestått |
| TECH-B11 | Bytte applikasjon (Fornax 0/0) og tilbake (3/3) | Bestått |
| TECH-B12 | Ny versjon: valget følger med ved endret kilde, og kontraktidentitetene er stabile | Bestått |

Disse dekker bare en del av planen TECH-B01–B68. **Ikke laget eller kjørt:**
- utvalg på spesifikasjons- og dokumentnivå i teknisk testing
- ugyldig utvalg
- E2E på tvers av moduler
- bekreftet E2E og E2E-kandidat
- integrasjonsforslag (journeys/meldinger)
- redigering av teknisk testtilfelle og lagring av tekniske felt
- validering av hemmeligheter i nettleseren
- testplaner og resultater per tilfelle med bevis i nettleseren
- Begge-valg som vises i begge arbeidsområdene
- duplikate visningsidentifikatorer

### 10.1 Regresjon av eksisterende Testoversikt-reiser

`TestOverviewBrowserJourneys` (B01–B24, med DEF-V12-01 og B23): **44/44 bestått** på 10 min 32 s i den isolerte verten, med V3-endringene (spec-tolkning, Finn og forstå og arvede valg).

## 11. Isolasjon i nettleserverten

- Hver kjøring bruker egen PostgreSQL-database (`birknext_testrun_<hex>`), midlertidig App_Data og ledige loopback-porter (aldri 5000/5001/5173/5097). Eksterne forespørsler blokkeres.
- Alle reisene sjekker `host.Violations` (tom) og at ingen svar ga 5xx.
- Brukerens normale BirkNext-instans er ikke stoppet eller rørt.

## 12. Endrede filer (V3, ikke committet)

Se `git status`.
- **Produktkode:**
  - `shared/StoryGrouping.cs`, `shared/TestScenarioDiscoveryContracts.cs`
  - `TestKindContinuityResolver.cs` (ny), `StoryGroupingService.cs`, `TestPlanSuggestionService.Overview.cs`, `TestScenarioDiscoveryEngine.cs`, `TestPlanSuggestionsController.cs`
  - `TechnicalDashboard.razor`, `TechnicalWorkList.razor`, `TechnicalTestingDashboard.cs`, `TestPlanSuggestionsApiService.cs`, `ManualTestingDiscover.razor`, `SpecExplorerService.cs`
- **Tester:**
  - `TestKindContinuityTests`, `SourceDrivenPlanningTests.MethodContinuity`, `TechnicalDiscoveryWindowTests`, `LastDiscoveryRevalidationTests`
  - `InheritedTestKindTests`, `SpecScenarioHeaderProseTests`, `TechnicalTestingSeparationTests`
  - Nettleser: `M2lbTechnicalImportJourney`, `B23NavigationDiagnostics`, `TechnicalTestingFixture`, `TechnicalTestingBrowserJourneys`, `TestOverviewBrowserSession`, `TestOverviewCaseSeeding`
- **Skript og dokumentasjon:** `run-testoverview-browser-verification.ps1` (`-M2lbArchive`), arkitekturdokumentet (avsnitt 9) og dette dokumentet.

## 13. GO/NO-GO

**NO-GO.**

| Akseptansekriterium | Status |
|---|---|
| DEF-V3-01 fullstendig rettet og verifisert | Rettet for de tekniske sidene; på ekte M2LB: 457/457 kontraktkandidater sendt, populasjonen avstemt mot alle 2 260 lagrede |
| Kildepopulasjonene er fullstendige | Kontrakter: 406/406 operasjoner på identitet; spesifikasjoner etter DEF-V3-02 stemmer |
| Importkontinuitet | Bestått (15/15 og TECH-B12) |
| Relevant frontend- og backendregresjon | Frontend bestått, bortsett fra 2 ustabile tester; backend bare i deler |
| Ekte M2LB-klassifisering verifisert | Dashbord = lagret klassifisering; E2E avviker fra gjennomgangen (3 av 6 bekreftet; forklart) |
| Tekniske nettleserreiser | 12 steg bestått; mesteparten av B01–B68 mangler |
| Identitetssett mellom dashbord og drill-down stemmer | Bestått i testdataene; M2LB bare på tall |
| Ingen kritiske feil på tvers av utvalg eller i dataintegritet | Ingen funnet i det som er kjørt |

Blokkerende: tekniske nettleserreiser mangler for E2E, integrasjon, testtilfeller, testplaner, utførelse og hemmeligheter; backend er bare kjørt i deler; ytelsen (avsnitt 9) er ikke god nok til daglig bruk.
