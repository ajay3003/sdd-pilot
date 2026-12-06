using BirkNext.Integrations;

namespace BirkNext.Web.Services;

/// <summary>
/// Pure projection of a Security Classification review for the page and export. Source evidence, configuration and runtime observations
/// stay apart; Pass only appears for an executed live check; "No result" and "Not tested" are never shown as Pass.
/// </summary>
public static class ClassificationPresentation
{
    public static string Tone(ClassificationState state) => state switch
    {
        ClassificationState.Pass or ClassificationState.Verified => "ready",
        ClassificationState.SourceVerified or ClassificationState.Configured or ClassificationState.Observed => "info",
        ClassificationState.Fail or ClassificationState.IssueDetected => "fail",
        ClassificationState.Warning or ClassificationState.NeedsDecision or ClassificationState.DocumentedOnly or ClassificationState.NotFound or ClassificationState.Partial => "attention",
        _ => "muted",
    };

    public static string Tone(ClassificationOverall overall) => overall switch
    {
        ClassificationOverall.Verified => "ready",
        ClassificationOverall.IssueDetected => "fail",
        ClassificationOverall.Partial => "attention",
        _ => "muted",
    };

    public static string Tone(ClassificationSeverity severity) => severity switch
    {
        ClassificationSeverity.Critical or ClassificationSeverity.High => "fail",
        ClassificationSeverity.Medium => "attention",
        ClassificationSeverity.Low => "info",
        _ => "muted",
    };

    public static string Tone(CountComparisonState state) => state switch
    {
        CountComparisonState.Match => "info",
        CountComparisonState.Mismatch => "attention",
        _ => "muted",
    };

    public static string Tone(RepositoryTestCoverageState state) => state switch { RepositoryTestCoverageState.Present => "info", RepositoryTestCoverageState.UnitOnly => "attention", _ => "fail" };

    /// <summary>Label with the kind of pass: an unauthorized not-found is anti-disclosure behavior, not a generic Pass.</summary>
    public static string Cell(ClassificationObservation? observation) => observation is null ? "Ikke testet"
        : observation.State == ClassificationState.Pass && observation.Identity == ClassificationIdentity.Unauthorized && observation.Surface is ClassificationSurface.DirectProfile or ClassificationSurface.NonexistentComparison
            ? "Bestått – skjuler at barnet finnes" : State(observation.State);

    // ── Norwegian labels for the M01 page (the shared ClassificationLabels stay English for the backend and other consumers) ──

    public static string State(ClassificationState state) => state switch
    {
        ClassificationState.Pass => "Bestått",
        ClassificationState.Fail => "Feilet",
        ClassificationState.IssueDetected => "Problem funnet",
        ClassificationState.Warning => "Advarsel",
        ClassificationState.SourceVerified => "Bekreftet i kildekoden",
        ClassificationState.Configured => "Satt opp",
        ClassificationState.Observed => "Observert",
        ClassificationState.Verified => "Bekreftet",
        ClassificationState.Partial => "Delvis",
        ClassificationState.NotTested => "Ikke testet",
        ClassificationState.NotAvailable => "Ikke tilgjengelig",
        ClassificationState.NeedsDecision => "Trenger beslutning",
        ClassificationState.NotApplicable => "Ikke relevant",
        ClassificationState.NoIndicatorsObserved => "Ingen tegn observert",
        ClassificationState.DocumentedOnly => "Bare dokumentert",
        ClassificationState.NotFound => "Ikke funnet",
        ClassificationState.NotAssessedHere => "Ikke vurdert her",
        _ => state.ToString(),
    };

    /// <summary>Help text for states whose meaning is easy to confuse.</summary>
    public static string? StateHelp(ClassificationState state) => state switch
    {
        ClassificationState.NotAssessedHere => "Dette steget er viktig for hele flyten, men blir ikke vurdert her.",
        ClassificationState.NotApplicable => "Denne sjekken gjelder ikke her.",
        ClassificationState.NotAvailable => "Kilden ga ingen verdi. Det betyr ikke null.",
        _ => null,
    };

