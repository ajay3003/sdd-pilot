# BirkNext V4 – installasjon og oppgradering

Denne veiledningen er skrevet for testere og testledere. Du trenger ingen utviklerkunnskap.

Punkter merket **«Må bekreftes i Bufdir»** gjelder Bufdirs eget miljø, for eksempel AVD, H:-området og tilganger. De er ikke kontrollert i utviklingsmiljøet.

---

## 1. Hva er BirkNext?

BirkNext er et testverktøy som kjører lokalt på din Windows-maskin. Med det kan du:

- importere en applikasjon, med spesifikasjon og kildekode;
- finne og forstå testscenarioer og testtilfeller;
- planlegge og klargjøre tester;
- gjennomføre tester og registrere resultater med testbevis;
- følge opp endringer, sporbarhet og teststatus i rapporter.

BirkNext kjører i nettleseren, men alt kjører på din egen maskin: webapplikasjonen, tjenesten og databasen. Ingenting installeres som Windows-tjeneste. Du trenger ikke administratorrettigheter.

## 2. Hva inneholder installasjonspakken?

Pakken heter `BirkNext-Tester-Windows-x64-<versjon>.zip` og leveres sammen med en kontrollsumfil (`.sha256`).

| Innhold | Hva det er |
|---|---|
| `Start-BirkNext.exe` | Starter og stopper BirkNext. Dette er programmet du bruker hver dag. |
| `Update-BirkNext.exe` | Oppgraderer en installert BirkNext fra en nyere pakke. |
| `AIAssisted\backend` | BirkNext-tjenesten. .NET-kjøretiden er inkludert. |
| `AIAssisted\frontend` | Webapplikasjonen som åpnes i nettleseren. |
| `runtime\postgresql` | Lokal database (PostgreSQL 16). |
| `runtime\k6` | Verktøy for ytelsestester (k6). Brukes bare når du selv starter en ytelsestest. |
| `runtime\translation` | Frakoblet oversettelse fra engelsk til norsk (bokmål). Trenger ikke internett. |
| `config`, `build-manifest.json`, `package-manifest.json` | Versjonsinformasjon og en liste over alle filer med kontrollsum. |
| `licenses` | Lisenser for tredjepartskomponenter. |
| `docs` | Denne veiledningen, sjekklisten for manuell akseptansetest, utgivelsesnotatene og de engelske drift-, oppgraderings- og gjenopprettingsveiledningene. |
| `README.txt` | Kort startveiledning (engelsk). |

Pakken inneholder ikke testdata, personopplysninger, passord eller utviklerverktøy.

## 3. Forutsetninger

- Windows 10 (versjon 1809 eller nyere) eller Windows 11, 64-biter.
- **Microsoft Visual C++ 2015–2022 Redistributable (x64).** Den finnes på de fleste administrerte maskiner. Mangler den, sier BirkNext fra, og IT må installere den. BirkNext installerer den aldri selv.
- Omtrent 600 MB ledig plass til den utpakkede pakken, og omtrent 1 GB til dataene dine.
- Microsoft Edge eller en annen moderne nettleser.

**Dette trenger du ikke:**

- administratorrettigheter;
- Docker eller Podman;
- WSL2 eller Hyper-V;
- egen installasjon av .NET, PostgreSQL eller k6;
- internettilgang for å starte og bruke BirkNext.

## 4. Ny installasjon

### 4.1 Hvor pakken skal ligge

- Pakk ut til en vanlig, lokal mappe som du kan skrive til, for eksempel `C:\BirkNext\<versjon>`.
- Bruk en **ny mappe for hver versjon**. Pakk aldri ut over en eldre versjon.
- Hold mappestien kort, under omtrent 130 tegn. Pakken inneholder stier på opptil 121 tegn, og Windows Utforsker klarer ikke å pakke ut stier lengre enn 260 tegn til sammen.
- Kjør aldri BirkNext direkte fra zip-filen.
- **Må bekreftes i Bufdir:** hvilken mappe som er tillatt og tar vare på filene på AVD. Se kapittel 6.

