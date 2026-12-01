using BirkNext.Api.Services.Specifications.OpenSpec;
using BirkNext.Specifications;

namespace BirkNext.Api.Services.Specifications;

/// <summary>What one routed capture did. <see cref="Catalog"/> is null when nothing was captured (no specification, or a route problem).</summary>
public sealed record SpecificationRouteOutcome(SpecificationFormat Format, SpecificationCatalogView? Catalog, string? ProblemCode = null, string? Problem = null);

/// <summary>One import's specification documents as the router receives them.</summary>
/// <param name="ConfigurationFiles">YAML/JSON files of the import (only openspec/config.yaml|yml is read, as text, by the OpenSpec route).</param>
/// <param name="AllPaths">Every entry path of the import (G16 fix, 2026-12-01): the OpenSpec route decides the shared archive folder from these, not from
/// the Markdown documents alone. Null = only the documents are known (earlier behaviour).</param>
public sealed record SpecificationRouteRequest(string? ApplicationKey, string ImportId, string? ArchiveSha256, Guid? SnapshotId,
    IReadOnlyList<SpecificationCatalogService.Document> Documents, IReadOnlyList<SpecificationCatalogService.Document>? ConfigurationFiles = null,
    IReadOnlyList<string>? AllPaths = null, SpecificationFormat? Format = null);

/// <summary>
/// The single routing boundary between specification formats (2026-11-27). Reads the application's explicitly configured format
/// (<see cref="SpecificationFormatSettingsStore"/>, default Spec Kit) and sends the import's documents to exactly one route:
/// <list type="bullet">
/// <item><b>SpecKit</b> → <see cref="SpecificationCatalogService.CaptureAsync"/> with the same arguments as before this router existed (unchanged).</item>
/// <item><b>OpenSpec</b> → <see cref="OpenSpecProcessingRoute"/>. A failure is reported; it never falls back to Spec Kit, and document content never
/// overrides the setting.</item>
/// </list>
/// Readers of captured catalogs use <see cref="FormatOfCatalog"/> (the route that produced the catalog, recorded in it), so switching the setting
/// later never reinterprets what was already captured.
/// </summary>
public sealed class SpecificationProcessingRouter(SpecificationFormatSettingsStore settings, SpecificationCatalogService catalogs, OpenSpecProcessingRoute openSpec,
    ILogger<SpecificationProcessingRouter>? logger = null)
{
    /// <summary>The configured format of an application (the authoritative selection). Unknown or empty application → Spec Kit.</summary>
    public SpecificationFormat FormatFor(string? applicationKey) => settings.FormatOf(applicationKey).Format;

    /// <summary>The format explicitly stored for an application (in System Settings or by an earlier import); null when never stored.</summary>
    public SpecificationFormat? StoredFormat(string? applicationKey) => settings.FormatOf(applicationKey).Explicit?.Format;

    /// <summary>Stores the format an import was read as as the application's format (Project Import, 2026-12-01). History records the actor.</summary>
    public void Remember(string applicationKey, SpecificationFormat format, string actor, DateTimeOffset now) => settings.Save(applicationKey, format, actor, now);

    /// <summary>The route that produced a captured catalog (immutable marker in its fingerprint).</summary>
    public static SpecificationFormat FormatOfCatalog(SpecificationCatalogView? catalog) => SpecificationFormatMarker.FormatOf(catalog?.Fingerprint);

    public async Task<SpecificationRouteOutcome> CaptureAsync(SpecificationRouteRequest request, CancellationToken ct)
    {
        // The import's own decision (chosen, stored or detected at import, 2026-12-01) wins; without one, the stored setting as before.
        var format = request.Format ?? FormatFor(request.ApplicationKey);
        // 2026-12-01: an OpenSpec tree (rule D4) is never read as Spec Kit — before, its proposals (openspec/changes/…/spec.md) could become current
        // Spec Kit specifications. Per module («Spec Kit + OpenSpec») each part goes to its own route, into one catalog.
        if (format == SpecificationFormat.SpecKit)
            return new(format, await catalogs.CaptureAsync(request.ImportId, request.ArchiveSha256, request.SnapshotId, OpenSpecProcessingRoute.SpecKitPart(request.Documents), ct));
        var outcome = format == SpecificationFormat.Mixed ? await openSpec.CaptureMixedAsync(request, ct) : await openSpec.CaptureAsync(request, ct);
        if (outcome.Problem is not null)
            logger?.LogWarning("OpenSpec route produced no catalog for import {ImportId}: {Code}", request.ImportId, outcome.ProblemCode);
        return outcome;
    }
}

/// <summary>
/// The OpenSpec processing route: builds the source model (<see cref="OpenSpecModelBuilder"/>), stores it, then captures the catalog of the CURRENT
/// baseline only (proposals and archives are never catalog requirements or discovery evidence). A route problem is stored for the project so the
/// UI can show it; nothing is captured then.
/// </summary>
public sealed class OpenSpecProcessingRoute(SpecificationCatalogService catalogs, OpenSpecSourceModelStore models, TimeProvider? clock = null)
{
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    /// <summary>The documents outside every OpenSpec tree (rule D4): what the Spec Kit route reads.</summary>
    public static List<SpecificationCatalogService.Document> SpecKitPart(IEnumerable<SpecificationCatalogService.Document> documents) =>
        [.. documents.Where(d => !BirkNext.TestPlanning.ModuleStructure.IsOpenSpecPath(d.Path))];

