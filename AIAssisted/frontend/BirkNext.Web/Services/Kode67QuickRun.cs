using BirkNext.Integrations;
using BirkNext.TestData;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-06 (user: «Kode 6/7 … completely configured tests that can be run by one click … Seed it»): «Kjør alle tester» on the Kode 6/7 page.
/// Builds the runtime test context from the seeded Test Data (<c>kode67-barn</c>: one synthetic child per level; <c>kode67-saksbehandlere</c>:
/// case handler A with graded access, B without) and the active Target Environment, and says what is still missing. Read-only: it saves and
/// runs nothing. Two things stay a person's: the test-lead approval (the click on «Godkjenn og kjør» is that approval, for exactly this context)
/// and a token for a real environment. Only against a local M2LB (loopback GraphQL endpoint, Local/Development environment), where the
/// development login takes the test user's id as the Bearer token, are the case handlers' ids used as tokens — they are ids, not secrets.
/// </summary>
public static class Kode67QuickRun
{
    public const string ChildrenAlias = "kode67-barn";
    public const string CaseHandlersAlias = "kode67-saksbehandlere";
    public const string AuthorizedRow = "saksbehandler-a";
    public const string UnauthorizedRow = "saksbehandler-b";
    public const string AuthorizedLabel = "Saksbehandler A – gradert tilgang";
    public const string UnauthorizedLabel = "Saksbehandler B – uten gradert tilgang";

    public enum StepState { Klar, Mangler, KreverHandling }

    public sealed record Step(string Key, string Label, StepState State, string Detail);

    public sealed record Plan(ClassificationTestContext? Context, IReadOnlyList<Step> Steps, string? AuthorizedToken, string? UnauthorizedToken, bool LocalDevelopmentLogin)
    {
        /// <summary>Everything but the approval and (outside a local M2LB) the tokens is in place.</summary>
        public bool CanRun => Context is not null && Steps.All(s => s.State != StepState.Mangler);
    }

    public static string? Environment(FrontendAnalysisProfile profile) => profile.EnvironmentType switch
    {
        FrontendEnvironmentType.Development or FrontendEnvironmentType.Local => "DEV",
        FrontendEnvironmentType.QA => "QA",
        _ => null,
    };

    /// <summary>A local M2LB: the GraphQL endpoint is on this computer and the environment is Local or Development.</summary>
    public static bool IsLocalDevelopment(FrontendAnalysisProfile profile, string? endpoint) =>
        profile.EnvironmentType is FrontendEnvironmentType.Local or FrontendEnvironmentType.Development
        && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.IsLoopback;

