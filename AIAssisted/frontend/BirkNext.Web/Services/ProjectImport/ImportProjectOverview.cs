using BirkNext.Integrations;
using BirkNext.Web.Models;
using BirkNext.Web.Services.Explorers;

namespace BirkNext.Web.Services.ProjectImport;

/// <summary>Who resolves an attention item: the project's documents, a testing setup, the source analysis or the test environment.</summary>
public enum ImportAttentionGroup { Documents, TestingSetup, SourceAnalysis, Environment }

/// <summary>One thing on Project Sources that a tester should resolve (or know), with the action that resolves it.</summary>
public sealed record ImportAttentionItem(string Key, string Text, string? Detail, string ActionLabel, string Href, bool Informational = false,
    ImportAttentionGroup Group = ImportAttentionGroup.Documents);

/// <summary>A required source of a test pack that works together with the source this import was recognised as, and is not imported yet:
/// the pack's journeys through it, and the test scenarios that depend on them, cannot be prepared until it is.</summary>
public sealed record PartnerSourceGap(string PackId, string PackName, string RecognisedAs, string RoleKey, string MissingLabel, string? ExpectedArtifact,
    IReadOnlyList<string> Journeys, string? ActionLabel, string? Href);

/// <summary>Source Analysis of one import, separate from the import itself (an import succeeds even when no source analysis exists).</summary>
public enum ImportAnalysisState { NoSource, NotCreated, Available, Ready, Partial, NoApplicationCode, Failed }

/// <summary>
/// Source Analysis as Project Sources shows it: a short status, why, and which areas hold evidence. <see cref="HasDetails"/> marks a state whose
/// details live in Source Analysis (Partial / no application code / Failed).
/// </summary>
public sealed record ImportSourceAnalysis(ImportAnalysisState State, string Status, ProjectImportTone Tone, string? Explanation, string? Areas)
{
    public bool HasDetails => State is ImportAnalysisState.Partial or ImportAnalysisState.NoApplicationCode or ImportAnalysisState.Failed;
}

/// <summary>The source role a testing setup recognized in a snapshot ("MU (Meldingsutveksleren)"), or why none was.</summary>
public sealed record ImportSourceRole(string Status, string? Detail, bool Identified);

/// <summary>One document type of the current project as Project Sources summarizes it: what was found, what needs a choice, where to review it.</summary>
public sealed record ImportRoleSummary(WorkspaceArtifactType Role, string Title, string Found, string? Note, int RequiresClarification, string ActionLabel, string? Href);

/// <summary>One logical source of a testing setup in tester words ("MU source · 2 possible sources found · Choose source").</summary>
public sealed record ImportSetupLine(string Key, string Label, string State, bool NeedsAttention, bool Optional, string? ActionLabel, string? ActionName, string? Href);

/// <summary>
/// Project Sources for testers: what was imported, what needs attention, and the testing setup in plain words. A thin projection over existing
/// state only — the current import record, the current workspace's project-wide pack overview (<see cref="ProjectPackOverview"/>), the
/// backend's source setup (<see cref="SourceSetupPresentation"/> rules) and the active Target Environment. It decides nothing new: ambiguity,
/// source matching and binding come from their owners.
/// </summary>
public static class ImportProjectOverview
{
    private static string S(int n) => n == 1 ? "" : "er";

    /// <summary>"14 modules · 28 feature packs · 167 documents · source code available": only counts that exist.</summary>
    public static string Summary(SddProjectImportRecord record, CurrentWorkspaceSnapshot? workspace, ProjectImportCurrentSource source)
    {
        var parts = new List<string>();
        if (workspace?.Overview is { } o)
        {
            if (o.HasModules) parts.Add($"{o.Modules} moduler");
            if (o.PackCount > 0) parts.Add($"{o.PackCount} funksjonspakke{(o.PackCount == 1 ? "" : "r")}");
        }
        parts.Add(record.ArtifactDocumentCount == 0 ? "ingen prosjektdokumenter" : $"{record.ArtifactDocumentCount} dokument{S(record.ArtifactDocumentCount)}");
        parts.Add(source.SourceDetected ? "kildekode tilgjengelig" : "ingen kildekode funnet");
        return string.Join(" · ", parts);
    }

