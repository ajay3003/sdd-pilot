namespace BirkNext.TestPlanning;

// ── Testoversikt (Manual Testing dashboard, 2026-11-25) ──────────────────────────────────────────────────────────────────────────
// Preparation, coverage, readiness, approval and source status of saved test work. One read-only overview from stored records; the page
// aggregates it per project, module or specification with ManualTestingOverviewPresentation, so every card and chart uses the same definitions.
// 2026-12-12 (user decision, «Brukerhistorier» section): execution results ARE shown — Bestått · Feilet · Blokkert · Ikke kjørt per user story,
// the latest recorded result per case in the plan's current round. The 2026-11-25 rule «never execution results» is lifted because a tester
// must see clearly whether a story the developers just completed (ticked in tasks.md) has passed its tests; results are read, never inferred.

/// <summary>One configurable part of Testoversikt. <see cref="Id"/> is the stable key stored in the settings (never the title).</summary>
public sealed record DashboardWidget(string Id, string Group, string Title, string Description, bool DefaultOn);

public static class ManualTestingDashboard
{
    public const string Metrics = "Nøkkeltall", Charts = "Grafer", FollowUp = "Oppfølging", Display = "Visning", Sections = "Seksjoner";

    /// <summary>2026-12-12: the «Brukerhistorier» section of each board (on by default). It replaces the four optional US tiles and the US chart.</summary>
    public const string StoriesSection = "panel.stories", TechnicalStoriesSection = "tt.stories";

    /// <summary>2026-12-12: ids of the parts the «Brukerhistorier» section replaced. A stored setup or an older client may still name them: an
    /// explicit «on» becomes the section's «on» (when the section has no choice of its own), anything else is dropped quietly.</summary>
    public static readonly IReadOnlyList<string> RetiredStoryParts =
        ["metric.usInProgress", "metric.usOpenTasks", "metric.usTasksCompleted", "metric.usNeedsClarification", "chart.usImplementation"];

    /// <summary>The setup with retired ids mapped (see <see cref="RetiredStoryParts"/>); the same setup when none is named.</summary>
    public static ManualTestingDashboardSettings Migrate(ManualTestingDashboardSettings s)
    {
        if (!s.Visible.Keys.Any(RetiredStoryParts.Contains) && !(s.KpiOrder ?? []).Any(RetiredStoryParts.Contains)) return s;
        return s with { Visible = MigrateSwitches(s.Visible), KpiOrder = s.KpiOrder?.Where(id => !RetiredStoryParts.Contains(id)).ToList() };
    }

    /// <summary>Switches with retired ids mapped to <see cref="StoriesSection"/> (an explicit «on» only) and then left out.</summary>
    public static Dictionary<string, bool> MigrateSwitches(IReadOnlyDictionary<string, bool> visible)
    {
        var result = new Dictionary<string, bool>(visible.Where(e => !RetiredStoryParts.Contains(e.Key)), StringComparer.Ordinal);
        if (!result.ContainsKey(StoriesSection) && visible.Any(e => RetiredStoryParts.Contains(e.Key) && e.Value)) result[StoriesSection] = true;
        return result;
    }

    /// <summary>Where a board's «Brukerhistorier» section can stand (index = the stored slot); the first is the default.</summary>
    public static IReadOnlyList<string> SectionSlots(string sectionId) => sectionId == TechnicalStoriesSection
        ? ["Etter «Neste steg»", "Etter «Testplaner»", "Nederst"]
        : ["Etter nøkkeltallene", "Etter «Testplaner og klargjøring»", "Etter «Viktig å følge opp»", "Nederst"];

    /// <summary>The stored slot of a section, clamped to the board's slots (0 when none is stored).</summary>
    public static int SlotOf(ManualTestingDashboardSettings s, string sectionId) =>
        Math.Clamp(s.Slots?.GetValueOrDefault(sectionId) ?? 0, 0, SectionSlots(sectionId).Count - 1);

