using System.Globalization;
using System.Text;
using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

// ── Phase 3 (2026-12-14): flows from code ─────────────────────────────────────────────────────────────────────────────────────
// Operations found by Source Analysis in the imported source (GraphQL schema + frontend queries, OpenAPI operations, M2LB client calls)
// become proposed flows marked «Forslag fra kode». Only reads: a mutation, a subscription or a REST call other than GET is refused with its
// reason. A page's calls in order become one chained flow in which an id a step returns feeds the next step's argument. BirkNext maps its
// Source Analysis snapshot to these records; the generator has no BirkNext dependency.

/// <summary>One argument of an operation (GraphQL argument, OpenAPI path/query parameter).</summary>
public sealed record HeadlessE2eSourceArgument(string Name, string Type, bool Required);

/// <summary>
/// One operation in the imported source. <see cref="Id"/> is stable across imports («graphql:/api/person:getBarn»); <see cref="Signature"/> is what
/// marks a flow «Utdatert» when the operation changes (arguments, result fields). <see cref="OperationType"/>: «query», «mutation»,
/// «subscription» for GraphQL, the HTTP method for REST. <see cref="ResultFields"/> are the scalar fields of the result type (GraphQL) or the
/// response schema's top-level properties (OpenAPI).
/// </summary>
public sealed record HeadlessE2eSourceOperation(
    string Id,
    string Source,
    string ApiArea,
    bool GraphQl,
    string Method,
    string Path,
    string OperationType,
    string Name,
    IReadOnlyList<HeadlessE2eSourceArgument> Arguments,
    IReadOnlyList<string> ResultFields,
    bool ResultIsList,
    string Origin)
{
    public string Signature => HeadlessE2eLock.Hash(string.Join("|", new[] { Method, Path, OperationType, Name }
        .Concat(Arguments.Select(a => $"{a.Name}:{a.Type}:{a.Required}")).Concat(ResultFields.Order(StringComparer.Ordinal))))[..16];

    /// <summary>«query getBarn (GraphQL-skjema person)», «GET /api/tjeneste/{id} (OpenAPI)».</summary>
    public string Title => GraphQl ? $"{OperationType} {Name}" : $"{Method} {Path}";
}

/// <summary>A page of the M2LB frontend and the operations it calls, in order (Source Analysis: <c>@inject</c> services → <c>/api/x</c>).</summary>
public sealed record HeadlessE2eSourcePage(string Name, string File, IReadOnlyList<string> OperationIds);

public static class HeadlessE2eCodeProposer
{
    public const string OriginPrefix = "Source:";
    public const string ProposalText = "Forslag fra kode";

    /// <summary>Why an operation cannot be a step (it changes data), or null for a read.</summary>
    public static string? Refusal(HeadlessE2eSourceOperation op)
    {
        if (op.GraphQl)
            return op.OperationType.ToLowerInvariant() switch
            {
                "query" => null,
                "mutation" => $"«{op.Name}» er en mutation og endrer data. Testflyter i Headless E2E bare leser.",
                "subscription" => $"«{op.Name}» er en subscription (en strøm, ikke ett svar). Testflyter i Headless E2E bare leser.",
                _ => $"«{op.Name}» har ukjent operasjonstype «{op.OperationType}».",
            };
        return op.Method.ToUpperInvariant() is "GET" or "HEAD" ? null : $"{op.Method.ToUpperInvariant()} {op.Path} endrer data. Testflyter i Headless E2E bare leser (GET).";
    }

    /// <summary>One operation as a proposed flow of one step, or a refusal.</summary>
    public static HeadlessE2eProposal ProposeOperation(string flowId, HeadlessE2eSourceOperation op, IReadOnlyList<HeadlessE2eTestDataCandidate> testData) =>
        Chain(flowId, $"{Capital(op.Name)} (forslag fra kode)", $"Leser {op.Title} som testkontoen. {ProposalText}: {op.Source}.", [op], testData);

    /// <summary>
    /// A page's calls in order as one chained flow: the reads become steps, an id a step returns (a result field with the name of a later
    /// argument, or «barnRegistreringId» for an argument «barnId») is captured and fed on as a variable, and the other arguments are inputs bound to
    /// Test Data by name. Mutations are refused and left out with their reason.
    /// </summary>
    public static HeadlessE2eProposal ProposePage(string flowId, HeadlessE2eSourcePage page, IReadOnlyList<HeadlessE2eSourceOperation> operations,
        IReadOnlyList<HeadlessE2eTestDataCandidate> testData)
    {
        var byId = operations.ToDictionary(o => o.Id, StringComparer.Ordinal);
        var ordered = page.OperationIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        return Chain(flowId, $"{page.Name} (forslag fra kode)", $"Kallene siden {page.Name} gjør, i rekkefølge, som testkontoen. {ProposalText}: {page.File}.", ordered, testData);
    }

