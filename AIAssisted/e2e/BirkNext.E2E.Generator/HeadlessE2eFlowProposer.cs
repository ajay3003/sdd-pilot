using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

/// <summary>
/// One saved real call as the proposer needs it (BirkNext maps its AQR «Real calls» to this; the generator has no BirkNext dependency).
/// Never a header, a cookie or a token: they are not part of this record. <see cref="ValuesShown"/> = false when the call was saved with values
/// off (bodies are then the structure only): BirkNext cannot find variables in it.
/// </summary>
public sealed record HeadlessE2eRecordedCall(
    string Id,
    string Name,
    string Method,
    string Path,
    string ApiArea,
    string PathTemplate,
    string SameRequestKey,
    IReadOnlyList<HeadlessE2eRecordedField> Query,
    string OperationType,
    string? OperationName,
    string? Document,
    string? VariablesJson,
    int StatusCode,
    string? ResponseJson,
    bool ValuesShown,
    DateTimeOffset SavedAt,
    IReadOnlyList<string> Roles);

/// <summary>A query parameter of a saved call. <see cref="Masked"/> = BirkNext hid the value when it captured it (a secret): never used.</summary>
public sealed record HeadlessE2eRecordedField(string Name, string Value, bool Masked = false);

/// <summary>
/// A value in Test Data a request value can be bound to. <see cref="Reference"/> is «{testdata:alias/row/field}»; <see cref="Group"/> is the row
/// («alias/row»); <see cref="ChildRow"/> = the row describes a child (it has a BirkId), so its keys are «child.…».
/// </summary>
public sealed record HeadlessE2eTestDataCandidate(string Reference, string Group, string Field, string Description, string Value, bool ChildRow);

/// <summary>A chosen call that is not in the proposed flow, and why (it changes data, it failed, it carries a token …).</summary>
public sealed record HeadlessE2eRefusedCall(string CallId, string Name, string Reason);

/// <summary>The proposed draft (null when every call was refused), the refused calls and plain notes for the tester.</summary>
public sealed record HeadlessE2eProposal(HeadlessE2eDraftFlow? Flow, IReadOnlyList<HeadlessE2eRefusedCall> Refused, IReadOnlyList<string> Notes);

/// <summary>
/// Phase 2 (design section 14): saved real calls → a proposed flow. In the order given:
/// <list type="bullet">
/// <item>a call that changes data (REST other than GET/HEAD, a GraphQL mutation or subscription — the same read-only rule as the generator and the
/// runtime), a call that did not answer 2xx, or one that carries a token, is refused with its reason; a GraphQL query sent as POST is a read;</item>
/// <item>a request value that an earlier response returned becomes a <b>variable</b> captured from that step (step + JSON path), e.g. <c>barnRegistreringId</c>;</item>
/// <item>a request value found in Test Data becomes an <b>input</b> bound to that Test Data value (<c>child.birkId</c> → B022-0059), never written in the flow;</item>
/// <item>any other id, e-mail or name-like value becomes an unbound input the tester binds to Test Data (the value itself is dropped);</item>
/// <item>checks: status, no GraphQL errors, same entity (a response field equals the variable or input the request used), not empty where a
/// variable is captured from a list, and required fields from the response shape (present / is a list). Never a recorded value as a literal.</item>
/// </list>
/// Headers, cookies and tokens never enter the flow; the generated test signs in as the test account. Deterministic for the same input.
/// </summary>
public static class HeadlessE2eFlowProposer
{
    public const int ShapeChecksOn = 4;
    public const int ShapeChecksMax = 8;

