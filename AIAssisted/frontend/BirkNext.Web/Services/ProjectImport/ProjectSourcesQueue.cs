using BirkNext.Integrations;
using BirkNext.ProjectImport;
using BirkNext.Specifications;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services.ProjectImport;

/// <summary>What happened to one source of a queued import.</summary>
/// <summary>ImportedWithNotes (2026-12-13, status honesty): imported, but the same import result names something to follow up (a partial source
/// analysis, skipped documents, an OpenSpec specification not read, a format the ZIP does not look like) — never a green «Importert».</summary>
public enum QueueItemState { Waiting, Reading, Checking, Importing, Imported, AlreadyImported, Failed, Skipped, ImportedWithNotes }

/// <summary>One chosen source: its definition and the ZIP file in the project's folder.</summary>
public sealed class ProjectSourcesQueueItem(ProjectSourceDefinition source)
{
    public ProjectSourceDefinition Source { get; } = source;
    public QueueItemState State { get; set; } = QueueItemState.Waiting;
    public string? Detail { get; set; }
    /// <summary>AlreadyImported: the earlier import with the same content (null when that import is not a recorded Project Import).</summary>
    public string? ExistingImportId { get; set; }
    public bool Done => State is QueueItemState.Imported or QueueItemState.ImportedWithNotes or QueueItemState.AlreadyImported or QueueItemState.Failed or QueueItemState.Skipped;
}

/// <summary>A ZIP file offered for one tab: a seeded source's file (found in the folder or not) or another ZIP file in the folder.</summary>
public sealed record ProjectSourceSuggestion(ProjectSourceDefinition Source, bool Found, bool Seeded, long? Bytes);

/// <summary>
/// Project Sources import in one go (2026-12-09): the chosen ZIP files of a project's folder are imported one after the other — the project first,
/// then the components, then the infrastructure — each through the ordinary import (preview, the same checks, commit), with the answers the
/// project's settings give: which project, new component or new version, the roles and the specification format. Nothing is guessed from a
/// file name: a ZIP that was already imported is skipped (said so), and when the project itself cannot be imported, nothing else is.
/// </summary>
public static class ProjectSourcesQueue
{
    public static IReadOnlyList<ProjectSourceKind> Kinds { get; } = [ProjectSourceKind.Project, ProjectSourceKind.Component, ProjectSourceKind.Infrastructure];

    public static string KindLabel(ProjectSourceKind kind) => kind switch
    {
        ProjectSourceKind.Project => "Prosjekt", ProjectSourceKind.Component => "Komponenter", _ => "Infrastruktur",
    };

    /// <param name="norwegian">2026-12-09: Prosjektkilder (the import pop-up) is Norwegian; System Settings stays English.</param>
    public static string FormatLabel(ProjectSourceSpecFormat format, bool norwegian = false) => format switch
    {
        ProjectSourceSpecFormat.SpecKit => "Spec Kit", ProjectSourceSpecFormat.OpenSpec => "OpenSpec",
        ProjectSourceSpecFormat.Mixed => norwegian ? "Per modul (Spec Kit + OpenSpec)" : "Per module (Spec Kit + OpenSpec)",
        _ => norwegian ? "Finn ut fra ZIP-en" : "Detect from the ZIP",
    };

    /// <summary>2026-12-09: what the import found, in the same words (for the note when a source's own format differs from it).</summary>
    public static string? DetectedLabel(SpecificationFormatDetectionKind kind) => kind switch
    {
        SpecificationFormatDetectionKind.SpecKit => "Spec Kit", SpecificationFormatDetectionKind.OpenSpec => "OpenSpec",
        SpecificationFormatDetectionKind.Both => "både Spec Kit og OpenSpec", _ => null,
    };

    /// <summary>A note when the format set for the source is not what the ZIP looks like: the set format is used (an explicit choice wins), and
    /// the queue says so instead of hiding it. Null when they agree, when the source says «detect», or when nothing was found.</summary>
    public static string? FormatNote(ProjectSourceSpecFormat set, SpecificationFormatDetectionKind detected)
    {
        if (set == ProjectSourceSpecFormat.None || DetectedLabel(detected) is not { } found) return null;
        var agrees = (set, detected) switch
        {
            (ProjectSourceSpecFormat.SpecKit, SpecificationFormatDetectionKind.SpecKit) or (ProjectSourceSpecFormat.OpenSpec, SpecificationFormatDetectionKind.OpenSpec) => true,
            (ProjectSourceSpecFormat.Mixed, _) => true,
            _ => false,
        };
        return agrees ? null : $"Lest som {FormatLabel(set, true)}, slik det er satt for denne kilden; ZIP-en ser ut som {found}.";
    }

