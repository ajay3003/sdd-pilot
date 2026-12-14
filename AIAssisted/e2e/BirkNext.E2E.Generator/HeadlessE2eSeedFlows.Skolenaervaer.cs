using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

/// <summary>
/// The Skolenærvær form's field map (missing things 3.12), the one place BirkNext's Skolenærvær pack (SkoleNaervaerAltinnForm) and the
/// «Skolenærvær rapport» testflyt take it from: each logical field → its element, with as many parent names as make it unique. Where the
/// element sits (the hours at the root in one schema version, under <c>SkolenaervaerRegistrering</c> in another), the date format and the
/// number type come from the app's data model (<see cref="E2eAltinnFormSchema.Find"/>), so a new schema version needs no change here; only a
/// renamed or removed element does, and until then the run is Blokkert naming the field.
/// </summary>
public static class SkolenaervaerFormMap
{
    public const string ChildIdentifier = "Klient.Identifikator.Fodselsnummer";
    public const string PeriodFrom = "Periode.StartDato";
    public const string PeriodTo = "Periode.SluttDato";
    public const string PlannedHours = "AntallTimerEtterPlanen";
    public const string ActualHours = "AntallTimerFaktiskNaervaer";
}

/// <summary>
/// The first integration flow (design «integration flows» 2026-12-14, decisions 1–6): the Skolenærvær chain Altinn → MU → M2LB-mottaket →
/// SkoleService, built on BirkNext's own testplan «Skolenærvær – API-kall ende til ende» (m2lb-skolenaervaer-api-ende-til-ende.json): the stages
/// follow its case order and operations and each names the case it covers (<see cref="E2eStage.Covers"/>). It starts in Altinn TT02 as the
/// synthetic ID-porten TEST reporter (Test Data › Altinn, SkoleNaervaerTestIdentityDefaults) and observes through APIs only: the Altinn instance API
/// (ended, then MU's download confirmation) and SkoleService's reportMonth read as the test account. The receiver has no read API and is
/// confirmed indirectly by the report read; Service Bus is not read (decision 4); the Bufdata delivery is not implemented yet. Every reason cites
/// where it was checked (M2LB source, Meldingsutveksler source, Terraform), and «ikke funnet» means only that it was not found there.
/// </summary>
public static partial class HeadlessE2eSeedFlows
{
    public const string SkolenaervaerId = "hl-e2e:skolenaervaer-rapport";
    public const string SkolenaervaerReadId = "hl-e2e:skolenaervaer-lesing";
    public const string ChildInput = "integration.child";
    public const string ChildRegistrationInput = "integration.child.barnRegistreringId";
    public const string ReporterInput = "integration.reporter";
    /// <summary>The Test Data references BirkNext resolves from «Oppsett» (the child marked for integration flows, the reporter), by alias.</summary>
    public const string ChildReference = "{oppsett:integrasjonsbarn}";
    /// <summary>The integration child's barnRegistreringId in M2LB QA (Oppsett): the report read needs it, the Altinn form uses the identifier.</summary>
    public const string ChildRegistrationReference = "{oppsett:integrasjonsbarn-registrering}";
    public const string ReporterReference = "{oppsett:innsender}";
    /// <summary>The testplan the flow is built on, and the two that overlap it.</summary>
    public const string PlanName = "Skolenærvær – API-kall ende til ende";
    private const string PackSource = "Source:BirkNext testplan «Skolenærvær – API-kall ende til ende» (SN-API-01–08) + Skolenærvær-pakken (Rapportmottak)";
    private const string NoTimeEvidence = "Ingen målte tider i Messaging Review, Gateway Review eller pakken; standardgrense";
    /// <summary>
    /// MU polls Altinn every 10 minutes in QA (or gets the webhook sooner): the poll interval plus 5 minutes margin.
    /// </summary>
    public const string MuPollEvidence = "Fra Terraform (pollingintervall): altinn_polling_schedule = \"00:10:00\" i iac-meldingsutveksler/vars_samhandling_qa.tfvars:52 "
        + "(webhook https://meldingsutvekslerqa.bufetat.no/api/altinn/webhook, :48), pluss 5 min margin";
    private const string SkoleGraphQl = "Source:M2LB Frontend/src/M2LB.Frontend.Web/GraphQL/Skole/Queries.graphql#GetReportMonth";
    private const string ReportMonthDocument = """
        query GetReportMonth($barnRegistreringId: UUID!, $period: String!) {
            reportMonth(barnRegistreringId: $barnRegistreringId, period: $period) {
                barnRegistreringId
                readable
                period
                periodState
                expectedToReport
                reports {
                    period
                    fromDate
                    toDate
                    receivedAt
                    provisional
                }
            }
        }
        """;
    /// <summary>The access SkoleService evaluates per child (ReportReadQuery.cs:9-11): a child the caller may not read is <c>readable: false</c>, never 403.</summary>
    public const string ViewReportAccess = "SkoleService:ViewReport for barnet (vurderes per barn i SkoleService, ReportReadQuery.cs:9)";

