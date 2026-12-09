using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BirkNext.TestPlanning;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-06 (user: «in AQR we can select different testplans with real calls and run tests for each restapi / graphql … manipulate … choose
// verktøy in testplans … AQR should be automatically selected / seeded for relevant test plans. Make sure API calls work through APIs»; «It should
// work with both RestAPI and graphql»): the «Verktøy» of a testplan case, and an API case — one REST call or GraphQL operation, the changes to make
// to a captured real call, and the expected answer. Stored in the case's technical template values (tech.tools, tech.operation, tech.api-changes,
// tech.api-expect), so they are edited, seeded, shared and exported like every other case field. Pure logic: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The tools a case is carried out with («Verktøy»). Explicit values win; without them, an API case gets API Quality Review automatically.</summary>
public static class CaseTools
{
    public const string Key = "tools";
    public const string Manual = "Manuell";
    public const string ApiQualityReview = "API Quality Review";
    public const string EndpointDiscovery = "Endpoint Discovery";
    public const string Kode67 = "Kode 6/7";
    public const string Skolenaervaer = "Skolenærvær";
    public const string ContractTesting = "Contract Testing";
    public const string Performance = "Performance";
    public const string Accessibility = "Accessibility";
    public static readonly IReadOnlyList<string> All = [Manual, ApiQualityReview, EndpointDiscovery, Kode67, Skolenaervaer, ContractTesting, Performance, Accessibility];

    /// <summary>The tools written on the case (tech.tools, separated by «;» or «,»), in the catalogue's spelling; unknown names are kept as written.</summary>
    public static IReadOnlyList<string> Explicit(TestCaseEdits edits) => Parse(TechnicalCaseTemplates.Value(edits, Key));

    public static IReadOnlyList<string> Parse(string? value) =>
        [.. (value ?? "").Split([';', ',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => All.FirstOrDefault(a => string.Equals(a, t, StringComparison.OrdinalIgnoreCase)) ?? t)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    public static string Join(IEnumerable<string> tools) => string.Join("; ", tools.Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>The case's tools: the written ones, or — when none are written — the ones its content implies: API Quality Review (and Endpoint
    /// Discovery) for a case that names a REST/GraphQL call or tells the tester to use «API calls», «Compare calls» or «Resend with changes».</summary>
    public static IReadOnlyList<string> Effective(TestCaseEdits edits, IEnumerable<string>? steps = null)
    {
        var written = Explicit(edits);
        if (written.Count > 0) return written;
        var derived = new List<string>();
        var text = string.Join("\n", steps ?? edits.Steps ?? []);
        if (ApiCaseSpec.From(edits) is not null || MentionsRealCalls(text)) { derived.Add(ApiQualityReview); derived.Add(EndpointDiscovery); }
        return derived;
    }

    public static bool Uses(TestCaseEdits edits, string tool, IEnumerable<string>? steps = null) =>
        Effective(edits, steps).Contains(tool, StringComparer.OrdinalIgnoreCase);

    public static bool MentionsRealCalls(string text) =>
        text.Contains("«API calls»", StringComparison.OrdinalIgnoreCase) || text.Contains("Compare calls", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Resend with changes", StringComparison.OrdinalIgnoreCase) || text.Contains("Seen in real use", StringComparison.OrdinalIgnoreCase);
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiCallKind { Rest, GraphQl }

/// <summary>One change to a captured call: a GraphQL variable path (<c>criteria.birkId</c>), a REST path parameter (<c>{id}</c>) or a REST query parameter.</summary>
public sealed record ApiCaseChange(string Target, string Value);

public enum ApiExpectationKind { Status, Contains, NotContains, GraphQlError, NoGraphQlError }

public sealed record ApiCaseExpectation(ApiExpectationKind Kind, string Value);

/// <summary>An API case: which call (REST method + path template, or GraphQL operation), what to change, and what the answer must be.</summary>
public sealed record ApiCaseSpec(ApiCallKind Kind, string? Method, string? Path, string? Operation, IReadOnlyList<ApiCaseChange> Changes, IReadOnlyList<ApiCaseExpectation> Expectations)
{
    public const string OperationKey = "operation";
    public const string ChangesKey = "api-changes";
    public const string ExpectKey = "api-expect";
    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    /// <summary>The call as the tester reads it: «GraphQL getBarn» or «GET /api/autorisasjon/users/{id}/barn».</summary>
    public string Display => Kind == ApiCallKind.GraphQl ? $"GraphQL {Operation}" + (Path is { Length: > 0 } p ? $" ({p})" : "") : $"{Method} {Path}";

    /// <summary>A REST case may be resent only as GET/HEAD; a GraphQL case only as a query (the backend refuses mutations).</summary>
    public bool ReadOnly => Kind == ApiCallKind.GraphQl || Method is "GET" or "HEAD";

    public static ApiCaseSpec? From(TestCaseEdits edits) =>
        Parse(TechnicalCaseTemplates.Value(edits, OperationKey), TechnicalCaseTemplates.Value(edits, ChangesKey), TechnicalCaseTemplates.Value(edits, ExpectKey));

    /// <summary>
    /// Reads the three fields. Operation: «GraphQL getBarn», «query getBarn», «getBarn», «POST /api/person/graphql getBarn» (GraphQL) or
    /// «GET /api/x/{id}» (REST). Changes: «name = value» separated by «;» or new lines. Expectations: «status: 200», «inneholder: X»,
    /// «inneholder ikke: X», «feil: tekst», «ingen feil» (English: contains, not contains, error, no error); a bare text means «inneholder».
    /// Null when the operation is missing or unreadable.
    /// </summary>
    public static ApiCaseSpec? Parse(string? operation, string? changes, string? expect)
    {
        var op = (operation ?? "").Trim().Trim('«', '»', '"', '`').Trim();
        if (op.Length == 0) return null;
        var words = op.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        ApiCaseSpec spec;
        if (Methods.Contains(words[0].ToUpperInvariant()) && words.Length >= 2 && words[1].StartsWith('/'))
        {
            var path = words[1].Split('?')[0];
            spec = path.EndsWith("/graphql", StringComparison.OrdinalIgnoreCase)
                ? new(ApiCallKind.GraphQl, "POST", path, words.Length >= 3 ? GraphQlName(words[2..]) : null, [], [])
                : new(ApiCallKind.Rest, words[0].ToUpperInvariant(), path, null, [], []);
        }
        else
        {
            var name = GraphQlName(words);
            if (name is null) return null;
            spec = new(ApiCallKind.GraphQl, "POST", null, name, [], []);
        }
        if (spec.Kind == ApiCallKind.GraphQl && string.IsNullOrWhiteSpace(spec.Operation)) return null;
        return spec with { Changes = ParseChanges(changes), Expectations = ParseExpectations(expect) };
    }

    private static string? GraphQlName(string[] words)
    {
        static bool Keyword(string w) => w.Equals("GraphQL", StringComparison.OrdinalIgnoreCase) || w.Equals("query", StringComparison.OrdinalIgnoreCase)
            || w.Equals("mutation", StringComparison.OrdinalIgnoreCase);
        var rest = words.SkipWhile(Keyword).ToArray();
        if (rest.Length == 0) return null;
        // Prose is not a call: without «GraphQL»/«query»/«mutation» in front, only a single word («getBarn») is read as an operation name.
        if (rest.Length == words.Length && words.Length > 1) return null;
        var name = new string(rest[0].TakeWhile(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        return name.Length == 0 || char.IsDigit(name[0]) ? null : name;
    }

    public static IReadOnlyList<ApiCaseChange> ParseChanges(string? text) =>
        [.. (text ?? "").Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2 && parts[0].Trim().Length > 0)
            .Select(parts => new ApiCaseChange(parts[0].Trim().Replace("→", "").Trim(), parts[1].Trim()))];

    public static IReadOnlyList<ApiCaseExpectation> ParseExpectations(string? text)
    {
        var list = new List<ApiCaseExpectation>();
        foreach (var raw in (text ?? "").Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var lower = raw.ToLowerInvariant();
            if (lower is "ingen feil" or "no error" or "no errors") { list.Add(new(ApiExpectationKind.NoGraphQlError, "")); continue; }
            var colon = raw.IndexOf(':');
            var key = colon > 0 ? raw[..colon].Trim().ToLowerInvariant() : "";
            var value = (colon > 0 ? raw[(colon + 1)..] : raw).Trim().Trim('«', '»', '"').Trim();
            ApiExpectationKind? kind = key switch
            {
                "status" or "http" => ApiExpectationKind.Status,
                "inneholder ikke" or "not contains" or "does not contain" or "ikke" => ApiExpectationKind.NotContains,
                "inneholder" or "contains" => ApiExpectationKind.Contains,
                "feil" or "error" or "graphql-feil" => ApiExpectationKind.GraphQlError,
                "" => ApiExpectationKind.Contains,
                _ => null,
            };
            if (kind is null) { kind = ApiExpectationKind.Contains; value = raw.Trim(); }
            if (value.Length > 0) list.Add(new(kind.Value, value));
        }
        return list;
    }

    /// <summary>
    /// Whether a captured call is this case's call: same REST method and path ({x} matches one segment), or for GraphQL the case's name as the
    /// operation name OR as one of the document's top-level fields. 2026-12-07: a case names the field it tests («getBarn»), while the application
    /// names its operation itself («query GetBarnProfil { getBarn(…) … }») or not at all — matching the operation name only, no captured call was
    /// ever a case's call (28 real calls, «0 with a real call» in every testplan).
    /// </summary>
    public bool Matches(string method, string path, string? graphQlOperationName, string? graphQlDocument = null)
    {
        if (Kind == ApiCallKind.GraphQl)
            return (string.Equals(graphQlOperationName, Operation, StringComparison.OrdinalIgnoreCase)
                    || RootFields(graphQlDocument).Contains(Operation ?? "", StringComparer.OrdinalIgnoreCase))
                && (Path is null || PathMatches(Path, path));
        return string.Equals(method, Method, StringComparison.OrdinalIgnoreCase) && PathMatches(Path ?? "", path);
    }

    /// <summary>
    /// The top-level fields an operation document selects («query X($id: ID!) { a: getBarn(id: $id) { … } getAuditLog { … } }» → getBarn,
    /// getAuditLog): aliases give the field, arguments, strings, comments, directives, fragment spreads and fragment definitions are skipped.
    /// Literal values may be redacted (values off); names never are.
    /// </summary>
    public static IReadOnlyList<string> RootFields(string? document)
    {
        var fields = new List<string>();
        if (string.IsNullOrWhiteSpace(document)) return fields;
        var d = document;
        int depth = 0, parens = 0, i = 0;
        bool inString = false, inFragment = false, skipNext = false;
        while (i < d.Length)
        {
            var ch = d[i];
            if (inString) { if (ch == '\\') i++; else if (ch == '"') inString = false; i++; continue; }
            if (ch == '"') { inString = true; i++; continue; }
            if (ch == '#') { while (i < d.Length && d[i] != '\n') i++; continue; }
            if (ch == '(') { parens++; i++; continue; }
            if (ch == ')') { parens = Math.Max(0, parens - 1); i++; continue; }
            if (parens > 0) { i++; continue; }
            if (ch == '{') { depth++; i++; continue; }
            if (ch == '}') { depth = Math.Max(0, depth - 1); if (depth == 0) inFragment = false; i++; continue; }
            if (ch is '@' or '.') { skipNext = true; i++; continue; } // a directive, or a fragment spread («...Name» / «... on Type»)
            if (char.IsLetter(ch) || ch == '_')
            {
                var start = i;
                while (i < d.Length && (char.IsLetterOrDigit(d[i]) || d[i] == '_')) i++;
                var name = d[start..i];
                // A spread or directive name is consumed at any depth («... on Type»: «on» and the type name), so a nested one never hides the
                // next top-level field.
                if (skipNext) { skipNext = name == "on"; continue; }
                if (depth == 0) { if (name == "fragment") inFragment = true; continue; }
                if (depth != 1 || inFragment) continue;
                var j = i;
                while (j < d.Length && char.IsWhiteSpace(d[j])) j++;
                if (j < d.Length && d[j] == ':') { i = j + 1; continue; } // an alias: the field name follows
                fields.Add(name);
                continue;
            }
            i++;
        }
        return fields;
    }

    public static bool PathMatches(string template, string path)
    {
        var t = Segments(template);
        var p = Segments(path.Split('?')[0]);
        if (t.Length != p.Length) return false;
        for (var i = 0; i < t.Length; i++)
            if (!(t[i].StartsWith('{') && t[i].EndsWith('}')) && !string.Equals(t[i], Uri.UnescapeDataString(p[i]), StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static string[] Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Applies an API case's changes to a captured call and judges the answer. Pure: the backend sends, this decides what and how it went.</summary>
public static class ApiCaseRunner
{
    /// <summary>The REST URL with the changes: «{name} = v» replaces the path segment the template names; any other «name = v» sets a query parameter.</summary>
    public static string ApplyRest(string url, string template, IReadOnlyList<ApiCaseChange> changes)
    {
        var uri = new Uri(url);
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var templateSegments = template.Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        foreach (var change in changes)
        {
            var name = change.Target.Trim().TrimStart('?');
            var index = Array.FindIndex(templateSegments, s => string.Equals(s, "{" + name.Trim('{', '}') + "}", StringComparison.OrdinalIgnoreCase));
            if (index >= 0 && index < segments.Length) segments[index] = Uri.EscapeDataString(change.Value);
            else query[name.Trim('{', '}')] = change.Value;
        }
        var builder = new UriBuilder(uri) { Path = "/" + string.Join("/", segments), Query = query.ToString() ?? "" };
        return builder.Uri.ToString();
    }

    /// <summary>The GraphQL variables with the changes («criteria.birkId = 5-» sets a nested value; a JSON literal — number, true/false, null,
    /// quoted text, object or array — is used as JSON, anything else as text). Throws <see cref="JsonException"/> for variables that are not a JSON object.</summary>
    public static string ApplyVariables(string? variablesJson, IReadOnlyList<ApiCaseChange> changes)
    {
        var root = string.IsNullOrWhiteSpace(variablesJson) ? new JsonObject() : JsonNode.Parse(variablesJson) as JsonObject ?? throw new JsonException("The variables are not a JSON object.");
        foreach (var change in changes)
        {
            var parts = change.Target.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0) continue;
            var node = root;
            foreach (var part in parts[..^1])
            {
                if (node[part] is not JsonObject child) { child = new JsonObject(); node[part] = child; }
                node = child;
            }
            node[parts[^1]] = Literal(change.Value);
        }
        return root.ToJsonString();
    }

    public static JsonNode? Literal(string value)
    {
        var v = value.Trim();
        if (v.Length > 0 && (v[0] is '"' or '{' or '[' || v is "true" or "false" or "null" || double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
        {
            try { return JsonNode.Parse(v); } catch (JsonException) { }
        }
        return JsonValue.Create(v.Trim('«', '»'));
    }

    /// <summary>Judges the answer. A text check needs the response body (values on); without it the check is Not assessed, never passed.</summary>
    public static IReadOnlyList<ApiCaseCheck> Evaluate(IReadOnlyList<ApiCaseExpectation> expectations, int status, string? body, bool bodyHasValues,
        IReadOnlyList<string> graphQlErrors)
    {
        var checks = new List<ApiCaseCheck>();
        foreach (var e in expectations)
        {
            switch (e.Kind)
            {
                case ApiExpectationKind.Status:
                    var ok = int.TryParse(e.Value, out var wanted) ? wanted == status : e.Value.Length == 3 && e.Value.EndsWith("xx", StringComparison.OrdinalIgnoreCase) && e.Value[0] == (char)('0' + status / 100);
                    checks.Add(new($"Status {e.Value}", ok, $"The answer was HTTP {status}."));
                    break;
                case ApiExpectationKind.Contains or ApiExpectationKind.NotContains:
                    var label = (e.Kind == ApiExpectationKind.Contains ? "Contains" : "Does not contain") + $" «{e.Value}»";
                    if (!bodyHasValues || body is null) { checks.Add(new(label, null, "Not assessed: the answer's values are not available. Turn on «Show real values» in Endpoint Discovery.")); break; }
                    // 2026-12-09: the answer is pretty-printed («"expectedToReport": true»); spacing around «:» does not decide a check.
                    var found = body.Contains(e.Value, StringComparison.OrdinalIgnoreCase) || Squash(body).Contains(Squash(e.Value), StringComparison.OrdinalIgnoreCase);
                    checks.Add(new(label, e.Kind == ApiExpectationKind.Contains ? found : !found, found ? "The text is in the answer." : "The text is not in the answer."));
                    break;
                case ApiExpectationKind.GraphQlError:
                    var match = graphQlErrors.Any(m => m.Contains(e.Value, StringComparison.OrdinalIgnoreCase));
                    checks.Add(new($"GraphQL error «{e.Value}»", match, graphQlErrors.Count == 0 ? "The answer has no GraphQL error." : "Errors in the answer: " + string.Join(" | ", graphQlErrors)));
                    break;
                case ApiExpectationKind.NoGraphQlError:
                    checks.Add(new("No GraphQL error", graphQlErrors.Count == 0, graphQlErrors.Count == 0 ? "No errors." : "Errors in the answer: " + string.Join(" | ", graphQlErrors)));
                    break;
            }
        }
        return checks;
    }

    private static string Squash(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"""\s*:\s*", "\":");

    /// <summary>
    /// 2026-12-09 (US 52881): a change may name a Test Data value instead of a literal — «barnRegistreringId = {testdata:us52881-barn/ut01/barnRegistreringId}»
    /// (alias / dataset row id / field) — so the testplan carries no environment's ids. Resolved when the case runs; a missing alias, row or field, or an
    /// empty value, is said and nothing is sent.
    /// </summary>
    public static (string? Changes, string? Problem) ResolveTestData(string? changes, Func<string, TestData.TestDataResourceContent?> find)
    {
        if (changes is null || !changes.Contains("{testdata:", StringComparison.OrdinalIgnoreCase)) return (changes, null);
        string? problem = null;
        var resolved = System.Text.RegularExpressions.Regex.Replace(changes, @"\{testdata:(?<alias>[^/{}]+)/(?<row>[^/{}]+)/(?<field>[^/{}]+)\}", m =>
        {
            if (problem is not null) return m.Value;
            var (alias, row, field) = (m.Groups["alias"].Value.Trim(), m.Groups["row"].Value.Trim(), m.Groups["field"].Value.Trim());
            if (find(alias) is not { } content) { problem = $"Test Data «{alias}» does not exist. Add it in Test Data (it is seeded with the testplan)."; return m.Value; }
            if (content.Rows.FirstOrDefault(r => string.Equals(r.Id, row, StringComparison.OrdinalIgnoreCase)) is not { } r)
            { problem = $"Test Data «{alias}» has no row «{row}»."; return m.Value; }
            var value = r.Values.FirstOrDefault(v => string.Equals(v.Name, field, StringComparison.OrdinalIgnoreCase))?.Value;
            if (string.IsNullOrWhiteSpace(value)) { problem = $"Fill in «{field}» for row «{row}» in Test Data «{alias}» (the test child's id in this environment)."; return m.Value; }
            return value;
        }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return problem is null && resolved.Contains("{testdata:", StringComparison.OrdinalIgnoreCase)
            ? (null, "A Test Data reference is not written as {testdata:alias/row/field}.") : (problem is null ? resolved : null, problem);
    }

    public static ApiCaseOutcome Outcome(IReadOnlyList<ApiCaseCheck> checks) =>
        checks.Count == 0 ? ApiCaseOutcome.NotAssessed
        : checks.Any(c => c.Passed == false) ? ApiCaseOutcome.Failed
        : checks.Any(c => c.Passed is null) ? ApiCaseOutcome.NotAssessed
        : ApiCaseOutcome.Passed;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiCaseOutcome { Passed, Failed, NotAssessed, Refused }

public sealed record ApiCaseCheck(string Label, bool? Passed, string Detail);

/// <summary>«Kjør» on one API case in API Quality Review: the captured call to start from, and the case's own fields (as the testplan holds them).</summary>
public sealed record ApiCaseRunRequest(string SessionId, string ProfileId, string ContextFingerprint, string PlanId, string PlanName, string CaseId,
    string CaseTitle, string CallId, string Operation, string? Changes, string? Expect);

/// <summary>A stored API case run: the outcome and checks only — never a request or response body (M2LB data is personal).</summary>
public sealed record ApiCaseRunResult(Guid Id, string PlanId, string PlanName, string CaseId, string CaseTitle, string ProfileId, ApiCaseOutcome Outcome,
    string Message, int? Status, IReadOnlyList<ApiCaseCheck> Checks, string? ResentCallId, string? SignedInAs, DateTimeOffset At);

/// <summary>One API case of a testplan, as API Quality Review lists it (the case's own fields; <see cref="Readable"/> = the call can be read).</summary>
public sealed record ApiTestCaseView(string CaseId, string StableId, string Title, IReadOnlyList<string> Tools, string? Operation, string? Changes, string? Expect,
    bool Readable, string? Display, bool ReadOnly, ApiCallKind? Kind, string? Method, string? Path, string? OperationName);

/// <summary>A testplan with at least one case whose Verktøy is API Quality Review (written, or implied by the case's content).</summary>
public sealed record ApiTestPlanView(Guid PlanId, string PlanName, string? Kind, string? SeedKey, int CaseCount, IReadOnlyList<ApiTestCaseView> Cases);

public static class ApiTestPlans
{
    /// <summary>The plan's API Quality Review cases, or null when it has none.</summary>
    public static ApiTestPlanView? View(TestPlanDraft plan)
    {
        var cases = plan.Cases.Where(c => CaseTools.Uses(c.Edits, CaseTools.ApiQualityReview, c.EffectiveSteps)).Select(c =>
        {
            var spec = ApiCaseSpec.From(c.Edits);
            return new ApiTestCaseView(c.Source.ScenarioId, c.Edits.TemplateValues?.GetValueOrDefault("Fast test-ID") ?? "", c.EffectiveTitle,
                CaseTools.Effective(c.Edits, c.EffectiveSteps), TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.OperationKey),
                TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.ChangesKey), TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.ExpectKey),
                spec is not null, spec?.Display, spec?.ReadOnly ?? false, spec?.Kind, spec?.Method, spec?.Path, spec?.Operation);
        }).ToList();
        return cases.Count == 0 ? null : new(plan.Id, plan.PlanName, plan.Kind?.ToString(), plan.SeedKey, plan.Cases.Count, cases);
    }
}