    /// <summary>Every widget with its Norwegian title, a one-line explanation and its default. Defaults apply only when nothing is saved for an id.</summary>
    public static readonly IReadOnlyList<DashboardWidget> Widgets =
    [
        // 2026-12-12: one row per user story — implementation status from tasks.md, scenarios, test cases, results and the change since the previous import.
        new(StoriesSection, Sections, "Brukerhistorier", "Én rad per brukerhistorie: implementert (tasks.md), scenarioer, testtilfeller, resultater og endringen siden forrige import. Erstatter US-flisene og US-grafen.", true),
        new("metric.scenarios", Metrics, "Testgrunnlag", "Scenarioforslagene i utvalget fordelt på akseptansescenarioer, dokumenterte tester og krav uten scenario.", true),
        new("metric.testCases", Metrics, "Testtilfeller", "Lagrede testtilfeller i aktive testplaner (fjernede og utgåtte telles ikke).", true),
        new("metric.approved", Metrics, "Godkjente", "Testtilfeller med status Godkjent.", true),
        new("metric.ready", Metrics, "Klar til testing", "Testtilfeller som er klare til kjøring etter testbarhetskontrollen.", true),
        // 2026-12-01: ONE end-to-end card — the logical flows found in the source (confirmed and candidates) and whether they have test cases.
        // Replaces the default «Ende-til-ende-tester» tile (stated test level) and the separate «Manuell E2E» row: two different «E2E» counts
        // side by side (0 and 3 on M2LB) read as a contradiction. A stated-level tile can still be added under «Tilpass oversikten».
        new("metric.e2e", Metrics, "Manuell ende-til-ende-testing (E2E)", "Logiske ende-til-ende-flyter funnet i kilden (kildebekreftede og kandidater) og om scenarioene deres har testtilfeller.", true),
        new("metric.testPlans", Metrics, "Testplaner", "Aktive testplaner med testtilfeller i utvalget.", false),
        // 2026-11-26: acceptance scenario type — optional, off by default. (The four US tiles of 2026-11-26 are replaced by «Brukerhistorier», 2026-12-12.)
        new("metric.functionalScenarios", Metrics, "Funksjonelle scenarioer", "Akseptansescenarioer som beskriver oppførsel eller resultat.", false),
        new("metric.nonFunctionalScenarios", Metrics, "Ikke-funksjonelle scenarioer", "Akseptansescenarioer som beskriver en kvalitetsegenskap (blandede telles ikke her).", false),
        // 2026-12-04: shared test plans (one tester shares, others import a read-only copy). Shown only when the project has a shared plan.
        new("metric.sharedPlans", Metrics, "Delte testplaner", "Testplaner du deler med andre, og delte kopier du har importert (kan ikke endres her). Vises når prosjektet har delte testplaner.", false),
        new("metric.sharedUpdates", Metrics, "Ny versjon av delte testplaner", "Delte kopier der eieren har lagret en nyere versjon i delingsmappen.", true),
        new("metric.sharedMissing", Metrics, "Delte scenarioer som mangler her", "Scenarioer i delte kopier som ikke finnes i kildeversjonen til prosjektet ditt.", true),
        // 2026-12-04: the project's classification rules (System Settings → Test Planning → Scenario classification): what they count as technical,
        // and new or deleted modules. Shown when the host has classification rules.
        new("metric.classificationRules", Metrics, "Klassifiseringsregler", "Et varsel under «Neste steg» når klassifiseringsreglene må sjekkes: en ny modul uten regler, en slettet modul eller en regel som ikke treffer noe.", true),

        new("chart.preparation", Charts, "Testforberedelse", "Opprettet, godkjent og klar til testing — trinn som overlapper, ikke summeres.", true),
        new("chart.moduleCoverage", Charts, "Testdekning per modul (graf)", "Samme tall som «Oversikt per modul», som 0–100 %-graf. Av som standard (v3): tabellen viser dekningen.", false),
        new("chart.priority", Charts, "Scenarioer etter prioritet", "Scenarioer per prioritet fra spesifikasjonen (P1, P2, P3).", true),
        new("chart.coverageGaps", Charts, "Manglende testdekning", "Scenarioer uten lagret testtilfelle, etter prioritet.", true),
        new("chart.blockers", Charts, "Testbarhet og blokkeringer", "Hva som mangler før testtilfellene kan gjennomføres.", true),
        new("chart.sourceChanges", Charts, "Kildeendringer", "Testtilfeller der kilden er endret, fjernet eller ikke kunne sammenlignes.", true),
        // 2026-12-06: «Manuelle og tekniske testtilfeller» removed — Manual Testing's Testoversikt shows no technical figures (user).
        new("chart.history", Charts, "Utvikling i testforberedelse", "Utvikling over tid — bare når historikken finnes.", false),
        new("chart.moduleApproval", Charts, "Godkjenning per modul", "Lagrede og godkjente testtilfeller per modul.", false),
        new("chart.scenarioReadiness", Charts, "Klargjøring av scenarioer", "Akseptansescenarioer og dokumenterte tester: klar, trenger klargjøring eller trenger gjennomgang (ikke testresultater).", true),
        new("chart.scenarioTypes", Charts, "Scenarioer etter type", "Funksjonelle, ikke-funksjonelle, blandede og uavklarte akseptansescenarioer.", false),
        new("chart.nfrCategories", Charts, "Ikke-funksjonelle scenarioer per kategori", "Kvalitetsegenskaper (ytelse, universell utforming …); et scenario kan ha flere.", false),
        new("chart.gapsByType", Charts, "Manglende dekning etter type", "Akseptansescenarioer uten lagret testtilfelle, etter scenariotype.", false),

        new("panel.p1Attention", FollowUp, "Viktig å følge opp", "P1-scenarioer uten testtilfeller og P1-testtilfeller som venter.", true),
        new("panel.testPlans", FollowUp, "Testplaner", "Kort status for prosjektets testplaner.", true),
        new("panel.recentChanges", FollowUp, "Siste endringer", "De siste lagrede versjonene av testplanene.", false),
        new("panel.translationReview", FollowUp, "Oversettelser til gjennomgang", "Manglende, maskinoversatte og utdaterte norske tekster.", false),

        new("display.moduleOverview", Display, "Oversikt per modul", "Tabell med tall per modul (eller per spesifikasjon/brukerhistorie).", true),
        new("display.explanations", Display, "Vis forklaring til nøkkeltall", "En kort forklaring under hvert nøkkeltall.", true),
        new("display.hideEmpty", Display, "Skjul tomme grafer", "Grafer uten data vises ikke.", true),
    ];

