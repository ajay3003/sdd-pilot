using System.Text.Json.Serialization;

namespace BirkNext.Specifications;

/// <summary>
/// The specification format of one application (System Settings → Spesifikasjonsformat, 2026-11-27). Chosen explicitly per application; the
/// default is <see cref="SpecKit"/> (the existing route, unchanged). The format decides how FUTURE imports of the application's specifications
/// are processed; it never reinterprets a catalog already captured (each catalog records the route that produced it).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpecificationFormat
{
    SpecKit = 0,
    OpenSpec = 1,
    /// <summary>Per module (2026-12-01): Spec Kit modules are read by the Spec Kit route and OpenSpec folders by the OpenSpec route, into ONE catalog
    /// of the import. For an application whose modules use different formats.</summary>
    Mixed = 2,
}

/// <summary>The route marker a captured specification catalog carries in its fingerprint. Immutable: set when the catalog is written.</summary>
public static class SpecificationFormatMarker
{
    /// <summary>Fingerprint prefix of a catalog produced by the OpenSpec route ("os1-" + 60 hex). Spec Kit fingerprints are plain 64-hex SHA-256.</summary>
    public const string OpenSpecPrefix = "os1-";

    /// <summary>Fingerprint prefix of a catalog read per module (Spec Kit modules + OpenSpec folders, 2026-12-01).</summary>
    public const string MixedPrefix = "mx1-";

    /// <summary>True when the catalog CONTAINS OpenSpec content (an OpenSpec or a mixed catalog): the OpenSpec model, status and rules apply to its
    /// OpenSpec part.</summary>
    public static bool IsOpenSpec(string? catalogFingerprint) => catalogFingerprint is not null
        && (catalogFingerprint.StartsWith(OpenSpecPrefix, StringComparison.Ordinal) || catalogFingerprint.StartsWith(MixedPrefix, StringComparison.Ordinal));

    public static bool IsMixed(string? catalogFingerprint) => catalogFingerprint is not null && catalogFingerprint.StartsWith(MixedPrefix, StringComparison.Ordinal);

    /// <summary>The format reads OpenSpec documents (OpenSpec or per module).</summary>
    public static bool ContainsOpenSpec(SpecificationFormat? format) => format is SpecificationFormat.OpenSpec or SpecificationFormat.Mixed;

    /// <summary>The discovery limitation (and basis problem) when the application uses OpenSpec but no OpenSpec catalog is stored for the source
    /// (G11, 2026-12-01). One text, so a dashboard can recognise it and say why its specification figures are empty.</summary>
    public const string OpenSpecCatalogMissing = "Applikasjonen bruker OpenSpec, men ingen OpenSpec-behandlet spesifikasjon er importert for denne kildeversjonen "
        + "(se OpenSpec-statusen på Testoversikt). Spesifikasjonsscenarioer er derfor ikke med, og nettleserens Spec Kit-tolkning brukes ikke som reserve; importer kilden på nytt.";

    public static SpecificationFormat FormatOf(string? catalogFingerprint) =>
        IsMixed(catalogFingerprint) ? SpecificationFormat.Mixed : IsOpenSpec(catalogFingerprint) ? SpecificationFormat.OpenSpec : SpecificationFormat.SpecKit;

    public static string Label(SpecificationFormat format) => format switch
    {
        SpecificationFormat.OpenSpec => "OpenSpec",
        SpecificationFormat.Mixed => "Spec Kit + OpenSpec",
        _ => "Spec Kit",
    };

    /// <summary>Prefix of every identity the OpenSpec route generates. These are BirkNext keys, never identifiers written in the source.</summary>
    public const string OpenSpecKeyPrefix = "os:";

    /// <summary>A requirement id as a tester reads it (G5, 2026-12-01): an OpenSpec key «os:auth/session-timeout» is shown as «auth › session-timeout»
    /// (capability › requirement); every other id unchanged. Display only: links, search and storage keep the key.</summary>
    public static string DisplayRequirementId(string? id) =>
        id is null ? "" : IsGeneratedOpenSpecKey(id) ? id[OpenSpecKeyPrefix.Length..].Replace("/", " › ", StringComparison.Ordinal) : id;