    public static E2eFlow Skolenaervaer() => new(
        FlowId: SkolenaervaerId,
        Name: "Skolenærvær rapport",
        Description: "Beviser kjeden fra Altinn via Meldingsutveksler og M2LB-mottaket til SkoleService med API-er: en syntetisk innsender sender en skolenærværsrapport for et "
            + "syntetisk barn i Altinn TT02, Altinn-instansen avsluttes, MU bekrefter nedlastingen på instansen, og SkoleService viser rapporten for barnet og perioden "
            + "(reportMonth som testkontoen). Bygget på testplanen «" + PlanName + "» (SN-API-01, -02, -05, -06, -08); samme kjede gjøres manuelt i "
            + "«M03 – Manuell integrasjonstest» (MT-01, MT-02), og lesingen for de faste QA-barna står i «US 51990 – Skoletjeneste via API Quality Review». "
            + "Ikke overlapp med utviklertestene: mottaksmekanismen (Idempotency-Key, 422-avvisning, pause og nye forsøk, kontraktsbrudd, tilgang per app-rolle) "
            + "dekkes av UtdanningIngestContractTests, ReportIntake*Tests, ErrorHandlingTests og CreateAndChangeTests. Flyten låser aldri en periode "
            + "(SN-API-08 kan bare kjøres én gang per periode; en ny lås gir 409 og er ikke en feil).",
        RequiredRole: "PRIV i Altinn TT02 (syntetisk innsender); " + ViewReportAccess + " for testkontoen",
        Classification: E2eClassification.ChangesData,
        Inputs:
        [
            new(ChildInput, "Syntetisk barn merket for integrasjonsflyter", ChildReference),
            new(ChildRegistrationInput, "Integrasjonsbarnets barnRegistreringId i M2LB QA", ChildRegistrationReference),
            new(ReporterInput, "Syntetisk innsender (ID-porten TEST)", ReporterReference),
        ],
        Steps: [],
        NotCovered: null,
        Integration: new E2eIntegration(
            E2eCategories.Integration,
            new E2eAltinnStart(
                AppId: "buf/skolenaervaer",
                FormDataType: "bufdir_barnevern_tiltak_skolenaervaer_v2_0_0_altinn",
                ContentType: "application/xml",
                RootElement: "Skolenaervaer",
                Namespace: "https://bufdir.no/barnevern.tiltak.skolenaervaer.v2.0.0.altinn",
                Fields:
                [
                    new(SkolenaervaerFormMap.ChildIdentifier, E2eFormValue.ChildIdentifier),
                    new(SkolenaervaerFormMap.PeriodFrom, E2eFormValue.PeriodFrom),
                    new(SkolenaervaerFormMap.PeriodTo, E2eFormValue.PeriodTo),
                    new(SkolenaervaerFormMap.PlannedHours, E2eFormValue.Literal, "20"),
                    new(SkolenaervaerFormMap.ActualHours, E2eFormValue.Literal, "18"),
                ],
                ChildInput: ChildInput,
                ReporterInput: ReporterInput),
            [
                new(1, "Send inn rapporten i Altinn TT02", E2eStageKind.Start, "Altinn TT02 (buf/skolenaervaer)", E2eIdentity.IdPortenTestReporter, E2eStageObserver.AltinnSubmit,
                    "Instansen er opprettet med dataelementet bufdir_barnevern_tiltak_skolenaervaer_v2_0_0_altinn, skjemaet lagret og validert uten feil, og prosessen ført videre én gang",
                    ChangesData: true, Covers: "SN-API-01 steg 1"),
                new(2, "Altinn-instansen er avsluttet", E2eStageKind.WaitUntil, "Altinn TT02 instans-API", E2eIdentity.IdPortenTestReporter, E2eStageObserver.AltinnInstanceEnded,
                    "Instansen er fullført (app.instance.process.completed); avsluttet i Altinn er ikke mottatt i MU", Wait: E2eWaitLimit.Default(NoTimeEvidence),
                    Covers: "SN-API-01 steg 2"),
                new(3, "MU har hentet rapporten", E2eStageKind.WaitUntil, "Altinn TT02 instans-API (Meldingsutveksler)", E2eIdentity.IdPortenTestReporter,
                    E2eStageObserver.AltinnDownloadConfirmed,
                    "Instansen har nedlastingsbekreftelse fra «buf»: MU bekrefter først når Service Bus har tatt imot alle meldingene i instansen "
                        + "(Buf.Meldingsutveksler.Service/src/Altinn/Service/AltinnService.cs:274-282, AckMode AfterConfirmation)",
                    Wait: new E2eWaitLimit(900, false, MuPollEvidence, 30), Covers: "SN-API-02 steg 1"),
                new(4, "M2LB-mottaket har levert rapporten til SkoleService", E2eStageKind.WaitUntil, "M2LB MeldingsutvekslerReceiver", E2eIdentity.None, E2eStageObserver.NotObservable,
                    "Mottaket har lest MU-køen og sendt rapporten til SkoleService (POST /api/skole/v1/skolenaervaer/reports, rollen Skolenaervaer.Submit)",
                    NotObservableReason: "Mottaket har ikke noe lese-API: bare helsesjekker ble funnet (MeldingsutvekslerReceiver/src/M2LB.MeldingsutvekslerReceiver.Host/Program.cs:99). "
                        + "Leveransen går til ReportIntakeEndpoint (SkoleService/src/M2LB.SkoleService.Api/Rest/ReportIntake/ReportIntakeEndpoint.cs:17). "
                        + "Stadiet bekreftes indirekte når stadium 6 viser rapporten.",
                    ConfirmedBy: 6, Covers: "SN-API-02 steg 2"),
                new(5, "SkolenaervaerReportChanged er publisert", E2eStageKind.WaitUntil, "Service Bus (skole.rapporter)", E2eIdentity.None, E2eStageObserver.NotObservable,
                    "Én hendelse for rapporten, uten fødselsnummer",
                    NotObservableReason: "Hendelsen finnes bare på Service Bus-emnet skole.rapporter (SkoleService/src/M2LB.SkoleService.Infrastructure/Messaging/WolverineSetup.cs:51; "
                        + "iac-m2lb layers/02-shared/service_bus_topology.tf:76). Køer og emner leses ikke i første versjon (beslutning 4: bare API-er). "
                        + "Testplanen «" + PlanName + "» dekker den i BirkNext (SN-API-05, med tilsyn).",
                    Covers: "SN-API-05"),
                new(6, "SkoleService viser rapporten for barnet", E2eStageKind.WaitUntil, "M2LB (SkoleService GraphQL)", E2eIdentity.TestAccount, E2eStageObserver.M2lbApi,
                    "reportMonth for barnet og perioden: samme barn, samme periode, minst én mottatt rapport — lest som testkontoen",
                    Wait: E2eWaitLimit.Default(NoTimeEvidence),
                    Read: new(1, "Les månedsrapporten (reportMonth)", "/api/skole", E2eStepKind.GraphQl, "POST", "/api/skole/graphql", "GetReportMonth",
                        ReportMonthDocument,
                        $$"""{"barnRegistreringId":"{input:{{ChildRegistrationInput}}}","period":"{var:period}"}""",
                        [],
                        [
                            new(E2eCheckKind.Status),
                            new(E2eCheckKind.NoGraphQlErrors),
                            new(E2eCheckKind.Readable, "data.reportMonth.readable", Label: ViewReportAccess),
                            new(E2eCheckKind.EqualsValue, "data.reportMonth.barnRegistreringId", "{input:" + ChildRegistrationInput + "}", "samme barn som i innsendingen"),
                            new(E2eCheckKind.EqualsValue, "data.reportMonth.period", "{var:period}", "samme periode som i innsendingen"),
                            new(E2eCheckKind.Present, "data.reportMonth.periodState", Label: "periodestatusen finnes"),
                            new(E2eCheckKind.NotEmpty, "data.reportMonth.reports", Label: "rapporten for perioden er mottatt"),
                        ],
                        SkoleGraphQl),
                    Covers: "SN-API-06 steg 2"),
                new(7, "Bufdata har fått perioden", E2eStageKind.WaitUntil, "Bufdata", E2eIdentity.None, E2eStageObserver.NotImplemented,
                    "Den låste perioden er levert til Bufdata (Parquet), uten rader for Kode 6/7-barn",
                    NotObservableReason: "Ikke implementert ennå (bekreftet av produkteier 2026-12-14). Bakgrunn: lagringen for leveransen er deklarert i Terraform "
                        + "(iac-m2lb layers/03-data/storage_skolelev.tf:66, skole_delivery_retention_days), men Bufdatas lesetilgang er tom i QA "
                        + "(bufdata_principal_object_id = \"\" i environments/qa.tfvars:264; tilgangen lages bare når den er satt, layers/03-data/bufdata_storage_rbac.tf:9), "
                        + "og Parquet.Net er godkjent (ADR-028, SkoleService/docs/adr-028-godkjenning.md:6). Leveransen kommer først etter periodelåsen, som flyten aldri gjør.",
                    Covers: "SN-API-08 steg 3"),
            ],
            RunReference: "Skjemaet BirkNext fyller (barn, periode, timer) har ikke noe felt kjeden tar vare på for en kjøringsreferanse; Meldingshode settes av Altinn-appen. "
                + "Kjøringen følges derfor på Altinn-instansen (inst-…), og kjøringsreferansen står i testresultatet."));

