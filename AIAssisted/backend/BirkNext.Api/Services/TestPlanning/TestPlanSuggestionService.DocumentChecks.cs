using BirkNext.Api.Models;
using System.Text.RegularExpressions;
using BirkNext.Specifications;
using BirkNext.TestPlanning;
using Catalogs = BirkNext.Api.Services.Specifications.SpecificationCatalogService;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>What a case's source passages are compared against when a plan is read: the project's requirement catalog and the passages of its latest import.</summary>
internal sealed record DocumentCheckContext(SpecificationCatalogView? Catalog, ProjectPassages? Passages, IReadOnlySet<string> Tracked)
{
    public static readonly DocumentCheckContext None = new(null, null, new HashSet<string>());
}

/// <summary>
/// «Kildegrunnlag» beyond acceptance scenarios (2026-12-06), for EVERY testplan: the requirement wording, success criteria and document sections a
/// case rests on are compared with the version the case was written against each time the plan is read.
/// <list type="bullet">
/// <item>A requirement a tester linked: its wording now (the catalog) against the wording when it was linked (the link's text fingerprint).</item>
/// <item>A success criterion or a requirement a performance case names as the source of its thresholds («SC-010»): followed from the first save.</item>
/// <item>A seeded or protected plan's definition sources (success criteria, document sections such as DPIA findings).</item>
/// </list>
/// A difference is shown and blocks approval until a tester confirms it; a passage the source no longer has is shown as gone. Nothing in the case is
/// rewritten. A source BirkNext has not read for a passage (an import before 2026-12-06) is «not compared», never «changed».
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    [GeneratedRegex(@"\b(?:SC|FR|NFR)-\d{1,4}[a-z]?\b", RegexOptions.IgnoreCase)]
    private static partial Regex PassageId();

    internal async Task<DocumentCheckContext> DocumentContextAsync(string? projectKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(projectKey)) return DocumentCheckContext.None;
        var catalog = specificationCatalogs is null ? null : await specificationCatalogs.CurrentAsync(projectKey, ct);
        return new(catalog, passages?.Read(projectKey), SourcePassageReader.TrackedDocuments(PermanentTestPlans.All));
    }

    /// <summary>The plan with every case's source passages checked (read-time; nothing is written).</summary>
    internal async Task<TestPlanDraft> WithDocumentChecksAsync(TestPlanDraft plan, CancellationToken ct)
    {
        if (plan.ProjectKey is null || !plan.Cases.Any(HasPassages)) return plan;
        var ctx = await DocumentContextAsync(plan.ProjectKey, ct);
        return plan with { Cases = [.. plan.Cases.Select(c => HasPassages(c) ? c with { DocumentLinks = CheckDocuments(c, ctx) } : c)] };
    }

    private static bool HasPassages(TestCaseDraft c) =>
        c.DocumentLinks is { Count: > 0 } || c.RequirementLinks.Any(r => !string.IsNullOrWhiteSpace(r.SpecificationPath)) || PerformanceIds(c).Count > 0;

    /// <summary>The ids a performance case names as the source of its thresholds («SC-010», «FR-012»).</summary>
    internal static List<string> PerformanceIds(TestCaseDraft c) =>
        c.Edits.Performance is { } p
            ? [.. PassageId().Matches($"{p.ThresholdSource}\n{p.AcceptanceCriteria}").Select(m => m.Value.ToUpperInvariant()).Distinct(StringComparer.Ordinal)]
            : [];

    /// <summary>The specification a performance case's threshold ids are read in: the case's own specification.</summary>
    internal static string? CaseSpecification(TestCaseDraft c) =>
        c.Generated.Story?.SpecificationPath is { Length: > 0 } story ? story
        : PreparedCaseTraceability.SpecificationFile(c.Generated.Evidence)
          ?? c.SourceLinks?.Select(l => l.SpecificationPath).FirstOrDefault(p => p.Length > 0)
          ?? c.RequirementLinks.Select(r => r.SpecificationPath).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))
          ?? c.DocumentLinks?.Where(l => l.Kind != CaseDocumentLinkKind.Section).Select(l => l.Path).FirstOrDefault(p => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The case's source passages as the current source states them: its stored links (definition sources, confirmations, stamped performance
    /// sources), its requirement links and its performance threshold sources. A stored link whose origin went away (a requirement link removed, a
    /// threshold source no longer named) is dropped.
    /// </summary>
    internal static List<CaseDocumentLink>? CheckDocuments(TestCaseDraft c, DocumentCheckContext ctx)
    {
        var manual = c.RequirementLinks.Where(r => !string.IsNullOrWhiteSpace(r.SpecificationPath) && !string.IsNullOrWhiteSpace(r.RequirementId))
            .GroupBy(r => CaseDocumentLink.RefOf(CaseDocumentLinkKind.Requirement, r.SpecificationPath!, r.RequirementId)).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var path = CaseSpecification(c);
        var performance = path is null ? [] : PerformanceIds(c)
            .Select(id => (Id: id, Kind: id.StartsWith("SC", StringComparison.Ordinal) ? CaseDocumentLinkKind.Criterion : CaseDocumentLinkKind.Requirement))
            .GroupBy(x => CaseDocumentLink.RefOf(x.Kind, path, x.Id)).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var result = new List<CaseDocumentLink>();
        foreach (var s in c.DocumentLinks ?? [])
        {
            if (s.Origin == "requirement-link" && !manual.ContainsKey(s.Ref) || s.Origin == "performance" && !performance.ContainsKey(s.Ref)) continue;
            if (result.Any(r => r.Ref == s.Ref)) continue;
            result.Add(Current(s, ctx));
        }
        foreach (var (key, m) in manual)
            if (result.All(r => r.Ref != key))
                result.Add(Current(new CaseDocumentLink
                {
                    Ref = key, Kind = CaseDocumentLinkKind.Requirement, Path = m.SpecificationPath!, Id = m.RequirementId.Trim(), Origin = "requirement-link",
                    // The wording when the tester linked it (the catalog's text fingerprint); a link made before that was recorded is followed from now on.
                    BaselineFingerprint = m.RequirementTextSha256, BaselineText = m.Title,
                }, ctx));
        foreach (var (key, x) in performance)
            // A threshold id the case already follows (a definition source in another document of the same id) is not linked twice.
            if (result.All(r => r.Ref != key && !(r.Kind == x.Kind && string.Equals(r.Id, x.Id, StringComparison.OrdinalIgnoreCase))))
                result.Add(Current(new CaseDocumentLink { Ref = key, Kind = x.Kind, Path = path!, Id = x.Id, Origin = "performance" }, ctx));
        return result.Count > 0 ? result : null;
    }

    /// <summary>One passage as the current source states it (its baseline is kept).</summary>
    internal static CaseDocumentLink Current(CaseDocumentLink link, DocumentCheckContext ctx)
    {
        var none = link with { Text = null, Fingerprint = null, Found = false, Compared = false };
        switch (link.Kind)
        {
            case CaseDocumentLinkKind.Requirement:
                if (ctx.Catalog is null) return none;
                var entry = Catalogs.Resolve(ctx.Catalog, link.Id, link.Path).Entry;
                return entry is null ? none with { Compared = true } : link with { Compared = true, Found = true, Text = entry.Title, Fingerprint = entry.TextSha256 };
            case CaseDocumentLinkKind.Criterion:
            case CaseDocumentLinkKind.Section:
                if (ctx.Passages is null) return none;
                var doc = ctx.Passages.Document(link.Path);
                var tracked = link.Kind == CaseDocumentLinkKind.Criterion || ctx.Tracked.Contains(SourcePassageReader.NormalPath(link.Path));
                if (doc is null && !tracked) return none; // a document BirkNext did not keep
                var list = link.Kind == CaseDocumentLinkKind.Criterion ? doc?.Criteria : doc?.Sections;
                var p = list?.FirstOrDefault(x => string.Equals(x.Id, link.Id, StringComparison.OrdinalIgnoreCase));
                return p is null ? none with { Compared = true } : link with { Compared = true, Found = true, Text = p.Text, Fingerprint = p.FingerprintOrText };
            default:
                return none;
        }
    }

    /// <summary>
    /// Before a plan is written: a passage found for the first time gets its baseline (a definition source, a performance threshold source), so a
    /// later change is seen. Only those links are stored with the case; a requirement link's baseline is the link's own.
    /// </summary>
    internal static TestPlanDraft StampBaselines(TestPlanDraft plan, DocumentCheckContext ctx) => plan with
    {
        Cases = [.. plan.Cases.Select(c =>
        {
            if (!HasPassages(c)) return c;
            var checkedLinks = CheckDocuments(c, ctx) ?? [];
            var stored = checkedLinks.Where(l => l.Origin != "requirement-link" || l.ConfirmedAt is not null)
                .Select(l => l.BaselineFingerprint is null && l.Found ? l with { BaselineFingerprint = l.Fingerprint, BaselineText = l.Text } : l).ToList();
            return c with { DocumentLinks = stored.Count > 0 ? stored : null };
        })],
    };

    private static bool NeedsStamp(TestPlanDraft plan) =>
        plan.ProjectKey is not null && plan.Cases.Any(c => PerformanceIds(c).Count > 0 || c.DocumentLinks?.Any(l => l.BaselineFingerprint is null) == true);

    /// <summary>The definition's success-criterion and section sources of one case, as links to store (a source already held keeps its baseline).</summary>
    internal static List<CaseDocumentLink>? WithDefinitionLinks(IReadOnlyList<CaseDocumentLink>? held, IEnumerable<PermanentSourceRef> sources)
    {
        var result = (held ?? []).ToList();
        foreach (var s in sources)
        {
            var (kind, id) = s.Criterion is { Length: > 0 } crit ? (CaseDocumentLinkKind.Criterion, crit.Trim())
                : s.Section is { Length: > 0 } sec ? (CaseDocumentLinkKind.Section, sec.Trim()) : (null, null);
            if (kind is null || s.Specification.Length == 0) continue;
            var key = CaseDocumentLink.RefOf(kind, s.Specification, id!);
            if (result.Any(r => r.Ref == key)) continue;
            result.Add(new CaseDocumentLink { Ref = key, Kind = kind, Path = s.Specification.Replace('\\', '/'), Id = id!, Strength = s.Strength, Origin = "definition" });
        }
        return result.Count > 0 ? result : null;
    }

    /// <summary>A tester confirms a changed passage as it now stands: its current text becomes the baseline. Nothing else in the case changes.</summary>
    private async Task<TestPlanDraft?> ConfirmDocumentLinkAsync(TestPlanDraftRecord row, TestPlanDraft current, TestCaseDraft target, string reference, string actor, CancellationToken ct)
    {
        var ctx = await DocumentContextAsync(current.ProjectKey, ct);
        var link = CheckDocuments(target, ctx)?.FirstOrDefault(l => l.Ref == reference);
        if (link is null) return null;
        if (!link.Found) throw new TestPlanException(409, "source-link-missing", $"{link.Id} finnes ikke i gjeldende kilde og kan ikke bekreftes.");
        var confirmed = link with { BaselineFingerprint = link.Fingerprint, BaselineText = link.Text, ConfirmedAt = Now, ConfirmedBy = actor };
        var others = (target.DocumentLinks ?? []).Where(l => l.Ref != reference);
        var updated = target with
        {
            DocumentLinks = [.. others, confirmed],
            EditHistory = [.. target.EditHistory.TakeLast(99), new TestCaseEditEvent(actor, Now, [$"Kilde bekreftet: {CaseDocumentLinkKind.Label(link.Kind)} {link.Id}"])],
        };
        return await WriteAsync(row, current with
        {
            Cases = [.. current.Cases.Select(c => c.Source.ScenarioId == target.Source.ScenarioId ? updated : c)], Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now,
        }, ct, $"Kilde bekreftet ({link.Id})");
    }
}
