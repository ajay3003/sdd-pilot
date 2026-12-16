namespace BirkNext.Web.Services;

/// <summary>A test pack's own tab in Integration Quality Review: its key (?view=), label, tooltip, older names, the extension route that says
/// whether the pack applies to the project, and the component that renders it. Packs register here; the generic review page and its
/// presentation only read the registrations and never name a pack (2026-12-11).</summary>
public sealed record IntegrationReviewPackTab(string Key, string Label, string Tip, IReadOnlyList<string> Aliases, string ExtensionRoute, Type Component);

public static class IntegrationReviewPackTabs
{
    /// <summary>The Skolenærvær pack (the former Skolenærvær Testing page; Norwegian inside the English frame).</summary>
    public static readonly IntegrationReviewPackTab Skolenaervaer = new("skolenaervaer", "Skolenærvær",
        "The Skolenærvær test pack: dry run, Rapportmottak, Utdanningsdata, period lock, verification and one history.",
        ["skolenærvær"], ProjectExtensionState.SkolenaervaerRoute, typeof(BirkNext.Web.Components.SkoleNaervaerPack));

    /// <summary>Every registered pack tab, in display order (after the review's own views).</summary>
    public static readonly IReadOnlyList<IntegrationReviewPackTab> All = [Skolenaervaer];

    /// <summary>The pack tab a requested ?view= names (its key or an older name), or null.</summary>
    public static IntegrationReviewPackTab? Find(string? view) => view is null ? null
        : All.FirstOrDefault(tab => string.Equals(tab.Key, view, StringComparison.OrdinalIgnoreCase) || tab.Aliases.Contains(view, StringComparer.OrdinalIgnoreCase));

    /// <summary>Whether a requested view resolves to a registered pack-specific tab.</summary>
    public static bool IsPackView(string? view) => Find(view) is not null;
}
