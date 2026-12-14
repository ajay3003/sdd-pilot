using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// The test data file <c>testdata/qa.json</c> (design D13): the environments a run may target and the named inputs, exported from BirkNext's
/// Test Data. It never holds a password or a token.
/// </summary>
public sealed record E2eTestDataFile
{
    public string GeneratedBy { get; init; } = "";
    public SortedDictionary<string, E2eEnvironmentEntry> Environments { get; init; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, E2eInputValue> Inputs { get; init; } = new(StringComparer.Ordinal);
    /// <summary>Integration flows only: Altinn TT02 and the apps a Start step may submit to (BirkNext's approved apps). Null for read flows.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public E2eAltinnTarget? Altinn { get; init; }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static E2eTestDataFile Parse(string json) =>
        JsonSerializer.Deserialize<E2eTestDataFile>(json, Json) ?? throw new InvalidDataException("testdata/qa.json er tom.");

    public static E2eTestDataFile Load(string path) => Parse(File.ReadAllText(path));

    public E2eTarget? Target(string key) =>
        Environments.TryGetValue(key, out var e) ? new E2eTarget(e.Name, e.Type, e.FrontendUrl, e.ApiBaseUrl, e.TestAccount) : null;
}

public sealed record E2eEnvironmentEntry(string Name, string Type, string FrontendUrl, string ApiBaseUrl, string TestAccount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SortedDictionary<string, E2eIdentityEntry>? Identities = null);

/// <summary>
/// One input value and where BirkNext took it from («Test Data qa-testbarn › anand-ordinaert › birkId»). Integration flows: a synthetic child
/// marked for integration flows in Test Data has <see cref="IntegrationFlows"/> set, its alias as <see cref="Value"/>, and the name of the
/// environment variable that holds its identifier (<see cref="IdentifierVariable"/>, from the variable group): the identifier itself is never in
/// the file. Both are left out of the file when not set, so read flows' test data is unchanged.
/// </summary>
public sealed record E2eInputValue(
    string Value,
    string Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IntegrationFlows = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IdentifierVariable = null);

/// <summary>Values the steps use: the inputs from the test data file and the variables captured so far.</summary>
public sealed class E2eValues(IReadOnlyDictionary<string, E2eInputValue> inputs)
{
    private static readonly Regex Expression = new(@"\{(?<kind>input|var):(?<name>[A-Za-z0-9_.\-]+)\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly Dictionary<string, string> _variables = new(StringComparer.Ordinal);

    public void Set(string name, string value) => _variables[name] = value;

    /// <summary>The value of «{input:x}» or «{var:x}»; throws <see cref="E2eValueMissingException"/> naming the key when it is not there.</summary>
    public string Resolve(string kind, string name)
    {
        if (kind == "input")
            return inputs.TryGetValue(name, out var v) ? v.Value : throw new E2eValueMissingException($"Testdata mangler nøkkelen «{name}» i testdata/qa.json.");
        return _variables.TryGetValue(name, out var value) ? value : throw new E2eValueMissingException($"Variabelen «{name}» er ikke hentet fra et tidligere steg.");
    }

    /// <summary>A text with every expression replaced (REST paths). Values are URL-escaped.</summary>
    public string Text(string template) =>
        Expression.Replace(template, m => Uri.EscapeDataString(Resolve(m.Groups["kind"].Value, m.Groups["name"].Value)));

    /// <summary>An expected value: a single expression is resolved, anything else is a literal.</summary>
    public string Expected(string expected) =>
        Expression.Match(expected) is { Success: true } m && m.Length == expected.Length ? Resolve(m.Groups["kind"].Value, m.Groups["name"].Value) : expected;

    /// <summary>GraphQL variables: every JSON string that is exactly one expression is replaced by its value.</summary>
    public JsonNode? Json(string? variablesJson)
    {
        if (string.IsNullOrWhiteSpace(variablesJson)) return null;
        var node = JsonNode.Parse(variablesJson);
        return node is null ? null : Replace(node);
    }

    private JsonNode Replace(JsonNode node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                    if (o[key] is { } child) o[key] = Replace(child.DeepClone());
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) if (a[i] is { } item) a[i] = Replace(item.DeepClone());
                return a;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is var s && Expression.Match(s) is { Success: true } m && m.Length == s.Length:
                return JsonValue.Create(Resolve(m.Groups["kind"].Value, m.Groups["name"].Value))!;
            default:
                return node;
        }
    }

    /// <summary>The expression names a step uses (for validation in BirkNext and the generator).</summary>
    public static IEnumerable<(string Kind, string Name)> Expressions(string? text) =>
        string.IsNullOrEmpty(text) ? [] : Expression.Matches(text).Select(m => (m.Groups["kind"].Value, m.Groups["name"].Value));
}

public sealed class E2eValueMissingException(string message) : Exception(message);

/// <summary>A small dotted path over a JSON answer: <c>data.searchBarn.results[0].barnRegistreringId</c>.</summary>
public static class E2eJsonPath
{
    private static readonly Regex Segment = new(@"^(?<name>[^\[\]]*)(\[(?<index>\d+)\])*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static JsonNode? Select(JsonNode? root, string path)
    {
        var current = root;
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Segment.Match(part);
            if (!m.Success) return null;
            var name = m.Groups["name"].Value;
            if (name.Length > 0) current = current is JsonObject o && o.TryGetPropertyValue(name, out var child) ? child : null;
            foreach (Capture index in m.Groups["index"].Captures)
                current = current is JsonArray a && int.Parse(index.Value, CultureInfo.InvariantCulture) is var i && i < a.Count ? a[i] : null;
            if (current is null) return null;
        }
        return current;
    }

    /// <summary>A scalar as text (strings without quotes); null for null, objects and arrays.</summary>
    public static string? Scalar(JsonNode? node) => node is JsonValue v
        ? v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.ToJsonString(),
            _ => null,
        }
        : null;
}