### 4.2 Kontroller pakken (anbefalt)

1. Åpne PowerShell i mappen der zip-filen ligger.
2. Kjør: `Get-FileHash .\BirkNext-Tester-Windows-x64-<versjon>.zip -Algorithm SHA256`
3. Sammenlign verdien med innholdet i `.sha256`-filen. Verdiene skal være like.

En lik kontrollsum viser at filen ikke er endret underveis. Den viser ikke hvem som har laget filen.

### 4.3 Pakk ut

Høyreklikk zip-filen, velg **Pakk ut alle**, og velg den nye mappen. Hele pakken må pakkes ut.

### 4.4 Start BirkNext

1. Dobbeltklikk **`Start-BirkNext.exe`**.
2. Et vindu åpnes og viser hva som skjer:
   - «Checking application files…» – første gang kontrolleres alle filene i pakken;
   - «Preparing local database…» og «Starting local database…»;
   - «Ready. BirkNext is running at http://localhost:5481/».
3. Nettleseren åpnes automatisk og kobles til BirkNext.
4. **La vinduet være åpent** så lenge du bruker BirkNext.

**Første oppstart** tar vanligvis omtrent ett minutt. På maskiner med strengt antivirus kan filkontrollen ta flere minutter, men vinduet viser fremdriften hele tiden. Senere oppstarter tar sekunder.

**Tilkoblingskode:** vinduet viser en kode, for eksempel `XXXX-XXXX-XXXX`. Nettleseren som BirkNext åpner, kobles til automatisk. Andre nettlesere ber om koden én gang, og igjen etter at BirkNext er startet på nytt.

### 4.5 Kontroller at BirkNext fungerer

| Kontroll | Forventet resultat |
|---|---|
| Vinduet viser «Ready. BirkNext is running at http://localhost:…/» | BirkNext kjører |
| Nettleseren viser BirkNext med menyen til venstre | Webapplikasjonen fungerer |
| Åpne **Systeminnstillinger**. Siden viser versjon og databasestatus | Tjenesten og databasen fungerer |
| Kjør `Start-BirkNext.exe --status` i PowerShell, fra pakkemappen | Versjon, kjøreprofil (TesterNative) og databasestatus vises |
| Kjør `Start-BirkNext.exe --validate` (valgfritt, med BirkNext stoppet) | «The package and this PC are ready» |

### 4.6 Avslutt BirkNext

Gjør ett av følgende:

- trykk **Ctrl+C** i BirkNext-vinduet;
- lukk vinduet;
- kjør `Start-BirkNext.exe --stop`.

BirkNext stopper da webapplikasjonen, tjenesten og databasen i riktig rekkefølge. Dataene dine beholdes. Ingenting fortsetter å kjøre i bakgrunnen. Nettleseren lukkes ikke.

Starter du `Start-BirkNext.exe` mens BirkNext allerede kjører, åpnes den som kjører. Det startes ikke en ny.

### 4.7 Hvor dataene dine ligger

- **Data:** `%LOCALAPPDATA%\BirkNext\TesterNative`. Mappen inneholder databasen, filer, logger og sikkerhetskopier. Den hører bare til din Windows-bruker og ligger utenfor pakkemappen.
- **Pakkemappen:** inneholder bare programmer, og kan byttes ut.

## 5. Oppgradering fra tidligere versjon

### 5.1 Før du oppgraderer

1. Fullfør eller lagre pågående testgjennomføringer. Bruk «Lagre fremdrift» eller «Fullfør kjøringen».
2. Lagre testplaner som har ulagrede endringer.
3. Stopp BirkNext (se 4.6).
4. Ta en egen sikkerhetskopi:
   - kjør `Start-BirkNext.exe --backup` fra den **gamle** pakkemappen, mens BirkNext er stoppet;
   - sikkerhetskopien lagres i `%LOCALAPPDATA%\BirkNext\TesterNative\backups`;
   - den kontrolleres før BirkNext melder at den er ferdig.
