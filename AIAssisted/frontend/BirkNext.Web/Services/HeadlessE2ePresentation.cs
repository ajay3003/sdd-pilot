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
    /// <summary>2026-12-15: the old «Oppsett» address; it redirects to Oversikt (the repository is the Git Sources link with the role «Test
    /// automation», the variable group and identities are in System Settings › Azure DevOps › Pipelines, the QA environment is the active Target
    /// Environment, the test children are in Test Data).</summary>
    public const string SetupRoute = "headless-e2e/setup";
    /// <summary>System Settings › Git Sources, at the «Test automation repository» card.</summary>
    public const string GitSourcesHref = "/admin/system-settings?section=git-sources#gss-test-automation";
    /// <summary>Opens Git Sources with the test automation form open (no repository linked yet).</summary>
    public const string LinkRepositoryHref = BirkNext.GitSources.GitTestAutomation.LinkHref;
    /// <summary>System Settings › Azure DevOps › Pipelines (variable group, identities, ID-porten TEST names).</summary>
    public const string PipelinesHref = "/admin/system-settings?section=azure-devops&tab=pipelines";
    public const string TargetEnvironmentsSettingsHref = "/" + NavigationCatalog.TargetEnvironmentsRoute;
    public const string TestDataChildHref = "/test-data?asset=qa-testbarn#td-headless-role";
    public const string TestDataIntegrationHref = "/test-data?section=messages#td-headless-integration";
    public const string FeatureVisibilityHref = "/admin/system-settings?section=feature-visibility";
    public const string TargetEnvironmentsHref = "/target-environments";
    public const string TestDataHref = "/test-data";

    public const string OverviewView = "overview";
    public const string FlowsView = "flows";
    public const string ReviewView = "review";
    public const string ResultsView = "results";

    /// <summary>2026-12-15: one testflyt on its own (Testflyter › detail), the deep link the list, Teknisk testing and the guide use.</summary>
    public static string FlowHref(string flowId) => $"/{FlowsRoute}?flow={Uri.EscapeDataString(flowId)}";

    public static string ViewOf(string relativePath)
    {
        var path = relativePath.Split('?', '#')[0].Trim('/').ToLowerInvariant();
        return path switch
        {
            FlowsRoute => FlowsView,
            ReviewRoute => ReviewView,
            ResultsRoute => ResultsView,
            _ => OverviewView,
        };
    }

    public static IReadOnlyList<Tabs.TabItem> Views() =>
    [
        new(OverviewView, "Oversikt", IconName.House, Href: "/" + Route, Tip: "Hva som er klart, hva som mangler og siste resultater"),
        new(FlowsView, "Testflyter", IconName.Branching, Href: "/" + FlowsRoute, Tip: "Testflytene BirkNext genererer tester for: steg eller stadier, inndata og sjekker"),
        new(ReviewView, "Generer og gjennomgå", IconName.FileCode, Href: "/" + ReviewRoute, Tip: "Lag testene, se endringene og send dem som en gren til M2lbE2eTests"),
        new(ResultsView, "Resultater", IconName.TestFlask, Href: "/" + ResultsRoute, Tip: "Importer TRX-filen fra pipelinen og se resultatet per testflyt og steg"),
    ];

    // ── «Slik gjør du» (2026-12-14): each tab and each «Neste steg» links to its part of «Slik lager du automatiserte headless-tester» ──

    /// <summary>The guide part each tab links to («Slik gjør du»), with the tooltip.</summary>
    public static (string Anchor, string Tooltip) GuideFor(string view) => view switch
    {
        FlowsView => ("headless-e2e-testflyt", "Slik lager du en testflyt fra testplan, lagrede kall, kode eller for hånd, og hva «Klar for generering» betyr"),
        ReviewView => ("headless-e2e-generer", "Slik genererer, sjekker og sender du testene, og hva den som godkjenner pull requesten ser på"),
        ResultsView => ("headless-e2e-resultater", "Slik laster du ned og importerer TRX-filen, og hva statusene betyr"),
        _ => ("headless-e2e-innhold", "Hele veien fra tom maskin til resultater på testtilfellene, steg for steg"),
    };

    /// <summary>The guide step for each «Neste steg» (key from the backend: setup, flow, approve, send, pipeline, results, done).</summary>
    public static (string Anchor, string Tooltip) GuideForNextStep(string key) => key switch
    {
        "setup" => ("headless-e2e-oppsett", "Slik fullfører du oppsettet"),
        "flow" => ("headless-e2e-testflyt", "Slik lager du en testflyt"),
        "approve" => ("headless-e2e-godkjenn", "Slik godkjenner du en testflyt for kjøring"),
        "send" => ("headless-e2e-generer", "Slik genererer og sender du testene"),
        "pipeline" => ("headless-e2e-azure", "Slik lager du pipelinen og variabelgruppen i Azure DevOps"),
        _ => ("headless-e2e-resultater", "Slik importerer og leser du resultatene"),
    };

    /// <summary>Every guide anchor these pages link to (HeadlessE2eGuideLinkTests checks each exists in the guide).</summary>
    public static IReadOnlyList<string> GuideAnchors =>
        [.. new[] { OverviewView, FlowsView, ReviewView, ResultsView }.Select(v => GuideFor(v).Anchor)
            .Concat(new[] { "setup", "flow", "approve", "send", "pipeline", "results", "done" }.Select(k => GuideForNextStep(k).Anchor)).Distinct()];

    public static string GuideHref(string anchor) => UserGuideContent.Href(anchor);

    /// <summary>True when <paramref name="relativePath"/> is the old «Oppsett» address (/headless-e2e/setup or ?tab=setup); it goes to Oversikt.</summary>
    public static bool IsOldSetupAddress(string relativePath)
    {
        var path = relativePath.Split('?', '#')[0].Trim('/').ToLowerInvariant();
        var query = relativePath.Contains('?') ? relativePath[(relativePath.IndexOf('?') + 1)..].Split('#')[0] : "";
        return path == SetupRoute || query.Split('&').Any(q => q.Equals("tab=setup", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A full settings update from what is saved, so one place (System Settings, Test Data, Oversikt) changes only its own fields;
    /// integration values null = keep, identities null = keep.</summary>
    public static HeadlessE2eSettingsUpdate UpdateFrom(HeadlessE2eSettingsView s) =>
        new(s.RepositoryUrl, s.TargetBranch, s.VariableGroup, s.TestAccount.Length > 0 ? s.TestAccount : null, s.Target, s.RoleConfirmedByUser);

    // ── The QA environment (2026-12-15): the active Target Environment, never a separate choice ──

    public enum EnvironmentKind { NoActive, NotQa, NotSaved, Saved, Differs }

    /// <summary>What Oversikt says about the QA environment: the active Target Environment is used; a non-QA one is missing; a saved one that
    /// differs from the active one is said plainly and never switched silently.</summary>
    public sealed record EnvironmentState(EnvironmentKind Kind, HeadlessE2eTargetInput? Active, string? ActiveName, string? ActiveType, HeadlessE2eTargetInput? Saved)
    {
        public bool Usable => Kind is EnvironmentKind.Saved;
    }

    public static EnvironmentState Environment(FrontendAnalysisProfile? active, HeadlessE2eTargetInput? saved)
    {
        if (active is null) return new(EnvironmentKind.NoActive, null, null, null, saved);
        var type = active.EnvironmentType.ToString();
        var target = active.EnvironmentType == FrontendEnvironmentType.QA ? Targets([active]).FirstOrDefault() : null;
        if (target is null) return new(EnvironmentKind.NotQa, null, active.Name, type, saved);
        if (saved is null) return new(EnvironmentKind.NotSaved, target, active.Name, type, null);
        return saved.Id == target.Id && saved.FrontendUrl == target.FrontendUrl && saved.ApiBaseUrl == target.ApiBaseUrl
            ? new(EnvironmentKind.Saved, target, active.Name, type, saved)
            : new(EnvironmentKind.Differs, target, active.Name, type, saved);
    }

    /// <summary>The prerequisites as Oversikt shows them: the «environment» row follows the active Target Environment, never greener than the
    /// backend's row (a saved environment is not enough when the active one is not QA or differs).</summary>
    public static IReadOnlyList<HeadlessE2ePrerequisite> Effective(IReadOnlyList<HeadlessE2ePrerequisite> list, EnvironmentState env)
    {
        HeadlessE2ePrerequisite? Row(HeadlessE2ePrerequisite p) => env.Kind switch
        {
            EnvironmentKind.NoActive => p with { State = HeadlessE2ePrerequisiteState.Missing, StateText = "Mangler",
                Detail = "Ingen Target Environment er aktiv. Velg et QA-miljø som aktivt i Target Environments.", FixText = "Åpne Target Environments", FixHref = TargetEnvironmentsSettingsHref },
            EnvironmentKind.NotQa => p with { State = HeadlessE2ePrerequisiteState.Missing, StateText = "Mangler",
                Detail = $"Det aktive miljøet «{env.ActiveName}» ({env.ActiveType}) er ikke et QA-miljø med frontend- og API-adresse. Velg et QA-miljø som aktivt i Target Environments.",
                FixText = "Åpne Target Environments", FixHref = TargetEnvironmentsSettingsHref },
            EnvironmentKind.NotSaved => p with { State = HeadlessE2ePrerequisiteState.Missing, StateText = "Ikke tatt i bruk",
                Detail = $"«{env.ActiveName}» er aktivt, men ikke tatt i bruk for Headless E2E ennå. Trykk «Bruk det aktive miljøet» på Oversikt.", FixText = null, FixHref = null },
            EnvironmentKind.Differs => p with { State = HeadlessE2ePrerequisiteState.NotConfirmed, StateText = "Lagret er ikke det aktive",
                Detail = $"Lagret: {env.Saved!.Name}, aktivt nå: {env.ActiveName}. Testene kjører mot det lagrede til du velger.", FixText = null, FixHref = null },
            _ => null,
        };
        return [.. list.Select(p => p.Key == "environment" && Row(p) is { } row && Rank(row.State) <= Rank(p.State) ? row : p)];
    }

    /// <summary>Lower is worse: Missing &lt; NotConfirmed &lt; UserConfirmed &lt; Found &lt; Verified.</summary>
    private static int Rank(HeadlessE2ePrerequisiteState state) => state switch
    {
        HeadlessE2ePrerequisiteState.Missing => 0,
        HeadlessE2ePrerequisiteState.NotConfirmed => 1,
        HeadlessE2ePrerequisiteState.UserConfirmed => 2,
        HeadlessE2ePrerequisiteState.Found => 3,
        _ => 4,
    };

    // ── Phase 2: flow state (an approval state, not a test result) ──

    public static string StateText(HeadlessE2eFlowState state) => state switch
    {
        HeadlessE2eFlowState.Godkjent => "Godkjent for kjøring",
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
        HeadlessE2eFlowState.Utdatert => $"{flow.StateReason} Se over testflyten og godkjenn den på nytt; den genereres ikke før det.",
        _ => "Ikke godkjent ennå, så den genereres ikke. Se over steg, sjekker og Test Data, og godkjenn den.",
    };

    public static string LastResultText(HeadlessE2eFlowView flow) =>
        flow.LastResult is { } r ? StatusText(r) + (flow.LastResultCause is { Length: > 0 } c ? $" · {c}" : "") : "Ikke kjørt";

    public static string LastResultTooltip(HeadlessE2eFlowView flow) =>
        flow.LastResult is { } r ? $"{StatusTooltip(r)}{(flow.LastResultAt is { } at ? $" (kjøring {at.ToLocalTime():dd.MM.yyyy HH:mm})" : "")}" : "Testflyten finnes ikke i noen importert TRX-fil ennå";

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

    // ── 2026-12-15 (layout): Oversikt groups the prerequisites, shows what is open first and folds what is in order ──

    /// <summary>The groups on Oversikt, in this order.</summary>
    public static readonly IReadOnlyList<string> PrerequisiteGroups = ["Denne maskinen", "Azure DevOps", "QA og testkonto", "Integrasjonsflyter"];

    /// <summary>Which group a prerequisite belongs to (by its key from the backend).</summary>
    public static string PrerequisiteGroup(string key) => key switch
    {
        "git" => "Denne maskinen",
        "repository" or "secret" or "pipeline" => "Azure DevOps",
        _ when key.StartsWith("integration-", StringComparison.Ordinal) => "Integrasjonsflyter",
        _ => "QA og testkonto",
    };

    /// <summary>In order = BirkNext saw it itself (green). The user's word and «not confirmed yet» are still open.</summary>
    public static bool InOrder(HeadlessE2ePrerequisiteState state) => state is HeadlessE2ePrerequisiteState.Verified or HeadlessE2ePrerequisiteState.Found;

    /// <summary>Missing first, then not confirmed, then the user's word, then what is in order.</summary>
    public static int Urgency(HeadlessE2ePrerequisiteState state) => state switch
    {
        HeadlessE2ePrerequisiteState.Missing => 0,
        HeadlessE2ePrerequisiteState.NotConfirmed => 1,
        HeadlessE2ePrerequisiteState.UserConfirmed => 2,
        _ => 3,
    };

    /// <summary>The prerequisites per group (groups in their fixed order, empty groups left out), most urgent first within each group.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<HeadlessE2ePrerequisite> Items)> Grouped(IEnumerable<HeadlessE2ePrerequisite> list) =>
        [.. list.GroupBy(p => PrerequisiteGroup(p.Key))
            .OrderBy(g => GroupOrder(g.Key))
            .Select(g => (g.Key, (IReadOnlyList<HeadlessE2ePrerequisite>)[.. g.OrderBy(p => Urgency(p.State))]))];

    private static int GroupOrder(string group)
    {
        for (var i = 0; i < PrerequisiteGroups.Count; i++) if (PrerequisiteGroups[i] == group) return i;
        return int.MaxValue;
    }

    /// <summary>«4 testflyter: 1 godkjent, 3 utkast» from the same flows the Testflyter tab lists.</summary>
    public static string FlowsSummary(IReadOnlyList<HeadlessE2eSourceGroup> groups)
    {
        var flows = groups.SelectMany(g => g.Flows).ToList();
        if (flows.Count == 0) return "Ingen testflyter ennå";
        var parts = new List<string>();
        void Add(HeadlessE2eFlowState state, string word) { var n = flows.Count(f => f.State == state); if (n > 0) parts.Add($"{n} {word}"); }
        Add(HeadlessE2eFlowState.Godkjent, "godkjent");
        Add(HeadlessE2eFlowState.Utkast, "utkast");
        Add(HeadlessE2eFlowState.Utdatert, "utdatert");
        return $"{Plural(flows.Count, "testflyt", "testflyter")}: {string.Join(", ", parts)}";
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
