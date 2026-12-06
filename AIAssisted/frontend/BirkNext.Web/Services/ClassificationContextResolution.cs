using BirkNext.Integrations;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestData;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// Evidence-first M01 test context: resolves what is already known before anything is typed — the environment from the Target Environment
/// (DEV/QA only; Production never runnable), the Person GraphQL endpoint from the Target Environment and Endpoint Discovery (a disagreement is a
/// conflict, never a silent choice), test children per classification level and the two test identities from APPROVED Test Data references.
/// Opaque references only (no names, national ids or DUF), never a token, and never the test-lead approval. Read-only: nothing is saved.
/// </summary>
public static class ClassificationContextResolution
{
    public enum RowState { Ready, Missing, Conflict, RequiresApproval, NotAllowed }

    public sealed record Row(string Key, string Label, RowState State, string? Display, string Source);

    public sealed record Result(IReadOnlyList<Row> Rows, string? Environment, string? Endpoint, string? Unauthorized, string? Authorized, IReadOnlyDictionary<int, string> Children)
    {
        public string Summary =>
            $"{Rows.Count(r => r.State == RowState.Ready)} funnet · {Rows.Count(r => r.State is RowState.Missing or RowState.NotAllowed)} mangler · {Rows.Count(r => r.State == RowState.Conflict)} i konflikt · {Rows.Count(r => r.State == RowState.RequiresApproval)} krever godkjenning";
    }

    /// <summary>Test Data capabilities that mark an approved reference for this use (declared by the Test Data provider, never guessed from names).</summary>
    public static string LevelCapability(int level) => $"classification-level-{level}";
    public const string UnauthorizedCapability = "graded-access-unauthorized";
    public const string AuthorizedCapability = "graded-access-authorized";

    public static string Label(RowState state) => state switch
    {
        RowState.Ready => "Klar",
        RowState.Conflict => "Konflikt · må vurderes",
        RowState.RequiresApproval => "Krever godkjenning",
        RowState.NotAllowed => "Ikke tillatt",
        _ => "Mangler",
    };

    public static Result Resolve(FrontendAnalysisProfile profile, EndpointDiscoverySnapshot? discovery, IReadOnlyList<TestDataAssetSummary> assets, IReadOnlyList<int> levels)
    {
        var rows = new List<Row>();
        var environment = profile.EnvironmentType switch
        {
            FrontendEnvironmentType.Development => "DEV",
            FrontendEnvironmentType.QA => "QA",
            _ => null,
        };
        rows.Add(new("environment", "Miljø", environment is null ? RowState.NotAllowed : RowState.Ready, environment ?? profile.EnvironmentType.ToString(),
            environment is null ? "Målmiljø · bare DEV/QA kan testes; produksjon kjøres aldri" : $"Målmiljø · {profile.Name}"));

        // Endpoint: the configured GraphQL endpoint and every distinct observed GraphQL endpoint; several different values are a conflict.
        var configured = string.IsNullOrWhiteSpace(profile.GraphQlEndpoint) ? null : profile.GraphQlEndpoint.Trim().TrimEnd('/');
        var observed = (discovery?.Shared ?? []).Where(endpoint => endpoint.Category == ObservedTrafficCategory.GraphQl || endpoint.Path.Contains("graphql", StringComparison.OrdinalIgnoreCase))
            .Select(endpoint => $"{endpoint.Scheme}://{endpoint.Host}{endpoint.Path}".TrimEnd('/')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var candidates = new[] { configured }.OfType<string>().Concat(observed).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var endpointValue = candidates.Count == 1 ? candidates[0] : null;
        rows.Add(new("endpoint", "Person GraphQL-endepunkt", candidates.Count switch { 0 => RowState.Missing, 1 => RowState.Ready, _ => RowState.Conflict },
            candidates.Count > 1 ? string.Join(" | ", candidates) : endpointValue,
            candidates.Count == 0 ? "Ikke satt opp i målmiljøet og ikke sett av Endpoint Discovery"
            : configured is not null && observed.Contains(configured, StringComparer.OrdinalIgnoreCase) ? "Målmiljø · bekreftet av Endpoint Discovery"
            : configured is not null && observed.Count == 0 ? "Målmiljø"
            : configured is null ? "Endpoint Discovery (denne nettleseren)" : "Målmiljø og Endpoint Discovery er uenige"));

        var approved = assets.Where(asset => asset.Approval == TestDataApproval.Approved
            && (asset.Environment is null || string.Equals(asset.Environment, profile.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(asset.Environment, environment, StringComparison.OrdinalIgnoreCase))).ToList();
        TestDataAssetSummary? One(string capability, out RowState state)
        {
            var matches = approved.Where(asset => asset.Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase)).ToList();
            state = matches.Count switch { 0 => RowState.Missing, 1 => RowState.Ready, _ => RowState.Conflict };
            return matches.Count == 1 ? matches[0] : null;
        }
        var children = new Dictionary<int, string>();
        foreach (var level in levels.DefaultIfEmpty().Distinct().Where(level => levels.Count > 0))
        {
            var asset = One(LevelCapability(level), out var state);
            // Only an opaque GUID reference is used; anything else stays for a person to enter.
            var id = asset?.DisplayValue is { } value && Guid.TryParse(value, out _) ? value : null;
            if (id is not null) children[level] = id;
            rows.Add(new($"child-{level}", $"Testbarn nivå {level}", asset is not null && id is null ? RowState.Missing : state, asset is null ? null : $"{asset.Alias}{(id is null ? "" : $" · {id}")}",
                asset is null ? state == RowState.Conflict ? "Flere godkjente Test Data-referanser – velg én" : "Ingen godkjent Test Data-referanse med denne egenskapen"
                : id is null ? "Godkjent Test Data-referanse uten anonym registrerings-id" : $"Test Data · {asset.Source}"));
        }
        string? Identity(string key, string label, string capability)
        {
            var asset = One(capability, out var state);
            rows.Add(new(key, label, state, asset?.Alias, asset is null ? state == RowState.Conflict ? "Flere godkjente identiteter – velg én" : "Ingen godkjent identitet i Test Data" : $"Test Data · {asset.Source} (bare alias; token lagres aldri)"));
            return asset?.Alias;
        }
        var unauthorized = Identity("unauthorized", "Saksbehandler uten gradert tilgang", UnauthorizedCapability);
        var authorized = Identity("authorized", "Saksbehandler med gradert tilgang", AuthorizedCapability);
        rows.Add(new("approval", "Godkjenning fra testleder", RowState.RequiresApproval, null, "Manuelt: en testleder godkjenner akkurat denne konteksten. Den hentes aldri automatisk."));
        return new Result(rows, environment, endpointValue, unauthorized, authorized, children);
    }

    /// <summary>What an approval is bound to: environment, endpoint, test children and identities (values hashed, never shown).</summary>
    public static string Fingerprint(ClassificationTestContext context) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|",
        context.Environment, context.GraphQlEndpoint, context.UnauthorizedIdentityLabel, context.AuthorizedIdentityLabel,
        string.Join(",", context.TestChildren.OrderBy(child => child.Nivaa).Select(child => $"{child.Nivaa}:{child.BarnRegistreringId}:{child.BirkId}"))))))[..16];
}
