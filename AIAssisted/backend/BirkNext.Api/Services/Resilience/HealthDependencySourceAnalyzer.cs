using System.Text.RegularExpressions;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Integrations;
using BirkNext.Resilience;

namespace BirkNext.Api.Services.Resilience;

/// <summary>
/// R-HDEP: compares a host project's ready endpoint with dependency categories registered in that project. This is a source heuristic, so it
/// reports only missing coverage evidence; it never calls a dependency or asserts runtime health.
/// </summary>
public static class HealthDependencySourceAnalyzer
{
    private static readonly Regex ReadyEndpoint = new(@"\bMapHealthChecks\s*\([^\r\n)]*(?:ready|readiness)[^\r\n)]*\)|\bMapM2LbHealthEndpoints\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ProjectFile = new(@"\.csproj$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<HealthDependencyEvidence> Analyze(IqrSourceArchiveReader.Workspace workspace)
    {
        var code = workspace.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !IsTest(f.Path)).ToList();
        var projects = workspace.Files.Where(f => ProjectFile.IsMatch(f.Path)).Select(f => DirectoryOf(Normalize(f.Path))).ToList();
        var results = new List<HealthDependencyEvidence>();

        foreach (var endpointFile in code)
        {
            var endpointMatches = ReadyEndpoint.Matches(endpointFile.Content);
            if (endpointMatches.Count == 0) continue;

            var projectRoot = projects.Where(root => IsUnder(Normalize(endpointFile.Path), root)).OrderByDescending(root => root.Length).FirstOrDefault();
            var projectFiles = projectRoot is null
                ? workspace.Files.Where(f => DirectoryOf(Normalize(f.Path)) == DirectoryOf(Normalize(endpointFile.Path))).ToList()
                : workspace.Files.Where(f => IsUnder(Normalize(f.Path), projectRoot)).ToList();
            var projectCode = projectFiles.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToList();
            var projectText = string.Join("\n", projectCode.Select(f => f.Content));
            var dependencies = DetectDependencies(projectText);
            if (dependencies.Count == 0) continue;

            var checks = DetectChecks(projectText);
            if (dependencies.Any(checks.Contains)) continue;
            var missing = dependencies.ToArray();

            var documentedLimit = HasDeliberatePauseExclusion(projectFiles);
            foreach (Match match in endpointMatches)
            {
                var line = 1 + endpointFile.Content.Take(match.Index).Count(c => c == '\n');
                var endpoint = match.Value.Contains("MapM2LbHealthEndpoints", StringComparison.OrdinalIgnoreCase)
                    ? "MapM2LbHealthEndpoints"
                    : Regex.Match(match.Value, "['\"](?<path>[^'\"]+)['\"]").Groups["path"].Value;
                if (string.IsNullOrWhiteSpace(endpoint)) endpoint = "ready health endpoint";
                results.Add(new HealthDependencyEvidence(endpoint, missing, Normalize(endpointFile.Path), line,
                    documentedLimit ? "The service intentionally pauses its listeners on dependency outage and exposes that state through monitoring or alerts." : null));
            }
        }

        return results.DistinctBy(r => (r.File, r.Line, r.Endpoint)).ToArray();
    }