    /// <summary>What was imported, in one phrase: documents and source, documents only or source only. Each is a valid import.</summary>
    public static string ImportedKind(SddProjectImportRecord record, ProjectImportCurrentSource source) =>
        (record.ArtifactDocumentCount > 0, source.SourceDetected) switch
        {
            (true, true) => "Prosjektdokumenter og kildekode importert",
            (true, false) => "Prosjektdokumenter importert · ingen kildekode funnet",
            (false, true) => "Kildekode importert · ingen støttede prosjektdokumenter funnet",
            _ => "Ingenting støttet ble funnet i dette arkivet",
        };

    /// <summary>The current project's Source Analysis (see <see cref="SourceAnalysis(bool, Guid?, SourceSetupSnapshot?, string?, bool)"/>).</summary>
    public static ImportSourceAnalysis SourceAnalysis(ProjectImportCurrentSource source, SourceSetupSnapshot? snapshot) =>
        SourceAnalysis(source.SourceDetected, source.SnapshotId, snapshot, source.Detail, source.CanRetry);

    /// <summary>
    /// Source Analysis in plain words, never the import's outcome. The snapshot's own Failed means only that the application-code analyzer found no
    /// production project: architecture and the evidence domains are analyzed independently, so a Failed snapshot that still holds infrastructure,
    /// configuration, CI/CD or contract evidence is shown as partial evidence with no application code — and Failed only when no area holds any.
    /// </summary>
    public static ImportSourceAnalysis SourceAnalysis(bool sourceDetected, Guid? snapshotId, SourceSetupSnapshot? snapshot, string? notCreatedDetail = null, bool canRetry = false)
    {
        if (snapshotId is null)
            return sourceDetected
                ? new(ImportAnalysisState.NotCreated, "Ikke laget", ProjectImportTone.Partial,
                    canRetry ? "Importen lyktes, men ingen kildeanalyse ble laget. Du kan prøve igjen uten å laste opp på nytt." : notCreatedDetail, null)
                : new(ImportAnalysisState.NoSource, "Ingen kildekode", ProjectImportTone.Neutral, null, null);
        var areas = snapshot?.Areas ?? [];
        var summary = AreaSummary(areas);
        if (areas.Count > 0)
        {
            // The shared outcome over the areas the snapshot contains — the rule the Snapshot Registry and Relationship Review use — so a snapshot
            // whose code analyzer reports Ready while another area is partial is Partial here too. No application code is not a failure.
            var noCode = areas.FirstOrDefault(a => a.Area == "Application code")?.Status is "NotDetected" or "Failed";
            switch (SourceSetupOutcome.Overall(areas))
            {
                case BirkNext.Snapshots.SnapshotProcessingStatus.Completed:
                    return noCode
                        ? new(ImportAnalysisState.NoApplicationCode, "Tilgjengelig · ingen applikasjonskode", ProjectImportTone.Available,
                            NoCodeComplete, summary)
                        : new(ImportAnalysisState.Ready, "Klar", ProjectImportTone.Available, null, summary);
                case BirkNext.Snapshots.SnapshotProcessingStatus.Partial:
                    return noCode && areas.Any(Usable)
                        ? new(ImportAnalysisState.NoApplicationCode, "Delvis · ingen applikasjonskode", ProjectImportTone.Partial,
                            NoCodePartial, summary)
                        : new(ImportAnalysisState.Partial, "Delvis", ProjectImportTone.Partial, SomeAreas, summary);
                case BirkNext.Snapshots.SnapshotProcessingStatus.Failed:
                    return new(ImportAnalysisState.Failed, "Feilet", ProjectImportTone.Rejected, NothingAnalyzed, summary);
            }
        }
        return snapshot?.Status switch
        {
            null => new(ImportAnalysisState.Available, "Tilgjengelig", ProjectImportTone.Available, null, null),
            "Ready" => new(ImportAnalysisState.Ready, "Klar", ProjectImportTone.Available, null, summary),
            "Partial" => new(ImportAnalysisState.Partial, "Delvis", ProjectImportTone.Partial, SomeAreas, summary),
            _ when areas.Count == 0 => new(ImportAnalysisState.NoApplicationCode, "Fant ikke noe produksjonsprosjekt", ProjectImportTone.Partial,
                "Kodeanalysen fant ikke noe støttet produksjonsprosjekt. Source Analysis viser hvilke andre områder som har innhold.", null),
            // Judged on what the package contains: an infrastructure/configuration-only package whose areas were all extracted is not Partial
            // for lacking application code; Partial only when an area it does contain is incomplete.
            _ when areas.Any(Usable) && areas.Where(a => a.Area != "Application code" && Usable(a)).All(a => a.Status == "Complete") =>
                new(ImportAnalysisState.NoApplicationCode, "Tilgjengelig · ingen applikasjonskode", ProjectImportTone.Available, NoCodeComplete, summary),
            _ when areas.Any(Usable) => new(ImportAnalysisState.NoApplicationCode, "Delvis · ingen applikasjonskode", ProjectImportTone.Partial, NoCodePartial, summary),
            _ => new(ImportAnalysisState.Failed, "Feilet", ProjectImportTone.Rejected, NothingAnalyzed, summary),
        };
    }

