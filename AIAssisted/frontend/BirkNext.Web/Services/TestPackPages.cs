namespace BirkNext.Web.Services;

/// <summary>
/// Test-pack page registration: pack id → where it is hosted (2026-12-11: the Skolenærvær pack is a tab of Integration Quality Review). Registration metadata only (one entry per pack with a page of its own);
/// shared components never branch on a pack id. A pack without an entry is still listed and reviewable in Integration Quality Review.
/// </summary>
public static class TestPackPages
{
    public static readonly IReadOnlyDictionary<string, string> Registered = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["skolenaervaer"] = ProjectExtensionState.SkolenaervaerRoute,
    };
}
