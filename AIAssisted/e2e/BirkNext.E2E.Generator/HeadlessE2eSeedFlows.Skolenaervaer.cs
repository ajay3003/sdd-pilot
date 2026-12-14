using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

/// <summary>
/// The first integration flow (design «integration flows» 2026-12-14, decisions 1–6): the Skolenærvær chain Altinn → MU → MM → Skolenærvær,
/// ending in a read in M2LB. Built from BirkNext's Skolenærvær pack (journey «Rapportmottak»: its Altinn executor becomes Start, its instance
/// observer becomes «Wait until») and the composite chain's stage order. It starts in Altinn TT02 as the synthetic ID-porten TEST reporter and
/// observes through APIs only (Altinn's instance API, M2LB's APIs). MU, MM, the M2LB report and Bufdata have no readable API today, so they are
/// «Ikke observerbar» (Ikke vurdert), never green; the reasons are the pack's own findings (docs/skolenaervaer-cross-repo-verification.md).
/// </summary>
public static partial class HeadlessE2eSeedFlows
{
    public const string SkolenaervaerId = "hl-e2e:skolenaervaer-rapport";
    public const string ChildInput = "integration.child";
    public const string ReporterInput = "integration.reporter";
    /// <summary>The Test Data references BirkNext resolves from «Oppsett» (the child marked for integration flows, the reporter), by alias.</summary>
    public const string ChildReference = "{oppsett:integrasjonsbarn}";
    public const string ReporterReference = "{oppsett:innsender}";
    private const string PackSource = "Source:BirkNext Skolenærvær-pakken (Rapportmottak) + sammensatt kjede i Integrasjonstesting";
    private const string NoTimeEvidence = "Ingen målte tider i Messaging Review, Gateway Review eller pakken; standardgrense";

    public static E2eFlow Skolenaervaer() => new(
        FlowId: SkolenaervaerId,
        Name: "Skolenærvær rapport",
        Description: "Beviser kjeden fra Altinn via MU og MM til Skolenærvær så langt den kan leses med API-er: en syntetisk innsender sender en skolenærværsrapport for et "
            + "syntetisk barn i Altinn TT02, og Altinn-instansen avsluttes. MU, MM, rapporten i M2LB og Bufdata har ikke noe API BirkNext kan lese ennå; de vises som "
            + "«Ikke observerbar» og er aldri grønne. Utviklernes tester dekker hver tjeneste og kontraktene; denne flyten beviser bare at kjeden starter ekte i TT02.",
        RequiredRole: "PRIV i Altinn TT02 (syntetisk innsender); ingen M2LB-rolle før M2LB-stadiet kan leses",
        Classification: E2eClassification.ChangesData,
        Inputs:
        [
            new(ChildInput, "Syntetisk barn merket for integrasjonsflyter", ChildReference),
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
                    new("Klient.Identifikator.Fodselsnummer", E2eFormValue.ChildIdentifier),
                    new("Periode.StartDato", E2eFormValue.PeriodFrom, DateFormat: "date-time"),
                    new("Periode.SluttDato", E2eFormValue.PeriodTo, DateFormat: "date-time"),
                    new("AntallTimerEtterPlanen", E2eFormValue.Literal, "20"),
                    new("AntallTimerFaktiskNaervaer", E2eFormValue.Literal, "18"),
                ],
                ChildInput: ChildInput,
                ReporterInput: ReporterInput),
            [
                new(1, "Send inn rapporten i Altinn TT02", E2eStageKind.Start, "Altinn TT02 (buf/skolenaervaer)", E2eIdentity.IdPortenTestReporter, E2eStageObserver.AltinnSubmit,
                    "Instansen er opprettet, skjemaet lagret og validert uten feil, og prosessen ført videre én gang (sendt inn ≠ mottatt i MU)", ChangesData: true),
                new(2, "Altinn-instansen er avsluttet", E2eStageKind.WaitUntil, "Altinn TT02 instans-API", E2eIdentity.IdPortenTestReporter, E2eStageObserver.AltinnInstanceEnded,
                    "Instansens prosess har sluttsteg (avsluttet i Altinn ≠ mottatt i MU)", Wait: E2eWaitLimit.Default(NoTimeEvidence)),
                new(3, "Følg instansen til MU-meldingen", E2eStageKind.Follow, "Altinn til MU", E2eIdentity.None, E2eStageObserver.NotObservable,
                    "Altinn-instansen og MU-meldingen er den samme rapporten", Follows: "Altinn-instans til MU-melding (Meldingshode/Id)",
                    NotObservableReason: "Meldingshode/Id settes av Altinn-appen og vises ikke i noe API BirkNext kan lese, og MU har ikke noe lese-API. Kjøringen følges på Altinn-instansen."),
                new(4, "MU har mottatt og lagret meldingen", E2eStageKind.WaitUntil, "MU", E2eIdentity.None, E2eStageObserver.NotObservable,
                    "MU har lagret den krypterte meldingen og lagt referansen på køen", Wait: E2eWaitLimit.Default(NoTimeEvidence),
                    NotObservableReason: "MU har ikke noe lese-API. Køer og meldingsmegler leses ikke i første versjon (beslutning 4: bare API-er)."),
                new(5, "MM har validert og sendt rapporten videre", E2eStageKind.WaitUntil, "MM", E2eIdentity.None, E2eStageObserver.NotObservable,
                    "MM har hentet, dekryptert, validert (XSD) og mappet rapporten og sendt den til Skolenærvær", Wait: E2eWaitLimit.Default(NoTimeEvidence),
                    NotObservableReason: "MMs utfall finnes bare i telemetri (Application Insights), ikke i et API."),
                new(6, "M2LB viser rapporten for barnet", E2eStageKind.WaitUntil, "M2LB (Skolenærvær)", E2eIdentity.TestAccount, E2eStageObserver.NotObservable,
                    "Samme barn, samme periode, status Mottatt — lest som testkontoen", Wait: E2eWaitLimit.Default(NoTimeEvidence),
                    NotObservableReason: "Skolenærvær har ingen lesekontrakt for rapportstatus ennå (eier: Skole-teamet). Den eneste GraphQL-lesingen viser barn som MANGLER rapport, og ruten i Proxy avviser alle tokens til Skoletjenestens app-registrering finnes."),
                new(7, "Bufdata har fått perioden", E2eStageKind.WaitUntil, "Bufdata", E2eIdentity.None, E2eStageObserver.NotObservable,
                    "Den låste perioden er levert til Bufdata", Wait: E2eWaitLimit.Default(NoTimeEvidence),
                    NotObservableReason: "Leveransen til Bufdata finnes ikke ennå (ADR-028), og perioden låses bare av en operatør."),
            ],
            RunReference: "Skjemaet BirkNext fyller (barn, periode, timer) har ikke noe felt kjeden tar vare på for en kjøringsreferanse; Meldingshode settes av Altinn-appen. "
                + "Kjøringen følges derfor på Altinn-instansen (inst-…), og kjøringsreferansen står i testresultatet."));

    /// <summary>The origin text of the integration flow's stages (shown on «Flyter»).</summary>
    public const string SkolenaervaerOrigin = PackSource;
}
