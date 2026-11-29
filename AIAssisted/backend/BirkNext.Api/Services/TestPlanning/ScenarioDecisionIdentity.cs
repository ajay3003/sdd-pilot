using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// V4 round 5 (2026-11-29) — the stable source identity of a Manuell/Teknisk/Begge decision.
/// <para>
/// Root cause it addresses: a decision is stored under the scenario's candidate id, and a candidate id is derived from the scenario's canonical key,
/// which depends on the discovery's selection. A project-wide discovery keys a specification scenario by its file
/// (<c>scenario:{file}|{US1-S1}</c>); a discovery of one selected document keys it by the module label (<c>scenario:{module}|{US1-S1}</c>, kept
/// for the identities the browser had). The same scenario therefore has a different candidate id in each, and a decision made in one could not be
/// found from the other — the person's choice silently dropped out of the technical and manual populations.
/// </para>
/// <para>
/// The scenario's <c>SourceIdentity</c> does not depend on the selection (a specification scenario's is its file + Given + When; never a title or a
/// US/AC number alone). New decisions store it. Older decisions (no identity) are resolved here, read-time and never stored: the candidate id is
/// looked up in the known discoveries of the project, constrained to the decision's own specification file; exactly one identity → resolved;
/// several → <see cref="State.Ambiguous"/> (never applied by guess); none → <see cref="State.Unresolved"/> (kept as it is).
/// No canonical id, candidate id, case or plan is rewritten or migrated.
/// </para>
/// </summary>
public static class ScenarioDecisionIdentity
{
    public enum State { Stored, Resolved, Ambiguous, Unresolved }

    /// <summary>The identity of a decision of the specification <paramref name="specificationPath"/>.</summary>
    public static (string? Identity, State State) Resolve(string scenarioId, string? storedIdentity, string specificationPath, IEnumerable<ScenarioDiscoveryResult> known)
    {
        if (!string.IsNullOrWhiteSpace(storedIdentity)) return (storedIdentity, State.Stored);
        var identities = known.SelectMany(r => r.Candidates)
            .Where(c => string.Equals(c.CandidateId, scenarioId, StringComparison.Ordinal) && c.SourceIdentity.Length > 0 && InSpecification(c, specificationPath))
            .Select(c => c.SourceIdentity).Distinct(StringComparer.Ordinal).ToList();
        return identities.Count switch { 1 => (identities[0], State.Resolved), 0 => (null, State.Unresolved), _ => (null, State.Ambiguous) };
    }

    /// <summary>Whether a candidate belongs to the specification file (its user story's file, or the file its specification evidence names).</summary>
    public static bool InSpecification(DiscoveredScenario c, string specificationPath)
    {
        var file = c.Story?.SpecificationPath is { Length: > 0 } story ? story
            : c.Evidence.FirstOrDefault(e => e.Kind is "specification" or "requirement")?.Reference?.Split('#')[0];
        // A candidate that names no file at all cannot be excluded (older or synthetic results); one that names another file never matches.
        return file is null || BirkNext.Specifications.SpecificationCatalogRules.SamePath(file, specificationPath);
    }

    /// <summary>The document as the browser receives it: every older decision gets the identity it resolves to uniquely; an ambiguous one is
    /// marked (<see cref="ScenarioTestKindDecision.IdentityAmbiguous"/>) and is never applied by the lookups. Read-time only — the caller never
    /// stores this copy.</summary>
    public static StoryGroupingDocument WithIdentities(StoryGroupingDocument doc, IReadOnlyList<ScenarioDiscoveryResult> known)
    {
        if (doc.TestKinds is not { Count: > 0 } kinds || kinds.All(k => !string.IsNullOrWhiteSpace(k.SourceIdentity))) return doc;
        return doc with
        {
            TestKinds = [.. kinds.Select(k =>
            {
                if (!string.IsNullOrWhiteSpace(k.SourceIdentity)) return k;
                var (identity, state) = Resolve(k.ScenarioId, null, doc.SpecificationPath, known);
                return state switch
                {
                    State.Resolved => k with { SourceIdentity = identity },
                    State.Ambiguous => k with { IdentityAmbiguous = true },
                    _ => k,
                };
            })],
        };
    }

    /// <summary>The project's known discoveries in the cache (every kept selection, the project's latest and its complete population), newest first.</summary>
    public static IReadOnlyList<ScenarioDiscoveryResult> Known(ScenarioDiscoveryCache? cache, string projectKey)
    {
        if (cache is null) return [];
        var list = new List<ScenarioDiscoveryResult>();
        list.AddRange(cache.CurrentResults(projectKey));
        if (cache.Latest(projectKey) is { } latest) list.Add(latest);
        if (cache.ProjectPopulation(projectKey) is { } complete) list.Add(complete);
        return [.. list.DistinctBy(r => r.DiscoveryId).OrderByDescending(r => r.DiscoveredAt)];
    }
}
