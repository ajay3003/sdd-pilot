using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;

namespace BirkNext.HeadlessE2E;

// ── Testflyt (2026-12-14, decisions D1 and D2) ───────────────────────────────────────────────────────────────────────────────────
// A testflyt step can REFER to a Technical Testing case instead of copying it («steg 2 = US51990-01»): the step takes the call, the query, the
// Test Data and the checks from the case's technical block (operation, graphql-query, graphql-variables, api-changes, api-expect). This file is
// the one mapping from a case to a step, and the readiness the picker and the case show («Klar for generering»): both come from the same code,
// so the readiness is never greener than what the step will hold. Pure logic: no I/O. The step is neutral (kinds as text); the backend turns it
// into the runtime model.

/// <summary>«Klar for generering» for one Technical Testing case: Klar, Klar med begrensninger (some checks are not carried) or Ikke klar.</summary>
public enum TestflowReadinessState { Ready, ReadyWithLimits, NotReady }

/// <summary>Why a case can (or cannot) be a testflyt step, in plain Norwegian. <see cref="Missing"/> stops it; <see cref="Limits"/> are said, never hidden.</summary>
public sealed record TestflowCaseReadiness(TestflowReadinessState State, IReadOnlyList<string> Missing, IReadOnlyList<string> Limits)
{
    public string Text => State switch
    {
        TestflowReadinessState.Ready => "Klar for generering",
        TestflowReadinessState.ReadyWithLimits => "Klar med begrensninger",
        _ => "Ikke klar for generering",
    };

    /// <summary>The whole reason in one line: what is missing, else what is not carried, else that the case is ready.</summary>
    public string Detail => State switch
    {
        TestflowReadinessState.NotReady => string.Join("; ", Missing) + ".",
        TestflowReadinessState.ReadyWithLimits => "Tas ikke med i testflyten: " + string.Join("; ", Limits) + ".",
        _ => "Kallet, Test Data og sjekkene kan brukes som et steg i en testflyt.",
    };
}

/// <summary>A check of a step as text: <see cref="Kind"/> is the runtime check kind's name (Status, NoGraphQlErrors, Present, NotEmpty,
/// CountEquals, EqualsValue, Absent, Readable); <see cref="Expected"/> may be «{input:key}» or a literal.</summary>
public sealed record TestflowCheckSpec(string Kind, string? Path, string? Expected, string Label);

/// <summary>An input the step reads from Test Data: «{input:<see cref="Key"/>}» in the step, «{testdata:alias/row/field}» in Test Data.</summary>
public sealed record TestflowInputSpec(string Key, string TestDataReference, string Field);

/// <summary>The step a case gives. <see cref="ExpectKind"/>: «Denied» (with <see cref="ExpectStatus"/>) or «NotServerError», else null.
/// <see cref="RunAs"/>: the Test Data person the case is run as in API Quality Review («kode67-saksbehandlere/saksbehandler-b»).</summary>
public sealed record TestflowCaseStepSpec(string Kind, string Method, string Path, string ApiArea, string? OperationName, string? Document, string? VariablesJson,
    IReadOnlyList<TestflowCheckSpec> Checks, string? ExpectKind, int? ExpectStatus, IReadOnlyList<TestflowInputSpec> Inputs, string? RunAs);

/// <summary>One case as the mapping reads it: its stable id («US51990-01») when it has one, its type and method, and its technical values (no «tech.» prefix).</summary>
public sealed record TestflowCaseInput(string CaseId, string? StableId, string Title, ScenarioTestKind? Kind, TestExecutionMethod? Method, IReadOnlyDictionary<string, string> Technical)
{
    /// <summary>«US51990-01», else the case's title.</summary>
    public string Display => StableId is { Length: > 0 } id ? id : Title;
}

public static class TestflowCases
{
    /// <summary>The template value key that holds a case's stable id (same as PermanentTestCase.StableIdKey).</summary>
    public const string StableIdKey = "Fast test-ID";
    public const string OriginPrefix = "Testtilfelle:";

