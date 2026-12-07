using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-06 (blocker: a plan opened from Technical Testing → Testplaner landed in Manual Testing → Planlegg og klargjør): the pages and components
/// Manual Testing and Technical Testing share (Planlegg og klargjør, the plan list, Testgjennomføring) link inside the workspace they are shown in.
/// A shared page reads the workspace from its own address; a shared component is told it (Audience / Technical).
/// </summary>
public static class TestingWorkspaceRoutes
{
    public const string TechnicalPrefix = "technical-testing";
    public const string ManualExecutionRoute = "manual-testing/plan-execution";
    public const string TechnicalExecutionRoute = "technical-testing/plan-execution";

    /// <summary>The page is shown under /technical-testing/….</summary>
    public static bool IsTechnical(NavigationManager nav) =>
        nav.ToBaseRelativePath(nav.Uri).StartsWith(TechnicalPrefix, StringComparison.OrdinalIgnoreCase);

    public static string Plan(bool technical) => technical ? TechnicalTestingPresentation.PlanRoute : ManualTestingPresentation.PlanRoute;
    public static string Plans(bool technical) => technical ? TechnicalTestingPresentation.PlansRoute : ManualTestingPresentation.PlansRoute;
    public static string Discover(bool technical) => technical ? TechnicalTestingPresentation.DiscoverRoute : ManualTestingPresentation.DiscoverRoute;
    public static string Execution(bool technical) => technical ? TechnicalExecutionRoute : ManualExecutionRoute;
    /// <summary>2026-12-07 (audit: «Overfør testplan» in Technical Testing opened Manual Testing): the transfer of a plan, in its own workspace.</summary>
    public static string Transfer(bool technical, Guid planId) => $"{Plans(technical)}?transfer={planId}";
}
