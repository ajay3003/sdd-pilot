using System.Text.Json.Serialization;

namespace BirkNext.ExecutionEvidence;

/// <summary>
/// 2026-12-11 (user: «We need all areas...connected kind...also add areas that are not supported, user should get message not supported»): how an
/// API area of an application is signed in. Person = the tester's sign-in (the attended/unattended switch); ClientCredentials / ApiKey = an
/// application's own key (an API credential); None = the area needs no sign-in.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiAreaSignIn { Person, ClientCredentials, ApiKey, None }

/// <summary>
/// One API area of a Target Environment (a path prefix such as /api/skole/v1/utdanning): who may call it, with which kind of sign-in, and whether
/// BirkNext can test it. Seeded from the application's source (<see cref="SeedKey"/>), or added by a person (SeedKey null). Never holds a secret.
/// </summary>
public sealed record ApiAreaDefinition
{
    public string Area { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>The service that answers («SkoleService»).</summary>
    public string? Service { get; init; }
    public ApiAreaSignIn SignIn { get; init; }
    /// <summary>The app role the caller needs («Utdanning.Write»); null = none.</summary>
    public string? Role { get; init; }
    /// <summary>For an API key: the header it is sent in («X-Api-Key»).</summary>
    public string? Header { get; init; }
    /// <summary>For client credentials: the token endpoint (no secret) BirkNext fills in when a credential is added.</summary>
    public string? TokenUrl { get; init; }
    /// <summary>For client credentials: the scope, or a hint with «&lt;…&gt;» where IT gives the value.</summary>
    public string? Scope { get; init; }
    public bool Supported { get; init; } = true;
    /// <summary>Why BirkNext cannot test the area, in plain words (shown on every run that calls it).</summary>
    public string? NotSupportedReason { get; init; }
    /// <summary>What a tester should know («Not routed by the M2LB gateway …»).</summary>
    public string? Note { get; init; }
    /// <summary>2026-12-13: the application's page that calls this area for a person's sign-in («/person»); null = not known. Used by Sign-in per API
    /// before the dedicated browser has called the API.</summary>
    public string? Page { get; init; }
    /// <summary>2026-12-13: the operation a tester's plain action on <see cref="Page"/> makes the application call («SearchBarn»); null = not known.</summary>
    public string? Operation { get; init; }
    /// <summary>The seed that added it (null = added by a person).</summary>
    public string? SeedKey { get; init; }
    /// <summary>A person changed a seeded area (Reset to default puts BirkNext's values back).</summary>
    public bool Edited { get; init; }
}

/// <summary>An API area with its state in one environment: «Uses your sign-in», «Ready», «Needs an API credential», «Not supported», «No sign-in needed».</summary>
public sealed record ApiAreaStatus(ApiAreaDefinition Definition, ApiAreaState State, string Message, ApiServiceCredentialView? Credential);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiAreaState { UsesYourSignIn, Ready, NeedsCredential, NotSupported, NoSignIn }

/// <summary>The rules every caller shares: which area a path is in, and what a run says about it.</summary>
public static class ApiAreaRules
{
    /// <summary>Whether <paramref name="path"/> is in <paramref name="area"/> (the area itself or below it; segment boundary, case-insensitive).</summary>
    public static bool InArea(string area, string path)
    {
        area = area.TrimEnd('/');
        path = path.TrimEnd('/');
        return path.Equals(area, StringComparison.OrdinalIgnoreCase) || path.StartsWith(area + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The most specific area that contains <paramref name="path"/> (longest prefix); null = none.</summary>
    public static ApiAreaDefinition? Match(IEnumerable<ApiAreaDefinition> areas, string path) =>
        areas.Where(a => a.Area.Length > 0 && InArea(a.Area, path)).OrderByDescending(a => a.Area.TrimEnd('/').Length).FirstOrDefault();

    public static string KindText(ApiAreaSignIn kind) => kind switch
    {
        ApiAreaSignIn.Person => "Your sign-in",
        ApiAreaSignIn.ClientCredentials => "Client credentials",
        ApiAreaSignIn.ApiKey => "API key",
        _ => "No sign-in",
    };

    /// <summary>In plain words, for a tooltip: what the kind means.</summary>
    public static string KindTip(ApiAreaSignIn kind) => kind switch
    {
        ApiAreaSignIn.Person => "A person signs in. BirkNext uses your sign-in: the Attended session or the Unattended login, as switched above.",
        ApiAreaSignIn.ClientCredentials => "Only an application may call it. BirkNext calls it as the application, with a key from IT (client id and secret).",
        ApiAreaSignIn.ApiKey => "Only a caller with the shared key may call it. BirkNext sends the key in a header.",
        _ => "Anyone may call it; no sign-in is sent.",
    };

    public static string NotSupportedMessage(ApiAreaDefinition area) =>
        $"Not supported: {area.Name} ({area.Area}). {area.NotSupportedReason ?? "BirkNext cannot test this API area."}".TrimEnd();

    public static string NeedsCredentialMessage(ApiAreaDefinition area) =>
        $"{area.Name} ({area.Area}) only answers an application{(area.Role is { } role ? $" with the app role {role}" : "")}. Add an API credential for {area.Area} " +
        "in Target Environments → Authentication → API credentials (from IT), then run again. Your own sign-in would get 403 here; to show exactly that, set «Pålogging for kallet» to Egen.";
}