    /// <summary>The technical fields a step is made from; a change to any of them (or to the case's type or method) changes the content hash.</summary>
    public static readonly IReadOnlyList<string> HashedKeys =
        [ApiCaseSpec.OperationKey, ApiCaseSpec.QueryKey, ApiCaseSpec.VariablesKey, ApiCaseSpec.ChangesKey, ApiCaseSpec.ExpectKey, ApiCaseSpec.SignInKey, ApiCaseSpec.RunAsKey];

    public static TestflowCaseInput Of(string caseId, string title, TestCaseEdits edits)
    {
        var technical = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in edits.TemplateValues ?? [])
            if (key.StartsWith(TechnicalCaseTemplates.Prefix, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(value))
                technical[key[TechnicalCaseTemplates.Prefix.Length..]] = value;
        var stable = edits.TemplateValues?.GetValueOrDefault(StableIdKey);
        return new(caseId, string.IsNullOrWhiteSpace(stable) ? null : stable.Trim(), title, edits.TestKind, edits.ExecutionMethod, technical);
    }

    /// <summary>A SHA-256 over what the step is made from: the hashed technical fields (trimmed, LF), the type and the method. A title or comment
    /// change does not change it.</summary>
    public static string ContentHash(TestflowCaseInput c)
    {
        var b = new StringBuilder();
        b.Append("kind=").Append(c.Kind?.ToString() ?? "").Append('\n').Append("method=").Append(c.Method?.ToString() ?? "").Append('\n');
        foreach (var key in HashedKeys)
            b.Append(key).Append('=').Append(Normal(c.Technical.GetValueOrDefault(key))).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(b.ToString()))).ToLowerInvariant();
    }

    private static string Normal(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    /// <summary>The input key for a Test Data reference: «{testdata:us51990-barn/barn-fire-anand/barnRegistreringId}» → «us51990-barn.barn-fire-anand.barnRegistreringId».</summary>
    public static string InputKey(string alias, string row, string field) => Regex.Replace($"{alias}.{row}.{field}", "[^A-Za-z0-9_.-]", "-");

    private static readonly Regex TestDataRef = new(@"^\{testdata:(?<alias>[^/{}]+)/(?<row>[^/{}]+)/(?<field>[^/{}]+)\}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex AnyTestDataRef = new(@"\{testdata:[^}]*\}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex BirkId = new(@"\bB\d{3}-\d{2,4}\b", RegexOptions.CultureInvariant);
    private static readonly Regex Guid = new(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b", RegexOptions.CultureInvariant);
    private static readonly Regex NationalId = new(@"(?<!\d)\d{11}(?!\d)", RegexOptions.CultureInvariant);
    private static readonly Regex RequiredVariable = new(@"\$(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*:\s*[\[\]A-Za-z0-9_]+!(?<default>\s*=)?", RegexOptions.CultureInvariant);
    private static readonly Regex OperationNamePattern = new(@"^\s*(?:#[^\n]*\n\s*)*(?<kind>query|mutation|subscription)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant);

    /// <summary>The readiness alone (the picker and the case in Technical Testing).</summary>
    public static TestflowCaseReadiness Readiness(TestflowCaseInput c) => Map(c).Readiness;

    /// <summary>
    /// The step the case gives and its readiness. Ikke klar: a manual case, no call, a call that changes data, a GraphQL case without address or
    /// query, no api-expect (or none of its checks can be used), and Test Data that is not linked (an id written into the call, a required
    /// GraphQL variable nobody sets, a REST path parameter left open). Klar med begrensninger: checks a testflyt step cannot hold (text, time,
    /// header, «samme svar som et barn som ikke finnes») and a «Kjør som»/«Egen» sign-in (the identity is chosen per step in the testflyt).
    /// </summary>
    public static (TestflowCaseStepSpec? Step, TestflowCaseReadiness Readiness) Map(TestflowCaseInput c)
    {
        var missing = new List<string>();
        var limits = new List<string>();
        if (c.Kind is ScenarioTestKind.Manual || c.Method is TestExecutionMethod.Manual) missing.Add("manuelt testtilfelle");
        var operationText = c.Technical.GetValueOrDefault(ApiCaseSpec.OperationKey);
        var expectText = c.Technical.GetValueOrDefault(ApiCaseSpec.ExpectKey);
        var document = c.Technical.GetValueOrDefault(ApiCaseSpec.QueryKey) is { Length: > 0 } q ? q.Replace("\r\n", "\n").Trim() : null;
        var spec = ApiCaseSpec.Parse(operationText, c.Technical.GetValueOrDefault(ApiCaseSpec.ChangesKey), expectText);
        if (spec is null) missing.Add("mangler operasjon (REST-rute eller GraphQL-operasjon)");
        var mutation = (operationText ?? "").Contains("mutation", StringComparison.OrdinalIgnoreCase)
            || (document is not null && OperationNamePattern.Match(document) is { Success: true } m0 && m0.Groups["kind"].Value != "query")
            || (document is not null && document.TrimStart().StartsWith("mutation", StringComparison.Ordinal));
        if (spec is not null && (!spec.ReadOnly || mutation)) missing.Add("endrer data – ikke støttet");
        if (string.IsNullOrWhiteSpace(expectText)) missing.Add("mangler api-expect");
        if (spec is { Kind: ApiCallKind.GraphQl } && spec.Path is null) missing.Add("mangler adresse til GraphQL (for eksempel «POST /api/skole/graphql reportMonth»)");
        if (spec is { Kind: ApiCallKind.GraphQl } && document is null) missing.Add("mangler graphql-query");
        if (spec is null || missing.Count > 0) return (null, new(TestflowReadinessState.NotReady, [.. missing.Distinct()], []));

        // Test Data: every value is «{testdata:…}» (an input) or a plain literal; an id written into the call is «testdata ikke koblet».
        var inputs = new List<TestflowInputSpec>();
        string? Value(string raw, string target, out JsonNode? literal)
        {
            literal = null;
            var value = raw.Trim();
            if (TestDataRef.Match(value) is { Success: true } t)
            {
                var key = InputKey(t.Groups["alias"].Value.Trim(), t.Groups["row"].Value.Trim(), t.Groups["field"].Value.Trim());
                if (inputs.All(i => i.Key != key)) inputs.Add(new(key, value, t.Groups["field"].Value.Trim()));
                return "{input:" + key + "}";
            }
            if (AnyTestDataRef.IsMatch(value)) { missing.Add($"testdata ikke koblet: «{target}» er ikke skrevet som {{testdata:alias/rad/felt}}"); return null; }
            if (BirkId.IsMatch(value) || Guid.IsMatch(value) || NationalId.IsMatch(value)) { missing.Add($"testdata ikke koblet: «{target}» har en id skrevet inn i stedet for Test Data"); return null; }
            literal = ApiCaseRunner.Literal(value);
            return value.Trim('«', '»', '"');
        }

        string path;
        string? variablesJson = null;
        string? operationName = null;
        if (spec.Kind == ApiCallKind.GraphQl)
        {
            path = spec.Path!;
            operationName = OperationNamePattern.Match(document!) is { Success: true } om ? om.Groups["name"].Value : null;
            JsonObject variables;
            try { variables = c.Technical.GetValueOrDefault(ApiCaseSpec.VariablesKey) is { Length: > 0 } v ? JsonNode.Parse(v) as JsonObject ?? new JsonObject() : new JsonObject(); }
            catch (JsonException) { missing.Add("graphql-variables er ikke gyldig JSON"); variables = new JsonObject(); }
            foreach (var change in spec.Changes)
            {
                var target = change.Target.Trim().TrimStart('$');
                var text = Value(change.Value, target, out var literal);
                if (text is null) continue;
                Set(variables, target, text.StartsWith("{input:", StringComparison.Ordinal) ? JsonValue.Create(text) : literal ?? JsonValue.Create(text));
            }
            // A literal id inside graphql-variables is not linked Test Data either.
            var plainVariables = Regex.Replace(variables.ToJsonString(), @"\{input:[^}]+\}", "");
            if (BirkId.IsMatch(plainVariables) || Guid.IsMatch(plainVariables) || NationalId.IsMatch(plainVariables))
                missing.Add("testdata ikke koblet: graphql-variables har en id skrevet inn i stedet for Test Data");
            foreach (Match rv in RequiredVariable.Matches(HeaderOf(document!)))
                if (!rv.Groups["default"].Success && !variables.ContainsKey(rv.Groups["name"].Value))
                    missing.Add($"testdata ikke koblet: GraphQL-variabelen ${rv.Groups["name"].Value} får ingen verdi");
            variablesJson = variables.Count == 0 ? null : variables.ToJsonString();
        }
        else
        {
            var segments = spec.Path!.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
            var query = new List<string>();
            foreach (var change in spec.Changes)
            {
                var name = change.Target.Trim().TrimStart('?').Trim('{', '}');
                var text = Value(change.Value, name, out _);
                if (text is null) continue;
                var index = segments.FindIndex(s => string.Equals(s, "{" + name + "}", StringComparison.OrdinalIgnoreCase));
                if (index >= 0) segments[index] = text;
                else query.Add($"{name}={text}");
            }
            foreach (var open in segments.Where(s => s.StartsWith('{') && s.EndsWith('}') && !s.StartsWith("{input:", StringComparison.Ordinal)))
                missing.Add($"testdata ikke koblet: {open} i adressen får ingen verdi");
            path = "/" + string.Join("/", segments) + (query.Count > 0 ? "?" + string.Join("&", query) : "");
        }

        // Checks: the case's own words, as the step's check kinds. What a step cannot hold is said as a limit, never dropped silently.
        var checks = new List<TestflowCheckSpec>();
        string? expectKind = null;
        int? expectStatus = null;
        foreach (var e in spec.Expectations)
        {
            var label = ApiCaseRunner.Label(e);
            switch (e.Kind)
            {
                case ApiExpectationKind.NoGraphQlError:
                    checks.Add(new("NoGraphQlErrors", null, null, "GraphQL-svaret har ingen feil"));
                    break;
                case ApiExpectationKind.NotServerError:
                    expectKind = "NotServerError";
                    break;
                case ApiExpectationKind.Status:
                {
                    var v = e.Value.Trim().ToLowerInvariant();
                    if (v is "2xx" or "200") { checks.Add(new("Status", null, null, "HTTP-status er 2xx")); if (v != "2xx") limits.Add($"«status {v}» sjekkes som 2xx"); }
                    else if (v is "201" or "204") { checks.Add(new("Status", null, null, "HTTP-status er 2xx")); limits.Add($"«status {v}» sjekkes som 2xx"); }
                    else if (v is "403" or "404") { expectKind = "Denied"; expectStatus = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture); }
                    else if (v is "4xx") { expectKind = "Denied"; }
                    else missing.Add($"forventet status {v} støttes ikke i testflyt (bare 2xx, 403, 404 og «ikke 5xx»)");
                    break;
                }
                case ApiExpectationKind.FieldEquals when e.Path is { } p && p.EndsWith(".readable", StringComparison.OrdinalIgnoreCase) && e.Value.Trim() == "true":
                    checks.Add(new("Readable", p, null, $"{p} er true (tilgang til posten)"));
                    break;
                case ApiExpectationKind.FieldEquals when e.Path is { } p:
                {
                    if (e.Value.Trim() == "null") { limits.Add($"«{label}» (en verdi som er null) sjekkes ikke"); break; }
                    var expected = Value(e.Value, p, out _);
                    if (expected is not null) checks.Add(new("EqualsValue", p, expected, label));
                    break;
                }
                case ApiExpectationKind.FieldNotEquals when e.Path is { } p && e.Value.Trim() == "null":
                    checks.Add(new("Present", p, null, label));
                    break;
                case ApiExpectationKind.FieldExists when e.Path is { } p:
                    checks.Add(new("Present", p, null, label));
                    break;
                case ApiExpectationKind.FieldMissing when e.Path is { } p:
                    checks.Add(new("Absent", p, null, $"{p} er fraværende"));
                    break;
                case ApiExpectationKind.FieldEmpty when e.Path is { } p:
                    checks.Add(new("CountEquals", p, "0", label));
                    break;
                case ApiExpectationKind.Count when e.Path is { } p && (e.Op is ">=" && e.Value == "1" || e.Op is ">" && e.Value == "0"):
                    checks.Add(new("NotEmpty", p, null, label));
                    break;
                case ApiExpectationKind.Count when e.Path is { } p && e.Op == "=":
                    checks.Add(new("CountEquals", p, e.Value, label));
                    break;
                default:
                    limits.Add($"«{label}»");
                    break;
            }
        }
        // Nothing of api-expect could be carried: the step would prove nothing the case says.
        if (expectKind is null && checks.Count == 0) missing.Add("ingen sjekk i api-expect kan brukes i testflyt");
        if (expectKind is null && checks.All(x => x.Kind != "Status")) checks.Insert(0, new("Status", null, null, "HTTP-status er 2xx"));
        var runAs = c.Technical.GetValueOrDefault(ApiCaseSpec.RunAsKey)?.Trim().Trim('{', '}').Replace("testdata:", "") is { Length: > 0 } ra ? ra : null;
        if (runAs is not null) limits.Add($"kjøres som «{runAs}» i API Quality Review: velg identiteten for steget i testflyten");
        if (ApiCaseSpec.OwnSignIn(c.Technical.GetValueOrDefault(ApiCaseSpec.SignInKey))) limits.Add("«Egen» pålogging: testflyten logger inn som testkontoen eller identiteten du velger for steget");

        if (missing.Count > 0) return (null, new(TestflowReadinessState.NotReady, [.. missing.Distinct()], [.. limits.Distinct()]));
        var apiArea = ApiArea(path);
        var step = new TestflowCaseStepSpec(spec.Kind == ApiCallKind.GraphQl ? "GraphQl" : "Rest", spec.Kind == ApiCallKind.GraphQl ? "POST" : spec.Method!, path, apiArea,
            operationName, document, variablesJson, checks, expectKind, expectStatus, inputs, runAs);
        return (step, new(limits.Count == 0 ? TestflowReadinessState.Ready : TestflowReadinessState.ReadyWithLimits, [], [.. limits.Distinct()]));
    }

    /// <summary>«/api/skole/graphql» → «/api/skole»; «/api/skole/v1/x» → «/api/skole»; anything else → its first segment.</summary>
    public static string ApiArea(string path)
    {
        var segments = path.Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 && segments[0] == "api" ? $"/api/{segments[1]}" : segments.Length > 0 ? "/" + segments[0] : "/";
    }

    private static string HeaderOf(string document)
    {
        var brace = document.IndexOf('{');
        return brace < 0 ? document : document[..brace];
    }

    private static void Set(JsonObject root, string target, JsonNode? value)
    {
        var parts = target.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var node = root;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (node[parts[i]] is not JsonObject child) { child = new JsonObject(); node[parts[i]] = child; }
            node = child;
        }
        if (parts.Length > 0) node[parts[^1]] = value;
    }

    /// <summary>
    /// Where a field the query selects sits in the answer: «barnRegistreringId» in «query X { reportMonth(…) { barnRegistreringId } }» →
    /// «data.reportMonth.barnRegistreringId» (an alias names the answer key). Null when the query does not select it. The first match wins;
    /// a list on the way is not known from the query, so the tester checks the path (it is a proposal).
    /// </summary>
    public static string? AnswerPath(string? document, string field)
    {
        if (string.IsNullOrWhiteSpace(document)) return null;
        var d = document;
        var stack = new List<string?>();
        string? pending = null;
        int i = 0, parens = 0;
        while (i < d.Length)
        {
            var ch = d[i];
            if (ch == '"') { i++; while (i < d.Length && d[i] != '"') { if (d[i] == '\\') i++; i++; } i++; continue; }
            if (ch == '#') { while (i < d.Length && d[i] != '\n') i++; continue; }
            if (ch == '(') { parens++; i++; continue; }
            if (ch == ')') { parens = Math.Max(0, parens - 1); i++; continue; }
            if (parens > 0) { i++; continue; }
            if (ch == '{') { stack.Add(stack.Count == 0 ? null : pending); pending = null; i++; continue; }
            if (ch == '}') { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); pending = null; i++; continue; }
            if (char.IsLetter(ch) || ch == '_')
            {
                var start = i;
                while (i < d.Length && (char.IsLetterOrDigit(d[i]) || d[i] == '_')) i++;
                var name = d[start..i];
                if (stack.Count == 0) continue; // the operation keyword and name
                var j = i;
                while (j < d.Length && char.IsWhiteSpace(d[j])) j++;
                if (j < d.Length && d[j] == ':')
                {
                    // «alias: field»: the answer key is the alias; skip the field name.
                    i = j + 1;
                    while (i < d.Length && char.IsWhiteSpace(d[i])) i++;
                    while (i < d.Length && (char.IsLetterOrDigit(d[i]) || d[i] == '_')) i++;
                }
                pending = name;
                var k = i;
                while (k < d.Length && char.IsWhiteSpace(d[k])) k++;
                var opensSelection = k < d.Length && (d[k] == '{' || d[k] == '(');
                if (!opensSelection && string.Equals(name, field, StringComparison.OrdinalIgnoreCase))
                    return "data." + string.Join(".", stack.Skip(1).OfType<string>().Append(name));
                continue;
            }
            i++;
        }
        return null;
    }
}