    /// <summary>
    /// A negative lookup of <paramref name="op"/>: its id argument bound to a Test Data value marked as never existing (Test Data «negative verdier»),
    /// expecting 404 or an empty answer and never a 5xx. Null when the operation has no argument a negative value fits.
    /// </summary>
    public static HeadlessE2eDraftStep? NegativeStep(HeadlessE2eSourceOperation op, IReadOnlyList<HeadlessE2eTestDataCandidate> negatives, out E2eInput? input)
    {
        input = null;
        if (Refusal(op) is not null) return null;
        foreach (var argument in op.Arguments)
        {
            var match = negatives.FirstOrDefault(n => FieldMatches(n.Field, argument.Name));
            if (match is null) continue;
            input = new E2eInput($"negativ.{match.Field}", $"{match.Description} (finnes aldri)", match.Reference);
            var values = new Dictionary<string, string>(StringComparer.Ordinal) { [argument.Name] = $"{{input:{input.Key}}}" };
            var step = Step(op, 1, values, null);
            var checks = new List<HeadlessE2eDraftCheck>
            {
                new(op.ResultIsList ? new E2eCheck(E2eCheckKind.CountEquals, ResultPath(op), "0", "ingen treff") : new E2eCheck(E2eCheckKind.AbsentOrMasked, ResultPath(op), Label: "ingen post"),
                    true, "Et oppslag på en verdi som aldri finnes gir 404 eller et tomt svar, aldri 5xx"),
            };
            return new HeadlessE2eDraftStep($"n-{op.Name}", step with { Name = $"Ukjent {argument.Name} gir tomt svar", Expect = new E2eExpect(E2eExpectKind.NotFoundOrEmpty) },
                checks, SourceKey: op.Id, SourceFingerprint: op.Signature);
        }
        return null;
    }

    private static HeadlessE2eProposal Chain(string flowId, string name, string description, IReadOnlyList<HeadlessE2eSourceOperation> ops,
        IReadOnlyList<HeadlessE2eTestDataCandidate> testData)
    {
        var refused = new List<HeadlessE2eRefusedCall>();
        var notes = new List<string> { $"{ProposalText}: stegene er laget fra operasjonene i den importerte kildekoden, ikke fra ekte kall. Kjør dem i QA før du stoler på sjekkene." };
        var reads = new List<HeadlessE2eSourceOperation>();
        foreach (var op in ops)
        {
            if (Refusal(op) is { } reason) refused.Add(new(op.Id, op.Title, reason));
            else reads.Add(op);
        }
        if (reads.Count == 0) return new(null, refused, notes);

        var inputs = new List<E2eInput>();
        var steps = new List<HeadlessE2eDraftStep>();
        // What earlier steps return: field name → (step number, JSON path).
        var returned = new List<(string Field, int Step, string Path)>();
        var captures = new Dictionary<int, List<E2eCapture>>();
        foreach (var op in reads)
        {
            var number = steps.Count + 1;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var checks = new List<HeadlessE2eDraftCheck>
            {
                new(new E2eCheck(E2eCheckKind.Status), true, "Svaret er 2xx"),
            };
            if (op.GraphQl) checks.Add(new(new E2eCheck(E2eCheckKind.NoGraphQlErrors), true, "GraphQL-svaret har ingen feil"));
            checks.Add(op.ResultIsList
                ? new(new E2eCheck(E2eCheckKind.IsArray, ResultPath(op)), true, "Resultattypen er en liste")
                : new(new E2eCheck(E2eCheckKind.Present, ResultPath(op)), true, "Resultatet finnes"));
            foreach (var argument in op.Arguments)
            {
                var earlier = returned.LastOrDefault(r => FieldMatches(r.Field, argument.Name));
                if (earlier.Field is not null)
                {
                    var variable = VariableName(argument.Name, captures.Values.SelectMany(c => c).Select(c => c.Name));
                    if (!captures.TryGetValue(earlier.Step, out var list)) captures[earlier.Step] = list = [];
                    list.Add(new(variable, earlier.Path));
                    values[argument.Name] = $"{{var:{variable}}}";
                    if (op.ResultFields.FirstOrDefault(f => FieldMatches(f, argument.Name)) is { } same)
                        checks.Add(new(new E2eCheck(E2eCheckKind.EqualsValue, ItemPath(op, same), $"{{var:{variable}}}", $"samme {same} som steg {earlier.Step}"), true,
                            $"Samme post som steg {earlier.Step} returnerte"));
                    continue;
                }
                var candidate = testData.Where(c => FieldMatches(c.Field, argument.Name)).OrderByDescending(c => c.ChildRow).FirstOrDefault();
                var key = candidate is null ? $"kode.{argument.Name}" : (candidate.ChildRow ? "child." : "data.") + candidate.Field;
                if (inputs.All(i => i.Key != key))
                    inputs.Add(new E2eInput(key, candidate?.Description ?? $"{argument.Name} ({argument.Type}) – bind til Test Data", candidate?.Reference ?? ""));
                values[argument.Name] = $"{{input:{key}}}";
                if (candidate is not null && op.ResultFields.FirstOrDefault(f => FieldMatches(f, argument.Name)) is { } echoed)
                    checks.Add(new(new E2eCheck(E2eCheckKind.EqualsValue, ItemPath(op, echoed), $"{{input:{key}}}", $"samme {echoed} som i Test Data"), true, "Samme post som Test Data peker på"));
            }
            if (inputs.Any(i => i.TestDataReference.Length == 0))
                notes.Add($"Steg {number} «{op.Title}» har argumenter uten Test Data. Velg Test Data for dem før du godkjenner.");
            steps.Add(new HeadlessE2eDraftStep($"k{number}", Step(op, number, values, null), checks, SourceKey: op.Id, SourceFingerprint: op.Signature));
            foreach (var field in op.ResultFields) returned.Add((field, number, ItemPath(op, field)));
        }
        steps = [.. steps.Select((s, i) => captures.TryGetValue(i + 1, out var c) ? s with { Step = s.Step with { Captures = [.. c.DistinctBy(x => x.Name)] } } : s)];
        var flow = new HeadlessE2eDraftFlow(flowId, name, description, "Velg rollen testkontoen trenger", E2eClassification.ReadOnly, inputs, steps);
        return new(flow, refused, notes);
    }

