using System.Text;

namespace BirkNext.Web.Services;

/// <summary>"Seen in real use" as an HTML report section: severity tiles, findings grouped by category with collapsed details.</summary>
public static class SeenInRealUseExport
{
    private const string Style = """
<style>
.siru-x{display:grid;gap:14px}
.siru-x .tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(130px,1fr));gap:10px}
.siru-x .tile{border-radius:12px;padding:10px 14px;border:1px solid #e2e8f0;background:#f8fafc}
.siru-x .tile b{display:block;font-size:24px;line-height:1.1}
.siru-x .tile span{font-size:12px;color:#64748b}
.siru-x .t-high{background:#fef2f2;border-color:#fecaca}.siru-x .t-high b{color:#b91c1c}
.siru-x .t-medium{background:#fffbeb;border-color:#fde68a}.siru-x .t-medium b{color:#b45309}
.siru-x .t-low{background:#eff6ff;border-color:#bfdbfe}.siru-x .t-low b{color:#1d4ed8}
.siru-x .t-good{background:#f0fdf4;border-color:#bbf7d0}.siru-x .t-good b{color:#15803d}
.siru-x h3{margin:12px 0 6px;font-size:15px}
.siru-x details{border:1px solid #e2e8f0;border-left:4px solid #94a3b8;border-radius:10px;margin:6px 0;background:#fff}
.siru-x details.s-high{border-left-color:#ef4444}.siru-x details.s-medium{border-left-color:#f59e0b}.siru-x details.s-low{border-left-color:#3b82f6}.siru-x details.s-good{border-left-color:#22c55e}
.siru-x summary{cursor:pointer;padding:8px 12px;display:flex;gap:8px;flex-wrap:wrap;align-items:center}
.siru-x summary .ep{flex-basis:100%;font-family:Consolas,monospace;font-size:12px;color:#64748b}
.siru-x .sev{font-size:11px;font-weight:800;text-transform:uppercase;padding:2px 7px;border-radius:6px}
.siru-x .sev-high{background:#fee2e2;color:#991b1b}.siru-x .sev-medium{background:#fef3c7;color:#92400e}.siru-x .sev-low{background:#dbeafe;color:#1e40af}.siru-x .sev-good{background:#dcfce7;color:#166534}
.siru-x .src{font-size:11px;padding:2px 8px;border-radius:999px;background:#ecfeff;color:#155e75}
.siru-x .body{padding:0 14px 10px;font-size:14px}
.siru-x .advice{background:#f8fafc;border-radius:8px;padding:6px 10px}
.siru-x code{font-size:12px;background:#f1f5f9;border-radius:5px;padding:1px 6px;margin:2px;display:inline-block}
.siru-x .muted{color:#64748b;font-size:13px}
</style>
""";

    public static string Section(SeenInRealUse.Report report, Func<string?, string> esc)
    {
        var sb = new StringBuilder();
        sb.Append(Style);
        sb.Append("<section class=\"block siru-x\" id=\"seen-in-real-use\"><h2>Seen in real use</h2>");
        sb.Append($"<p class=\"muted\">Verdicts on {report.CallsCounted} calls to {report.Endpoints} endpoint(s) the app made while a tester used it through the Local HTTPS proxy, read {report.GeneratedAt.ToLocalTime():yyyy-MM-dd HH:mm}. ");
        sb.Append(report.ValuesShown ? "Real values were on for some calls; the report contains field names and paths only, never values. " : "Values were off: only structure was captured. ");
        if (report.CallsExcluded > 0) sb.Append($"{report.CallsExcluded} calls resent by the tester or sent by BirkNext are not counted. ");
        sb.Append("Credentials are never part of the evidence.</p>");
        sb.Append("<div class=\"tiles\">");
        sb.Append($"<div class=\"tile\"><b>{report.CallsCounted}</b><span>calls observed</span></div>");
        foreach (var s in new[] { SeenInRealUse.Severity.High, SeenInRealUse.Severity.Medium, SeenInRealUse.Severity.Low, SeenInRealUse.Severity.Good })
            sb.Append($"<div class=\"tile t-{s.ToString().ToLowerInvariant()}\"><b>{report.Count(s)}</b><span>{(s == SeenInRealUse.Severity.Good ? "good practice" : SeenInRealUse.SeverityLabel(s).ToLowerInvariant())}</span></div>");
        sb.Append("</div>");
        if (report.Findings.Count == 0) sb.Append("<p>No findings in the captured calls.</p>");
        foreach (var category in SeenInRealUse.Categories)
        {
            var items = report.In(category).ToList();
            if (items.Count == 0) continue;
            sb.Append($"<h3>{esc(category)} ({items.Count})</h3>");
            foreach (var f in items)
            {
                var sev = f.Severity.ToString().ToLowerInvariant();
                sb.Append($"<details class=\"s-{sev}\"{(f.Severity == SeenInRealUse.Severity.High ? " open" : "")}><summary><span class=\"sev sev-{sev}\">{esc(SeenInRealUse.SeverityLabel(f.Severity))}</span><strong>{esc(f.Title)}</strong>");
                sb.Append($"<span class=\"src\">Seen in real use · {f.CallIds.Count} call(s)</span><span class=\"ep\">{esc(f.Endpoint)}</span></summary><div class=\"body\">");
                sb.Append($"<p>{esc(f.What)}</p><p class=\"advice\"><strong>What to do:</strong> {esc(f.Advice)}</p>");
                if (f.Evidence.Count > 0) sb.Append("<p>").Append(string.Concat(f.Evidence.Select(e => $"<code>{esc(e)}</code>"))).Append("</p>");
                sb.Append("</div></details>");
            }
        }
        sb.Append("</section>\n");
        return sb.ToString();
    }

    public static string Build(SeenInRealUse.Report report, string? projectName, Func<string?, string> esc, Func<string, string?, string?, string, string> buildHtml) =>
        buildHtml("API Quality Review: Seen in real use", projectName, $"Generated: {report.GeneratedAt:yyyy-MM-dd HH:mm} UTC", Section(report, esc));
}
