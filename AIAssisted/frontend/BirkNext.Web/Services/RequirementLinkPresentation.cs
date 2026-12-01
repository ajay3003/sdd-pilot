using BirkNext.TestCoverage;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// "Linked requirements" of a saved test case in Test Plan Suggestions: the requirements its own evidence names (automatically identified) and the
/// ones a tester linked by hand (manually confirmed), each checked against the project's current specification. Pure; no I/O. The same validity
/// words as Test Coverage and Requirements Traceability (PreparedCaseTraceability), so all three read alike.
/// </summary>
public static class RequirementLinkPresentation
{
    public const int SearchLimit = 8;
    public const string AutomaticLabel = "Automatically identified";
    public const string ManualLabel = "Manually confirmed";

    /// <param name="Validity">Plain words: in the current specification, no longer in it, or not checked.</param>
    /// <param name="Saved">False for a manual link added in this session and not saved yet.</param>
    public sealed record Row(string RequirementId, string Title, string? SpecificationPath, bool Automatic, bool Manual, string Validity, string Tone, bool Saved,
        string? LinkedBy, DateTimeOffset? LinkedAt)
    {
        public string Origin => Automatic && Manual ? $"{AutomaticLabel} · {ManualLabel}" : Manual ? ManualLabel : AutomaticLabel;
    }