    /// <summary>2026-12-06 (user: «Testoversikt in manual and technical testing … should use same settings panel in system settings»): the parts of
    /// Technical Testing's Testoversikt, stored in the same setup and switched in the same System Settings card. Ids start with «tt.».</summary>
    public const string TechnicalPrefix = "tt.", TechnicalDetails = "Flere tall";
    public static readonly IReadOnlyList<DashboardWidget> TechnicalWidgets =
    [
        new(TechnicalStoriesSection, Sections, "Brukerhistorier", "Én rad per brukerhistorie med tekniske scenarioer eller testtilfeller: implementert (tasks.md), resultater og endringen siden forrige import.", true),
        new("tt.inventory", Metrics, "Kildebeholdning", "Tekniske elementer funnet i kilden (REST, GraphQL, sider, integrasjoner, spesifikasjoner og øvrige) — ikke tester som må lages.", true),
        new("tt.automated", Metrics, "Automatisert i kilden", "Elementer som en test i kilden navngir — ikke kjørt her.", true),
        new("tt.planned", Metrics, "Planlagt", "Tekniske testtilfeller lagret i testplanene, og hvor mange som er klare.", true),
        new("tt.executed", Metrics, "Registrert kjøring", "Testtilfeller med resultat registrert i BirkNext (CI-resultater importeres ikke).", true),
        new("tt.unverified", Metrics, "Ikke verifisert", "Elementer uten test i kilden og uten testtilfelle — dekning ukjent.", true),
        new("tt.next", FollowUp, "Neste steg", "Ett anbefalt neste steg ut fra tallene.", true),
        new("tt.e2ePlan", FollowUp, "Tekniske E2E-flyter", "Hvor mange tekniske E2E-flyter prosjektet har, med lenke for å lage en E2E-testplan.", true),
        // 2026-12-06 (user: «Can't see testplans as tiles?»): the same «Testplaner» panel as Testoversikt, with Technical Testing's testplans.
        new("tt.testPlans", FollowUp, "Testplaner", "Kort status for testplanene Teknisk testing viser (merket Teknisk eller Manuell og teknisk).", true),
        new("tt.toolResults", FollowUp, "Resultater fra verktøyene per område", "Registrerte resultater fra verktøyene (ytelse, sikkerhet, kontrakter …) per område, sammenfoldet.", true),
        new("tt.more.found", TechnicalDetails, "Funnet i kilden", "Detaljtall for det som er funnet i kilden (under «Flere tall»).", true),
        new("tt.more.prepared", TechnicalDetails, "Forberedt", "Detaljtall for lagrede testtilfeller (under «Flere tall»).", true),
        new("tt.more.execution", TechnicalDetails, "Kjøring", "Detaljtall for registrerte resultater (under «Flere tall»).", true),
        new("tt.explanations", Display, "Vis forklaring til nøkkeltall", "En kort forklaring under hvert nøkkeltall.", true),
        new("tt.moreOpen", Display, "Vis «Flere tall» åpent", "«Flere tall» er åpent når oversikten vises.", false),
    ];

    /// <summary>Both boards' parts: what the setup stores and what the server accepts.</summary>
    public static readonly IReadOnlyList<DashboardWidget> AllWidgets = [.. Widgets, .. TechnicalWidgets];

    public static bool IsKnown(string id) => AllWidgets.Any(w => w.Id == id);
    public static bool IsTechnical(string id) => id.StartsWith(TechnicalPrefix, StringComparison.Ordinal);

    /// <summary>The main KPI row's fixed cards (customisable KPI tiles sit among them, see <see cref="KpiSequence"/>).</summary>
    public static readonly IReadOnlyList<string> CoreKpis = ["metric.scenarios", "metric.testCases", "metric.approved", "metric.ready", "metric.e2e"];

    /// <summary>The display order of the main KPI row (2026-11-26, customisation v5): the saved order of the ids that still exist, then every other
    /// card in the default order (scenarios, cases, approved, end-to-end, the custom tiles, ready). Unknown or repeated saved ids are ignored, never an error.</summary>
    public static IReadOnlyList<string> KpiSequence(ManualTestingDashboardSettings s)
    {
        var defaults = new List<string> { "metric.scenarios", "metric.testCases", "metric.approved", "metric.e2e" };
        defaults.AddRange(s.EffectiveTiles.OrderBy(t => t.Order).Select(t => t.Id));
        defaults.Add("metric.ready");
        var known = defaults.ToHashSet(StringComparer.Ordinal);
        var saved = (s.KpiOrder ?? []).Where(known.Contains).Distinct(StringComparer.Ordinal).ToList();
        return [.. saved, .. defaults.Where(d => !saved.Contains(d, StringComparer.Ordinal))];
    }
}

// ── Custom KPI tiles (2026-11-26) ─────────────────────────────────────────────────────────────────────────────────────────────────
// A tile counts the unique scenarios (acceptance scenarios and standalone documented tests — never user stories, cases or plan occurrences)
// whose value on ONE classification dimension equals the tile's metric. The title is only a label: it never changes classification or counts.

/// <summary>The classification dimension a tile counts on. Independent axes: test level is not a scenario type.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum KpiTileDimension { TestLevel, ScenarioType }

/// <summary>One custom KPI tile. <see cref="Id"/> is stable and never derived from the title; <see cref="Metric"/> is the canonical enum value
/// on <see cref="Dimension"/> («EndToEnd», «NonFunctional» …).</summary>
public sealed record DashboardKpiTile(string Id, string? Title, KpiTileDimension Dimension, string Metric, bool Visible = true, int Order = 0);

public static class DashboardKpiTiles
{
    public const string DefaultId = "tile.e2e";
    public const int MaxTiles = 12, MaxTitle = 60;

