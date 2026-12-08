using BirkNext.Api.Services.DependencyReview;
using BirkNext.ProjectImport;
using BirkNext.Specifications;

namespace BirkNext.Api.Services.ProjectImport;

/// <summary>
/// Specification format at import (2026-12-01). The import detects the format from the archive's paths (<see cref="SpecificationFormatDetector"/>)
/// and the tester may override it. The import is read as: the tester's choice, else the application's stored format, else the detected one.
/// It never guesses: when both formats are in the archive, or the format would differ from the application's stored one, the import waits for an
/// explicit choice/confirmation (a silent flip gives every scenario a new identity). On commit the format is stored as the application's format,
/// so System Settings → Specification format shows it and its history; earlier catalogs keep the format they were read with.
/// </summary>
public sealed partial class ProjectImportService
{
    public const string FormatChoiceRequiredCode = "SPECIFICATION_FORMAT_CHOICE_REQUIRED";

    /// <summary>The format options of a staged upload; null when the staging expired.</summary>
    public async Task<ProjectImportFormatOptions?> FormatOptionsAsync(Guid stagingId, CancellationToken ct) =>
        staging.Find(stagingId) is { } staged ? await FormatOptionsAsync(staged, ct) : null;

    /// <summary>Records the tester's format choice (and whether a change from the stored format is confirmed) on the staged upload.</summary>
    public async Task<ProjectImportFormatOptions?> ChooseFormatAsync(Guid stagingId, ProjectImportFormatChoice choice, string actor, CancellationToken ct)
    {
        if (staging.Find(stagingId) is not { } staged) return null;
        if (staged.Committed is not null)
            throw new ProjectImportChoiceException("IMPORT_ALREADY_COMMITTED", "Importen er allerede gjennomført; formatet kan ikke endres.");
        if (!Enum.IsDefined(choice.Format)) throw new ProjectImportChoiceException("SPECIFICATION_FORMAT_UNKNOWN", "Ukjent spesifikasjonsformat.");
        staged.Format = choice;
        staged.FormatActor = actor;
        return await FormatOptionsAsync(staged, ct);
    }

    /// <summary>Why the staged upload cannot be committed yet (format choice or confirmation missing), or null. Null for an unknown or settled stage.</summary>
    public async Task<ProjectImportChoiceException?> FormatBlockAsync(Guid stagingId, CancellationToken ct)
    {
        if (staging.Find(stagingId) is not { Committed: null } staged || specificationRouter is null) return null;
        var options = await FormatOptionsAsync(staged, ct);
        return options.ChoiceRequired ? new ProjectImportChoiceException(FormatChoiceRequiredCode, options.Reason ?? "Choose the specification format first.") : null;
    }

    private async Task<ProjectImportFormatOptions> FormatOptionsAsync(StagedProjectImport staged, CancellationToken ct)
    {
        var detection = SpecificationFormatDetector.Detect(FormatPathsOf(staged));
        var (key, name) = await FormatTargetAsync(staged, ct);
        var stored = specificationRouter?.StoredFormat(key);
        var choice = staged.Format;
        string? reason = null;
        var effective = Effective(stored, detection.Format);
        if (choice is not null)
        {
            if (stored is { } s && NeedsConfirmation(s, choice.Format) && !choice.ConfirmChange)
                reason = $"{name} is stored as {SpecificationFormatMarker.Label(s)}. Confirm that this import is to be read as {SpecificationFormatMarker.Label(choice.Format)}. {Consequence(s, choice.Format)}";
        }
        else if (stored is { } s && detection.Format is { } d && effective is { } e && !Compatible(e, d))
            reason = $"{name} is stored as {SpecificationFormatMarker.Label(s)}, but the archive looks like {SpecificationFormatMarker.Label(d)}. Choose the format. {Consequence(s, d)}";
        return new ProjectImportFormatOptions
        {
            Detection = detection, ApplicationKey = key, ApplicationName = name, Stored = stored, Choice = choice,
            Proposed = choice?.Format ?? effective, ChoiceRequired = reason is not null, Reason = reason,
        };
    }

    /// <summary>
    /// What the import reads without a choice (2026-12-01, per module): the stored format, except that an OpenSpec application whose archive now also
    /// has Spec Kit modules is read per module (its OpenSpec part is read exactly as before, and the Spec Kit modules are no longer dropped).
    /// Nothing stored → the detected format (both formats → per module).
    /// </summary>
    internal static SpecificationFormat? Effective(SpecificationFormat? stored, SpecificationFormat? detected) =>
        stored is null ? detected
        : stored == SpecificationFormat.OpenSpec && detected == SpecificationFormat.Mixed ? SpecificationFormat.Mixed
        : stored;

