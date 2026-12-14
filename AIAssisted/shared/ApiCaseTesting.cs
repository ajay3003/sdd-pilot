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
    /// <summary>2026-12-11: the Kode 6/7 page moved into API Quality Review; a case that still names «Kode 6/7» reads as API Quality Review.</summary>
    public const string Kode67 = "Kode 6/7";
    public const string Skolenaervaer = "Skolenærvær";
    public const string ContractTesting = "Contract Testing";
    public const string Performance = "Performance";
    public const string Accessibility = "Accessibility";
    /// <summary>2026-12-11: pipeline configuration checks (security scanning) — cases naming «Sjekk i Pipeline Review».</summary>
    public const string PipelineReview = "Pipeline Review";
    /// <summary>2026-12-14: Messaging Review (stand-in checks of the messaging policies; «Meldinger røyktest»).</summary>
    public const string MessagingReview = "Messaging Review";
    /// <summary>2026-12-11: browser checks of the running frontend (accessibility rules, headers, CSP, cookies) — Frontend Quality Review →
    /// Automated testplans. The older name «Accessibility» counts as this tool too (<see cref="ToolTestPlans.Aliases"/>).</summary>
    public const string FrontendQualityReview = "Frontend Quality Review";
    /// <summary>2026-12-14: live checks of the reverse proxy / API gateway (Proxy røyktest) — cases naming «Sjekk i Gateway Review».</summary>
    public const string GatewayReview = "Gateway Review";
    /// <summary>2026-12-14: Infrastructure Review (Terraform vs Target Environments; «Infrastruktur røyktest i QA» is run by a tester in QA).</summary>
    public const string InfrastructureReview = "Infrastructure Review";
    public static readonly IReadOnlyList<string> All = [Manual, ApiQualityReview, EndpointDiscovery, Kode67, Skolenaervaer, ContractTesting, Performance, Accessibility, PipelineReview, FrontendQualityReview, MessagingReview, GatewayReview, InfrastructureReview];

    /// <summary>The tools written on the case (tech.tools, separated by «;» or «,»), in the catalogue's spelling; unknown names are kept as written.</summary>
    public static IReadOnlyList<string> Explicit(TestCaseEdits edits) => Parse(TechnicalCaseTemplates.Value(edits, Key));

    public static IReadOnlyList<string> Parse(string? value) =>
        [.. (value ?? "").Split([';', ',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => string.Equals(t, Kode67, StringComparison.OrdinalIgnoreCase) ? ApiQualityReview : All.FirstOrDefault(a => string.Equals(a, t, StringComparison.OrdinalIgnoreCase)) ?? t)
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

/// <summary>2026-12-10 (user: «How are assertions handled» → «yes» to exact checks): besides text checks, a field by path (= / !=), empty, present
/// or missing, a count, the response time and a response header.</summary>
/// <remarks>2026-12-11: <see cref="SameAsNonexistent"/> — «samme svar som et barn som ikke finnes» (anti-disclosure, from the Kode 6/7 probe): the case is sent a
/// second time with its id replaced by a random one that does not exist, and both answers must be alike (status, data or not, error codes).</remarks>
/// <remarks>2026-12-14 (Testflyt): <see cref="NotServerError"/> — «ikke 5xx»: any answer below 500 passes (a refusal or an empty answer is fine,
/// a server error never is). Added last so stored values keep their meaning.</remarks>
public enum ApiExpectationKind { Status, Contains, NotContains, GraphQlError, NoGraphQlError, FieldEquals, FieldNotEquals, FieldEmpty, FieldExists, FieldMissing, Count, Time, Header, SameAsNonexistent, NotServerError }

/// <summary>One check. <see cref="Path"/>: a JSON path («data.reportMonth.reports[0].period») or a header name; <see cref="Op"/>: =, !=, &lt;, &lt;=, &gt;, &gt;= or «inneholder».</summary>
public sealed record ApiCaseExpectation(ApiExpectationKind Kind, string Value)
{
    public string? Path { get; init; }
    public string? Op { get; init; }
}

/// <summary>An API case: which call (REST method + path template, or GraphQL operation), what to change, and what the answer must be.</summary>
public sealed record ApiCaseSpec(ApiCallKind Kind, string? Method, string? Path, string? Operation, IReadOnlyList<ApiCaseChange> Changes, IReadOnlyList<ApiCaseExpectation> Expectations)
{
    public const string OperationKey = "operation";
    public const string ChangesKey = "api-changes";
    public const string ExpectKey = "api-expect";
    /// <summary>2026-12-10 (user: «all the tests run automatically in AQR should not depend on captured calls»): the GraphQL document and its
    /// variables (JSON) the case sends itself, so no captured call is needed. A REST case needs only its path.</summary>
    public const string QueryKey = "graphql-query";
    public const string VariablesKey = "graphql-variables";
    /// <summary>2026-12-11: «Pålogging for kallet» — «Egen» = the tester's own sign-in, never an API credential (a 403 case on an app-role API).</summary>
    public const string SignInKey = "api-sign-in";
    /// <summary>2026-12-11 (Kode 6/7 moved to API Quality Review): «Kjør som» — the person the call is made as, a Test Data row
    /// («kode67-saksbehandlere/saksbehandler-b» or «{testdata:kode67-saksbehandlere/saksbehandler-b}»). Its brukerId must be the signed-in user.</summary>
    public const string RunAsKey = "run-as";
    public static bool OwnSignIn(string? value) =>
        value is { Length: > 0 } v && (v.Contains("egen", StringComparison.OrdinalIgnoreCase) || v.Contains("own", StringComparison.OrdinalIgnoreCase)
            || v.Contains("bruker", StringComparison.OrdinalIgnoreCase) || v.Contains("tester", StringComparison.OrdinalIgnoreCase));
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
    /// 2026-12-10 exact checks: «data.x.y = true», «data.x != null», «data.x.items er tom», «data.x finnes» / «finnes ikke», «antall data.x.items &gt;= 1»,
    /// «tid &lt; 2000 ms», «header Cache-Control inneholder no-store».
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
            // 2026-12-14 (Testflyt): «ikke 5xx», «status = 403 (forventet nektet)» and «felt fraværende: data.x» — the words a case uses for the
            // check kinds a testflyt step has (a server error never passes; an expected refusal; a field that must be absent).
            if (lower is "ikke 5xx" or "not 5xx" or "ingen 5xx") { list.Add(new(ApiExpectationKind.NotServerError, "")); continue; }
            if (StatusPattern.Match(raw.Trim()) is { Success: true } s) { list.Add(new(ApiExpectationKind.Status, s.Groups["code"].Value.ToLowerInvariant())); continue; }
            if (AbsentPattern.Match(raw.Trim()) is { Success: true } a) { list.Add(new(ApiExpectationKind.FieldMissing, "") { Path = a.Groups["path"].Value }); continue; }
            if (ApiCaseAntiDisclosure.Phrase.IsMatch(raw)) { list.Add(new(ApiExpectationKind.SameAsNonexistent, "")); continue; }
            if (Exact(raw) is { } exact) { list.Add(exact); continue; }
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

    private const string JsonPath = @"[A-Za-z_][A-Za-z0-9_]*(?:\[\d+\])*(?:\.[A-Za-z_][A-Za-z0-9_]*(?:\[\d+\])*)*";
    private static readonly System.Text.RegularExpressions.Regex CountPattern = new(@"^(?:antall|count)\s+(?<path>" + JsonPath + @")\s*(?<op>>=|<=|!=|=|<|>)\s*(?<n>\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>«status = 403 (forventet nektet)», «status = 200»: the status with «=» and an optional note in brackets («status: 403» stays as it was).</summary>
    private static readonly System.Text.RegularExpressions.Regex StatusPattern = new(@"^(?:status|http)\s*=\s*(?<code>\d{3}|[1-5]xx)\s*(?:\([^)]*\))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>«felt fraværende: data.barn.adresse»: the field must not be in the answer.</summary>
    private static readonly System.Text.RegularExpressions.Regex AbsentPattern = new(@"^(?:felt fraværende|felt fravaerende|field absent)\s*:\s*(?<path>" + JsonPath + @")$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex TimePattern = new(@"^(?:tid|time|svartid)\s*(?<op><=|<)\s*(?<n>\d+)\s*ms$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex HeaderPattern = new(@"^header\s+(?<name>[A-Za-z0-9-]+)\s*(?:(?<op>inneholder|contains|=)\s*(?<value>.+)|(?<exists>finnes|exists))$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    // A field check names a path with a dot or an index («data.x», «items[0]»), so prose with «=» stays a text check.
    private static readonly System.Text.RegularExpressions.Regex FieldPattern = new(@"^(?<path>" + JsonPath + @")\s*(?:(?<op>!=|=)\s*(?<value>.+)|(?<word>er tom|is empty|finnes ikke|missing|does not exist|finnes|exists))$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The exact checks (2026-12-10): «antall data.x.items = 0», «tid &lt; 2000 ms», «header Cache-Control inneholder no-store»,
    /// «data.reportMonth.expectedToReport = true», «data.x != null», «data.x.reports er tom», «data.x finnes» / «finnes ikke».</summary>
    private static ApiCaseExpectation? Exact(string raw)
    {
        var text = raw.Trim();
        if (CountPattern.Match(text) is { Success: true } c)
            return new(ApiExpectationKind.Count, c.Groups["n"].Value) { Path = c.Groups["path"].Value, Op = c.Groups["op"].Value };
        if (TimePattern.Match(text) is { Success: true } t)
            return new(ApiExpectationKind.Time, t.Groups["n"].Value) { Op = t.Groups["op"].Value };
        if (HeaderPattern.Match(text) is { Success: true } h)
            return h.Groups["exists"].Success
                ? new(ApiExpectationKind.Header, "") { Path = h.Groups["name"].Value, Op = "finnes" }
                : new(ApiExpectationKind.Header, h.Groups["value"].Value.Trim().Trim('«', '»')) { Path = h.Groups["name"].Value, Op = h.Groups["op"].Value.ToLowerInvariant() == "=" ? "=" : "inneholder" };
        if (FieldPattern.Match(text) is { Success: true } f && (f.Groups["path"].Value.Contains('.') || f.Groups["path"].Value.Contains('[')))
        {
            var path = f.Groups["path"].Value;
            if (f.Groups["op"].Success)
                return new(f.Groups["op"].Value == "=" ? ApiExpectationKind.FieldEquals : ApiExpectationKind.FieldNotEquals, f.Groups["value"].Value.Trim()) { Path = path, Op = f.Groups["op"].Value };
            return f.Groups["word"].Value.ToLowerInvariant() switch
            {
                "er tom" or "is empty" => new(ApiExpectationKind.FieldEmpty, "") { Path = path },
                "finnes" or "exists" => new(ApiExpectationKind.FieldExists, "") { Path = path },
                _ => new(ApiExpectationKind.FieldMissing, "") { Path = path },
            };
        }
        return null;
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
        IReadOnlyList<string> graphQlErrors, double? elapsedMs = null, IReadOnlyList<KeyValuePair<string, string>>? headers = null)
    {
        var checks = new List<ApiCaseCheck>();
        JsonNode? json = null;
        var jsonRead = false;
        bool ReadJson()
        {
            if (!jsonRead) { jsonRead = true; try { json = body is null ? null : JsonNode.Parse(body); } catch (JsonException) { json = null; } }
            return json is not null;
        }
        foreach (var e in expectations)
        {
            switch (e.Kind)
            {
                case ApiExpectationKind.FieldEquals or ApiExpectationKind.FieldNotEquals or ApiExpectationKind.FieldEmpty or ApiExpectationKind.FieldExists
                    or ApiExpectationKind.FieldMissing or ApiExpectationKind.Count:
                {
                    var name = Label(e);
                    if (!bodyHasValues || body is null) { checks.Add(new(name, null, "Not assessed: the answer's values are not available. Turn on «Show real values» in Endpoint Discovery.")); break; }
                    // 2026-12-10 (real run: HTTP 401 with no body read as «Turn on Show real values»): an empty answer fails and says the status.
                    if (body.Trim().Length == 0) { checks.Add(new(name, false, $"The answer has no body (HTTP {status}).")); break; }
                    if (!ReadJson()) { checks.Add(new(name, false, "The answer is not JSON, so the field cannot be read.")); break; }
                    var (present, node) = Field(json, e.Path!);
                    checks.Add(e.Kind switch
                    {
                        ApiExpectationKind.FieldExists => new(name, present, present ? $"The field is there: {Show(node)}." : "The field is not in the answer."),
                        ApiExpectationKind.FieldMissing => new(name, !present, present ? $"The field is there: {Show(node)}." : "The field is not in the answer."),
                        ApiExpectationKind.FieldEmpty => new(name, present && Empty(node), !present ? "The field is not in the answer." : $"The value is {Show(node)}."),
                        ApiExpectationKind.Count => CountCheck(name, e, present, node),
                        _ => FieldCheck(name, e, present, node),
                    });
                    break;
                }
                case ApiExpectationKind.Time:
                {
                    var name = Label(e);
                    if (elapsedMs is not { } ms) { checks.Add(new(name, null, "Not assessed: the response time was not measured.")); break; }
                    var limit = double.Parse(e.Value, System.Globalization.CultureInfo.InvariantCulture);
                    checks.Add(new(name, e.Op == "<=" ? ms <= limit : ms < limit, $"The answer took {ms:0} ms."));
                    break;
                }
                case ApiExpectationKind.Header:
                {
                    var name = Label(e);
                    if (headers is null) { checks.Add(new(name, null, "Not assessed: the response headers are not available.")); break; }
                    var values = headers.Where(h => string.Equals(h.Key, e.Path, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).ToList();
                    var shown = values.Count == 0 ? "The header is not in the answer." : $"{e.Path}: {string.Join(", ", values)}";
                    var held = e.Op switch
                    {
                        "finnes" => values.Count > 0,
                        "=" => values.Any(v => string.Equals(v.Trim(), e.Value, StringComparison.OrdinalIgnoreCase)),
                        _ => values.Any(v => v.Contains(e.Value, StringComparison.OrdinalIgnoreCase)),
                    };
                    checks.Add(new(name, held, shown));
                    break;
                }
                case ApiExpectationKind.SameAsNonexistent:
                    // Judged by the run service, which sends the second (nonexistent id) request; here it is only named.
                    break;
                case ApiExpectationKind.NotServerError:
                    checks.Add(new(Label(e), status < 500, $"The answer was HTTP {status}."));
                    break;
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
                    // 2026-12-10: a refused request (HTTP 4xx/5xx) never ran the query, so «no error» does not hold.
                    checks.Add(status >= 400 && graphQlErrors.Count == 0
                        ? new("No GraphQL error", false, $"HTTP {status}: the request was refused before GraphQL ran.")
                        : new("No GraphQL error", graphQlErrors.Count == 0, graphQlErrors.Count == 0 ? "No errors." : "Errors in the answer: " + string.Join(" | ", graphQlErrors)));
                    break;
            }
        }
        return checks;
    }

    /// <summary>How a check reads on the result, in the tester's own words.</summary>
    public static string Label(ApiCaseExpectation e) => e.Kind switch
    {
        ApiExpectationKind.SameAsNonexistent => ApiCaseAntiDisclosure.Label,
        ApiExpectationKind.NotServerError => "Ikke 5xx",
        ApiExpectationKind.FieldEquals => $"{e.Path} = {e.Value}",
        ApiExpectationKind.FieldNotEquals => $"{e.Path} != {e.Value}",
        ApiExpectationKind.FieldEmpty => $"{e.Path} er tom",
        ApiExpectationKind.FieldExists => $"{e.Path} finnes",
        ApiExpectationKind.FieldMissing => $"{e.Path} finnes ikke",
        ApiExpectationKind.Count => $"Antall {e.Path} {e.Op} {e.Value}",
        ApiExpectationKind.Time => $"Svartid {e.Op} {e.Value} ms",
        ApiExpectationKind.Header => e.Op == "finnes" ? $"Header {e.Path} finnes" : $"Header {e.Path} {(e.Op == "=" ? "=" : "inneholder")} {e.Value}",
        _ => e.Value,
    };

    /// <summary>The value at a path («data.reportMonth.reports[0].period»): whether it is there (a JSON null counts as there), and the value.</summary>
    public static (bool Present, JsonNode? Node) Field(JsonNode? root, string path)
    {
        var node = root;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(path, @"([A-Za-z_][A-Za-z0-9_]*)|\[(\d+)\]"))
        {
            if (m.Groups[1].Success)
            {
                if (node is not JsonObject obj || !obj.TryGetPropertyValue(m.Groups[1].Value, out var child)) return (false, null);
                node = child;
            }
            else
            {
                var index = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (node is not JsonArray array || index >= array.Count) return (false, null);
                node = array[index];
            }
        }
        return (true, node);
    }

    private static bool Empty(JsonNode? node) => node switch
    {
        null => true,
        JsonArray a => a.Count == 0,
        JsonObject o => o.Count == 0,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length == 0,
        _ => false,
    };

    private static string Show(JsonNode? node)
    {
        var text = node is null ? "null" : node.ToJsonString();
        return text.Length > 120 ? text[..117] + "…" : text;
    }

    private static ApiCaseCheck FieldCheck(string label, ApiCaseExpectation e, bool present, JsonNode? node)
    {
        if (!present) return new(label, e.Kind == ApiExpectationKind.FieldNotEquals, "The field is not in the answer.");
        var expected = Literal(e.Value);
        // A JSON value compares as JSON (true, 3, "x", null); unquoted text compares with the field's text, case and spacing as written.
        var equal = JsonNode.DeepEquals(node, expected) || (node is JsonValue v && v.TryGetValue<string>(out var s) && string.Equals(s, e.Value.Trim().Trim('"'), StringComparison.Ordinal));
        return new(label, e.Kind == ApiExpectationKind.FieldEquals ? equal : !equal, $"The value is {Show(node)}.");
    }

    private static ApiCaseCheck CountCheck(string label, ApiCaseExpectation e, bool present, JsonNode? node)
    {
        int? count = node switch { JsonArray a => a.Count, JsonObject o => o.Count, null when present => 0, _ => null };
        if (count is not { } n) return new(label, false, present ? $"The field is not a list: {Show(node)}." : "The field is not in the answer.");
        var wanted = int.Parse(e.Value, System.Globalization.CultureInfo.InvariantCulture);
        var ok = e.Op switch { ">=" => n >= wanted, "<=" => n <= wanted, ">" => n > wanted, "<" => n < wanted, "!=" => n != wanted, _ => n == wanted };
        return new(label, ok, $"The answer has {n}.");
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
            var entry = r.Values.FirstOrDefault(v => string.Equals(v.Name, field, StringComparison.OrdinalIgnoreCase));
            var value = entry?.Value;
            // 2026-12-10: an empty M2LB barnRegistreringId is calculated from the row's BirkId, as M2LB's PersonAdapter does.
            if (string.IsNullOrWhiteSpace(value) && (entry?.Type == TestData.TestDataPrimitive.BarnRegistreringId || string.Equals(field, "barnRegistreringId", StringComparison.OrdinalIgnoreCase)))
                value = TestData.M2lbChildIds.BarnRegistreringId(r.Values.FirstOrDefault(v => v.Type == TestData.TestDataPrimitive.BirkId)?.Value);
            if (string.IsNullOrWhiteSpace(value))
            {
                problem = string.Equals(field, "barnRegistreringId", StringComparison.OrdinalIgnoreCase)
                    ? $"Fill in the child's BirkId for row «{row}» in Test Data «{alias}» (a field of type «M2LB BirkId»): BirkNext calculates «{field}» from it, as M2LB does."
                    : $"Fill in «{field}» for row «{row}» in Test Data «{alias}» (the test child's id in this environment).";
                return m.Value;
            }
            // 2026-12-12 (final hardening): a value of a UUID field is checked again when the case runs — a value that is not a UUID makes the case
            // not runnable with the reason, instead of sending a call the API can only reject as malformed.
            if (entry?.Type == TestData.TestDataPrimitive.Uuid && !Guid.TryParseExact(value.Trim(), "D", out _))
            {
                problem = $"«{field}» for row «{row}» in Test Data «{alias}» is not a UUID (8-4-4-4-12 hexadecimal). Correct it in Test Data; nothing was sent.";
                return m.Value;
            }
            return value;
        }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return problem is null && resolved.Contains("{testdata:", StringComparison.OrdinalIgnoreCase)
            ? (null, "A Test Data reference is not written as {testdata:alias/row/field}.") : (problem is null ? resolved : null, problem);
    }

    /// <summary>
    /// 2026-12-10 (real QA run: «inneholder ikke: …» passed on HTTP 401): an answer the API gave because it refused the sign-in says nothing
    /// about the case, so a 401 is never a pass or a fail — unless the case expects exactly that status.
    /// </summary>
    public static ApiCaseOutcome Outcome(IReadOnlyList<ApiCaseCheck> checks, int status, IReadOnlyList<ApiCaseExpectation> expectations) =>
        SignInRefused(status, expectations) ? ApiCaseOutcome.NotAssessed : Outcome(checks);

    public static bool SignInRefused(int status, IReadOnlyList<ApiCaseExpectation> expectations) =>
        status == 401 && !expectations.Any(e => e.Kind == ApiExpectationKind.Status && e.Value.Trim() == "401");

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

/// <summary>
/// 2026-12-10 (user: «all the tests run automatically in AQR should not depend on captured calls»; «In some cases we dont have frontend»): «Kjør»
/// on an API case built from the case itself — its REST path, or its GraphQL document and variables — sent to the selected Target Environment.
/// The environment lives in the browser, so its addresses come with the request; the backend re-checks every one (HTTPS, approved hosts,
/// read-only) and signs in itself: the environment's unattended API credential, else the tester's proxy session, else none.
/// </summary>
public sealed record ApiCaseDirectRunRequest
{
    public string ProfileId { get; init; } = "";
    public string? ContextFingerprint { get; init; }
    public string EnvironmentType { get; init; } = "";
    public string TargetUrl { get; init; } = "";
    public List<string> ApprovedHosts { get; init; } = [];
    /// <summary>Where a REST path is resolved (the environment's REST base, else its target URL).</summary>
    public string? RestBaseUrl { get; init; }
    /// <summary>Where a GraphQL case is sent when the case names no path (the environment's GraphQL endpoint).</summary>
    public string? GraphQlEndpoint { get; init; }
    public string PlanId { get; init; } = "";
    public string PlanName { get; init; } = "";
    public string CaseId { get; init; } = "";
    public string CaseTitle { get; init; } = "";
    public string Operation { get; init; } = "";
    public string? Changes { get; init; }
    public string? Expect { get; init; }
    public string? GraphQlQuery { get; init; }
    public string? GraphQlVariables { get; init; }
    /// <summary>2026-12-11: the case's «Pålogging for kallet» is «Egen»: the run uses the tester's own sign-in, never an API credential.</summary>
    public bool OwnSignIn { get; init; }
    /// <summary>2026-12-11: «Kjør som» — the Test Data row of the person the call is made as (see <see cref="ApiCaseSpec.RunAsKey"/>).</summary>
    public string? RunAs { get; init; }
    /// <summary>2026-12-12 (final hardening): the selected Target Environment requires sign-in (sign-in required, or Microsoft Entra ID). Then a
    /// case whose sign-in comes out as none is held — never sent without a sign-in (fail closed) — and says why.</summary>
    public bool RequiresAuthentication { get; init; }
}

/// <summary>2026-12-11: whether each «Kjør som» person of the listed cases has a sign-in in the selected Target Environment.</summary>
public sealed record ApiCaseRunAsStatusRequest(string ProfileId, string? ContextFingerprint, string EnvironmentType, string TargetUrl, List<string> RunAs);

/// <summary>One «Kjør som» person: its name from Test Data, and whether a run as that person can sign in (Ready), else why not.</summary>
public sealed record ApiCaseRunAsStatus(string RunAs, string Name, bool Ready, string Reason);

/// <summary>2026-12-10: which in-memory request/response of an API case sent from the case to show.</summary>
public sealed record ApiCaseExchangeQuery(string ProfileId, string CallId);

/// <summary>A stored API case run: the outcome and checks only — never a request or response body (M2LB data is personal).</summary>
public sealed record ApiCaseRunResult(Guid Id, string PlanId, string PlanName, string CaseId, string CaseTitle, string ProfileId, ApiCaseOutcome Outcome,
    string Message, int? Status, IReadOnlyList<ApiCaseCheck> Checks, string? ResentCallId, string? SignedInAs, DateTimeOffset At)
{
    /// <summary>2026-12-10: sent from the case itself (no captured call). Its request and response are kept in memory only, until BirkNext restarts.</summary>
    public bool FromCase { get; init; }
    /// <summary>How the call was signed in («API credential (client credentials)», «Your proxy session», «None»).</summary>
    public string? SignIn { get; init; }
    public double? ElapsedMs { get; init; }
    /// <summary>2026-12-10 (user: «a grouped why summary at the top of a plan run»): why the case did not pass, as one of a few causes, so a run can
    /// be summed up per cause and API («Skole: 16 cases waiting for sign-in»). None when it passed, failed on its checks, or the cause is not known.</summary>
    public ApiCaseCause Cause { get; init; }
    /// <summary>The API the case called, as host-less area («/api/skole»); null when no address was built.</summary>
    public string? Api { get; init; }
    /// <summary>2026-12-11: the person the call was made as («Saksbehandler B – uten gradert tilgang»), when the case has «Kjør som».</summary>
    public string? RunAs { get; init; }
    /// <summary>2026-12-11: Passed or Failed was written to the case in its testplan (current round), so Testplaner shows it.
    /// 2026-12-12 (final hardening): or Blocked, for a run that was not executed (see <see cref="ApiTestPlans.NotExecuted"/>).</summary>
    public bool RecordedInPlan { get; init; }
}

/// <summary>Why a case run did not give a judgement (or failed for a reason outside the case's checks).</summary>
public enum ApiCaseCause { None, WaitingForSignIn, SignInRefused, NotPermitted, SignInNotAvailable, Unreachable, CaseIncomplete, NotSupported, NeedsApiCredential, WrongIdentity }

/// <summary>One API case of a testplan, as API Quality Review lists it (the case's own fields; <see cref="Readable"/> = the call can be read).</summary>
public sealed record ApiTestCaseView(string CaseId, string StableId, string Title, IReadOnlyList<string> Tools, string? Operation, string? Changes, string? Expect,
    bool Readable, string? Display, bool ReadOnly, ApiCallKind? Kind, string? Method, string? Path, string? OperationName)
{
    /// <summary>2026-12-10: the GraphQL document and variables the case sends itself (null = only a captured call can give them).</summary>
    public string? GraphQlQuery { get; init; }
    public string? GraphQlVariables { get; init; }
    /// <summary>2026-12-11: «Pålogging for kallet» = «Egen» (the tester's own sign-in, never an API credential).</summary>
    public bool OwnSignIn { get; init; }
    /// <summary>2026-12-11: «Kjør som» — the Test Data row of the person the call is made as; null = the environment's sign-in.</summary>
    public string? RunAs { get; init; }
    /// <summary>The case carries its whole request: a REST path, or a GraphQL document. Then no captured call is needed.</summary>
    /// <summary>2026-12-10: the checks of Run API Quality Review the case names in «Sjekk i API review» (ids, see <see cref="ApiReviewCaseChecks"/>).</summary>
    public IReadOnlyList<string> ReviewChecks { get; init; } = [];
    public bool SelfContained => Readable && ReadOnly && (Kind == ApiCallKind.Rest ? !string.IsNullOrWhiteSpace(Path) : !string.IsNullOrWhiteSpace(GraphQlQuery));
}

/// <summary>A testplan with at least one case whose Verktøy is API Quality Review (written, or implied by the case's content).</summary>
public sealed record ApiTestPlanView(Guid PlanId, string PlanName, string? Kind, string? SeedKey, int CaseCount, IReadOnlyList<ApiTestCaseView> Cases)
{
    /// <summary>2026-12-10 (user: «disabled with tooltip»): archived in Testplaner — listed, never run, until restored there. Deleted plans are not listed.</summary>
    public bool Archived { get; init; }
}

public static class ApiTestPlans
{
    /// <summary>2026-12-11: who a result written back from an API case run is by, and the evidence marker that makes it once per run.</summary>
    public const string By = "API Quality Review";
    public const string CaseRunMarker = "aqr-case-run:";

    /// <summary>2026-12-12 (final hardening): why a case is held when the Target Environment requires sign-in and the case would go with none.
    /// Shown on the case (Run disabled) and returned by the backend, which refuses too.</summary>
    public const string NoSignInHeld = "Held, not sent: the Target Environment requires sign-in, and this case would be sent with no sign-in. Turn on and validate unattended login in System Settings, add an API credential for this API (Target Environments → Authentication), or start the Local HTTPS proxy and sign in.";

    /// <summary>
    /// 2026-12-12 (final hardening): a run that was not executed against the case — the target did not answer, no sign-in was available or held
    /// back, or the API refused the sign-in (HTTP 401, not judged). It is never a pass and never silently dropped: it is recorded as Blocked.
    /// </summary>
    public static bool NotExecuted(ApiCaseRunResult run) =>
        run.Outcome is not (ApiCaseOutcome.Passed or ApiCaseOutcome.Failed)
        && (run.Cause is ApiCaseCause.Unreachable or ApiCaseCause.SignInNotAvailable or ApiCaseCause.WaitingForSignIn
            || (run.Cause == ApiCaseCause.SignInRefused && run.Outcome == ApiCaseOutcome.NotAssessed));

    /// <summary>2026-12-12 (final hardening): the testplan comment of a Blocked run — clearly «not executed», with the reason.</summary>
    public static string NotExecutedComment(ApiCaseRunResult run) => run.Cause switch
    {
        ApiCaseCause.Unreachable => $"Ikke kjørt: målet svarte ikke ({run.Message})",
        ApiCaseCause.SignInRefused => $"Ikke kjørt: API-et avviste påloggingen (HTTP 401), så svaret sier ingenting om testtilfellet ({run.Message})",
        _ => $"Ikke kjørt: ingen pålogging tilgjengelig ({run.Message})",
    };

    /// <summary>The plan's API Quality Review cases, or null when it has none. 2026-12-11 (user: «We should have common rules engine»): which cases
    /// are in use and which belong to the tool come from <see cref="ToolTestPlans"/>, the rule Performance Test Review uses too; only the
    /// request a case carries is API-specific.</summary>
    public static ApiTestPlanView? View(TestPlanDraft plan)
    {
        // 2026-12-11 (Kode 6/7 → API Quality Review): a manual case that only names the tool (no request of its own, no review check — e.g. the
        // Kode 6/7 manual testplan, whose «Kode 6/7» now reads as API Quality Review) is done by a tester, never listed to run here.
        var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && (ToolTestPlans.UsesTool(c, CaseTools.ApiQualityReview) || ApiReviewCaseChecks.IsReviewChecked(c.Edits))
            && !(c.EffectiveExecutionMethod == TestExecutionMethod.Manual && ApiCaseSpec.From(c.Edits) is null && !ApiReviewCaseChecks.IsReviewChecked(c.Edits))).Select(c =>
        {
            var spec = ApiCaseSpec.From(c.Edits);
            return new ApiTestCaseView(c.Source.ScenarioId, c.Edits.TemplateValues?.GetValueOrDefault("Fast test-ID") ?? "", c.EffectiveTitle,
                CaseTools.Effective(c.Edits, c.EffectiveSteps), TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.OperationKey),
                TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.ChangesKey), TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.ExpectKey),
                spec is not null, spec?.Display, spec?.ReadOnly ?? false, spec?.Kind, spec?.Method, spec?.Path, spec?.Operation)
            {
                GraphQlQuery = TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.QueryKey),
                GraphQlVariables = TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.VariablesKey),
                OwnSignIn = ApiCaseSpec.OwnSignIn(TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.SignInKey)),
                RunAs = ApiCaseRunAs.Parse(TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.RunAsKey))?.Reference,
                ReviewChecks = [.. ApiReviewCaseChecks.ChecksOf(c.Edits).Select(k => k.Id)],
            };
        }).ToList();
        return cases.Count == 0 ? null : new(plan.Id, plan.PlanName, plan.Kind?.ToString(), plan.SeedKey, plan.Cases.Count, cases);
    }
}

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-10 (user: «I thought it was part of API quality review»; «Testplans checked by API review»; «This should be shared rule»): ONE rule for
// testplan cases that are proved by checks of «Run API Quality Review» (not by a request of their own). Used by the backend (write-back after a
// stored review run, the API review tab's view, the testplan badge) and the web (Automated testplans leaves them out, the new tab lists them,
// Testplaner shows «Sjekkes av API review»).
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>A check of Run API Quality Review a testplan case can name in «Sjekk i API review».</summary>
/// <param name="GraphQlOnly">Only GraphQL targets run it, so only they count.</param>
public sealed record ApiReviewCheckName(string Id, string Label, IReadOnlyList<string> Aliases, bool GraphQlOnly, string Description = "");

