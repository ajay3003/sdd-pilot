using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Technical Testing V3 (2026-11-28) — continuity of explicit Manuell/Teknisk/Begge decisions across imports of the SAME application.
/// <para>
/// Root cause of the defect: a decision is stored in the grouping document of (project key, specification path) under the scenario's candidate id.
/// Both are import-specific (every import is its own project key, and a candidate id is derived from the project key), so a newer import of the
/// same application started with no decisions. Nothing was lost — the earlier import's document is untouched — it was simply never read.
/// </para>
/// <para>
/// Contract (read-time, nothing is written or migrated):
/// <list type="bullet">
/// <item>Only imports of the same application (the discovery's <c>ApplicationKey</c>, the logical source identity chosen at import) are read;
/// never another application. A documents-only import has no application and inherits nothing.</item>
/// <item>Only EARLIER imports (older source version: the newest analyzed source member of the import's current discovery) — a historical import
/// never shows a decision made later in a newer import.</item>
/// <item>Only the same specification path; the decision is mapped by the scenario's project-independent <c>SourceIdentity</c> (for a specification
/// scenario: file + Given + When; never a title or a US/FR number alone) through the earlier import's stored discovery, then to exactly one
/// scenario of this import (identity or a former identity). None → NotInThisImport; several → Ambiguous (never guessed); identity unknown →
/// IdentityUnknown.</item>
/// <item>The newest decision per identity wins across earlier imports; an earlier «back to the suggestion» ends the chain (nothing is carried).</item>
/// <item>A decision made in this import always wins (<see cref="StoryGroupingEngine.TestKindDecision"/>).</item>
/// </list>
/// </para>
/// </summary>
public static class TestKindContinuityResolver
{
    private const string Historical = nameof(DiscoveryBasisKind.Historical);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>An import's view needed for continuity: its application, its source version time and its scenarios' identities.</summary>
    private sealed record ImportView(string ProjectKey, string? Application, DateTimeOffset? Version, IReadOnlyList<DiscoveredScenario> Candidates,
        IReadOnlyList<ScenarioDiscoveryResult> Results);

    public static async Task<StoryGroupingDocument> WithInheritedAsync(AppDbContext db, StoryGroupingDocument doc, string projectKey, string specificationPath, CancellationToken ct)
        => doc with { InheritedTestKinds = await ResolveAsync(db, projectKey, specificationPath, ct) };

    public static async Task<List<InheritedTestKindDecision>> ResolveAsync(AppDbContext db, string projectKey, string specificationPath, CancellationToken ct)
    {
        // Cheap checks first (no JSON): this import's application, then whether any earlier import of it has a decision document for this path.
        var application = await db.ScenarioDiscoveryResults.AsNoTracking()
            .Where(r => r.ProjectKey == projectKey && r.ApplicationKey != null && (r.BasisKind == null || r.BasisKind != Historical))
            .OrderByDescending(r => r.DiscoveredAt).Select(r => r.ApplicationKey).FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(application)) return [];
        var otherKeys = await db.ScenarioDiscoveryResults.AsNoTracking()
            .Where(r => r.ApplicationKey == application && r.ProjectKey != projectKey).Select(r => r.ProjectKey).Distinct().ToListAsync(ct);
        if (otherKeys.Count == 0) return [];
        var rows = await db.StoryGroupings.AsNoTracking().Where(r => otherKeys.Contains(r.ProjectKey) && r.SpecificationPath == specificationPath).ToListAsync(ct);
        var documents = rows.Select(r => (r.ProjectKey, Doc: ReadDocument(r.ContentJson))).Where(x => x.Doc is { TestKinds.Count: > 0 }).ToList();
        if (documents.Count == 0) return [];

        var current = await ViewAsync(db, projectKey, ct);
        if (current.Version is null || current.Application != application) return [];
        var earlier = new List<(ImportView View, StoryGroupingDocument Doc)>();
        foreach (var (key, d) in documents)
        {
            var view = await ViewAsync(db, key, ct);
            if (view.Application == application && view.Version is { } v && v < current.Version) earlier.Add((view, d!));
        }