    private static readonly Regex BirkIdPattern = new(@"^[A-Za-z]\d{3}-\d{2,4}$", RegexOptions.CultureInvariant);
    private static readonly Regex GuidPattern = new(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", RegexOptions.CultureInvariant);
    private static readonly Regex NationalIdPattern = new(@"^\d{11}$", RegexOptions.CultureInvariant);
    private static readonly Regex EmailPattern = new("^" + E2eMasking.EmailPatternText + "$", RegexOptions.CultureInvariant);
    private static readonly Regex KeyName = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
    private static readonly Regex SecretName = new(@"(?i)(token|secret|password|passord|session|cookie|api[-_]?key|signature|^sig$|^code$|^key$)", RegexOptions.CultureInvariant);

    private sealed record Leaf(string Path, string Value, string Key, bool InLaterItem);
    private sealed record Use(string Value, string Expression, string Where);

    private sealed class Draft(HeadlessE2eRecordedCall call)
    {
        public HeadlessE2eRecordedCall Call { get; } = call;
        public string Key { get; set; } = "";
        public bool GraphQl { get; set; }
        public string Path { get; set; } = "";
        public string? VariablesJson { get; set; }
        public JsonNode? Response { get; set; }
        public List<Leaf> Leaves { get; } = [];
        public List<E2eCapture> Captures { get; } = [];
        public List<Use> Uses { get; } = [];
        public List<HeadlessE2eDraftCheck> Checks { get; } = [];
        public int Number { get; set; }
    }

    public static HeadlessE2eProposal Propose(string flowId, string name, IReadOnlyList<HeadlessE2eRecordedCall> calls, IReadOnlyList<HeadlessE2eTestDataCandidate> testData)
    {
        var refused = new List<HeadlessE2eRefusedCall>();
        var notes = new List<string> { "Innlogging, informasjonskapsler og andre headere tas aldri med i testflyten: testen logger inn selv som testkontoen." };
        var steps = new List<Draft>();
        foreach (var call in calls)
        {
            if (Refusal(call) is { } reason) { refused.Add(new(call.Id, call.Name, reason)); continue; }
            steps.Add(new Draft(call) { Key = $"c{steps.Count + 1}", Number = steps.Count + 1, GraphQl = IsGraphQl(call) });
        }
        if (steps.Count == 0) return new(null, refused, notes);

        var inputs = new List<E2eInput>();
        var inputByValue = new Dictionary<string, string>(StringComparer.Ordinal);
        var variableByValue = new Dictionary<string, (string Name, int Step)>(StringComparer.Ordinal);
        var rowPrefix = new Dictionary<string, string>(StringComparer.Ordinal);
        // Every value the flow knows by name: (recorded value, expression, the step it is known from). Used for the same-entity checks.
        var known = new List<(string Value, string Expression, int From)>();
        var unbound = 0;

        foreach (var step in steps)
        {
            var call = step.Call;
            if (!call.ValuesShown)
                notes.Add($"«{call.Name}» ble lagret uten verdier, så BirkNext kan ikke se hvilke verdier som går videre fra eller til dette kallet. Lagre kallet på nytt med verdier på i AQR › Real calls for å få variabler foreslått.");
            step.Response = ParseJson(call.ResponseJson);
            if (call.ValuesShown) Leaves(step.Response, "", false, step.Leaves);

            string Resolve(string value, string where)
            {
                if (call.ValuesShown && Matchable(value))
                {
                    if (variableByValue.TryGetValue(value, out var seen)) return Used(value, $"{{var:{seen.Name}}}", where);
                    foreach (var source in steps.TakeWhile(s => s != step))
                    {
                        var leaf = Best(source.Leaves.Where(l => l.Value == value && !l.InLaterItem), null);
                        if (leaf is null) continue;
                        var variable = VariableName(leaf, variableByValue.Values.Select(v => v.Name));
                        source.Captures.Add(new E2eCapture(variable, leaf.Path));
                        variableByValue[value] = (variable, source.Number);
                        known.Add((value, $"{{var:{variable}}}", source.Number));
                        return Used(value, $"{{var:{variable}}}", where);
                    }
                }
                if (call.ValuesShown && inputByValue.TryGetValue(value, out var existing)) return Used(value, $"{{input:{existing}}}", where);
                var candidate = call.ValuesShown ? BestCandidate(testData, value, rowPrefix) : null;
                if (candidate is not null)
                {
                    var key = InputKey(candidate, rowPrefix);
                    if (inputs.All(i => i.Key != key)) inputs.Add(new E2eInput(key, candidate.Description, candidate.Reference));
                    inputByValue[value] = key;
                    known.Add((value, $"{{input:{key}}}", step.Number));
                    return Used(value, $"{{input:{key}}}", where);
                }
                if (MustBeBound(value) || !call.ValuesShown && LooksLikeId(value))
                {
                    var key = $"verdi.{++unbound}";
                    inputs.Add(new E2eInput(key, $"Verdi i steg {step.Number} ({where}) – velg Test Data", ""));
                    notes.Add($"Steg {step.Number}: verdien i {where} kommer verken fra et tidligere svar eller fra Test Data. Den er tatt ut av testflyten; velg Test Data for «{key}».");
                    return $"{{input:{key}}}";
                }
                return value;
            }

            string Used(string value, string expression, string where) { step.Uses.Add(new(value, expression, where)); return expression; }

            if (step.GraphQl)
            {
                step.Path = PathOnly(call.Path);
                var variables = ParseJson(call.VariablesJson);
                if (variables is not null) step.VariablesJson = Replace(variables, "variables", Resolve).ToJsonString();
            }
            else
            {
                var segments = PathOnly(call.Path).Split('/');
                for (var i = 0; i < segments.Length; i++)
                {
                    var raw = Uri.UnescapeDataString(segments[i]);
                    if (segments[i].Length == 0 || !LooksLikeId(raw)) continue;
                    var resolved = Resolve(raw, $"stien, del {i}");
                    if (resolved != raw) segments[i] = resolved;
                }
                var query = new List<string>();
                foreach (var q in call.Query)
                {
                    if (q.Masked || SecretName.IsMatch(q.Name)) { notes.Add($"Steg {step.Number}: parameteren «{q.Name}» var skjult eller ser ut som en hemmelighet, og er tatt ut."); continue; }
                    var resolved = Resolve(q.Value, $"parameteren {q.Name}");
                    query.Add($"{Uri.EscapeDataString(q.Name)}={(resolved == q.Value ? Uri.EscapeDataString(q.Value) : resolved)}");
                }
                step.Path = string.Join('/', segments) + (query.Count > 0 ? "?" + string.Join('&', query) : "");
            }
        }

        // Checks, in a fixed order per step: status, GraphQL errors, the captures' lists and fields, same entity, then the response shape.
        foreach (var step in steps)
        {
            step.Checks.Add(new(new E2eCheck(E2eCheckKind.Status), true, "Kallet svarte 2xx da det ble lagret"));
            if (step.GraphQl) step.Checks.Add(new(new E2eCheck(E2eCheckKind.NoGraphQlErrors), true, "GraphQL-svaret hadde ingen feil da det ble lagret"));
            var covered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var capture in step.Captures)
            {
                var usedIn = string.Join(", ", steps.Where(s => s.Uses.Any(u => u.Expression == $"{{var:{capture.Name}}}")).Select(s => s.Number));
                if (ListPrefix(capture.Path) is { } list && covered.Add(list))
                    step.Checks.Add(new(new E2eCheck(E2eCheckKind.NotEmpty, list, Label: $"{list} har minst ett treff"), true, $"Variabelen {capture.Name} hentes fra første treff"));
                if (covered.Add(capture.Path))
                    step.Checks.Add(new(new E2eCheck(E2eCheckKind.NotEmpty, capture.Path, Label: $"{capture.Name} er fylt ut"), true, $"Brukes i steg {usedIn}"));
            }
            // Same entity: what this request used, then every input and earlier variable the flow knows («the same child»).
            var expressions = step.Uses.Select(u => (u.Value, u.Expression))
                .Concat(known.Where(k => k.Expression.StartsWith("{input:", StringComparison.Ordinal) ? k.From <= step.Number : k.From < step.Number).Select(k => (k.Value, k.Expression)))
                .DistinctBy(u => u.Expression).Select(u => new Use(u.Value, u.Expression, "")).ToList();
            foreach (var use in expressions)
            {
                var leaf = Best(step.Leaves.Where(l => l.Value == use.Value && !l.InLaterItem && !covered.Contains(l.Path)), use.Expression);
                if (leaf is null) continue;
                covered.Add(leaf.Path);
                var (label, reason) = SameEntity(use.Expression, leaf.Path, variableByValue.Values, inputs);
                step.Checks.Add(new(new E2eCheck(E2eCheckKind.EqualsValue, leaf.Path, use.Expression, label), true, reason));
            }
            var present = 0;
            foreach (var check in Shape(step, covered).Take(ShapeChecksMax))
                step.Checks.Add(check.Check.Kind == E2eCheckKind.Present ? check with { Enabled = present++ < ShapeChecksOn } : check);
        }

        var draftSteps = steps.Select(s => new HeadlessE2eDraftStep(s.Key,
            new E2eStep(s.Number, s.Call.Name, s.Call.ApiArea, s.GraphQl ? E2eStepKind.GraphQl : E2eStepKind.Rest, s.Call.Method.Trim().ToUpperInvariant(), s.Path,
                s.GraphQl ? s.Call.OperationName : null, s.GraphQl ? s.Call.Document : null, s.VariablesJson, [.. s.Captures], [], $"SavedCall:{s.Call.Id}"),
            [.. s.Checks], s.Call.Id, s.Call.SameRequestKey, Fingerprint(s.Call), s.Call.SavedAt)).ToList();

        // A step that still carries a token or an e-mail address (typed into a GraphQL document, say) is refused, not masked into the test.
        foreach (var step in draftSteps.ToList())
        {
            var texts = new[] { step.Step.Path, step.Step.Document, step.Step.VariablesJson }.OfType<string>();
            if (texts.Any(t => E2eMasking.Mask(t, null) != t))
            {
                draftSteps.Remove(step);
                refused.Add(new(step.SourceCallId!, step.Step.Name, "Kallet har et token eller en e-postadresse skrevet inn i spørringen; det tas aldri med i en test."));
            }
        }
        if (draftSteps.Count == 0) return new(null, refused, notes);

        var roles = calls.Where(c => refused.All(r => r.CallId != c.Id)).Select(c => c.Roles).ToList();
        var role = roles.Count == 0 ? "" : roles.Skip(1).Aggregate((IEnumerable<string>)roles[0], (a, b) => a.Intersect(b, StringComparer.Ordinal)).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
        if (role.Length == 0) notes.Add("Velg rollen testkontoen trenger i QA; kallene hadde ingen felles rolle.");

        var description = $"Laget fra {draftSteps.Count} lagrede kall (AQR › Real calls): {string.Join(", ", draftSteps.Select(s => s.Step.Name))}. "
            + "Beviser at kallene henger sammen ende til ende i QA som testkontoen. Utviklernes tester dekker hver tjeneste for seg; denne flyten beviser bare samspillet.";
        return new(new HeadlessE2eDraftFlow(flowId, name.Trim(), description, role, E2eClassification.ReadOnly, inputs, draftSteps), refused, notes.Distinct().ToList());
    }