public enum ApiReviewCaseVerdictKind { Passed, Failed, PartlyChecked, NotChecked }

/// <summary>What one API target of a review run showed for one check the case names.</summary>
public sealed record ApiReviewCaseLine(string Target, string Check, BirkNext.ApiReview.ApiReviewCheckResult Result, string Detail);

/// <summary>A case's verdict from one review run. Only <see cref="ApiReviewCaseVerdictKind.Passed"/> and <see cref="ApiReviewCaseVerdictKind.Failed"/>
/// are recorded as a testplan result; a partly checked case stays as it was (a module that was not checked never inherits a pass).</summary>
public sealed record ApiReviewCaseVerdict(ApiReviewCaseVerdictKind Kind, string Summary, IReadOnlyList<ApiReviewCaseLine> Lines)
{
    public ScenarioExecutionStatus? Recorded => Kind switch
    {
        ApiReviewCaseVerdictKind.Passed => ScenarioExecutionStatus.Passed,
        ApiReviewCaseVerdictKind.Failed => ScenarioExecutionStatus.Failed,
        _ => null,
    };
}

public static class ApiReviewCaseChecks
{
    /// <summary>The case field (technical template key) «Sjekk i API review».</summary>
    public const string Key = "api-review-checks";
    /// <summary>Who records the result in the testplan.</summary>
    public const string By = "API Quality Review";
    /// <summary>Evidence marker of the stored review run a result came from (one result per case and run).</summary>
    public const string RunMarker = "api-review-run:";