    public static string Overall(ClassificationOverall overall) => overall switch
    {
        ClassificationOverall.Verified => "Bekreftet",
        ClassificationOverall.Partial => "Delvis",
        ClassificationOverall.IssueDetected => "Problem funnet",
        _ => "Kan ikke testes",
    };

    public static string MissingGroup(ClassificationMissingGroup group) => group switch
    {
        ClassificationMissingGroup.SourceEvidence => "Kildebevis",
        ClassificationMissingGroup.RequiredForLiveChecks => "Testkontekst for kjøring",
        ClassificationMissingGroup.RuntimeEvidence => "Kjøringsbevis",
        _ => "Valgfritt / sekundært",
    };

    public static string Readiness(ClassificationReadiness status) => status switch
    {
        ClassificationReadiness.Ready => "Klar",
        ClassificationReadiness.Partial => "Delvis",
        ClassificationReadiness.Missing => "Mangler",
        ClassificationReadiness.NotAssessed => "Ikke vurdert",
        ClassificationReadiness.NotAvailable => "Ikke tilgjengelig",
        _ => "Slått av",
    };

    public static string TestType(ClassificationTestType type) => type switch
    {
        ClassificationTestType.Static => "Statisk sikkerhet",
        ClassificationTestType.Functional => "Funksjonell sikkerhet",
        ClassificationTestType.Negative => "Negativ sikkerhet",
        ClassificationTestType.NonFunctional => "Ikke-funksjonell sikkerhet",
        _ => "Datakonsistens",
    };

    public static string Area(ClassificationArea area) => area switch
    {
        ClassificationArea.Model => "Graderingsmodell",
        ClassificationArea.Pipeline => "CDC-flyt",
        ClassificationArea.Guard => "Sperre (guard)",
        ClassificationArea.DirectAccess => "Beskyttelse av direkte oppslag",
        ClassificationArea.Search => "Beskyttelse av søk",
        ClassificationArea.GraphQL => "GraphQL-beskyttelse",
        ClassificationArea.AuditAccess => "Tilgang til revisjonslogg",
        ClassificationArea.ChildAccess => "Tilgangskontroll per barn",
        ClassificationArea.Grants => "Gi / fjerne tilgang",
        ClassificationArea.EmergencyAccess => "Nødtilgang",
        ClassificationArea.ReadLogging => "Revisjon / logging av lesing",
        ClassificationArea.Caching => "Mellomlagring",
        ClassificationArea.Privacy => "Personvern i logging / telemetri",
        ClassificationArea.Observability => "Overvåking",
        ClassificationArea.Consistency => "Konsistent gradering",
        _ => "Tester i repoet",
    };

    public static string Surface(ClassificationSurface surface) => surface switch
    {
        ClassificationSurface.DirectProfile => "Direkte profil (hentBarn)",
        ClassificationSurface.Search => "Søk (soekBarn)",
        ClassificationSurface.SearchTotalCount => "Søk totaltAntall",
        ClassificationSurface.AuditLog => "Revisjonslogg (hentRevisjonslogg)",
        _ => "Uten tilgang mot barn som ikke finnes",
    };

    public static string Identity(ClassificationIdentity identity) => identity == ClassificationIdentity.Unauthorized ? "Uten tilgang" : "Med tilgang";

    public static string Severity(ClassificationSeverity severity) => severity switch
    {
        ClassificationSeverity.Critical => "Kritisk",
        ClassificationSeverity.High => "Høy",
        ClassificationSeverity.Medium => "Middels",
        ClassificationSeverity.Low => "Lav",
        _ => "Info",
    };

    public static string Coverage(RepositoryTestCoverageState state) => state switch
    {
        RepositoryTestCoverageState.UnitOnly => "Bare enhetstest (konstruert input)",
        RepositoryTestCoverageState.Missing => "Mangler",
        _ => "Finnes",
    };

