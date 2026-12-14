using BirkNext.CriticalE2E;
using BirkNext.E2E.Generator;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>
/// Phase 3: the operations a Source Analysis snapshot of the imported M2LB source holds, as the code proposer needs them (no BirkNext type
/// reaches the generator). GraphQL: the schema's root fields (arguments, result type and its scalar fields), with the area from the schema's
/// folder («GraphQL/Person/schema.graphql» → /api/person). OpenAPI: each operation with its path/query parameters and the 200 schema's
/// properties. Pages: the frontend queries of the areas a page calls (Source Analysis «ApiUses»: injected service → /api/x), matched by name
/// to the schema's root fields («GetBarn» → getBarn), in the order the page uses the areas.
/// </summary>
public static class HeadlessE2eSourceCatalog
{
    public const int MaxPageOperations = 8;

    private static readonly HashSet<string> Scalars = new(StringComparer.OrdinalIgnoreCase)
    {
        "String", "Int", "Float", "Boolean", "ID", "UUID", "Uuid", "Guid", "Date", "DateTime", "DateOnly", "LocalDate", "LocalDateTime", "Decimal", "Long", "Short",
        "Byte", "TimeSpan", "Instant", "Url", "URL", "string", "integer", "number", "boolean",
    };

    public sealed record Catalog(IReadOnlyList<HeadlessE2eSourceOperation> Operations, IReadOnlyList<HeadlessE2eSourcePage> Pages, string Snapshot);

    public static Catalog From(BirkNext.Integrations.IqrSourceSnapshot snapshot)
    {
        var contracts = snapshot.EvidenceDomains?.Contracts.Contracts ?? [];
        var operations = new List<HeadlessE2eSourceOperation>();
        foreach (var contract in contracts.Where(c => c.Type == SourceContractType.GraphQlSchema))
        {
            var area = AreaOfGraphQl(contract);
            var types = contract.Types.ToDictionary(t => t.Name, StringComparer.Ordinal);
            foreach (var op in contract.Operations)
            {
                var (kind, name) = Split(op.Name);
                if (kind is not ("query" or "mutation" or "subscription") || name.Length == 0) continue;
                var (typeName, list) = Unwrap(op.ResultType);
                var fields = types.TryGetValue(typeName, out var shape)
                    ? shape.Fields.Where(f => IsScalar(f.Type, types)).Select(f => f.Name).Take(12).ToList()
                    : IsScalar(typeName, types) ? [] : [];
                operations.Add(new($"graphql:{area}:{name}", $"GraphQL-skjema ({contract.File})", area, true, "POST", area + "/graphql", kind, name,
                    [.. op.ParameterDetails.Select(p => new HeadlessE2eSourceArgument(p.Name, p.Type ?? "String", p.Required))], fields, list, $"{contract.File}#{name}"));
            }
        }
        foreach (var contract in contracts.Where(c => c.Type == SourceContractType.OpenApi))
        {
            var types = contract.Types.ToDictionary(t => t.Name, StringComparer.Ordinal);
            foreach (var op in contract.Operations)
            {
                var (method, path) = Split(op.Name);
                if (method.Length == 0 || !path.StartsWith('/')) continue;
                var area = AreaOfPath(path);
                var (schema, list) = Unwrap(op.ResponseSchemas.GetValueOrDefault("200"));
                var fields = types.TryGetValue(schema, out var shape) ? shape.Fields.Where(f => IsScalar(f.Type, types)).Select(f => f.Name).Take(12).ToList() : [];
                operations.Add(new($"openapi:{area}:{method.ToUpperInvariant()} {path}", $"OpenAPI ({contract.File})", area, false, method.ToUpperInvariant(), path,
                    method.ToUpperInvariant(), op.OperationId ?? Camel(path), [.. op.ParameterDetails.Where(p => p.In is "path" or "query")
                        .Select(p => new HeadlessE2eSourceArgument(p.Name, p.Type ?? "string", p.Required))], fields, list, $"{contract.File}#{op.Name}"));
            }
        }
        operations = [.. operations.DistinctBy(o => o.Id)];

        var pages = new List<HeadlessE2eSourcePage>();
        var frontend = contracts.Where(c => c.Type == SourceContractType.GraphQlOperations).ToList();
        foreach (var page in snapshot.UiSurface?.Pages ?? [])
        {
            var ids = new List<string>();
            foreach (var use in page.ApiUses.DistinctBy(u => u.ApiPath, StringComparer.OrdinalIgnoreCase))
            {
                var area = "/" + use.ApiPath.Trim('/').ToLowerInvariant();
                var roots = operations.Where(o => o.GraphQl && o.ApiArea == area).ToList();
                foreach (var query in frontend.Where(c => AreaOfGraphQl(c) == area).SelectMany(c => c.Operations))
                {
                    var (kind, name) = Split(query.Name);
                    var root = roots.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)
                        || string.Equals("get" + r.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (root is not null && !ids.Contains(root.Id)) ids.Add(root.Id);
                }
            }
            if (ids.Count > 0) pages.Add(new(PageName(page), page.File, [.. ids.Take(MaxPageOperations)]));
        }
        var text = $"{snapshot.Archive.FileName} · {snapshot.Commit[..Math.Min(8, snapshot.Commit.Length)]} · {snapshot.AnalyzedAt.ToLocalTime():dd.MM.yyyy HH:mm}";
        return new([.. operations.OrderBy(o => o.ApiArea, StringComparer.Ordinal).ThenBy(o => o.Title, StringComparer.Ordinal)],
            [.. pages.OrderBy(p => p.Name, StringComparer.Ordinal)], text);
    }

