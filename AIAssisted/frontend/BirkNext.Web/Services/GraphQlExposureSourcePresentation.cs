using BirkNext.RuntimeSecurity;
using BirkNext.TestPlanning;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>2026-12-09 (US 52854 step 3): the GraphQL source check on Technical Testing → Testplaner (Norwegian). What the imported source says per
/// module, a module the seeded testplan names but the source lacks, the testplan case each tool answers, and what changed since the import before.</summary>
public static class GraphQlExposureSourcePresentation
{
    public static UiColor Color(GraphQlSourceRestriction r) => GraphQlSourceText.Tone(r) switch
    {
        "ok" => UiColor.Success,
        "warn" => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    /// <summary>«Program.cs:80» (file name and line), or null.</summary>
    public static string? Where(GraphQlSourceSetting s) => s.File is { Length: > 0 } f ? $"{f.Replace('\\', '/').Split('/')[^1]}:{s.Line}" : null;

    /// <summary>The module names of the testplan's source markers the import has no GraphQL module for («PersonService» → no module containing it).</summary>
    public static List<string> Missing(GraphQlExposureSourceView view) =>
        view.Results.FirstOrDefault() is not { } current ? []
        : [.. view.ExpectedModules.Where(marker => !current.Modules.Any(m => m.Module.Contains(marker, StringComparison.OrdinalIgnoreCase)))];

    /// <summary>The seeded GraphQL testplan (active) of the project, or null.</summary>
    public static TestPlanDraftSummary? Plan(IEnumerable<TestPlanDraftSummary> drafts, string planKey) =>
        drafts.FirstOrDefault(d => d.Lifecycle == TestPlanLifecycle.Active && string.Equals(d.SeedKey, planKey, StringComparison.Ordinal));

    public static string CaseHref(TestPlanDraftSummary plan, GraphQlSourceTool tool) =>
        $"{TestingWorkspaceRoutes.Plan(TestPlanKinds.InTechnicalTesting(plan.Kind))}?draft={plan.Id}&case={Uri.EscapeDataString(GraphQlSourceText.CaseId(tool))}";

    /// <summary>What changed per module and tool since the import before (empty = nothing changed, or no import before).</summary>
    public static List<string> Changes(GraphQlExposureSourceView view)
    {
        if (view.Results is not [var current, var previous, ..]) return [];
        var changes = new List<string>();
        foreach (var m in current.Modules)
        {
            if (previous.Modules.FirstOrDefault(p => p.Module == m.Module) is not { } before) { changes.Add($"{m.Module}: ny GraphQL-modul"); continue; }
            foreach (var tool in Enum.GetValues<GraphQlSourceTool>())
            {
                var (was, now) = (before.Setting(tool).Restriction, m.Setting(tool).Restriction);
                if (was != now) changes.Add($"{m.Module} · {GraphQlSourceText.Tool(tool)}: {GraphQlSourceText.Label(was)} → {GraphQlSourceText.Label(now)}");
            }
        }
        changes.AddRange(previous.Modules.Where(p => current.Modules.All(m => m.Module != p.Module)).Select(p => $"{p.Module}: finnes ikke lenger"));
        return changes;
    }
}