    // ── Read-only, status and secrets ─────────────────────────────────────────────────────────────────────────────────────────

    public static bool IsGraphQl(HeadlessE2eRecordedCall call) => !string.Equals(call.OperationType, "None", StringComparison.OrdinalIgnoreCase) && call.OperationType.Length > 0;

    /// <summary>Why a saved call cannot be a step of a read-only flow, or null. The same rule as <see cref="E2eReadOnlyRule"/>.</summary>
    public static string? Refusal(HeadlessE2eRecordedCall call)
    {
        var method = call.Method.Trim().ToUpperInvariant();
        if (IsGraphQl(call))
        {
            if (call.OperationType.Equals("Mutation", StringComparison.OrdinalIgnoreCase) || call.OperationType.Equals("Subscription", StringComparison.OrdinalIgnoreCase))
                return $"GraphQL-{call.OperationType.ToLowerInvariant()} endrer data eller lytter etter endringer. Bare spørringer (query) kan være med i en testflyt som bare leser.";
            var step = new E2eStep(1, call.Name, call.ApiArea, E2eStepKind.GraphQl, method, call.Path, call.OperationName, call.Document, null, [], [], "");
            if (E2eReadOnlyRule.Violation(step) is { } violation) return violation.Replace("Steg 1", "Kallet", StringComparison.Ordinal);
            if (string.IsNullOrWhiteSpace(call.Document)) return "GraphQL-dokumentet ble ikke lagret med kallet (bare en hash), så BirkNext kan ikke sende det på nytt.";
            if (IsMaskedText(call.Document)) return "Spørringen har en skjult verdi (en hemmelighet) skrevet inn; den tas aldri med i en test. Bruk en GraphQL-variabel i appen, eller velg et annet kall.";
        }
        else if (method is not ("GET" or "HEAD"))
            return $"{method} endrer data. Bare GET (og GraphQL query) kan være med i en testflyt som bare leser.";
        if (call.StatusCode is < 200 or > 299) return $"Kallet svarte {call.StatusCode} da det ble lagret. Velg et kall som lyktes.";
        return null;
    }