    /// <summary>The application's default: no custom tile (2026-12-01). The former default «Ende-til-ende-tester» (Testnivå = Ende til ende: the level a
    /// document STATES) is replaced by the core «Ende-til-ende» card (flows FOUND in the source); it stays available as a tile to add (<see cref="DefaultId"/>).</summary>
    public static readonly IReadOnlyList<DashboardKpiTile> Defaults = [];

    /// <summary>Grouped metric choices (canonical value, Norwegian label) per dimension.</summary>
    public static readonly IReadOnlyList<(KpiTileDimension Dimension, string Group, IReadOnlyList<(string Value, string Label)> Options)> Choices =
    [
        (KpiTileDimension.TestLevel, "Testnivå", [(nameof(ScenarioTestLevel.EndToEnd), "Ende til ende"), (nameof(ScenarioTestLevel.Integration), "Integrasjon"),
            (nameof(ScenarioTestLevel.Component), "Komponent"), (nameof(ScenarioTestLevel.Unclassified), "Uavklart testnivå")]),
        (KpiTileDimension.ScenarioType, "Scenariotype", [(nameof(ScenarioRequirementType.Functional), "Funksjonell"), (nameof(ScenarioRequirementType.NonFunctional), "Ikke-funksjonell"),
            (nameof(ScenarioRequirementType.Mixed), "Blandet"), (nameof(ScenarioRequirementType.Unclassified), "Uavklart scenariotype")]),
    ];

    public static string DimensionLabel(KpiTileDimension d) => d == KpiTileDimension.TestLevel ? "Testnivå" : "Scenariotype";

    public static string? MetricLabel(KpiTileDimension d, string metric) =>
        Choices.FirstOrDefault(c => c.Dimension == d).Options?.FirstOrDefault(o => o.Value == metric).Label;

    public static bool IsValidMetric(KpiTileDimension d, string? metric) => metric is not null && MetricLabel(d, metric) is not null;

    /// <summary>The title shown: the custom one (trimmed), else the metric's own default name.</summary>
    public static string DisplayTitle(DashboardKpiTile t) => Clean(t.Title) ?? DefaultTitle(t.Dimension, t.Metric);

    public static string DefaultTitle(KpiTileDimension d, string metric) => (d, metric) switch
    {
        (KpiTileDimension.TestLevel, nameof(ScenarioTestLevel.EndToEnd)) => "Ende-til-ende-tester",
        (KpiTileDimension.TestLevel, nameof(ScenarioTestLevel.Integration)) => "Integrasjonstester",
        (KpiTileDimension.TestLevel, nameof(ScenarioTestLevel.Component)) => "Komponenttester",
        (KpiTileDimension.ScenarioType, nameof(ScenarioRequirementType.Functional)) => "Funksjonelle scenarioer",
        (KpiTileDimension.ScenarioType, nameof(ScenarioRequirementType.NonFunctional)) => "Ikke-funksjonelle scenarioer",
        (KpiTileDimension.ScenarioType, nameof(ScenarioRequirementType.Mixed)) => "Blandede scenarioer",
        _ => MetricLabel(d, metric) ?? metric,
    };

    /// <summary>Trimmed, whitespace-collapsed, at most <see cref="MaxTitle"/> characters; null when empty (then the default title is used).</summary>
    public static string? Clean(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var t = System.Text.RegularExpressions.Regex.Replace(title.Trim(), @"\s+", " ");
        return t.Length > MaxTitle ? t[..MaxTitle].TrimEnd() : t;
    }

    /// <summary>The tiles to store: validated, titles cleaned, ids unique, order renumbered in the given order. Throws on an invalid tile.</summary>
    public static List<DashboardKpiTile> Normalize(IEnumerable<DashboardKpiTile> tiles)
    {
        var list = tiles.ToList();
        if (list.Count > MaxTiles) throw new ArgumentException($"Høyst {MaxTiles} fliser.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<DashboardKpiTile>();
        foreach (var t in list.OrderBy(t => t.Order))
        {
            if (string.IsNullOrWhiteSpace(t.Id) || t.Id.Length > 64 || !System.Text.RegularExpressions.Regex.IsMatch(t.Id, @"^[A-Za-z0-9][A-Za-z0-9._\-]*$"))
                throw new ArgumentException("Ugyldig id for flis.");
            if (!ids.Add(t.Id)) throw new ArgumentException($"Flisen {t.Id} finnes to ganger.");
            if (!Enum.IsDefined(t.Dimension) || !IsValidMetric(t.Dimension, t.Metric)) throw new ArgumentException($"Ukjent metrikk for flisen {t.Id}.");
            result.Add(t with { Title = Clean(t.Title), Order = result.Count });
        }
        return result;
    }
}

/// <summary>The saved Testoversikt setup: an explicit on/off per widget id; ids not present use their default.</summary>
public sealed record ManualTestingDashboardSettings
{
    /// <summary>Custom KPI tiles (2026-11-26); null = never customised → <see cref="DashboardKpiTiles.Defaults"/>. An empty list is an explicit choice.</summary>
    public List<DashboardKpiTile>? Tiles { get; init; }
    public IReadOnlyList<DashboardKpiTile> EffectiveTiles => Tiles ?? DashboardKpiTiles.Defaults;
    /// <summary>The main KPI row's order (core card ids and tile ids); null = the default order. See <see cref="ManualTestingDashboard.KpiSequence"/>.</summary>
    public List<string>? KpiOrder { get; init; }