    /// <summary>The import order: the project first, then components, then infrastructure (each in the order chosen).</summary>
    public static IReadOnlyList<ProjectSourcesQueueItem> Order(IEnumerable<ProjectSourcesQueueItem> items) =>
        [.. items.Select((item, i) => (item, i)).OrderBy(x => (int)x.item.Source.Kind).ThenBy(x => x.i).Select(x => x.item)];

    /// <summary>
    /// The suggestions of one tab: each source of that kind with its ZIP file (found in the folder or not), then — on every tab — the folder's
    /// other ZIP files that no source names, as a source of that kind named after the file.
    /// </summary>
    public static IReadOnlyList<ProjectSourceSuggestion> Suggestions(ProjectSourcesView view, ProjectSourceKind kind)
    {
        var files = view.Files.ToDictionary(f => f.FileName, StringComparer.OrdinalIgnoreCase);
        var seeded = view.Project.Sources.Where(s => s.Kind == kind)
            .Select(s => new ProjectSourceSuggestion(s, files.ContainsKey(s.ZipFile), true, files.TryGetValue(s.ZipFile, out var f) ? f.Bytes : null)).ToList();
        var named = view.Project.Sources.Select(s => s.ZipFile).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = view.Files.Where(f => !named.Contains(f.FileName)).OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .Select(f => new ProjectSourceSuggestion(Unlisted(f.FileName, kind), true, false, f.Bytes));
        return [.. seeded, .. others];
    }

    /// <summary>A ZIP in the folder that no source names, offered as a source of <paramref name="kind"/>: named after the file, roles detected.</summary>
    public static ProjectSourceDefinition Unlisted(string fileName, ProjectSourceKind kind) => new()
    {
        Name = Path.GetFileNameWithoutExtension(fileName), Kind = kind, ZipFile = fileName,
        Roles = kind == ProjectSourceKind.Infrastructure ? ["Infrastructure"] : [],
        SpecFormat = ProjectSourceSpecFormat.None,
    };

    /// <summary>Why the chosen set cannot start (null when it can): the project must be among them unless it is already imported.</summary>
    public static string? Blocked(IReadOnlyCollection<ProjectSourceDefinition> chosen, bool projectAlreadyImported)
    {
        if (chosen.Count == 0) return "Velg minst én ZIP-fil.";
        return chosen.Any(s => s.Kind == ProjectSourceKind.Project) || projectAlreadyImported
            ? null
            : "Velg prosjektets ZIP-fil først: komponenter og infrastruktur legges til i et importert prosjekt.";
    }

    public static SpecificationFormat? ToFormat(ProjectSourceSpecFormat format) => format switch
    {
        ProjectSourceSpecFormat.SpecKit => SpecificationFormat.SpecKit, ProjectSourceSpecFormat.OpenSpec => SpecificationFormat.OpenSpec,
        ProjectSourceSpecFormat.Mixed => SpecificationFormat.Mixed, _ => null,
    };

    public static IReadOnlyList<PackageEvidenceRole> Roles(ProjectSourceDefinition source) =>
        [.. source.Roles.Select(r => Enum.TryParse<PackageEvidenceRole>(r, true, out var role) ? role : (PackageEvidenceRole?)null).OfType<PackageEvidenceRole>()];

    /// <summary>The imported project with this name, if any.</summary>
    public static SddApplicationContext? ImportedProject(SddLifecycleState lifecycle, string projectName) =>
        (lifecycle.Applications ?? []).FirstOrDefault(a => string.Equals(a.Name, projectName, StringComparison.OrdinalIgnoreCase)
            && ApplicationContexts.Imports(lifecycle, a.Id).Count > 0);

    /// <summary>New component, or a new version of the component already imported with the same identity or name.</summary>
    public static ProjectImportApplicationChoice ComponentChoice(ProjectImportApplicationOptions? options, ProjectSourceDefinition source)
    {
        if (options?.SameIdentityAs is { Length: > 0 } same) return new(ProjectImportApplicationMode.NewVersion, same);
        if (options?.Applications.FirstOrDefault(a => string.Equals(a.Name, source.Name, StringComparison.OrdinalIgnoreCase)) is { } named)
            return new(ProjectImportApplicationMode.NewVersion, named.Key);
        return new(ProjectImportApplicationMode.NewApplication);
    }

