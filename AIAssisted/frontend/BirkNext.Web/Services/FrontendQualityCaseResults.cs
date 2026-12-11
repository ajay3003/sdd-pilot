using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>What the latest run says for one automated frontend case.</summary>
/// <param name="Kind">Passed, Failed, PartlyChecked (some checked areas did not run) or NotChecked (the review cannot judge the case).</param>
/// <param name="Domains">The review areas the case checks, in a fixed order.</param>
/// <param name="Lines">Per issue (or per area without issues): what the run showed.</param>
public sealed record FrontendQualityCaseResult(ReviewCaseVerdictKind Kind, string Summary, IReadOnlyList<FrontendQualityCategory> Domains,
    IReadOnlyList<ReviewCaseLine> Lines)
{
    public string Label => Kind switch
    {
        ReviewCaseVerdictKind.Passed => "Passed",
        ReviewCaseVerdictKind.Failed => "Failed",
        ReviewCaseVerdictKind.PartlyChecked => "Partly checked",
        _ => "Not run",
    };

    public string Key => Kind switch
    {
        ReviewCaseVerdictKind.Passed => "passed",
        ReviewCaseVerdictKind.Failed => "failed",
        ReviewCaseVerdictKind.PartlyChecked => "partly",
        _ => "not-run",
    };

    /// <summary>Only Passed and Failed are recorded in the testplan.</summary>
    public bool Recordable => Kind is ReviewCaseVerdictKind.Passed or ReviewCaseVerdictKind.Failed;
}

/// <summary>
/// 2026-12-11 (user: «see nothing happens after analysing in automated ones»): Frontend Quality Review → Automated testplans. Each case's result is
/// derived from the latest run for the active Target Environment. The rules:
/// <list type="number">
/// <item>The case's Testtype, title and «Checks» text name the review areas it checks: Universell utforming, accessibility, WCAG, axe, keyboard,
/// screen reader or contrast → Accessibility; security headers, CSP, HSTS or cookies → Security and Standards; Testtype Sikkerhet alone →
/// Security; performance or load time → Performance.</item>
/// <item>An area is run when the run scored it or holds an assessed finding for it; issues are the run's logical issues of that area (severity
/// Info excluded), or its failed findings for a run without logical issues.</item>
/// <item>Any issue in a checked area → Failed (issues listed). Every checked area run without issues → Passed. Some areas not run and no issue
/// → Partly checked. No area run → Not run. A case naming no area the review checks → Not run, with what to write in the case.</item>
/// </list>
/// </summary>
public static class FrontendQualityCaseResults
{
    public const string NoRunText = "No review has run for this Target Environment yet. Run the review; the result shows here when it completes.";
    public const string NoAreaText = "Frontend Quality Review cannot tell what this case checks. Name accessibility (WCAG, axe), security headers, CSP or cookies in the case.";