    private static E2eStep Step(HeadlessE2eSourceOperation op, int number, IReadOnlyDictionary<string, string> values, string? identity)
    {
        if (!op.GraphQl)
        {
            var path = op.Path;
            var query = new List<string>();
            foreach (var argument in op.Arguments)
            {
                if (!values.TryGetValue(argument.Name, out var value)) continue;
                var placeholder = "{" + argument.Name + "}";
                if (path.Contains(placeholder, StringComparison.Ordinal)) path = path.Replace(placeholder, value, StringComparison.Ordinal);
                else query.Add($"{argument.Name}={value}");
            }
            if (query.Count > 0) path += "?" + string.Join("&", query);
            return new E2eStep(number, Capital(op.Name), op.ApiArea, E2eStepKind.Rest, "GET", path, null, null, null, [], [], OriginPrefix + op.Origin, Identity: identity);
        }
        var operation = Capital(op.Name);
        var declared = op.Arguments.Where(a => values.ContainsKey(a.Name)).ToList();
        var document = new StringBuilder();
        document.Append("query ").Append(operation);
        if (declared.Count > 0) document.Append('(').Append(string.Join(", ", declared.Select(a => $"${a.Name}: {TypeOf(a)}"))).Append(')');
        document.Append(" {\n    ").Append(op.Name);
        if (declared.Count > 0) document.Append('(').Append(string.Join(", ", declared.Select(a => $"{a.Name}: ${a.Name}"))).Append(')');
        document.Append(op.ResultFields.Count > 0 ? " {\n        " + string.Join("\n        ", op.ResultFields) + "\n    }" : "").Append("\n}");
        var variables = "{" + string.Join(",", declared.Select(a => $"\"{a.Name}\":\"{values[a.Name]}\"")) + "}";
        return new E2eStep(number, Capital(op.Name), op.ApiArea, E2eStepKind.GraphQl, "POST", op.Path, operation, document.ToString(),
            declared.Count > 0 ? variables : null, [], [], OriginPrefix + op.Origin, Identity: identity);
    }

    private static string TypeOf(HeadlessE2eSourceArgument a) => a.Required && !a.Type.EndsWith('!') ? a.Type + "!" : a.Type;
    private static string ResultPath(HeadlessE2eSourceOperation op) => op.GraphQl ? $"data.{op.Name}" : "";
    private static string ItemPath(HeadlessE2eSourceOperation op, string field)
    {
        var root = ResultPath(op);
        var item = op.ResultIsList ? root + "[0]" : root;
        return item.Length == 0 ? field : $"{item}.{field}";
    }

    /// <summary>«barnId» fits «barnRegistreringId» (M2LB's own naming); otherwise the same name, case ignored.</summary>
    public static bool FieldMatches(string field, string argument) =>
        string.Equals(field, argument, StringComparison.OrdinalIgnoreCase)
        || (string.Equals(argument, "barnId", StringComparison.OrdinalIgnoreCase) && string.Equals(field, "barnRegistreringId", StringComparison.OrdinalIgnoreCase))
        || (string.Equals(field, "barnId", StringComparison.OrdinalIgnoreCase) && string.Equals(argument, "barnRegistreringId", StringComparison.OrdinalIgnoreCase));

    private static string VariableName(string argument, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.Ordinal);
        var name = argument;
        for (var i = 2; used.Contains(name); i++) name = argument + i.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    private static string Capital(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