5. Skriv ned hvilken versjon du har. Den står i vindustittelen, og vises med `Start-BirkNext.exe --status`.

### 5.2 Installer ny versjon (manuelt)

Dette er den enkleste og alltid støttede måten:

1. Pakk ut den nye pakken til en **ny** mappe, for eksempel `C:\BirkNext\<ny versjon>`.
2. Start `Start-BirkNext.exe` fra den nye mappen.
3. Ved første oppstart oppdager BirkNext at databasen sist ble brukt av en annen versjon:
   - BirkNext kontrollerer først at det er nok ledig diskplass. Er det ikke det, stopper BirkNext uten å endre noe;
   - BirkNext tar automatisk en sikkerhetskopi (`backups\birknext-<tid>-pre-upgrade.dump`) og kontrollerer den;
   - deretter oppdateres databasen til den nye versjonen.
4. Behold den gamle mappen til du har kontrollert den nye versjonen.

### 5.3 Installer ny versjon (med oppdateringsprogrammet)

`Update-BirkNext.exe` godtar bare pakker som Windows har registrert som lastet ned fra den godkjente Azure DevOps-pipelinen. Pakker som er kopiert, sendt på e-post eller bygget lokalt, avvises. Bruk da den manuelle metoden i 5.2.

Fremgangsmåte:

1. Last ned pakken fra pipelinen i nettleseren. Ikke pakk den ut.
2. Kjør `Update-BirkNext.exe`. Etter første oppdatering finner du det også under Start-menyen → BirkNext → BirkNext Updater.
3. Velg den nedlastede zip-filen og les hva programmet skal gjøre.
4. Bekreft. Programmet installerer den nye versjonen ved siden av den gamle, stopper BirkNext, bytter versjon og starter BirkNext igjen.

### 5.4 Hva skjer med eksisterende data?

| Data | Hva skjer ved oppgradering |
|---|---|
| Konfigurasjon (testmiljøer, innstillinger) | Beholdes. Ligger i datamappen, ikke i pakken. |
| Applikasjoner og kildeimporter | Beholdes, med alle tidligere versjoner. |
| Testplaner og testtilfeller | Beholdes. |
| Testresultater og testhistorikk | Beholdes uendret. Historiske resultater skrives aldri om. |
| Testmiljøenes versjonstilknytning | Beholdes. Kontroller den etter oppgradering, se 5.5. |
| Database | Oppdateres automatisk etter en automatisk og kontrollert sikkerhetskopi. |

Oppgraderingen tilbakestiller ingenting, og du trenger ikke kjøre databasekommandoer selv.

### 5.5 Kontroller oppgraderingen

1. Vinduet viser den nye versjonen og «Ready».
2. **Prosjektimport** viser de samme applikasjonene og tidligere importer som før.
3. **Planlegg og klargjør** viser de samme testplanene.
4. **Gjennomfør og dokumenter** og historikken viser de samme testresultatene.
5. Åpne **Systeminnstillinger → Testmiljøer → Target Application**. Kontroller at testmiljøet fortsatt er knyttet til riktig applikasjonsversjon.

### 5.6 Gå tilbake til forrige versjon hvis oppgraderingen mislykkes

- **Den nye versjonen endret ikke databasen:** start den gamle `Start-BirkNext.exe` fra den gamle mappen. Brukte du oppdateringsprogrammet, kan du kjøre `Update-BirkNext.exe --rollback`.
- **Den nye versjonen endret databasen:**
  - den gamle versjonen nekter å starte og viser meldingen «The database requires a newer BirkNext than this package». Den nedgraderer aldri databasen;
  - fortsett med den nye versjonen, eller kontakt BirkNext-ansvarlig;
  - BirkNext-ansvarlig kan gjenopprette sikkerhetskopien fra før oppgraderingen (`pre-upgrade.dump`) i en **ny** datamappe. Fremgangsmåten står i den engelske veiledningen `docs\birknext-windows-tester-upgrade-recovery.md`, avsnittet «Restore a backup»;
  - arbeid som er gjort i den nye versjonen etter oppgraderingen, er ikke med i den sikkerhetskopien.