    public Dictionary<string, bool> Visible { get; init; } = new(StringComparer.Ordinal);
    /// <summary>2026-12-12: where a movable section stands on its board (section id → slot, see <see cref="ManualTestingDashboard.SectionSlots"/>);
    /// null or missing = the first slot.</summary>
    public Dictionary<string, int>? Slots { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? UpdatedBy { get; init; }

    public bool IsOn(string id) => Visible.TryGetValue(id, out var on) ? on : ManualTestingDashboard.AllWidgets.FirstOrDefault(w => w.Id == id)?.DefaultOn ?? false;
    /// <summary>System Settings → Manuell testing → Testplanstruktur (2026-11-26): the grouping template proposed for NEW plans; null = the default.
    /// Existing plans keep their saved structure.</summary>
    public string? PlanStructure { get; init; }
    public string EffectivePlanStructure => PlanStructureTemplates.Known(PlanStructure) ? PlanStructure! : PlanStructureTemplates.Default;
}

/// <summary>A change to the setup: the switches to store (unknown ids are refused), or <see cref="ResetToDefaults"/>.</summary>
public sealed record SaveManualTestingDashboardSettingsRequest(Dictionary<string, bool>? Visible, bool ResetToDefaults = false, string? PlanStructure = null)
{
    /// <summary>The complete tile list to store (null = keep the stored tiles).</summary>
    public List<DashboardKpiTile>? Tiles { get; init; }
    /// <summary>«Tilbakestill standard» for the tiles only: restores <see cref="DashboardKpiTiles.Defaults"/>; other widgets are kept.</summary>
    public bool ResetTiles { get; init; }
    /// <summary>The KPI row's order to store (null = keep).</summary>
    public List<string>? KpiOrder { get; init; }
    /// <summary>2026-12-12: section slots to store (merged with the saved ones; null = keep). Only movable sections are accepted.</summary>
    public Dictionary<string, int>? Slots { get; init; }
    /// <summary>«Tilbakestill standardoppsett» from the customisation mode: visibility, tiles and order go back to the defaults BEFORE the request's own
    /// changes are applied; the plan-structure setting is kept. Presentation only — never scenarios, cases, plans or results.
    /// 2026-12-06: Manual Testing's layout only — Technical Testing's parts are kept (see <see cref="ResetTechnicalLayout"/>).</summary>
    public bool ResetLayout { get; init; }
    /// <summary>2026-12-06: Technical Testing's Testoversikt back to its defaults; Manual Testing's layout, tiles and grouping are kept.</summary>
    public bool ResetTechnicalLayout { get; init; }
}

/// <summary>The project's saved test work and its specifications' scenarios, for Testoversikt (read-only; no discovery is run, nothing is written).</summary>
public sealed record ManualTestingOverview
{
    public string ProjectKey { get; init; } = "";
    public DateTimeOffset ComputedAt { get; init; }
    /// <summary>False when no parsed specification is stored for the project (older imports): scenario figures are then not available — never zero.</summary>
    public bool ScenariosAvailable { get; init; }
    public List<OverviewSpecification> Specifications { get; init; } = [];
    public List<OverviewCase> Cases { get; init; } = [];
    /// <summary>2026-12-08: cases removed from an active plan with a reason (status «Fjernet»). Their scenario is a decision, not a gap: Testoversikt
    /// shows «Fjernet fra testplanen» instead of counting it as «uten testtilfelle» (it still does not count as covered).</summary>
    public List<OverviewRemovedCase> RemovedCases { get; init; } = [];
    public List<OverviewPlan> Plans { get; init; } = [];
    public List<OverviewRevision> RecentRevisions { get; init; } = [];
    /// <summary>User story implementation status of the project's specifications (2026-11-26, the shared status engine); empty when not computed.</summary>
    public List<OverviewStoryStatus> Stories { get; init; } = [];
    /// <summary>False when the project's import holds no task lines at all (story status is then unknown, never zero).</summary>
    public bool StoryStatusAvailable { get; init; }
    /// <summary>2026-12-12: each story's change since the previous import of the same application (stored per import, compared deterministically);
    /// null from an older server.</summary>
    public OverviewStoryComparison? StoryChanges { get; init; }
    /// <summary>Technical Testing V2 (2026-11-28): the testers' explicit Manuell/Teknisk/Begge choices of this project (Finn og forstå, stored per
    /// specification document), with the scenario's source identity when the project's current discovery still holds the candidate.</summary>
    public List<OverviewMethodDecision> MethodDecisions { get; init; } = [];
}

/// <summary>One explicit method choice (audit: who and when). <see cref="SourceIdentity"/> is null when the candidate it was made for is not in the
/// project's current discovery (a legacy decision: kept, shown, never guessed onto another scenario).</summary>
public sealed record OverviewMethodDecision(string SpecificationPath, string CandidateId, string? SourceIdentity, ScenarioTestKind Kind, string By, DateTimeOffset At);

/// <summary>One user story's task status, compact (the details are read on demand from the story-status endpoint).</summary>
public sealed record OverviewStoryStatus(string StoryKey, string StoryId, string Title, string SpecificationPath, string Module, UserStoryTaskStatus Status, int Completed, int Eligible,
    int Remaining);

/// <summary>2026-12-12: how a user story changed since the previous import of the same application (task status in tasks.md).</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum StoryChangeKind
{
    /// <summary>«Fullført nå»: every task is ticked now, and was not in the previous import.</summary>
    CompletedNow,
    /// <summary>«Ny»: the story was not in the previous import.</summary>
    New,
    /// <summary>«Pågår videre»: not complete, and more tasks are ticked than in the previous import.</summary>
    Progressing,
    /// <summary>«Tilbakegang»: was complete and is not now, or fewer tasks are ticked than before.</summary>
    Regressed,
    /// <summary>«Uendret»: the same status and the same number of ticked tasks.</summary>
    Unchanged,
    /// <summary>«Fjernet»: in the previous import, not in this one.</summary>
    Removed,
}

/// <summary>One story's change. Before/after are null when the story is not in that import.</summary>
public sealed record OverviewStoryChange(string StoryKey, string StoryId, string Title, string SpecificationPath, StoryChangeKind Change,
    UserStoryTaskStatus? Before, UserStoryTaskStatus? After, int? CompletedBefore, int? CompletedAfter, int? Eligible);

/// <summary>
/// 2026-12-12: the stories of this import compared with the previous import of the same application (the previous M2LB ZIP, not a reporting
/// period). <see cref="Available"/> false with <see cref="Reason"/> when there is nothing to compare with (a first import, an import without source
/// analysis, or task lines missing); the changes are then not shown (never «Uendret» by guess).
/// </summary>
public sealed record OverviewStoryComparison
{
    public bool Available { get; init; }
    public string? Reason { get; init; }
    /// <summary>The application both imports belong to («M2LB»).</summary>
    public string? Application { get; init; }
    public string? PreviousProjectKey { get; init; }
    public DateTimeOffset? PreviousImportedAt { get; init; }
    public DateTimeOffset? ImportedAt { get; init; }
    public List<OverviewStoryChange> Changes { get; init; } = [];
}

/// <summary>Norwegian labels of <see cref="StoryChangeKind"/> (the column «Siden forrige import»).</summary>
public static class StoryChangeText
{
    public static string Label(StoryChangeKind k) => k switch
    {
        StoryChangeKind.CompletedNow => "Fullført nå",
        StoryChangeKind.New => "Ny",
        StoryChangeKind.Progressing => "Pågår videre",
        StoryChangeKind.Regressed => "Tilbakegang",
        StoryChangeKind.Removed => "Fjernet",
        _ => "Uendret",
    };