    private static HashSet<string> DetectDependencies(string text)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Regex.IsMatch(text, @"\b(?:AddDbContext|DbContext|UseSqlServer|UseNpgsql|SqlConnection)\b", RegexOptions.IgnoreCase)) found.Add("database");
        if (Regex.IsMatch(text, @"\b(?:ServiceBusClient|ServiceBusSender|ServiceBusProcessor|ServiceBusReceiver)\b", RegexOptions.IgnoreCase)) found.Add("Service Bus");
        if (Regex.IsMatch(text, @"\b(?:EventHubProducerClient|EventHubConsumerClient|EventProcessorClient)\b", RegexOptions.IgnoreCase)) found.Add("Event Hub");
        if (Regex.IsMatch(text, @"\b(?:BlobServiceClient|BlobContainerClient|BlobClient)\b", RegexOptions.IgnoreCase)) found.Add("Blob storage");
        if (Regex.IsMatch(text, @"\bAddHttpClient\b|\bHttpClient\b", RegexOptions.IgnoreCase)) found.Add("HTTP services");
        return found;
    }

    private static HashSet<string> DetectChecks(string text)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Regex.IsMatch(text, @"\b(?:AddDbContextCheck|AddSqlServer|DbContextHealthCheck|SqlServerHealthCheck|DatabaseHealthCheck)\b", RegexOptions.IgnoreCase)) found.Add("database");
        if (Regex.IsMatch(text, @"\b(?:AddAzureServiceBus|ServiceBusHealthCheck|ServiceBusDependencyCheck)\b", RegexOptions.IgnoreCase)) found.Add("Service Bus");
        if (Regex.IsMatch(text, @"\b(?:AddEventHub|EventHubHealthCheck|EventHubDependencyCheck)\b", RegexOptions.IgnoreCase)) found.Add("Event Hub");
        if (Regex.IsMatch(text, @"\b(?:AddAzureBlob|BlobHealthCheck|BlobDependencyCheck)\b", RegexOptions.IgnoreCase)) found.Add("Blob storage");
        if (Regex.IsMatch(text, @"\b(?:AddUrlGroup|HttpHealthCheck|HttpDependencyCheck)\b", RegexOptions.IgnoreCase)) found.Add("HTTP services");

        foreach (Match check in Regex.Matches(text, @"\bAddCheck\s*<(?<type>[^>]+)>"))
        {
            var type = check.Groups["type"].Value;
            if (type.Contains("Sql", StringComparison.OrdinalIgnoreCase) || type.Contains("Db", StringComparison.OrdinalIgnoreCase)) found.Add("database");
            if (type.Contains("ServiceBus", StringComparison.OrdinalIgnoreCase)) found.Add("Service Bus");
            if (type.Contains("EventHub", StringComparison.OrdinalIgnoreCase)) found.Add("Event Hub");
            if (type.Contains("Blob", StringComparison.OrdinalIgnoreCase)) found.Add("Blob storage");
            if (type.Contains("Http", StringComparison.OrdinalIgnoreCase)) found.Add("HTTP services");
        }
        return found;
    }

    private static bool HasDeliberatePauseExclusion(IReadOnlyList<SourceFile> files)
    {
        var text = string.Join("\n", files.Where(f => f.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).Select(f => f.Content));
        var documented = Regex.IsMatch(text, @"(?:health|readiness|ready)[^\r\n]{0,120}(?:deliberat|intention|exclude)[^\r\n]{0,160}(?:pause|listener|monitor|alert)|(?:deliberat|intention)[^\r\n]{0,120}(?:health|readiness|ready)[^\r\n]{0,160}(?:pause|listener|monitor|alert)", RegexOptions.IgnoreCase);
        var explicitBoundary = Regex.IsMatch(text, @"(?:readiness|ready)[^\r\n]{0,180}\bonly\b[^\r\n]{0,120}\bnever\b", RegexOptions.IgnoreCase)
            && Regex.IsMatch(text, @"\b(?:pause|paused|pauses)\b", RegexOptions.IgnoreCase)
            && Regex.IsMatch(text, @"\b(?:monitor|monitoring|alert|alerts)\b", RegexOptions.IgnoreCase);
        return documented || explicitBoundary;
    }

    private static bool IsTest(string path) => Regex.IsMatch(path, @"(^|[/\\])(?:test|tests|testdata)([/\\]|$)|\.tests?\.cs$", RegexOptions.IgnoreCase);
    private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');
    private static string DirectoryOf(string path) => path.LastIndexOf('/') is var at and >= 0 ? path[..at] : "";
    private static bool IsUnder(string path, string root) => path.StartsWith(root.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);
}
