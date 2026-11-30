# BirkNext V4 – manuell akseptansetest

**For:** testleder og testteamet i Bufdir
**Gjelder:** utgivelseskandidaten for BirkNext V4, se pakkenavn og kontrollsum i kapittel 1
**Status:** klar til gjennomføring. Ingen tester i dette dokumentet er gjennomført ennå.

---

## Innhold

- [Slik bruker du dokumentet](#slik-bruker-du-dokumentet)
- [1. Utgivelseskandidat og testmiljø](#1-utgivelseskandidat-og-testmiljø)
- [Testområde A – Installasjon og oppstart](#testområde-a--installasjon-og-oppstart)
- [Testområde B – Oppgradering](#testområde-b--oppgradering)
- [Testområde C – Applikasjoner og kildeimport](#testområde-c--applikasjoner-og-kildeimport)
- [Testområde D – Finn og forstå](#testområde-d--finn-og-forstå)
- [Testområde E – Planlegg og klargjør](#testområde-e--planlegg-og-klargjør)
- [Testområde F – Testmiljø og testgjennomføring](#testområde-f--testmiljø-og-testgjennomføring)
- [Testområde G – Endringer og sporbarhet](#testområde-g--endringer-og-sporbarhet)
- [Testområde H – Teknisk testing](#testområde-h--teknisk-testing)
- [Testområde I – Rapporter og teststatus](#testområde-i--rapporter-og-teststatus)
- [Testområde J – Flere brukere på AVD](#testområde-j--flere-brukere-på-avd)
- [Testområde K – Brukervennlighet](#testområde-k--brukervennlighet)
- [Testområde L – Sikkerhetskopi og gjenoppretting](#testområde-l--sikkerhetskopi-og-gjenoppretting)
- [Sammendrag av akseptanseresultater](#sammendrag-av-akseptanseresultater)
- [Åpne akseptanseblokkere](#åpne-akseptanseblokkere)
- [Endelig anbefaling (GO / NO-GO)](#endelig-anbefaling-go--no-go)

---

## Slik bruker du dokumentet

**Formål:** dokumentet skal bekrefte at BirkNext V4 fungerer i Bufdirs faktiske miljø, med ekte tilganger, ekte applikasjoner og ekte testere.

**Det dekker ikke:** de tusenvis av automatiske testene som er kjørt i utviklingsmiljøet. De skal ikke gjentas manuelt. Testene her dekker det automatikken ikke kan bekrefte:

- AVD og Bufdirs sikkerhetsregler;
- interne systemer;
- flere brukere;
- brukervennlighet for manuelle testere.

**Fyll ut feltene** *Faktisk resultat*, *Status* og *Kommentar/bevis* for hver test.

**Prioritet**

| Verdi | Betydning |
|---|---|
| P1 – Kritisk | Må bestås før BirkNext V4 kan godkjennes. |
| P2 – Viktig | Bør bestås. Avvik vurderes av testleder. |
| P3 – Mindre kritisk | Avvik dokumenteres og blokkerer normalt ikke. |

**Status**

| Verdi | Betydning |
|---|---|
| Ikke testet | Utgangspunktet for alle tester. |
| Bestått | Faktisk resultat er som forventet. |
| Feilet | Faktisk resultat avviker. Beskriv avviket og legg ved skjermbilde. |
| Blokkert | Testen kunne ikke gjennomføres. Skriv hvorfor, for eksempel manglende tilgang. |
| Ikke relevant | Testen gjelder ikke Bufdirs oppsett. Begrunn alltid. |

**Merking**

| Merke | Betydning |
|---|---|
| **[AVD]** | Testen må gjøres på Bufdirs AVD. |
| **[INTERN]** | Testen krever en ekte intern applikasjon eller et ekte internt testmål med gyldig tilgang. |

**Sikkerhet**

- Bruk aldri produksjonssystemer eller produksjonsdata til ødeleggende handlinger.
- Bruk egne testdata og egne testmiljøer.
- Gjenopprettingstester (område L) gjøres med en egen, isolert datamappe.

**Dette må alle testere vite om versjonskontroll**

- BirkNext kontrollerer at testresultater registreres mot applikasjonsversjonen som er **knyttet til testmiljøet** i BirkNext (Systeminnstillinger → Testmiljøer → Target Application).
- BirkNext kontrollerer **ikke** hvilken versjon som faktisk er installert i testmiljøet.
- Testleder og testere er selv ansvarlige for at tilknytningen i BirkNext stemmer med det som faktisk er installert.

**Veiledninger**

- `docs\BirkNext-V4-installasjon-og-oppgradering.md` – installasjon, oppgradering og feilsøking.
- `docs\BirkNext-V4-release-notes.md` – hva som er nytt.

---

## 1. Utgivelseskandidat og testmiljø

Fyll ut før testingen starter.

| Felt | Verdi |
|---|---|
| Pakkenavn | `BirkNext-Tester-Windows-x64-<versjon>.zip` (fra overleveringen) |
| SHA-256 (fra `.sha256`) | |
| Kontrollert med `Get-FileHash` (ja/nei) | |
| Versjon vist i BirkNext (`--status`) | |
| AVD-vert / maskintype | |
| Testere | |
| Periode | |
| Interne applikasjoner som brukes | |
| Interne REST-, GraphQL- og integrasjonsmål | |

**Kjent avvik:**

- Pakken som ble laget i utviklingsmiljøet, er bygget lokalt.
- Den kan installeres ved å pakke ut og starte (A-01).
- `Update-BirkNext.exe` godtar den ikke, fordi den ikke er lastet ned fra Azure DevOps-pipelinen.
- Skal oppgradering testes med oppdateringsprogrammet (B-02), må pakken bygges og lastes ned fra pipelinen.

---

## Testområde A – Installasjon og oppstart

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| A-01 | P1 – Kritisk | Ny installasjon **[AVD]** | Pakken og `.sha256`. Ingen BirkNext installert fra før for brukeren. | 1. Kontroller SHA-256 med `Get-FileHash`. 2. Pakk ut til en ny lokal mappe med kort sti. 3. Dobbeltklikk `Start-BirkNext.exe`. | Kontrollsummen stemmer. Vinduet viser filkontroll med fremdrift, og deretter «Ready. BirkNext is running at http://localhost:…/». | | Ikke testet | |
| A-02 | P1 – Kritisk | Tilgang til brukergrensesnittet **[AVD]** | A-01 | 1. Vent til nettleseren åpnes. 2. Åpne Testoversikt og Systeminnstillinger. | BirkNext vises med meny. Systeminnstillinger viser versjon og databasestatus. | | Ikke testet | |
| A-03 | P1 – Kritisk | Oppstart uten Docker eller Podman **[AVD]** | AVD uten Docker og Podman | 1. Kontroller at Docker og Podman ikke er installert. 2. Start BirkNext. | BirkNext starter og fungerer. Det vises ingen melding om Docker eller Podman. | | Ikke testet | |
| A-04 | P1 – Kritisk | Oppstart uten administratortilgang **[AVD]** | Vanlig brukerkonto | 1. Start BirkNext som vanlig bruker. | Det kommer ingen UAC-forespørsel, og ingen administratorrettigheter trengs. Hvis AppLocker, WDAC eller Defender blokkerer (meldingen er «Windows did not allow the BirkNext service to start»): noter meldingen og hendelse 1121 i Defender-loggen, og kontakt IT. Ikke omgå blokkeringen. **Kjent:** på en Bufdir-maskin blokkerte Defender-regelen for prevalens (`01443614-…`) en nybygd, usignert `BirkNext.Api.exe`. | | Ikke testet | |
| A-05 | P1 – Kritisk | Oppstart uten ekstern internettilgang **[AVD]** | Økt uten internett, eller med internett sperret | 1. Start BirkNext. 2. Importer en applikasjon (C-01). 3. Åpne Finn og forstå. 4. Oversett et testtilfelle (E-11). | Alt fungerer uten internett. Bare funksjoner mot eksterne systemer sier at systemet ikke er tilgjengelig. | | Ikke testet | |
| A-06 | P1 – Kritisk | Avslutning og ny oppstart **[AVD]** | A-01 | 1. Trykk Ctrl+C eller lukk vinduet. 2. Kontroller i Oppgavebehandling at `BirkNext.Api.exe` og `postgres.exe` for brukeren er borte. 3. Start igjen. | BirkNext stopper ryddig, og ingenting kjører videre. Andre oppstart går raskt (sekunder). | | Ikke testet | |
| A-07 | P1 – Kritisk | Data bevares etter omstart **[AVD]** | En importert applikasjon og en lagret testplan | 1. Noter applikasjon, plan og et registrert resultat. 2. Stopp og start BirkNext. 3. Logg ut av AVD og inn igjen, og start på nytt. | Applikasjon, plan og resultat finnes etter omstart **og** etter ny pålogging. Hvis data forsvinner etter ny pålogging: profilen bevares ikke (se veiledningen kap. 6). | | Ikke testet | |
| A-08 | P2 – Viktig | Andre oppstart mens BirkNext kjører | A-01 | 1. Dobbeltklikk `Start-BirkNext.exe` igjen. | BirkNext som kjører, åpnes i en ny tilkoblet nettleser. Det startes ingen ny instans. | | Ikke testet | |
| A-09 | P2 – Viktig | Diagnose og status | A-01 | 1. Kjør `Start-BirkNext.exe --status`. 2. Kjør `Start-BirkNext.exe --diagnostics`. 3. Åpne zip-filen. | Status viser versjon og database. Diagnosefilen inneholder logger og ingen passord eller tilkoblingskoder. | | Ikke testet | |

## Testområde B – Oppgradering

Krever en eksisterende installasjon av en tidligere BirkNext-versjon med testdata. Bruk en tester eller en egen testbruker først.

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| B-01 | P1 – Kritisk | Manuell oppgradering fra eksisterende versjon **[AVD]** | Tidligere versjon med applikasjoner, planer og resultater. Notert versjon. | 1. Stopp gammel versjon. 2. `Start-BirkNext.exe --backup` (gammel mappe). 3. Pakk ut V4 i ny mappe. 4. Start V4. | Vinduet viser at det tas sikkerhetskopi før oppgraderingen, at databasen oppdateres, og til slutt «Ready». Filen `backups\birknext-<tid>-pre-upgrade.dump` finnes. | | Ikke testet | |
| B-02 | P2 – Viktig | Oppgradering med oppdateringsprogrammet **[AVD]** | Pakke lastet ned fra Azure DevOps-pipelinen | 1. Kjør `Update-BirkNext.exe`. 2. Velg zip-filen. 3. Bekreft. | Versjonene vises. BirkNext stoppes, oppgraderes og startes. En lokalt bygget pakke avvises med «Not downloaded from the approved Azure DevOps pipeline» (forventet). | | Ikke testet | |
| B-03 | P1 – Kritisk | Applikasjoner bevares | B-01 | 1. Åpne Prosjektimport. | Alle applikasjoner fra før oppgraderingen finnes. | | Ikke testet | |
| B-04 | P1 – Kritisk | Importerte kildeversjoner bevares | B-01 | 1. Åpne Prosjektimport → tidligere importer for en applikasjon med flere versjoner. | Alle tidligere importer finnes, med samme dato og SHA-256. | | Ikke testet | |
| B-05 | P1 – Kritisk | Testplaner bevares | B-01 | 1. Åpne Planlegg og klargjør. 2. Åpne en plan. | Samme planer, testtilfeller, steg og forventede resultater som før. | | Ikke testet | |
| B-06 | P1 – Kritisk | Testresultater bevares | B-01 | 1. Åpne Gjennomfør og dokumenter → historikk. | Samme kjøringer, utfall, kommentarer og vedlegg som før. Ingen resultater er endret. | | Ikke testet | |
| B-07 | P1 – Kritisk | Konfigurasjon bevares, og miljøtilknytning kontrolleres | B-01 | 1. Åpne Systeminnstillinger → Testmiljøer. 2. Åpne Target Application. | Testmiljøene finnes. Hvis et miljø ikke er knyttet til en versjon: knytt det med «Knytt testmiljøet til denne versjonen» før testing. | | Ikke testet | |
| B-08 | P1 – Kritisk | Godkjent databasemigrering | B-01 | 1. Kontroller vinduet og loggen (`%LOCALAPPDATA%\BirkNext\TesterNative\logs`). | Databaseoppdateringen er fullført uten feil, og BirkNext starter. Ingen manuelle databasekommandoer var nødvendige. | | Ikke testet | |
| B-09 | P2 – Viktig | Gå tilbake etter mislykket oppgradering | Egen testbruker eller kopi. Sikkerhetskopi fra B-01. | 1. Start den gamle `Start-BirkNext.exe` etter oppgradering. 2. Les meldingen. 3. BirkNext-ansvarlig gjenoppretter sikkerhetskopien i **ny** datamappe etter `birknext-windows-tester-upgrade-recovery.md` («Restore a backup»). | Gammel versjon nekter å starte på oppdatert database («requires a newer BirkNext»). Den ødelegger ingenting. Gjenopprettet kopi inneholder data fra før oppgraderingen. | | Ikke testet | |

## Testområde C – Applikasjoner og kildeimport

Bruk en ekte intern applikasjon (spesifikasjon og kildekode som zip) **og**, hvis tilgjengelig, to versjoner av den.

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| C-01 | P1 – Kritisk | Importere en ny applikasjon **[INTERN]** | Zip med spesifikasjon (og kildekode) | 1. Prosjektimport → importer zip som ny applikasjon. 2. Vent til importen er ferdig. | Applikasjonen vises som gjeldende, med navn, dato og SHA-256. Testoversikten viser tall for applikasjonen. | | Ikke testet | |
| C-02 | P1 – Kritisk | Importere ny versjon av eksisterende applikasjon **[INTERN]** | C-01 og en nyere zip | 1. Importer den nye zip-filen som ny versjon av samme applikasjon. | Den nye versjonen blir gjeldende. Den forrige vises under tidligere importer. | | Ikke testet | |
| C-03 | P2 – Viktig | Flere kilder til samme applikasjon **[INTERN]** | Spesifikasjon og kildekode i separate zip-filer | 1. Importer spesifikasjonen. 2. Legg til kildekoden for samme applikasjon. | Begge kildene hører til samme applikasjon. Kildeanalysen er tilgjengelig. | | Ikke testet | |
| C-04 | P1 – Kritisk | Bytte mellom applikasjoner | To importerte applikasjoner | 1. Velg applikasjon A i applikasjonsvelgeren. 2. Åpne Testoversikt, Finn og forstå og Planlegg og klargjør. 3. Bytt til B og gjenta. | Hver side viser bare den valgte applikasjonens innhold. | | Ikke testet | |
| C-05 | P1 – Kritisk | Bytte mellom versjoner | C-02 | 1. Prosjektimport → «Show this package» på den eldre importen. 2. Åpne Testoversikt. 3. Velg den nyeste igjen. | Eldre versjon vises, og Testoversikten sier at en nyere import finnes. Etter bytte tilbake forsvinner meldingen. | | Ikke testet | |
| C-06 | P1 – Kritisk | Åpne tidligere versjon uten å endre den | C-05 | 1. Åpne eldre versjon. 2. Se scenarioer og testtilfeller. | Innholdet er det samme som da versjonen ble importert. Nyere endringer vises ikke i den gamle versjonen. | | Ikke testet | |
| C-07 | P1 – Kritisk | Informasjon blandes ikke mellom applikasjoner | C-04 | 1. Gå gjennom Dashboard, Sporbarhet, Endringsanalyse, Testdata, Delivery Overview og Delivery Reports for A og B. | Ingen navn, scenarioer, moduler eller tall fra den andre applikasjonen vises. Kjent: når det aktive testmiljøet tilhører en annen applikasjon, står det tydelig i toppen av siden («the active Target Environment … belongs to …»). Det er riktig oppførsel. | | Ikke testet | |

## Testområde D – Finn og forstå

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| D-01 | P1 – Kritisk | Finne relevante testscenarioer **[INTERN]** | C-01 | 1. Åpne Finn og forstå. 2. Søk og filtrer på et tema du kjenner. | Scenarioene er hovedinnholdet og er lette å finne. Søket gir treff. | | Ikke testet | |
| D-02 | P1 – Kritisk | Forstå hva som skal testes | D-01 | 1. Åpne et scenario. | Formål, forutsetninger og forventet resultat er forståelige uten å lese kildekode. | | Ikke testet | |
| D-03 | P1 – Kritisk | Se tilhørende testtilfeller | D-01 | 1. Åpne et scenario med testtilfeller. | Testtilfellene vises med steg og forventet resultat. | | Ikke testet | |
| D-04 | P2 – Viktig | Finne brukerhistorier og funksjonelle krav | D-01 | 1. Se brukerhistorie og krav for et scenario. | Brukerhistorie og funksjonelle krav vises og stemmer med spesifikasjonen. | | Ikke testet | |
| D-05 | P2 – Viktig | Forstå forutsetninger og testdata | D-01 | 1. Se forutsetninger og testdata for et scenario. | Nødvendige testdata og forutsetninger er angitt. Mangler de, står det tydelig. | | Ikke testet | |
| D-06 | P2 – Viktig | Forstå prioritet og testklarhet | D-01 | 1. Se prioritet og klarhet for scenarioene. | Prioritet og klarhet vises og er forståelige. | | Ikke testet | |
| D-07 | P3 – Mindre kritisk | Se kildeinformasjon ved behov | C-03 | 1. Åpne kildeinformasjon fra et scenario. | Kildeinformasjonen kan åpnes ved behov, men er ikke i veien for den manuelle testeren. | | Ikke testet | |

## Testområde E – Planlegg og klargjør

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| E-01 | P1 – Kritisk | Velge scenarioer | D-01 | 1. Velg 3–5 scenarioer i Finn og forstå. | Valget vises og kan endres. | | Ikke testet | |
| E-02 | P1 – Kritisk | Opprette testplan | E-01 | 1. Opprett testplan av valget. | Planen opprettes med valgte scenarioer og testtilfeller. | | Ikke testet | |
| E-03 | P1 – Kritisk | Klargjøre testtilfeller, steg og forventede resultater | E-02 | 1. Åpne Planlegg og klargjør. 2. Rediger et steg og et forventet resultat. 3. Lagre. | Endringene lagres. Ulagrede endringer varsles før du forlater siden. | | Ikke testet | |
| E-04 | P2 – Viktig | Klargjøre testdata | E-02 | 1. Legg til eller velg testdata for et testtilfelle. | Testdata vises på testtilfellet og når kjøringen startes. | | Ikke testet | |
| E-05 | P2 – Viktig | Identifisere avhengigheter og manglende informasjon | E-02 | 1. Se etter markeringer for manglende informasjon eller avhengigheter. | Manglende informasjon vises tydelig. Ingenting fylles ut automatisk uten at det er synlig. | | Ikke testet | |
| E-06 | P1 – Kritisk | Lagre og åpne testplan på nytt | E-03 | 1. Lagre planen. 2. Lukk nettleseren. 3. Åpne planen igjen. | Planen er uendret. | | Ikke testet | |
| E-07 | P2 – Viktig | Godkjenne testtilfeller | E-03 | 1. Gå gjennom testtilfellene og godkjenn dem. | Godkjenningsstatus lagres og vises i planen. | | Ikke testet | |
| E-08 | P1 – Kritisk | Eksportere testtilfeller | E-06 | 1. Velg «Eksporter til fil» (Excel eller CSV). 2. Åpne filen. | Filen inneholder planens testtilfeller med steg og forventede resultater, og kan importeres i Azure DevOps Test Plans. | | Ikke testet | |
| E-09 | P2 – Viktig | Direkte overføring til Azure DevOps (valgfritt) **[INTERN]** | Azure DevOps-tilgang og konfigurasjon | 1. Overfør planen direkte hvis funksjonen er slått på. | Testtilfellene finnes i Azure DevOps. Hvis funksjonen ikke brukes i Bufdir: «Ikke relevant». | | Ikke testet | |
| E-10 | P2 – Viktig | Versjonshistorikk for plan | E-03 | 1. Gjør to endringer og lagre. 2. Åpne planversjoner. | Tidligere versjoner av planen kan ses. | | Ikke testet | |
| E-11 | P1 – Kritisk | Bruke oversettelsesfunksjonen **[AVD]** | Engelskspråklige testtilfeller | 1. Kontroller Systeminnstillinger → Translation («Offline translation – Ready»). 2. Oversett testtilfeller til norsk i planen. | Teksten oversettes til norsk uten internett. Originalteksten beholdes. Hvis oversettelsen ikke er tilgjengelig, vises originalteksten med forklaring. | | Ikke testet | |

## Testområde F – Testmiljø og testgjennomføring

**Viktig:** les avsnittet om versjonskontroll i «Slik bruker du dokumentet».

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| F-01 | P1 – Kritisk | Konfigurere riktig testmiljø | Testmiljø opprettet i Systeminnstillinger → Testmiljøer | 1. Velg testmiljøet som aktivt. 2. Åpne Target Application. 3. Velg applikasjonen. | Testmiljøet viser riktig applikasjon. | | Ikke testet | |
| F-02 | P1 – Kritisk | Knytte riktig applikasjonsversjon til miljøet | F-01 | 1. Trykk «Knytt testmiljøet til denne versjonen». 2. Kontroller at det er versjonen som faktisk er installert i testmiljøet. | Tilknytningen vises med versjon (import, dato, SHA-256). Testleder bekrefter at den stemmer med installert versjon. | | Ikke testet | |
| F-03 | P1 – Kritisk | Starte testgjennomføring | F-02, E-06 | 1. Åpne Gjennomfør og dokumenter. 2. Velg et testtilfelle. 3. Trykk «Start testkjøring». | Kjøringen startes for valgt miljø og versjon. Stegene vises. | | Ikke testet | |
| F-04 | P1 – Kritisk | Registrere bestått test | F-03 | 1. Marker alle steg som bestått, med faktisk resultat. 2. Trykk «Fullfør kjøringen». | Kjøringen vises som bestått i historikken. | | Ikke testet | |
| F-05 | P1 – Kritisk | Registrere feilet test | F-03 | 1. Marker et steg som feilet, med faktisk resultat. 2. Legg til en feil (tittel, alvorlighet). 3. Fullfør. | Kjøringen vises som feilet, og feilen finnes i feillisten. | | Ikke testet | |
| F-06 | P1 – Kritisk | Registrere blokkert test | F-03 | 1. Marker et steg som blokkert, med begrunnelse. 2. Fullfør. | Kjøringen vises som blokkert. | | Ikke testet | |
| F-07 | P1 – Kritisk | Registrere kommentarer | F-03 | 1. Skriv notater på kjøringen og faktisk resultat på steg. 2. Lagre. | Kommentarene vises etter at siden er lastet på nytt. | | Ikke testet | |
| F-08 | P1 – Kritisk | Legge ved testbevis | F-03 | 1. Legg ved et skjermbilde (png) og en lenke. 2. Lagre. 3. Last ned vedlegget. | Vedlegget lagres og kan lastes ned uendret. Ikke-tillatte filtyper avvises. | | Ikke testet | |
| F-09 | P1 – Kritisk | Lagre pågående testgjennomføring | F-03 | 1. Registrer noen steg. 2. Trykk «Lagre fremdrift». 3. Lukk nettleseren. | Melding om at fremdriften er lagret. | | Ikke testet | |
| F-10 | P1 – Kritisk | Fortsette tidligere testgjennomføring | F-09 | 1. Åpne testtilfellet igjen. 2. Trykk «Fortsett kjøringen». | Kjøringen fortsetter med alt som ble lagret. Det startes ikke en ny kjøring for samme testtilfelle. | | Ikke testet | |
| F-11 | P1 – Kritisk | Fullføre testgjennomføring | F-10 | 1. Avgjør alle steg. 2. Trykk «Fullfør kjøringen». | Kjøringen er fullført og kan ikke endres. «Fullfør» er ikke mulig så lenge steg mangler utfall. | | Ikke testet | |
| F-12 | P2 – Viktig | Avbryte testgjennomføring | F-03 | 1. Skriv en begrunnelse. 2. Trykk «Avbryt kjøringen». | Kjøringen vises som avbrutt, med begrunnelse, i historikken. Den teller ikke som bestått. | | Ikke testet | |
| F-13 | P1 – Kritisk | Kontrollere testhistorikk | F-04–F-12 | 1. Åpne historikken. 2. Last ned kjøringsresultater (CSV). | Alle kjøringer vises med utfall, miljø, versjon, tidspunkt og tester. CSV-filen stemmer med skjermen. | | Ikke testet | |
| F-14 | P1 – Kritisk | **Negativ:** manglende testmiljø | Ingen aktivt testmiljø | 1. Forsøk å starte en kjøring. | Kjøringen kan ikke startes. Meldingen forklarer at et testmiljø må velges. | | Ikke testet | |
| F-15 | P1 – Kritisk | **Negativ:** testmiljø uten versjonstilknytning | Aktivt miljø uten tilknytning | 1. Forsøk å starte en kjøring, eller lagre et resultat. | Avvises med «Det aktive testmiljøet er ikke knyttet til noen kildeversjon …» og henvisning til Target Application. Ingenting lagres. | | Ikke testet | |
| F-16 | P1 – Kritisk | **Negativ:** feil applikasjonsversjon | Miljøet knyttet til versjon 2. Versjon 1 vist. | 1. Vis versjon 1. 2. Forsøk å starte en kjøring. | «Start testkjøring» er sperret med forklaring om at du ser én versjon mens testmiljøet er knyttet til en annen. | | Ikke testet | |
| F-17 | P1 – Kritisk | **Negativ:** endret miljøtilknytning under testgjennomføring | Pågående kjøring på versjon 1 | 1. Knytt miljøet til versjon 2 (i en annen fane). 2. Forsøk å lagre kjøringen. | Lagring avvises fordi miljøet nå er knyttet til en annen versjon. Det som allerede var lagret, endres ikke. | | Ikke testet | |
| F-18 | P1 – Kritisk | **Negativ:** slettet miljøtilknytning under testgjennomføring | Pågående kjøring | 1. Fjern tilknytningen. 2. Forsøk å lagre. 3. Knytt miljøet til samme versjon igjen. 4. Lagre på nytt. | Lagring avvises uten tilknytning. Etter ny tilknytning til samme versjon kan kjøringen lagres. | | Ikke testet | |
| F-19 | P2 – Viktig | **Negativ:** midlertidig utilgjengelig tjeneste | Pågående kjøring | 1. Registrer steg. 2. Stopp BirkNext-vinduet (Ctrl+C). 3. Trykk «Lagre fremdrift». 4. Start BirkNext igjen, og lagre på nytt. | Første lagring feiler med forståelig melding, uten at registreringene i skjemaet går tapt. Etter omstart lagres kjøringen én gang (ikke dobbelt). | | Ikke testet | |
| F-20 | P2 – Viktig | **Negativ:** lagre resultat på nytt etter feil | F-19 | 1. Trykk «Lagre fremdrift» flere ganger etter feilen. | Kjøringen har ett sett med resultater. Ingen duplikater i historikken. | | Ikke testet | |

## Testområde G – Endringer og sporbarhet

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| G-01 | P1 – Kritisk | Importere nyere applikasjonsversjon **[INTERN]** | Plan og resultater på versjon 1 | 1. Importer versjon 2 (C-02). | Versjon 2 blir gjeldende. Plan og resultater for versjon 1 er uendret. | | Ikke testet | |
| G-02 | P1 – Kritisk | Identifisere endrede krav og scenarioer | G-01 | 1. Åpne Endringsanalyse og Sporbarhet. | Endrede, nye og fjernede krav og scenarioer vises. | | Ikke testet | |
| G-03 | P2 – Viktig | Identifisere manglende kildeinformasjon | G-01 | 1. Se etter markering for krav uten kilde eller kilde uten krav. | Manglende sammenheng vises tydelig. | | Ikke testet | |
| G-04 | P1 – Kritisk | Identifisere berørte testplaner | G-01 | 1. Åpne planen fra versjon 1. | Planen viser hvilke testtilfeller som er berørt av endringer i versjon 2. | | Ikke testet | |
| G-05 | P1 – Kritisk | Forstå behov for retesting | G-04 | 1. Se anbefaling eller markering for retesting. | Det er tydelig hvilke testtilfeller som bør testes på nytt. | | Ikke testet | |
| G-06 | P1 – Kritisk | Historiske testresultater bevares | G-01 | 1. Åpne historikken for en kjøring fra versjon 1. | Kjøringen viser versjon 1 sine steg og forventede resultater, ikke versjon 2. Utfallet er uendret. | | Ikke testet | |

## Testområde H – Teknisk testing

Disse testene gjøres mot **autoriserte interne testmål**. De er ikke verifisert mot ekte mål i utviklingsmiljøet. Der ble de bare kjørt mot lokale testservere.

- Ingen ødeleggende forespørsler mot produksjon.
- Bruk testkontoer.

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| H-01 | P1 – Kritisk | REST-testing mot internt testmål **[AVD] [INTERN]** | REST-API i testmiljø, OpenAPI-beskrivelse og tilgang | 1. Teknisk testing → importer eller generer REST-tester. 2. Knytt miljøet (F-02). 3. Kjør testene. | Forespørslene når målet. Svar, statuskoder og kontrakt vurderes. Resultatet lagres. | | Ikke testet | |
| H-02 | P1 – Kritisk | GraphQL-testing mot internt testmål **[AVD] [INTERN]** | GraphQL-endepunkt i testmiljø, skjema og tilgang | 1. Kjør GraphQL-testene. | Spørringene når målet. Resultat og kontraktsavvik vises og lagres. | | Ikke testet | |
| H-03 | P1 – Kritisk | Integrasjonstesting **[AVD] [INTERN]** | Integrasjon konfigurert under Systeminnstillinger → Integrasjoner | 1. Kjør integrasjonsgjennomgang og integrasjonstester. | Integrasjonen vurderes med faktisk bevis. Manglende tilgang vises som «ikke tilgjengelig», ikke som bestått. | | Ikke testet | |
| H-04 | P1 – Kritisk | Autentisering **[AVD] [INTERN]** | Testkonto | 1. Konfigurer autentisering for testmålet. 2. Kjør en test som krever innlogging. | Autentisert test lykkes. Passord og token vises ikke i logger eller bevis. | | Ikke testet | |
| H-05 | P1 – Kritisk | Autorisasjon **[AVD] [INTERN]** | To testkontoer med ulik rolle | 1. Kjør autorisasjonssjekker. | Forskjeller i tilgang oppdages og rapporteres. | | Ikke testet | |
| H-06 | P2 – Viktig | Testbevis | H-01–H-03 | 1. Åpne bevis for en teknisk kjøring. | Forespørsel og svar finnes, uten hemmeligheter. | | Ikke testet | |
| H-07 | P1 – Kritisk | Registrering av resultater og testhistorikk | H-01 | 1. Registrer bestått, feilet og blokkert på tekniske testtilfeller. 2. Åpne teknisk dashboard og historikk. | Resultatene vises med riktig antall. Kildebaserte («automatiserte») tester telles ikke som utført. | | Ikke testet | |
| H-09 | P2 – Viktig | Testtilfelle fra et funn («Prepare test») **[INTERN]** | Lagret kjøring i API Quality Review (eller Integration / Frontend Quality Review) med minst ett funn. En testplan for applikasjonen. | 1. Åpne et funn, velg «Prepare test». 2. Velg plan, testtype og tittel, og trykk «Add to plan». 3. Velg «Prepare test» på samme funn igjen. 4. Åpne testtilfellet i Planlegg og klargjør, og velg «Åpne funnet». | Testtilfellet legges til én gang og viser «Forberedt fra et funn i …». Andre gang viser funnet lenken til det eksisterende testtilfellet i stedet. «Åpne funnet» åpner nøyaktig den kjøringen funnet kom fra. Testtilfellet er «ikke kjørt». | | Ikke testet | |
| H-08 | P2 – Viktig | Testoppsett fra spesifikasjon med flere dokumenter **[INTERN]** | Spesifikasjon med flere dokumenter | 1. Åpne Teknisk testing → planer. 2. Kontroller at alle dokumenter og krav er med. | Ingen krav eller dokumenter mangler. Planen kan lages og kjøres. | | Ikke testet | |

## Testområde I – Rapporter og teststatus

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| I-01 | P1 – Kritisk | Teststatus og dekning | Gjennomførte kjøringer (F-04–F-12) | 1. Åpne Testoversikt. | Antall bestått, feilet, blokkert og ikke kjørt vises. Dekningen er forståelig. | | Ikke testet | |
| I-02 | P1 – Kritisk | Samsvar mellom registrerte resultater og tall | I-01 | 1. Tell resultatene i historikken (F-13). 2. Sammenlign med Testoversikt, plansammendrag og Teknisk dashboard. | Tallene er like overalt. | | Ikke testet | |
| I-03 | P1 – Kritisk | Ikke gjennomførte tester | I-01 | 1. Se testtilfeller uten kjøring. | De vises som «ikke kjørt», aldri som bestått. | | Ikke testet | |
| I-04 | P2 – Viktig | Dashboard: «Test and release evidence» (Release Readiness-siden er avviklet og sender til Dashboard) | I-01. En Document Quality Review er kjørt. | 1. Åpne Dashboard. 2. Se avsnittet «Test and release evidence». 3. Les merknaden «Not included here». | Kortene er merket «(documentation)» og bygger bare på dokumentasjonsgjennomgangen. Merknaden sier tydelig at kjørte tester, API-, integrasjons-, frontend- og ytelsesgjennomganger og release-porten i Critical E2E Regression **ikke** er med, og lenker dit. Ingenting her kan leses som «testet» eller «klar for produksjon». | | Ikke testet | |
| I-07 | P1 – Kritisk | Hvor releasebeslutningen hentes fra | I-01–I-04, I-08, F-04–F-13 | 1. Testleder samler status fra «Release evidence by owner» (I-08) og åpner hver eier ved behov. 2. Bekreft at testleder forstår at BirkNext ikke slår disse sammen til én releasebeslutning. | Testleder kan forklare hvor hvert resultat står. Godkjenning for produksjon skjer utenfor BirkNext. | | Ikke testet | |
| I-08 | P1 – Kritisk | «Release evidence by owner» på Dashboard | Aktivt testmiljø og valgt applikasjon. Noen kjøringer (F, H). | 1. Åpne Dashboard → «Test and release evidence». 2. Sammenlign hver rad med eierens egen side: Testoversikt, Teknisk testing, API, Integration, Frontend, Performance og Critical E2E. | Hver rad viser eierens siste resultat, med tidspunkt og miljø, og stemmer med eierens side. Eiere uten kjøring står som «Not run». Ingenting er grønt eller samlet til én beslutning. Lenken på eiernavnet åpner eieren (Frontend: nøyaktig den lagrede kjøringen). | | Ikke testet | |
| I-05 | P2 – Viktig | Delivery Overview | I-01 | 1. Åpne Delivery Overview. | Viser riktig applikasjon og status, uten data fra andre applikasjoner. | | Ikke testet | |
| I-06 | P2 – Viktig | Delivery Reports | I-01 | 1. Åpne Delivery Reports. 2. Lag eller eksporter en rapport. | Rapporten inneholder riktige tall og riktig applikasjon. | | Ikke testet | |

## Testområde J – Flere brukere på AVD

**Slik er BirkNext laget:** hver Windows-bruker kjører sin egen BirkNext med egen database, egne porter og egne data. Brukerne deler **ikke** applikasjoner, planer eller resultater automatisk. Det er ingen felles database. Forventede resultater under bygger på dette.

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| J-01 | P1 – Kritisk | To brukere starter BirkNext samtidig **[AVD]** | To brukere på samme AVD-vert | 1. Begge starter BirkNext innen et minutt. | Begge starter. Den andre får automatisk andre porter. Ingen av dem får feil. | | Ikke testet | |
| J-02 | P1 – Kritisk | Ulike applikasjoner **[AVD]** | J-01 | 1. Bruker 1 importerer A, bruker 2 importerer B. | Hver bruker ser bare sin egen applikasjon. | | Ikke testet | |
| J-03 | P2 – Viktig | Samme applikasjon **[AVD]** | J-01 | 1. Begge importerer samme zip og lager hver sin plan. | Hver har sin egen kopi og plan. Endringer hos én vises ikke hos den andre (forventet: ingen deling). | | Ikke testet | |
| J-04 | P2 – Viktig | Ulike applikasjonsversjoner **[AVD]** | J-03 | 1. Bruker 1 viser versjon 1, bruker 2 viser versjon 2. | Valgene påvirker ikke hverandre. | | Ikke testet | |
| J-05 | P1 – Kritisk | Registrere testresultater samtidig **[AVD]** | J-03 | 1. Begge registrerer og lagrer resultater samtidig. | Begge lagres i hver sin database. Ingen feil eller sammenblanding. | | Ikke testet | |
| J-06 | P2 – Viktig | Én bruker endrer miljøtilknytning mens en annen tester **[AVD]** | J-03 | 1. Bruker 1 endrer tilknytningen. 2. Bruker 2 lagrer kjøringen sin. | Bruker 2 påvirkes ikke, fordi tilknytningen er per bruker. | | Ikke testet | |
| J-07 | P1 – Kritisk | Én bruker avslutter mens en annen arbeider **[AVD]** | J-01 | 1. Bruker 1 lukker BirkNext. | Bruker 2 arbeider videre uten avbrudd. | | Ikke testet | |
| J-08 | P1 – Kritisk | Tilgang bare til egne data **[AVD]** | J-01 | 1. Bruker 2 forsøker å åpne bruker 1 sin BirkNext-adresse (`http://localhost:<port>`) i sin nettleser. 2. Bruker 2 forsøker å åpne `%LOCALAPPDATA%\BirkNext` hos bruker 1. | Nettleseren ber om tilkoblingskode og gir ikke tilgang uten den. Filene til den andre brukeren er ikke tilgjengelige. | | Ikke testet | |
| J-09 | P2 – Viktig | Samarbeid i teamet | J-03 | 1. Avtal hvordan planer og resultater deles. Bruk for eksempel eksport (E-08), Delivery Reports eller workspace-pakker i Backup & Transfer. | Teamet har en fungerende og dokumentert rutine. Fordi delt database ikke finnes, er dette en organisatorisk beslutning. | | Ikke testet | |

## Testområde K – Brukervennlighet

Gjennomføres av minst én manuell tester uten hjelp fra utvikler. Noter tidsbruk og hvor testeren stoppet opp.

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| K-01 | P1 – Kritisk | Vanlig arbeidsflyt uten hjelp | C-01 | 1. Importer, finn scenarioer, lag plan, knytt miljø, gjennomfør og se rapport, uten hjelp. | Testeren fullfører flyten uten hjelp fra utvikler. | | Ikke testet | |
| K-02 | P2 – Viktig | Norsk språk | K-01 | 1. Noter sider og meldinger som er på engelsk eller er uklare. | Arbeidsflaten for manuell testing er på norsk. Kjent: enkelte felles overskrifter, menyer og systeminnstillinger er på engelsk. | | Ikke testet | |
| K-03 | P2 – Viktig | Navigasjon og forståelige handlinger | K-01 | 1. Vurder menyen og knappene. | Testeren finner frem og forstår hva knappene gjør. | | Ikke testet | |
| K-04 | P2 – Viktig | Scenarioer, testtilfeller, forutsetninger, testdata og forventede resultater | K-01 | 1. Vurder presentasjonen. | Informasjonen er lett å lese og i riktig rekkefølge for en manuell tester. | | Ikke testet | |
| K-05 | P2 – Viktig | Feilmeldinger | F-14–F-19 | 1. Vurder meldingene fra de negative testene. | Meldingene sier hva som er galt og hva testeren skal gjøre. | | Ikke testet | |
| K-06 | P2 – Viktig | Lastetid **[AVD]** | Ekte applikasjon | 1. Mål tiden for å åpne Testoversikt, Finn og forstå og en plan. | Sidene åpnes innen akseptabel tid for daglig bruk. Noter sekunder. | | Ikke testet | |
| K-07 | P3 – Mindre kritisk | Tydelig teststatus og forståelige rapporter | I-01–I-06 | 1. Vurder rapportene. | Testleder forstår status uten forklaring. | | Ikke testet | |

## Testområde L – Sikkerhetskopi og gjenoppretting

Bruk en egen testbruker eller en isolert datamappe (`--data-dir`). Gjør aldri gjenopprettingstester mot data som er i aktiv bruk.

| ID | Prioritet | Testscenario | Forutsetninger | Teststeg | Forventet resultat | Faktisk resultat | Status | Kommentar/bevis |
|---|---|---|---|---|---|---|---|---|
| L-01 | P1 – Kritisk | Sikkerhetskopiering **[AVD]** | Data i BirkNext. BirkNext stoppet. | 1. Kjør `Start-BirkNext.exe --backup`. | En kontrollert sikkerhetskopi lagres i `backups`. Meldingen bekrefter at den er kontrollert. | | Ikke testet | |
| L-02 | P2 – Viktig | Sikkerhetskopi i BirkNext (Backup & Transfer) | Data i BirkNext | 1. Systeminnstillinger → Backup & Transfer → lag full sikkerhetskopi. | Sikkerhetskopien lages og kan lastes ned. | | Ikke testet | |
| L-03 | P1 – Kritisk | Gjenoppretting til isolert datamappe | L-01. BirkNext-ansvarlig. | 1. Start BirkNext med ny `--data-dir`, og stopp den. 2. Gjenopprett etter `birknext-windows-tester-upgrade-recovery.md` («Restore a backup»). 3. Start med `--data-dir`. | Testplaner, testresultater og kildeimporter fra sikkerhetskopien finnes. Opprinnelige data er urørt. | | Ikke testet | |
| L-04 | P1 – Kritisk | Bevaring av testresultater, planer og kildeimporter | L-03 | 1. Sammenlign gjenopprettet kopi med originalen. | Samme planer, resultater og importer som på tidspunktet for sikkerhetskopien. | | Ikke testet | |
| L-05 | P2 – Viktig | Håndtering av avbrudd **[AVD]** | Pågående arbeid. Egen testbruker. | 1. Avslutt AVD-økten uten å stoppe BirkNext (eller avslutt prosessen i Oppgavebehandling). 2. Start igjen. | BirkNext starter. Lagrede data er intakte. Ulagrede registreringer kan mangle (forventet). | | Ikke testet | |
| L-06 | P2 – Viktig | Gjenoppretting etter mislykket oppgradering | B-09 | Se B-09. | Se B-09. | | Ikke testet | |

**Kjent begrensning:** det finnes ingen egen `--restore`-kommando. Gjenoppretting gjøres av BirkNext-ansvarlig eller IT med verktøyene som følger med.

---

## Sammendrag av akseptanseresultater

Fylles ut av testleder.

| Område | Antall tester | Bestått | Feilet | Blokkert | Ikke relevant | Ikke testet | P1 feilet/blokkert |
|---|---|---|---|---|---|---|---|
| A – Installasjon og oppstart | 9 | | | | | | |
| B – Oppgradering | 9 | | | | | | |
| C – Applikasjoner og kildeimport | 7 | | | | | | |
| D – Finn og forstå | 7 | | | | | | |
| E – Planlegg og klargjør | 11 | | | | | | |
| F – Testmiljø og testgjennomføring | 20 | | | | | | |
| G – Endringer og sporbarhet | 6 | | | | | | |
| H – Teknisk testing | 9 | | | | | | |
| I – Rapporter og teststatus | 8 | | | | | | |
| J – Flere brukere på AVD | 9 | | | | | | |
| K – Brukervennlighet | 7 | | | | | | |
| L – Sikkerhetskopi og gjenoppretting | 6 | | | | | | |
| **Totalt** | **108** | | | | | | |

## Åpne akseptanseblokkere

Før opp hver feilet eller blokkert P1-test, og andre forhold som hindrer godkjenning.

| Nr. | Test-ID | Beskrivelse | Alvorlighet | Ansvarlig | Tiltak | Status |
|---|---|---|---|---|---|---|
| 1 | | | | | | |
| 2 | | | | | | |
| 3 | | | | | | |

**Forhold som må avklares i Bufdir, uansett testresultat:**

1. Godkjenning av BirkNext-programmene i AppLocker/WDAC og Microsoft Defender (Attack Surface Reduction, prevalensregelen) på AVD. Programmene er ikke kodesignert, og regelen blokkerte en nybygd pakke på en Bufdir-maskin.
2. Om `%LOCALAPPDATA%` bevares mellom AVD-pålogginger, og hvor sikkerhetskopier skal lagres.
3. Nettverkstilgang fra AVD til interne REST-, GraphQL- og integrasjonsmål.
4. Rutine for samarbeid, siden testere ikke deler database.
5. Hvem som har ansvar for at testmiljøets versjonstilknytning stemmer med det som faktisk er installert.
6. Om pakken skal bygges og leveres via Azure DevOps-pipelinen, som kreves for oppdateringsprogrammet.

## Endelig anbefaling (GO / NO-GO)

**Kriterier for GO:**

- alle P1-tester er bestått, eller har en godkjent begrunnelse for «Ikke relevant»;
- det finnes ingen åpne akseptanseblokkere med alvorlighet kritisk;
- forholdene 1–5 over er avklart.

| Felt | Verdi |
|---|---|
| Anbefaling (GO / GO med forbehold / NO-GO) | |
| Begrunnelse | |
| Forbehold | |
| Testleder | |
| Dato | |
| Beslutningstaker (godkjenning for bruk) | |
| Dato | |