- **Kjent begrensning:** det finnes ingen egen `--restore`-kommando. Gjenoppretting gjøres av BirkNext-ansvarlig eller IT.

**Om V4 og databasen:** V4 inneholder flere databaseoppdateringer, for eksempel testplanenes livssyklus, testkjøringer og testmiljøenes versjonstilknytning. Den siste ble godkjent 29.11.2026.

- Oppdateringene legges til automatisk ved første oppstart, etter den automatiske sikkerhetskopien.
- Fordi databasen endres, kan en eldre versjon ikke startes på databasen etterpå uten gjenoppretting.
- Oppgrader derfor først én tester, og kontroller resultatet (se akseptansetest B-01 til B-08) før hele teamet oppgraderer.

## 6. Bruk på AVD (Azure Virtual Desktop)

Ingenting i dette kapitlet er kontrollert på Bufdirs AVD. Alle punkter **må bekreftes i Bufdir** under akseptansetesten.

| Tema | Slik fungerer BirkNext | Må bekreftes i Bufdir |
|---|---|---|
| Tilganger | Alt kjører som den innloggede brukeren. Ingen administratorrettigheter eller tjenester. | At AppLocker/WDAC eller SmartScreen tillater `Start-BirkNext.exe`, `BirkNext.Api.exe`, PostgreSQL-programmene og `k6.exe`. Filene er ikke kodesignert. Omgå aldri sikkerheten; be IT om en godkjenning. |
| Lagringsplassering | Data ligger i `%LOCALAPPDATA%\BirkNext\TesterNative`. | At `%LOCALAPPDATA%` beholdes mellom pålogginger, for eksempel med FSLogix eller profilbevaring. På AVD-verter som nullstilles ved utlogging, kan data ellers gå tapt. |
| H:-området | BirkNext bruker ikke H: automatisk. Databasen skal **ikke** ligge på en nettverksdisk eller et SMB-område. | Om H: eller et annet område skal brukes til pakken eller til sikkerhetskopier. Kopier gjerne sikkerhetskopier til H:, men ikke selve databasemappen. |
| Nettverk | BirkNext lytter bare lokalt (localhost): database 55432, tjeneste 5480 og webapplikasjon 5481. Er en port opptatt, velges neste ledige. Ingen brannmuråpning trengs. | At localhost-trafikk er tillatt i AVD-økten. |
| Internett | BirkNext trenger ikke internett for å starte, importere, planlegge, gjennomføre eller oversette. | At ekstern tilgang ikke kreves av noe dere skal teste. Se kapittel 7.13. |
| Flere brukere | Hver Windows-bruker får sin egen BirkNext med egen database, egne porter og egne data. Brukerne deler **ikke** applikasjoner, testplaner eller resultater. | At to brukere på samme AVD-vert kan kjøre BirkNext samtidig. Testteamet må avtale hvem som eier hvilke testplaner og resultater, fordi dataene ikke deles automatisk. |
| Interne systemer | REST-, GraphQL- og integrasjonstester går direkte fra din maskin til målet. | At AVD har nettverkstilgang og rettigheter til de interne testmålene. |

**Kjente begrensninger på AVD:**

- BirkNext er ikke testet på Bufdirs AVD.
- Pakken er ikke kodesignert.
- Det finnes ingen felles database eller felles arbeidsområde for flere testere.

## 7. Feilsøking

