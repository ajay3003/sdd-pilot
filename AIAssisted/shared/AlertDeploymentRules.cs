using System.Text.RegularExpressions;
using BirkNext.SourceDomains;

namespace BirkNext.InfrastructureReview;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-15 (user approved, from the MU receiver audit): I-ALERT «Alert defined in the repo but not deployed». Generic: an app repository
// describes alerts (KQL queries, alert-rule or workbook JSON; read by Source Analysis into AlertDefinitionFacts) for a service, and the imported
// infrastructure code has no alert rule (scheduled query, metric or log alert) that names that service, its container app or its log category.
//   · Infrastructure code with alert rules, none for the service → Attention (Medium): «Alerts are described but not found in the infrastructure code».
//   · Infrastructure code without any alert rule, or none imported → Limit: the platform team may deploy them elsewhere (the set is partial).
//   · Described and deployed → nothing.
// Names only, never a query body. Production is never shown: the infrastructure is filtered by InfrastructureProduction.Hide, and the reader never
// takes a production file. Pure: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The alert definitions of one analysed app repository (null facts = analysed before alert files were read).</summary>
public sealed record AlertDefinitionSource(string Archive, AlertDefinitionFacts? Facts);

/// <summary>The I-ALERT result: the findings, how many definitions were compared, and why nothing could be compared (a limit), if so.</summary>
public sealed record AlertDeploymentResult(IReadOnlyList<InfraFinding> Findings, int Definitions, string? NotChecked);

public static class AlertDeployment
{
    public const string RuleId = "I-ALERT";
    public const string Title = "Alerts are described but not found in the infrastructure code";
    public const string Elsewhere = "The platform team may deploy them elsewhere.";
    public const string Fix = "Ask the platform team where these alerts are deployed";
    public const string NotRead = "The app repositories were analysed before alert files were read: import them again to compare alerts.";

    private static readonly HashSet<string> AlertTypes = new(StringComparer.Ordinal) { "azurerm_monitor_action_group", "azurerm_monitor_activity_log_alert", "azurerm_monitor_smart_detector_alert_rule" };

