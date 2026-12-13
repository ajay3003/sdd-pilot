using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-07 (user: «When we are finished with running all testcases we should have a badge and Different look of testplan than others»): the
/// RUN phase of a plan, from its scenarios' results (each rolled up from its cases): Ikke startet → Kjøres → Gjennomført (alle bestått / med feil /
/// med blokkerte). Preparation («Klar for kjøring») is <see cref="PlanReadinessPresentation"/>; this says whether it ran and how it went.
/// </summary>
public static class PlanRunPresentation
{
    public enum RunState { Empty, NotStarted, Running, Passed, PassedWithBlocked, Failed }

    public sealed record Run(RunState State, int Scenarios, int NotRun, int Passed, int Failed, int Blocked, int Cases, int CasesRun)
    {
        public bool Finished => State is RunState.Passed or RunState.PassedWithBlocked or RunState.Failed;
        public string Label => State switch
        {
            RunState.Empty => "Ingen scenarioer å kjøre",
            RunState.NotStarted => "Ikke startet",
            RunState.Running => NotRun == 0 && Cases > 0 ? $"Kjøres · {CasesRun} av {Cases} testtilfeller" : $"Kjøres · {Scenarios - NotRun} av {Scenarios} scenarioer",
            RunState.Passed => "Gjennomført · alle bestått",
            RunState.PassedWithBlocked => $"Gjennomført · {Blocked} blokkert",
            _ => $"Gjennomført med feil · {Failed} feilet",
        };
        public string Tone => State switch
        {
            RunState.Passed => "ok",
            RunState.Failed => "bad",
            RunState.PassedWithBlocked => "warn",
            RunState.Running => "info",
            _ => "muted",
        };
        /// <summary>The CSS class a plan card or row gets: a finished plan looks different from the others.</summary>
        public string CardClass => State switch
        {
            RunState.Passed => "is-run-passed",
            RunState.Failed => "is-run-failed",
            RunState.PassedWithBlocked => "is-run-blocked",
            RunState.Running => "is-run-running",
            _ => "",
        };
    }

    public static Run Of(int scenarios, int notRun, int passed, int failed, int blocked, int cases = 0, int casesRun = 0)
    {
        // 2026-12-13 (status honesty): a scenario rolls up to Feilet/Blokkert as soon as one of its cases does, so every scenario can have a
        // result while test cases are still «Ikke kjørt». «Gjennomført» needs every case run too (when the case counts are known).
        var state = scenarios == 0 ? RunState.Empty
            : notRun == scenarios ? RunState.NotStarted
            : notRun > 0 || (cases > 0 && casesRun < cases) ? RunState.Running
            : failed > 0 ? RunState.Failed
            : blocked > 0 ? RunState.PassedWithBlocked
            : RunState.Passed;
        return new(state, scenarios, notRun, passed, failed, blocked, cases, casesRun);
    }

    public static Run Of(PlanExecutionView v) => Of(v.Total, v.NotRun, v.Passed, v.Failed, v.Blocked,
        v.Occurrences.Sum(o => o.Cases.Count), v.Occurrences.Sum(o => o.Cases.Count(c => c.Status != ScenarioExecutionStatus.NotRun)));

    public static Run? Of(PlanExecutionCounts? c) => c is null ? null : Of(c.Scenarios, c.NotRun, c.Passed, c.Failed, c.Blocked, c.Cases, c.CasesRun);

    public static string Label(ScenarioExecutionStatus s) => s switch
    {
        ScenarioExecutionStatus.Passed => "Bestått",
        ScenarioExecutionStatus.Failed => "Feilet",
        ScenarioExecutionStatus.Blocked => "Blokkert",
        _ => "Ikke kjørt",
    };

    public static string Tone(ScenarioExecutionStatus s) => s switch
    {
        ScenarioExecutionStatus.Passed => "ok",
        ScenarioExecutionStatus.Failed => "bad",
        ScenarioExecutionStatus.Blocked => "warn",
        _ => "muted",
    };

    /// <summary>«1 scenario», «2 scenarioer».</summary>
    public static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    /// <summary>A test group named after a specification file («Frontend/specs/001-initial-dashboard/spec.md») reads as «Frontend · 001-initial-dashboard».</summary>
    public static string GroupName(string segment)
    {
        var s = segment.Trim().Replace('\\', '/');
        if (!s.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || !s.Contains('/')) return segment.Trim();
        var parts = s.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var folder = parts.Length >= 2 ? parts[^2] : parts[0];
        return parts.Length >= 3 && !string.Equals(parts[0], "specs", StringComparison.OrdinalIgnoreCase) ? $"{parts[0]} · {folder}" : folder;
    }
}
