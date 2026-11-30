namespace BirkNext.Web.Services;

/// <summary>
/// V4 round 9 (2026-11-29): the test environment an execution write (start a manual run, record a scenario result) is made in. The write only
/// NAMES the active environment; the server validates it against the environment's server-side binding — the version a person explicitly
/// configured for it (Target Application → «Knytt testmiljøet til denne versjonen») — and refuses, creating nothing, when the plan is of another
/// version. Executing a test never creates, changes or overwrites a binding (round 9 audit: two testers must not rebind each other's environment
/// through normal test execution, and viewing an older version must never touch it).
/// </summary>
public static class ExecutionEnvironment
{
    /// <summary>The active environment's id; null without an active environment (the server then refuses a write for a plan of a source version).</summary>
    public static string? ActiveId(IServiceProvider services) =>
        (services.GetService(typeof(IFrontendAnalysisSettingsService)) as IFrontendAnalysisSettingsService)?.ActiveProfile?.Id;
}
