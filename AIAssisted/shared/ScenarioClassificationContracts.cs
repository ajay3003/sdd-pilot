using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BirkNext.TestPlanning;

// ── Scenario classification rules (2026-12-04) ─────────────────────────────────────────────────────────────────────────────────────────────
// System Settings → Test Planning → Scenario classification. Per project: whether a suggestion is for manual testing or technical testing, decided
// by rules a person can read and change, instead of only the built-in word rule. Seeded rules come from BirkNext's repository (like the protected
// plans: recognised by the application key or its source folders); a person changes, switches off or removes any of them and adds their own.
// «Use classification rules» off (Enabled = false) = exactly the behaviour before 2026-12-04. Nothing is deleted: a technical scenario is only
// out of the manual views, plans and figures; every record, trace and saved case stays.
//
// Precedence (rules on): 1 a tester's choice in Finn og forstå (applied by the callers, never here) → 1b (2026-12-06) a person's tag on the
// scenario's STRUCTURAL parent (Spec Kit: its user story; OpenSpec: its requirement — never a requirement merely named in the text), saved as a
// user rule for that one specification and parent → 2 the specification's own declaration
// («Testnivå: Teknisk», «[Teknisk]») → 3 a rule (story rule, then an exact specification, then a pattern) → 4 sources that disagree (Manual)
// → 5 the word rule (built-in + this project's words) → 6 unclear text (setting) → 7 the source type's default (setting; when the project chose
// none, the work classification's proposal — the boards' default — since 2026-12-07).

/// <summary>Where a rule came from: BirkNext's seed for the application, or a person.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClassificationRuleOrigin { Seeded, User }

/// <summary>Which step of the precedence decided a classification.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClassificationLayer { Declaration, Rule, Conflict, Words, Unclear, SourceType, Parent }

/// <summary>
/// One rule: the specification documents it applies to (<see cref="Pattern"/>, a path with <c>*</c> for any characters within one folder and <c>**</c>
/// for any folders, matched at folder boundaries anywhere in the path — «*Adapter/specs/*», «specs/006-aspire-17-modernisation»), optionally one
/// user story (<see cref="Story"/>, «US3»), and the kind its suggestions get.
/// </summary>
public sealed record ScenarioClassificationRule
{
    public string Id { get; init; } = "";
    public string Pattern { get; init; } = "";
    public string? Story { get; init; }
    public ScenarioTestKind Kind { get; init; }
    public string? Note { get; init; }
    public ClassificationRuleOrigin Origin { get; init; } = ClassificationRuleOrigin.User;
    public bool Enabled { get; init; } = true;
    /// <summary>Also every suggestion whose SOURCE file lies under the pattern (UI pages, API contracts, flows, developer tests) — for a project
    /// without specification documents (2026-12-04). False = specification documents and documented tests only.</summary>
    public bool AllSources { get; init; }
}

/// <summary>One saved change of the settings (who, when, what) — the tab's change log.</summary>
public sealed record ClassificationChange(DateTimeOffset At, string By, string Summary);

/// <summary>A project's classification settings. A new project starts with <see cref="Enabled"/> on and the seeded rules of its application.</summary>
public sealed record ScenarioClassificationSettings
{
    public string ProjectKey { get; init; } = "";
    /// <summary>«Use classification rules». Off = the behaviour before 2026-12-04 everywhere in Manual Testing.</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>The modules the project had when the rules were last saved (or seeded): a module not in this list is new, a module in it that is gone
    /// was deleted or renamed (Testoversikt warns about both until the rules are saved again).</summary>
    public List<string> KnownModules { get; init; } = [];
    /// <summary>Modules the rules apply to (empty = every module of the project). Outside them everything is as before 2026-12-04.</summary>
    public List<string> Modules { get; init; } = [];
    public List<ScenarioClassificationRule> Rules { get; init; } = [];
    /// <summary>Seeded rule ids a person removed (a later seed does not bring them back).</summary>
    public List<string> RemovedSeedRules { get; init; } = [];
    /// <summary>Extra words that make a text technical (with no observable word), added to the built-in list.</summary>
    public List<string> TechnicalWords { get; init; } = [];
    /// <summary>Extra words that make a text observable (manual), added to the built-in list.</summary>
    public List<string> ObservableWords { get; init; } = [];
    /// <summary>Built-in words that are ignored for this project (as they appear in a text: «user», «users»).</summary>
    public List<string> IgnoredWords { get; init; } = [];
    /// <summary>A text with neither a technical nor an observable word: Manual (shown, the default) or Technical.</summary>
    public ScenarioTestKind UnclearText { get; init; } = ScenarioTestKind.Manual;
    /// <summary>Source types whose default a person changed (<see cref="ClassificationSourceTypes"/>); the others keep their default.</summary>
    public Dictionary<string, ScenarioTestKind> SourceTypes { get; init; } = [];
    /// <summary>Read «Testnivå:» / «Test level:» and «[Teknisk]» in the specification.</summary>
    public bool ReadDeclarations { get; init; } = true;
    /// <summary>Show why on every scenario card (Finn og forstå).</summary>
    public bool ShowReasons { get; init; } = true;
    /// <summary>The seed's own rules as BirkNext ships them (for «Restore» per rule and «Removed default rules»); filled when read, never saved.</summary>
    public List<ScenarioClassificationRule> SeedRules { get; init; } = [];
    /// <summary>The seed the rules came from («m2lb»), or null.</summary>
    public string? Seed { get; init; }
    public string? SeedDescription { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? UpdatedBy { get; init; }
    public List<ClassificationChange> History { get; init; } = [];

    /// <summary>The settings before 2026-12-04: no rule applies (what a host without the setting uses).</summary>
    public static ScenarioClassificationSettings Off(string projectKey = "") => new() { ProjectKey = projectKey, Enabled = false };
}

/// <summary>The result of classifying one suggestion: the kind, which step decided it and why (in the tester's words).</summary>
public sealed record ClassificationResult(ScenarioTestKind Kind, ClassificationLayer Layer, string Reason, string? RuleId = null);

/// <summary>The source types a person can set a default for, with their built-in default (what the suggestion was before 2026-12-04).</summary>
public static class ClassificationSourceTypes
{
    public const string AcceptanceScenario = "acceptance-scenario", Requirement = "requirement", GuideScenario = "guide-scenario", GuideStep = "guide-step",
        UiBehaviour = "ui-behaviour", UiJourney = "ui-journey", UiPageCheck = "ui-page-check", ApiOperation = "api-operation", ApiAuthorization = "api-authorization",
        IntegrationJourney = "integration-journey", DeveloperTest = "developer-test", DocumentedTest = "documented-test", Performance = "performance", Security = "security", Unclassified = "unclassified";

