using BirkNext.HeadlessE2E;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14 Headless E2E (Norwegian pages): routes, tab texts, status words and colours (the kit's one status rule: Bestått green, Feilet red,
/// Blokkert orange, Ikke kjørt grey), and which Target Environments may be chosen (QA, test and dev kinds — never production; the server checks again).
/// </summary>
public static class HeadlessE2ePresentation
{
    public const string Route = "headless-e2e";
    public const string FlowsRoute = "headless-e2e/flows";
    public const string ReviewRoute = "headless-e2e/review";
    public const string ResultsRoute = "headless-e2e/results";
    public const string SetupRoute = "headless-e2e/setup";
    public const string FeatureVisibilityHref = "/admin/system-settings?section=feature-visibility";
    public const string TargetEnvironmentsHref = "/target-environments";
    public const string TestDataHref = "/test-data";

    public const string OverviewView = "overview";
    public const string FlowsView = "flows";
    public const string ReviewView = "review";
    public const string ResultsView = "results";
    public const string SetupView = "setup";

    public static string ViewOf(string relativePath)
    {
        var path = relativePath.Split('?', '#')[0].Trim('/').ToLowerInvariant();
        return path switch
        {
            FlowsRoute => FlowsView,
            ReviewRoute => ReviewView,
            ResultsRoute => ResultsView,
            SetupRoute => SetupView,
            _ => OverviewView,
        };
    }

    public static IReadOnlyList<Tabs.TabItem> Views() =>
    [
        new(OverviewView, "Oversikt", IconName.House, Href: "/" + Route, Tip: "Hva som er klart, hva som mangler og siste resultater"),
        new(FlowsView, "Flyter", IconName.Branching, Href: "/" + FlowsRoute, Tip: "Flytene BirkNext genererer tester for: steg eller stadier, inndata og sjekker"),
        new(ReviewView, "Generer og gjennomgå", IconName.FileCode, Href: "/" + ReviewRoute, Tip: "Lag testene, se endringene og send dem som en gren til M2lbE2eTests"),
        new(ResultsView, "Resultater", IconName.TestFlask, Href: "/" + ResultsRoute, Tip: "Importer TRX-filen fra pipelinen og se resultatet per flyt og steg"),
        new(SetupView, "Oppsett", IconName.Cog, Href: "/" + SetupRoute, Tip: "Repo, målgren, variabelgruppe, testkonto og QA-miljø"),
    ];

    // ── Phase 2: flow state (an approval state, not a test result) ──

    public static string StateText(HeadlessE2eFlowState state) => state switch
    {
        HeadlessE2eFlowState.Godkjent => "Godkjent",
        HeadlessE2eFlowState.Utdatert => "Utdatert",
        _ => "Utkast",
    };

    /// <summary>Never greener than the details: an approved flow that cannot be generated now (Test Data missing …) is shown as a warning.</summary>
    public static UiColor StateColor(HeadlessE2eFlowView flow) => flow.State switch
    {
        HeadlessE2eFlowState.Godkjent when flow.Problems.Count == 0 => UiColor.Success,
        HeadlessE2eFlowState.Godkjent or HeadlessE2eFlowState.Utdatert => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    public static string StateTooltip(HeadlessE2eFlowView flow) => flow.State switch
    {
        HeadlessE2eFlowState.Godkjent when flow.Problems.Count > 0 => $"{flow.StateReason}. Kan likevel ikke genereres nå: {flow.Problems[0]}",
        HeadlessE2eFlowState.Godkjent => $"{flow.StateReason}. Genereres med «Generer og gjennomgå».",
        HeadlessE2eFlowState.Utdatert => $"{flow.StateReason} Se over flyten og godkjenn den på nytt; den genereres ikke før det.",
        _ => "Ikke godkjent ennå, så den genereres ikke. Se over steg, sjekker og Test Data, og godkjenn den.",
    };

    public static string LastResultText(HeadlessE2eFlowView flow) =>
        flow.LastResult is { } r ? StatusText(r) + (flow.LastResultCause is { Length: > 0 } c ? $" · {c}" : "") : "Ikke kjørt";

    public static string LastResultTooltip(HeadlessE2eFlowView flow) =>
        flow.LastResult is { } r ? $"{StatusTooltip(r)}{(flow.LastResultAt is { } at ? $" (kjøring {at.ToLocalTime():dd.MM.yyyy HH:mm})" : "")}" : "Flyten finnes ikke i noen importert TRX-fil ennå";

    public static string SavedCallText(HeadlessE2eSavedCallView call) =>
        $"{call.Name} · {call.SubGroup} · {call.StatusCode} · lagret {call.SavedAt.ToLocalTime():dd.MM.yyyy HH:mm}";

    public static string StatusText(HeadlessE2eStatus status) => status switch
    {
        HeadlessE2eStatus.Bestatt => "Bestått",
        HeadlessE2eStatus.Feilet => "Feilet",
        HeadlessE2eStatus.Blokkert => "Blokkert",
        HeadlessE2eStatus.IkkeDekket => "Ikke dekket",
        HeadlessE2eStatus.IkkeObserverbar => "Ikke observerbar",
        HeadlessE2eStatus.IkkeNadd => "Ikke nådd",
        HeadlessE2eStatus.IkkeImplementert => "Ikke implementert",
        _ => "Ikke kjørt",
    };

    public static TestStatus TestStatusOf(HeadlessE2eStatus status) => status switch
    {
        HeadlessE2eStatus.Bestatt => TestStatus.Passed,
        HeadlessE2eStatus.Feilet => TestStatus.Failed,
        HeadlessE2eStatus.Blokkert => TestStatus.Blocked,
        HeadlessE2eStatus.IkkeDekket or HeadlessE2eStatus.IkkeObserverbar or HeadlessE2eStatus.IkkeImplementert => TestStatus.NoTestCase,
        _ => TestStatus.NotRun,
    };

    public static UiColor Color(HeadlessE2eStatus status) => TestStatusStyle.Color(TestStatusOf(status));

    public static string StatusTooltip(HeadlessE2eStatus status) => status switch
    {
        HeadlessE2eStatus.Bestatt => "Steget kjørte og alle sjekkene holdt",
        HeadlessE2eStatus.Feilet => "En sjekk holdt ikke, eller kjøringen ble ikke fullført",
        HeadlessE2eStatus.Blokkert => "Kunne ikke prøves (innlogging, rolle, QA nede eller miljø). Ikke en feil i M2LB",
        HeadlessE2eStatus.IkkeDekket => "Delen av forretningsflyten har ikke noe API ennå, så den testes ikke",
        HeadlessE2eStatus.IkkeObserverbar => "Stadiet har ikke noe API BirkNext kan lese, så det er ikke vurdert. Aldri grønt",
        HeadlessE2eStatus.IkkeNadd => "Et tidligere stadium stoppet kjeden, så dette stadiet ble ikke nådd",
        HeadlessE2eStatus.IkkeImplementert => "Delen av kjeden er ikke laget i M2LB ennå. Aldri grønt, aldri en feil, og utenfor dommen",
        _ => "Ble ikke kjørt i denne kjøringen",
    };

    /// <summary>A stage of an integration run in the kit's stage chain: Blokkert is orange (not a failure), «Ikke observerbar» a dash, «Ikke nådd» empty.</summary>
    public static StageState StageOf(HeadlessE2eStatus status) => status switch
    {
        HeadlessE2eStatus.Bestatt => StageState.Done,
        HeadlessE2eStatus.Feilet => StageState.Missing,
        HeadlessE2eStatus.Blokkert => StageState.Blocked,
        HeadlessE2eStatus.IkkeObserverbar or HeadlessE2eStatus.IkkeDekket or HeadlessE2eStatus.IkkeImplementert => StageState.NotApplicable,
        _ => StageState.NotChecked,
    };

    public static IReadOnlyList<StageChain.Stage> Chain(HeadlessE2eFlowResultView flow) =>
        [.. flow.Steps.Select(s => new StageChain.Stage($"stadium-{s.Number}", s.Name, StageOf(s.Status), StatusText(s.Status),
            $"{s.Number}. {s.Name}: {StatusText(s.Status)}{(s.Elapsed is { } t ? $" · {t}" : "")}"))];

    /// <summary>A flow tag: «Integrasjon» for integration flows (they change data and run nightly only).</summary>
    public const string IntegrationTag = "Integrasjon";
    public const string IntegrationTagTooltip = "Integrasjonsflyt: sender inn i Altinn TT02 og endrer data i TT02/QA. Kjøres bare om natten, én kjøring om gangen per barn og periode";

    /// <summary>Green only for facts BirkNext saw (a push, an imported run, something found here); the user's word is blue, never green.</summary>
    public static UiColor Color(HeadlessE2ePrerequisiteState state) => state switch
    {
        HeadlessE2ePrerequisiteState.Verified or HeadlessE2ePrerequisiteState.Found => UiColor.Success,
        HeadlessE2ePrerequisiteState.UserConfirmed => UiColor.Info,
        HeadlessE2ePrerequisiteState.Missing => UiColor.Danger,
        _ => UiColor.Warning,
    };

    public static CheckState CheckOf(HeadlessE2ePrerequisiteState state) => state switch
    {
        HeadlessE2ePrerequisiteState.Verified or HeadlessE2ePrerequisiteState.Found => CheckState.Passed,
        HeadlessE2ePrerequisiteState.Missing => CheckState.Failed,
        _ => CheckState.Warning,
    };

    /// <summary>One headline for the prerequisites, from the same list the rows show (never greener than them).</summary>
    public static string Headline(IReadOnlyList<HeadlessE2ePrerequisite> list)
    {
        var missing = list.Count(p => p.State == HeadlessE2ePrerequisiteState.Missing);
        var open = list.Count(p => p.State is HeadlessE2ePrerequisiteState.NotConfirmed or HeadlessE2ePrerequisiteState.UserConfirmed);
        if (missing > 0) return $"{missing} av {list.Count} forutsetninger mangler";
        if (open > 0) return $"{list.Count - open} av {list.Count} forutsetninger bekreftet · {open} ikke bekreftet ennå";
        return $"Alle {list.Count} forutsetninger er bekreftet";
    }

    public static CheckState Overall(IReadOnlyList<HeadlessE2ePrerequisite> list) =>
        list.Any(p => p.State == HeadlessE2ePrerequisiteState.Missing) ? CheckState.Failed
        : list.Any(p => p.State is HeadlessE2ePrerequisiteState.NotConfirmed or HeadlessE2ePrerequisiteState.UserConfirmed) ? CheckState.Warning
        : CheckState.Passed;

    /// <summary>The Target Environments that may run the tests: QA, Test and Development kinds (production, RC, local and custom are not offered).</summary>
    public static IReadOnlyList<HeadlessE2eTargetInput> Targets(IEnumerable<FrontendAnalysisProfile> profiles) =>
        [.. profiles.Where(p => p.EnvironmentType is FrontendEnvironmentType.QA or FrontendEnvironmentType.Test or FrontendEnvironmentType.Development)
            .Select(p => (p, api: ApiBase(p)))
            .Where(x => x.p.TargetUrl is { Length: > 0 } && x.api is not null)
            .Select(x => new HeadlessE2eTargetInput(x.p.Id, x.p.Name, x.p.EnvironmentType.ToString(), x.p.TargetUrl!.Trim(), x.api!))];

    /// <summary>The origin the M2LB API paths (/api/person/graphql …) are called on: the REST base, else the GraphQL endpoint, else the frontend.</summary>
    public static string? ApiBase(FrontendAnalysisProfile profile)
    {
        foreach (var candidate in new[] { profile.RestBaseUrl, profile.GraphQlEndpoint, profile.TargetUrl })
            if (Uri.TryCreate(candidate?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                return uri.GetLeftPart(UriPartial.Authority);
        return null;
    }

    public static string FileChangeText(HeadlessE2eFileChangeKind kind) => kind switch
    {
        HeadlessE2eFileChangeKind.Added => "Ny",
        HeadlessE2eFileChangeKind.Changed => "Endret",
        HeadlessE2eFileChangeKind.Removed => "Fjernet",
        _ => "Uendret",
    };

    public static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    // ── Proof of concept (2026-12-14) ─────────────────────────────────────────────────────────────────────────────────────────

    public static CheckState CheckOf(HeadlessE2eCheckState state) => state switch
    {
        HeadlessE2eCheckState.Ok => CheckState.Passed,
        HeadlessE2eCheckState.Problem => CheckState.Failed,
        _ => CheckState.Warning,
    };

    public static string CheckText(HeadlessE2eCheckState state) => state switch
    {
        HeadlessE2eCheckState.Ok => "I orden",
        HeadlessE2eCheckState.Problem => "Må rettes",
        _ => "Ukjent",
    };

    public static string CheckTooltip(HeadlessE2eCheckState state) => state switch
    {
        HeadlessE2eCheckState.Ok => "BirkNext har sjekket dette selv",
        HeadlessE2eCheckState.Problem => "Rett dette før du går videre",
        _ => "BirkNext kan ikke se dette herfra; det bekreftes senere (første push eller kjøring)",
    };

    public static string HistoryKindText(string kind) => kind switch
    {
        "Laget" => "Laget",
        "Godkjent" => "Godkjent",
        "Sendt" => "Sendt",
        "Resultat" => "Resultat",
        "Oppdatert" => "Oppdatert",
        _ => kind,
    };
}
