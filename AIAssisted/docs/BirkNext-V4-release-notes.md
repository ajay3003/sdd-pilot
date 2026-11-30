# BirkNext V4 – utgivelsesnotater

**Utgave:** utgivelseskandidat for manuell akseptansetest, 30.11.2026.
**Målgruppe:** manuelle og tekniske testere, og testledere.

> BirkNext V4 er klar for akseptansetest i Bufdir. Den er **ikke** godkjent for bruk ennå. Godkjenning skjer etter at testteamet har gjennomført den manuelle akseptansetesten (`BirkNext-V4-manuell-akseptansetest.md`).

---

## Hva er nytt i V4?

V4 gjør BirkNext til et arbeidsverktøy for hele testløpet. Den manuelle testeren kan gå fra en importert applikasjon til gjennomførte og dokumenterte tester i én sammenhengende arbeidsflate:

**Finn og forstå → Planlegg og klargjør → Gjennomfør og dokumenter.**

Samtidig sørger BirkNext for at resultater alltid hører til riktig applikasjon og riktig versjon.

## Viktigste forbedringer

- **Én arbeidsflate for manuell testing på norsk:**
  - **Testoversikt** gir status;
  - **Finn og forstå** viser scenarioer og testtilfeller;
  - **Planlegg og klargjør** brukes til testplaner;
  - **Gjennomfør og dokumenter** brukes til testkjøringer.
- **Riktig versjon, alltid:** du velger hvilken import (versjon) av en applikasjon du ser på. Testmiljøet knyttes eksplisitt til én versjon, og BirkNext nekter å lagre resultater mot feil versjon.
- **Historikken bevares:** eldre testkjøringer beholder innholdet de ble gjennomført med, også etter at en nyere versjon er importert.
- **Store prosjekter:** filtrering og telling er fullstendig også med tusenvis av scenarioer. Ingenting kuttes bort i stillhet.
- **Frakoblet oversettelse:** engelske testtilfeller oversettes til norsk på din egen maskin, uten internett.

## Forbedringer for manuelle testere

- Scenarioene og testtilfellene er hovedinnholdet. Brukerhistorier, funksjonelle krav og kildeinformasjon vises som støtte når du trenger dem.
- Søk og filtre i Finn og forstå gir alltid et fullstendig og riktig antall treff.
- Testtilfeller kan redigeres, gjennomgås og godkjennes i planen. Ulagrede endringer varsles.
- Testplaner har versjonshistorikk.
- Testtilfeller kan eksporteres til fil (Excel eller CSV) for Azure DevOps Test Plans. Direkte overføring finnes som et valg.
- Under gjennomføringen kan du:
  - registrere bestått, feilet, blokkert og ikke kjørt per steg;
  - skrive faktisk resultat og notater;
  - legge ved skjermbilder og andre filer;
  - registrere feil;
  - lagre fremdriften og fortsette senere;
  - fullføre eller avbryte kjøringen med begrunnelse.
- En kjøring som pågår for et testtilfelle, gjenopptas i stedet for at det startes en ny.
- Kjøringsresultater og feillister kan lastes ned som CSV.

## Forbedringer for tekniske testere

- Egen arbeidsflate for teknisk testing, med tekniske testplaner, registrering av resultater og et teknisk dashboard.
- Spesifikasjoner med flere dokumenter håndteres, slik at alle krav kommer med.
- Tester som er funnet i kildekoden, vises som bevis, men telles aldri som utført.
- REST-, GraphQL- og integrasjonsgjennomgang er tilgjengelig.

  **Merk:** disse er bare kontrollert mot lokale testservere i utviklingsmiljøet. De må prøves mot Bufdirs egne testmål i akseptansetesten.

## Applikasjons- og versjonshåndtering

- Prosjektimport tar imot en applikasjon som zip-fil, med spesifikasjon og kildekode.
- En ny import av samme applikasjon blir en ny versjon. Tidligere versjoner beholdes og kan åpnes.
- Du ser alltid hvilken versjon som vises (filnavn, importtidspunkt og kontrollsum). Testoversikten sier fra når en nyere import finnes.
- Bytte mellom applikasjoner og versjoner gjelder alle sider. Innhold fra én applikasjon vises ikke hos en annen.
- Er det aktive testmiljøet knyttet til en annen applikasjon enn den du har valgt, står det tydelig øverst på siden.

## Sporbarhet