    /// <summary>The explanation shown with an OpenSpec key (tooltip); null for other ids.</summary>
    public static string? RequirementKeyExplanation(string? id) =>
        IsGeneratedOpenSpecKey(id) ? $"OpenSpec-krav har ingen ID i kilden. BirkNext-nøkkelen {id} er laget av capability og kravnavn; et nytt navn gir en ny nøkkel." : null;

    /// <summary>True for a requirement/scenario key the OpenSpec route generated (not an id authored in the specification).</summary>
    public static bool IsGeneratedOpenSpecKey(string? id) => id is not null && id.StartsWith(OpenSpecKeyPrefix, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One application's configured format, as System Settings shows it.</summary>
public sealed record SpecificationFormatApplication
{
    public string ApplicationKey { get; init; } = "";
    public string ApplicationName { get; init; } = "";
    public SpecificationFormat Format { get; init; }
    /// <summary>True when the format was never chosen explicitly (the default <see cref="SpecificationFormat.SpecKit"/> applies).</summary>
    public bool IsDefault { get; init; } = true;
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? UpdatedBy { get; init; }
    public int Imports { get; init; }
    public DateTimeOffset? LatestImportedAt { get; init; }
    /// <summary>The project keys («import:…») of the application's imports, newest first (for the read-only OpenSpec views).</summary>
    public List<string> Projects { get; init; } = [];
    /// <summary>Format changes of the application, newest first (System Settings or Project Import, 2026-12-01).</summary>
    public List<SpecificationFormatHistoryItem> History { get; init; } = [];
}

/// <summary>One recorded format change: from, to, when and by whom (a tester in System Settings, or «Prosjektimport (…)»).</summary>
public sealed record SpecificationFormatHistoryItem(SpecificationFormat From, SpecificationFormat To, DateTimeOffset At, string By);

public sealed record SpecificationFormatSettingsView
{
    public List<SpecificationFormatApplication> Applications { get; init; } = [];
    public bool CanWrite { get; init; }
    public SpecificationFormat DefaultFormat { get; init; } = SpecificationFormat.SpecKit;
}

/// <summary>What changing an application's format affects, shown before saving.</summary>
public sealed record SpecificationFormatImpact
{
    public string ApplicationKey { get; init; } = "";
    public string ApplicationName { get; init; } = "";
    public SpecificationFormat Current { get; init; }
    public SpecificationFormat Requested { get; init; }
    public bool Changes { get; init; }
    /// <summary>The application already has imports (snapshots/specification catalogs): a confirmation is required to change the format.</summary>
    public bool HasImportedData { get; init; }
    public int Imports { get; init; }
    public int SpecificationCatalogs { get; init; }
    public int SpecKitCatalogs { get; init; }
    public int OpenSpecCatalogs { get; init; }
    public int TestPlans { get; init; }
    public int TestCases { get; init; }
    /// <summary>Plain-language consequences (Norwegian), in order.</summary>
    public List<string> Consequences { get; init; } = [];
    public bool RequiresConfirmation { get; init; }
}

public sealed record SaveSpecificationFormatRequest
{
    public string ApplicationKey { get; init; } = "";
    public SpecificationFormat Format { get; init; }
    /// <summary>The user confirmed the impact preview (required when the application already has imported data).</summary>
    public bool ConfirmImpact { get; init; }
}

/// <summary>How well each BirkNext module is verified for a format.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FormatConsumerSupport { Supported, PreviewOnly, NotVerified, NotSupported }

public sealed record FormatConsumerStatus(string Module, FormatConsumerSupport SpecKit, FormatConsumerSupport OpenSpec, string Basis);

// ── OpenSpec source status (read model for Testoversikt, System Settings and Data Quality) ───────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OpenSpecLifecycleState { CurrentBaseline, ProposedChange, ArchivedChange }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OpenSpecDeltaOperation { Added, Modified, Removed, Renamed }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OpenSpecDiagnosticSeverity { Info, Warning, Error }

public sealed record OpenSpecDiagnosticView(string Code, OpenSpecDiagnosticSeverity Severity, string Message, string? Path, int? Line, string? ChangeId = null);

/// <summary>One delta operation of a change, with its resolution against the current baseline.</summary>
public sealed record OpenSpecDeltaView
{
    public OpenSpecDeltaOperation Operation { get; init; }
    public string Capability { get; init; } = "";
    public string RequirementName { get; init; } = "";
    public string? RenamedTo { get; init; }
    /// <summary>The current-baseline requirement key this operation targets, when deterministic and unambiguous; null otherwise.</summary>
    public string? BaselineRequirementKey { get; init; }
    /// <summary>"Resolved", "NewRequirement", "Unresolved", "Conflict", "TargetExists".</summary>
    public string Resolution { get; init; } = "";
    public int Scenarios { get; init; }
    public string Path { get; init; } = "";
    public int? Line { get; init; }
}

public sealed record OpenSpecChangeView
{
    public string ChangeKey { get; init; } = "";
    public string ChangeId { get; init; } = "";
    public OpenSpecLifecycleState State { get; init; }
    public string? Title { get; init; }
    public List<string> Documents { get; init; } = [];
    public List<OpenSpecDeltaView> Deltas { get; init; } = [];
    /// <summary>The change's tasks.md checklist as stated in the source (null without tasks.md): progress the authors report, not verified work.</summary>
    public int? TasksTotal { get; init; }
    public int? TasksDone { get; init; }
}

public sealed record OpenSpecCapabilityView(string Capability, string Path, int Requirements, int Scenarios, int RequirementsWithoutScenarios);

/// <summary>Document inventory of one import as the OpenSpec route classified it (every Markdown/config file is in exactly one bucket).</summary>
public sealed record OpenSpecDocumentInventory
{
    public int Discovered { get; init; }
    public int CurrentSpecifications { get; init; }
    public int ActiveChangeDocuments { get; init; }
    public int ActiveDeltaSpecifications { get; init; }
    public int ArchivedChangeDocuments { get; init; }
    public int SupportingDocuments { get; init; }
    public int Configuration { get; init; }
    public int NotOpenSpec { get; init; }
    public int Unsupported { get; init; }
}

public sealed record OpenSpecSourceStatus
{
    public string ProjectKey { get; init; } = "";
    /// <summary>The format of the project's current catalog (the route that produced it).</summary>
    public SpecificationFormat CatalogFormat { get; init; }
    /// <summary>The application's configured format now (may differ: a switch affects future imports only).</summary>
    public SpecificationFormat? ConfiguredFormat { get; init; }
    public string? ApplicationKey { get; init; }
    public int? CatalogRevision { get; init; }
    public DateTimeOffset? CapturedAt { get; init; }
    /// <summary>True when the OpenSpec source model of the catalog is available (false = NOT VERIFIED: only the catalog is held).</summary>
    public bool ModelAvailable { get; init; }
    public string? SchemaName { get; init; }
    /// <summary>"BuiltIn" (no config / spec-driven), "Unknown" (a custom schema BirkNext does not verify).</summary>
    public string? SchemaState { get; init; }
    public OpenSpecDocumentInventory? Inventory { get; init; }
    public int CurrentRequirements { get; init; }
    public int CurrentScenarios { get; init; }
    public int CurrentRequirementsWithoutScenarios { get; init; }
    public List<OpenSpecCapabilityView> Capabilities { get; init; } = [];
    public List<OpenSpecChangeView> ActiveChanges { get; init; } = [];
    public List<OpenSpecChangeView> ArchivedChanges { get; init; } = [];
    public List<OpenSpecDiagnosticView> Diagnostics { get; init; } = [];
    /// <summary>The last OpenSpec route outcome of this project when it produced no catalog (e.g. no openspec/ folder): shown, never hidden.</summary>
    public string? RouteProblem { get; init; }
    public List<string> Notes { get; init; } = [];
}

// ── OpenSpec source changes (Phase 11) ──────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OpenSpecChangeKind { NewRequirement, ModifiedRequirement, RemovedRequirement, RenamedRequirement, NewScenario, ModifiedScenario, RemovedScenario }

public sealed record OpenSpecAffectedCase(Guid PlanId, string PlanName, string CaseId, string Title, string Evidence);

public sealed record OpenSpecSourceChange
{
    public OpenSpecChangeKind Kind { get; init; }
    public string Capability { get; init; } = "";
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string? PreviousKey { get; init; }
    public string Evidence { get; init; } = "";
    /// <summary>True for a proposal's prospective impact (not in the baseline); false for an accepted baseline change.</summary>
    public bool Prospective { get; init; }
    public string? ChangeId { get; init; }
    public List<OpenSpecAffectedCase> AffectedCases { get; init; } = [];
}

public sealed record OpenSpecSourceChangeReport
{
    public string ProjectKey { get; init; } = "";
    public int? PreviousRevision { get; init; }
    public int? CurrentRevision { get; init; }
    /// <summary>Accepted baseline changes: previous effective baseline → current effective baseline.</summary>
    public List<OpenSpecSourceChange> BaselineChanges { get; init; } = [];
    /// <summary>Prospective impact of active proposals on the current baseline (never applied).</summary>
    public List<OpenSpecSourceChange> ProposedImpact { get; init; } = [];
    public List<string> Notes { get; init; } = [];
}

// ── OpenSpec reconciliation (Data Quality, Phase 13) ───────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReconciliationStatus { Pass, Fail, NotVerified, NotApplicable }

public sealed record ReconciliationCheck(string Id, string Title, ReconciliationStatus Status, string Expected, string Observed, string Detail);

public sealed record OpenSpecReconciliationReport
{
    public string ProjectKey { get; init; } = "";
    public SpecificationFormat CatalogFormat { get; init; }
    public int? CatalogRevision { get; init; }
    public DateTimeOffset ComputedAt { get; init; }
    public ReconciliationStatus Overall { get; init; }
    public List<ReconciliationCheck> Checks { get; init; } = [];
    public List<string> Notes { get; init; } = [];
}

/// <summary>What an archive's paths show about its specification format (Project Import, 2026-12-01).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpecificationFormatDetectionKind { None, SpecKit, OpenSpec, Both }

/// <summary>The detection result with its basis. <see cref="Format"/> is null when nothing or both formats were found (then nothing is guessed).</summary>
public sealed record SpecificationFormatDetection
{
    public SpecificationFormatDetectionKind Kind { get; init; }
    /// <summary>OpenSpec roots (the folders named «openspec» that hold OpenSpec structure), e.g. «openspec», «M/openspec».</summary>
    public List<string> OpenSpecRoots { get; init; } = [];
    /// <summary>Distinct current OpenSpec capabilities (<c>openspec/specs/&lt;capability&gt;/spec.md</c>).</summary>
    public int Capabilities { get; init; }
    /// <summary>Spec Kit feature specifications (<c>specs/&lt;feature&gt;/spec.md</c> outside any OpenSpec tree).</summary>
    public int SpecKitFeatures { get; init; }
    /// <summary>Per module (2026-12-01): the folders holding Spec Kit <c>specs/</c> («Prosjektnivå» for a root <c>specs/</c>) and the folders holding an
    /// OpenSpec root («Prosjektnivå» for a root <c>openspec/</c>); the archive's wrapper folder is left out.</summary>
    public List<string> SpecKitModules { get; init; } = [];
    public List<string> OpenSpecModules { get; init; } = [];
    /// <summary>Both formats → <see cref="SpecificationFormat.Mixed"/> (each module in its own format; nothing is dropped or guessed).</summary>
    public SpecificationFormat? Format => Kind switch
    {
        SpecificationFormatDetectionKind.OpenSpec => SpecificationFormat.OpenSpec,
        SpecificationFormatDetectionKind.SpecKit => SpecificationFormat.SpecKit,
        SpecificationFormatDetectionKind.Both => SpecificationFormat.Mixed,
        _ => null,
    };
    /// <summary>What was found, for the tester (Norwegian, shown on the import page).</summary>
    public string Basis { get; init; } = "";
}

/// <summary>
/// Detects the specification format from an archive's entry paths (Project Import, 2026-12-01). Pure: paths only, no content.
/// OpenSpec = an «openspec» folder with OpenSpec structure (<see cref="BirkNext.TestPlanning.ModuleStructure.OpenSpecIndex"/>, rule D4);
/// Spec Kit = <c>specs/&lt;feature&gt;/spec.md</c> outside any OpenSpec tree. Both or neither: <see cref="SpecificationFormatDetection.Format"/> is null.
/// </summary>
public static class SpecificationFormatDetector
{
    public static SpecificationFormatDetection Detect(IEnumerable<string> paths)
    {
        var roots = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var capabilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var features = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Replace('\\', '/').Trim('/')).ToList();
        // The archive's wrapper folder (every entry below one folder) is not a module.
        var firsts = all.Select(p => p.Split('/')).ToList();
        var wrapper = firsts.Count > 0 && firsts.All(x => x.Length > 1) && firsts.Select(x => x[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? firsts[0][0] : null;
        string ModuleOf(string[] segments, int folderIndex)
        {
            var start = wrapper is not null && segments.Length > 0 && segments[0].Equals(wrapper, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            return folderIndex > start ? string.Join('/', segments[start..folderIndex]) : "Prosjektnivå";
        }
        var specKitModules = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var openSpecModules = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in all)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var segments = raw.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var i = BirkNext.TestPlanning.ModuleStructure.OpenSpecIndex(segments);
            if (i >= 0)
            {
                var root = string.Join('/', segments[..(i + 1)]);
                roots.Add(root);
                openSpecModules.Add(ModuleOf(segments, i));
                // openspec/specs/<capability>/…/spec.md (nested capability folders count as one capability path)
                if (segments.Length >= i + 4 && segments[i + 1].Equals("specs", StringComparison.OrdinalIgnoreCase) && segments[^1].Equals("spec.md", StringComparison.OrdinalIgnoreCase))
                    capabilities.Add(root + "|" + string.Join('/', segments[(i + 2)..^1]));
                continue;
            }
            for (var k = 0; k + 2 < segments.Length; k++)
                if (segments[k].Equals("specs", StringComparison.OrdinalIgnoreCase) && k + 2 == segments.Length - 1 && segments[^1].Equals("spec.md", StringComparison.OrdinalIgnoreCase))
                {
                    features.Add(string.Join('/', segments[..^1]));
                    specKitModules.Add(ModuleOf(segments, k));
                }
        }
        var kind = (roots.Count > 0, features.Count > 0) switch
        {
            (true, true) => SpecificationFormatDetectionKind.Both,
            (true, false) => SpecificationFormatDetectionKind.OpenSpec,
            (false, true) => SpecificationFormatDetectionKind.SpecKit,
            _ => SpecificationFormatDetectionKind.None,
        };
        string Roots() => string.Join(", ", roots.Take(3)) + (roots.Count > 3 ? $" (+{roots.Count - 3})" : "");
        var basis = kind switch
        {
            SpecificationFormatDetectionKind.OpenSpec => $"OpenSpec detected: {Roots()} ({capabilities.Count} capabilit{(capabilities.Count == 1 ? "y" : "ies")}).",
            SpecificationFormatDetectionKind.SpecKit => $"Spec Kit detected: {features.Count} specification{(features.Count == 1 ? "" : "s")} in specs/<feature>/spec.md.",
            SpecificationFormatDetectionKind.Both => $"Both formats are present. Each module is read in its own format: Spec Kit in {string.Join(", ", specKitModules)} ({features.Count} specification{(features.Count == 1 ? "" : "s")}) and OpenSpec in {string.Join(", ", openSpecModules)} ({capabilities.Count} capabilit{(capabilities.Count == 1 ? "y" : "ies")}).",
            _ => "No specification found (neither openspec/ nor specs/<feature>/spec.md).",
        };
        return new()
        {
            Kind = kind, OpenSpecRoots = [.. roots], Capabilities = capabilities.Count, SpecKitFeatures = features.Count, Basis = basis,
            SpecKitModules = [.. specKitModules], OpenSpecModules = [.. openSpecModules],
        };
    }
}