    private const string NoCodeComplete = "Fant ikke noe støttet produksjonsprosjekt, så analysen av koden ble ikke kjørt. Resten av kildekoden ble analysert fullt ut.";
    private const string NoCodePartial = "Fant ikke noe støttet produksjonsprosjekt, så analysen av koden ble ikke kjørt. Resten av kildekoden er tilgjengelig.";
    private const string SomeAreas = "Noen områder kunne ikke analyseres fullt ut.";
    private const string NothingAnalyzed = "Ingenting i denne kilden kunne analyseres: ikke noe støttet produksjonsprosjekt, og ingen arkitektur, infrastruktur, konfigurasjon, CI/CD eller kontrakter.";

    private static bool Usable(SourceSetupArea area) => area.Status is "Complete" or "Partial";

    /// <summary>"Infrastructure as Code, Configuration complete · CI/CD partial · Architecture not supported · no supported application code".
    /// Areas not detected in the source are omitted (absence says nothing about the project).</summary>
    public static string? AreaSummary(IReadOnlyList<SourceSetupArea> areas)
    {
        if (areas.Count == 0) return null;
        string Names(string status) => string.Join(", ", areas.Where(a => a.Status == status && a.Area != "Application code").Select(a => a.Area));
        var parts = new List<string>();
        if (Names("Complete") is { Length: > 0 } complete) parts.Add($"{complete} fullført");
        if (Names("Partial") is { Length: > 0 } partial) parts.Add($"{partial} delvis");
        if (Names("Failed") is { Length: > 0 } failed) parts.Add($"{failed} feilet");
        if (Names("Unsupported") is { Length: > 0 } unsupported) parts.Add($"{unsupported} ikke støttet");
        switch (areas.FirstOrDefault(a => a.Area == "Application code")?.Status)
        {
            case "Complete": parts.Insert(0, "Applikasjonskode fullført"); break;
            case "Partial": parts.Insert(0, "Applikasjonskode delvis"); break;
            case "Failed": parts.Add("applikasjonskoden kunne ikke leses"); break;
            case "NotDetected": parts.Add("ingen støttet applikasjonskode"); break;
        }
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>
    /// The source role(s) the testing setups recognized in a snapshot — from its contents (components, projects, API documents, declared
    /// infrastructure), never its archive name — or "Not identified" with the recognizer's own reason. Null when no testing setup declares source
    /// roles (then a role means nothing).
    /// </summary>
    public static ImportSourceRole? SourceRole(SourceSetupView? setup, Guid? snapshotId, bool sourceDetected)
    {
        if (setup is not { Packs.Count: > 0 }) return null;
        if (!sourceDetected && snapshotId is null) return new("Ingen kildekode", "En import med bare dokumenter oppfyller aldri et krav om kildekode.", false);
        if (snapshotId is not { } id) return new("Ikke bestemt", "Kilderollen finnes ut fra kildeanalysen, som ikke finnes ennå.", false);
        var matches = setup.Packs.SelectMany(p => p.Sources).Where(s => s.Candidates.Any(c => c.SnapshotId == id)).ToList();
        if (matches.Count > 0)
        {
            var matchedOn = matches.SelectMany(s => s.Candidates.Where(c => c.SnapshotId == id).SelectMany(c => c.MatchedOn)).Distinct().Take(2).ToList();
            return new(string.Join(" · ", matches.Select(s => s.Role.Label).Distinct()),
                matchedOn.Count > 0 ? $"Gjenkjent ut fra innholdet i kilden: {string.Join(", ", matchedOn)}." : "Gjenkjent ut fra innholdet i kilden.", true);
        }
        var nearMiss = setup.Packs.SelectMany(p => p.Sources).SelectMany(s => s.NearMisses.Where(n => n.SnapshotId == id).Select(n => (s.Role.Label, n.Reason))).FirstOrDefault();
        return new("Ikke identifisert", nearMiss.Reason is { } reason
            ? $"Sjekket som {nearMiss.Label}: {reason}"
            : $"Den passer ikke til noe kildekrav i {string.Join(", ", setup.Packs.Select(p => p.DisplayName))}. Felles biblioteker og urelaterte repoer forblir uidentifisert.", false);
    }

    /// <summary>"Test environment: Development" or "Not selected" — the environment runtime and integration reviews use. Configured is not tested.</summary>
    public static string TestEnvironment(string? environmentName) =>
        string.IsNullOrWhiteSpace(environmentName) ? "Testmiljø: Ikke valgt" : $"Testmiljø: {environmentName}";

    // ── Project contents ─────────────────────────────────────────────────────────────

    /// <summary>"Specifications, Plans, Tasks, Data Models, Constitutions": every document type the project has.</summary>
    public static string DocumentTypes(ProjectPackOverview overview) =>
        string.Join(", ", overview.Roles.Where(r => r.Found).Select(r => Plural(r.Role)));

    /// <summary>2026-12-09: Norwegian like the rest of Prosjektkilder. Spec Kit's own file concepts (constitution) keep their name.</summary>
    public static string Title(WorkspaceArtifactType role) => role switch
    {
        WorkspaceArtifactType.Constitution => "Constitution",
        WorkspaceArtifactType.Specification => "Spesifikasjon",
        WorkspaceArtifactType.Plan => "Plan",
        WorkspaceArtifactType.Tasks => "Oppgaver",
        WorkspaceArtifactType.DataModel => "Datamodell",
        WorkspaceArtifactType.Research => "Research / støttedokumenter",
        _ => ArtifactExplorerRoles.Label(role),
    };

    /// <summary>"Spesifikasjoner", "Planer", "Oppgaver", "Datamodeller", "Constitutions", "Research": the document type as a list entry.</summary>
    public static string Plural(WorkspaceArtifactType role) => role switch
    {
        WorkspaceArtifactType.Constitution => "Constitutions",
        WorkspaceArtifactType.Specification => "Spesifikasjoner",
        WorkspaceArtifactType.Plan => "Planer",
        WorkspaceArtifactType.Tasks => "Oppgaver",
        WorkspaceArtifactType.DataModel => "Datamodeller",
        WorkspaceArtifactType.Research => "Research",
        _ => ArtifactExplorerRoles.Label(role),
    };

    private static string Noun(WorkspaceArtifactType role, int count) => role switch
    {
        WorkspaceArtifactType.Constitution => count == 1 ? "constitution" : "constitutions",
        WorkspaceArtifactType.Specification => count == 1 ? "spesifikasjon" : "spesifikasjoner",
        WorkspaceArtifactType.Plan => count == 1 ? "plan" : "planer",
        WorkspaceArtifactType.Tasks => count == 1 ? "oppgavesett" : "oppgavesett",
        WorkspaceArtifactType.DataModel => count == 1 ? "datamodell" : "datamodeller",
        WorkspaceArtifactType.Research => count == 1 ? "støttedokument" : "støttedokumenter",
        _ => "dokumenter",
    };

    /// <summary>The tester's review action for a role ("Gå gjennom spesifikasjoner"); Research has no explorer.</summary>
    public static (string Label, string? Href) ReviewAction(WorkspaceArtifactType role) => role == WorkspaceArtifactType.Research
        ? ("Støttedokumenter tas vare på som kontekst", null)
        : ($"Gå gjennom {(role == WorkspaceArtifactType.Tasks ? "oppgaver" : Noun(role, 2))}", ProjectInputPresentation.ExplorerRoute(role));

    /// <summary>
    /// One summary per role that has documents: "40 specifications found across 13 modules", how many places require clarification (genuine
    /// same-pack ambiguity only — valid separate packs never count), and shared/base notes. From the project-wide pack overview.
    /// </summary>
    public static IReadOnlyList<ImportRoleSummary> Contents(ProjectPackOverview overview) =>
        [.. overview.Roles.Where(r => r.Found).Select(r =>
        {
            var found = $"{r.Documents} {Noun(r.Role, r.Documents)} funnet" + (overview.HasModules ? $" i {r.ModulesWithRole} modul{S(r.ModulesWithRole)}" : "");
            var note = r.Role switch
            {
                WorkspaceArtifactType.Constitution when r.SharedDocuments > 0 => "Felles constitutions funnet",
                WorkspaceArtifactType.DataModel when r.SharedDocuments > 0 && r.Documents > r.SharedDocuments => "Inkluderer felles modeller/basismodeller",
                WorkspaceArtifactType.Research => "Kontekst for den som går gjennom; gjennomgås ikke alene",
                _ => null,
            };
            var (label, href) = ReviewAction(r.Role);
            return new ImportRoleSummary(r.Role, Title(r.Role), found, note, r.Ambiguities.Count, label, href);
        })];

    /// <summary>
    /// The same summaries for one focused module only ("2 specifications for Autorisasjon"): the module's own documents plus the project-level
    /// shared documents that apply to it, and only the module's own ambiguities. Never the workspace totals, which belong to the project summary.
    /// </summary>
    public static IReadOnlyList<ImportRoleSummary> ModuleContents(ProjectPackOverview overview, ArtifactModuleOverview modules, string module)
    {
        var label = ArtifactModules.Label(module);
        var summaries = new List<ImportRoleSummary>();
        foreach (var role in modules.Roles)
        {
            var own = role.Candidates.Where(a => a.Module == module).ToList();
            var projectShared = module == ArtifactModules.ProjectLevel ? 0
                : role.Candidates.Count(a => a.Module == ArtifactModules.ProjectLevel && a.Feature is null);
            if (own.Count == 0 && projectShared == 0) continue;
            var found = own.Count > 0
                ? $"{own.Count} {Noun(role.Role, own.Count)} for {label}" + (projectShared > 0 ? $" · pluss {projectShared} for hele prosjektet" : "")
                : $"Bruker {projectShared} {Noun(role.Role, projectShared)} for hele prosjektet";
            var ownShared = own.Count(a => a.Feature is null);
            var note = role.Role switch
            {
                WorkspaceArtifactType.Constitution when own.Count == 0 => "Felles constitution for hele prosjektet",
                WorkspaceArtifactType.Constitution when ownShared > 0 => "Delt av funksjonspakkene i denne modulen",
                WorkspaceArtifactType.DataModel when ownShared > 0 && own.Count > ownShared => "Inkluderer felles modeller/basismodeller",
                WorkspaceArtifactType.Research => "Kontekst for den som går gjennom; gjennomgås ikke alene",
                _ => null,
            };
            var clarify = overview.Role(role.Role).Ambiguities.Count(a => a.Module == module);
            var (action, href) = ReviewAction(role.Role);
            if (href is not null) action = own.Count > 0 ? $"{action} for {label}" : role.Role == WorkspaceArtifactType.Constitution ? "Gå gjennom felles constitution" : $"{action} (hele prosjektet)";
            summaries.Add(new ImportRoleSummary(role.Role, Title(role.Role), found, note, clarify, action, href));
        }
        return summaries;
    }

    /// <summary>
    /// The primary "next step" on Project Sources, in the context the tester chose: with a focused module the first explorer that holds that
    /// module's own documents ("Review Autorisasjon in Specification Explorer"), else the shared constitution ("Review shared constitution");
    /// without modules (or before one is chosen) the first explorer with documents. Research has no explorer.
    /// </summary>
    public static (string Route, string Label)? ReviewNext(IEnumerable<WorkspaceArtifactType> detected, ArtifactModuleOverview? modules)
    {
        var roles = detected.Where(r => r != WorkspaceArtifactType.Research).Distinct().ToList();
        if (roles.Count == 0) return null;
        static string Explorer(WorkspaceArtifactType role) => ArtifactExplorerRoles.Label(role) + " Explorer";
        if (modules is { HasModules: true, Focus: { } focus })
        {
            var label = ArtifactModules.Label(focus);
            if (roles.Cast<WorkspaceArtifactType?>().FirstOrDefault(r => modules.Roles.Any(o => o.Role == r && o.Candidates.Any(a => a.Module == focus))) is { } own)
                return (ProjectInputPresentation.ExplorerRoute(own), $"Gå gjennom {label} i {Explorer(own)}");
            if (roles.Contains(WorkspaceArtifactType.Constitution))
                return (ProjectInputPresentation.ExplorerRoute(WorkspaceArtifactType.Constitution), "Gå gjennom felles constitution");
        }
        return (ProjectInputPresentation.ExplorerRoute(roles[0]), $"Gå gjennom dokumentene i {Explorer(roles[0])}");
    }

    public static string Clarification(int count) => $"{count} må avklares";

    // ── Testing setup ────────────────────────────────────────────────────────────────

    /// <summary>A logical source in tester words. Technical terms (logical source, binding, IQR, Test Pack reference, IaC) stay in its details.</summary>
    public static ImportSetupLine Line(TestPackSourceStatus status)
    {
        var label = status.Role.Label;
        var optional = !SourceSetupPresentation.IsReference(status) && status.Role.Requirement != TestPackSourceRequirement.Required;
        var primary = SourceSetupPresentation.Primary(status, ProjectImportPresentation.ImportSourceHref);
        var infrastructure = status.Role.RequiresInfrastructureAsCode;
        var (state, attention) = status.State switch
        {
            TestPackSourceState.ReferenceAvailable => ("Innebygd testreferanse tilgjengelig", false),
            TestPackSourceState.ReferenceUnavailable => ("Innebygd testreferanse kunne ikke lastes", true),
            TestPackSourceState.ReviewRequired when SourceSetupPresentation.IsAmbiguous(status) =>
                ($"{status.Candidates.Select(c => c.Fingerprint).Distinct(StringComparer.Ordinal).Count()} mulige kilder funnet", true),
            TestPackSourceState.ReviewRequired => ("Kilde funnet · koblingen til integrasjonen må gjennomgås", true),
            TestPackSourceState.Bound or TestPackSourceState.Available or TestPackSourceState.AvailableNotBound when infrastructure => ("Infrastrukturinformasjon tilgjengelig", false),
            TestPackSourceState.Bound or TestPackSourceState.Available or TestPackSourceState.AvailableNotBound => ("Funnet", false),
            TestPackSourceState.NotProvided => (infrastructure ? "Valgfri infrastrukturinformasjon ikke lagt til" : "Valgfri · ikke lagt til", false),
            _ => ("Ikke funnet", true),
        };
        var action = attention || status.State is TestPackSourceState.NotProvided ? primary : null;
        return new ImportSetupLine(status.Role.Key, label, state, attention, optional, action?.Text, action?.AccessibleName, action?.Href);
    }

    /// <summary>The testing packs to show under "Testing setup detected". Once anything is imported every pack is shown, so a missing source says
    /// what was checked. With nothing imported (first start, or after Reset Local Data) a built-in pack whose sources are all missing was not
    /// detected and is left out; a pack with a found source or a checked near miss still shows.</summary>
    /// <remarks>2026-12-09 (Import overhaul): a pack is shown only when something imported relates to it — one of its sources is found, bound, under
    /// review or nearly matched. Before, every installed pack (Skolenærvær Testing with «MU source missing») was listed for any project once anything
    /// was imported, so an unrelated project «needed attention» for sources it never had.</remarks>
    public static IReadOnlyList<TestPackSourceSetup> DetectedPacks(SourceSetupView? setup, bool anythingImported = false) =>
        setup is null ? [] : [.. setup.Packs.Where(Relevant)];

    /// <summary>Something imported relates to the pack: a source is found, bound, under review or nearly matched.</summary>
    public static bool Relevant(TestPackSourceSetup pack) =>
        pack.Sources.Any(s => s.NearMisses.Count > 0 || s.State is TestPackSourceState.Bound or TestPackSourceState.Available
            or TestPackSourceState.AvailableNotBound or TestPackSourceState.ReviewRequired);

    /// <summary>"1 setup item requires attention" or "No setup item requires attention".</summary>
    public static string SetupHeadline(TestPackSourceSetup pack)
    {
        var n = pack.Sources.Select(Line).Count(l => l.NeedsAttention);
        return n == 0 ? "Ingenting i oppsettet trenger oppfølging" : $"{n} punkt{(n == 1 ? "" : "er")} i oppsettet trenger oppfølging";
    }

    // ── Needs attention ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Genuine, actionable conditions only, most important first: same-pack document ambiguity (never valid separate packs), a testing source
    /// with several possible matches or none, a source analysis that could not be created, and — as a note — no test environment selected.
    /// </summary>
    /// <summary>
    /// The required sources of each test pack that recognised this import's source (from its components and projects, never the file name) and
    /// are not imported yet. Generic over packs: one source of a multi-system pack (a message hub) says which other system's source (the
    /// downstream application) is needed, and which journeys wait for it. Infrastructure, optional and built-in reference sources never count.
    /// </summary>
    public static IReadOnlyList<PartnerSourceGap> PartnerSourceGaps(SourceSetupView? setup, Guid? snapshotId)
    {
        if (setup is null || snapshotId is not { } id) return [];
        var gaps = new List<PartnerSourceGap>();
        foreach (var pack in setup.Packs)
        {
            static bool Imported(TestPackSourceRole role) => role.Provider == TestPackSourceProvider.ImportedSource && !role.RequiresInfrastructureAsCode;
            var recognised = pack.Sources.Where(s => Imported(s.Role) && s.Candidates.Any(c => c.SnapshotId == id)).ToList();
            if (recognised.Count == 0) continue;
            var asLabel = string.Join(" og ", recognised.Select(s => s.Role.Label).Distinct());
            foreach (var missing in pack.Sources.Where(s => Imported(s.Role) && s.Role.Requirement == TestPackSourceRequirement.Required
                         && s.State == TestPackSourceState.Missing && !recognised.Contains(s)))
            {
                var line = Line(missing);
                gaps.Add(new(pack.PackId, pack.DisplayName, asLabel, missing.Role.Key, missing.Role.Label, missing.Role.ExpectedArtifact is { Length: > 0 } a ? a : null,
                    [.. missing.Role.Journeys.Select(j => pack.JourneyNames.TryGetValue(j, out var name) ? name : j).Distinct()], line.ActionLabel, line.Href));
            }
        }
        return gaps;
    }

    /// <summary>"Also import the M2LB application source: this ZIP is MU in Skolenærvær Testing …" — one plain sentence per gap.</summary>
    public static string PartnerSourceText(PartnerSourceGap gap) =>
        $"Denne ZIP-en ble gjenkjent som {gap.RecognisedAs} i {gap.PackName}, som virker sammen med {gap.MissingLabel}. "
        + (gap.Journeys.Count > 0 ? $"Testscenarioene for {string.Join(", ", gap.Journeys)} trenger også kilden til {gap.MissingLabel}. " : "")
        + $"Importer {gap.ExpectedArtifact ?? $"kilden til {gap.MissingLabel}"} også — rekkefølgen spiller ingen rolle. Gjenkjent ut fra komponentene og prosjektene i koden, ikke filnavnet.";

    /// <param name="analysis">2026-12-13 (status honesty): the Kildeanalyse badge the same card shows. A partial or failed analysis is something to
    /// follow up, so «Trenger oppfølging» never says «ingenting å løse» next to a red «Feilet» or amber «Delvis».</param>
    public static IReadOnlyList<ImportAttentionItem> Attention(CurrentWorkspaceSnapshot? workspace, SourceSetupView? setup, ProjectImportCurrentSource? source, bool environmentSelected,
        ImportSourceAnalysis? analysis = null)
    {
        var items = new List<ImportAttentionItem>();
        var partners = PartnerSourceGaps(setup, source?.SnapshotId);
        if (workspace?.Overview is { } o)
        {
            foreach (var role in o.Roles.Where(r => r.Ambiguities.Count > 0))
            {
                var n = role.Ambiguities.Count;
                var noun = Noun(role.Role, n);
                items.Add(new($"ambiguous-{role.Role}", $"{n} {noun} må avklares",
                    $"Flere mulige filer i én funksjon eller mappe — hvor: {string.Join("; ", role.Ambiguities.Select(a => a.Where))}.", "Velg fil",
                    ProjectInputPresentation.ExplorerRoute(role.Role)));
            }
        }
        foreach (var pack in (setup?.Packs ?? []).Where(Relevant))
            foreach (var status in pack.Sources)
            {
                var line = Line(status);
                if (!line.NeedsAttention || line.Optional) continue;
                // The exact role that is missing ("M2LB application source missing"), and what was checked — never "M2LB: Not found".
                var text = status.State switch
                {
                    _ when SourceSetupPresentation.IsAmbiguous(status) => $"Kilden {status.Role.Label} må avklares",
                    TestPackSourceState.Missing => $"Kilden {status.Role.Label} mangler",
                    TestPackSourceState.ReviewRequired => $"Koblingen til kilden {status.Role.Label} må gjennomgås",
                    _ => $"{status.Role.Label}: {line.State}",
                };
                var expected = status.State == TestPackSourceState.Missing && status.Role.ExpectedArtifact is { Length: > 0 } artifact ? $" Forventet: {artifact}." : "";
                // The source this import works with: say why it matters for this import instead of only "missing".
                if (partners.FirstOrDefault(g => g.PackId == pack.PackId && g.RoleKey == status.Role.Key) is { } partner)
                {
                    items.Add(new($"setup-{pack.PackId}-{status.Role.Key}", $"Importer også kilden {status.Role.Label}", PartnerSourceText(partner),
                        line.ActionLabel ?? "Importer ZIP", line.Href ?? "#pi-setup-heading", Group: ImportAttentionGroup.TestingSetup));
                    continue;
                }
                items.Add(new($"setup-{pack.PackId}-{status.Role.Key}", text, $"{pack.DisplayName}: {SourceSetupPresentation.Sentence(status)}{expected}",
                    line.ActionLabel ?? "Se oppsettet", line.Href ?? "#pi-setup-heading", Group: ImportAttentionGroup.TestingSetup));
            }
        if (source is { SnapshotId: null, SourceDetected: true })
            items.Add(new("source-analysis", "Kildeanalysen ble ikke laget for dette prosjektet", source.Detail, source.CanRetry ? "Prøv igjen" : "Vis detaljer", "#pi-current-heading",
                Group: ImportAttentionGroup.SourceAnalysis));
        else if (source?.SnapshotId is { } analysedSnapshot && analysis is { State: ImportAnalysisState.Partial or ImportAnalysisState.Failed or ImportAnalysisState.NoApplicationCode, Tone: not ProjectImportTone.Available } partial)
            items.Add(new("source-analysis", partial.State == ImportAnalysisState.Failed ? "Kildeanalysen feilet" : $"Kildeanalysen er {partial.Status.ToLowerInvariant()}",
                partial.Explanation, "Se detaljene i analysen", ProjectImportPresentation.SourceAnalysisHref(analysedSnapshot), Group: ImportAttentionGroup.SourceAnalysis));
        if (!environmentSelected)
            items.Add(new("test-environment", "Ingen testmiljø valgt", "Integrasjonsgjennomganger og kjøringer trenger et testmiljø. Gjennomgang av dokumenter gjør ikke det.",
                "Velg testmiljø", NavigationCatalog.TargetEnvironmentsRoute, Informational: true, Group: ImportAttentionGroup.Environment));
        return items;
    }

    /// <summary>Attention items grouped by who resolves them, in a fixed order (documents, testing setup, source analysis, environment).</summary>
    public static IReadOnlyList<(ImportAttentionGroup Group, string Title, IReadOnlyList<ImportAttentionItem> Items)> Grouped(IReadOnlyList<ImportAttentionItem> items) =>
        [.. items.GroupBy(i => i.Group).OrderBy(g => g.Key).Select(g => (g.Key, GroupTitle(g.Key), (IReadOnlyList<ImportAttentionItem>)g.ToList()))];

    public static string GroupTitle(ImportAttentionGroup group) => group switch
    {
        ImportAttentionGroup.Documents => "Prosjektdokumenter",
        ImportAttentionGroup.TestingSetup => "Testoppsett",
        ImportAttentionGroup.SourceAnalysis => "Kildeanalyse",
        _ => "Testmiljø",
    };

    // ── Previously imported projects ─────────────────────────────────────────────────

    private static readonly string[] Months = ["jan.", "feb.", "mars", "apr.", "mai", "juni", "juli", "aug.", "sep.", "okt.", "nov.", "des."];

    /// <summary>"24. okt. 2026" (bokmål; built by hand so it does not depend on the browser's culture data).</summary>
    public static string Date(DateTimeOffset at) { var d = at.ToLocalTime(); return $"{d.Day}. {Months[d.Month - 1]} {d.Year}"; }

    /// <summary>An area status in words: "Not detected", "Not analyzed" (the snapshot predates the area).</summary>
    public static string AreaStatus(string status) => status switch
    {
        "NotDetected" => "Ikke funnet",
        "NotAnalyzed" => "Ikke analysert",
        "Complete" => "Fullført",
        "Partial" => "Delvis",
        "Failed" => "Feilet",
        "Unsupported" => "Ikke støttet",
        "Ready" => "Klar",
        _ => status,
    };

    /// <summary>"Importert 24. okt. 2026".</summary>
    public static string Imported(DateTimeOffset at) => "Importert " + Date(at);

    /// <summary>"Kildekode + 2 dokumenter", "Bare kildekode", "2 dokumenter" — what the earlier import holds.</summary>
    public static string Contents(PreviousImportRow row)
    {
        var documents = row.Documents.StartsWith("Ingen ", StringComparison.Ordinal) ? null : row.Documents.Split(" · ")[0];
        return (row.HasSource, documents) switch
        {
            (true, { } d) => $"Kildekode + {d}",
            (true, null) => "Bare kildekode",
            (false, { } d) => d,
            _ => "Ingenting registrert",
        };
    }

}
