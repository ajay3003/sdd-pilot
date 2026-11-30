# BirkNext — audit av UI-regresjonstester og forbedringsmuligheter

**Dato:** 2026-11-30  
**Branch:** 008-traceability-first  
**HEAD ved audit:** 95929893 (Round 11 report: remove a duplicated summary pointer)  
**Formål:** Finne hvilke eksisterende tester som kan oppdage at UI-et er visuelt/strukturelt ødelagt etter refaktorering, forsøke sikker kjøring av relevante tester og dokumentere forbedringer.  
**Resultat:** UI-testene ble identifisert, men ingen test ble kjørt i denne auditten. Isolert restore feilet på manglende/offline NuGet- og .NET-pakker; eksisterende dotnet-prosesser gjorde delte build-output utrygge. Ingen kode eller UI ble endret.

## Sammendrag

BirkNext har mange frontend-tester, inkludert bUnit-tester for komponentmarkup/interaksjon, statiske CSS- og tilgjengelighetstester, og Playwright-baserte browser journeys. De kan avdekke manglende DOM-elementer, feil labels/aria, brudd på navigasjonskontrakter, noen fargekontrastfeil og enkelte ende-til-ende-flyter.

De fleste bUnit-testene måler imidlertid ikke faktisk layout. De rendrer komponenter i et test-DOM, men verifiserer normalt ikke nettleserens geometri, overlapp, skjulte elementer, viewport-tilpasning, typografisk hierarki eller visuell sammenheng. Browser journeys kan bruke viewport, screenshots og traces, men det er ikke det samme som automatiske visuelle sammenligninger. Det finnes derfor en sannsynlig blindflekk mellom «markup og handlinger virker» og «UI-et ser riktig ut».

Etter en UI-refaktorering kan testene passere selv om spacing, bredder, responsiv visning, klipping eller visuelt hierarki er dårlig. Det er ikke bekreftet at dette er årsaken til brukerens UI-problem; ingen test ble kjørt og ingen browser-visuell inspeksjon ble gjort.

## Baseline og sikker kjøring

Initial status ved kontroll:
- Branch 008-traceability-first, HEAD 95929893.
- To ucommittede/untracked filer ble observert: den forrige E2E-auditrapporten og E2EOwnershipMeasurementTests.cs. De er bevart.
- Flere dotnet-prosesser var aktive. Windows-prosesskommandoer kunne ikke leses (Access denied), så det var ikke mulig å bekrefte hvilke output-mapper de brukte.

Mens auditten pågikk ble tracked endringer observert i Manual Testing / scenario-grouping-filer: AddScenariosToPlan.razor, ScenarioGrouping.cs, TechnicalTestingDashboard.cs, ScenarioSearchFilter.cs, TestPlanStructure.cs, TestWorkClassification.cs og ScenarioGroupingTests.cs. Dette er endringer fra en annen aktiv sesjon, ikke fra auditten; de er inspisert kun med git diff og bevart urørt. De sentraliserer ModuleOf(DiscoveredScenario) for gruppe/filter/planstruktur og endrer E2E-label fra «Bekreftet» til «Kildebekreftet». Denne auditten kan ikke bekrefte at de kompilerer eller virker; de bør testes når aktiv sesjon er ferdig. De er ikke en generell visuell layoutrefaktor i diffen som ble sett.

Sikker, isolert testkommando forsøkt for relevante UI-testklasser:
- Prosjekt: AIAssisted/frontend/BirkNext.Web.Tests/BirkNext.Web.Tests.csproj
- Filter: NavMenuLayoutTests, NavigationWorkspaceTests, DashboardPageTests, ManualTestingManualE2ETests, DiscoverScopeAndActionTests, ContrastStyleTests, DashboardPresentationTests.
- Output/artifacts ble satt til unik temp-mappe for ikke å bruke repoets delte bin/obj.

Forsøk 1:
- Restore traff utilgjengelig nuget.org (NU1801).
- Restore manglet Microsoft.NETCore.App.Ref, Microsoft.AspNetCore.App.Ref og Microsoft.WindowsDesktop.App.Ref i de konfigurerte NuGet-kildene; output-mappen under C:\tmp var heller ikke tilgjengelig.