    public static readonly IReadOnlyList<ApiReviewCheckName> Known =
    [
        new("gql-introspection", "Introspection policy", ["introspection", "introspeksjon", "introspection policy", "introspeksjonspolicy"], true,
            "Does the GraphQL API answer a schema (introspection) query? With «GraphQL developer tools: Only in Local» an answer outside Local fails. Only a signed-in refusal shows it is off."),
        new("gql-nitro", "Nitro", ["nitro", "nitro (graphql browser ide)", "graphql ide", "banana cake pop"], true,
            "Does the GraphQL address open the Nitro browser IDE (a GET as a browser)? Checked only with «GraphQL developer tools: Only in Local», never in production."),
        new("gql-sdl", "Schema download", ["schema download", "schema download (sdl)", "sdl", "skjemanedlasting"], true,
            "Can the schema be downloaded (?sdl or /schema.graphql)? Checked only with «GraphQL developer tools: Only in Local», never in production."),
        new("auth-enforcement", "Sign-in required", ["sign-in required", "innlogging kreves", "authentication enforced", "authentication enforced without credential"], false,
            "Is a call without a sign-in refused (401/403)? Checked on every API target, REST and GraphQL."),
    ];

    /// <summary>The known checks a «Sjekk i API review» value names («;», «,» or new lines between), and the names that are not known.</summary>
    public static (IReadOnlyList<ApiReviewCheckName> Checks, IReadOnlyList<string> Unknown) Parse(string? value)
    {
        var checks = new List<ApiReviewCheckName>();
        var unknown = new List<string>();
        foreach (var part in (value ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var hit = Known.FirstOrDefault(k => string.Equals(k.Id, part, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Label, part, StringComparison.OrdinalIgnoreCase)
                || k.Aliases.Contains(part, StringComparer.OrdinalIgnoreCase));
            if (hit is null) unknown.Add(part);
            else if (!checks.Contains(hit)) checks.Add(hit);
        }
        return (checks, unknown);
    }

    /// <summary>The description of a check, by its label (for a tooltip); empty when unknown.</summary>
    public static string Describe(string label) => Known.FirstOrDefault(k => string.Equals(k.Label, label, StringComparison.OrdinalIgnoreCase))?.Description ?? "";

    public static IReadOnlyList<ApiReviewCheckName> ChecksOf(TestCaseEdits edits) => Parse(TechnicalCaseTemplates.Value(edits, Key)).Checks;

    /// <summary>The case is proved (at least partly) by checks of Run API Quality Review.</summary>
    public static bool IsReviewChecked(TestCaseEdits edits) => ChecksOf(edits).Count > 0;

    /// <summary>A plan with at least one such case: Testplaner shows «Sjekkes av API review».</summary>
    public static bool PlanIsReviewChecked(TestPlanDraft plan) => plan.Cases.Any(c => ToolTestPlans.Active(c) && IsReviewChecked(c.Edits));

    /// <summary>Automated testplans lists a case only when it can send a request of its own (or from a captured call). A case proved only by the
    /// review has no request: it is listed in «Testplans checked by API review» instead. A case can be in both.</summary>
    public static bool InAutomatedList(ApiTestCaseView c) => c.ReviewChecks.Count == 0 || c.Readable;

    public static bool InReviewList(ApiTestCaseView c) => c.ReviewChecks.Count > 0;

    public static string TargetName(BirkNext.ApiReview.ApiReviewTarget t) =>
        !string.IsNullOrWhiteSpace(t.ServiceName) ? t.ServiceName : $"{t.Host}{(t.BasePath is "/" or "" ? "" : t.BasePath)}";

    /// <summary>
    /// The case's verdict from one review run: Failed when any API target failed a named check (a warning counts: the tool answered where it
    /// should not); Passed only when every target that should run the check did and passed; otherwise partly checked (some targets were not
    /// tested: not signed in, the expectation was not set, production) or not checked at all.
    /// </summary>
    public static ApiReviewCaseVerdict Judge(IReadOnlyList<string> checkIds, BirkNext.ApiReview.ApiReviewReport report)
    {
        var names = Known.Where(k => checkIds.Contains(k.Id, StringComparer.OrdinalIgnoreCase)).ToList();
        if (names.Count == 0) return new(ApiReviewCaseVerdictKind.NotChecked, "The case names no check of API Quality Review.", []);
        var lines = new List<ApiReviewCaseLine>();
        foreach (var target in report.Targets)
        {
            var graphQl = target.Target.ApiType == BirkNext.ApiReview.ApiReviewTargetType.GraphQl;
            foreach (var name in names.Where(n => !n.GraphQlOnly || graphQl))
            {
                var check = target.Checks.FirstOrDefault(c => string.Equals(c.CheckId, name.Id, StringComparison.OrdinalIgnoreCase));
                if (check is { Result: BirkNext.ApiReview.ApiReviewCheckResult.NotApplicable }) continue;
                lines.Add(check is null
                    ? new(TargetName(target.Target), name.Label, BirkNext.ApiReview.ApiReviewCheckResult.NotTested, target.Status == BirkNext.ApiReview.ApiReviewTargetStatus.Blocked
                        ? $"Not tested: the target was blocked ({target.AccessReason})." : "Not tested in this run (for Nitro and schema download: set GraphQL developer tools to «Only in Local»; never in production).")
                    : new(TargetName(target.Target), name.Label, check.Result, check.Detail));
            }
        }
        var env = string.IsNullOrWhiteSpace(report.Environment.Name) ? "" : $" in {report.Environment.Name}";
        var labels = string.Join(", ", names.Select(n => n.Label));
        if (lines.Count == 0)
            return new(ApiReviewCaseVerdictKind.NotChecked, $"Not checked: no {(names.All(n => n.GraphQlOnly) ? "GraphQL " : "")}API target in this run{env} ran {labels}.", lines);
        static bool Bad(ApiReviewCaseLine l) => l.Result is BirkNext.ApiReview.ApiReviewCheckResult.Fail or BirkNext.ApiReview.ApiReviewCheckResult.Warning;
        var failed = lines.Where(Bad).ToList();
        if (failed.Count > 0)
            return new(ApiReviewCaseVerdictKind.Failed, $"Failed{env}: {string.Join("; ", failed.Select(l => $"{l.Check} on {l.Target}"))}.", lines);
        var targets = lines.Select(l => l.Target).Distinct(StringComparer.Ordinal).ToList();
        if (lines.All(l => l.Result == BirkNext.ApiReview.ApiReviewCheckResult.Pass))
            return new(ApiReviewCaseVerdictKind.Passed, $"Passed{env}: {labels} held on {targets.Count} {(targets.Count == 1 ? "API" : "APIs")} ({string.Join(", ", targets)}).", lines);
        var open = lines.Where(l => l.Result != BirkNext.ApiReview.ApiReviewCheckResult.Pass).Select(l => l.Target).Distinct(StringComparer.Ordinal).ToList();
        var passed = lines.Where(l => l.Result == BirkNext.ApiReview.ApiReviewCheckResult.Pass).Select(l => l.Target).Distinct(StringComparer.Ordinal).Except(open).ToList();
        return new(ApiReviewCaseVerdictKind.PartlyChecked,
            $"Partly checked{env}: {(passed.Count > 0 ? $"passed on {string.Join(", ", passed)}; " : "")}not tested on {string.Join(", ", open)}. Not recorded until every API is checked.", lines);
    }
}

/// <summary>2026-12-10: one case in «Testplans checked by API review»: the checks it names, its latest recorded review result in the plan's current
/// round, and what the latest stored review run of this environment showed for it (also when partly checked, which is not recorded).</summary>
public sealed record ApiReviewCheckedCaseView(string CaseId, string StableId, string Title, IReadOnlyList<string> Checks, IReadOnlyList<string> UnknownChecks)
{
    public ScenarioExecutionEvent? Recorded { get; init; }
    public ApiReviewCaseVerdict? LastRun { get; init; }
    /// <summary>The case also sends a request of its own (it is listed in Automated testplans too).</summary>
    public bool AlsoAutomated { get; init; }
}

public sealed record ApiReviewCheckedPlanView(Guid PlanId, string PlanName, string? SeedKey, bool Archived, IReadOnlyList<ApiReviewCheckedCaseView> Cases);

/// <summary>The latest stored review run the view was judged against (null = no run stored for this environment and project).</summary>
public sealed record ApiReviewCheckedView(IReadOnlyList<ApiReviewCheckedPlanView> Plans, Guid? RunId, DateTimeOffset? RunAt, string? Environment);

/// <summary>What the write-back after a stored review run did for one case.</summary>
public sealed record ApiReviewCaseWrite(Guid PlanId, string PlanName, string CaseId, string CaseTitle, ApiReviewCaseVerdictKind Verdict, bool Recorded, string Note);

// ─────────────────────────────────────────────────────────────────────────────────────
// 2026-12-11 (user: «yes build it based on your suggestions» — Kode 6/7 page → API Quality Review): who a case runs as, and the anti-disclosure
// check, as rules any API case can use. Ported from the Kode 6/7 probe (ClassificationLiveProbe): an unauthorized graded child must answer
// exactly like a nonexistent id — same status, data or not, same error codes (timing not measured).
// ─────────────────────────────────────────────────────────────────────────────────────

/// <summary>«Kjør som»: a Test Data row of a person («kode67-saksbehandlere/saksbehandler-b»). Never a password or token — only who.</summary>
public sealed record ApiCaseRunAs(string Alias, string Row)
{
    public string Reference => $"{Alias}/{Row}";