    // ── The operation's fingerprint (for «Utdatert») ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The operation of a call without its values: method, path template, the names of its query parameters and the GraphQL document with
    /// comments, literals and spacing removed. A newer saved call of the same request with another fingerprint means the operation changed.
    /// </summary>
    public static string Fingerprint(HeadlessE2eRecordedCall call) =>
        HeadlessE2eLock.Hash(string.Join('\n', call.Method.Trim().ToUpperInvariant(), call.PathTemplate,
            string.Join(',', call.Query.Select(q => q.Name).Order(StringComparer.Ordinal)), NormalizeDocument(call.Document)));

    public static string NormalizeDocument(string? document)
    {
        if (string.IsNullOrWhiteSpace(document)) return "";
        var text = string.Join('\n', document.Replace("\r", "").Split('\n').Select(l => l.IndexOf('#') is var i and >= 0 ? l[..i] : l));
        text = Regex.Replace(text, "\"\"\"[\\s\\S]*?\"\"\"", "?");
        text = Regex.Replace(text, "\"(?:[^\"\\\\]|\\\\.)*\"", "?");
        text = Regex.Replace(text, @"([:=(\[,]\s*)-?\d+(?:\.\d+)?", "$1?");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return Regex.Replace(text, @"\s*([{}():,=!\[\]])\s*", "$1");
    }