    /// <summary>Reading the archive as <paramref name="reading"/> keeps every document of format <paramref name="detected"/> on the route it belongs to.</summary>
    internal static bool Compatible(SpecificationFormat reading, SpecificationFormat detected) => reading == detected || reading == SpecificationFormat.Mixed;

    /// <summary>A change of how existing documents are read (or which are dropped) needs a confirmation. OpenSpec → per module only adds the Spec Kit
    /// modules (the OpenSpec part is read exactly as before), so it does not.</summary>
    internal static bool NeedsConfirmation(SpecificationFormat stored, SpecificationFormat chosen) =>
        stored != chosen && !(stored == SpecificationFormat.OpenSpec && chosen == SpecificationFormat.Mixed);

    private static string Consequence(SpecificationFormat from, SpecificationFormat to) => (from, to) switch
    {
        (SpecificationFormat.Mixed, _) => $"If the import is read as {SpecificationFormatMarker.Label(to)}, the modules in the other format are not read, and their scenarios disappear from the new version. Earlier imports keep the format they were read with.",
        (SpecificationFormat.SpecKit, SpecificationFormat.Mixed) => "The OpenSpec folders were read as Spec Kit in earlier versions; now they are read as OpenSpec, so their scenarios get new identities. The Spec Kit modules are unchanged.",
        _ => FlipConsequence,
    };

    private const string FlipConsequence = "If the import is read in another format than earlier versions, every scenario gets a new identity: testplans, method choices and "
        + "run history do not follow them automatically. Earlier imports keep the format they were read with.";

    /// <summary>The format the import is read as (choice, stored/effective, detected), or null = the route decides as before (Spec Kit when nothing is stored).</summary>
    private (SpecificationFormat? Format, bool Remember) ResolvedFormat(StagedProjectImport staged, string? applicationKey)
    {
        if (staged.Format is { } choice) return (choice.Format, true);
        var detected = SpecificationFormatDetector.Detect(FormatPathsOf(staged)).Format;
        if (specificationRouter?.StoredFormat(applicationKey) is { } stored)
        {
            var effective = Effective(stored, detected)!.Value;
            return (effective, effective != stored); // OpenSpec → per module is remembered (the application now has both formats)
        }
        return (detected, detected is not null); // a detected format is remembered for an application that has none stored yet
    }

    private void RememberFormat(StagedProjectImport staged, string applicationKey, SpecificationFormat format)
    {
        if (specificationRouter is null || specificationRouter.StoredFormat(applicationKey) == format) return;
        try
        {
            var actor = staged.FormatActor is { Length: > 0 } a ? $"Prosjektimport ({a})" : "Prosjektimport (oppdaget format)";
            specificationRouter.Remember(applicationKey, format, actor, staging.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.LogWarning("The specification format of import {ImportId} could not be stored for its application. Exception type {ExceptionType}", staged.ImportId, ex.GetType().Name);
        }
    }

    private static IEnumerable<string> FormatPathsOf(StagedProjectImport staged) =>
        (staged.Workspace.AllPaths ?? []).Concat(staged.Workspace.DocumentFiles?.Select(d => d.Path) ?? []).Concat(staged.Workspace.ConfigurationFiles?.Select(d => d.Path) ?? []);

    /// <summary>The application this import will belong to, as far as the choices so far decide it (same rule as the commit).</summary>
    private async Task<(string? Key, string? Name)> FormatTargetAsync(StagedProjectImport staged, CancellationToken ct)
    {
        if (staged.Application is { Mode: ProjectImportApplicationMode.NewVersion, ApplicationKey: { Length: > 0 } chosen })
            return (chosen, (await ApplicationsAsync(ct)).FirstOrDefault(a => a.Key == chosen)?.Name ?? chosen);
        if (staged.Application is { Mode: ProjectImportApplicationMode.NewApplication })
        {
            var id = await NewApplicationIdentityAsync(staged, await ApplicationsAsync(ct), ct);
            return (id.Key, id.DisplayName);
        }
        try
        {
            var id = SourceDependencyEvidenceExtractor.Identity(staged.FileName, staged.Bytes);
            return (id.Key, id.DisplayName);
        }
        catch (Exception) { return (null, null); }
    }
}
