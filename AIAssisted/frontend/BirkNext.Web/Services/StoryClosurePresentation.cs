using BirkNext.Readiness;
using BirkNext.StoryClosure;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// How Change Traceability › Story closure check shows a result (English, as Change Traceability). The verdict is the shared readiness engine's
/// evaluation of the checks the page lists, so the headline is computed from exactly what is shown and can never be greener than its rows.
/// </summary>
public static class StoryClosurePresentation
{
    public const string Route = "implementation-traceability/story-closure";
    public const string Title = "Story closure check";
    /// <summary>The page's purpose line (at most 15 words; the rest is in the user guide).</summary>
    public const string Purpose = "Gathers the facts that decide whether a user story can be closed.";
    public const string Intro = "Gathers the facts that decide whether a user story can be closed — implementation in the imported source, pull requests, pipeline runs after the merge, automated tests, vulnerabilities and dependencies — and gives one verdict. Read-only: nothing is sent to Azure DevOps.";

    /// <summary>The kit status of a closure check: Verified = Passed, Failed = Failed, a limit = Warning, not verified = Unavailable, reported and context = Info.</summary>
    public static CheckState State(ClosureCheckStatus status) => status switch
    {
        ClosureCheckStatus.Verified => CheckState.Passed,
        ClosureCheckStatus.Failed => CheckState.Failed,
        ClosureCheckStatus.Limited => CheckState.Warning,
        ClosureCheckStatus.NotVerified => CheckState.Unavailable,
        _ => CheckState.Info,
    };

    /// <summary>The headline and its status, from the engine's evaluation of the listed checks.</summary>
    public static (string Headline, CheckState Status, ReadinessEvaluation Evaluation) Headline(StoryClosureResult result)
    {
        var evaluation = result.Evaluate();
        var checks = result.Checks;
        var verified = checks.Count(c => c.Status == ClosureCheckStatus.Verified);
        var failed = checks.Count(c => c.Status == ClosureCheckStatus.Failed);
        var open = checks.Count(c => c.Status is ClosureCheckStatus.Limited or ClosureCheckStatus.NotVerified);
        var headline = evaluation.State switch
        {
            BirkNext.Readiness.ReadinessState.Ready => $"Ready to close: all {verified} checked facts are verified",
            BirkNext.Readiness.ReadinessState.ReadyWithLimits => $"Ready with limits: {open} open point{(open == 1 ? "" : "s")} to check before closing ({verified} verified)",
            BirkNext.Readiness.ReadinessState.NotReady => $"Not ready: {failed} failing fact{(failed == 1 ? "" : "s")} — {evaluation.Blockers[0].Text}",
            _ => "Checking…",
        };
        return (headline, ReadinessReport.CheckStateOf((ToolReadinessState)(int)evaluation.State), evaluation);
    }

    public static IReadOnlyList<StatusCount> Counts(IReadOnlyList<ClosureCheck> checks)
    {
        var list = new List<StatusCount>();
        void Add(int n, string text, CheckState state, string tip, string id) { if (n > 0) list.Add(new($"{n} {text}", state, tip, id)); }
        Add(checks.Count(c => c.Status == ClosureCheckStatus.Failed), "failed", CheckState.Failed, "Checked and failing: stops the closure.", "scc-count-failed");
        Add(checks.Count(c => c.Status == ClosureCheckStatus.Limited), checks.Count(c => c.Status == ClosureCheckStatus.Limited) == 1 ? "limit" : "limits", CheckState.Warning,
            "Checked, but covers less than the story.", "scc-count-limited");
        Add(checks.Count(c => c.Status == ClosureCheckStatus.NotVerified), "not verified", CheckState.Unavailable, "BirkNext could not check these; never counted as green.", "scc-count-not-verified");
        Add(checks.Count(c => c.Status == ClosureCheckStatus.Verified), "verified", CheckState.Passed, "Checked by BirkNext from the named source.", "scc-count-verified");
        Add(checks.Count(c => c.Status == ClosureCheckStatus.Reported), "reported", CheckState.Info, "Reported by the developer; not verified.", "scc-count-reported");
        return list;
    }

    /// <summary>A group's one-line summary and its worst status (a group with a problem opens by default).</summary>
    public static (string Line, CheckState Status) Group(IReadOnlyList<ClosureCheck> checks)
    {
        var status = CheckStateStyle.Worst(checks.Select(c => State(c.Status)));
        var failed = checks.Count(c => c.Status == ClosureCheckStatus.Failed);
        var open = checks.Count(c => c.Status is ClosureCheckStatus.Limited or ClosureCheckStatus.NotVerified);
        var verified = checks.Count(c => c.Status == ClosureCheckStatus.Verified);
        var line = failed > 0 ? $"{failed} failed" : open > 0 ? $"{open} open point{(open == 1 ? "" : "s")}" : verified > 0 ? $"{verified} verified" : "Context only";
        return (line, status);
    }

    /// <summary>The row's second line: the detail, then where the fact comes from and when it was checked.</summary>
    public static string Detail(ClosureCheck c) =>
        string.Join(" ", new[] { c.Detail is { Length: > 0 } d ? d.TrimEnd('.') + "." : null, $"Source: {c.Source}.", c.CheckedAt is { } at ? $"Checked {at.ToLocalTime():yyyy-MM-dd HH:mm}." : null }.OfType<string>());

    /// <summary>Why «Create in Teknisk testing…» cannot be pressed, or null.</summary>
    public static string? CreateDisabledReason(StoryClosureResult? result, string? projectKey) =>
        result is null ? "Check a story first."
        : projectKey is not { Length: > 0 } ? "Choose a project first: the cases belong to its Teknisk testing."
        : result.Proposals.Count == 0 ? "No test cases are suggested for this story."
        : result.Proposals.All(p => p.AlreadyCreated) ? "Every suggested case already exists in Teknisk testing."
        : null;

    /// <summary>Why «Check story» cannot be pressed, or null.</summary>
    public static string? CheckDisabledReason(string? workItem) =>
        int.TryParse(workItem?.Trim().TrimStart('#'), out var id) && id > 0 ? null : "Enter the user story's work item id (a number).";

    public static int? WorkItemId(string? text) => int.TryParse(text?.Trim().TrimStart('#'), out var id) && id > 0 ? id : null;

    /// <summary>The workspace's imported TRX results as the check reads them (each run with its file name and time).</summary>
    public static List<ClosureTestResult> TestResults(SddLifecycleState? state)
    {
        if (state is null) return [];
        return [.. state.TestRuns.Select(r =>
        {
            var artifact = state.TestResultArtifacts.FirstOrDefault(a => a.ArtifactId == r.ArtifactId);
            var name = artifact?.FileName is { Length: > 0 } f ? f : r.ProviderRunId;
            var c = r.Counts;
            return new ClosureTestResult(name, c.Passed, c.Failed + c.TimedOut + c.Aborted + c.ExecutionFailed, c.Skipped + c.NotExecuted,
                r.FinishedAt ?? r.StartedAt ?? artifact?.ImportedAt, $"Imported TRX «{name}»");
        })];
    }
}