// ── Testflyt views (2026-12-14) ─────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>One case of a testplan as testflyter see it: its content (<see cref="Input"/>), and <see cref="Removed"/> when it is «Fjernet» from the plan.</summary>
public sealed record TestflowCaseEntry(TestflowCaseInput Input, bool Removed);

/// <summary>A testplan of the selected project with its cases in plan order.</summary>
public sealed record TestflowPlanCases(Guid PlanId, string PlanName, IReadOnlyList<TestflowCaseEntry> Cases);

/// <summary>«Brukt i testflyt: <see cref="FlowName"/>, steg <see cref="Step"/>».</summary>
public sealed record TestflowCaseUse(string FlowId, string FlowName, int Step);

/// <summary>A Technical Testing case with its readiness («Klar for generering») and the testflyter that use it.</summary>
public sealed record TestflowCaseView(string CaseId, string? StableId, string Title, string Display, TestflowReadinessState State, string ReadinessText,
    string ReadinessDetail, IReadOnlyList<string> Missing, IReadOnlyList<string> Limits, bool Removed, bool Technical, IReadOnlyList<TestflowCaseUse> UsedIn);

public sealed record TestflowPlanView(Guid PlanId, string PlanName, IReadOnlyList<TestflowCaseView> Cases);

/// <summary>The project's testplans and their cases for «Ny testflyt › Fra testplan» and for the cases in Technical Testing. <see cref="Problem"/>
/// says why there are none (no project selected …).</summary>
public sealed record TestflowCasesView(string? Problem, IReadOnlyList<TestflowPlanView> Plans);

/// <summary>«Ny testflyt › Fra testplan»: the chosen cases of one testplan; the steps keep the plan's order.</summary>
public sealed record TestflowFromCasesRequest(string Name, Guid PlanId, IReadOnlyList<string> CaseIds);

/// <summary>«Dekker: US51990-01 …»: the case a step refers to, with its plan (for the link).</summary>
public sealed record TestflowCoverView(int Step, string Display, string Title, Guid PlanId, string PlanName, string CaseId);
