using BirkNext.Integrations;
using BirkNext.ProjectActivity;
using BirkNext.ProjectImport;
using BirkNext.Web.Models;
using BirkNext.Web.Services.Operations;
using BirkNext.Web.Services.ProjectEvidence;
using BirkNext.Web.Services.ProjectActivity;

namespace BirkNext.Web.Services.ProjectImport;

public enum ProjectImportPhase { Choose, Validating, Classifying, Preview, Importing, Result }

/// <summary>
/// The current Project Import session of this browser tab — upload and check, document classification, commit and activation — owned here,
/// not by the Project Sources page. The page renders this state and starts/cancels work; leaving the page (Dashboard, Delivery Overview …),
/// switching Workspace View or selecting another project never stops the work, and returning shows the same stage and progress.
/// <para>Root cause it fixes: the page held the whole session in its own fields and ran the import in its own methods. Leaving it disposed the
/// state (progress gone, the page offered a fresh upload — a duplicate import), the upload read the file through the page's file input (removed
/// with the page, so the upload failed), and the commit that kept running activated its project later, even over a project the user had
/// selected meanwhile.</para>
/// <para>Each run is also an <see cref="BackgroundOperationService"/> operation (Activity Center) with measured progress: bytes uploaded,
/// documents classified, Source Analysis stage n of N.</para>
/// </summary>
public sealed class ProjectImportSession(IProjectImportApiService api, ProjectImportActivation activation, WorkspaceArtifactRepository repository,
    ProjectApplicabilityState applicability, IWorkspaceAutoSaveService autoSave, BackgroundOperationService operations,
    Microsoft.Extensions.Logging.ILogger<ProjectImportSession>? logger = null, BirkNext.Web.Services.ProjectEvidence.IProjectEvidenceService? evidence = null,
    IIntegrationJourneysApiService? journeys = null, ProjectActivityRecorder? activity = null)
{
    public const string Route = "project-import";
    public const long MaxUploadBytes = 50L * 1024 * 1024;

    public ProjectImportPhase Phase { get; set; } = ProjectImportPhase.Choose;
    public string? FileName { get; set; }
    public ProjectImportPreview? Preview { get; set; }
    public ProjectImportArtifactDiscovery? Discovery { get; set; }
    public ProjectImportCommitResult? Commit { get; set; }
    public SourceUploadFailure? Failure { get; set; }
    public bool SaveWarning { get; set; }
    public ProjectImportCommitEvent? Progress { get; set; }
    public int Classified { get; set; }
    public int ClassifyTotal { get; set; }
    public long UploadedBytes { get; set; }
    public long UploadTotalBytes { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public ProjectImportDuplicate? Duplicate { get; set; }
    public bool ImportAgain { get; set; }
    /// <summary>Changes on every reset or failure: the page re-creates its file input, so choosing the very same ZIP again fires a change.</summary>
    public int InputGeneration { get; set; }
    public bool ShowUpload { get; set; }
    /// <summary>Which logical application the next import is evidence for: the current one ("Import more evidence", default) or a new one
    /// ("Import another application"). Chosen by the tester before choosing the ZIP; reset to the default after each import.</summary>
    public ImportTarget Target { get; set; } = ImportTarget.CurrentApplication;
    /// <summary>"Belongs to project": the existing project the ZIP goes to (null = the current one). Only with <see cref="ImportTarget.CurrentApplication"/>;
    /// <see cref="ImportTarget.NewApplication"/> is "New project". Reset after each import.</summary>
    public string? TargetApplicationId { get; set; }
    /// <summary>"What does this ZIP contain?" — roles confirmed in the preview before the import (empty = detect from content). Reset after each import.</summary>
    public HashSet<PackageEvidenceRole> ChosenRoles { get; } = [];
    /// <summary>"Not sure — let BirkNext detect it": the content question is answered without a role (detected from content). Reset after each import.</summary>
    public bool DetectRoles { get; set; }
    /// <summary>The project name typed in the preview for a new project (null = the suggested name). Reset with each preview and after each import.</summary>
    public string? NewProjectName { get; set; }
    /// <summary>What happened to the ticked roles: saved in Source Management, and associated in the active Target Environment or why not.</summary>
    public string? RoleOutcome { get; private set; }
    /// <summary>The import's one-line activity summary ("Supporting/shared source · 4 documents · Source Analysis Partial · 3 items need attention").</summary>
    public ImportActivitySummary? ResultSummary { get; private set; }
    /// <summary>Set when the import finished after the user had selected another project: the import is recorded, the selection is kept.</summary>
    public string? KeptSelectionNote { get; set; }
    /// <summary>The page showed the result. Reopening Project Sources after that shows the upload view again (the import is the current project
    /// card); a result that finished while the page was not shown is shown once on return.</summary>
    public bool ResultSeen { get; set; }
    /// <summary>The Activity Center operation of the running (or last) step.</summary>
    public Guid? OperationId { get; private set; }

    public bool IsBusy => Phase is ProjectImportPhase.Validating or ProjectImportPhase.Classifying or ProjectImportPhase.Importing;

    /// <summary>Raised after every state change; the page re-renders. Unsubscribing (leaving the page) never affects the work.</summary>
    public event Action? Changed;

    private void Notify()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    private Task<OperationSnapshot>? _running;

    /// <summary>The project the user has selected right now (Sample Project or current import) — captured to protect it from a late import.</summary>
    private string SelectionKey() => $"{repository.ProjectName}|{repository.SddLifecycle.CurrentProjectImportId}";

    /// <summary>Upload and check the chosen archive, then classify its documents. A second call while one runs returns the running one.</summary>
    public Task<OperationSnapshot> StartPreviewAsync(string fileName, long size, Func<CancellationToken, Task<Stream>> open, SourceSetupView? setup)
    {
        if (IsBusy && _running is { } running) return running;
        // A new archive starts a new import session: nothing of the previous result (commit, warnings, duplicate choice) carries over.
        Commit = null; SaveWarning = false; Duplicate = null; ImportAgain = false; Failure = null; KeptSelectionNote = null;
        Preview = null; Discovery = null; Classified = 0; ClassifyTotal = 0; UploadedBytes = 0; UploadTotalBytes = size; GitRevision = null; AutoDrafts = [];
        FileName = fileName;
        Phase = ProjectImportPhase.Validating;
        Progress = new ProjectImportCommitEvent { Stage = "Laster opp og kontrollerer arkivet", Detail = "Leser ZIP-en og sjekker filene i den." };
        StartedAt = DateTimeOffset.UtcNow;
        Notify();
        var run = operations.Start(new OperationRequest(OperationKind.ProjectImportUpload, $"Checking {fileName}", new OperationContext(fileName, "project-import:upload"), Route)
        {
            IdempotencyKey = "project-import", Cancellable = true,
        }, (progress, ct) => PreviewWorkAsync(fileName, size, open, setup, progress, ct));
        OperationId = run.Operation.Id;
        return _running = run.Completion;
    }

    private async Task<OperationOutcome> PreviewWorkAsync(string fileName, long size, Func<CancellationToken, Task<Stream>> open, SourceSetupView? setup,
        IOperationProgress progress, CancellationToken ct)
    {
        try
        {
            progress.Stage("Laster opp arkivet", fileName, 0, size, "byte");
            await using var source = await open(ct);
            await using var counted = new CountingStream(source, read =>
            {
                UploadedBytes = read;
                progress.Stage("Laster opp arkivet", fileName, read, size, "byte");
                Notify();
            });
            var (preview, error) = await api.PreviewAsync(fileName, counted, ct);
            if (preview is null) return Fail(error ?? new("IMPORT_PREVIEW_FAILED", "validation", "Arkivet kunne ikke forhåndsvises. Ingenting ble importert."));
            return await AdoptAsync(preview, setup, progress, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (Preview is { } staged) _ = DiscardQuietlyAsync(staged.StagingId);
            Reset();
            ShowUpload = true;
            Notify();
            throw;
        }
        catch (IOException) { return Fail(new("ARCHIVE_TOO_LARGE", "upload", "Den valgte ZIP-en er større enn grensen på 50 MB for opplasting.", Limit: MaxUploadBytes)); }
        catch (HttpRequestException ex) { return Fail(new("IMPORT_UNAVAILABLE", "upload", $"{BackendRequestClassifier.FromException("Import av prosjekt", ex).UserMessage} Ingenting ble importert.")); }
        catch (TaskCanceledException) { return Fail(new("IMPORT_TIMEOUT", "upload", "Kontrollen av arkivet ble ikke ferdig før forespørselen gikk ut på tid. Ingenting ble importert; prøv igjen.")); }
        catch (Exception ex) when (BackendRequestClassifier.IsRequestFailure(ex)) { return Fail(new("IMPORT_PREVIEW_FAILED", "validation", BackendRequestClassifier.FromException("Import av prosjekt", ex).UserMessage)); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Type only: the message can carry paths or response text.
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ProjectImportSession>.Instance,
                "Project import preview failed before a backend answer. Exception type {ExceptionType}", ex.GetType().FullName);
            return Fail(new("IMPORT_PREVIEW_FAILED", "validation", "Arkivet kunne ikke forhåndsvises. Ingenting ble importert; velg det igjen og prøv på nytt."));
        }

        OperationOutcome Fail(SourceUploadFailure failure)
        {
            StartedAt = null; Failure = failure; InputGeneration++; Phase = ProjectImportPhase.Choose; ShowUpload = true;
            Notify();
            return OperationOutcome.Failure(failure.Message, canRetry: false);
        }
    }

    /// <summary>The staged preview (from a chosen ZIP or a Git revision) continues identically: document roles, duplicate check, review.</summary>
    private async Task<OperationOutcome> AdoptAsync(ProjectImportPreview preview, SourceSetupView? setup, IOperationProgress progress, CancellationToken ct)
    {
        Preview = preview;
        NewProjectName = null;
        // 2026-12-08 (ZIP first): what the archive contains is confirmed in the preview. Nothing given yet (a Git link brings its roles) = the
        // content decides, the same as «Not sure — let BirkNext detect it»; a known component's roles are suggested over it by the page.
        if (ChosenRoles.Count == 0) DetectRoles = true;
        Phase = ProjectImportPhase.Classifying;
        ClassifyTotal = preview.Documents.Count;
        progress.Stage("Finner dokumentroller", null, 0, ClassifyTotal, "dokumenter");
        Notify();
        // The page loads the source setup asynchronously; a file chosen before it arrived would otherwise be checked without the stored snapshots, and
        // a re-zipped archive with the same content would not be recognised. Read it here when it is missing (null again only if unreadable).
        if (setup is null && !string.IsNullOrWhiteSpace(preview.Archive.ContentSha256)) setup = await ReadSetupAsync();
        Duplicate = ProjectImportHistory.Duplicate(preview.Archive.Sha256, activation.Imports, activation.Current?.ImportId, setup, preview.Archive.ContentSha256);
        Discovery = await ProjectImportArtifactDiscovery.FromAsync(preview, new Progress<(int Done, int Total)>(p =>
        {
            Classified = p.Done; ClassifyTotal = p.Total;
            progress.Stage("Finner dokumentroller", null, p.Done, p.Total, "dokumenter");
            Notify();
        }));
        ct.ThrowIfCancellationRequested();
        Phase = ProjectImportPhase.Preview;
        StartedAt = null;
        Notify();
        return OperationOutcome.Success(Route, "Se gjennom importen");
    }

    /// <summary>Repositories still to import from one Azure DevOps selection (each through its own review), and how many were selected.</summary>
    public IReadOnlyList<(BirkNext.GitSources.GitImportRequest Request, string Label)> GitQueue { get; set; } = [];
    public int GitQueueTotal { get; set; }
    /// <summary>The roles of the Git link being imported (from the link the person configured): written to the import record when it has none yet.</summary>
    public IReadOnlyList<string> GitRoles { get; private set; } = [];

    /// <summary>Automatic Test Data XML fixture drafts made after the import (one run per committed snapshot), shown on the result.</summary>
    public IReadOnlyList<XmlFixtureAutoDraftOutcome> AutoDrafts { get; set; } = [];
    /// <summary>The snapshot the automatic drafts were made for: a second visit of the result never makes another draft.</summary>
    public Guid? AutoDraftSnapshot { get; set; }

    /// <summary>The Git revision of the current preview (Git Sources import), shown as provenance; null for a chosen ZIP.</summary>
    public BirkNext.GitSources.GitSourceRevision? GitRevision { get; private set; }

    /// <summary>
    /// Git mode: the backend downloads one branch's current commit and stages it through the same preview; from there the import is exactly a
    /// ZIP import (roles, duplicates, commit, activation). Started only by the person's explicit choice.
    /// </summary>
    public Task<OperationSnapshot> StartGitPreviewAsync(string label, Func<CancellationToken, Task<(BirkNext.GitSources.GitImportResult? Result, string? Error)>> fetch,
        SourceSetupView? setup, IReadOnlyList<string>? roles = null)
    {
        if (IsBusy && _running is { } running) return running;
        GitRoles = roles ?? [];
        Commit = null; SaveWarning = false; Duplicate = null; ImportAgain = false; Failure = null; KeptSelectionNote = null;
        Preview = null; Discovery = null; Classified = 0; ClassifyTotal = 0; UploadedBytes = 0; UploadTotalBytes = 0; GitRevision = null; AutoDrafts = [];
        FileName = label;
        Phase = ProjectImportPhase.Validating;
        Progress = new ProjectImportCommitEvent { Stage = "Leser commiten med Git", Detail = "Finner commiten for grenen og kontrollerer arkivet." };
        StartedAt = DateTimeOffset.UtcNow;
        Notify();
        var run = operations.Start(new OperationRequest(OperationKind.ProjectImportUpload, $"Checking {label}", new OperationContext(label, "project-import:git"), Route)
        {
            IdempotencyKey = "project-import", Cancellable = true,
        }, async (progress, ct) =>
        {
            progress.Stage("Leser commiten med Git", label, 0, 1, "steg");
            try
            {
                var (result, error) = await fetch(ct);
                if (result?.Preview is not { } preview)
                {
                    StartedAt = null; Phase = ProjectImportPhase.Choose; ShowUpload = true; InputGeneration++;
                    Failure = new("GIT_IMPORT_FAILED", "git", (result?.Failure ?? error ?? "Commiten kunne ikke importeres.") + " Ingenting ble importert.");
                    Notify();
                    return OperationOutcome.Failure(Failure.Message, canRetry: false);
                }
                GitRevision = result.Revision;
                FileName = preview.Archive.FileName;
                return await AdoptAsync(preview, setup, progress, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                if (Preview is { } staged) _ = DiscardQuietlyAsync(staged.StagingId);
                Reset();
                ShowUpload = true;
                Notify();
                throw;
            }
        });
        OperationId = run.Operation.Id;
        return _running = run.Completion;
    }

    /// <summary>Commit the staged archive and activate its documents. Repeated calls while it runs return the running import (no duplicate).</summary>
    public Task<OperationSnapshot> StartImportAsync()
    {
        if (IsBusy && _running is { } running) return running;
        if (Preview is not { } preview || Discovery is not { } discovery) return Task.FromResult(new OperationSnapshot { Status = OperationStatus.Failed, Error = "Ingenting å importere." });
        var retryOf = Failure is not null ? OperationId : null;
        Failure = null; KeptSelectionNote = null;
        Progress = new ProjectImportCommitEvent { Stage = "Starter importen av prosjektet", Detail = "Sender det mellomlagrede arkivet til importtjenesten." };
        StartedAt = DateTimeOffset.UtcNow;
        Phase = ProjectImportPhase.Importing;
        Notify();
        var selectionAtStart = SelectionKey();
        var run = operations.Start(new OperationRequest(OperationKind.ProjectImport, $"Importing {preview.ProjectName}", new OperationContext(preview.ProjectName, preview.ImportId)
        {
            Revision = preview.Archive.Sha256[..Math.Min(12, preview.Archive.Sha256.Length)],
        }, Route) { IdempotencyKey = "project-import", Cancellable = true, RetryOf = retryOf },
            (progress, ct) => ImportWorkAsync(preview, discovery, selectionAtStart, progress, ct));
        OperationId = run.Operation.Id;
        return _running = run.Completion;
    }

    private async Task<OperationOutcome> ImportWorkAsync(ProjectImportPreview preview, ProjectImportArtifactDiscovery discovery, string selectionAtStart,
        IOperationProgress progress, CancellationToken ct)
    {
        ProjectImportCommitResult? commit;
        SourceUploadFailure? error;
        progress.Stage("Starter importen av prosjektet");
        var events = new Progress<ProjectImportCommitEvent>(update =>
        {
            if (Phase != ProjectImportPhase.Importing) return;
            Progress = update;
            // Stage n of N is reported as text: stages differ in size, so it is not an overall percentage.
            progress.Stage(update.Stage, update.StageNumber is { } n && update.StageCount is { } c ? $"Source Analysis, steg {n} av {c}" : update.Detail);
            Notify();
        });
        try { (commit, error) = await api.CommitWithProgressAsync(preview.StagingId, events, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancelled before a result: nothing is activated (Source Analysis stops between work units; a completed snapshot is reused on retry).
            Restore(new SourceUploadFailure("IMPORT_CANCELLED", "commit", "Importen ble avbrutt. Ingenting ble tatt i bruk i dette arbeidsområdet; det mellomlagrede arkivet kan importeres på nytt."));
            throw;
        }
        catch (HttpRequestException ex) { (commit, error) = (null, new SourceUploadFailure("IMPORT_UNAVAILABLE", "upload", $"{BackendRequestClassifier.FromException("Import av prosjekt", ex).UserMessage} Ingenting ble tatt i bruk; prøv igjen.")); }
        catch (TaskCanceledException) { (commit, error) = (null, new SourceUploadFailure("IMPORT_TIMEOUT", "upload", "Importen ble ikke ferdig før forespørselen gikk ut på tid. Ingenting ble tatt i bruk i dette arbeidsområdet; prøv igjen — det samme arkivet gjenbruker en kildeanalyse som allerede er laget.")); }
        catch (Exception ex) when (BackendRequestClassifier.IsRequestFailure(ex)) { (commit, error) = (null, new SourceUploadFailure("IMPORT_RESPONSE_INVALID", "commit", BackendRequestClassifier.FromException("Import av prosjekt", ex).UserMessage)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { (commit, error) = (null, new SourceUploadFailure("IMPORT_FAILED", "commit", "Importen stoppet før et resultat kom tilbake. Prøv det mellomlagrede arkivet igjen; en ferdig kildeanalyse blir gjenbrukt.")); }
        if (commit is null)
        {
            // Nothing is activated without a commit result: the workspace never holds half an import.
            Restore(error);
            await RecordFailureAsync(preview, error);
            if (Phase == ProjectImportPhase.Choose) return OperationOutcome.Failure(error?.Message ?? "Importen feilet.", canRetry: false);
            return OperationOutcome.Failure(error?.Message ?? "Importen feilet.");
        }
        // Point of no return: from here the workspace is updated; a cancellation that arrives now is refused.
        if (!progress.BeginFinalization("Tar i bruk prosjektdokumentene", "Legger de klassifiserte dokumentene i det felles dokumentlageret."))
        {
            Restore(new SourceUploadFailure("IMPORT_CANCELLED", "commit", "Importen ble avbrutt. Ingenting ble tatt i bruk i dette arbeidsområdet; det mellomlagrede arkivet kan importeres på nytt."));
            ct.ThrowIfCancellationRequested();
        }
        Commit = commit;
        try
        {
            Progress = new ProjectImportCommitEvent { Stage = "Tar i bruk prosjektdokumentene", Detail = "Legger de klassifiserte dokumentene i det felles dokumentlageret." };
            Notify();
            // The import belongs to its own project. If the user selected another project while it ran, it is recorded but not made current.
            var keepSelection = SelectionKey() != selectionAtStart;
            var target = Target;
            var record = activation.Activate(preview, discovery, commit, makeCurrent: !keepSelection, target: target,
                targetApplicationId: target == ImportTarget.CurrentApplication ? TargetApplicationId : null, newProjectName: NewProjectName);
            // A Git import carries its link's roles to the package record (the store Project Evidence reads); a person's own earlier choice wins.
            if (record.Git is not null && GitRoles.Count > 0 && record.ConfirmedRoles.Count == 0) record.ConfirmedRoles = [.. GitRoles];
            // The package's role needs the backend's classification of its snapshot: read once, then show the application's primary
            // documents (a supporting package imported last never replaces them) and refresh the application's name.
            var setup = await ReadSetupAsync();
            // Ticked roles: saved on the package when its content supports them (before SettleDocuments, which reads the roles).
            var roles = ChosenRoles.Count > 0 ? ImportRoleChoice.Apply(record, repository.SddLifecycle, setup, ChosenRoles) : null;
            activation.SettleDocuments(record.ImportId, setup);
            ResultSummary = ImportActivitySummary.Of(repository.SddLifecycle, record, setup, DateTimeOffset.UtcNow);
            KeptSelectionNote = keepSelection
                ? $"«{preview.ProjectName}» ble importert. Du valgte et annet prosjekt mens importen pågikk, så det valget ble beholdt — bruk «Bruk som gjeldende prosjekt» for å bytte."
                : null;
            Progress = new ProjectImportCommitEvent { Stage = "Lagrer arbeidsområdet", Detail = "Lagrer valget fra importen og hvor innholdet kommer fra." };
            Notify();
            SaveWarning = !await autoSave.SaveNowAsync();
            if (commit.Source.SnapshotId is not null) await applicability.RefreshAsync();
            // Project Evidence (every Target Environment) re-reads its sources: the new package is selectable at once, bindings unchanged.
            evidence?.Invalidate();
            RoleOutcome = roles is null ? null : await AssociateRolesAsync(record, roles);
            Target = ImportTarget.CurrentApplication;
            TargetApplicationId = null;
            ChosenRoles.Clear();
            DetectRoles = false;
            NewProjectName = null;
            // Activity only for an import whose workspace update was saved: never "Imported X" for an import that may not survive a reload.
            if (!SaveWarning && activity is not null && ResultSummary is { } summary)
                await activity.RecordAsync(summary.Request(record, commit.Provenance.ImportedAt));
            Failure = null;
            ResultSeen = false;
            // The form that started this import is done: the next import opens it again (header Import ZIP / Import from Git).
            ShowUpload = false;
            Phase = ProjectImportPhase.Result;
            StartedAt = null;
            Notify();
            return OperationOutcome.Success(Route, keepSelection ? "Importert (valget beholdt)" : "Åpne det importerte prosjektet");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Failure = new("PROJECT_IMPORT_ACTIVATION_FAILED", "workspace", "Oppdateringen av arbeidsområdet ble ikke ferdig. Source Analysis kan allerede ha lagret kildeanalysen; prøv dette mellomlagrede arkivet igjen for å fortsette.", CorrelationId: null);
            Phase = ProjectImportPhase.Preview;
            StartedAt = null;
            Notify();
            return OperationOutcome.Failure(Failure.Message);
        }
    }

    /// <summary>
    /// The accepted roles also go to System Settings → Target Environments → Project of the ACTIVE environment — only when that environment's
    /// Target Application is this package's project (roles are per Target Application; another application's evidence is never changed). The
    /// same validated, all-or-nothing save as the association editor. Returns the sentence the result shows.
    /// </summary>
    private async Task<string> AssociateRolesAsync(SddProjectImportRecord record, ImportRoleChoice.Outcome roles)
    {
        var text = roles.Message(record.ProjectName);
        if (roles.Accepted.Count == 0 || evidence is null) return text;
        try
        {
            var view = await evidence.GetAsync(null, refresh: true);
            var application = ApplicationContexts.Find(repository.SddLifecycle, record.ApplicationId);
            if (view.EnvironmentId is not { Length: > 0 } environmentId)
                return text + " Lagret i Source Management. Ingen testmiljø er aktivt, så ingen roller i et testmiljøs prosjekt ble endret.";
            var identity = evidence.TargetApplicationOf(environmentId);
            if (identity is null || application is null || !TargetApplications.SameApplication(identity, application.Name))
                return text + $" Lagret i Source Management. Målapplikasjonen til {view.EnvironmentName} er {(identity?.Name ?? "ikke valgt")}, ikke {application?.Name ?? record.ProjectName}, så rollene i prosjektet ble ikke endret — tildel dem der hvis kilden hører til.";
            var result = await evidence.AssociateAsync(environmentId, [.. roles.Accepted.Select(r => new SourceAssociationChoice(record.ImportId, r))]);
            return result.Saved
                ? text + $" Lagret i Source Management og i {view.EnvironmentName} → Project."
                : text + $" Lagret i Source Management; {view.EnvironmentName} → Project ble ikke endret: {string.Join(" ", result.Problems)}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return text + " Lagret i Source Management; rollene i testmiljøets prosjekt kunne ikke oppdateres — tildel dem der.";
        }
    }

    /// <summary>The backend's source setup (packs + classified snapshots); null when it cannot be read (nothing is guessed then).</summary>
    private async Task<SourceSetupView?> ReadSetupAsync()
    {
        if (journeys is null) return null;
        try { return (await journeys.SourceSetupAsync(null)).Value; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    /// <summary>
    /// "Import failed" activity: only for an import that actually started into an existing application (not a cancellation, not a validation
    /// error of the preview, never for a brand-new application that does not exist yet). One event per import attempt.
    /// </summary>
    private async Task RecordFailureAsync(ProjectImportPreview preview, SourceUploadFailure? error)
    {
        if (activity?.CurrentContextId is null || Target != ImportTarget.CurrentApplication || error?.Code == "IMPORT_CANCELLED" || OperationId is not { } attempt) return;
        await activity.RecordAsync(new ProjectActivityRecordRequest
        {
            Type = ProjectActivityType.ImportFailed, Status = ProjectActivityStatus.Failed, SourceModule = "Prosjektkilder",
            Title = $"Importen feilet: {preview.Archive.FileName}", Summary = error?.Message, PackageId = preview.ImportId, PackageName = preview.ProjectName,
            RelatedEntityType = "ImportAttempt", RelatedEntityId = attempt.ToString("N"), Route = Route, IdempotencyKey = $"import-failed:{attempt:N}",
        });
    }

    private void Restore(SourceUploadFailure? error)
    {
        StartedAt = null;
        Failure = error;
        Phase = error?.Code == "IMPORT_STAGING_EXPIRED" ? ProjectImportPhase.Choose : ProjectImportPhase.Preview;
        if (Phase == ProjectImportPhase.Choose) { Preview = null; Discovery = null; InputGeneration++; ShowUpload = true; }
        Notify();
    }

    /// <summary>Explicit cancellation of the running upload or import (never caused by leaving the page).</summary>
    public bool Cancel() => OperationId is { } id && operations.Cancel(id);

    public bool CanCancel => OperationId is { } id && operations.Find(id) is { CanCancel: true, IsActive: true };

    /// <summary>Clears every archive-specific value and re-creates the file input. Not allowed while work runs (cancel it first).</summary>
    public void Reset()
    {
        if (Phase is ProjectImportPhase.Importing) return;
        Preview = null; Discovery = null; Commit = null; Failure = null; SaveWarning = false; Duplicate = null; ImportAgain = false; KeptSelectionNote = null; GitRevision = null; AutoDrafts = [];
        ResultSummary = null; RoleOutcome = null; Progress = null; FileName = null; Classified = 0; ClassifyTotal = 0; UploadedBytes = 0; UploadTotalBytes = 0; StartedAt = null; ResultSeen = false;
        InputGeneration++;
        Phase = ProjectImportPhase.Choose;
        Notify();
    }

    public void NotifyChanged() => Notify();

    public async Task DiscardQuietlyAsync(Guid stagingId)
    {
        try { await api.DiscardAsync(stagingId); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* the staging expires on its own */ }
    }

    /// <summary>Reads the chosen browser file into memory (bounded by <see cref="MaxUploadBytes"/>), so the upload no longer needs the page's input.</summary>
    public static async Task<Stream> CopyToMemoryAsync(Stream browserFile, CancellationToken ct)
    {
        await using (browserFile)
        {
            var copy = new MemoryStream();
            await browserFile.CopyToAsync(copy, 81920, ct);
            copy.Position = 0;
            return copy;
        }
    }

    /// <summary>Counts bytes read by the upload (real progress: bytes sent of the file size).</summary>
    private sealed class CountingStream(Stream inner, Action<long> report) : Stream
    {
        private long _read;
        private long _reported;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Count(await inner.ReadAsync(buffer.AsMemory(offset, count), ct));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Count(await inner.ReadAsync(buffer, ct));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        private int Count(int n)
        {
            _read += n;
            if (n == 0 || _read - _reported >= 256 * 1024) { _reported = _read; report(_read); }
            return n;
        }
        public override async ValueTask DisposeAsync() { await inner.DisposeAsync(); await base.DisposeAsync(); }
    }
}