    public static readonly IReadOnlyList<(string Key, string Label, ScenarioTestKind Default)> All =
    [
        (AcceptanceScenario, "Acceptance scenario (specification)", ScenarioTestKind.Manual),
        (Requirement, "Requirement without a scenario", ScenarioTestKind.Manual),
        (GuideScenario, "System guide scenario", ScenarioTestKind.Manual),
        (GuideStep, "System guide step", ScenarioTestKind.Manual),
        (UiBehaviour, "UI behaviour (form, search, validation)", ScenarioTestKind.Manual),
        (UiJourney, "UI journey", ScenarioTestKind.Manual),
        (UiPageCheck, "UI page check (the page opens)", ScenarioTestKind.Technical),
        (ApiOperation, "API operation (contract)", ScenarioTestKind.Technical),
        (ApiAuthorization, "API authorization check (manual when a requirement names it)", ScenarioTestKind.Technical),
        (IntegrationJourney, "Integration journey", ScenarioTestKind.Manual),
        (DeveloperTest, "Developer test (project without a specification)", ScenarioTestKind.Manual),
        (DocumentedTest, "Documented test (test specification, e.g. TEST-E)", ScenarioTestKind.Manual),
        (Performance, "Performance", ScenarioTestKind.Technical),
        (Security, "Security", ScenarioTestKind.Technical),
        (Unclassified, "Not classified (unknown source)", ScenarioTestKind.Manual),
    ];

    public static bool Known(string key) => All.Any(t => t.Key == key);

    public static string Label(string key) => All.FirstOrDefault(t => t.Key == key).Label ?? key;

    /// <summary>The source type of a suggestion, from what its producer recorded (never its title).</summary>
    public static string Of(DiscoveredScenario c) => c.CapabilityId switch
    {
        ScenarioOwnership.Specification => c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal) ? Requirement : AcceptanceScenario,
        ScenarioOwnership.SystemGuide => c.CanonicalKey.Contains("/step/", StringComparison.Ordinal) ? GuideStep : GuideScenario,
        ScenarioOwnership.UiSource => c.Type switch { ScenarioCandidateType.UiSmoke => UiPageCheck, ScenarioCandidateType.BusinessE2E => UiJourney, _ => UiBehaviour },
        ScenarioOwnership.ApiContract => c.Type == ScenarioCandidateType.SecurityAuthorization ? ApiAuthorization : ApiOperation,
        ScenarioOwnership.IntegrationJourneys => IntegrationJourney,
        ScenarioOwnership.DeveloperTests => DeveloperTest,
        E2ERules.TestSpecification => DocumentedTest,
        _ => c.Type switch { ScenarioCandidateType.Performance => Performance, ScenarioCandidateType.SecurityAuthorization => Security, _ => Unclassified },
    };
}

/// <summary>The classification engine (pure; the page, the server and every Manual Testing consumer run this one definition).</summary>
public static partial class ScenarioClassification
{
    /// <summary>
    /// The automatic kind of a suggestion. With the rules off it is exactly the suggestion before 2026-12-04 (conflicts manual, the built-in word
    /// rule, then the source); with them on, the precedence of this file's header. A tester's own choice is applied by the caller on top.
    /// </summary>
    public static ClassificationResult Classify(DiscoveredScenario c, ScenarioClassificationSettings? settings)
    {
        var s = settings is { Enabled: true } ? settings : null;
        if (s is null || !InScope(c, s)) return Default(c);
        if (RuleApplies(c) && ParentRuleFor(SpecificationPathOf(c), ParentKeyOf(c), s) is { } parent)
            return new(parent.Kind, ClassificationLayer.Parent, IsRequirementOnly(c)
                ? $"Kravet {parent.Story} er merket {TagWord(parent.Kind)} av en person." : ParentReason(parent), parent.Id);
        if (s.ReadDeclarations && Declared(c) is { } declared) return declared;
        if ((RuleApplies(c) ? RuleFor(SpecificationPathOf(c), ParentKeyOf(c), s) : RuleFor(SourcePathOf(c), null, s, sourcesOnly: true)) is { } rule)
            return new(rule.Kind, ClassificationLayer.Rule, RuleReason(rule), rule.Id);
        if (c.Conflicts.Count > 0) return new(ScenarioTestKind.Manual, ClassificationLayer.Conflict, "Kildene er uenige, så en person må se på det.");
        var words = Words.Of(s);
        if (ManualTestingRelevance.TechnicalReason(words, c.Story?.Title, c.Story?.Description) is { } story)
            return new(ScenarioTestKind.Technical, ClassificationLayer.Words, $"Brukerhistorien: {story}.");
        if (ManualTestingRelevance.TechnicalReason(words, c.Title, c.Purpose, c.ExpectedBehaviour) is { } text)
            return new(ScenarioTestKind.Technical, ClassificationLayer.Words, text + ".");
        var type = ClassificationSourceTypes.Of(c);
        var chosen = s.SourceTypes.TryGetValue(type, out var chosenKind);
        var (byType, why) = chosen ? (chosenKind, null) : SourceDefault(c, type);
        if (byType == ScenarioTestKind.Manual && s.UnclearText == ScenarioTestKind.Technical && IsTextual(c)
            && !ManualTestingRelevance.HasObservable(words, c.Title, c.Purpose, c.ExpectedBehaviour, c.Story?.Title))
            return new(ScenarioTestKind.Technical, ClassificationLayer.Unclear, "Teksten sier ikke noe en tester kan se (uklar tekst regnes som teknisk for dette prosjektet).");
        return new(byType, ClassificationLayer.SourceType, why is null ? SourceTypeReason(type, byType, chosen)
            : $"{ClassificationSourceTypes.Label(type)}: {Label(byType).ToLowerInvariant()}. {why}");
    }