- Scenarioer har stabil identitet på tvers av versjoner, slik at planer og valg følger applikasjonen til en ny versjon.
- Endringsanalyse og sporbarhet viser:
  - nye, endrede og fjernede krav og scenarioer;
  - berørte testplaner;
  - behov for retesting.

## Testplanlegging

- Velg scenarioer i Finn og forstå, og lag en testplan.
- Klargjør steg, forventede resultater, testdata og forutsetninger.
- Manglende informasjon vises tydelig.

## Testgjennomføring

- En testkjøring startes for et bestemt testmiljø og en bestemt versjon.
- BirkNext kontrollerer på serveren, ved start, lagring og fullføring, at testmiljøet fortsatt er knyttet til versjonen kjøringen gjelder. Er det ikke det, avvises lagringen, og ingenting endres.
- Lagring som feiler (for eksempel når tjenesten er midlertidig utilgjengelig), kan prøves igjen uten at resultater dobles.

## Testmiljø og versjonskontroll

- Testmiljøet knyttes til en versjon under **Systeminnstillinger → Testmiljøer → Target Application** med knappen **«Knytt testmiljøet til denne versjonen»**. Endringen lagres med hvem som gjorde den og når.
- Endrer to personer tilknytningen samtidig, avvises den siste, slik at ingen overskriver den andre uten å vite det.

> **Viktig begrensning:** BirkNext kontrollerer resultatene mot versjonen som **du har knyttet** testmiljøet til. BirkNext kontrollerer **ikke** hvilken versjon som faktisk er installert i testmiljøet.
>
> Testleder og testere har ansvaret for at tilknytningen i BirkNext stemmer med det som er installert. Dette er en bevisst avgrensning og ikke en feil.

## Funn blir testtilfeller (nytt etter Round 11)

- Et funn i **API Quality Review**, **Frontend Quality Review** eller **Integration Review** kan gjøres om til et testtilfelle med **«Prepare test»**.
- Slik fungerer det:
  - du velger testplan, testtype (teknisk eller manuell) og tittel;
  - testtilfellet husker hvilket funn og hvilken kjøring det kom fra;
  - i Planlegg og klargjør står det «Forberedt fra et funn i …», med lenken «Åpne funnet» til nøyaktig den kjøringen;
  - samme funn kan ikke legges inn to ganger i samme plan; funnet viser i stedet lenken til testtilfellet;
  - testtilfellet starter som «ikke kjørt» og har sitt eget resultat. Funnet beholder sin status i gjennomgangen.

## Rapportering

- Dashboard viser **«Release evidence by owner»**: siste resultat fra hver eier side om side, med tidspunkt og testmiljø. Eierne er:
  - manuell og teknisk testkjøring;
  - API-, integrasjons- og frontendgjennomgang;
  - ytelse;
  - Critical E2E.

  BirkNext slår dem ikke sammen til én beslutning. «Not run» og «Could not be read» vises som det de er, aldri som grønt.
- Impact Analysis og Sporbarhet sier nå hvilken modell for sammenhenger de bygger på (lagrede sporingslenker eller gjennomgåtte relasjoner), og at de to kan avvike.

- Testoversikten viser bestått, feilet, blokkert og ikke kjørt. Tallene stemmer med de registrerte resultatene og med listene du kommer til når du klikker på dem.
- Teknisk dashboard, Delivery Overview og Delivery Reports viser bare den valgte applikasjonen.
- Release Readiness-siden er avviklet; gamle lenker går til Dashboard. Avsnittet «Test and release evidence» på Dashboard bygger bare på dokumentasjonsgjennomgangen. Det sier nå tydelig at kjørte tester, de spesialiserte gjennomgangene og release-porten i Critical E2E Regression ikke er med.
- Testtilfeller uten gjennomføring vises som «ikke kjørt», aldri som bestått.

## Ytelsesforbedringer

- Telling og filtrering i store prosjekter (testet med 5 000 scenarioer) er fullstendig og riktig.
- Doble forespørsler til tjenesten er fjernet.
- **Kjent:** svært store lister (2 000 rader eller flere) i Finn og forstå tar fortsatt merkbar tid å vise. Se «Kjente begrensninger».

## Rettede feil (utvalg)