    // ── Values ────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A value BirkNext hid when it captured the call («[REDACTED]», «•••••• secret»): never sent, never kept.</summary>
    public static bool IsMaskedText(string? v) => v is not null && (v.Contains("[REDACTED]", StringComparison.Ordinal) || v.Contains('\u2022'));

    private static bool Matchable(string v) =>
        v.Length >= 3 && v is not ("true" or "false" or "null") && !(v.All(char.IsAsciiDigit) && v.Length < 4);

    public static bool LooksLikeId(string v) =>
        GuidPattern.IsMatch(v) || BirkIdPattern.IsMatch(v) || NationalIdPattern.IsMatch(v) || v.Length >= 4 && v.All(char.IsAsciiDigit)
        || v.Length >= 16 && v.All(c => char.IsAsciiHexDigit(c) || c == '-');

    /// <summary>A value that may identify a person or a record and so is never written into a flow: an id, an e-mail address or a name-like text.</summary>
    public static bool MustBeBound(string v) =>
        IsMaskedText(v) || GuidPattern.IsMatch(v) || BirkIdPattern.IsMatch(v) || NationalIdPattern.IsMatch(v) || EmailPattern.IsMatch(v)
        || v.Trim().Contains(' ') && v.Any(char.IsLetter);

    private static HeadlessE2eTestDataCandidate? BestCandidate(IReadOnlyList<HeadlessE2eTestDataCandidate> data, string value, Dictionary<string, string> rowPrefix)
    {
        var matches = data.Where(c => string.Equals(c.Value.Trim(), value.Trim(), BirkIdPattern.IsMatch(value) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)).ToList();
        // Only identifying values are bound (ids, BirkIds, e-mail and name-like texts); page sizes, flags and enum words stay as they are.
        if (!Matchable(value) || !(LooksLikeId(value) || MustBeBound(value)) || matches.Count == 0) return null;
        return matches.FirstOrDefault(c => rowPrefix.ContainsKey(c.Group)) ?? matches[0];
    }

    private static string InputKey(HeadlessE2eTestDataCandidate c, Dictionary<string, string> rowPrefix)
    {
        if (!rowPrefix.TryGetValue(c.Group, out var prefix))
        {
            var basis = c.ChildRow ? "child" : Regex.Replace(c.Group.Split('/')[0], "[^A-Za-z0-9]+", "").ToLowerInvariant() is { Length: > 0 } a ? a : "data";
            prefix = basis;
            for (var n = 2; rowPrefix.ContainsValue(prefix); n++) prefix = basis + n.ToString(CultureInfo.InvariantCulture);
            rowPrefix[c.Group] = prefix;
        }
        var field = Regex.Replace(c.Field, "[^A-Za-z0-9_]+", "");
        return $"{prefix}.{(field.Length > 0 ? field : "verdi")}";
    }

    private static string VariableName(Leaf leaf, IEnumerable<string> taken)
    {
        var parts = Regex.Replace(leaf.Path, @"\[\d+\]", "").Split('.', StringSplitOptions.RemoveEmptyEntries);
        var key = parts.LastOrDefault() ?? "verdi";
        var name = key.Equals("id", StringComparison.OrdinalIgnoreCase) && parts.Length >= 2 ? parts[^2] + "Id" : key;
        name = Regex.Replace(name, "[^A-Za-z0-9_]", "");
        if (name.Length == 0 || char.IsDigit(name[0])) name = "verdi" + name;
        var set = taken.ToHashSet(StringComparer.Ordinal);
        var result = name;
        for (var n = 2; set.Contains(result); n++) result = name + n.ToString(CultureInfo.InvariantCulture);
        return result;
    }