    /// <summary>
    /// The source's own default with the rules on, when the project chose none for the source type (2026-12-07): the work classification's proposal
    /// (<see cref="TestWorkClassifier"/>, what Teknisk testoversikt and Testoversikt count), so Finn og forstå and the boards read ONE default — before,
    /// Finn og forstå used the source type's built-in default (a specification in a module without pages, a documented test or a technical journey was
    /// «Manuell» here and technical on the board). API authorization and security checks keep their built-in rule (manual when a requirement names
    /// it); <see cref="RuleDecision"/> hands that difference to the boards. The reason is the board's own when the two defaults differ.
    /// </summary>
    private static (ScenarioTestKind Kind, string? Why) SourceDefault(DiscoveredScenario c, string type)
    {
        var builtIn = BuiltInKind(c, type);
        if (type is ClassificationSourceTypes.ApiAuthorization or ClassificationSourceTypes.Security) return (builtIn, null);
        var work = TestWorkClassifier.Classify(c);
        var kind = WorkKindOf(work);
        return (kind, kind == builtIn ? null : work.E2E.Reasons.LastOrDefault());
    }

    /// <summary>The kind a work classification places a scenario under: «Manuell og teknisk» → Both, manual work → Manual, anything else (technical
    /// work and work that still needs classification, which the boards count as technical) → Technical.</summary>
    public static ScenarioTestKind WorkKindOf(TestWorkClassification work) =>
        work.Category == TestWorkCategory.Hybrid ? ScenarioTestKind.Both : work.ManualDefault ? ScenarioTestKind.Manual : ScenarioTestKind.Technical;

    /// <summary>The suggestion before 2026-12-04 (rules off), with its reason.</summary>
    public static ClassificationResult Default(DiscoveredScenario c)
    {
        if (c.Conflicts.Count > 0) return new(ScenarioTestKind.Manual, ClassificationLayer.Conflict, "Kildene er uenige, så en person må se på det.");
        if (ManualTestingRelevance.StoryReason(c.Story) is { } story) return new(ScenarioTestKind.Technical, ClassificationLayer.Words, $"Brukerhistorien: {story}.");
        if (ManualTestingRelevance.TechnicalReason(c.Title, c.Purpose, c.ExpectedBehaviour) is { } text) return new(ScenarioTestKind.Technical, ClassificationLayer.Words, text + ".");
        var type = ClassificationSourceTypes.Of(c);
        var kind = BuiltInKind(c, type);
        return new(kind, ClassificationLayer.SourceType, kind == ScenarioTestKind.Manual ? "Atferd en tester kan observere." : "Teknisk kontrakt eller ikke-funksjonell kontroll.");
    }

    private static ScenarioTestKind BuiltInKind(DiscoveredScenario c, string type) =>
        type is ClassificationSourceTypes.ApiAuthorization or ClassificationSourceTypes.Security
            ? c.RequirementIds.Count > 0 ? ScenarioTestKind.Manual : ScenarioTestKind.Technical
            : ClassificationSourceTypes.All.First(t => t.Key == type).Default;

    private static string SourceTypeReason(string type, ScenarioTestKind kind, bool chosen) =>
        $"{ClassificationSourceTypes.Label(type)}: {Label(kind).ToLowerInvariant()}{(chosen ? " (valgt for prosjektet)" : "")}.";

    /// <summary>Whether the rules apply to the suggestion's module (every module when none is chosen).</summary>
    public static bool InScope(DiscoveredScenario c, ScenarioClassificationSettings s) =>
        s.Modules.Count == 0 || s.Modules.Contains(ModuleOf(c), StringComparer.OrdinalIgnoreCase);

    /// <summary>The module of a suggestion, from its document's folder structure (the canonical <see cref="ModuleStructure"/> rule, the same names as
    /// Testoversikt's modules): «SkoleService», «Prosjektnivå» for the project's own specs/, «Uten modultilknytning» outside every module.</summary>
    public static string ModuleOf(DiscoveredScenario c) => ModuleOfPath(SpecificationPathOf(c) ?? SourcePathOf(c));

    /// <summary>The source file a suggestion was read from (its first cited file, without «#…» and «:line»), or null.</summary>
    public static string? SourcePathOf(DiscoveredScenario c)
    {
        foreach (var e in c.Evidence)
        {
            if (e.Reference is not { Length: > 0 } r) continue;
            var file = r.IndexOf('#') is var h and > 0 ? r[..h] : r;
            var colon = file.LastIndexOf(':');
            if (colon > 1 && int.TryParse(file[(colon + 1)..], out _)) file = file[..colon];
            if (file.Contains('/') || file.Contains('\\') || file.Contains('.')) return ModuleStructure.WithComponent(c.Component, file);
        }
        return null;
    }

