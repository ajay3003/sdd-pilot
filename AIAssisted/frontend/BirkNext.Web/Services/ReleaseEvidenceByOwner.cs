using BirkNext.CriticalE2E;
using BirkNext.Integrations;
using BirkNext.PerformanceTests;
using BirkNext.TechnicalHistory;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>What an owner's latest evidence says. Never a release decision: «Evidence» is not «passed», «NotRun» is not zero problems.</summary>
public enum OwnerEvidenceState { NotRun, Evidence, Problems, Unavailable, NoEnvironment }

/// <summary>One owner's latest evidence for the selected application and active environment, with when and where it was recorded.</summary>
public sealed record OwnerEvidence(string Key, string Owner, OwnerEvidenceState State, string Summary, DateTimeOffset? At, string? Environment, string Href);

/// <summary>
/// Phase 2 / D1 (docs/birknext-phase2-cross-module-decisions-2026-11-30.md): each owner's latest evidence side by side — manual and technical
/// execution, API / Integration / Frontend Quality Review, Performance and Critical E2E. Read-only, from the owners' existing APIs. Nothing is combined
/// into a release decision, nothing missing is shown as fine, and a failed read is «could not be read», never «not run». Pure: tested without a host.
/// </summary>
public static class ReleaseEvidenceByOwner
{
    public const string NoEnvironmentText = "No Target Environment is active.";

    public static OwnerEvidence Unavailable(string key, string owner, string href, string what) =>
        new(key, owner, OwnerEvidenceState.Unavailable, $"{what} could not be read.", null, null, href);

    /// <summary>Manual and technical execution of the application's test plans: each case's latest recorded result (cases, not scenarios).</summary>
    public static IReadOnlyList<OwnerEvidence> Execution(ManualTestingOverview? overview, string? error)
    {
        if (overview is null)
            return [Unavailable("manual", "Manual test execution", "manual-testing", "Manual test plans"),
                    Unavailable("technical", "Technical test execution", "technical-testing", "Technical test plans")];
        OwnerEvidence Row(string key, string owner, string href, Func<OverviewCase, bool> kind)
        {
            var cases = overview.Cases.Where(kind).ToList();
            var run = cases.Where(c => c.Execution is { } s && s != ScenarioExecutionStatus.NotRun).ToList();
            if (cases.Count == 0) return new(key, owner, OwnerEvidenceState.NotRun, "No test case in any plan yet.", null, null, href);
            if (run.Count == 0) return new(key, owner, OwnerEvidenceState.NotRun, $"{cases.Count} case{S(cases.Count)} in plans · none executed yet.", null, null, href);
            int Count(ScenarioExecutionStatus s) => run.Count(c => c.Execution == s);
            var (passed, failed, blocked) = (Count(ScenarioExecutionStatus.Passed), Count(ScenarioExecutionStatus.Failed), Count(ScenarioExecutionStatus.Blocked));
            return new(key, owner, failed + blocked > 0 ? OwnerEvidenceState.Problems : OwnerEvidenceState.Evidence,
                $"{passed} passed · {failed} failed · {blocked} blocked · {cases.Count - run.Count} not run (of {cases.Count} case{S(cases.Count)}, latest result each)",
                run.Max(c => c.ExecutedAt), null, href);
        }
        return [Row("manual", "Manual test execution", "manual-testing", c => c.EffectiveTestKind != ScenarioTestKind.Technical),
                Row("technical", "Technical test execution", "technical-testing", c => c.EffectiveTestKind is ScenarioTestKind.Technical or ScenarioTestKind.Both)];
    }

    /// <summary>API Quality Review: the newest stored run of this environment (findings by severity; «no findings» only when a run exists).</summary>
    public static OwnerEvidence ApiReview(IReadOnlyList<StoredApiReviewRun>? runs, string? error)
    {
        const string key = "api", owner = "API Quality Review", href = "api-quality-review";
        if (runs is null) return Unavailable(key, owner, href, "API Quality Review history");
        if (runs.OrderByDescending(r => r.GeneratedAt).FirstOrDefault() is not { } r) return new(key, owner, OwnerEvidenceState.NotRun, "Not run in this environment.", null, null, href);
        var findings = r.High + r.Medium + r.Low + r.Info;
        return new(key, owner, r.High + r.Medium > 0 ? OwnerEvidenceState.Problems : OwnerEvidenceState.Evidence,
            $"{findings} finding{S(findings)} (high {r.High} · medium {r.Medium} · low {r.Low} · info {r.Info}) · {r.Completed} of {r.Targets} target{S(r.Targets)} assessed",
            r.GeneratedAt, r.EnvironmentName, href);
    }

    /// <summary>Frontend Quality Review: the newest stored run of this environment, opened exactly (?storedRun=).</summary>
    public static OwnerEvidence FrontendReview(IReadOnlyList<StoredTechnicalReviewRun>? runs, string? error)
    {
        const string key = "frontend", owner = "Frontend Quality Review", href = "frontend-quality-review";
        if (runs is null) return Unavailable(key, owner, href, "Frontend Quality Review history");
        if (runs.OrderByDescending(r => r.GeneratedAt).FirstOrDefault() is not { } r) return new(key, owner, OwnerEvidenceState.NotRun, "Not run in this environment.", null, null, href);
        return new(key, owner, r.Problems > 0 ? OwnerEvidenceState.Problems : OwnerEvidenceState.Evidence,
            $"{r.Problems} problem{S(r.Problems)} in {r.Checks} check{S(r.Checks)} · {r.Outcome}", r.GeneratedAt, r.EnvironmentName, $"{href}?storedRun={r.Id}");
    }