Vinduet til `Start-BirkNext.exe` sier alltid hva som har skjedd og hva du bør gjøre. Trenger du hjelp, kjør `Start-BirkNext.exe --diagnostics`. Kommandoen lager en zip-fil med logger og tilstand, uten passord eller koder. Send den til BirkNext-ansvarlig.

### 7.1 BirkNext starter ikke

- Les meldingen i vinduet.
- Står det at **Visual C++ Redistributable** mangler, må IT installere den.
- Står det at pakken er **ufullstendig eller endret** («incomplete / has been changed»), pakker du ut zip-filen på nytt til en ny mappe.
- Står det at **Windows ikke tillot programmet å starte** («Windows did not allow … to start»), blokkerer en sikkerhetspolicy programmet. Kontakt IT. Ikke omgå blokkeringen.
  - **Kjent på Bufdirs administrerte maskiner:** en regel i Microsoft Defender (Attack Surface Reduction) blokkerte `AIAssisted\backend\BirkNext.Api.exe` fra en nybygd pakke. Regel-ID: `01443614-CD74-433A-B99E-2ECDC07BFC25`, «Block executable files from running unless they meet a prevalence, age, or trusted list criterion».
  - I Windows Hendelsesliste står hendelsen under *Microsoft-Windows-Windows Defender/Operational*, hendelse 1121.
  - IT må godkjenne pakken, for eksempel ved signering, et unntak for pakkemappen eller en klarert pipelinepakke.

### 7.2 Webapplikasjonen er utilgjengelig

- Kontroller at BirkNext-vinduet er åpent og viser «Ready».
- Åpne adressen som vinduet viser, for eksempel `http://localhost:5481/`.
- Ber nettleseren om tilkoblingskode, skriver du inn koden fra vinduet.
- Hjelper ikke det, starter du `Start-BirkNext.exe` på nytt. Da åpnes en ny, tilkoblet nettleser.

### 7.3 Tjenesten er utilgjengelig

- BirkNext viser meldinger som «backend unreachable» eller «kunne ikke lastes».
- Stopp BirkNext og start den igjen.
- Gjentar feilen seg, kjører du `--diagnostics` og sender filen.

### 7.4 Databasen er utilgjengelig

- **«Unable to start the local database»:** start BirkNext på nytt. Gjentar det seg, sender du `--diagnostics`.
- **«Database files are present but cannot be opened»:** ikke slett noe. Send `--diagnostics`.
- **«BirkNext's local database files are missing»:** databasemappen er borte. Gjenopprett fra sikkerhetskopi (kontakt BirkNext-ansvarlig). BirkNext lager aldri en ny, tom database i stillhet.

### 7.5 Porten er allerede i bruk

BirkNext velger automatisk neste ledige port og stopper aldri andre programmer. Står det at ingen ledig port finnes, lukker du andre lokale serverprogrammer og starter igjen.

### 7.6 Manglende tilgang

- Kan du ikke skrive til pakkemappen eller `%LOCALAPPDATA%`, flytter du pakken til en mappe du eier, eller kontakter IT.
- Får du «Ingen tilgang» mot et internt testmål, må tilgangen til målet ordnes. Det er ikke en feil i BirkNext.

### 7.7 Import av kildekode mislykkes

- Bruk en zip-fil. Prosjektimport forteller hva som mangler, for eksempel spesifikasjon eller kildekode.
- Kontroller at zip-filen er hel ved å åpne den i Windows Utforsker.
- Svært store arkiver tar lengre tid. Vent til importen er ferdig før du forlater siden.

### 7.8 Feil applikasjonsversjon

- **Prosjektimport** viser hvilken import som er valgt. Velg «Show this package» på riktig import.
- Testoversikten sier fra når en nyere import finnes.
- Starter testkjøringen ikke, og meldingen sier at du ser én versjon mens testmiljøet er knyttet til en annen, gjør du ett av to:
  - velg versjonen som testmiljøet er knyttet til; eller
  - knytt testmiljøet til riktig versjon (se 7.9).