    /// <summary>The path a project's modules and rules are read from: the document for specification suggestions, otherwise the source file.</summary>
    public static string? RulePathOf(DiscoveredScenario c) => RuleApplies(c) ? SpecificationPathOf(c) : SourcePathOf(c);

    public const string ProjectModule = ModuleStructure.ProjectWide;

    public static string ModuleOfPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return ModuleStructure.Unassigned;
        var clean = path.Split('#')[0];
        if (ModuleStructure.StrongRoot(clean) is { Length: > 0 } root) return root;
        var parts = ModuleStructure.Segments(clean);
        if (parts.Length >= 2 && (parts[0].Equals("specs", StringComparison.OrdinalIgnoreCase) || ModuleStructure.OpenSpecIndex(parts) == 0)) return ModuleStructure.ProjectWide;
        // A module's own documents outside Spec-Kit structure (SkoleService/docs/…Testspesifikasjon.md): the module folder.
        return parts.Length >= 3 && !parts[0].Equals("docs", StringComparison.OrdinalIgnoreCase) ? parts[0] : ModuleStructure.Unassigned;
    }
    /// <summary>Rules are for documents: specification scenarios and requirements, and documented tests (a test specification).</summary>
    public static bool RuleApplies(DiscoveredScenario c) => c.CapabilityId is ScenarioOwnership.Specification or E2ERules.TestSpecification;

    /// <summary>A suggestion whose text says what it is about (specification, guide, UI behaviour, developer test) — not a contract or a page check.</summary>
    private static bool IsTextual(DiscoveredScenario c) => c.CapabilityId is ScenarioOwnership.Specification or ScenarioOwnership.SystemGuide or ScenarioOwnership.DeveloperTests or E2ERules.TestSpecification
        || c.CapabilityId == ScenarioOwnership.UiSource && c.Type != ScenarioCandidateType.UiSmoke;

    public static string Label(ScenarioTestKind kind) => kind switch { ScenarioTestKind.Technical => "Teknisk", ScenarioTestKind.Both => "Begge", _ => "Manuell" };

    public static string RuleReason(ScenarioClassificationRule r) =>
        $"Regel: {r.Pattern}{(r.Story is { Length: > 0 } st ? " " + st : "")} → {Label(r.Kind).ToLowerInvariant()}{(r.Note is { Length: > 0 } n ? $" ({n})" : "")}.";

    // ── Structural parent (2026-12-06) ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The id prefix of a person's tag on a structural parent (a user rule for one specification and one parent).</summary>
    public const string ParentRulePrefix = "parent:";

    /// <summary>
    /// The scenario's structural parent, the only thing a scenario inherits a tag from: in Spec Kit its user story («US3»); in OpenSpec (no user
    /// stories) the one requirement it is written under. A requirement merely NAMED in a Spec Kit story or scenario is never a parent: Spec Kit has no
    /// structural link between user stories and requirements, and such mentions can point at other documents.
    /// </summary>
    /// <remarks>2026-12-06 (requirement tags): a requirement WITHOUT an acceptance scenario («Krav uten akseptansescenario», both formats) is its own
    /// parent — a person's tag on the requirement replaces the fixed Manuell default of such a suggestion.</remarks>
    public static string? ParentKeyOf(DiscoveredScenario c) =>
        c.Story?.StoryId is { Length: > 0 } story ? story
        : IsRequirementOnly(c) ? c.RequirementIds.Count == 1 ? c.RequirementIds[0] : null
        : IsOpenSpec(c) && c.RequirementIds.Count == 1 ? c.RequirementIds[0]
        : null;

    /// <summary>A requirement without an acceptance scenario (its own suggestion), not a scenario.</summary>
    public static bool IsRequirementOnly(DiscoveredScenario c) => c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal);

    /// <summary>An OpenSpec scenario (its source identity is in OpenSpec's namespace).</summary>
    public static bool IsOpenSpec(DiscoveredScenario c) => c.SourceIdentity?.Contains("openspec/1|", StringComparison.Ordinal) == true;

    /// <summary>What a parent is called to a tester: «brukerhistorien US3» or «kravet …».</summary>
    public static string ParentLabel(string parentKey, bool openSpec) => openSpec ? $"kravet {parentKey}" : $"brukerhistorien {parentKey}";

    private static string ParentReason(ScenarioClassificationRule r) =>
        $"Arvet fra {(r.Note is { Length: > 0 } n && n.StartsWith("krav", StringComparison.Ordinal) ? "kravet" : "brukerhistorien")} {r.Story} (merket {TagWord(r.Kind)} av en person).";

    /// <summary>A tag in running text: «manuell», «teknisk», «manuell og teknisk».</summary>
    public static string TagWord(ScenarioTestKind kind) => kind switch { ScenarioTestKind.Technical => "teknisk", ScenarioTestKind.Both => "manuell og teknisk", _ => "manuell" };

    /// <summary>The id of the parent tag for one specification and parent.</summary>
    public static string ParentRuleId(string specificationPath, string parentKey) =>
        $"{ParentRulePrefix}{Normalize(specificationPath)}#{parentKey.Trim()}";

    /// <summary>A person's tag on this parent, when it is on and the rules are used.</summary>
    public static ScenarioClassificationRule? ParentRuleFor(string? specificationPath, string? parentKey, ScenarioClassificationSettings settings)
    {
        if (string.IsNullOrWhiteSpace(specificationPath) || string.IsNullOrWhiteSpace(parentKey)) return null;
        var id = ParentRuleId(specificationPath, parentKey);
        return settings.Rules.LastOrDefault(r => r.Enabled && string.Equals(r.Id, id, StringComparison.Ordinal));
    }

    /// <summary>
    /// The settings with a person's tag on one parent set (<paramref name="kind"/>) or removed (null = back to the rules). Only that parent's rule
    /// changes; nothing else in the settings, no scenario, case or plan. The server records who changed it (the settings' change log).
    /// </summary>
    public static ScenarioClassificationSettings WithParentTag(ScenarioClassificationSettings settings, string specificationPath, string parentKey, bool openSpec,
        ScenarioTestKind? kind)
    {
        var id = ParentRuleId(specificationPath, parentKey);
        var rules = settings.Rules.Where(r => !string.Equals(r.Id, id, StringComparison.Ordinal)).ToList();
        if (kind is { } k)
            rules.Add(new ScenarioClassificationRule
            {
                Id = id, Pattern = Normalize(specificationPath), Story = parentKey.Trim(), Kind = k, Origin = ClassificationRuleOrigin.User,
                Note = openSpec ? "krav merket i Finn og forstå" : "brukerhistorie merket i Finn og forstå",
            });
        return settings with { Rules = rules };
    }

    /// <summary>
    /// 2026-12-06: a person's tag on a requirement (specification + requirement id; one requirement id can exist in two feature packs), or null —
    /// also null when the project's rules are off. In OpenSpec its scenarios inherit it (the requirement is their structural parent); in Spec Kit it
    /// passes to nothing but the requirement's own «krav uten akseptansescenario» suggestion, and it sets the requirement's coverage rule
    /// (<see cref="RequirementTagCoverage"/>).
    /// </summary>
    public static ScenarioClassificationRule? RequirementTagFor(string? specificationPath, string? requirementId, ScenarioClassificationSettings? settings) =>
        settings is { Enabled: true } ? ParentRuleFor(specificationPath, requirementId, settings) : null;

    /// <summary>The settings with a person's tag on one requirement set or removed (the same storage as a tag on a user story).</summary>
    public static ScenarioClassificationSettings WithRequirementTag(ScenarioClassificationSettings settings, string specificationPath, string requirementId,
        ScenarioTestKind? kind) => WithParentTag(settings, specificationPath, requirementId, openSpec: true, kind);

    // ── Rules ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The rule that applies to a specification document and story: a story rule before a rule for the whole document, an exact
    /// document before a pattern, and the first in the list among equals. Switched-off rules never apply.</summary>
    /// <param name="sourcesOnly">Only rules that also cover source files (<see cref="ScenarioClassificationRule.AllSources"/>): a suggestion read from code.</param>
    public static ScenarioClassificationRule? RuleFor(string? specificationPath, string? storyId, ScenarioClassificationSettings settings, bool sourcesOnly = false)
    {
        if (string.IsNullOrWhiteSpace(specificationPath)) return null;
        ScenarioClassificationRule? best = null;
        var bestRank = -1;
        foreach (var r in settings.Rules)
        {
            if (sourcesOnly && !r.AllSources) continue;
            if (!r.Enabled || string.IsNullOrWhiteSpace(r.Pattern) || !Matches(r.Pattern, specificationPath)) continue;
            if (r.Story is { Length: > 0 } st && !string.Equals(st.Trim(), storyId?.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var rank = (r.Story is { Length: > 0 } ? 2 : 0) + (r.Pattern.Contains('*') ? 0 : 1);
            if (rank > bestRank) { best = r; bestRank = rank; }
        }
        return best;
    }

    /// <summary>Whether a rule pattern matches a path: <c>*</c> any characters within one folder, <c>**</c> any folders, matched at folder
    /// boundaries anywhere in the path (an archive may wrap everything in one folder), case-insensitive, «\» and «/» alike.</summary>
    public static bool Matches(string pattern, string path)
    {
        var p = Normalize(pattern);
        var target = Normalize(path);
        if (p.Length == 0 || target.Length == 0) return false;
        // One Regex per pattern, built once: Finn og forstå checks every rule against every scenario, and the static Regex cache (15 entries)
        // thrashes with more patterns than that — building the regex again each time froze the page for ~0.6 s (2026-12-07).
        return GlobRegexes.GetOrAdd(p, static q => new Regex("(?:^|/)" + GlobBody(q) + "(?:/|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200))).IsMatch(target);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> GlobRegexes = new(StringComparer.Ordinal);

    private static string GlobBody(string p)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < p.Length; i++)
        {
            if (p[i] == '*')
            {
                if (i + 1 < p.Length && p[i + 1] == '*') { sb.Append(".*"); i++; }
                else sb.Append("[^/]*");
            }
            else sb.Append(Regex.Escape(p[i].ToString()));
        }
        return sb.ToString();
    }

    private static string Normalize(string s) => s.Replace('\\', '/').Trim().Trim('/');

    /// <summary>The specification document a suggestion comes from (its story's document, otherwise its first cited document).</summary>
    public static string? SpecificationPathOf(DiscoveredScenario c) =>
        c.Story?.SpecificationPath is { Length: > 0 } path ? path
        : c.Evidence.Select(e => e.Reference is { Length: > 0 } r ? (r.IndexOf('#') is var h and > 0 ? r[..h] : r) : null)
            .FirstOrDefault(r => r is not null && r.EndsWith(".md", StringComparison.OrdinalIgnoreCase));

    // ── Declarations in the specification ───────────────────────────────────────────────────────────────────────────────────────────────

    [GeneratedRegex(@"(?:testniv[åa]|test\s*level|testtype|test\s*kind)\s*\**\s*[:=]\s*\**\s*(?<kind>manuell|manual|teknisk|technical|automatisert|automated|begge|both)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeclarationLine();

    [GeneratedRegex(@"^\s*\[(?<kind>manuell|manual|teknisk|technical|automatisert|automated|begge|both)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeclarationTag();

    /// <summary>What the specification itself declares: a «[Teknisk]» tag at the start of the scenario, a «Testnivå: …» line in the scenario, or
    /// one in its user story's text. Null when it declares nothing.</summary>
    public static ClassificationResult? Declared(DiscoveredScenario c)
    {
        foreach (var t in new[] { c.Title, c.Purpose })
            if (t is { Length: > 0 } && DeclarationTag().Match(t) is { Success: true } tag)
                return new(KindOf(tag.Groups["kind"].Value), ClassificationLayer.Declaration, $"Spesifikasjonen merker scenarioet «[{tag.Groups["kind"].Value}]».");
        foreach (var t in new[] { c.Purpose, c.ExpectedBehaviour })
            if (t is { Length: > 0 } && DeclarationLine().Match(t) is { Success: true } line)
                return new(KindOf(line.Groups["kind"].Value), ClassificationLayer.Declaration, $"Spesifikasjonen sier «{line.Value.Trim('*', ' ')}» for scenarioet.");
        foreach (var t in new[] { c.Story?.Description, c.Story?.IndependentTest, c.Story?.WhyThisPriority })
            if (t is { Length: > 0 } && DeclarationLine().Match(t) is { Success: true } line)
                return new(KindOf(line.Groups["kind"].Value), ClassificationLayer.Declaration, $"Brukerhistorien sier «{line.Value.Trim('*', ' ')}».");
        return null;
    }

    private static ScenarioTestKind KindOf(string word) => word.ToLowerInvariant() switch
    {
        "teknisk" or "technical" or "automatisert" or "automated" => ScenarioTestKind.Technical,
        "begge" or "both" => ScenarioTestKind.Both,
        _ => ScenarioTestKind.Manual,
    };

    // ── For the server-side consumers (Testoversikt, plan generation, Technical Testing) ───────────────────────────────────────────────────

    /// <summary>
    /// The rules' outcome as default choices per source identity, for consumers that read the testers' Manuell/Teknisk/Begge choices (Testoversikt,
    /// «Foreslå testplan», «Lag E2E-testplan», Technical Testing). Only where the rules move a suggestion: Technical where the source alone would
    /// put it in Manual Testing; Manual or Both only when a declaration or a rule says so (never by the source default, so a module without
    /// pages keeps its technical proposal). Empty when the rules are off. A tester's own choice always wins over these (the caller skips them).
    /// </summary>
    public static Dictionary<string, (ScenarioTestKind Kind, string Reason, string? SpecificationPath)> RuleDecisions(IEnumerable<DiscoveredScenario> candidates,
        ScenarioClassificationSettings? settings)
    {
        var result = new Dictionary<string, (ScenarioTestKind, string, string?)>(StringComparer.Ordinal);
        if (settings is not { Enabled: true }) return result;
        foreach (var c in candidates)
        {
            if (c.SourceIdentity is not { Length: > 0 } id || result.ContainsKey(id) || !InScope(c, settings)) continue;
            if (RuleDecision(c, settings) is { } r) result[id] = (r.Kind, r.Reason, SpecificationPathOf(c));
        }
        return result;
    }

    /// <summary>
    /// The rules' decision for ONE suggestion (the entry <see cref="RuleDecisions"/> holds for it), or null: what its cases inherit when no person
    /// decided the scenario — the editor's «Arvet fra …» and the figures read this one definition. A person's tag on the structural parent always
    /// counts (2026-12-06: before, a Manuell tag on a scenario that was already manual by its source was left out, so its cases showed «Forslag»).
    /// </summary>
    public static ClassificationResult? RuleDecision(DiscoveredScenario c, ScenarioClassificationSettings? settings)
    {
        if (settings is not { Enabled: true } || !InScope(c, settings)) return null;
        var r = Classify(c, settings);
        if (r.Layer == ClassificationLayer.Parent) return r;
        // 2026-12-07 (user: «can we fix?» — Teknisk testoversikt 1485 vs Finn og forstå 1546): wherever the rules' kind differs from the work
        // classification's own placement, the boards take the rules' kind, so every board and Finn og forstå count the same scenarios as Manuell,
        // Teknisk and Begge. Before, a manual or «Begge» outcome was handed over only from a declaration or a rule, so a conflict, the source type
        // or unclear text left the board on its own (often technical) proposal. The source default itself is now the board's proposal
        // (<see cref="SourceDefault"/>), so «a module without pages keeps its technical proposal» still holds.
        return r.Kind != WorkKindOf(TestWorkClassifier.Classify(c)) ? r : null;
    }

    /// <summary>
    /// Why a functional requirement counts as technical (null = for manual testing): with the rules off exactly the earlier word rule; with them
    /// on, a rule for its document (a technical rule → technical, a manual rule → manual), otherwise the word rule with the project's words.
    /// </summary>
    /// <param name="requirementId">2026-12-06: the requirement's id — a person's tag on it decides first (Teknisk → technical; Manuell or
    /// «Manuell og teknisk» → for manual testing too).</param>
    public static string? RequirementReason(string? title, string? specificationPath, ScenarioClassificationSettings? settings, string? requirementId = null)
    {
        if (settings is not { Enabled: true } || settings.Modules.Count > 0 && !settings.Modules.Contains(ModuleOfPath(specificationPath), StringComparer.OrdinalIgnoreCase))
            return ManualTestingRelevance.RequirementReason(title);
        if (RequirementTagFor(specificationPath, requirementId, settings) is { } tag)
            return tag.Kind == ScenarioTestKind.Technical ? $"Kravet {tag.Story} er merket teknisk av en person." : null;
        if (RuleFor(specificationPath, null, settings) is { } rule)
            return rule.Kind == ScenarioTestKind.Technical ? RuleReason(rule) : null;
        return ManualTestingRelevance.TechnicalReason(Words.Of(settings), title);
    }
    /// <summary>The actor name of a rule decision (so a figure can tell a rule from a person).</summary>
    public const string RuleActor = "Klassifiseringsregel";

    // ── Words ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The project's word lists for the word rule.</summary>
    public sealed record Words(IReadOnlyList<string> Technical, IReadOnlyList<string> Observable, IReadOnlyList<string> Ignored)
    {
        public static readonly Words None = new([], [], []);
        /// <summary>The cleaned lists, computed once per settings object (Finn og forstå classifies every scenario with the same settings).</summary>
        public static Words Of(ScenarioClassificationSettings? s) => s is null ? None
            : Cache.GetValue(s, static x => new(Clean(x.TechnicalWords), Clean(x.ObservableWords), Clean(x.IgnoredWords)));
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScenarioClassificationSettings, Words> Cache = new();
        private static List<string> Clean(IEnumerable<string> words) => [.. words.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        public bool IsEmpty => Technical.Count == 0 && Observable.Count == 0 && Ignored.Count == 0;
    }

    /// <summary>A short test for the settings page: the kind and reason a title would get (as an acceptance scenario of an unmatched document).</summary>
    public static ClassificationResult TryText(string text, ScenarioClassificationSettings settings) =>
        Classify(new DiscoveredScenario { CapabilityId = ScenarioOwnership.Specification, CanonicalKey = "scenario:try", Title = text, Purpose = text }, settings with { ReadDeclarations = true });
}

/// <summary>Validation of settings a person saves (the server refuses what is invalid; nothing is written then).</summary>
public static class ScenarioClassificationValidation
{
    public const int MaxRules = 300, MaxWords = 200, MaxPattern = 260, MaxNote = 300, MaxWord = 60, MaxStory = 160;

    public static string? Problem(ScenarioClassificationSettings s)
    {
        if (s.Rules.Count > MaxRules) return $"Høyst {MaxRules} regler.";
        foreach (var r in s.Rules)
        {
            if (string.IsNullOrWhiteSpace(r.Pattern)) return "En regel mangler sti eller mønster.";
            if (r.Pattern.Length > MaxPattern) return $"Mønsteret «{r.Pattern[..40]}…» er for langt.";
            if (r.Pattern.IndexOfAny(['?', '[', ']', '{', '}', '|', '<', '>', '"']) >= 0) return $"Mønsteret «{r.Pattern}» kan bare bruke * og **.";
            if (r.Story is { Length: > MaxStory }) return $"Brukerhistorien «{r.Story[..20]}…» er for lang (skriv for eksempel US3).";
            if (r.Note is { Length: > MaxNote }) return "En merknad er for lang.";
            if (string.IsNullOrWhiteSpace(r.Id)) return "En regel mangler id.";
        }
        if (s.Rules.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != s.Rules.Count) return "To regler har samme id.";
        foreach (var w in s.TechnicalWords.Concat(s.ObservableWords).Concat(s.IgnoredWords))
            if (string.IsNullOrWhiteSpace(w) || w.Length > MaxWord) return $"Ugyldig ord: «{w}».";
        if (s.TechnicalWords.Count + s.ObservableWords.Count + s.IgnoredWords.Count > MaxWords) return $"Høyst {MaxWords} ord.";
        if (s.UnclearText == ScenarioTestKind.Both) return "Uklar tekst kan være Manuell eller Teknisk.";
        var unknown = s.SourceTypes.Keys.FirstOrDefault(k => !ClassificationSourceTypes.Known(k));
        return unknown is null ? null : $"Ukjent kildetype: {unknown}.";
    }
}

/// <summary>Saves a project's classification settings (System Settings), or resets them to the seed.</summary>
public sealed record SaveScenarioClassificationRequest(string ProjectKey, ScenarioClassificationSettings? Settings, bool ResetToSeed = false);

/// <summary>What the given (unsaved) settings would do to the project's current scenarios.</summary>
public sealed record ScenarioClassificationPreviewRequest(string ProjectKey, ScenarioClassificationSettings? Settings);

/// <summary>One specification document in the preview: its suggestions, how they would be classified, and the rule that covers the whole document
/// (null = no rule: the word rule and the source types decide; <see cref="StoryRules"/> rules cover single stories).</summary>
public sealed record ScenarioClassificationDocument(string Path, string Module, int Total, int Manual, int Technical, int Both, string? RuleId, string? RuleText, int StoryRules)
{
    public bool Uncovered => RuleId is null && StoryRules == 0;
}

public sealed record ScenarioClassificationPreview
{
    public bool Available { get; init; }
    /// <summary>False for a project without specification documents (non-SDD): rules are by source folder, and <see cref="Documents"/> lists the
    /// source folders of its suggestions instead.</summary>
    public bool HasDocuments { get; init; } = true;
    public string? Reason { get; init; }
    public string? DiscoveryId { get; init; }
    public int Total { get; init; }
    public int Manual { get; init; }
    public int Technical { get; init; }
    public int Both { get; init; }
    /// <summary>The same figures with the saved settings (before the unsaved changes).</summary>
    public int SavedManual { get; init; }
    public int SavedTechnical { get; init; }
    public int SavedBoth { get; init; }
    /// <summary>Scenarios a person decided in Finn og forstå (they keep their choice whatever the rules say).</summary>
    public int PersonDecisions { get; init; }
    public List<ScenarioClassificationDocument> Documents { get; init; } = [];
    /// <summary>How many documents each rule matches (rule id → documents); a rule with 0 matches may name a deleted module.</summary>
    public Dictionary<string, int> RuleMatches { get; init; } = [];
    /// <summary>Every module of the project's current scenarios.</summary>
    public List<string> Modules { get; init; } = [];
    /// <summary>Modules in the scope that are no longer in the project (deleted or renamed).</summary>
    public List<string> MissingModules { get; init; } = [];
}
/// <summary>A module in the classification status: new since the rules were saved (with or without a rule), or gone.</summary>
public sealed record ClassificationModuleState(string Module, int Documents, int Suggestions, bool Covered);

/// <summary>
/// Testoversikt's «Klassifiseringsregler» tile (2026-12-04): whether the rules are on, how many scenarios they count as technical, modules that are new
/// since the rules were saved (and whether a rule covers them), modules that are gone, and rules that match no document any longer.
/// </summary>
public sealed record ScenarioClassificationStatus
{
    public bool Available { get; init; }
    public string? Reason { get; init; }
    public bool Enabled { get; init; }
    public string? Seed { get; init; }
    public int Rules { get; init; }
    /// <summary>Scenarios the rules (not a person) count as technical in the project's current population.</summary>
    public int TechnicalByRules { get; init; }
    public List<ClassificationModuleState> NewModules { get; init; } = [];
    public List<string> DeletedModules { get; init; } = [];
    /// <summary>Enabled rules that match no specification document (ids and texts).</summary>
    public List<string> RulesWithoutMatch { get; init; } = [];
    public bool NeedsAttention => Enabled && (NewModules.Any(m => !m.Covered) || DeletedModules.Count > 0 || RulesWithoutMatch.Count > 0);
}
// ── Requirement coverage by tag (2026-12-06) ───────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>Where a requirement stands against its tag.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RequirementTagCoverageState
{
    /// <summary>No person tagged the requirement: only the counts are shown, no rule applies.</summary>
    NotTagged,
    /// <summary>No test case is linked to the requirement (by its own evidence or a tester). Never reported as a missing test: a missing link is not a missing test.</summary>
    NotLinked,
    /// <summary>The tag's demand is met (Manuell: a manual case; Teknisk: a technical case; Manuell og teknisk: one of each).</summary>
    Covered,
    MissingManual,
    MissingTechnical,
    MissingBoth,
}

/// <summary>The rule's outcome for one requirement, with the counts it rests on.</summary>
public sealed record RequirementTagCoverageResult(RequirementTagCoverageState State, ScenarioTestKind? Tag, int Manual, int Technical, int WithoutTag)
{
    public int Linked => Manual + Technical + WithoutTag;
}

/// <summary>
/// 2026-12-06 — the requirement coverage rule: a requirement tagged «Manuell og teknisk» needs at least one manual AND one technical test case, a
/// «Teknisk» one a technical case, a «Manuell» one a manual case. Only links that really exist count — the case's own evidence or a tester's
/// confirmed link (the same links as Requirements Traceability), never a text mention or a suggestion. A case counts by its own tag, else the tag
/// it inherits from its scenario; a case with neither is «uten merking» and counts for neither side. No linked case → «Ikke koblet til
/// testtilfeller», never «Mangler teknisk test».
/// </summary>
public static class RequirementTagCoverage
{
    public static RequirementTagCoverageResult Evaluate(ScenarioTestKind? tag, IEnumerable<ScenarioTestKind?> linkedCaseKinds)
    {
        int manual = 0, technical = 0, none = 0;
        foreach (var k in linkedCaseKinds)
        {
            if (k == ScenarioTestKind.Manual) manual++;
            else if (k == ScenarioTestKind.Technical) technical++;
            else none++;
        }
        var linked = manual + technical + none;
        var state = linked == 0 ? RequirementTagCoverageState.NotLinked
            : tag is null ? RequirementTagCoverageState.NotTagged
            : (needManual: tag is ScenarioTestKind.Manual or ScenarioTestKind.Both, needTechnical: tag is ScenarioTestKind.Technical or ScenarioTestKind.Both) switch
            {
                var (m, t) when m && manual == 0 && t && technical == 0 => RequirementTagCoverageState.MissingBoth,
                var (m, _) when m && manual == 0 => RequirementTagCoverageState.MissingManual,
                var (_, t) when t && technical == 0 => RequirementTagCoverageState.MissingTechnical,
                _ => RequirementTagCoverageState.Covered,
            };
        return new(state, tag, manual, technical, none);
    }

    /// <summary>The state in words (Norwegian; Manual and Technical Testing).</summary>
    public static string Text(RequirementTagCoverageResult r) => r.State switch
    {
        RequirementTagCoverageState.NotLinked => "Ikke koblet til testtilfeller",
        RequirementTagCoverageState.Covered => "Dekket som merket",
        RequirementTagCoverageState.MissingManual => "Mangler manuelt testtilfelle",
        RequirementTagCoverageState.MissingTechnical => "Mangler teknisk testtilfelle",
        RequirementTagCoverageState.MissingBoth => "Mangler manuelt og teknisk testtilfelle",
        _ => "Ikke merket",
    };

    /// <summary>The counts in words: «1 manuelt · 0 teknisk · 2 uten merking».</summary>
    public static string Counts(RequirementTagCoverageResult r) =>
        r.Linked == 0 ? "ingen koblede testtilfeller"
        : $"{r.Manual} manuelt · {r.Technical} teknisk{(r.WithoutTag > 0 ? $" · {r.WithoutTag} uten merking" : "")}";

    /// <summary>The tone of the state chip.</summary>
    public static string Tone(RequirementTagCoverageResult r) => r.State switch
    {
        RequirementTagCoverageState.Covered => "ok",
        RequirementTagCoverageState.MissingManual or RequirementTagCoverageState.MissingTechnical or RequirementTagCoverageState.MissingBoth => "warn",
        _ => "muted",
    };
}