    /// <summary>The project's specification requirements as link options: null when no specification is selected or readable (links cannot be
    /// checked), empty when the selected specification names no requirement (links to it are not found).</summary>
    public static List<ProjectRequirementOption>? Options(CoverageWorkspaceEvidence? evidence)
    {
        if (evidence is not { SpecificationAvailable: true } || evidence.SpecificationArtifacts.FirstOrDefault()?.Path is not { Length: > 0 } path) return null;
        return [.. evidence.Requirements.Where(r => !string.IsNullOrWhiteSpace(r.Id)).DistinctBy(r => r.Id.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(r => new ProjectRequirementOption(r.Id.Trim(), Statement(r.Id.Trim(), r.Text) ?? r.Id.Trim(), path))];
    }

    /// <summary>OpenSpec (2026-12-01, G4): the link options of an OpenSpec project are the requirements of its server catalog (BirkNext <c>os:</c>
    /// keys), since the browser's Spec Kit reading of an OpenSpec file finds no requirement ids and every automatic link would read «removed or
    /// renamed». Null when the catalog is absent or was not produced by the OpenSpec route (Spec Kit keeps <see cref="Options"/>).</summary>
    public static List<ProjectRequirementOption>? OpenSpecOptions(BirkNext.Specifications.SpecificationCatalogView? catalog) =>
        catalog is { } c && BirkNext.Specifications.SpecificationFormatMarker.IsOpenSpec(c.Fingerprint)
            ? [.. c.Requirements.Where(r => !string.IsNullOrWhiteSpace(r.RequirementId)).DistinctBy(r => (r.RequirementId.Trim().ToUpperInvariant(), r.Path))
                .Select(r => new ProjectRequirementOption(r.RequirementId.Trim(), string.IsNullOrWhiteSpace(r.Title) ? r.RequirementId.Trim() : r.Title, r.Path))]
            : null;

    /// <summary>Whether the browser's link options should be replaced by the server catalog's: none were found, or the chosen file is OpenSpec.</summary>
    public static bool MayBeOpenSpec(CoverageWorkspaceEvidence? evidence, IReadOnlyCollection<ProjectRequirementOption>? options) =>
        options is not { Count: > 0 } || ModuleStructure.IsOpenSpecPath(evidence?.SpecificationArtifacts.FirstOrDefault()?.Path);

    /// <summary>The link options: the browser's reading, or for an OpenSpec project the server catalog's requirements.</summary>
    public static async Task<List<ProjectRequirementOption>?> OptionsAsync(CoverageWorkspaceEvidence? evidence, string? projectKey,
        ISpecificationCatalogApiService? catalogs, CancellationToken ct = default)
    {
        var options = Options(evidence);
        if (projectKey is null || catalogs is null || !MayBeOpenSpec(evidence, options)) return options;
        try { return OpenSpecOptions((await catalogs.CurrentAsync(projectKey, ct)).Catalog) ?? options; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException) { return options; }
    }

    /// <summary>
    /// A requirement's statement for display, without its own id label and Markdown emphasis ("- **FR-001**: The system MUST …" → "The system
    /// MUST …"), as discovery shows it. Shown next to the id, the label used to read "FR-001 **FR-001**: …" on Discover &amp; understand (M2LB,
    /// 2026-11-19). The words are never rewritten.
    /// </summary>
    public static string? Statement(string id, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (t.StartsWith("- ", StringComparison.Ordinal) || t.StartsWith("* ", StringComparison.Ordinal)) t = t[2..].TrimStart();
        t = t.Replace("**", "", StringComparison.Ordinal).Replace("__", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal).Trim();
        if (t.StartsWith(id, StringComparison.OrdinalIgnoreCase)) t = t[id.Length..].TrimStart(':', '.', ' ', '-', '–').Trim();
        return t.Length == 0 ? null : t;
    }

    /// <summary>
    /// When the project holds several specifications and none is chosen (a monorepo such as M2LB: one specs folder per module), what the tester
    /// must do, with the counts; null when a specification is selected or there is at most one. Nothing is chosen for the tester.
    /// </summary>
    public static string? SpecificationChoiceNeeded(Explorers.ArtifactExplorerState? state)
    {
        if (state is null || state.Selected is not null && state.Status == Explorers.ExplorerArtifactStatus.Loaded) return null;
        // The feature is chosen but has no specification of its own: say that, not that nothing is chosen.
        if (state.Status == Explorers.ExplorerArtifactStatus.Empty && state.PackSummary is { } emptyFeature)
            return $"Feature {emptyFeature.DisplayName}{(state.ModuleLabel is { } m ? $" of module {m}" : "")} has no specification of its own, so it has no requirements. "
                + "Choose another feature, or open a shared document for it in the Specification Explorer.";
        // The module is chosen but it has several specifications (feature packs, or files nothing tells apart): name the module, not the project.
        if (state.ModuleLabel is { } module && state.Status == Explorers.ExplorerArtifactStatus.SelectionRequired)
        {
            var several = state.PackRequired && state.Packs is { Count: > 1 } packs
                ? $"{packs.Count} features, each with its own specification,"
                : $"{state.Artifacts.Count} specifications";
            return $"Module {module} has {several} and none is chosen yet. Choose the one you are testing; its requirements and "
                + "their test design are then shown here. To test another one later, choose it there and discover again.";
        }
        var count = state.Modules is { Count: > 0 } modules ? modules.Sum(m => m.Candidates) : state.Artifacts.Count;
        if (count < 2 && state.Status != Explorers.ExplorerArtifactStatus.SelectionRequired) return null;
        var moduleCount = state.Modules?.Count(m => m.Candidates > 0) ?? 0;
        return $"This project contains {count} specification{(count == 1 ? "" : "s")}{(moduleCount > 1 ? $" in {moduleCount} modules" : "")} and none is chosen yet. "
            + "Choose the module and specification you are testing; requirements and their test design are then shown here.";
    }

    /// <summary>Why the requirement list is empty, in plain words (null when there are requirements).</summary>
    public static string? EmptyReason(CoverageWorkspaceEvidence? evidence, IReadOnlyCollection<ProjectRequirementOption>? options,
        Explorers.ArtifactExplorerState? specification = null) =>
        options is { Count: > 0 } ? null
        : evidence is null ? "The project's specification could not be read, so requirements cannot be linked right now."
        : (!evidence.SpecificationAvailable || evidence.SpecificationArtifacts.Count == 0) && NoSpecificationInProject(specification) ? NotInSource
        : !evidence.SpecificationAvailable || evidence.SpecificationArtifacts.Count == 0
            ? "This project has no selected specification, so there are no requirements to link. Choose the specification under \"Specification used for manual testing\" (Choose scenarios)."
        : "The project's specification names no requirements (no requirement ids such as FR-001 were found), so there is nothing to link.";

    public const string NotInSource = "Not identified in source: this project's documents contain no specification (no spec.md with User Stories or requirement "
        + "ids such as FR-001), so there is nothing to link. Nothing is assumed; import the project's specification to link requirements.";

    /// <summary>The explorers found no specification anywhere in the project (no candidate in any module): requirements are absent, not unchosen.</summary>
    public static bool NoSpecificationInProject(Explorers.ArtifactExplorerState? s) =>
        s is { Status: Explorers.ExplorerArtifactStatus.Empty, Artifacts.Count: 0, SourceUnresolved: false, PackSummary: null }
        && (s.Modules is null || s.Modules.Sum(m => m.Candidates) == 0);

    /// <summary>A test case's parent User Story: found (the stories of the current specification that name a linked requirement, directly or via
    /// their tasks) or why none is shown. Never inferred from titles.</summary>
    public sealed record StoryStatus(IReadOnlyList<CoverageUserStory> Stories, string? Reason, string? Via);

    public static StoryStatus ParentStory(TestCaseDraft c, IReadOnlyCollection<Row> rows, IReadOnlyList<CoverageUserStory> stories, bool noSpecification)
    {
        // A case prepared from a story's own acceptance scenario belongs to that story, whether or not a requirement is linked.
        if (c.Generated.Story is { } own)
            return new([stories.FirstOrDefault(s => s.Key == own.Key) ?? own], null,
                $"from its acceptance scenario{(c.Generated.NumberInStory is { } n ? $" {n}" : "")}");
        var ids = rows.Select(r => r.RequirementId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = stories.Where(s => s.NamedRequirements.Any(ids.Contains) || s.TaskRequirements.Any(t => ids.Contains(t.RequirementId)))
            .DistinctBy(s => CoverageUserStory.KeyOf(s.SpecificationPath, s.Key)).ToList();
        if (found.Count > 0)
            return new(found, null, "via " + string.Join(", ", found.SelectMany(s => s.NamedRequirements.Concat(s.TaskRequirements.Select(t => t.RequirementId)))
                .Where(ids.Contains).Distinct(StringComparer.OrdinalIgnoreCase)));
        var guide = c.Source.Kind == ScenarioSourceKind.SystemGuide || string.Equals(c.Generated.Capability, "system-guide", StringComparison.Ordinal);
        var reference = c.Generated.Evidence.FirstOrDefault(e => e.Kind == "guide-scenario")?.Reference;
        return new([], guide
            ? $"Not identified in source: this case comes from the System Understanding guide{(reference is null ? "" : $" ({reference})")}, which names no User Story"
              + (c.Generated.Requirements.Count > 0 ? $"; {string.Join(", ", c.Generated.Requirements.Select(r => r.RuleId))} is a guide rule, not a specification requirement." : ".")
            : noSpecification ? "Not identified in source: this project has no specification with User Stories."
            : rows.Count == 0 ? "Not identified: no requirement is linked, so no User Story can be found. Link a requirement to see its story."
            : "Not identified: no User Story of the specification names the linked requirements.", null);
    }

    /// <summary>Automatic links only for a case prepared from the specification (a guide's business rules and a journey's declared ids are not
    /// specification requirements); manual links as recorded. One row per requirement, both origins shown when both apply.</summary>
    public static List<Row> Rows(TestCaseDraft c, IReadOnlyCollection<ProjectRequirementOption>? options)
    {
        var known = options is null ? null : options.Select(o => Key(o.RequirementId, o.SpecificationPath)).ToHashSet();
        // An automatic link belongs to the specification the case came from: FR-001 of another service is another requirement (2026-11-24).
        var casePath = SpecificationPathOf(c);
        ProjectRequirementOption? Own(string id) => options?.FirstOrDefault(o => string.Equals(o.RequirementId.Trim(), id, StringComparison.OrdinalIgnoreCase)
            && (casePath is null || BirkNext.Specifications.SpecificationCatalogRules.SamePath(o.SpecificationPath, casePath)));
        var rows = new List<Row>();
        if (IsSpecificationCase(c))
            foreach (var r in c.Generated.Requirements.Where(r => !string.IsNullOrWhiteSpace(r.RuleId)).DistinctBy(r => r.RuleId.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                var id = r.RuleId.Trim();
                var own = Own(id);
                var (validity, tone) = options is null ? NotChecked : own is not null ? Current : NotFound;
                rows.Add(new(id, own?.Title ?? r.Title, own?.SpecificationPath ?? casePath, true, false, validity, tone, true, null, null));
            }
        foreach (var m in c.RequirementLinks.Where(m => !string.IsNullOrWhiteSpace(m.RequirementId)))
        {
            var id = m.RequirementId.Trim();
            var (validity, tone) = known is null ? NotChecked : known.Contains(Key(id, m.SpecificationPath)) ? Current : NotFound;
            var saved = m.LinkedAt != default;
            var existing = rows.FindIndex(x => x.Automatic && string.Equals(x.RequirementId, id, StringComparison.OrdinalIgnoreCase));
            var current = options?.FirstOrDefault(o => Key(o.RequirementId, o.SpecificationPath) == Key(id, m.SpecificationPath));
            var row = new Row(id, current?.Title ?? (string.IsNullOrWhiteSpace(m.Title) ? id : m.Title), m.SpecificationPath, existing >= 0, true, validity, tone, saved,
                string.IsNullOrWhiteSpace(m.LinkedBy) ? null : m.LinkedBy, saved ? m.LinkedAt : null);
            if (existing >= 0) rows[existing] = row; else rows.Add(row);
        }
        return rows;
    }

    /// <summary>Requirements matching the search (id or text, any case), not yet manually linked to the case; at most <see cref="SearchLimit"/>.</summary>
    public static List<ProjectRequirementOption> Search(IReadOnlyCollection<ProjectRequirementOption> options, TestCaseDraft c, string? query)
    {
        var linked = c.RequirementLinks.Select(m => Key(m.RequirementId, m.SpecificationPath)).ToHashSet();
        var q = query?.Trim() ?? "";
        return [.. options.Where(o => !linked.Contains(Key(o.RequirementId, o.SpecificationPath)))
            .Where(o => q.Length == 0 || o.RequirementId.Contains(q, StringComparison.OrdinalIgnoreCase) || o.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Take(SearchLimit)];
    }

    /// <summary>Adds a manual link (who and when are recorded by the server when saved). An automatic link to the same requirement stays as it is.</summary>
    public static TestCaseDraft Link(TestCaseDraft c, ProjectRequirementOption option) =>
        c.RequirementLinks.Any(m => Key(m.RequirementId, m.SpecificationPath) == Key(option.RequirementId, option.SpecificationPath)) ? c
            : c with { RequirementLinks = [.. c.RequirementLinks, new ManualRequirementLink { RequirementId = option.RequirementId, SpecificationPath = option.SpecificationPath, Title = option.Title }] };

    /// <summary>Removes the manual link only; the case's own evidence (an automatic link) is never removed.</summary>
    public static TestCaseDraft Unlink(TestCaseDraft c, string requirementId, string? specificationPath) =>
        c with { RequirementLinks = [.. c.RequirementLinks.Where(m => Key(m.RequirementId, m.SpecificationPath) != Key(requirementId, specificationPath))] };

    /// <summary>The specification file a case was prepared from: its user story's file, else the file its first evidence names ("path#…").</summary>
    public static string? SpecificationPathOf(TestCaseDraft c) =>
        c.Generated.Story?.SpecificationPath is { Length: > 0 } path ? path
        : c.Generated.Evidence.FirstOrDefault()?.Reference is { Length: > 0 } r && r.IndexOf('#') is var hash and > 0 ? r[..hash] : null;

    public static bool IsSpecificationCase(TestCaseDraft c) =>
        c.Source.Kind is not (ScenarioSourceKind.SystemGuide or ScenarioSourceKind.Manual) && string.Equals(c.Generated.Capability, "specification", StringComparison.Ordinal);

    public static string Key(string id, string? path) => $"{id.Trim().ToUpperInvariant()}|{(path ?? "").Replace('\\', '/').Trim().TrimStart('/').ToUpperInvariant()}";

    private static readonly (string, string) Current = ("In the current specification", "ok");
    private static readonly (string, string) NotFound = ("Not found in the current specification — removed or renamed; not counted", "warn");
    private static readonly (string, string) NotChecked = ("Not checked — the project's specification is not loaded", "muted");

    /// <summary>Plain words for a traced link's validity (Test Coverage / Requirements Traceability).</summary>
    public static string ValidityLabel(PreparedLinkValidity? validity) => validity switch
    {
        PreparedLinkValidity.Current => "In the reviewed specification",
        PreparedLinkValidity.RequirementNotFound => "No longer in the reviewed specification",
        PreparedLinkValidity.OtherSpecification => "Another specification file",
        PreparedLinkValidity.NotChecked => "Not checked",
        PreparedLinkValidity.NotARequirement => "Not a specification requirement",
        _ => "",
    };

    public static string OriginLabel(PreparedCaseLinkBasis basis) => basis switch
    {
        PreparedCaseLinkBasis.ManualConfirmation => ManualLabel,
        PreparedCaseLinkBasis.SpecificationEvidence => AutomaticLabel,
        PreparedCaseLinkBasis.JourneyReference => "Declared by an integration journey",
        _ => "Guide business rule",
    };
}
