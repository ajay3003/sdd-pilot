using BirkNext.TestPlanning;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>A source a permanent case verifies (2026-12-03): an acceptance scenario (specification, user story, number) or a requirement id.</summary>
public sealed record PermanentSourceRef
{
    public string Specification { get; init; } = "";
    public string? Story { get; init; }
    public int? Ac { get; init; }
    public string? Requirement { get; init; }
    /// <summary>2026-12-06: a success criterion of the specification («SC-010»): followed for changes like a scenario (the performance, security,
    /// privacy and accessibility targets are success criteria).</summary>
    public string? Criterion { get; init; }
    /// <summary>2026-12-06: a section of another project document (<see cref="Specification"/> is then that document's path), by the id its heading
    /// starts with («DP-19») or its heading: followed for changes.</summary>
    public string? Section { get; init; }
    /// <summary>The start of the acceptance scenario's Then text: found by its text first (a renumbered specification keeps the link), then by number.</summary>
    public string? Then { get; init; }
    /// <summary>«direct» (the case tests exactly this) or «partial».</summary>
    public string Strength { get; init; } = "direct";
}

/// <summary>
/// «Kildegrunnlag» for permanent plans (2026-12-03): each case's source acceptance scenarios are resolved against the project's CURRENT specification
/// (the same derivation as Testoversikt and Finn og forstå, so identities match) and stored on the case — refreshed whenever the plans are read, so a
/// newer source version is followed (a scenario that is gone is kept and said to be missing). Requirement links are added once per case through the
/// normal save (checked against the project's specification); a link a tester removes is never added again. Nothing a tester wrote is changed.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    private async Task<List<(string Path, DiscoveredScenario Scenario)>> SpecificationScenariosAsync(string projectKey, CancellationToken ct)
    {
        var stored = specificationCatalogs is null ? null : await specificationCatalogs.EvidenceAsync(null, projectKey, ct);
        var result = new List<(string, DiscoveredScenario)>();
        foreach (var spec in stored?.Evidence ?? [])
        {
            var asDiscovered = spec.Evidence with { ArtifactScope = (stored?.Evidence.Count ?? 0) > 1 ? spec.Path : null };
            foreach (var c in D.SeparateTwins(D.FromSpecification(projectKey, asDiscovered).Candidates.Where(c => c.CapabilityId == D.Specification && c.SourceIdentity.Length > 0))
                         .DistinctBy(c => c.SourceIdentity, StringComparer.Ordinal))
                if (!c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal)) result.Add((spec.Path, c));
        }
        return result;
    }

    /// <summary>Text compared without case, quotes or repeated spaces (a quote style or line break in the specification never breaks a link).</summary>
    private static string Comparable(string? text) => System.Text.RegularExpressions.Regex.Replace(
        new string((text ?? "").Where(ch => ch is not ('«' or '»' or '"' or '\'' or '`' or '“' or '”')).ToArray()), @"\s+", " ").Trim().ToLowerInvariant();

    private static string NormalPath(string? p) => (p ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant();

    /// <summary>The reference key of a definition source («path|US1|3»).</summary>
    internal static string RefKey(PermanentSourceRef s) => $"{NormalPath(s.Specification)}|{s.Story?.ToUpperInvariant()}|{s.Ac}";

    /// <summary>The fingerprint of a scenario's title and expected result (quotes, case and spacing ignored).</summary>
    internal static string SourceFingerprint(string? title, string? then) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Comparable(title) + "|" + Comparable(then))))[..16].ToLowerInvariant();

    /// <summary>
    /// The case's source scenario links as the current specification states them. Found by a confirmed identity first, then by the start of the
    /// expected result, then — only when no text was given — by number; a match by number alone while the text differs is «uncertain» (not counted
    /// until a tester confirms). The version the case was linked to is kept: a scenario that changed since is flagged, never silently accepted.
    /// </summary>
    internal static List<CaseSourceLink> ResolveSources(IEnumerable<PermanentSourceRef> sources, IReadOnlyList<(string Path, DiscoveredScenario Scenario)> scenarios,
        IReadOnlyList<CaseSourceLink>? held = null) =>
        [.. sources.Where(s => s.Story is { Length: > 0 } && s.Ac is not null).Select(s =>
        {
            var key = RefKey(s);
            var before = held?.FirstOrDefault(h => h.Ref == key);
            var inStory = scenarios.Where(x => NormalPath(x.Path) == NormalPath(s.Specification) && string.Equals(x.Scenario.Story?.StoryId, s.Story, StringComparison.OrdinalIgnoreCase)).ToList();
            (string Path, DiscoveredScenario Scenario) hit = default;
            var match = "missing";
            if (before?.ConfirmedIdentity is { } confirmed && inStory.FirstOrDefault(x => x.Scenario.SourceIdentity == confirmed) is { Scenario: not null } byIdentity)
                (hit, match) = (byIdentity, "confirmed");
            else
            {
                var byText = s.Then is { Length: > 0 } then ? inStory.Where(x => Comparable(x.Scenario.ExpectedBehaviour).Contains(Comparable(then), StringComparison.Ordinal)).ToList() : [];
                var byNumber = inStory.FirstOrDefault(x => x.Scenario.NumberInStory == s.Ac);
                if (byText.Count == 1) (hit, match) = (byText[0], "exact");
                else if (byText.Count > 1) (hit, match) = (byText.FirstOrDefault(x => x.Scenario.NumberInStory == s.Ac) is { Scenario: not null } both ? both : byText[0], "exact");
                else if (byNumber.Scenario is not null) (hit, match) = (byNumber, s.Then is { Length: > 0 } ? "uncertain" : "exact");
            }
            if (hit.Scenario is not { } c)
                return new CaseSourceLink(s.Specification, s.Story!, s.Ac!.Value, s.Strength, null, before?.StoryTitle, before?.Title, before?.Then)
                {
                    Ref = key, Match = "missing", BaselineFingerprint = before?.BaselineFingerprint, BaselineTitle = before?.BaselineTitle, BaselineThen = before?.BaselineThen,
                    ConfirmedIdentity = before?.ConfirmedIdentity, ConfirmedAt = before?.ConfirmedAt, ConfirmedBy = before?.ConfirmedBy,
                };
            var fingerprint = SourceFingerprint(c.Title, c.ExpectedBehaviour);
            // The first link is the baseline (only for a sure match: an uncertain one waits for a person).
            var baseline = before?.BaselineFingerprint ?? (match is "exact" or "confirmed" ? fingerprint : null);
            var baselineTitle = before?.BaselineFingerprint is not null ? before.BaselineTitle : match is "exact" or "confirmed" ? c.Title : null;
            var baselineThen = before?.BaselineFingerprint is not null ? before.BaselineThen : match is "exact" or "confirmed" ? c.ExpectedBehaviour : null;
            return new CaseSourceLink(hit.Path, s.Story!, c.NumberInStory ?? s.Ac!.Value, s.Strength, c.SourceIdentity, c.Story?.Title, c.Title, c.ExpectedBehaviour)
            {
                Ref = key, Match = match, Fingerprint = fingerprint, BaselineFingerprint = baseline, BaselineTitle = baselineTitle, BaselineThen = baselineThen,
                ConfirmedIdentity = before?.ConfirmedIdentity, ConfirmedAt = before?.ConfirmedAt, ConfirmedBy = before?.ConfirmedBy,
            };
        })];

    /// <summary>
    /// A tester confirms a linked source scenario as it now stands (2026-12-03): the current text becomes the baseline and the identity is
    /// remembered (an uncertain link then counts). At the revision the tester saw; nothing else in the case changes.
    /// </summary>
    public async Task<TestPlanDraft> ConfirmSourceLinkAsync(Guid id, ConfirmSourceLinkRequest request, string actor, CancellationToken ct)
    {
        var row = await Mutable(id, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var current = Read(row);
        var target = current.Cases.FirstOrDefault(c => c.Source.ScenarioId == request.CaseId) ?? throw new TestPlanException(404, "case-not-found", "Testtilfellet finnes ikke i denne testplanen.");
        // 2026-12-06: the update flow decides every pending change of the case at once (proposal used or text kept).
        if (request.Ref == SourceChangeProposals.AllRef) return await DecideAllAsync(row, current, target, request.ApplyProposal, actor, ct);
        // 2026-12-06: a requirement, success criterion or document section the case rests on is confirmed the same way.
        if (target.SourceLinks?.Any(l => l.Ref == request.Ref) != true)
            return await ConfirmDocumentLinkAsync(row, current, target, request.Ref, actor, ct)
                ?? throw new TestPlanException(404, "source-link-not-found", "Kilden er ikke koblet til testtilfellet.");
        var link = target.SourceLinks!.First(l => l.Ref == request.Ref);
        if (!link.Found) throw new TestPlanException(409, "source-link-missing", "Kildescenarioet finnes ikke i gjeldende spesifikasjon og kan ikke bekreftes.");
        var confirmed = link with
        {
            Match = "confirmed", BaselineFingerprint = link.Fingerprint, BaselineTitle = link.Title, BaselineThen = link.Then, ConfirmedIdentity = link.Identity,
            ConfirmedAt = Now, ConfirmedBy = actor,
        };
        var updated = target with
        {
            SourceLinks = [.. target.SourceLinks!.Select(l => l.Ref == request.Ref ? confirmed : l)],
            EditHistory = [.. target.EditHistory.TakeLast(99), new TestCaseEditEvent(actor, Now, [$"Kildescenario bekreftet: {link.StoryId} AC {link.Number}"])],
        };
        return await WriteAsync(row, current with
        {
            Cases = [.. current.Cases.Select(c => c.Source.ScenarioId == request.CaseId ? updated : c)], Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now,
        }, ct, $"Kildescenario bekreftet ({link.StoryId} AC {link.Number})");
    }

    /// <summary>Refreshes the stored source links of the plan's definition cases and adds their requirement links once. Returns the plan as saved.</summary>
    internal async Task<TestPlanDraft> RefreshPermanentSourcesAsync(PermanentTestPlanDefinition d, TestPlanDraft plan, string projectKey, CancellationToken ct)
    {
        // 2026-12-06: a case whose definition BirkNext changed gets a proposal (the update flow); nothing is applied automatically.
        plan = await CheckDefinitionUpdatesAsync(d, plan, ct);
        if (!d.Cases.Any(c => c.Sources.Count > 0)) return plan;
        var byId = d.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var scenarios = await SpecificationScenariosAsync(projectKey, ct);
        if (scenarios.Count > 0)
        {
            var changed = false;
            var cases = plan.Cases.Select(c =>
            {
                if (StableId(c) is not { } sid || !byId.TryGetValue(sid, out var def) || def.Sources.Count == 0) return c;
                var links = ResolveSources(def.Sources, scenarios, c.SourceLinks);
                if (c.SourceLinks is { } held && held.SequenceEqual(links) || c.SourceLinks is null && links.Count == 0) return c;
                changed = true;
                return c with { SourceLinks = links.Count > 0 ? links : null };
            }).ToList();
            if (changed)
            {
                var row = await Mutable(plan.Id, ct);
                var current = Read(row);
                var fresh = current.Cases.Select(c => cases.FirstOrDefault(x => x.Source.ScenarioId == c.Source.ScenarioId) is { } x ? c with { SourceLinks = x.SourceLinks } : c).ToList();
                plan = await WriteAsync(row, current with { Cases = fresh, Revision = row.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now }, ct,
                    "Kildegrunnlag oppdatert fra gjeldende spesifikasjon");
            }
        }
        // 2026-12-06: the definition's success criteria and document sections (performance, security, privacy, accessibility targets; DPIA
        // findings), stored with the case and given their baseline when first found (StampBaselines, on write).
        if (d.Cases.Any(c => c.Sources.Any(s => s.Criterion is { Length: > 0 } || s.Section is { Length: > 0 })))
        {
            var ctx = await DocumentContextAsync(projectKey, ct);
            var withLinks = plan.Cases.Select(c => StableId(c) is { } sid && byId.TryGetValue(sid, out var def)
                ? c with { DocumentLinks = WithDefinitionLinks(c.DocumentLinks, def.Sources) } : c).ToList();
            var stamped = StampBaselines(plan with { Cases = withLinks }, ctx);
            static string Key(IEnumerable<CaseDocumentLink>? l) => string.Join(";", (l ?? []).Select(x => $"{x.Ref}={x.BaselineFingerprint}"));
            if (stamped.Cases.Zip(plan.Cases).Any(p => Key(p.First.DocumentLinks) != Key(p.Second.DocumentLinks)))
            {
                var row = await Mutable(plan.Id, ct);
                var current = Read(row);
                var fresh = current.Cases.Select(c => stamped.Cases.FirstOrDefault(x => x.Source.ScenarioId == c.Source.ScenarioId) is { } x ? c with { DocumentLinks = x.DocumentLinks } : c).ToList();
                plan = await WriteAsync(row, current with { Cases = fresh, Revision = row.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now }, ct,
                    "Kildegrunnlag: suksesskriterier og dokumentavsnitt fra plandefinisjonen");
            }
        }
        // Requirement links: once per case, only requirements the project's specification holds; a tester's later removal stands.
        var catalog = specificationCatalogs is null ? null : await specificationCatalogs.CurrentAsync(projectKey, ct);
        if (catalog is null) return plan;
        var done = (plan.PermanentLinked ?? []).ToHashSet(StringComparer.Ordinal);
        var parts = new List<TestCaseHumanPart>(); var linked = new List<string>();
        foreach (var c in plan.Cases)
        {
            if (StableId(c) is not { } sid || done.Contains(sid) || !byId.TryGetValue(sid, out var def)) continue;
            var wanted = def.Sources.Where(s => s.Requirement is { Length: > 0 })
                .Select(s => (Ref: s, Resolved: BirkNext.Api.Services.Specifications.SpecificationCatalogService.Resolve(catalog, s.Requirement!, s.Specification)))
                .Where(x => x.Resolved.Entry is not null)
                .Select(x => new ManualRequirementLink { RequirementId = x.Resolved.Entry!.RequirementId, SpecificationPath = x.Resolved.Entry!.Path })
                .Where(l => c.RequirementLinks.All(h => !string.Equals(h.RequirementId, l.RequirementId, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            linked.Add(sid);
            if (wanted.Count == 0) continue;
            parts.Add(new TestCaseHumanPart
            {
                ScenarioId = c.Source.ScenarioId, SuiteId = c.SuiteId, Edits = c.Edits, Risk = c.Risk, TestDataAssetIds = [.. c.TestData.Select(t => t.AssetId)],
                RequirementLinks = [.. c.RequirementLinks, .. wanted],
            });
        }
        if (linked.Count == 0) return plan;
        if (parts.Count > 0)
            plan = await SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
                ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)], Cases = parts,
            }, PermanentActor, ct);
        var markRow = await Mutable(plan.Id, ct);
        var marked = Read(markRow);
        return await WriteAsync(markRow, marked with
        {
            PermanentLinked = [.. done.Union(linked).Order(StringComparer.Ordinal)], Revision = markRow.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now,
        }, ct, "Fast testplan: kravkoblinger fra plandefinisjonen registrert");
    }
}
