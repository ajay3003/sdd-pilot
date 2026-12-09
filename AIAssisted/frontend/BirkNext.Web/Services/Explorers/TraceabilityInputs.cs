using BirkNext.Web.Services.ProjectImport;

namespace BirkNext.Web.Services.Explorers;

/// <summary>Whether Requirements Traceability can analyse the current workspace's documents.</summary>
public enum TraceabilityInputStatus
{
    /// <summary>The current workspace has no Constitution, Specification, Plan or Task artifact (for example a source-only import). Not a 0% result.</summary>
    NoDocuments,
    /// <summary>At least one role has several artifacts and none is chosen. Nothing is picked on the user's behalf.</summary>
    SelectionRequired,
    /// <summary>A selected artifact or the project's documents could not be read.</summary>
    Error,
    /// <summary>Only one traceability role is available: there is no link to assess.</summary>
    Insufficient,
    Ready,
}

/// <summary>Where the current workspace's artifacts come from, as Requirements Traceability names it.</summary>
public enum TraceabilityArtifactSource { ManualWorkspace, SampleProject, ProjectImport }

/// <summary>One role's input: the explorer state, and the fingerprint of the selected artifact's content.</summary>
public sealed record TraceabilityRoleInput(ArtifactExplorerState State, string? Fingerprint)
{
    public WorkspaceArtifactType Role => State.Role;
    public string Label => ArtifactExplorerRoles.Label(Role);
    public bool IsLoaded => State.Status == ExplorerArtifactStatus.Loaded && !string.IsNullOrEmpty(State.Content);
    public string Content => IsLoaded ? State.Content! : string.Empty;
    public bool NeedsSelection => State.Status == ExplorerArtifactStatus.SelectionRequired;
    public string ExplorerRoute => ProjectInputPresentation.ExplorerRoute(Role);

    public string StatusLabel => State.Status switch
    {
        ExplorerArtifactStatus.Loaded => "Selected",
        ExplorerArtifactStatus.SelectionRequired => "Needs selection",
        ExplorerArtifactStatus.Error or ExplorerArtifactStatus.ProjectUnavailable => "Unable to read",
        _ => "Not available",
    };

    /// <summary>Where the selected artifact came from. Never a storage path.</summary>
    public string? SourceLabel => State.Selected switch
    {
        null => null,
        { Source: ExplorerArtifactSource.SampleProject } => "Sample Project",
        { Origin: "ProjectImport" } => "Project Sources",
        _ => "Workspace import",
    };
}

/// <summary>
/// The documents Requirements Traceability analyses, resolved from the current workspace through the same role authority the
/// explorers use (<see cref="IArtifactExplorerContext"/>): a selected Sample Project, the current imported project or the manual
/// workspace. A role with several candidates is never resolved here; the user chooses in its explorer. <see cref="Key"/> binds a
/// result to the exact scope and selected artifact revisions: when it changes, an earlier result is no longer current.
/// </summary>
public sealed record TraceabilityInputs(string? Scope, string? ProjectName, IReadOnlyList<TraceabilityRoleInput> Roles)
{
    /// <summary>The roles Requirements Traceability links. Data Model is not part of the document-reference chain.</summary>
    public static readonly IReadOnlyList<WorkspaceArtifactType> TraceabilityRoles =
    [
        WorkspaceArtifactType.Constitution,
        WorkspaceArtifactType.Specification,
        WorkspaceArtifactType.Plan,
        WorkspaceArtifactType.Tasks,
    ];

    public static async Task<TraceabilityInputs> ResolveAsync(IArtifactExplorerContext context, CancellationToken cancellationToken = default)
    {
        var scope = context.CurrentScope;
        var roles = new List<TraceabilityRoleInput>();
        foreach (var role in TraceabilityRoles)
        {
            var state = await context.GetStateAsync(role, cancellationToken);
            var fingerprint = state.Status == ExplorerArtifactStatus.Loaded && !string.IsNullOrEmpty(state.Content) ? ArtifactFingerprint.Compute(state.Content) : null;
            roles.Add(new TraceabilityRoleInput(state, fingerprint));
        }
        return new TraceabilityInputs(scope, roles.Select(r => r.State.ProjectName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)), roles);
    }

    public TraceabilityRoleInput Role(WorkspaceArtifactType role) => Roles.First(r => r.Role == role);

    public TraceabilityArtifactSource Source => ProjectImportScope.IsImport(Scope) ? TraceabilityArtifactSource.ProjectImport
        : Scope is null ? TraceabilityArtifactSource.ManualWorkspace : TraceabilityArtifactSource.SampleProject;

    public string SourceLabel => Source switch
    {
        TraceabilityArtifactSource.ProjectImport => "Project Sources",
        TraceabilityArtifactSource.SampleProject => "Sample Project",
        _ => "Manual workspace",
    };

    /// <summary>The project name, or the scope when the name is unknown; null for the manual workspace.</summary>
    public string? ProjectDisplay => ProjectName ?? (ProjectImportScope.IsImport(Scope) ? null : Scope);

    public IReadOnlyList<TraceabilityRoleInput> SelectionRequired => Roles.Where(r => r.NeedsSelection).ToList();

    public int LoadedCount => Roles.Count(r => r.IsLoaded);

    public TraceabilityInputStatus Status =>
        Roles.Any(r => r.NeedsSelection) ? TraceabilityInputStatus.SelectionRequired
        : Roles.Any(r => r.State.Status is ExplorerArtifactStatus.Error or ExplorerArtifactStatus.ProjectUnavailable) ? TraceabilityInputStatus.Error
        : Roles.All(r => r.State.Artifacts.Count == 0) ? TraceabilityInputStatus.NoDocuments
        : LoadedCount < 2 ? TraceabilityInputStatus.Insufficient
        : TraceabilityInputStatus.Ready;

    /// <summary>The focused module of a monorepo (its documents are traced together, never with another module's); null without modules.</summary>
    public string? Module => Roles.Select(r => r.State.HasModules ? r.State.Module : null).FirstOrDefault(m => m is not null);

    public string? ModuleLabel => Module is null ? null : ArtifactModules.Label(Module);

    /// <summary>A monorepo without a focused module: the user chooses the module before anything is traced.</summary>
    public bool ModuleRequired => Roles.Any(r => r.State.ModuleRequired);

    /// <summary>The viewed feature pack (its documents are traced together, never with a sibling pack's); null without packs.</summary>
    public string? Pack => Roles.Select(r => r.State.HasPacks ? r.State.Pack : null).FirstOrDefault(p => p is not null);

    public ArtifactPackSummary? PackSummary => Roles.Select(r => r.State.HasPacks ? r.State.PackSummary : null).FirstOrDefault(p => p is not null);

    /// <summary>Several feature packs and none viewed: the user selects the pack to explore before anything is traced.</summary>
    public bool PackRequired => Roles.Any(r => r.State.PackRequired);

    /// <summary>The scope, the focused module, the viewed pack, and each role's selected artifact id and content fingerprint.</summary>
    public string Key => string.Join("|", new[] { Scope ?? "manual", "module=" + (Module ?? "") }
        .Concat(Pack is null ? [] : ["pack=" + Pack])
        .Concat(Roles.Select(r => $"{r.Role}={r.State.Selected?.Id}@{r.Fingerprint}")));
}