    /// <summary>Words that never identify a service on their own (naming conventions, environments, regions, resource kinds).</summary>
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "alr", "alert", "alerts", "alerting", "rule", "rules", "query", "queries", "ca", "app", "apps", "env", "environment", "location", "short", "each", "key", "var",
        "local", "locals", "nwe", "weu", "neu", "dev", "qa", "test", "prod", "tt02", "monitor", "metric", "scheduled", "log", "logs", "the", "and", "api", "service",
        "services", "adapter", "worker", "function", "func", "web", "repository", "docs", "names", "name", "ag", "rg", "law", "appi", "workbook", "v2",
    };

    /// <summary>Whether a resource is an alert rule (or the action group it notifies).</summary>
    public static bool IsAlert(InfrastructureResource r) =>
        r.Kind == "resource" && (InfrastructureIdentity.Kind(r) == InfrastructureResourceKind.Alert || AlertTypes.Contains(r.ResourceType));

    /// <summary>The words a name identifies by: each part («skole», «adapter») that is not a convention word, and the parts joined («skoleadapter»).
    /// «${var.environment}» and «&lt;env&gt;» placeholders are left out; camelCase is split («MeldingsutvekslerReceiver» → meldingsutveksler, receiver).</summary>
    public static IReadOnlyList<string> Keys(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return [];
        var raw = Regex.Replace(name, @"\$\{[^}]*\}|<[^>]*>", " ");
        raw = Regex.Replace(raw, "([a-z0-9])([A-Z])", "$1 $2");
        var parts = Regex.Split(raw.ToLowerInvariant(), "[^a-z0-9æøå]+").Where(p => p.Length >= 3 && !p.All(char.IsDigit)).ToList();
        var keys = parts.Where(p => !Stop.Contains(p)).ToList();
        var joined = string.Concat(keys);
        if (keys.Count > 1) keys.Add(joined);
        return [.. keys.Distinct(StringComparer.Ordinal)];
    }

    public static AlertDeploymentResult Analyze(IReadOnlyList<AlertDefinitionSource>? sources, InfrastructureEvidence? infrastructure)
    {
        var read = (sources ?? []).Where(s => s.Facts is not null).ToList();
        if (read.Count == 0)
            return new([], 0, (sources ?? []).Count > 0 ? NotRead : null);
        var services = read.SelectMany(s => s.Facts!.Definitions.Where(d => !InfrastructureProduction.Marked(d.File)).Select(d => (s.Archive, Definition: d)))
            .GroupBy(x => x.Definition.Service, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Service: g.Key, Archive: g.First().Archive, Definitions: g.Select(x => x.Definition).DistinctBy(d => d.File, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderBy(g => g.Service, StringComparer.OrdinalIgnoreCase).ToList();
        var count = services.Sum(s => s.Definitions.Count);
        if (services.Count == 0) return new([], 0, null);

        var i = infrastructure is null ? null : InfrastructureProduction.Hide(infrastructure);
        var alerts = i?.Resources.Where(IsAlert).ToList() ?? [];
        // A word every alert rule carries («m2lb», the organisation prefix) identifies none of them.
        var perResource = alerts.Select(r => (Resource: r, Keys: ResourceKeys(r).ToHashSet(StringComparer.Ordinal))).ToList();
        var common = perResource.Count > 1 ? perResource.Select(x => x.Keys).Aggregate((a, b) => [.. a.Intersect(b)]) : [];
        var findings = new List<InfraFinding>();
        foreach (var (service, archive, definitions) in services)
        {
            var keys = definitions.SelectMany(d => d.Identities.Append(d.Service)).SelectMany(Keys).Where(k => !common.Contains(k)).ToHashSet(StringComparer.Ordinal);
            var evidence = definitions.Take(12).Select(d => new InfraEvidence(d.File, d.Line, $"{d.Kind}: {d.Name} ({archive})")).ToList();
            var names = string.Join(", ", definitions.Take(3).Select(d => d.Name)) + (definitions.Count > 3 ? $" and {definitions.Count - 3} more" : "");
            if (i is null || i.Resources.Count == 0 || alerts.Count == 0)
            {
                findings.Add(new InfraFinding
                {
                    Id = $"alerts:{service}", Check = InfraCheck.Alerts, Environments = [InfrastructureReviewNames.NotTied], Subject = service, Outcome = InfraOutcome.Limit,
                    State = "Not compared", Title = $"{service}: alerts not compared",
                    Explanation = (i is null || i.Resources.Count == 0 ? "No infrastructure code is imported" : "The imported infrastructure code declares no alert rule")
                        + $", so {Plural(definitions.Count, "alert definition")} of {service} ({names}) cannot be compared. {Elsewhere}",
                    WhatToDo = $"{Fix}, or import the infrastructure code that holds them.", Evidence = evidence,
                });
                continue;
            }
            var match = perResource.FirstOrDefault(x => x.Keys.Except(common).Any(keys.Contains));
            if (match.Resource is not null) continue;
            findings.Add(new InfraFinding
            {
                Id = $"alerts:{service}", Check = InfraCheck.Alerts, Environments = [InfrastructureReviewNames.NotTied], Subject = service, Outcome = InfraOutcome.Attention,
                State = "Not in the code", Title = $"{service}: {Title.ToLowerInvariant()}",
                Explanation = $"{service} describes {Plural(definitions.Count, "alert definition")} ({names}), but none of the {Plural(alerts.Count, "alert rule")} in the infrastructure code names it. {Elsewhere}",
                WhatToDo = $"{Fix}, or add them to the infrastructure code.",
                Declared = [.. alerts.Take(6).Select(a => a.DeclaredName ?? a.LogicalName)],
                Evidence = [.. evidence, .. alerts.Take(6).Select(a => new InfraEvidence(a.File, a.Line, $"Alert rule in the code: {a.LogicalName}"))],
            });
        }
        return new(findings, count, null);
    }

    // Not the file name: several alert rules in one file («alerts_billing.tf») would all carry its words.
    private static IEnumerable<string> ResourceKeys(InfrastructureResource r) =>
        Keys(r.LogicalName).Concat(Keys(r.DeclaredName)).Concat(r.EnvironmentNames.SelectMany(n => Keys(n.Name)));

    private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
}