        // The newest decision per source identity over the earlier imports (newer import first; within one document the last entry).
        var chosen = new Dictionary<string, (ScenarioTestKindDecision Decision, ImportView From)>(StringComparer.Ordinal);
        var unknown = new List<InheritedTestKindDecision>();
        foreach (var (view, d) in earlier.OrderByDescending(x => x.View.Version))
        {
            // V4 round 5: the decision's stored identity, else its candidate id resolved uniquely WITHIN this specification over every kept
            // discovery of that import (a candidate id of a one-document discovery is shared by the same scenario number in other documents).
            var resolved = d.TestKinds.Select(k => (Decision: k, Id: ScenarioDecisionIdentity.Resolve(k.ScenarioId, k.SourceIdentity, specificationPath, view.Results))).ToList();
            foreach (var (decision, id) in resolved.Where(x => x.Id.Identity is null).GroupBy(x => x.Decision.ScenarioId, StringComparer.Ordinal).Select(g => g.Last()))
                if (decision.Kind is { } k && !resolved.Any(x => x.Id.Identity is not null && x.Decision.ScenarioId == decision.ScenarioId))
                    unknown.Add(new(null, null, k, decision.Reason, decision.By, decision.At, view.ProjectKey, decision.ScenarioId,
                        id.State == ScenarioDecisionIdentity.State.Ambiguous ? TestKindContinuity.Ambiguous : TestKindContinuity.IdentityUnknown));
            // The newest decision per identity in this document (the same scenario may have been decided under several candidate ids).
            foreach (var (decision, id) in resolved.Where(x => x.Id.Identity is not null).GroupBy(x => x.Id.Identity!, StringComparer.Ordinal).Select(g => g.Last()))
                chosen.TryAdd(id.Identity!, (decision, view)); // newer import first: an older import never overrides it
        }

        var result = new List<InheritedTestKindDecision>();
        foreach (var (identity, (decision, from)) in chosen.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (decision.Kind is not { } kind) continue; // the newest earlier decision was «back to the suggestion»: nothing to carry
            // V4 round 5: ambiguity is about SCENARIOS (distinct identities), never about candidate ids — the same scenario has another candidate id in
            // each kept discovery of another selection. The carried decision names this import's scenario by its identity and the id of the newest result.
            var matches = current.Candidates.Where(c => c.SourceIdentity == identity || c.FormerIdentities.Contains(identity, StringComparer.Ordinal)).ToList();
            var scenarios = matches.Select(c => c.SourceIdentity).Distinct(StringComparer.Ordinal).ToList();
            var state = scenarios.Count switch { 1 => TestKindContinuity.Carried, 0 => TestKindContinuity.NotInThisImport, _ => TestKindContinuity.Ambiguous };
            result.Add(new(state == TestKindContinuity.Carried ? matches[0].CandidateId : null, state == TestKindContinuity.Carried ? scenarios[0] : identity, kind, decision.Reason,
                decision.By, decision.At, from.ProjectKey, decision.ScenarioId, state));
        }
        return [.. result, .. unknown];
    }

    /// <summary>An import's stored current discoveries (every kept scope, so a scenario of another specification scope is known too).</summary>
    private static async Task<ImportView> ViewAsync(AppDbContext db, string projectKey, CancellationToken ct)
    {
        var rows = await db.ScenarioDiscoveryResults.AsNoTracking().Where(r => r.ProjectKey == projectKey && (r.BasisKind == null || r.BasisKind != Historical))
            .OrderByDescending(r => r.DiscoveredAt).ToListAsync(ct);
        var results = rows.Select(r => Read(r.ContentJson)).Where(r => r is not null && r.ProjectKey == projectKey).Select(r => r!).ToList();
        var newest = results.FirstOrDefault(r => r.Basis is not null);
        var version = newest?.Basis?.Members.Where(m => m.AnalyzedAt is not null).Select(m => m.AnalyzedAt!.Value).DefaultIfEmpty().Max();
        return new(projectKey, rows.Select(r => r.ApplicationKey).FirstOrDefault(a => a is not null), version == default(DateTimeOffset) ? null : version,
            [.. results.SelectMany(r => r.Candidates).GroupBy(c => c.CandidateId, StringComparer.Ordinal).Select(g => g.First())], results);
    }

    private static ScenarioDiscoveryResult? Read(string json)
    {
        try { return JsonSerializer.Deserialize<ScenarioDiscoveryResult>(json, TestPlanSuggestionEngine.Json); }
        catch (JsonException) { return null; }
    }

    private static StoryGroupingDocument? ReadDocument(string json)
    {
        try { return JsonSerializer.Deserialize<StoryGroupingDocument>(json, Web); }
        catch (JsonException) { return null; }
    }
}
