using System.Text.RegularExpressions;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.SourceAnalysis.Evidence;

/// <summary>
/// 2026-12-15 (I-ALERT «Alert defined in the repo but not deployed»): reads the alert and monitoring definitions an app repository describes —
/// KQL queries (*.kql), alert-rule JSON and workbook JSON under a folder named alerts, alerting or monitoring (or a JSON file named for alerts or
/// a workbook under docs). Keeps names and identities only: the service folder the files belong to, and the container app names, log categories
/// and role names the queries filter on. A query body is never kept. Production files are never read. Generic: no project or service names.
/// </summary>
internal static partial class AlertDefinitionReader
{
    public const int MaxDefinitions = 200;

    private static readonly HashSet<string> MarkerFolders = new(StringComparer.OrdinalIgnoreCase) { "alerts", "alert", "alerting", "monitoring", "workbooks" };
    private static readonly HashSet<string> SkipFolders = new(StringComparer.OrdinalIgnoreCase) { "docs", "doc", "documentation", "ops", "operations", "src", "infra", "deploy" };

    [GeneratedRegex(@"(?i)(?:ContainerAppName(?:_s)?|AppRoleName|cloud_RoleName|ServiceName|AppName)\s*(?:==|=~|has)\s*""([^""]{2,80})""")]
    private static partial Regex FilteredName();

    [GeneratedRegex(@"(?i)\blet\s+(?:app|appName|containerApp|service|serviceName|role)\s*=\s*""([^""]{2,80})""")]
    private static partial Regex LetName();

    [GeneratedRegex(@"(?i)CategoryName""?\]?\s*(?:==|=~|has|startswith)\s*""([^""]{2,120})""")]
    private static partial Regex Category();

    /// <summary>Whether a path holds an alert definition the reader takes.</summary>
    public static bool IsDefinition(string path)
    {
        var p = path.Replace('\\', '/');
        var segments = p.Split('/');
        var name = segments[^1];
        var extension = System.IO.Path.GetExtension(name).ToLowerInvariant();
        var inMarker = segments[..^1].Any(MarkerFolders.Contains);
        if (extension == ".kql") return inMarker || Regex.IsMatch(name, @"(?i)alert");
        if (extension == ".json")
            return inMarker && Regex.IsMatch(name, @"(?i)alert|workbook|monitor|rule")
                || segments[..^1].Any(s => s.Equals("docs", StringComparison.OrdinalIgnoreCase)) && Regex.IsMatch(name, @"(?i)^(alerts?|workbook)[-_.]");
        return false;
    }

    /// <summary>The service the definition belongs to: the folder above the first docs/alerts/monitoring folder, else the repository («(repository)»).</summary>
    public static string ServiceOf(string path)
    {
        var segments = path.Replace('\\', '/').Split('/')[..^1];
        var at = Array.FindIndex(segments, MarkerFolders.Contains);
        if (at < 0) at = segments.Length;
        // Walk back over docs/, src/ … to the folder that names the service («Orders/docs/alerts» → Orders).
        for (var i = at - 1; i >= 0; i--)
            if (!SkipFolders.Contains(segments[i]) && !MarkerFolders.Contains(segments[i])) return segments[i];
        return "(repository)";
    }

    public static AlertDefinitionFacts Read(IEnumerable<EvidenceFile> files)
    {
        var facts = new AlertDefinitionFacts();
        foreach (var file in files.Where(f => IsDefinition(f.Path)).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            if (facts.Definitions.Count >= MaxDefinitions) break;
            if (InfrastructureProduction.Marked(file.Path) || InfrastructureProduction.MarkedSettingsFile(file.Path)) continue;
            var service = ServiceOf(file.Path);
            var name = System.IO.Path.GetFileNameWithoutExtension(file.Path);
            var kind = file.Path.EndsWith(".kql", StringComparison.OrdinalIgnoreCase) ? "Query"
                : Regex.IsMatch(name, "(?i)workbook") ? "Workbook" : "Alert rules";
            var identities = new List<string> { service };
            foreach (Match m in FilteredName().Matches(file.Content)) identities.Add(m.Groups[1].Value);
            foreach (Match m in LetName().Matches(file.Content)) identities.Add(m.Groups[1].Value);
            foreach (Match m in Category().Matches(file.Content)) identities.Add(m.Groups[1].Value);
            facts.Definitions.Add(new AlertDefinitionFile(SourceEvidenceRedaction.Safe(service), kind, SourceEvidenceRedaction.Safe(name), SourceEvidenceRedaction.Safe(file.Path), 1)
            {
                Identities = [.. identities.Where(i => !InfrastructureProduction.Marked(i)).Select(SourceEvidenceRedaction.Safe).Distinct(StringComparer.OrdinalIgnoreCase).Take(12)],
            });
        }
        return facts;
    }
}