    /// <summary>
    /// The read-only part of the plan (SN-API-06 / US 51990-02, -03) as an ordinary read flow that runs on pull requests: reportMonth for the fixed
    /// QA children of Test Data «us51990-barn», as the test account. Creates nothing.
    /// </summary>
    public static E2eFlow SkolenaervaerLesing() => new(
        FlowId: SkolenaervaerReadId,
        Name: "Skolenærvær lesing",
        Description: "Beviser at SkoleService svarer på reportMonth for de faste QA-barna i Test Data «us51990-barn» som testkontoen, med samme barn og periode "
            + "og riktig tilgang (readable). Lesedelen av testplanen «" + PlanName + "» (SN-API-06) og «US 51990 – Skoletjeneste via API Quality Review» (US51990-02, -03); "
            + "endrer ingenting. Ikke overlapp med utviklertestene: mottaksmekanismen dekkes av ReportIntake*Tests og ErrorHandlingTests.",
        RequiredRole: ViewReportAccess,
        Classification: E2eClassification.ReadOnly,
        Inputs:
        [
            new("skole.rapportBarn", "Barn med mottatt rapport (US 51990)", "{testdata:us51990-barn/barn-rapport/barnRegistreringId}"),
            new("skole.rapportPeriode", "Perioden for barnet med rapport", "{testdata:us51990-barn/barn-rapport/periode}"),
            new("skole.manglerBarn", "Barn som mangler rapport (US 51990)", "{testdata:us51990-barn/barn-fire-anand/barnRegistreringId}"),
            new("skole.manglerPeriode", "Perioden for barnet som mangler rapport", "{testdata:us51990-barn/barn-fire-anand/periode}"),
        ],
        Steps:
        [
            ReportMonthStep(1, "Barnet med rapport har en mottatt rapport", "skole.rapportBarn", "skole.rapportPeriode",
                new(E2eCheckKind.NotEmpty, "data.reportMonth.reports", Label: "minst én mottatt rapport (US51990-02)")),
            ReportMonthStep(2, "Barnet uten rapport forventes å rapportere", "skole.manglerBarn", "skole.manglerPeriode",
                new(E2eCheckKind.EqualsValue, "data.reportMonth.expectedToReport", "true", "barnet forventes å rapportere (US51990-03)")),
        ]);

    private static E2eStep ReportMonthStep(int number, string name, string child, string period, E2eCheck expectation) =>
        new(number, name, "/api/skole", E2eStepKind.GraphQl, "POST", "/api/skole/graphql", "GetReportMonth", ReportMonthDocument,
            "{\"barnRegistreringId\":\"{input:" + child + "}\",\"period\":\"{input:" + period + "}\"}",
            [],
            [
                new(E2eCheckKind.Status),
                new(E2eCheckKind.NoGraphQlErrors),
                new(E2eCheckKind.Readable, "data.reportMonth.readable", Label: ViewReportAccess),
                new(E2eCheckKind.EqualsValue, "data.reportMonth.barnRegistreringId", "{input:" + child + "}", "samme barn som i Test Data"),
                new(E2eCheckKind.EqualsValue, "data.reportMonth.period", "{input:" + period + "}", "samme periode som i Test Data"),
                expectation,
            ],
            SkoleGraphQl);

    /// <summary>The origin text of the integration flow's stages (shown on «Flyter»).</summary>
    public const string SkolenaervaerOrigin = PackSource;
}