    public static Plan Build(FrontendAnalysisProfile? profile, TestDataResourceView? children, TestDataResourceView? caseHandlers)
    {
        var steps = new List<Step>();
        if (profile is null)
            return new(null, [new("miljo", "Målmiljø", StepState.Mangler, "Velg et målmiljø (DEV eller QA) under Target Environments.")], null, null, false);

        var environment = Environment(profile);
        steps.Add(environment is null
            ? new("miljo", "Målmiljø", StepState.Mangler, $"«{profile.Name}» er {profile.EnvironmentType}. Kode 6/7 testes bare i DEV eller QA – aldri i produksjon.")
            : new("miljo", "Målmiljø", StepState.Klar, $"{profile.Name} ({environment})"));

        var endpoint = string.IsNullOrWhiteSpace(profile.GraphQlEndpoint) ? null : profile.GraphQlEndpoint.Trim().TrimEnd('/');
        steps.Add(endpoint is null
            ? new("endepunkt", "Person GraphQL-endepunkt", StepState.Mangler, "Legg inn GraphQL-adressen til Person-modulen i målmiljøet (for eksempel https://…/api/person/graphql).")
            : new("endepunkt", "Person GraphQL-endepunkt", StepState.Klar, endpoint));

        var testChildren = Children(children);
        steps.Add(testChildren.Count == 0
            ? new("barn", "Testbarn", StepState.Mangler, $"Fant ikke testdataene «{ChildrenAlias}». Gjenopprett dem i Test Data → «Restore built-in defaults».")
            : new("barn", "Testbarn", StepState.Klar, $"{testChildren.Count} syntetiske barn ({string.Join(", ", testChildren.OrderByDescending(c => c.Nivaa).Select(c => $"{LevelName(c.Nivaa)} {c.BirkId}"))})"));

        var authorizedId = HandlerId(caseHandlers, AuthorizedRow);
        var unauthorizedId = HandlerId(caseHandlers, UnauthorizedRow);
        steps.Add(authorizedId is null || unauthorizedId is null
            ? new("saksbehandlere", "Saksbehandlere", StepState.Mangler, $"Fant ikke saksbehandler A og B i «{CaseHandlersAlias}». Gjenopprett dem i Test Data → «Restore built-in defaults».")
            : new("saksbehandlere", "Saksbehandlere", StepState.Klar, "A med gradert tilgang til begge graderte barn, B uten gradert tilgang"));

        var local = IsLocalDevelopment(profile, endpoint);
        steps.Add(local
            ? new("innlogging", "Innlogging", StepState.Klar, "Lokal M2LB med utviklingsinnlogging: saksbehandlernes id brukes som token.")
            : new("innlogging", "Innlogging", StepState.KreverHandling, "Lim inn et token for saksbehandler A og B før kjøringen. Tokens brukes til én kjøring og lagres aldri."));
        steps.Add(new("godkjenning", "Testledergodkjenning", StepState.KreverHandling, "Godkjennes med «Godkjenn og kjør» for akkurat denne testkonteksten."));

        ClassificationTestContext? context = environment is null || endpoint is null || testChildren.Count == 0 ? null : new ClassificationTestContext
        {
            Environment = environment, GraphQlEndpoint = endpoint, TestChildren = [.. testChildren],
            UnauthorizedIdentityLabel = UnauthorizedLabel, AuthorizedIdentityLabel = AuthorizedLabel,
        };
        return new(context, steps, local ? authorizedId : null, local ? unauthorizedId : null, local);
    }

    /// <summary>The run in one Norwegian line: how many live checks passed and failed, or why the live checks did not run.</summary>
    public static string Summary(ClassificationReviewResult result)
    {
        var observations = result.Live.Observations;
        if (observations.Count == 0) return $"Kjøringen er lagret, men ingen live-sjekker ble gjort: {result.Live.Reason}";
        int Count(ClassificationState state) => observations.Count(o => o.State == state);
        var failed = Count(ClassificationState.Fail);
        var parts = new List<string> { $"{Count(ClassificationState.Pass)} bestått", $"{failed} feilet" };
        if (Count(ClassificationState.Warning) is > 0 and var w) parts.Add($"{w} advarsel{(w == 1 ? "" : "er")}");
        if (Count(ClassificationState.NotAvailable) is > 0 and var na) parts.Add($"{na} ikke besvart");
        return $"{(failed == 0 ? "Ferdig" : "Ferdig med feil")}: {observations.Count} sjekker – {string.Join(", ", parts)}. Kjøringen er lagret i historikken.";
    }

    public static string LevelName(int level) => level switch { 3 => "Kode 6", 2 => "Kode 7", 1 => "Skjult adresse", _ => "Ugradert" };

    /// <summary>One test child per level from the dataset rows (barnRegistreringId, birkId, sikkerhetsnivaaKode).</summary>
    public static IReadOnlyList<ClassificationTestChild> Children(TestDataResourceView? resource)
    {
        if (resource?.Content.Rows is not { Count: > 0 } rows) return [];
        var list = new List<ClassificationTestChild>();
        foreach (var row in rows)
        {
            string? V(string name) => row.Values.FirstOrDefault(v => v.Name == name)?.Value;
            if (!int.TryParse(V("sikkerhetsnivaaKode"), out var level) || level is < 0 or > 3 || list.Any(c => c.Nivaa == level)) continue;
            list.Add(new ClassificationTestChild { Nivaa = level, BarnRegistreringId = Guid.TryParse(V("barnRegistreringId"), out var id) ? id : null, BirkId = V("birkId") });
        }
        return list;
    }

    private static string? HandlerId(TestDataResourceView? resource, string rowId) =>
        resource?.Content.Rows.FirstOrDefault(r => r.Id == rowId)?.Values.FirstOrDefault(v => v.Name == "brukerId")?.Value is { } value && Guid.TryParse(value, out _) ? value : null;
}