    public static string Comparison(CountComparisonState state) => state switch
    {
        CountComparisonState.Match => "Like",
        CountComparisonState.Mismatch => "Ulike",
        CountComparisonState.NotComparable => "Kan ikke sammenlignes",
        _ => "Ikke tilgjengelig",
    };

    public static readonly (ClassificationIdentity Identity, ClassificationSurface Surface)[] MatrixColumns =
    [
        (ClassificationIdentity.Unauthorized, ClassificationSurface.DirectProfile), (ClassificationIdentity.Unauthorized, ClassificationSurface.NonexistentComparison),
        (ClassificationIdentity.Unauthorized, ClassificationSurface.Search), (ClassificationIdentity.Unauthorized, ClassificationSurface.SearchTotalCount),
        (ClassificationIdentity.Unauthorized, ClassificationSurface.AuditLog),
        (ClassificationIdentity.Authorized, ClassificationSurface.DirectProfile), (ClassificationIdentity.Authorized, ClassificationSurface.Search), (ClassificationIdentity.Authorized, ClassificationSurface.AuditLog),
    ];

    public static ClassificationObservation? Observation(ClassificationReviewResult result, int level, ClassificationIdentity identity, ClassificationSurface surface) =>
        result.Live.Observations.FirstOrDefault(o => o.Nivaa == level && o.Identity == identity && o.Surface == surface);

    public static string LevelName(ClassificationLevel level) =>
        $"Nivå {level.Nivaa} — {level.Verdi}" + (level.BiRKKode is not null ? $" / {level.BiRKKode}" : "") + (level.ElementsKode is not null ? $" / {level.ElementsKode}" : "");