    private static readonly Regex AccessibilityWords = new(@"accessib|tilgjengelig|universell|wcag|\baxe\b|\buu\b|skjermleser|screen ?reader|kontrast|contrast|tastatur|keyboard",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex HeaderWords = new(@"header|\bcsp\b|content.security|hsts|strict.transport|cookie|informasjonskaps",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PerformanceWords = new(@"\bytelse|performance|lastetid|load time|\blcp\b|core web vitals",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The review areas a case checks (rule 1).</summary>
    public static IReadOnlyList<FrontendQualityCategory> Domains(ToolTestCaseView c)
    {
        var text = $"{c.Title} {c.Detail}";
        var set = new HashSet<FrontendQualityCategory>();
        if (c.Type == TestCaseType.Accessibility || AccessibilityWords.IsMatch(text)) set.Add(FrontendQualityCategory.Accessibility);
        if (HeaderWords.IsMatch(text)) { set.Add(FrontendQualityCategory.Security); set.Add(FrontendQualityCategory.Standards); }
        else if (c.Type == TestCaseType.Security) set.Add(FrontendQualityCategory.Security);
        if (c.Type == TestCaseType.Performance || PerformanceWords.IsMatch(text)) set.Add(FrontendQualityCategory.Performance);
        return [.. set.OrderBy(d => (int)d)];
    }

    /// <summary>The case's result from <paramref name="report"/> (null = no run yet).</summary>
    public static FrontendQualityCaseResult Judge(ToolTestCaseView c, FrontendQualityReviewReport? report)
    {
        var domains = Domains(c);
        if (domains.Count == 0) return new(ReviewCaseVerdictKind.NotChecked, NoAreaText, domains, []);
        if (report is null) return new(ReviewCaseVerdictKind.NotChecked, NoRunText, domains, []);

        var target = report.FinalUrl ?? report.TargetUrl;
        var lines = new List<ReviewCaseLine>();
        var failed = new List<string>();
        var notRun = new List<string>();
        var passed = new List<string>();
        foreach (var d in domains)
        {
            var name = AreaName(d);
            var issues = Issues(report, d);
            if (issues.Count > 0)
            {
                failed.Add($"{name}: {issues.Count} issue{(issues.Count == 1 ? "" : "s")}");
                lines.AddRange(issues.Select(i => new ReviewCaseLine(target, name, i.Severity.ToString(), i.Title)));
            }
            else if (Assessed(report, d)) { passed.Add(name); lines.Add(new(target, name, "Passed", "No issue found in this area.")); }
            else { notRun.Add(name); lines.Add(new(target, name, "Not run", "The engine for this area did not run.")); }
        }

        if (failed.Count > 0)
            return new(ReviewCaseVerdictKind.Failed, $"{string.Join("; ", failed)}: {string.Join("; ", lines.Where(l => l.Result is not ("Passed" or "Not run")).Take(5).Select(l => l.Detail))}"
                + (lines.Count(l => l.Result is not ("Passed" or "Not run")) > 5 ? " …" : ""), domains, lines);
        if (notRun.Count == 0) return new(ReviewCaseVerdictKind.Passed, $"No issue found: {string.Join(", ", passed)}.", domains, lines);
        if (passed.Count == 0) return new(ReviewCaseVerdictKind.NotChecked, $"The latest run did not check {string.Join(" or ", notRun)}: the engine was not run.", domains, lines);
        return new(ReviewCaseVerdictKind.PartlyChecked, $"No issue in {string.Join(", ", passed)}; {string.Join(", ", notRun)} not run, so the case is not recorded.", domains, lines);
    }

    public static string AreaName(FrontendQualityCategory d) => d switch
    {
        FrontendQualityCategory.Accessibility => "Accessibility",
        FrontendQualityCategory.Security => "Security",
        FrontendQualityCategory.Standards => "Standards",
        FrontendQualityCategory.Performance => "Performance",
        _ => d.ToString(),
    };

    private sealed record Issue(FrontendQualitySeverity Severity, string Title);

    private static List<Issue> Issues(FrontendQualityReviewReport report, FrontendQualityCategory d) => report.LogicalIssues.Count > 0
        ? [.. report.LogicalIssues.Where(i => i.Category == d && i.PrimarySeverity != FrontendQualitySeverity.Info).OrderBy(i => i.PrimarySeverity).Select(i => new Issue(i.PrimarySeverity, i.CanonicalTitle))]
        : [.. report.Findings.Where(f => f.Category == d && f.Status == CheckExecutionStatus.Failed && f.Severity != FrontendQualitySeverity.Info).OrderBy(f => f.Severity).Select(f => new Issue(f.Severity, f.Title))];

    private static bool Assessed(FrontendQualityReviewReport report, FrontendQualityCategory d) =>
        (d switch
        {
            FrontendQualityCategory.Accessibility => report.AccessibilityScore,
            FrontendQualityCategory.Security => report.SecurityScore,
            FrontendQualityCategory.Standards => report.StandardsScore,
            FrontendQualityCategory.Performance => report.PerformanceScore,
            _ => null,
        }) is not null
        || report.CategoryScores.Any(s => s.Category == d && s.Score is not null)
        || report.Findings.Any(f => f.Category == d && f.Status is CheckExecutionStatus.Passed or CheckExecutionStatus.Failed);

    /// <summary>The run id that makes recording idempotent: environment and completion time.</summary>
    public static string RunId(string environmentId, FrontendQualityReviewReport report) =>
        $"{environmentId}:{(report.CompletedAt ?? report.GeneratedAt):yyyyMMddTHHmmss}";

    public static DateTimeOffset RunTime(FrontendQualityReviewReport report) =>
        new(DateTime.SpecifyKind(report.CompletedAt ?? report.GeneratedAt, DateTimeKind.Utc));
}
