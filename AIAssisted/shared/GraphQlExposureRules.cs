using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BirkNext.ApiReview;

namespace BirkNext.RuntimeSecurity;

/// <summary>2026-12-09 (US 52854): where a GraphQL service's developer tools — introspection, the Nitro browser IDE and schema (SDL) download —
/// may be on. «Local only» is M2LB's rule; «Not specified» only observes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlDeveloperToolsExpectation { NotSpecified, LocalOnly, Allowed }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlExposureFeature { Nitro, SchemaDownload }

/// <summary>What one read-only GET showed: the tool itself, an answer that is not the tool, a refusal for lack of access (which proves nothing
/// about the tool), something unrecognisable, or no answer.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlExposureObservation { Shown, NotShown, RefusedWithoutAccess, Unclear, NotReached }

/// <summary>
/// Deterministic rules for the runtime GraphQL exposure checks of API Quality Review (2026-12-09, US 52854). Only markers are derived from a
/// response body (never the body itself): «nitro-html» for the Nitro / Banana Cake Pop page, «sdl-text» for a schema in SDL. A 401/403 is never read
/// as «off»: only a signed-in call that is not shown the tool proves it is off, and an anonymous «not found» says the route does not serve it.
/// </summary>
public static partial class GraphQlExposureRules
{
    public const string NitroMarker = "nitro-html", SdlMarker = "sdl-text";
    public const string NitroCheckId = "gql-nitro", SchemaCheckId = "gql-sdl";

