using BirkNext.TestPlanning;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>One project document on the Change Review page: its history, the version it is compared with, and whether it changed since.</summary>
/// <param name="Baseline">The version the current one is compared with: the reviewed version, else the first version of the document.</param>
/// <param name="Reviewed">The accepted reviewed version, when a reader accepted one.</param>
public sealed record ChangeReviewItem(ArtifactHistory History, ArtifactContentVersion Baseline, ReviewedDocument? Reviewed)
{
    public ArtifactContentVersion Current => History.Current;
    public bool Changed => !string.Equals(Current.Fingerprint, Baseline.Fingerprint, StringComparison.Ordinal);
    public string Key => History.Key;
    public string Path => History.Path;
    public string Name => System.IO.Path.GetFileName(History.Path.Replace('\\', '/'));
}

/// <summary>
/// Change Review (2026-12-06): which of a project's documents changed since the version last reviewed. The first version of a document is its
/// silent baseline: an import never asks for a review of what was there from the start, only of what changed afterwards. Pure.
/// </summary>
public static class ChangeReviewPresentation
{
    /// <summary>The document kinds the explorers show, in the order the page lists them.</summary>
    public static readonly string[] Roles = ["Specification", "Plan", "Task", "DataModel", "Constitution"];

    public static IReadOnlyList<ChangeReviewItem> Items(SddLifecycleState state, string? projectName, ChangeReviewBaselines? baselines)
    {
        if (string.IsNullOrWhiteSpace(projectName)) return [];
        var reviewed = (baselines?.Documents ?? []).GroupBy(d => d.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        return [.. ArtifactLogicalIdentity.Histories(state)
            .Where(h => Roles.Contains(h.Role, StringComparer.Ordinal) && string.Equals(ProjectOf(h), projectName, StringComparison.OrdinalIgnoreCase))
            .Where(h => h.Versions.Count > 0 && h.LatestRevision.HasDocument)
            .Select(h =>
            {
                var r = reviewed.GetValueOrDefault(h.Key);
                var baseline = r is null ? null : h.Versions.FirstOrDefault(v => string.Equals(v.Fingerprint, r.Fingerprint, StringComparison.Ordinal));
                return new ChangeReviewItem(h, baseline ?? h.Versions[0], r);
            })
            .OrderByDescending(i => i.Changed)
            .ThenBy(i => Array.IndexOf(Roles, i.History.Role))
            .ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase)];
    }

    public static string ProjectOf(ArtifactHistory h) => h.Key.Split('|') is { Length: > 1 } parts ? parts[1] : "";

    public static string RoleLabel(string role) => role switch
    {
        "Task" => "Tasks",
        "DataModel" => "Data model",
        _ => role,
    };

    /// <summary>The explorer that shows a document kind.</summary>
    public static string ExplorerOf(string role) => role switch
    {
        "Specification" => "specification-explorer",
        "Plan" => "plan-explorer",
        "Task" => "task-explorer",
        "DataModel" => "data-model-explorer",
        "Constitution" => "constitution-explorer",
        _ => "document-explorer",
    };

    /// <summary>«v1 → v3»: the version compared with and the current one.</summary>
    public static string VersionLine(ChangeReviewItem i) => i.Changed ? $"v{i.Baseline.Version} → v{i.Current.Version}" : $"v{i.Current.Version}";
}