    /// <summary>
    /// Runs the queue through <paramref name="session"/>. <paramref name="changed"/> is called after every state change (the dialog redraws).
    /// </summary>
    public static async Task RunAsync(ProjectSourcesView view, IReadOnlyList<ProjectSourcesQueueItem> queue, ProjectImportSession session,
        IProjectSourcesApiService sources, IProjectImportApiService imports, ProjectImportActivation activation, SourceSetupView? setup,
        Action changed, CancellationToken ct)
    {
        var projectName = view.Project.ProjectName;
        foreach (var item in Order(queue))
        {
            if (ct.IsCancellationRequested) { item.State = QueueItemState.Skipped; item.Detail = "Stoppet."; changed(); continue; }
            var project = ImportedProject(activation.Lifecycle, projectName);
            if (item.Source.Kind != ProjectSourceKind.Project && project is null)
            {
                item.State = QueueItemState.Skipped;
                item.Detail = $"Ikke importert: {projectName} er ikke importert, så det finnes ikke noe prosjekt å legge den til i.";
                changed();
                continue;
            }
            await RunOneAsync(view, item, project, session, sources, imports, activation, setup, changed, ct);
        }
        if (session.Phase is ProjectImportPhase.Preview) session.Reset();
        // 2026-12-09 bug («Modul combobox shows no components»): every import of the queue became the current one, so the LAST component stayed
        // current and the pages read that component instead of the project with its components. The project's own import is shown again.
        if (ImportToShowAfter(activation.Lifecycle, view, queue) is { } shown)
            activation.UseAsCurrent(shown);
    }

    /// <summary>
    /// The import to make current once the queue is done, or null to leave the current one. 2026-12-13 (full workflow run): when the project's own
    /// ZIP was «Allerede importert», the earlier import with that content is shown — before, the current import stayed whatever it was (another
    /// version of the project with different content, e.g. a smaller cut imported as the same M2LB.zip), so the tester saw other content than the
    /// ZIP they had just chosen, and with a component imported the newest import with the same file name (that other version) was shown.
    /// </summary>
    public static string? ImportToShowAfter(SddLifecycleState lifecycle, ProjectSourcesView view, IReadOnlyList<ProjectSourcesQueueItem> queue)
    {
        if (queue.FirstOrDefault(i => i.Source.Kind == ProjectSourceKind.Project) is { State: QueueItemState.AlreadyImported, ExistingImportId: { Length: > 0 } existing }
            && lifecycle.ProjectImports.Any(i => i.ImportId == existing))
            return existing;
        return queue.Any(i => i.State is QueueItemState.Imported or QueueItemState.ImportedWithNotes) ? ProjectImportToShow(lifecycle, view) : null;
    }

    /// <summary>The import to show after the queue: the newest import of the project's own ZIP file in the project's application (null when the
    /// project has none, so nothing is changed).</summary>
    public static string? ProjectImportToShow(SddLifecycleState lifecycle, ProjectSourcesView view)
    {
        if (ImportedProject(lifecycle, view.Project.ProjectName) is not { } project) return null;
        var zip = view.Project.Sources.FirstOrDefault(s => s.Kind == ProjectSourceKind.Project)?.ZipFile;
        var imports = ApplicationContexts.Imports(lifecycle, project.Id);
        return (imports.Where(i => zip is { Length: > 0 } && string.Equals(i.ArchiveFileName, zip, StringComparison.OrdinalIgnoreCase)).MaxBy(i => i.ImportedAt)
                ?? imports.Where(i => string.Equals(i.ProjectName, project.Name, StringComparison.OrdinalIgnoreCase)).MaxBy(i => i.ImportedAt))?.ImportId;
    }