    /// <summary>«alias/row» or «{testdata:alias/row}» (with or without a trailing «/brukerId»); null for anything else.</summary>
    public static ApiCaseRunAs? Parse(string? value)
    {
        var text = (value ?? "").Trim().Trim('«', '»').Trim();
        if (text.StartsWith("{testdata:", StringComparison.OrdinalIgnoreCase) && text.EndsWith('}')) text = text[10..^1];
        var parts = text.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length is 2 or 3 && parts.All(p => System.Text.RegularExpressions.Regex.IsMatch(p, @"^[A-Za-z0-9_.-]+$")) ? new(parts[0], parts[1]) : null;
    }

    /// <summary>The person's brukerId (object id) and name from Test Data, or why the row cannot be used. Never a password or token.</summary>
    public (Guid UserId, string Name, string? Problem) Resolve(Func<string, TestData.TestDataResourceContent?> find)
    {
        if (find(Alias) is not { } content) return (Guid.Empty, Reference, $"«Kjør som»: Test Data «{Alias}» does not exist. Add it in Test Data (it is seeded with the testplan).");
        if (content.Rows.FirstOrDefault(r => string.Equals(r.Id, Row, StringComparison.OrdinalIgnoreCase)) is not { } r)
            return (Guid.Empty, Reference, $"«Kjør som»: Test Data «{Alias}» has no row «{Row}».");
        string? Value(string name) => r.Values.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        var name = Value("navn") is { Length: > 0 } n ? n : Row;
        return Guid.TryParse(Value("brukerId"), out var id) && id != Guid.Empty
            ? (id, name, null)
            : (Guid.Empty, name, $"«Kjør som»: fill in «brukerId» for row «{Row}» in Test Data «{Alias}» (the person's object id in this environment).");
    }

