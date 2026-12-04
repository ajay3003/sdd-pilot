using System.Text;
using BirkNext.ApiReview;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// HTML export of the API Quality Review: target environment snapshot, API services and access mode, contract versions (hashes),
/// coverage, per-target operations and checks (incl. Not Tested / Blocked states), findings table, manual review items and
/// limitations. The report model carries no secrets, so nothing has to be redacted here.
/// </summary>
public static class ApiReviewExport
{
    public static string Build(ApiReviewReport report, string? projectName, Func<string[], IEnumerable<string[]>, string> table, Func<string, string> badge, Func<string?, string> esc,
        Func<string, string?, string?, string, string> buildHtml, ApiFuzzingReport? fuzzing = null, string? seenInRealUseSection = null)
    {
        var sb = new StringBuilder();
        var env = report.Environment;
        sb.Append("<section class=\"block\"><h2>Target Environment</h2><dl>");
        sb.Append($"<dt>Environment</dt><dd>{esc(env.Name)} ({esc(env.EnvironmentType)})</dd>");
        sb.Append($"<dt>Environment ID</dt><dd>{esc(env.EnvironmentId)}</dd>");
        sb.Append($"<dt>Target URL</dt><dd>{esc(env.TargetUrl)}</dd>");
        sb.Append($"<dt>Authenticated testing method</dt><dd>{esc(env.AuthenticatedTestingMethod.ToString())}</dd>");
        sb.Append($"<dt>Access</dt><dd>{esc(AccessLabel(report))}</dd>");
        if (report.Safety is { } safety)
            sb.Append($"<dt>Environment safety (backend)</dt><dd>{esc(ApiFuzzingPresentation.SafetyLabel(safety.State))} — {esc(safety.Reason)}</dd>");
        sb.Append($"<dt>Policy</dt><dd>{(report.Policy.ReadOnly ? "Read-only" : "")}; error probes {(report.Policy.ErrorHandlingProbes && !env.IsProduction && report.Safety is not { ProductionLike: true } ? "enabled" : "disabled")}; response time {esc(report.Policy.LatencyPolicyText)}{(report.Policy.LatencySource is { } src ? $" ({esc(src)})" : "")}; REST payload warning &gt; {esc(ApiReviewPolicy.Bytes(report.Policy.RestPayloadThreshold))}{(report.Policy.GraphQlPayloadWarningBytes is { } gql ? $"; GraphQL payload warning &gt; {esc(ApiReviewPolicy.Bytes(gql))}" : "")} — thresholds captured when the review ran</dd>");
        foreach (var (label, value) in ApiReviewPresentation.PerformancePolicy(report.Policy))
            sb.Append($"<dt>Performance policy · {esc(label)}</dt><dd>{esc(value)}</dd>");
        sb.Append($"<dt>Started / generated</dt><dd>{report.StartedAt:u} / {report.GeneratedAt:u}</dd></dl></section>\n");

        // The page's result model: automated review, outcome, coverage (with its classified reasons) and manual review — four facts.
        var outcome = ApiReviewPostRunPresentation.Outcome(report);
        var limitations = ApiReviewPostRunPresentation.Limitations(report);
        sb.Append("<section class=\"block\"><h2>Review result</h2>");
        sb.Append($"<p><strong>{esc(ApiReviewPostRunPresentation.Headline(outcome, limitations))}</strong></p><dl>");
        sb.Append($"<dt>Automated review</dt><dd>{esc(outcome.Execution)}</dd>");
        sb.Append($"<dt>Review outcome</dt><dd>{esc(outcome.Assessment)} ({outcome.LogicalIssues} logical issues · {outcome.SourceFindings} source findings)</dd>");
        sb.Append($"<dt>Coverage</dt><dd>{esc(outcome.Coverage)}</dd>");
        // The same per-domain coverage rows as the page; gaps are coverage, never findings.
        foreach (var row in ApiReviewPostRunPresentation.Coverage(report))
            sb.Append($"<dt>Coverage · {esc(row.Domain)}</dt><dd>{esc(row.State)}</dd>");
        sb.Append($"<dt>Performance scope</dt><dd>{esc(ApiReviewPostRunPresentation.PerformanceScope)}</dd>");
        foreach (var limitation in limitations)
            sb.Append($"<dt>Coverage gap · {esc(limitation.Category)}</dt><dd>{esc(limitation.Title)} — {esc(limitation.Reason)}</dd>");
        sb.Append($"<dt>Manual review</dt><dd>{esc(outcome.ManualReview)} (residual obligations, not findings). {esc(ApiReviewPostRunPresentation.ManualReviewAreasNote)}</dd>");
        sb.Append($"<dt>Read-only requests executed</dt><dd>{outcome.RequestsExecuted} across {outcome.ServicesReviewed}/{outcome.Services} services</dd></dl></section>\n");

        var c = report.Coverage;
        sb.Append("<div class=\"kpi-row\">");
        sb.Append(Kpi(report.RestServices.ToString(), "REST services")).Append(Kpi(report.GraphQlServices.ToString(), "GraphQL services"));
        sb.Append(Kpi($"{c.RestOperationsReviewed} / {c.RestOperationsTotal}", "REST operations reviewed")).Append(Kpi(c.GraphQlOperationsObserved.ToString(), "GraphQL observed operations"));
        // Same wording as the page: compatibility that never ran is "Not assessed", never "0 / N".
        var gqlCounts = report.Targets.Where(t => t.Target.ApiType == ApiReviewTargetType.GraphQl).Select(ApiReviewPresentation.GraphQlCounts).Where(x => x.Observed > 0).ToList();
        if (gqlCounts.Count > 0)
            sb.Append(Kpi(gqlCounts.Any(x => x.CompatibilityAssessed) ? $"{gqlCounts.Sum(x => x.Compatible)} compatible · {gqlCounts.Sum(x => x.Incompatible)} incompatible" : "Not assessed", "GraphQL client/server compatibility"));
        sb.Append(Kpi(c.ContractChecks.ToString(), "Contract checks")).Append(Kpi(c.SecurityChecks.ToString(), "Security checks"));
        sb.Append(Kpi($"{c.AuthenticatedExecuted} / {c.AuthenticatedPlanned}", "Authenticated targets")).Append(Kpi($"{c.PublicExecuted} / {c.PublicPlanned}", "Public targets"));
        sb.Append(Kpi(c.TargetsBlocked.ToString(), "Blocked targets"));
        sb.Append("</div>\n");

        sb.Append("<section class=\"block\"><h2>API services</h2>");
        // The page's service rows (ApiReviewPostRunPresentation.Services), so the export states the same review state and contract/schema facts.
        var serviceRows = ApiReviewPostRunPresentation.Services(report);
        sb.Append(table(["Service", "Type", "Endpoint", "Source", "Access", "Review state", "Contract / schema", "Findings"], serviceRows.Select(row => new[]
        {
            esc(row.Result.Target.ServiceName), esc(row.Type), esc(row.Result.Target.Url), esc(row.Result.Target.Source.ToString()), esc(row.Access),
            esc(row.ReviewState),
            esc(row.ContractOrSchema + (row.Result.Contract is { Version: { } version } ? $" · version {version}" : "") + (row.Result.Contract is { Hash: { } hash } ? $" · hash {hash}" : "")),
            esc(row.Result.FindingCount is null ? "Not assessed" : row.Result.FindingCount.Value.ToString()),
        })));
        sb.Append("</section>\n");

        foreach (var t in report.Targets)
        {
            sb.Append($"<section class=\"block\"><h2>{esc(t.Target.ServiceName)} <small>({esc(t.Target.ApiType.ToString())} · {esc(t.Target.Url)})</small></h2>");
            sb.Append($"<p><strong>Access:</strong> {esc(t.AccessMode.ToString())} — {esc(t.AccessReason)}{(t.RequiredAction is null ? "" : $" <strong>Action:</strong> {esc(t.RequiredAction)}")}</p>");
            if (t.Contract is { } contract)
                sb.Append($"<p><strong>{esc(contract.Kind)}:</strong> {esc(contract.Status.ToString())}{(contract.Version is null ? "" : $" · version {esc(contract.Version)}")}{(contract.Hash is null ? "" : $" · hash {esc(contract.Hash)}")} · {esc(contract.Note)}</p>");
            var isGraphQl = t.Target.ApiType == ApiReviewTargetType.GraphQl;
            // GraphQL: the review's own requests and the observed inventory are separate sets, each listed once.
            var requestRows = isGraphQl ? t.Operations.Where(o => o.Executed).ToList() : t.Operations;
            if (requestRows.Count > 0)
            {
                sb.Append(table(["Operation", "Access", "Executed", "Status", "Content type", "Latency", "Payload size", "Result", "Contract", "Note"], requestRows.Select(o =>
                {
                    var payload = ApiReviewEvidencePresentation.PayloadSize(o);
                    return new[]
                    {
                        esc(o.Display), esc(o.AccessMode.ToString()), o.Executed ? "yes" : "no", o.Executed ? o.StatusCode.ToString() : "—", esc(o.ContentType ?? "—"),
                        o.ElapsedMs is { } ms ? $"{ms:0} ms" : "—", esc(payload.Secondary is null ? payload.Primary : $"{payload.Primary} ({payload.Secondary})"), badge(ApiReviewStatusLabels.ResultLabel(o.Result)), esc(o.ContractMatched is null ? "—" : o.ContractMatched.Value ? "matched" : "not documented"), esc(o.Note ?? ""),
                    };
                })));
                // Detailed body evidence only where it matters: encoded responses and bodies that could not be evaluated.
                var bodies = requestRows.Where(o => o.Body is { } b && (b.ContentEncoding is not null || b.Decoding is not (ApiResponseBodyDecoding.NotEncoded or ApiResponseBodyDecoding.NoBody) || !b.Inspected)).ToList();
                if (bodies.Count > 0)
                    sb.Append("<h3>Response body evidence</h3>").Append(table(["Operation", "Content encoding", "Transfer size", "Decoded payload", "Decoding", "Payload evaluation basis", "Reason"], bodies.Select(o =>
                    {
                        var b = o.Body!;
                        return new[]
                        {
                            esc(o.Display), esc(b.ContentEncoding ?? "none"), b.TransferBytes is { } t ? $"{t.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes" : "unknown",
                            b.DecodedBytes is { } d ? $"{(b.DecodedBytesIsLowerBound ? "at least " : "")}{d.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes" : "unknown", esc(ApiReviewEvidencePresentation.DecodingLabel(b.Decoding)),
                            esc(ApiReviewEvidencePresentation.PayloadBasis(b)), esc(b.Reason ?? ""),
                        };
                    })));
            }
            if (t.AuthenticationEnforcement is { } enforcement)
                sb.Append($"<p><strong>Authentication enforcement:</strong> {badge(ApiFuzzingPresentation.EnforcementLabel(enforcement.Status))} {esc(enforcement.Probe ?? "")} — {esc(enforcement.Reason)}{(enforcement.Evidence.Count > 0 ? " (" + esc(string.Join("; ", enforcement.Evidence)) + ")" : "")}. Authorization is not assessed.</p>");
            sb.Append(RuntimeSecurityExport.DocumentationAndCors(t, table, badge, esc));
            if (t.SecurityHeaders.Count > 0)
                sb.Append("<h3>Security headers vs Target Environment expectations</h3>").Append(table(["Header", "Expected", "Observed", "Result", "Note"], t.SecurityHeaders.Select(h => new[]
                {
                    esc(h.Header), h.Expected ? "yes" : "no", esc(h.Present ? h.ObservedValue ?? "present" : "absent"), badge(ApiFuzzingPresentation.HeaderResultLabel(h.Result)), esc(h.Note),
                })));
            var checks = t.Checks.Concat(t.Operations.SelectMany(o => o.Checks.Select(ch => ch with { Title = $"{o.Display}: {ch.Title}" }))).ToList();
            if (checks.Count > 0)
                sb.Append(table(["Area", "Check", "Result", "Detail", "Evidence"], checks.Select(ch => new[] { esc(ApiReviewStatusLabels.AreaLabel(ch.Area)), esc(ch.Title), badge(ApiReviewEvidencePresentation.CheckLabel(ch, report.Policy)), esc(ch.Detail), esc(string.Join("; ", ch.Evidence)) })));
            if (isGraphQl)
            {
                var counts = ApiReviewPresentation.GraphQlCounts(t);
                sb.Append($"<p><strong>Observed operations:</strong> {esc(counts.Summary)}</p>");
                if (t.GraphQlCompatibility is { Observed: > 0 } compat)
                {
                    // Client/server compatibility, apart from drift and from runtime.
                    sb.Append("<h3>GraphQL client/server compatibility</h3><dl>");
                    sb.Append($"<dt>Schema source</dt><dd>{esc(ApiReviewGraphQlCompatibilityPresentation.SchemaSourceLabel(compat))}{(compat.SchemaRetrievedAt is { } at ? $" (retrieved {at:u})" : "")}</dd>");
                    if (compat.RuntimeSchemaOutcome is { } runtimeOutcome) sb.Append($"<dt>Runtime introspection</dt><dd>{esc(runtimeOutcome)}</dd>");
                    if (t.GraphQlTechnology is { } technology)
                    {
                        sb.Append($"<dt>GraphQL server technology</dt><dd>{esc(ApiReviewGraphQlCompatibilityPresentation.TechnologyLabel(technology.Server))} {esc(ApiReviewGraphQlCompatibilityPresentation.SourceLabel(technology.Server.Source))}{(technology.Server.Evidence.Count > 0 ? " — " + esc(string.Join("; ", technology.Server.Evidence)) : "")}</dd>");
                        sb.Append($"<dt>GraphQL client technology</dt><dd>{esc(ApiReviewGraphQlCompatibilityPresentation.TechnologyLabel(technology.Client))} {esc(ApiReviewGraphQlCompatibilityPresentation.SourceLabel(technology.Client.Source))}{(technology.Client.Evidence.Count > 0 ? " — " + esc(string.Join("; ", technology.Client.Evidence)) : "")}</dd>");
                    }
                    if (ApiReviewGraphQlCompatibilityPresentation.ArtifactLabel(compat) is { } artifactLabel) sb.Append($"<dt>Schema artifact</dt><dd>{esc(artifactLabel)}</dd>");
                    if (compat.ConfiguredArtifactProblem is { } artifactProblem) sb.Append($"<dt>Schema artifact problem</dt><dd>{esc(artifactProblem)}</dd>");
                    sb.Append($"<dt>Observed operations</dt><dd>{compat.Observed}{(compat.HistoricalOnly > 0 ? $" ({compat.Current} current, {compat.HistoricalOnly} historical-only)" : "")}</dd>");
                    sb.Append($"<dt>Assessed</dt><dd>{compat.Assessed}</dd><dt>Compatible</dt><dd>{(compat.Assessed == 0 ? "—" : compat.Compatible)}</dd>");
                    sb.Append($"<dt>Incompatible</dt><dd>{(compat.Assessed == 0 ? "—" : compat.Incompatible)}</dd><dt>Not assessed</dt><dd>{compat.NotAssessed}</dd>");
                    sb.Append($"<dt>Contract coverage</dt><dd>{esc(ApiReviewGraphQlCompatibilityPresentation.Coverage(compat))}</dd></dl>");
                    if (compat.NotAssessedReason is { } reason) sb.Append($"<p><em>Not assessed: {esc(reason)}</em></p>");
                    sb.Append(table(["Operation", "Type", "Observations", "Runtime", "Contract", "Issues", "Last observed"], compat.Operations.Select(o => new[]
                    {
                        esc((o.OperationName ?? "(anonymous)") + (o.Historical ? " (historical)" : "")), esc(o.OperationType.ToString()), o.ObservationCount.ToString(),
                        esc(ApiReviewGraphQlCompatibilityPresentation.RuntimeLabel(o.OperationType)), badge(ApiReviewGraphQlCompatibilityPresentation.StatusLabel(o.Status)),
                        esc(o.Status == GraphQlCompatibilityStatus.Incompatible ? string.Join("; ", o.Issues.Select(i => $"{i.Code}: {i.Message}")) : o.NotAssessedReason ?? (o.DeprecatedUsage.Count > 0 ? "Observation: " + string.Join("; ", o.DeprecatedUsage) : "")),
                        esc(o.LastObservedAt?.ToString("u") ?? "—"),
                    })));
                    if (compat.SchemaChangeImpact.Count > 0)
                        sb.Append("<p><strong>Schema drift client impact:</strong></p><ul>" + string.Concat(compat.SchemaChangeImpact.Select(l => $"<li>{esc(l)}</li>")) + "</ul>");
                }
                else if (counts.Observed > 0)
                    sb.Append(table(["Observed operation", "Runtime", "Contract", "Note"], t.Operations.Where(o => !o.Executed).Select(o => new[] { esc(o.Display), "Not executed", "Not assessed", esc(o.Note ?? "") })));
            }
            sb.Append("</section>\n");
        }

        var issues = ApiReviewPresentation.LogicalIssues(report);
        if (issues.Count > 0)
        {
            sb.Append($"<section class=\"block\"><h2>Logical issues</h2><p>{issues.Count} logical issue{(issues.Count == 1 ? "" : "s")} from {report.Findings.Count} source finding{(report.Findings.Count == 1 ? "" : "s")}.</p>");
            sb.Append(table(["Severity", "Issue", "Endpoint", "Affects", "Source observations"], issues.Select(i => new[]
            {
                badge(i.Severity.ToString()), esc(i.Title), esc(i.Endpoint), esc(string.Join(", ", i.Affects)), i.Sources.Count.ToString(),
            })));
            sb.Append("</section>\n");
        }

        sb.Append("<section class=\"block\"><h2>Source findings</h2>");
        if (report.Findings.Count == 0) sb.Append("<p>No findings on the completed targets. Blocked/Not tested targets are not passes.</p>");
        else sb.Append(table(["Severity", "Type", "Endpoint / operation", "Check", "Check result", "Finding", "Evidence", "Recommendation", "Drift", "Standards references"], report.Findings.Select(f => new[]
        {
            badge(f.Severity.ToString()), esc(ApiReviewStatusLabels.AreaLabel(f.Type)), esc(f.Endpoint), esc(f.Check), esc(ApiReviewStatusLabels.FindingCheckLabel(f)), $"<strong>{esc(f.Title)}</strong><br/>{esc(f.Description)}",
            esc(string.Join("; ", f.Evidence)), esc(f.Recommendation), esc(f.Drift?.ToString() ?? "—"),
            esc(string.Join("; ", f.StandardsReferences.Select(r => $"{r.StandardName} {r.ReferenceId} ({r.MappingType}; {r.EvidenceScope})"))),
        })));
        sb.Append("</section>\n");

        if (fuzzing is not null && fuzzing.EnvironmentId == env.EnvironmentId) sb.Append(ApiFuzzingExport.Section(fuzzing, table, badge, esc));

        // Manual review as the page states it: areas (grouped obligations) with their individual obligations — never a second count.
        sb.Append($"<section class=\"block\"><h2>{esc(ApiReviewPostRunPresentation.ManualReviewLabel(report))}</h2><p>{esc(ApiReviewPostRunPresentation.ManualReviewAreasNote)}</p><ul>");
        foreach (var obligation in ApiReviewPresentation.ManualReviewObligations)
            sb.Append($"<li><strong>{esc(obligation.Area)}</strong>: {esc(string.Join("; ", obligation.Details))}</li>");
        sb.Append("</ul></section>\n");
        if (report.Limitations.Count > 0)
        {
            sb.Append("<section class=\"block\"><h2>Limitations</h2><ul>");
            foreach (var l in report.Limitations) sb.Append($"<li>{esc(l)}</li>");
            sb.Append("</ul></section>\n");
        }
        // Verdicts on calls the app made while a tester used it (Local HTTPS proxy), apart from the checks the review ran itself.
        if (seenInRealUseSection is not null) sb.Append(seenInRealUseSection);
        return buildHtml("API Quality Review Report", projectName, $"Target: {env.Name} ({env.EnvironmentType})  Generated: {report.GeneratedAt:yyyy-MM-dd HH:mm} UTC", sb.ToString());
    }

    public static string AccessLabel(ApiReviewReport report) => report.Access.AuthenticatedApi
        ? "Authenticated HTTP via Local HTTPS Proxy (read-only, gateway) + Public HTTP"
        : report.Environment.AuthenticatedTestingMethod == BirkNext.LocalHttpsProxy.AuthenticatedTestingMethod.ManualOnly ? "Public HTTP only (manual verification environment)" : "Public HTTP only (no authenticated API context)";

    private static string Kpi(string value, string label) => $"<div class=\"kpi\"><div class=\"kpi-value\">{value}</div><div class=\"kpi-label\">{label}</div></div>";
}