### 7.9 Testmiljøet er ikke konfigurert

Meldingen er: «Det aktive testmiljøet er ikke knyttet til noen kildeversjon».

1. Åpne **Systeminnstillinger → Testmiljøer → Target Application**.
2. Velg riktig applikasjon.
3. Trykk «Knytt testmiljøet til denne versjonen».

**Viktig:** BirkNext kontrollerer testresultater mot versjonen som **du har knyttet** testmiljøet til. BirkNext kontrollerer ikke hvilken versjon som faktisk er installert i testmiljøet. Det er testerens og testlederens ansvar at tilknytningen stemmer med det som er installert.

### 7.10 Testresultatet kan ikke lagres

| Melding | Hva du gjør |
|---|---|
| Testmiljøet er ikke knyttet til noen versjon | Se 7.9. |
| Testmiljøet er knyttet til en annen versjon enn kjøringen | Kjøringen tilhører versjonen den ble startet på. Knytt miljøet tilbake til den versjonen, eller start en ny kjøring på riktig versjon. |
| Miljøtilknytningen ble endret mens du testet | Last siden på nytt, kontroller tilknytningen og lagre igjen. |
| Midlertidig feil eller tjenesten er utilgjengelig | Det du har registrert, ligger fortsatt i skjemaet. Trykk «Lagre fremdrift» igjen når BirkNext svarer. |
| Kjøringen er endret et annet sted | Last siden på nytt. Den nyeste lagrede versjonen vises. |

### 7.11 Oversettelsen fungerer ikke

- Åpne **Systeminnstillinger → Translation**. Der skal det stå «Offline translation – Ready».
- Står det noe annet, mangler `runtime\translation` i pakken, eller den er blokkert. Pakk ut pakken på nytt eller kontakt IT.
- Når oversettelsen ikke er tilgjengelig, vises originalteksten. Ingenting går tapt.

### 7.12 Oppgraderingen mislykkes

- Les meldingen. Se også 5.6 og tabellen «Why a package can be refused» i `docs\birknext-windows-tester-upgrade-recovery.md`.
- Den gamle mappen og den automatiske sikkerhetskopien er tatt vare på.
- Slett aldri datamappen.

### 7.13 Eksterne integrasjoner er utilgjengelige

- REST-, GraphQL- og integrasjonstester, Azure DevOps-eksport, Azure-analyse og andre eksterne kilder krever nettverkstilgang til systemet det gjelder.
- BirkNext starter og fungerer uten dem. Funksjonen som trenger det eksterne systemet, viser da at det ikke er tilgjengelig.
- Kontakt eieren av systemet eller IT for tilgang. Send aldri ødeleggende forespørsler mot produksjonssystemer.

## 8. Kommandoer

Alle kommandoene kjøres fra pakkemappen.

| Kommando | Hva den gjør |
|---|---|
| `Start-BirkNext.exe` | Starter BirkNext. Kjører den allerede, åpnes den som kjører. |
| `Start-BirkNext.exe --stop` | Stopper BirkNext. |
| `Start-BirkNext.exe --status` | Viser versjon, kjøreprofil og databasestatus. |
| `Start-BirkNext.exe --backup` | Tar en kontrollert sikkerhetskopi. BirkNext må være stoppet. |
| `Start-BirkNext.exe --validate` | Kontrollerer pakken og maskinen uten å starte noe. |
| `Start-BirkNext.exe --diagnostics` | Lager en zip-fil med logger og tilstand, uten passord. |
| `Update-BirkNext.exe` | Oppgraderer fra en pipeline-pakke. |
| `Update-BirkNext.exe --rollback` | Går tilbake til forrige versjon, når databasen ikke er endret. |

Flere detaljer står på engelsk i `docs\birknext-windows-tester-installation.md` og `docs\birknext-windows-tester-upgrade-recovery.md`.