Forsøk 2:
- Brukte SDK 9.0.204 fra en unik temp-katalog og en NuGet-konfigurasjon uten eksterne kilder.
- Restore feilet med NU1100 for bunit 2.7.2, xUnit, FluentAssertions, Moq, MS Test SDK og WebAssembly-avhengigheter. Dermed startet ingen testhost.

**Testresultat i denne auditten: 0 tester kjørt.** Dette er en miljø-/restore-blokkering, ikke en testfeil og ikke et grønt resultat. Jeg gikk ikke videre med delte outputs eller eksisterende binærer fordi de er fra 27.–28. november og ikke representerer sikkert nåværende HEAD.

## Testinventar: hva dagens testtyper kan finne

| Testområde | Eksempler på eksisterende tester | Hva de kan oppdage | Hva de vanligvis ikke beviser |
|---|---|---|---|
| Side-/komponentmarkup (bUnit) | Pages/*UITests, DashboardPageTests, ManualTestingManualE2ETests, DiscoverScopeAndActionTests | Manglende paneler, feil tekst/knapper, feil data, hendelsesflyt, synlig state i komponentens DOM | Faktisk CSS-layout, elementstørrelse, overlapp, viewport-klipping eller reell browser-rendering |
| Navigasjon/layout-kontrakter | Layout/NavMenuLayoutTests, NavigationWorkspaceTests, ManualTestingViewTests, NavigationProgressTests | Rekkefølge/tilstedeværelse av lenker, aria-current, ekspanderte grupper, workspace-ruting | Om navigasjonen visuelt dominerer, bryter på liten skjerm eller konkurrerer med hovedinnhold |
| Styling-/CSS-kontrakter | Packaging/ContrastStyleTests, ScopedCssBuildConfigurationTests | Utvalgte tokenverdier, konkrete CSS-regler, scoped CSS-bundle-konfigurasjon | Global visuell regresjon, layoutflyt, komponentenes faktiske computed style eller kontrast på alle states |
| Tilgjengelighet | AccessibleDialogTests, WcagArchitectureTests, WcagAssessmentTests, AccessibilityNormalizerTests | Dialogsemantikk, aria/keyboard-kontrakter, vurderingsregler og enkelte WCAG-funn | Full praktisk keyboard-/screen-reader-opplevelse eller all tilgjengelighet i publisert app |
| Browser journeys | backend/BirkNext.Api.Tests/BrowserVerification/* og frontend/BirkNext.Web.PlaywrightTests | Reelle ruter, browser-hendelser, navigasjon, scope, planlegging og kjøring; screenshot/trace kan lagres ved feil | Visuell likhet mot godkjent design med mindre testen har eksplisitt screenshot-baseline/assertions |
| Source-/arkitekturtester | TestPaths.cs, WcagArchitectureTests, ScopedCssBuildConfigurationTests | Forbudte patterns, tilstedeværelse av stylesheet-regler, build-bundle-vakter | At den aktive hosten faktisk serverer den nye CSS-en eller at brukeren ser korrekt komposisjon |

### Konkrete coverage-observasjoner

- NavMenuLayoutTests tester mange faktiske navigasjonskontrakter, aria-attributter, workspace-filtering og active links. Det er god strukturell dekning, men ingen layoutgeometri.
- ContrastStyleTests dokumenterer utvalgte konkrete WCAG AA kontrastfarger/regler, ikke en generell visuell regresjonskontroll.
- AccessibleDialogTests kontrollerer dialogsemantikk og hendelser; det gir ikke dekning for layout i små viewport.
- Playwright-harnessen IsolatedBrowserHost kan ta screenshots/traces ved feil. Det er diagnostisk evidens; det gir ikke automatisk pixel-diff eller semantisk visuell godkjenning.
- Eksisterende browser-journies for Manual Testing, dashboard, tekniske flows og import verifiserer workflow; de er ikke dokumentert som generelle screenshot-baseline-tester.
- Det ble ikke funnet grunnlag for å si at en bestemt eksisterende test har feilet etter refaktoreringen. Testene ble ikke kjørt.

## Viktigste kvalitetsgap

### UI-01 — Ingen tydelig automatisk layout-/visuell regresjonsport
**Alvorlighet: Høy, bekreftet testgap.**  
Markuptester kan være grønne mens UI-et ser rotete ut. Det mangler i det inspiserte inventaret en etablert, godkjent screenshot-baseline med review av endringer for de viktigste sidene og viewportene.

**Konsekvens:** Stor CSS-/komponentrefaktorering kan endre layout uten at tester varsler.

**Forbedring:** Legg senere til et lite, stabilt visuelt kontrollsett for kritiske arbeidsflater. Baselines må være eksplisitt godkjent, og bildeendringer må reviewes; ikke auto-aksepter nye bilder i CI.

### UI-02 — DOM assertions forveksles lett med faktisk brukbarhet
**Alvorlighet: Høy, verifisert egenskapsbegrensning.**  
bUnit beviser komponentoutput i testmiljøet, ikke browserens layout, fontmåling, CSS-cascade eller mobilflyt.

**Konsekvens:** Tester kan bevise at en knapp finnes selv om den ligger under en sticky bar, er klippet eller er vanskelig å treffe.

**Forbedring:** Bruk browser assertions for synlighet, bounding boxes, scroll/overflow, focus, viewport og sticky-overlapp på noen få kritiske journeys. Behold bUnit for raske struktur-/state-tester.

### UI-03 — Responsive coverage er ikke systematisk synlig i testinventaret
**Alvorlighet: Høy, ikke verifisert som faktisk feil.**  
Ingen samlet oversikt over sider × viewport × kritiske states ble funnet i den avgrensede søkingen.

**Konsekvens:** Desktop-kontroller kan passere mens mobil/tablet blir overfylt eller navigasjon skjules.

**Forbedring:** En liten viewport-matrise (for eksempel bred desktop, laptop og smal mobil) for dashboard, Manual Testing, reviewdetaljer og dialoger. Test horisontal overflow og at primærhandlinger er tilgjengelige.

### UI-04 — CSS-kontrakttester er selektive og kan bli for skjøre
**Alvorlighet: Middels.**  
Eksakte substring-/tokenkrav kan oppdage bestemte kjente feil, men kan enten feile ved ufarlig refaktorering eller overse at computed style ikke tilsvarer forventningen.

**Forbedring:** Behold få kontraktsvakter for kritiske design tokens; suppler med browser computed-style/visual checks fremfor å utvide CSS-strengassertions massivt.

### UI-05 — Ingen tydelig «refaktor smoke» for de viktigste user journeys
**Alvorlighet: Middels.**  
Det finnes browser journeys, men dette auditforsøket kunne ikke kjøre dem, og aktuell dekning/helse på HEAD ble derfor ikke etablert.

**Forbedring:** Én kort Playwright smoke som åpner dashboard → Manual Testing → oppdagelse → klargjøring i isolert fixture; én teknisk/review-side. Bruk syntetiske data, ingen normal App_Data eller database.

### UI-06 — Feilrapportering og screenshot-eierskap bør være tydelig
**Alvorlighet: Lav/middels.**  
Harnessen kan lagre screenshots/traces; det er viktig at de er isolerte per kjøring og ikke overskriver en annen sessions artefakter.

**Forbedring:** CI-/lokal runner skal ta unik artifact path, viewport metadata og commit SHA med screenshot/trace. Gjør det lett å sammenligne før/etter.

## Foreslått teststrategi etter refaktorering

1. **Bygg og kjør målrettede bUnit tester:** navigasjon, side-state, viktig markup og interaksjoner.
2. **Kjør relevante CSS-/tilgjengelighetskontrakter:** kontrast, dialog, fokus og scoped CSS.
3. **Kjør browser smoke i isolert host:** kritiske sider og arbeidsflyter i ekte Chromium.
4. **Ta screenshots i eksplisitte viewports:** dashboard, Manual Testing discovery/plan, én spesialist review-side og en dialog.
5. **Review bildeendringer manuelt:** ingen automatisk baselineoppdatering.
6. **Kjør bred frontend suite etter targeted tests:** separat artifact/output path hvis en annen sesjon bygger eller tester.

Forslag til minimumsmatrise:

| Side | Desktop | Smal laptop | Mobil | State |
|---|---:|---:|---:|---|
| Dashboard | Ja | Ja | Ja | tom/populert, loading/error |
| Manual Testing – Finn og forstå | Ja | Ja | Ja | normal, filter, 2k+ resultat |
| Manual Testing – Planlegg og klargjør | Ja | Ja | Ja | draft, preview, valideringsfeil |
| Review-side (FQR/AQR/IQR) | Ja | Ja | Ja | tom, finding, finding→case panel |
| Dialog / drawer | Ja | Ja | Ja | åpen, keyboard/focus, feil |

Dette er et forslag til fremtidig verifikasjon, ikke en endring i V4-akseptkriterier.

## Prioriterte forbedringer

| ID | Prioritet | Tiltak | Aksept |
|---|---|---|---|
| UIP-01 | P1 | Gjenopprett kjørbar, isolert test-runner uten å dele bin/obj med aktive sesjoner | Targeted frontend tests kjører offline fra lokal cache i unik artifacts path, med resultater og exit code lagret |
| UIP-02 | P1 | Legg til visuelt/regresjonskontrollert browser-sett for de viktigste sidene | Godkjente screenshots for kritiske viewports; endringer vises som diff og må reviewes |
| UIP-03 | P1 | Test responsiv layout/overflow i browser | Ingen utilsiktet horisontal overflow eller skjulte primærhandlinger i avtalte viewports |
| UIP-04 | P2 | Utvid browser assertions for synlighet, overlapp, scrolling og focus | Sticky bars/dialoger dekker ikke primærkontroller; keyboard-fokus er synlig og ordnet |
| UIP-05 | P2 | Knytt smoke-runs til commit og artefakter | Rapport viser commit, browser, viewport, resultat, screenshot/trace-lenker |
| UIP-06 | P3 | Behold selektive CSS-kontrolltester, unngå stor mengde stilstrengassertions | Tester bekrefter designkontrakter uten å låse tilfeldig CSS-formatering |

## Hva som ikke er bekreftet

- Ingen UI-test er kjørt i denne auditten; ingen pass/fail-count oppgis.
- Ingen live browser, screenshot eller DOM snapshot ble inspisert.
- Ingen konkret visuell feil etter den omtalte refaktoreringen er bekreftet.
- Det er ikke bevist at eksisterende Playwright tests mangler alle visuelle assertions; konklusjonen er at testinventaret som ble inspisert ikke ga en etablert global visuell baseline-løsning.
- Det er ikke verifisert om den aktive UI-instansen kjører samme HEAD eller bruker stale build artifacts.
- Flere samtidige dotnet-prosesser var aktive; kommandoene deres kunne ikke inspiseres.

## Kode- og testreferanser

- AIAssisted/frontend/BirkNext.Web.Tests/Layout/NavMenuLayoutTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Layout/NavigationWorkspaceTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Layout/ManualTestingViewTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Pages/DashboardPageTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Pages/ManualTestingManualE2ETests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Pages/DiscoverScopeAndActionTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Packaging/ContrastStyleTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Packaging/ScopedCssBuildConfigurationTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/Components/AccessibleDialogTests.cs
- AIAssisted/frontend/BirkNext.Web.Tests/TestPaths.cs
- AIAssisted/backend/BirkNext.Api.Tests/BrowserVerification/IsolatedBrowserHost.cs
- AIAssisted/backend/BirkNext.Api.Tests/BrowserVerification/TestOverviewBrowserJourneys.cs
- AIAssisted/frontend/BirkNext.Web.PlaywrightTests/BirkNext.Web.PlaywrightTests.csproj

**Endring:** Bare denne auditrapporten er opprettet. Ingen kildekode, tester, OpenSpec, App_Data, database, testplaner eller kjøringshistorikk er endret. Ingen commit/push/merge ble utført.