    /// <summary>The leaf to capture or compare: an «…id» key first (or the key named like the expression), then the shortest path.</summary>
    private static Leaf? Best(IEnumerable<Leaf> leaves, string? expression)
    {
        var wanted = expression is null ? null : Regex.Match(expression, @":(?<n>[^}]+)\}").Groups["n"].Value.Split('.').Last();
        return leaves
            .OrderByDescending(l => wanted is not null && l.Key.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(l => l.Key.EndsWith("id", StringComparison.OrdinalIgnoreCase))
            .ThenBy(l => l.Path.Length).ThenBy(l => l.Path, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static (string Label, string Reason) SameEntity(string expression, string path, IEnumerable<(string Name, int Step)> variables, IReadOnlyList<E2eInput> inputs)
    {
        var name = Regex.Match(expression, @":(?<n>[^}]+)\}").Groups["n"].Value;
        if (expression.StartsWith("{var:", StringComparison.Ordinal))
        {
            var step = variables.FirstOrDefault(v => v.Name == name).Step;
            return ($"samme {name} som i steg {step}", $"Svaret viser til det samme som variabelen {name} fra steg {step}");
        }
        var description = inputs.FirstOrDefault(i => i.Key == name)?.Description ?? name;
        return ($"{path} er {name} fra Test Data", $"Svaret gjelder {description} fra Test Data");
    }

    // ── JSON ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static JsonNode? ParseJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    private static void Leaves(JsonNode? node, string path, bool laterItem, List<Leaf> into)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (key, child) in o)
                    if (KeyName.IsMatch(key)) Leaves(child, path.Length == 0 ? key : $"{path}.{key}", laterItem, into);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) Leaves(a[i], $"{path}[{i}]", laterItem || i > 0, into);
                break;
            case JsonValue v when E2eJsonPath.Scalar(v) is { } text:
                into.Add(new Leaf(path, text, Regex.Replace(path, @"\[\d+\]$", "").Split('.').Last(), laterItem));
                break;
        }
    }

    private static JsonNode Replace(JsonNode node, string where, Func<string, string, string> resolve)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                    if (o[key] is { } child) o[key] = Replace(child.DeepClone(), $"{where}.{key}", resolve);
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) if (a[i] is { } item) a[i] = Replace(item.DeepClone(), $"{where}[{i}]", resolve);
                return a;
            case JsonValue v when v.GetValueKind() is JsonValueKind.String or JsonValueKind.Number:
                var text = E2eJsonPath.Scalar(v)!;
                var resolved = resolve(text, where);
                return resolved == text ? v.DeepClone() : JsonValue.Create(resolved)!;
            default:
                return node.DeepClone();
        }
    }

    private static string? ListPrefix(string path)
    {
        var i = path.IndexOf("[0]", StringComparison.Ordinal);
        return i > 0 ? path[..i] : null;
    }

    /// <summary>Required fields from the response shape: lists are lists, scalar fields that had a value are there. Never their values.</summary>
    private static IEnumerable<HeadlessE2eDraftCheck> Shape(Draft step, HashSet<string> covered)
    {
        var roots = new List<(string Path, JsonNode? Node)>();
        if (step.GraphQl)
        {
            if ((step.Response as JsonObject)?["data"] is JsonObject data)
                foreach (var (key, child) in data) if (KeyName.IsMatch(key)) roots.Add(($"data.{key}", child));
        }
        else if (step.Response is not null) roots.Add(("", step.Response));

        foreach (var (path, node) in roots)
        {
            if (node is JsonArray)
            {
                if (covered.Add(path)) yield return new(new E2eCheck(E2eCheckKind.IsArray, path, Label: path.Length == 0 ? "svaret er en liste" : null), true, "Svaret var en liste");
                continue;
            }
            if (node is not JsonObject obj) continue;
            foreach (var (key, child) in obj)
            {
                if (!KeyName.IsMatch(key)) continue;
                var field = path.Length == 0 ? key : $"{path}.{key}";
                if (covered.Contains(field)) continue;
                if (child is JsonArray)
                {
                    covered.Add(field);
                    yield return new(new E2eCheck(E2eCheckKind.IsArray, field), true, "Feltet var en liste");
                }
                else if (child is JsonValue v && E2eJsonPath.Scalar(v) is { } text && text != "null")
                {
                    covered.Add(field);
                    yield return new(new E2eCheck(E2eCheckKind.Present, field), true, "Feltet hadde en verdi da kallet ble lagret (bare at det finnes, sjekkes)");
                }
            }
        }
    }

    private static string PathOnly(string path) => path.Split('?', '#')[0];
}