    public static string Explanation(StoryChangeKind k) => k switch
    {
        StoryChangeKind.CompletedNow => "Alle oppgavene i tasks.md er avkrysset nå, men var ikke det i forrige import.",
        StoryChangeKind.New => "Brukerhistorien fantes ikke i forrige import.",
        StoryChangeKind.Progressing => "Flere oppgaver er avkrysset enn i forrige import, men ikke alle.",
        StoryChangeKind.Regressed => "Færre oppgaver er avkrysset enn i forrige import.",
        StoryChangeKind.Removed => "Brukerhistorien fantes i forrige import, men ikke i denne.",
        _ => "Samme status og samme antall avkryssede oppgaver som i forrige import.",
    };

    /// <summary>The change of one story from its status before and after (null = not in that import). Deterministic.</summary>
    public static StoryChangeKind Of(UserStoryTaskStatus? before, int? completedBefore, UserStoryTaskStatus? after, int? completedAfter)
    {
        if (after is null) return StoryChangeKind.Removed;
        if (before is null) return StoryChangeKind.New;
        if (after == UserStoryTaskStatus.TasksCompleted && before != UserStoryTaskStatus.TasksCompleted) return StoryChangeKind.CompletedNow;
        if (before == UserStoryTaskStatus.TasksCompleted && after != UserStoryTaskStatus.TasksCompleted) return StoryChangeKind.Regressed;
        if ((completedAfter ?? 0) < (completedBefore ?? 0)) return StoryChangeKind.Regressed;
        if ((completedAfter ?? 0) > (completedBefore ?? 0)) return StoryChangeKind.Progressing;
        return StoryChangeKind.Unchanged;
    }
}

/// <summary>One specification file and its scenarios (unique by source identity).</summary>
public sealed record OverviewSpecification(string Path, string Module, string Title, List<OverviewScenario> Scenarios);

/// <summary>One scenario of a specification: its identity (the one saved cases carry), story, number and the priority the source states.</summary>
public sealed record OverviewScenario(string Identity, string? StoryKey, string? StoryId, string? StoryTitle, int? Number, string? Priority, string Title,
    ScenarioRequirementType Type = ScenarioRequirementType.Unclassified, List<QualityAttribute>? Qualities = null, bool RequirementOnly = false)
{
    /// <summary>The scenario's test level (2026-11-26): what its source states (an acceptance scenario states none → Unclassified).</summary>
    public ScenarioTestLevel Level { get; init; } = ScenarioTestLevel.Unclassified;
    /// <summary>True when the level is only DECLARED by a document (e.g. a documented TEST-E): «Dokumentert E2E», not a verified boundary.</summary>
    public bool LevelDeclared { get; init; }
    /// <summary>A standalone documented test (no user story; never one invented).</summary>
    public bool Standalone { get; init; }
    /// <summary>Adaptive readiness of this scenario (2026-11-26; the same engine as «Klargjør AC»); null for a requirement without a scenario.</summary>
    public PreparationStatus? Preparation { get; init; }
    /// <summary>2026-12-06: the requirement's id when this row is a requirement without a scenario (its tag is keyed on it); otherwise null.</summary>
    public string? RequirementId { get; init; }
    /// <summary>An acceptance scenario (not a requirement without one): only these are classified by type.</summary>
    public bool IsAcceptanceScenario => !RequirementOnly;
}

/// <summary>One saved test case (active plans; excluded and superseded are left out), attributed by its OWN source: the specification it was prepared
/// from (or its parent scenario's), never the current selection. <see cref="Module"/> is «Uten modultilknytning» when that is not recorded.</summary>
/// <summary>A source scenario by specification path and identity (2026-12-03).</summary>
public sealed record OverviewScenarioRef(string SpecificationPath, string Identity);

/// <summary>2026-12-08: a case removed from an active plan (status «Fjernet») with the scenario it belongs to and the reason given.</summary>
public sealed record OverviewRemovedCase(Guid PlanId, string PlanName, string CaseId, string Title, string? SpecificationPath, string? ScenarioIdentity, string? Reason);

public sealed record OverviewCase
{
    public Guid PlanId { get; init; }
    public string PlanName { get; init; } = "";
    public string CaseId { get; init; } = "";
    /// <summary>2026-12-09: a seeded case's stable id from its definition («REN-01»), else null. <see cref="CaseId"/> is the plan's own case id
    /// («manual-…»); what a definition's id is matched against (Dependency Review's rule check) uses this.</summary>
    public string? StableId { get; init; }
    public string Title { get; init; } = "";
    public string? SpecificationPath { get; init; }
    public string Module { get; init; } = "";
    /// <summary>2026-12-08: where <see cref="Module"/> comes from — the specification, or the case's own «System eller komponent» field.</summary>
    public CaseModuleSource ModuleSource { get; init; }
    /// <summary>2026-12-08: the case's «System eller komponent» when it names no module of the project (free text, a renamed or removed module).
    /// It is then never a module row; Testoversikt says why the case is «Uten modultilknytning».</summary>
    public string? UnmatchedSystem { get; init; }
    /// <summary>2026-12-08: a module of the project the case's «System eller komponent» names that differs from the module of its specification
    /// (the specification wins; the difference is shown, never silently resolved).</summary>
    public string? SystemOtherModule { get; init; }
    /// <summary>The source scenario identity the case covers (its own, or its parent scenario's for a hand-written case); null when none.</summary>
    public string? ScenarioIdentity { get; init; }
    /// <summary>2026-12-03: further source scenarios the case covers (a hand-written case linked to several), as «path|identity» keys of the same form
    /// as <see cref="SpecificationPath"/> + <see cref="ScenarioIdentity"/>.</summary>
    public List<OverviewScenarioRef>? AlsoCovers { get; init; }
    public string? StoryKey { get; init; }
    public string? StoryId { get; init; }
    public string? Priority { get; init; }
    public TestCaseReviewState Review { get; init; }
    public bool Ready { get; init; }
    public bool MissingExpected { get; init; }
    public bool NoTestData { get; init; }
    public bool Hindrance { get; init; }
    public bool MissingSteps { get; init; }
    public CaseSourceState? SourceState { get; init; }
    /// <summary>The tag a person chose for THIS case (Manuell or Teknisk); null = none chosen.</summary>
    public ScenarioTestKind? TestKind { get; init; }
    /// <summary>2026-12-06: the tag the case inherits from its scenario when it has none of its own — the scenario's decision (a person's choice, a
    /// tag on its user story or requirement, or a classification rule), Manuell or Teknisk only («Manuell og teknisk» is a scenario decision: such a
    /// case keeps «Ikke angitt» until a person chooses). Computed when read; never stored on the case.</summary>
    public ScenarioTestKind? InheritedTestKind { get; init; }
    /// <summary>The case's own tag, else the inherited one.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public ScenarioTestKind? EffectiveTestKind => TestKind ?? InheritedTestKind;
    /// <summary>Technical Testing V2 (2026-11-28): the latest recorded result that applies to THIS case in its plan — a result recorded for the case
    /// itself, or for its scenario occurrence as a whole; null = not run. Never inferred from source or code-test evidence.</summary>
    public ScenarioExecutionStatus? Execution { get; init; }
    public DateTimeOffset? ExecutedAt { get; init; }
    /// <summary>2026-12-08: the environment of the latest result (a name), when the run recorded one.</summary>
    public string? ExecutedIn { get; init; }
    /// <summary>2026-12-14 (missing things 3.3): how the latest result was registered (<see cref="ScenarioResultOrigin"/>; null for results stored
    /// before origins existed) and what it was based on — for a result «fra testflyt» the testflyt, the step and the run. Testoversikt and the story
    /// status label the source with the same words as the report's «Registrering»; the counts never change because of it.</summary>
    public string? ExecutedOrigin { get; init; }
    public string? ExecutedBasis { get; init; }
    public TranslationState Translation { get; init; }
    public TranslationOrigin? TranslationOrigin { get; init; }
}

public sealed record OverviewPlan(Guid Id, string Name, int Cases, int Approved, int Waiting, int SourceAttention, List<string> Modules, DateTimeOffset UpdatedAt)
{
    /// <summary>The plan's sprint label (its delivery label), when set.</summary>
    public string? SprintLabel { get; init; }
    /// <summary>2026-12-03: a permanent, protected plan (never deleted or archived); shown first and marked «Fra BirkNext · felles» (2026-12-07; was «Beskyttet»).</summary>
    public bool Permanent { get; init; }
    /// <summary>2026-12-04: a seeded plan (created by BirkNext from a definition, otherwise ordinary): the «Fra BirkNext» badge (2026-12-07; was «Seedet»).</summary>
    public bool Seeded { get; init; }
    /// <summary>2026-12-08: the repo-held definition a permanent or seeded plan comes from (its PermanentKey or SeedKey, e.g. «m2lb-common-renovate»);
    /// null for any other plan. Lets other pages find a known plan's cases (Dependency Review «Rule check» evidence).</summary>
    public string? DefinitionKey { get; init; }
    /// <summary>Scenario-level execution in THIS plan (2026-11-26): its scenario occurrences by current status. Never a global scenario result;
    /// never a case or step count.</summary>
    public PlanExecutionCounts? Execution { get; init; }
    /// <summary>Suites in the plan and its scenario-only items (planned without a case), 2026-11-26. Null from a server that predates them.</summary>
    public int? Suites { get; init; }
    public int? PlannedOnly { get; init; }
    /// <summary>2026-12-04: a shared copy of this tester's plan (read-only here), its version here, and the newer version in the shared folder (null = none).</summary>
    public string? SharedBy { get; init; }
    public int? SharedRevision { get; init; }
    public int? NewerSharedRevision { get; init; }
    /// <summary>Scenarios of a shared copy that the project's source version does not have (null when not a shared copy or not comparable).</summary>
    public int? SharedMissing { get; init; }
    /// <summary>This tester shares the plan with others.</summary>
    public bool Published { get; init; }
    /// <summary>2026-12-04: made by BirkNext from discovered scenarios (Foreslå testplan, Lag E2E-testplan, scenarios chosen in Finn og forstå) —
    /// the plan records the discovery it was made from. Empty plans, plans from a template and protected plans are not.</summary>
    public bool Generated { get; init; }
    /// <summary>2026-12-06: the plan's tag (null = untagged, listed as Manuell). Manual Testing's Testoversikt shows only the plans Manual Testing →
    /// Testplaner lists (<see cref="BirkNext.TestPlanning.TestPlanKinds.InManualTesting"/>); before, it showed every plan, technical ones too.</summary>
    public ScenarioTestKind? Kind { get; init; }
    /// <summary>2026-12-07: the plan's status derived from its cases (null from an older server).</summary>
    public TestPlanReadiness? Readiness { get; init; }
}

/// <summary>Testoversikt's plan sections (2026-12-04): protected, seeded, shared, generated, other — each plan in the first that applies.</summary>
public static class OverviewPlanGroups
{
    public const string Protected = "protected", Seeded = "seeded", Shared = "shared", Generated = "generated", Other = "other";