- Resultater kunne tidligere lagres mot et testmiljø som var knyttet til en annen versjon. Nå avvises det på serveren.
- Gjennomføringen endret tidligere testmiljøets versjonstilknytning automatisk. Nå skjer det bare når du selv velger det.
- Feilmeldinger viste tekniske ID-er. Nå sier de hva som er galt og hva du skal gjøre.
- Toppen av siden kunne vise testmiljøets applikasjon uten å si at den var en annen enn den valgte. Nå står det tydelig.
- Filtre og antall i store prosjekter kunne bli ufullstendige. Nå er de fullstendige.
- Oversettelsesprogrammet kunne gjøre at BirkNext-pakken ble avvist ved senere oppstart. Det er rettet.

## Kjente begrensninger

| Begrensning | Hva det betyr for deg |
|---|---|
| BirkNext kontrollerer ikke hvilken versjon som faktisk er installert i testmiljøet | Kontroller selv at tilknytningen i Target Application stemmer. |
| Ingen felles database for flere testere | Hver Windows-bruker har sin egen BirkNext med egne data. Teamet må avtale hvordan planer og resultater deles, for eksempel med eksport eller rapporter. |
| Ikke testet på Bufdirs AVD | Installasjon, tilganger, lagring og flere brukere på AVD kontrolleres i akseptansetesten. |
| REST-, GraphQL- og integrasjonstester er ikke prøvd mot ekte interne mål | Kontrolleres i akseptansetesten (område H). |
| Pakken er ikke kodesignert | IT kan måtte godkjenne programmene i AppLocker/WDAC eller Microsoft Defender. En Defender-regel som stopper ukjente programmer, blokkerte BirkNext-tjenesten i en nybygd pakke på en Bufdir-maskin. BirkNext sier da tydelig fra («Windows did not allow the BirkNext service to start»). |
| Oppdateringsprogrammet godtar bare pakker fra Azure DevOps-pipelinen | Lokalt bygget pakke installeres ved å pakke ut og starte. |
| Ingen egen gjenopprettingskommando | Gjenoppretting fra sikkerhetskopi gjøres av BirkNext-ansvarlig eller IT. |
| Store lister (2 000+ rader) vises tregt | Bruk filtre for å begrense listen. |
| BirkNext slår ikke sammen resultatene til én releasebeslutning | Dashboard viser hver eiers siste resultat side om side («Release evidence by owner»). Testleder vurderer dem; godkjenning skjer utenfor BirkNext. |
| Funn blir ikke automatisk til testtilfeller | Du velger selv «Prepare test» på funnet (se «Funn blir testtilfeller» over). Bare API Quality Review har egen oppfølgingsstatus på selve funnet. For funn i frontend- og integrasjonsgjennomgangen registreres feilen på testtilfellets kjøring. |
| Noen felles overskrifter, menyer og systeminnstillinger er på engelsk | Arbeidsflatene for manuell testing er på norsk. |
| Søk mangler i Finn og analyser (teknisk), og planrevisjon vises ikke på siden for tekniske planer | Mindre mangler som ikke hindrer bruk. |

## Installasjon og oppgradering

Se `BirkNext-V4-installasjon-og-oppgradering.md`. Kort fortalt:

- **Ny installasjon:** pakk ut zip-filen til en ny mappe og start `Start-BirkNext.exe`. Ingen administratorrettigheter, Docker eller internett trengs.
- **Oppgradering:**
  - ta sikkerhetskopi med `Start-BirkNext.exe --backup`;
  - pakk ut V4 i en ny mappe og start den;
  - BirkNext tar automatisk en kontrollert sikkerhetskopi før databasen oppdateres;
  - dataene dine beholdes.
- **Etter oppgradering:** kontroller at testmiljøet er knyttet til riktig versjon.

## Hva testteamet må kontrollere før endelig godkjenning

1. At BirkNext installeres, starter og beholder data på **Bufdirs AVD**, også etter ny pålogging.
2. At oppgradering fra versjonen dere bruker i dag, bevarer applikasjoner, planer og resultater.
3. At hele arbeidsflyten fungerer med en **ekte intern applikasjon**: import, Finn og forstå, plan, gjennomføring og rapport.
4. At REST-, GraphQL- og integrasjonstester fungerer mot **autoriserte interne testmål**.
5. At flere testere kan bruke BirkNext samtidig på samme AVD-vert, og at teamet har en rutine for samarbeid.
6. At sikkerhetskopi og gjenoppretting fungerer etter en avtalt rutine.
7. At testerne kan bruke BirkNext uten hjelp fra utvikler.
8. Hvem som har ansvaret for at testmiljøets versjonstilknytning stemmer med det som er installert.

Alle punktene er beskrevet som konkrete tester i `BirkNext-V4-manuell-akseptansetest.md`.
