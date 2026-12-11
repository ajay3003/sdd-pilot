using System.Net;
using System.Text;
using BirkNext.PerformanceTests;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-10 (user: «report as in AQR … Use AQR as example for PTR»): one k6 run as a standalone HTML file, like API Quality Review's export —
/// what ran (scenario, workload, target), the verdict, the thresholds, per-step latency, status codes, drift against the baseline and the
/// limitations. Metrics only: never a header, token or response body (a run holds none).
/// </summary>
public static class PerformanceRunReport
{
    public static string FileName(PerformanceTestRun run, string extension = "html") => $"performance-test-review-{(run.FinishedAt ?? run.CreatedAt):yyyy-MM-dd-HHmm}.{extension}";

    /// <summary>
    /// 2026-12-11 (gap 10): the same run as JSON for other tools — what ran, the verdict, metrics, thresholds, drift and limitations. Step names
    /// only from the definition: no path value, header, body template, fixed value or Test Data (a run holds no response body).
    /// </summary>
    public static string Json(PerformanceTestRun run)
    {
        var d = run.DefinitionSnapshot;
        var report = new
        {
            report = "performance-test-review", version = 1, generatedAt = DateTimeOffset.Now,
            definition = new { d.Name, run.DefinitionVersion, steps = d.Scenario.Steps.Where(s => !s.Disabled).Select(s => s.Name).ToList(), d.Workload },
            run = new { state = run.State.ToString(), run.StateReason, verdict = Verdict(run), run.EnvironmentType, run.TargetOrigin, run.StartedAt, run.FinishedAt,
                loadGenerator = run.RuntimeId ?? "k6", run.RuntimeVersion, run.MetricsPartial },
            metrics = run.Metrics,
            thresholds = run.ThresholdResults.Select(t => new { metric = t.Metric.ToString(), t.Operator, t.Expected, t.Measured, severity = t.Severity.ToString(), outcome = t.Outcome.ToString(), t.Explanation }),
            drift = run.Drift is { } dr ? new { dr.BaselineVersion, dr.Compatible, dr.CompatibilityNotes } : null,
            run.Limitations,
        };
        return System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true, PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        });
    }

    /// <summary>p95 per step as horizontal bars (inline SVG, no script): which step is slow at a glance.</summary>
    private static void StepChart(StringBuilder b, IReadOnlyList<PerformanceStepMetrics> steps)
    {
        var shown = steps.Where(s => s.P95Ms is > 0).ToList();
        if (shown.Count == 0) return;
        var max = shown.Max(s => s.P95Ms!.Value);
        const int label = 220, width = 420, row = 26;
        b.Append("<figure><svg role=\"img\" aria-label=\"p95 latency per step\" width=\"").Append(label + width + 90).Append("\" height=\"").Append(shown.Count * row + 8)
         .Append("\" xmlns=\"http://www.w3.org/2000/svg\" font-family=\"Segoe UI,Arial,sans-serif\" font-size=\"12\">");
        for (var i = 0; i < shown.Count; i++)
        {
            var s = shown[i];
            var y = i * row + 4;
            var w = Math.Max(2, (int)Math.Round(s.P95Ms!.Value / max * width));
            b.Append("<text x=\"0\" y=\"").Append(y + 15).Append("\" fill=\"#1d2733\">").Append(E(s.StepName.Length > 32 ? s.StepName[..31] + "…" : s.StepName)).Append("</text>")
             .Append("<rect x=\"").Append(label).Append("\" y=\"").Append(y + 3).Append("\" width=\"").Append(w).Append("\" height=\"16\" rx=\"3\" fill=\"#3b6fb6\"><title>")
             .Append(E($"{s.StepName}: p95 {Ms(s.P95Ms)}")).Append("</title></rect>")
             .Append("<text x=\"").Append(label + w + 6).Append("\" y=\"").Append(y + 15).Append("\" fill=\"#5a6472\">").Append(E(Ms(s.P95Ms))).Append("</text>");
        }
        b.Append("</svg><figcaption class=\"muted\">p95 per step: 95 % of the step's requests answered within this time.</figcaption></figure>");
    }

    public static string Html(PerformanceTestRun run, string? projectName)
    {
        var d = run.DefinitionSnapshot;
        var m = run.Metrics;
        var b = new StringBuilder();
        b.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Performance Test Review</title><style>")
         .Append("body{font-family:Segoe UI,Arial,sans-serif;margin:2rem;color:#1d2733}h1{margin:0 0 .25rem}h2{margin-top:2rem;border-bottom:1px solid #d6dbe1;padding-bottom:.25rem}")
         .Append("table{border-collapse:collapse;width:100%;margin-top:.5rem}th,td{border:1px solid #d6dbe1;padding:.35rem .5rem;text-align:left;font-size:.9rem}th{background:#f3f5f8}")
         .Append(".pass{color:#1d6b35}.fail{color:#a4262c}.warn{color:#8a5a00}.muted{color:#5a6472}.pill{display:inline-block;padding:.1rem .6rem;border-radius:1rem;background:#eef1f5}")
         .Append("</style></head><body>");
        b.Append("<h1>Performance Test Review</h1><p class=\"muted\">")
         .Append(E(projectName ?? "")).Append(projectName is null ? "" : " · ").Append("k6 load run · ").Append(E(d.Name)).Append(" · version ").Append(run.DefinitionVersion)
         .Append(" · ").Append(E(run.EnvironmentType)).Append(" · ").Append(E(run.TargetOrigin)).Append("</p>");
        b.Append("<p><span class=\"pill ").Append(Css(run.Verdict)).Append("\">").Append(E(Verdict(run))).Append("</span> ")
         .Append(E(run.State.ToString())).Append(run.StateReason is { Length: > 0 } reason ? " — " + E(reason) : "").Append("</p>");

        b.Append("<h2>Summary</h2><table>");
        Row(b, "Started", run.StartedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
        Row(b, "Finished", run.FinishedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "—");
        Row(b, "Load generator", $"{run.RuntimeId ?? "k6"} {run.RuntimeVersion} {(run.ContainerImage is null ? "" : "· " + run.ContainerImage)}".Trim());
        Row(b, "Steps", d.Scenario.Steps.Count(s => !s.Disabled).ToString());
        if (m is not null)
        {
            Row(b, "Requests", $"{m.RequestCount:N0} ({m.SuccessfulRequests:N0} succeeded, {m.FailedRequests:N0} failed)");
            Row(b, "Error rate", m.ErrorRatePercent is { } er ? $"{er:0.##} %" : "—");
            Row(b, "Throughput", m.RequestsPerSecond is { } rps ? $"{rps:0.#} requests/s" : "—");
            Row(b, "Latency", $"p50 {Ms(m.Latency.P50Ms)} · p90 {Ms(m.Latency.P90Ms)} · p95 {Ms(m.Latency.P95Ms)} · p99 {Ms(m.Latency.P99Ms)} · max {Ms(m.Latency.MaxMs)}");
            Row(b, "Duration", $"{m.DurationSeconds:0} s");
            if (run.MetricsPartial) Row(b, "Note", "Metrics cover only part of the workload: not assessed against thresholds.");
        }
        b.Append("</table>");

        if (run.ThresholdResults.Count > 0)
        {
            b.Append("<h2>Thresholds</h2><table><tr><th>Metric</th><th>Expected</th><th>Measured</th><th>Severity</th><th>Result</th><th>Why</th></tr>");
            foreach (var t in run.ThresholdResults)
                b.Append("<tr><td>").Append(E(t.Metric.ToString())).Append("</td><td>").Append(E($"{t.Operator} {t.Expected:0.##}")).Append("</td><td>")
                 .Append(t.Measured is { } v ? $"{v:0.##}" : "—").Append("</td><td>").Append(E(t.Severity.ToString())).Append("</td><td class=\"").Append(Css(t.Outcome)).Append("\">")
                 .Append(E(t.Outcome.ToString())).Append("</td><td>").Append(E(t.Explanation)).Append("</td></tr>");
            b.Append("</table>");
        }

        if (m is { Steps.Count: > 0 })
        {
            b.Append("<h2>Steps</h2><table><tr><th>Step</th><th>Requests</th><th>Error rate</th><th>p95</th><th>p99</th><th>Requests/s</th></tr>");
            foreach (var s in m.Steps)
                b.Append("<tr><td>").Append(E(s.StepName)).Append("</td><td>").Append(s.RequestCount.ToString("N0")).Append("</td><td>")
                 .Append(s.ErrorRatePercent is { } e ? $"{e:0.##} %" : "—").Append("</td><td>").Append(Ms(s.P95Ms)).Append("</td><td>").Append(Ms(s.P99Ms))
                 .Append("</td><td>").Append(s.RequestsPerSecond is { } r ? $"{r:0.#}" : "—").Append("</td></tr>");
            b.Append("</table>");
            StepChart(b, m.Steps);
        }

        if (m?.StatusCodes is { Count: > 0 } codes)
        {
            b.Append("<h2>Status codes</h2><table><tr><th>Status</th><th>Responses</th><th>Meaning</th></tr>");
            foreach (var (code, count) in codes.OrderBy(c => c.Key, StringComparer.Ordinal))
                b.Append("<tr><td>").Append(E(code)).Append("</td><td>").Append(count.ToString("N0")).Append("</td><td>")
                 .Append(int.TryParse(code, out var c) ? E(CallInspection.StatusMeaning(c)) : "").Append("</td></tr>");
            b.Append("</table>");
        }

        if (run.Drift is { } drift)
        {
            b.Append("<h2>Against the baseline</h2><p>Baseline version ").Append(drift.BaselineVersion).Append(drift.Compatible ? " · comparable" : " · not comparable").Append("</p>");
            if (drift.CompatibilityNotes.Count > 0) { b.Append("<ul>"); foreach (var n in drift.CompatibilityNotes) b.Append("<li>").Append(E(n)).Append("</li>"); b.Append("</ul>"); }
        }

        if (run.Limitations.Count > 0)
        {
            b.Append("<h2>Limitations</h2><ul>");
            foreach (var l in run.Limitations) b.Append("<li>").Append(E(l)).Append("</li>");
            b.Append("</ul>");
        }
        b.Append("<p class=\"muted\">Generated by BirkNext ").Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm")).Append(". Metrics only: no request header, sign-in or response body is in this report.</p></body></html>");
        return b.ToString();
    }

    public static string Verdict(PerformanceTestRun run) => run.Verdict switch
    {
        PerformanceQualityVerdict.NotAssessed => "Not assessed",
        var v => System.Text.RegularExpressions.Regex.Replace(v.ToString(), "(?<=[a-z])(?=[A-Z])", " "),
    };

    private static string Css(PerformanceQualityVerdict v) => v.ToString() switch { var s when s.Contains("Fail") => "fail", var s when s.Contains("Warn") => "warn", var s when s.Contains("Pass") => "pass", _ => "muted" };
    private static string Css(BirkNext.Applicability.CheckOutcome o) => o.ToString() switch { "Pass" => "pass", "Fail" => "fail", "Warning" => "warn", _ => "muted" };
    private static void Row(StringBuilder b, string name, string value) => b.Append("<tr><th>").Append(E(name)).Append("</th><td>").Append(E(value)).Append("</td></tr>");
    private static string Ms(double? ms) => ms is { } v ? BirkNext.LocalHttpsProxy.ObservedLatency.Ms(v) : "—";
    private static string E(string s) => WebUtility.HtmlEncode(s);
}