    [GeneratedRegex(@"<html[\s>].*?(nitro|banana\s*cake\s*pop|chillicream)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex NitroPage();

    [GeneratedRegex(@"^\s*(schema\s*\{|type\s+(Query|Mutation|Subscription)\b|directive\s+@|scalar\s+\w+|""""""|interface\s+\w+|input\s+\w+\s*\{)", RegexOptions.Multiline)]
    private static partial Regex SdlText();

    /// <summary>The markers a response body carries (nothing else of the body is kept).</summary>
    public static List<string> Markers(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var sample = text.Length > 200_000 ? text[..200_000] : text;
        var markers = new List<string>();
        if (NitroPage().IsMatch(sample)) markers.Add(NitroMarker);
        var trimmed = sample.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('[') && !trimmed.StartsWith('<') && SdlText().IsMatch(sample)) markers.Add(SdlMarker);
        return markers;
    }

    /// <summary>The schema download addresses Hot Chocolate serves: <c>?sdl</c> on the endpoint and <c>/schema.graphql</c> under it.</summary>
    public static IReadOnlyList<string> SchemaUrls(string endpoint)
    {
        var bare = endpoint.Split('?')[0].TrimEnd('/');
        return [$"{bare}?sdl", $"{bare}/schema.graphql"];
    }

    public static bool IsLocal(string? environmentType) => string.Equals(environmentType?.Trim(), "Local", StringComparison.OrdinalIgnoreCase);

    public static string Label(GraphQlExposureFeature feature) => feature == GraphQlExposureFeature.Nitro ? "Nitro (GraphQL browser IDE)" : "Schema download (SDL)";

    public static GraphQlExposureObservation Classify(GraphQlExposureFeature feature, int? status, string? contentType, IReadOnlyCollection<string> markers)
    {
        if (status is null or 0) return GraphQlExposureObservation.NotReached;
        if (status is 401 or 403) return GraphQlExposureObservation.RefusedWithoutAccess;
        if (status is < 200 or >= 300) return GraphQlExposureObservation.NotShown;
        if (markers.Contains(feature == GraphQlExposureFeature.Nitro ? NitroMarker : SdlMarker)) return GraphQlExposureObservation.Shown;
        var type = contentType?.ToLowerInvariant() ?? "";
        return type.Contains("json") ? GraphQlExposureObservation.NotShown : GraphQlExposureObservation.Unclear;
    }

    /// <summary>The check result for one feature, from what was seen (the strongest observation of its addresses), how it was asked, the
    /// expectation and the environment type. Never a pass from a refusal.</summary>
    public static (ApiReviewCheckResult Result, string Detail) Assess(GraphQlExposureFeature feature, GraphQlExposureObservation observed, bool authenticated,
        GraphQlDeveloperToolsExpectation expectation, string? environmentType, string evidence)
    {
        var what = Label(feature);
        var env = string.IsNullOrWhiteSpace(environmentType) ? "this environment" : environmentType;
        var allowedHere = expectation == GraphQlDeveloperToolsExpectation.Allowed || expectation == GraphQlDeveloperToolsExpectation.LocalOnly && IsLocal(environmentType);
        var how = authenticated ? "a signed-in call" : "an anonymous call";
        return observed switch
        {
            GraphQlExposureObservation.NotReached => (ApiReviewCheckResult.NotTested, $"Not tested: {evidence}"),
            GraphQlExposureObservation.Shown when allowedHere => (ApiReviewCheckResult.Pass, $"{what} is shown ({evidence}); allowed in {env}."),
            GraphQlExposureObservation.Shown when expectation == GraphQlDeveloperToolsExpectation.LocalOnly =>
                (ApiReviewCheckResult.Fail, $"{what} is shown in {env} ({evidence}), but it should only be on in Local."),
            GraphQlExposureObservation.Shown => (ApiReviewCheckResult.Warning,
                $"{what} is shown ({evidence}). No expectation is set: choose «Local only» or «Allowed» under Target Environment → API review settings → GraphQL developer tools."),
            GraphQlExposureObservation.RefusedWithoutAccess when authenticated => (ApiReviewCheckResult.NotTested,
                $"Not tested: the signed-in call was refused ({evidence}), so it does not show whether {what} is off. Check the identity's access."),
            GraphQlExposureObservation.RefusedWithoutAccess => (ApiReviewCheckResult.NotTested,
                $"Not tested: refused without access ({evidence}). A refusal does not show whether {what} is off — run the review with a signed-in identity (Local HTTPS proxy)."),
            GraphQlExposureObservation.Unclear => (ApiReviewCheckResult.ManualReview, $"The answer ({evidence}) is not recognisable as {what} nor as a refusal: check it by hand."),
            _ when allowedHere => (ApiReviewCheckResult.Pass, $"{what} is not shown ({evidence}, {how}); it would be allowed in {env}."),
            _ => (ApiReviewCheckResult.Pass, $"{what} is not shown in {env} ({evidence}, checked with {how})."),
        };
    }

    /// <summary>The strongest of several observations (one feature, several addresses): shown beats unclear beats refused beats not shown.</summary>
    public static GraphQlExposureObservation Strongest(IEnumerable<GraphQlExposureObservation> observations)
    {
        var list = observations.ToList();
        foreach (var o in new[] { GraphQlExposureObservation.Shown, GraphQlExposureObservation.Unclear, GraphQlExposureObservation.RefusedWithoutAccess, GraphQlExposureObservation.NotShown })
            if (list.Contains(o)) return o;
        return GraphQlExposureObservation.NotReached;
    }
}

// ── Source check (2026-12-09, US 52854 step 3): what the imported source says, per GraphQL module ──────────────────────────────────────────

/// <summary>Where the source turns a GraphQL developer tool on. RestrictedToLocal and AlwaysOff are what «Local only» asks for; Development and
/// OnOutsideLocal are issues; Unclear needs a person; NotFound = the source does not restrict it explicitly (only a runtime check says on/off).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlSourceRestriction { RestrictedToLocal, AlwaysOff, Development, OnOutsideLocal, Unclear, NotFound }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlSourceTool { Nitro, Introspection, SchemaDownload }

/// <summary>One tool's setting in one module: what decides it (the environment check), where (file:line), and — when the setting takes a flag —
/// the call that sets the flag.</summary>
public sealed record GraphQlSourceSetting
{
    public GraphQlSourceTool Tool { get; init; }
    public GraphQlSourceRestriction Restriction { get; init; } = GraphQlSourceRestriction.NotFound;
    /// <summary>IsLocal, IsDevelopment, IsProduction, a constant, or null.</summary>
    public string? EnvironmentCheck { get; init; }
    public string? File { get; init; }
    public int? Line { get; init; }
    public string? Expression { get; init; }
    /// <summary>"Program.cs:46 AddPersonGraphQL(allowIntrospection: …)" when the value comes from a flag.</summary>
    public string? SetAt { get; init; }
}

public sealed record GraphQlSourceModule
{
    public string Module { get; init; } = "";
    public string EndpointFile { get; init; } = "";
    public int EndpointLine { get; init; }
    public List<GraphQlSourceSetting> Settings { get; init; } = [];
    public GraphQlSourceSetting Setting(GraphQlSourceTool tool) => Settings.FirstOrDefault(s => s.Tool == tool) ?? new() { Tool = tool };
}

/// <summary>The GraphQL exposure source check of ONE import, captured while the archive was in memory (facts with file:line, no source text).</summary>
public sealed record GraphQlExposureSourceResult
{
    public string ImportId { get; init; } = "";
    public string ArchiveName { get; init; } = "";
    public DateTimeOffset CapturedAt { get; init; }
    public int AnalyzerVersion { get; init; } = 1;
    public List<GraphQlSourceModule> Modules { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
}

/// <summary>What the API returns for a project: the checks of the asked imports, and the testplan whose cases these answer.</summary>
public sealed record GraphQlExposureSourceView
{
    public List<GraphQlExposureSourceResult> Results { get; init; } = [];
    /// <summary>The seeded testplan these checks answer (its key) and the modules it names (a module it names but the source lacks is said).</summary>
    public string PlanKey { get; init; } = "";
    public List<string> ExpectedModules { get; init; } = [];
}

public static class GraphQlSourceText
{
    /// <summary>Norwegian (Technical Testing).</summary>
    public static string Label(GraphQlSourceRestriction r) => r switch
    {
        GraphQlSourceRestriction.RestrictedToLocal => "Bare i Local",
        GraphQlSourceRestriction.AlwaysOff => "Slått av",
        GraphQlSourceRestriction.Development => "På i Development – det delte Dev-miljøet får det også",
        GraphQlSourceRestriction.OnOutsideLocal => "På også utenfor Local",
        GraphQlSourceRestriction.Unclear => "Kan ikke tolkes – sjekk koden",
        _ => "Ikke eksplisitt begrenset i kildekoden",
    };

    public static string Tone(GraphQlSourceRestriction r) => r switch
    {
        GraphQlSourceRestriction.RestrictedToLocal or GraphQlSourceRestriction.AlwaysOff => "ok",
        GraphQlSourceRestriction.Unclear => "muted",
        _ => "warn",
    };

    public static string Tool(GraphQlSourceTool t) => t switch
    {
        GraphQlSourceTool.Nitro => "Nitro",
        GraphQlSourceTool.Introspection => "Introspeksjon",
        _ => "Skjemanedlasting (SDL)",
    };

    /// <summary>The seeded testplan case each tool answers.</summary>
    public static string CaseId(GraphQlSourceTool t) => t switch { GraphQlSourceTool.Nitro => "GQX-01", GraphQlSourceTool.Introspection => "GQX-02", _ => "GQX-03" };

    public const string PlanKey = "m2lb-graphql-eksponering";
}