    /// <summary>A Target Environment of type Local or Development: M2LB's development login, where a user's brukerId is its Bearer token (as the
    /// Kode 6/7 page did). The brukerId is no secret; a server with a real login refuses it (401). API Quality Review never sends to a loopback
    /// address (its host rule), so a local M2LB is reached by a DNS name.</summary>
    public static bool LocalDevelopmentLogin(string? targetUrl, string? environmentType) =>
        Uri.TryCreate(targetUrl, UriKind.Absolute, out _)
        && environmentType is { } t && (t.Equals("Local", StringComparison.OrdinalIgnoreCase) || t.Equals("Development", StringComparison.OrdinalIgnoreCase));
}

public static class ApiCaseAntiDisclosure
{
    public const string Label = "Samme svar som et barn som ikke finnes";
    /// <summary>«samme svar som et barn som ikke finnes», «samme svar som ukjent id», «same answer as a nonexistent id».</summary>
    public static readonly System.Text.RegularExpressions.Regex Phrase = new(@"^\s*(samme svar som|same answer as)\b.*\b(ikke finnes|ikke-eksisterende|ukjent|nonexistent|non-existent|unknown)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The change whose value is the id to swap (the first change with a GUID value, after Test Data is resolved); null when none.</summary>
    public static ApiCaseChange? IdChange(IReadOnlyList<ApiCaseChange> changes) => changes.FirstOrDefault(c => Guid.TryParse(c.Value.Trim('"'), out _));

    /// <summary>What an answer shows without its values: answered (a GraphQL <c>data</c> object or a REST status), whether the asked field had data,
    /// and the error codes. Two answers with the same signature cannot be told apart.</summary>
    public static string Signature(int status, string? body, string? field)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(body)) return $"{status}|empty";
            var root = JsonNode.Parse(body);
            if (root is not JsonObject o) return $"{status}|not-object";
            var errors = o["errors"] is JsonArray a
                ? string.Join(",", a.Select(x => x?["extensions"]?["code"]?.GetValue<string>() ?? "ERROR").Distinct().Order(StringComparer.Ordinal)) : "";
            var data = o["data"] as JsonObject;
            var has = data is not null && (field is null ? data.Any(p => p.Value is JsonObject or JsonArray) : data[field] is JsonObject or JsonArray);
            return $"{status}|{(data is null ? "no-data" : has ? "data" : "null")}|{errors}";
        }
        catch (JsonException) { return $"{status}|not-json"; }
    }

    public static ApiCaseCheck Check(string graded, string nonexistent) => graded == nonexistent
        ? new(Label, true, "Indistinguishable from a nonexistent id by status, data and error codes (timing not measured).")
        : new(Label, false, $"The answers differ (this case: {graded}; a nonexistent id: {nonexistent}), so the child's existence can be inferred.");
}