    private static string PageName(SourceUiPage page) => System.IO.Path.GetFileNameWithoutExtension(page.File.Replace('\\', '/').Split('/').Last());

    /// <summary>«…/GraphQL/Person/schema.graphql» or producer «PersonService» → «/api/person».</summary>
    public static string AreaOfGraphQl(SourceContract contract)
    {
        var parts = contract.File.Replace('\\', '/').Split('/');
        var i = Array.FindLastIndex(parts, p => string.Equals(p, "GraphQL", StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 1 < parts.Length - 1) return "/api/" + parts[i + 1].ToLowerInvariant();
        var producer = contract.Producer ?? parts.FirstOrDefault(p => p.EndsWith("Service", StringComparison.Ordinal)) ?? "";
        producer = producer.Replace("M2LB.", "", StringComparison.Ordinal).Split('.')[0];
        return "/api/" + (producer.EndsWith("Service", StringComparison.Ordinal) ? producer[..^7] : producer).ToLowerInvariant();
    }

    private static string AreaOfPath(string path)
    {
        var parts = path.Trim('/').Split('/');
        return parts.Length >= 2 && parts[0] == "api" ? $"/api/{parts[1].ToLowerInvariant()}" : "/" + parts[0].ToLowerInvariant();
    }

    private static (string Kind, string Name) Split(string text)
    {
        var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? (parts[0].ToLowerInvariant(), parts[1].Trim()) : ("", "");
    }

    private static (string Name, bool List) Unwrap(string? type)
    {
        var t = (type ?? "").Trim().TrimEnd('!');
        var list = t.StartsWith('[');
        return (t.Trim('[', ']', '!'), list);
    }

    private static bool IsScalar(string type, IReadOnlyDictionary<string, ContractTypeShape> types)
    {
        var (name, list) = Unwrap(type);
        if (list) return false;
        return Scalars.Contains(name) || (types.TryGetValue(name, out var shape) && string.Equals(shape.Kind, "enum", StringComparison.OrdinalIgnoreCase));
    }

    private static string Camel(string path) => string.Concat(path.Trim('/').Split('/', '-', '{', '}').Where(p => p.Length > 0 && p != "api")
        .Select((p, i) => i == 0 ? p.ToLowerInvariant() : char.ToUpperInvariant(p[0]) + p[1..]));
}