    /// <summary>Integration Review: the newest run of this environment.</summary>
    public static OwnerEvidence IntegrationReview(IReadOnlyList<IntegrationReviewRunSummary>? runs, string? environment)
    {
        const string key = "integration", owner = "Integration Review", href = "integration-quality-review";
        if (runs is null) return Unavailable(key, owner, href, "Integration Review history");
        if (runs.OrderByDescending(r => r.CompletedAt).FirstOrDefault() is not { } r) return new(key, owner, OwnerEvidenceState.NotRun, "Not run in this environment.", null, null, href);
        var assessed = r.Outcome != IntegrationReviewOutcome.NothingAssessed;
        return new(key, owner, !assessed ? OwnerEvidenceState.NotRun : r.Findings > 0 ? OwnerEvidenceState.Problems : OwnerEvidenceState.Evidence,
            assessed ? $"{r.Findings} finding{S(r.Findings)} in {r.Topics} topic{S(r.Topics)} · {Words(r.Outcome.ToString())}" : "The latest run assessed nothing.",
            r.CompletedAt, environment, href);
    }

    /// <summary>Performance Test Review: the newest finished run of this environment and its verdict (Not assessed stays Not assessed).</summary>
    public static OwnerEvidence Performance(IReadOnlyList<PerformanceTestRun>? runs, string? environment)
    {
        const string key = "performance", owner = "Performance", href = "performance-test-review";
        if (runs is null) return Unavailable(key, owner, href, "Performance runs");
        if (runs.Where(r => r.FinishedAt is not null).OrderByDescending(r => r.FinishedAt).FirstOrDefault() is not { } r)
            return new(key, owner, OwnerEvidenceState.NotRun, "No finished performance run in this environment.", null, null, href);
        var verdict = r.Verdict;
        return new(key, owner, verdict switch { PerformanceQualityVerdict.Pass => OwnerEvidenceState.Evidence, PerformanceQualityVerdict.NotAssessed => OwnerEvidenceState.NotRun, _ => OwnerEvidenceState.Problems },
            $"Latest run {Words(r.State.ToString()).ToLowerInvariant()} · verdict {Words(verdict.ToString()).ToLowerInvariant()}", r.FinishedAt, environment, href);
    }

    /// <summary>Critical E2E: each enabled flow's latest status in this environment (flows, not scenarios; the build-bound release gate stays in the module).</summary>
    public static OwnerEvidence CriticalE2E(IReadOnlyList<CriticalE2EFlowSummary>? flows, string? environment)
    {
        const string key = "critical-e2e", owner = "UI automation flows", href = "ui-test-automation";
        if (flows is null) return Unavailable(key, owner, href, "UI automation flows");
        var enabled = flows.Where(f => f.Enabled).ToList();
        if (enabled.Count == 0) return new(key, owner, OwnerEvidenceState.NotRun, "No enabled critical flow.", null, null, href);
        var run = enabled.Where(f => f.LastRunAt is not null && f.LastStatus != CriticalE2EStatus.NotRun).ToList();
        if (run.Count == 0) return new(key, owner, OwnerEvidenceState.NotRun, $"{enabled.Count} enabled flow{S(enabled.Count)} · none run yet.", null, null, href);
        var passed = run.Count(f => f.LastStatus == CriticalE2EStatus.Passed);
        var notPassed = run.Count - passed;
        return new(key, owner, notPassed > 0 || run.Count < enabled.Count ? OwnerEvidenceState.Problems : OwnerEvidenceState.Evidence,
            $"{passed} passed · {notPassed} not passed · {enabled.Count - run.Count} not run (of {enabled.Count} enabled flow{S(enabled.Count)}, latest run each)",
            run.Max(f => f.LastRunAt), environment, href);
    }

    public static string Label(OwnerEvidenceState s) => s switch
    {
        OwnerEvidenceState.Evidence => "Evidence recorded",
        OwnerEvidenceState.Problems => "Needs attention",
        OwnerEvidenceState.Unavailable => "Could not be read",
        OwnerEvidenceState.NoEnvironment => "No environment",
        _ => "Not run",
    };

    /// <summary>Tone for styling: evidence is neutral (never the «ready» green) — this overview reports, it does not approve. 2026-12-13 (status
    /// honesty): «Could not be read» is a limit (warn), not a failure — nothing failed, the read was unavailable.</summary>
    public static string Tone(OwnerEvidenceState s) => s switch
    {
        OwnerEvidenceState.Problems or OwnerEvidenceState.Unavailable => "warn",
        OwnerEvidenceState.Evidence => "neutral",
        _ => "muted",
    };

    private static string S(int n) => n == 1 ? "" : "s";
    private static string Words(string pascal) => System.Text.RegularExpressions.Regex.Replace(pascal, "(?<=[a-z])(?=[A-Z])", " ");
}