    private static List<OpenSpecSourceDiscovery.Input> Inputs(SpecificationRouteRequest request) =>
        [.. request.Documents.Where(d => d.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            .Concat((request.ConfigurationFiles ?? []).Where(c => OpenSpecSourceDiscovery.SafePath(c.Path) is { } p && OpenSpecSourceDiscovery.RootOf(p) is { } root
                && p[(root.Length + 1)..] is var rel && (rel.Equals("config.yaml", StringComparison.OrdinalIgnoreCase) || rel.Equals("config.yml", StringComparison.OrdinalIgnoreCase))))
            .Select(d => new OpenSpecSourceDiscovery.Input(d.Path, d.Content))];

    /// <summary>
    /// Per module (2026-12-01): the Spec Kit modules are read by the Spec Kit route (exactly as a Spec Kit import reads them) and the OpenSpec
    /// folders by the OpenSpec route, and both go into ONE catalog revision of the import (marker «mx1-»; the OpenSpec model is stored under that
    /// fingerprint). Identities are each route's own, so a module never changes another module's identities. An OpenSpec part that cannot be
    /// read is reported and the Spec Kit part is still captured (never silently dropped).
    /// </summary>
    public async Task<SpecificationRouteOutcome> CaptureMixedAsync(SpecificationRouteRequest request, CancellationToken ct)
    {
        var projectKey = SpecificationCatalogService.ProjectKeyOf(request.ImportId);
        var specKit = SpecKitPart(request.Documents);
        var openSpecDocuments = request.Documents.Where(d => BirkNext.TestPlanning.ModuleStructure.IsOpenSpecPath(d.Path)).ToList();
        OpenSpecModelBuilder.Built? built = null;
        string? problemCode = null, problem = null;
        if (openSpecDocuments.Count > 0)
        {
            try
            {
                built = OpenSpecModelBuilder.Build(projectKey, request.ApplicationKey, request.ImportId, request.ArchiveSha256, request.SnapshotId,
                    Inputs(request with { Documents = openSpecDocuments }), Now, ct, request.AllPaths);
            }
            catch (OpenSpecModelBuilder.RouteProblem p)
            {
                (problemCode, problem) = (p.Code, p.Message);
                models.SaveProblem(projectKey, new(p.Code, p.Message, Now, request.ImportId));
            }
        }
        var (refs, entries) = SpecificationCatalogService.Read(specKit);
        List<StoredSpecificationEvidence> evidence = refs.Count == 0 ? [] : SpecificationEvidenceBuilder.BuildAll(specKit);
        var specKitPrint = string.Join("\n", refs.Select(r => $"{r.Path}\u001f{r.Sha256}")) + "\n#\n" + string.Join("\n", entries.Select(e => $"{e.Path}\u001f{e.RequirementId}\u001f{e.TextSha256}"));
        var allRefs = refs.Concat(built?.Documents ?? []).ToList();
        if (allRefs.Count == 0)
            return new(SpecificationFormat.Mixed, null, problemCode ?? "NO_SPECIFICATION", problem ?? "Ingen spesifikasjon ble funnet i verken Spec Kit-modulene eller OpenSpec-mappene.");
        var fingerprint = SpecificationFormatMarker.MixedPrefix + OpenSpecIdentity.Sha($"{built?.Fingerprint}\n{specKitPrint}")[..60];
        if (built is not null) models.Save(projectKey, fingerprint, built.Model);
        var catalog = await catalogs.CaptureRoutedAsync(request.ImportId, request.ArchiveSha256, request.SnapshotId, allRefs,
            [.. entries, .. built?.Entries ?? []], [.. evidence, .. built?.Evidence ?? []], fingerprint, ct);
        return new(SpecificationFormat.Mixed, catalog, problemCode, problem);
    }

    public async Task<SpecificationRouteOutcome> CaptureAsync(SpecificationRouteRequest request, CancellationToken ct)
    {
        var projectKey = SpecificationCatalogService.ProjectKeyOf(request.ImportId);
        var inputs = Inputs(request);
        OpenSpecModelBuilder.Built built;
        try
        {
            built = OpenSpecModelBuilder.Build(projectKey, request.ApplicationKey, request.ImportId, request.ArchiveSha256, request.SnapshotId, inputs, Now, ct, request.AllPaths);
        }
        catch (OpenSpecModelBuilder.RouteProblem problem)
        {
            models.SaveProblem(projectKey, new(problem.Code, problem.Message, Now, request.ImportId));
            return new(SpecificationFormat.OpenSpec, null, problem.Code, problem.Message);
        }
        if (built.Documents.Count == 0)
        {
            const string message = "OpenSpec-mappen har ingen gjeldende spesifikasjon (openspec/specs/<capability>/spec.md). Ingen katalog er lagret.";
            models.Save(projectKey, built.Fingerprint, built.Model);
            models.SaveProblem(projectKey, new("OPENSPEC_NO_CURRENT_SPECIFICATION", message, Now, request.ImportId));
            return new(SpecificationFormat.OpenSpec, null, "OPENSPEC_NO_CURRENT_SPECIFICATION", message);
        }
        // The model first: a catalog marked OpenSpec always has its source model (unless removed later, which is then reported).
        models.Save(projectKey, built.Fingerprint, built.Model);
        var catalog = await catalogs.CaptureRoutedAsync(request.ImportId, request.ArchiveSha256, request.SnapshotId, built.Documents, built.Entries, built.Evidence, built.Fingerprint, ct);
        return new(SpecificationFormat.OpenSpec, catalog);
    }
}
