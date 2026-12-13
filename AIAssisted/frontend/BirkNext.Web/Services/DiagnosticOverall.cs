using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13 (Diagnostics overhaul; user: «Overall Status: Warning» beside «Warnings 0» is contradictory): the words and kit states of the
/// Diagnostics pages, computed from the real counts only. The headline names what failed or needs attention, and says «nothing failed» when
/// that is true; unavailable is never called a warning.
/// </summary>
public static class DiagnosticOverall
{
    public static CheckState ToCheckState(SystemSettingsStatus status, DiagnosticInfoKind kind = DiagnosticInfoKind.NotEvaluated) => status switch
    {
        SystemSettingsStatus.Pass => CheckState.Passed,
        SystemSettingsStatus.Warning => CheckState.Warning,
        SystemSettingsStatus.Fail => CheckState.Failed,
        SystemSettingsStatus.Unavailable => CheckState.Unavailable,
        _ => kind == DiagnosticInfoKind.NotRun ? CheckState.NotRun : CheckState.Info,
    };

    /// <summary>The status of one row in words, sentence case.</summary>
    public static string Label(SystemSettingsStatus status, DiagnosticInfoKind kind = DiagnosticInfoKind.NotEvaluated) => status switch
    {
        SystemSettingsStatus.Pass => "Passed",
        SystemSettingsStatus.Warning => "Warning",
        SystemSettingsStatus.Fail => "Failed",
        SystemSettingsStatus.Unavailable => "Unavailable",
        _ => kind switch { DiagnosticInfoKind.NotRun => "Not run", DiagnosticInfoKind.Empty => "Info", _ => "Not evaluated" },
    };

    /// <summary>One line: what the status of a row means.</summary>
    public static string Tooltip(SystemSettingsStatus status, DiagnosticInfoKind kind = DiagnosticInfoKind.NotEvaluated) => status switch
    {
        SystemSettingsStatus.Pass => "The check passed.",
        SystemSettingsStatus.Warning => "Works, but needs attention.",
        SystemSettingsStatus.Fail => "The check failed.",
        SystemSettingsStatus.Unavailable => "Could not be read here; this is not a failure.",
        _ => kind switch
        {
            DiagnosticInfoKind.NotRun => "Not run in this session; not a problem.",
            DiagnosticInfoKind.Empty => "A fact, not a check: nothing is there yet.",
            _ => "Not evaluated; not a problem.",
        },
    };

    /// <summary>The headline over the checks and its state, from the counts alone.</summary>
    public static (string Headline, CheckState Status) Describe(StatusSummaryDto? summary)
    {
        if (summary is null) return ("No checks returned", CheckState.Info);
        var (p, w, f, u, i) = (summary.PassCount, summary.WarningCount, summary.FailCount, summary.UnavailableCount, summary.InfoCount);
        string Unavail() => $"{u} unavailable";
        if (f > 0)
        {
            var extra = new List<string>();
            if (w > 0) extra.Add(Count(w, "warning", "warnings"));
            if (u > 0) extra.Add(Unavail());
            return ($"{f} failed{(extra.Count > 0 ? ", " + string.Join(", ", extra) : "")}", CheckState.Failed);
        }
        if (w > 0) return ($"{Count(w, "warning", "warnings")}{(u > 0 ? ", " + Unavail() : "")} — nothing failed", CheckState.Warning);
        if (u > 0) return ($"{Unavail()} — nothing failed", CheckState.Unavailable);
        if (p > 0) return (p == 1 ? "The check passed" : $"All {p} checks passed", CheckState.Passed);
        return i > 0 ? ($"Nothing to check yet — {i} not checked", CheckState.Info) : ("No checks returned", CheckState.Info);
    }

    /// <summary>The count tags under the headline: only what is there, plus «0 failed» when checks ran and none failed.</summary>
    public static IReadOnlyList<StatusCount> Counts(StatusSummaryDto? summary)
    {
        if (summary is null) return [];
        var list = new List<StatusCount>();
        if (summary.TotalCount > 0) list.Add(new($"{Count(summary.TotalCount, "check", "checks")} run", CheckState.Info, "Checks with a result: passed, warning, failed or unavailable.", "diag-total-count"));
        if (summary.PassCount > 0) list.Add(new($"{summary.PassCount} passed", CheckState.Passed, null, "diag-pass-count"));
        if (summary.WarningCount > 0) list.Add(new(Count(summary.WarningCount, "warning", "warnings"), CheckState.Warning, "Works, but needs attention.", "diag-warning-count"));
        if (summary.FailCount > 0 || summary.TotalCount > 0) list.Add(new($"{summary.FailCount} failed", summary.FailCount > 0 ? CheckState.Failed : CheckState.Passed, null, "diag-fail-count"));
        if (summary.UnavailableCount > 0) list.Add(new($"{summary.UnavailableCount} unavailable", CheckState.Unavailable, "Could not be read here; not a failure.", "diag-unavailable-count"));
        if (summary.InfoCount > 0) list.Add(new($"{summary.InfoCount} not checked", CheckState.Info, "Facts, not checks: not run, not evaluated or empty. They never raise a warning.", "diag-info-count"));
        return list;
    }

    /// <summary>The one-line summary of a group («1 failed · 4 passed · 2 not checked») and its worst state.</summary>
    public static (string Line, CheckState Status) Group(IReadOnlyList<SettingsItemDto> items)
    {
        if (items.Count == 0) return ("No checks", CheckState.Info);
        var parts = new List<string>();
        void Add(int n, string text) { if (n > 0) parts.Add($"{n} {text}"); }
        Add(items.Count(x => x.Status == SystemSettingsStatus.Fail), "failed");
        var warnings = items.Count(x => x.Status == SystemSettingsStatus.Warning);
        if (warnings > 0) parts.Add(Count(warnings, "warning", "warnings"));
        Add(items.Count(x => x.Status == SystemSettingsStatus.Unavailable), "unavailable");
        Add(items.Count(x => x.Status == SystemSettingsStatus.Pass), "passed");
        Add(items.Count(x => x.Status == SystemSettingsStatus.Info), "not checked");
        return (string.Join(" · ", parts), CheckStateStyle.Worst(items.Select(x => ToCheckState(x.Status, x.InfoKind))));
    }

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