    /// <summary>
    /// "Source security review completed · 1 security concern · 3 evidence gaps · 2 review warnings · runtime: not tested · 0 live observations":
    /// a source-only review never reads as a runtime breach, and its categories are never merged into one finding count.
    /// </summary>
    public static string Headline(ClassificationReviewResult result)
    {
        var live = result.Live.Observations.Count(o => ClassificationLabels.IsRuntimeResult(o.State));
        var counts = result.Findings.GroupBy(ClassificationFindingCategories.Of).ToDictionary(g => g.Key, g => g.Count());
        int Count(ClassificationFindingCategory category) => counts.GetValueOrDefault(category);
        static string N(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        return $"{(live == 0 ? "Sikkerhetsvurdering av kildekoden fullført" : "Sikkerhetsvurdering fullført")} · {N(Count(ClassificationFindingCategory.SecurityFinding), "sikkerhetsproblem", "sikkerhetsproblemer")}"
            + $" · {N(Count(ClassificationFindingCategory.EvidenceGap), "bevishull", "bevishull")} · {N(Count(ClassificationFindingCategory.ReviewWarning), "advarsel", "advarsler")}"
            + $" · kjøring: {(live == 0 ? "ikke testet" : "testet bare på observerte flater")} · {N(live, "live-observasjon", "live-observasjoner")}";
    }

    /// <summary>The finding's normalized category label (shown beside its severity; never replacing it).</summary>
    public static string Category(ClassificationFinding finding) => ClassificationFindingCategories.Of(finding) switch
    {
        ClassificationFindingCategory.SecurityFinding => "Sikkerhetsfunn",
        ClassificationFindingCategory.EvidenceGap => "Bevishull",
        ClassificationFindingCategory.ReviewWarning => "Advarsel",
        ClassificationFindingCategory.RuntimeVerificationPending => "Venter på kjøringskontroll",
        _ => "Til informasjon",
    };

    /// <summary>Test-lead orientation line: findings, runtime checks and missing evidence (never merged into the finding count).</summary>
    public static string Orientation(ClassificationReviewResult result, int missing)
    {
        var high = result.Findings.Count(f => f.Severity is ClassificationSeverity.Critical or ClassificationSeverity.High);
        var runtime = result.Live.Observations.Count(o => ClassificationLabels.IsRuntimeResult(o.State));
        return $"{result.Findings.Count} funn · {high} høy/kritisk · Kjøringssjekker: {(runtime == 0 ? "Ikke kjørt" : $"{runtime} observasjoner")} · Manglende bevis: {missing}";
    }

    /// <summary>
    /// What the readiness card shows. Rows = grouped readiness (current, or recorded with a run); Items/LegacyItems = what older runs recorded.
    /// Recorded = a historical review's own snapshot (not today's configuration).
    /// </summary>
    public sealed record MissingView(IReadOnlyList<ClassificationReadinessRow> Rows, bool Recorded, IReadOnlyList<ClassificationMissingItem> Items, IReadOnlyList<string> LegacyItems)
    {
        /// <summary>Missing review prerequisites (Missing / Not available rows; secondary items are listed but not counted).</summary>
        public int Count => Rows.Count > 0 ? Rows.Count(r => r.Counts) : LegacyItems.Count > 0 ? LegacyItems.Count : Items.Count(i => i.Group != ClassificationMissingGroup.Secondary);
        public bool BlocksLiveChecks => Rows.Any(r => r.Group == ClassificationMissingGroup.RequiredForLiveChecks && r.Status == ClassificationReadiness.Missing)
            || Items.Any(i => i.Group == ClassificationMissingGroup.RequiredForLiveChecks) || LegacyItems.Count > 0;
        public bool NeedsContext => Rows.Any(r => r.ConfiguresContext) || Items.Any(i => i.ConfiguresContext) || LegacyItems.Count > 0;
    }

    /// <summary>Display order of the readiness groups: source evidence, runtime test context, runtime evidence, secondary.</summary>
    public static readonly ClassificationMissingGroup[] GroupOrder =
        [ClassificationMissingGroup.SourceEvidence, ClassificationMissingGroup.RequiredForLiveChecks, ClassificationMissingGroup.RuntimeEvidence, ClassificationMissingGroup.Secondary];

    public static string Tone(ClassificationReadiness status) => status switch
    {
        ClassificationReadiness.Ready => "ready",
        ClassificationReadiness.Partial => "attention",
        ClassificationReadiness.Missing => "attention",
        _ => "muted",
    };

    public static string Tone(ClassificationCoverageState state) => state switch
    {
        ClassificationCoverageState.Detected => "info",
        ClassificationCoverageState.Partial or ClassificationCoverageState.NotFound => "attention",
        _ => "muted",
    };

    /// <summary>
    /// The latest review (or none yet): computed from the CURRENT source scope and test context with the shared prerequisite rule, so selecting
    /// a snapshot or configuring the context updates it immediately. A historical review: that run's recorded snapshot, never recalculated.
    /// </summary>
    public static MissingView Missing(ClassificationReviewResult? result, bool isLatest, ClassificationTestContext context, ClassificationSourceReadiness source, IReadOnlyList<ClassificationLevel> levels,
        ClassificationSourceEvidence? evidence)
    {
        if (result is not null && !isLatest)
            return result.Readiness.Count > 0 ? new MissingView(result.Readiness, true, [], []) : result.MissingItems.Count > 0 ? new MissingView([], true, result.MissingItems, []) : new MissingView([], true, [], result.Missing);
        var metric = evidence?.Facts.FirstOrDefault(f => f.Id == "guard-metric")?.Title ?? result?.Checks.FirstOrDefault(c => c.CheckId == "guard-metric")?.Title;
        var rows = ClassificationPrerequisites.Readiness(source, levels, context,
            countsAvailable: result?.CountComparisons.Any(c => c.State is CountComparisonState.Match or CountComparisonState.Mismatch) ?? false,
            metricName: metric is null ? null : metric.StartsWith("Metric ") ? metric[7..] : metric,
            telemetryObserved: result?.Checks.Any(c => c.CheckId == "metric-runtime" && ClassificationLabels.IsRuntimeResult(c.State)) ?? false);
        return new MissingView(rows, false, [], []);
    }

    public static string ShortFingerprint(string fingerprint) => fingerprint.Length > 8 ? fingerprint[..8] + "…" : fingerprint;

    /// <summary>"M2LB · c850a1b2…" for each snapshot a fact, check or finding cites.</summary>
    public static string Sources(IEnumerable<ReviewSourceProvenance> sources) => string.Join(" · ", sources.Select(s => $"{s.Repository} {ShortFingerprint(s.Fingerprint)}"));

    /// <summary>A run's source as recorded: the exact Source Analysis scope, legacy uploaded archives, or none.</summary>
    public static string ScopeLine(ClassificationReviewResult result) => result.SourceScope is { } scope
        ? $"Hovedkilde {scope.Primary.Repository} · {ShortFingerprint(scope.Primary.Fingerprint)}" + (scope.Related.Count > 0 ? $" · Relatert {string.Join(", ", scope.Related.Select(r => $"{r.Repository} · {ShortFingerprint(r.Fingerprint)}"))}" : " · Ingen relatert kilde tatt med")
        : result.SourceArchives.Count > 0 ? $"Eldre kildeopplasting: {string.Join(", ", result.SourceArchives.Select(a => $"{a.FileName} (sha256 {ShortFingerprint(a.Sha256)})"))} – lastet opp før Source Analysis eide kildekoden; ingen snapshot-id"
        : "Ingen kildesnapshot ble valgt for denne vurderingen – kildesjekker ble ikke kjørt.";

    /// <summary>Groups for "View source evidence".</summary>
    public static string EvidenceGroup(ClassificationArea area) => area switch
    {
        ClassificationArea.Model => "Graderingsmodell",
        ClassificationArea.Pipeline or ClassificationArea.Guard => "Dataflyt (CDC)",
        ClassificationArea.GraphQL => "GraphQL / tilgangsvei",
        ClassificationArea.Caching or ClassificationArea.Privacy or ClassificationArea.Observability => "Personvern og overvåking",
        _ => "Tilgangskontroll",
    };

    public static readonly string[] EvidenceGroups = ["Graderingsmodell", "Dataflyt (CDC)", "Tilgangskontroll", "GraphQL / tilgangsvei", "Personvern og overvåking"];

    public const int MissingPreview = 6;

    public static readonly ClassificationTestType[] TestTypes = Enum.GetValues<ClassificationTestType>();

    public static string Location(SourceLocation location)
    {
        var parts = location.File.Split('/');
        return $"{string.Join('/', parts.Skip(Math.Max(0, parts.Length - 2)))}:{location.Line}";
    }

    public static string Locations(IEnumerable<SourceLocation> locations) => string.Join(", ", locations.Take(3).Select(Location));

    /// <summary>Mirrors the backend live gate for the pre-run message (the backend decides).</summary>
    public static (bool CanRun, string Reason) LiveReadiness(ClassificationTestContext context, string environmentType, bool hasToken)
    {
        if (environmentType == "Production") return (false, "Produksjon testes aldri.");
        var env = context.Environment?.ToUpperInvariant();
        if (env is not ("DEV" or "QA")) return (false, "Ingen godkjent DEV/QA-testkontekst er satt opp. Vurderingen kjører bare kilde- og konfigurasjonssjekker.");
        var allowed = env == "DEV" ? new[] { "Local", "Development" } : ["QA", "Test"];
        if (!allowed.Contains(environmentType)) return (false, $"Testkonteksten gjelder {env}, men aktivt målmiljø er {environmentType}.");
        if (!context.ApprovedByTestLead) return (false, "Testleder har ikke godkjent testkonteksten.");
        if (string.IsNullOrWhiteSpace(context.GraphQlEndpoint) || context.TestChildren.Count == 0) return (false, "Testkonteksten trenger et GraphQL-endepunkt og minst ett syntetisk testbarn.");
        if (!hasToken) return (false, "Skriv inn minst ett token for en testidentitet for denne kjøringen (lagres aldri).");
        return (true, "Trygge GraphQL-spørringer, bare for testbarna som er satt opp.");
    }
}