    public static string KindOf(OverviewPlan p) =>
        p.Permanent ? Protected : p.Seeded ? Seeded : p.SharedBy is not null || p.Published ? Shared : p.Generated ? Generated : Other;

    /// <summary>The sections in order, with a title and a one-line explanation (tooltip); empty sections are left out.</summary>
    public static IReadOnlyList<(string Kind, string Title, string Explanation, List<OverviewPlan> Plans)> Of(IEnumerable<OverviewPlan> plans)
    {
        var list = plans.ToList();
        (string, string, string)[] sections =
        [
            // 2026-12-07 (user: «we have changed seeded and protected testplans display — display correctly everywhere»): the section titles say
            // what the badges say («Fra BirkNext · felles» / «Fra BirkNext»), not the old «Beskyttede» / «Seedede».
            (Protected, "Felles testplaner fra BirkNext", "Teamets felles testplaner fra BirkNext (f.eks. M03, M2LB Admin og kvalitetstestplanene): opprettes automatisk for prosjekter med M2LB-tjenestene, alle kan endre dem, de kan ikke slettes, og de deles hver gang de lagres."),
            (Seeded, "Testplaner fra BirkNext", "Testplaner BirkNext har laget ferdig for en leveranse (f.eks. M2LB – Iterasjon 14, Renovate): opprettes én gang, og er deretter dine – de kan endres, arkiveres, slettes og deles som vanlige testplaner."),
            (Shared, "Delte testplaner", "Testplaner du deler med andre, og kopier av andres testplaner som du har importert (kan ikke endres her)."),
            (Generated, "Genererte testplaner", "Laget av BirkNext fra scenarioer: «Foreslå testplan», «Lag E2E-testplan» eller scenarioer valgt i Finn og forstå."),
            (Other, "Andre testplaner", "Tomme testplaner, testplaner fra mal og håndskrevne testplaner."),
        ];
        return [.. sections.Select(s => (s.Item1, s.Item2, s.Item3, list.Where(p => KindOf(p) == s.Item1).OrderByDescending(p => p.UpdatedAt).ToList())).Where(s => s.Item4.Count > 0)];
    }
}

/// <summary>A plan's scenario occurrences by their current execution status in that plan.</summary>
public sealed record PlanExecutionCounts(int Scenarios, int NotRun, int Passed, int Failed, int Blocked)
{
    /// <summary>2026-12-13 (status honesty): the plan's test cases and how many have a result. A scenario rolls up to Feilet/Blokkert as soon as one
    /// of its cases does, so «every scenario has a result» does not mean every case ran; the run is finished only when <see cref="CasesRun"/> equals
    /// <see cref="Cases"/>. 0/0 from an older server means «not known».</summary>
    public int Cases { get; init; }
    public int CasesRun { get; init; }
}

public sealed record OverviewRevision(Guid PlanId, string PlanName, int Revision, string Reason, string SavedBy, DateTimeOffset SavedAt);