    private static async Task RunOneAsync(ProjectSourcesView view, ProjectSourcesQueueItem item, SddApplicationContext? project, ProjectImportSession session,
        IProjectSourcesApiService sources, IProjectImportApiService imports, ProjectImportActivation activation, SourceSetupView? setup, Action changed, CancellationToken ct)
    {
        var source = item.Source;
        void Set(QueueItemState state, string? detail = null) { item.State = state; item.Detail = detail; changed(); }

        Set(QueueItemState.Reading, $"Leser {source.ZipFile} fra {view.Project.Folder}");
        var (bytes, readError) = await sources.ReadArchiveAsync(view.Project.Key, source.ZipFile, ct);
        if (bytes is null) { Set(QueueItemState.Failed, readError); return; }

        Set(QueueItemState.Checking, "Sjekker arkivet");
        await session.StartPreviewAsync(source.ZipFile, bytes.LongLength, _ => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false)), setup);
        if (session.Preview is not { } preview || session.Failure is { } failure && session.Phase != ProjectImportPhase.Preview)
        {
            Set(QueueItemState.Failed, session.Failure?.Message ?? "Arkivet kunne ikke sjekkes.");
            session.Reset();
            return;
        }
        if (session.Duplicate is { } duplicate)
        {
            await session.DiscardQuietlyAsync(preview.StagingId);
            session.Reset();
            item.ExistingImportId = duplicate.ImportId;
            Set(QueueItemState.AlreadyImported, $"Allerede importert {duplicate.ImportedAt.ToLocalTime():dd.MM.yyyy HH:mm} — samme innhold; ingenting ble importert på nytt.");
            return;
        }

        // The project: the imported project with this name, else a new project with it. Components and infrastructure join that project.
        if (project is not null) { session.Target = ImportTarget.CurrentApplication; session.TargetApplicationId = project.Id; session.NewProjectName = null; }
        else { session.Target = ImportTarget.NewApplication; session.TargetApplicationId = null; session.NewProjectName = view.Project.ProjectName; }

        var options = await imports.ApplicationOptionsAsync(preview.StagingId, ct);
        var (_, choiceError) = await imports.ChooseApplicationAsync(preview.StagingId, ComponentChoice(options, source), ct);
        if (choiceError is not null) { await AbandonAsync(session, preview); Set(QueueItemState.Failed, choiceError); return; }

        string? formatNote = null;
        if (await imports.FormatOptionsAsync(preview.StagingId, ct) is { } formats && formats.Detection.Kind != SpecificationFormatDetectionKind.None)
        {
            formatNote = FormatNote(source.SpecFormat, formats.Detection.Kind);
            var format = ToFormat(source.SpecFormat) ?? formats.Proposed;
            if (format is { } chosen)
            {
                var (_, formatError) = await imports.ChooseFormatAsync(preview.StagingId, new ProjectImportFormatChoice(chosen, ConfirmChange: true), ct);
                if (formatError is not null) { await AbandonAsync(session, preview); Set(QueueItemState.Failed, formatError); return; }
            }
            else
            {
                await AbandonAsync(session, preview);
                Set(QueueItemState.Failed, "ZIP-en har både Spec Kit- og OpenSpec-dokumenter. Velg formatet i vinduet (for eksempel «Per modul»), eller i System Settings → Target Environments → Project.");
                return;
            }
        }

        session.ChosenRoles.Clear();
        foreach (var role in Roles(source)) session.ChosenRoles.Add(role);
        session.DetectRoles = session.ChosenRoles.Count == 0;

        Set(QueueItemState.Importing, "Importerer og analyserer kildekoden");
        await session.StartImportAsync();
        if (session.Commit is null || session.Phase != ProjectImportPhase.Result)
        {
            Set(QueueItemState.Failed, session.Failure?.Message ?? "Importen ble ikke fullført.");
            if (session.Phase == ProjectImportPhase.Preview) await AbandonAsync(session, preview);
            return;
        }
        var notes = session.Preview is { } donePreview && session.Discovery is { } doneDiscovery
            ? ProjectImportPresentation.Notes(donePreview, doneDiscovery, session.Commit.Source).ToList() : [];
        if (session.Commit.Specification is { IsOpenSpec: true, Problem: { } specProblem }) notes.Insert(0, $"OpenSpec: ingen spesifikasjon ble lest. {specProblem}");
        var (state, detail) = Completed($"Importert til {session.ResultSummary?.ApplicationName ?? activation.CurrentApplication?.Name ?? view.Project.ProjectName}", formatNote, notes);
        Set(state, detail);
    }

    /// <summary>2026-12-13 (status honesty): a finished import is «Importert» only when its result names nothing to follow up; otherwise
    /// «Importert med merknader» with the format note and the first note in the detail (the rest are on Prosjektkilder after the queue).</summary>
    public static (QueueItemState State, string Detail) Completed(string importedTo, string? formatNote, IReadOnlyList<string> notes)
    {
        var detail = importedTo + (formatNote is null ? "" : ". " + formatNote);
        if (formatNote is null && notes.Count == 0) return (QueueItemState.Imported, detail);
        if (notes.Count > 0) detail += ". " + notes[0].TrimEnd('.') + (notes.Count > 1 ? $" (+{notes.Count - 1} merknader til)" : "") + ".";
        return (QueueItemState.ImportedWithNotes, detail);
    }

    private static async Task AbandonAsync(ProjectImportSession session, ProjectImportPreview preview)
    {
        await session.DiscardQuietlyAsync(preview.StagingId);
        session.Reset();
    }
}
