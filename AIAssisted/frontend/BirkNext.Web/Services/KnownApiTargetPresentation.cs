using BirkNext.RuntimeAuthentication;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14 (known gaps: one-click «Add as target»): the AQR «Known APIs» rows and what adding one does. Adding saves the API into the Target
/// Environment's own API fields — the same fields the Target Environments editor sets by hand (API base URL, or GraphQL endpoint for a GraphQL API)
/// and the host into the allowed hosts — after the tester said yes in the kit confirm dialog. Pure: the page asks and saves.
/// </summary>
public static class KnownApiTargetPresentation
{
    public const string ActionLabel = "Add as target";

    public static bool IsGraphQl(KnownApiTarget api) =>
        Uri.TryCreate(api.Url, UriKind.Absolute, out var u) && u.AbsolutePath.TrimEnd('/').EndsWith("/graphql", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Target Environment field the API is saved in («API base URL» / «GraphQL endpoint»).</summary>
    public static string Field(KnownApiTarget api) => IsGraphQl(api) ? "GraphQL endpoint" : "API base URL";

    /// <summary>The value the field has now (null = empty).</summary>
    public static string? Current(FrontendAnalysisProfile profile, KnownApiTarget api) =>
        Blank(IsGraphQl(api) ? profile.GraphQlEndpoint : profile.RestBaseUrl);

    /// <summary>Why «Add as target» cannot run (null = it can).</summary>
    public static string? DisabledReason(FrontendAnalysisProfile? profile, KnownApiTarget api, bool canSave)
    {
        if (!canSave) return "Target Environments cannot be changed from this page. Add it in Target Environments.";
        if (profile is null) return "No Target Environment is selected.";
        return string.Equals(Current(profile, api)?.TrimEnd('/'), api.Url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
            ? $"{profile.Name} already uses this address as its {Field(api)}." : null;
    }

    public static IReadOnlyList<ApiSignInListRow> Rows(IReadOnlyList<KnownApiTarget> apis, FrontendAnalysisProfile? profile, bool canSave) =>
        [.. apis.Select(a => new ApiSignInListRow(a.Url, a.Name, "Not a target yet", UiColor.Neutral)
        {
            Path = a.Url, Note = $"Known from {a.Origin}.", ActionLabel = ActionLabel,
            ActionTooltip = $"Asks first, then saves {a.Url} as the {Field(a)} of {profile?.Name ?? "the Target Environment"} — the same as setting it in Target Environments.",
            ActionDisabledReason = DisabledReason(profile, a, canSave),
        })];

    public static (string Title, string Message) Confirm(FrontendAnalysisProfile profile, KnownApiTarget api) =>
        ($"Add {api.Name} as an API target?",
         $"Set the {Field(api)} of «{profile.Name}» to {api.Url}?{(Current(profile, api) is { } now ? $" It is {now} now." : "")} BirkNext knows this API from {api.Origin}; that does not prove it answers.");

    /// <summary>Writes the API into the profile's field and allows its host, exactly as the Target Environments editor does. Returns the field.</summary>
    public static string Apply(FrontendAnalysisProfile profile, KnownApiTarget api)
    {
        var host = Uri.TryCreate(api.Url, UriKind.Absolute, out var u) ? u.Host : null;
        if (IsGraphQl(api))
        {
            profile.GraphQlEndpoint = api.Url;
            if (!profile.AllowedGraphQlEndpoints.Contains(api.Url, StringComparer.OrdinalIgnoreCase)) profile.AllowedGraphQlEndpoints.Add(api.Url);
        }
        else
        {
            profile.RestBaseUrl = api.Url;
            if (host is not null && !profile.AllowedRestHosts.Contains(host, StringComparer.OrdinalIgnoreCase)) profile.AllowedRestHosts.Add(host);
        }
        return Field(api);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
