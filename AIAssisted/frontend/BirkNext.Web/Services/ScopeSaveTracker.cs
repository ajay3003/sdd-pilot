namespace BirkNext.Web.Services;

/// <summary>
/// V4 round 4 (2026-11-29) — the scope choices whose workspace save has not finished, shared by every <c>SpecificationScopePicker</c> instance of
/// the browser session. Before: the count lived in the component. Testoversikt re-creates its picker when the workspace projection changes (which
/// the choice itself causes), so the NEW picker showed «saved» while the save started by the old one was still running — a reload then lost the
/// choice although the page had stopped saying «Lagrer valget …». The state now outlives the component; it says nothing durable by itself: a
/// choice counts as saved only when the save the picker waited for has returned.
/// </summary>
public sealed class ScopeSaveTracker
{
    private int _pending;

    /// <summary>Scope choices whose save has not returned yet.</summary>
    public int Pending => Volatile.Read(ref _pending);

    public bool Saving => Pending > 0;

    /// <summary>Why the choice saved last is not kept (null when the save that finished last succeeded).</summary>
    public string? Warning { get; private set; }

    /// <summary>Raised when <see cref="Pending"/> or <see cref="Warning"/> changes.</summary>
    public event Action? Changed;

    /// <summary>
    /// 2026-12-06 («show an empty module as default; Alle moduler takes long»): the tester chose «Alle moduler» in this browser session. The explorers
    /// keep no module (null) both for «nothing chosen yet» and for «all modules», so Manual Testing starts on an empty «Velg modul» and loads
    /// the whole project only after this explicit choice. Session only: a new session starts empty again.
    /// </summary>
    public bool AllModulesChosen { get; set; }

    /// <summary>2026-12-06 (user: «cross module in module list»): the tester chose «På tvers av moduler» in this session — the explorers hold no module
    /// (every module's documents), and the pages that support the choice show only scenarios that cross modules. Session only, like «Alle moduler».</summary>
    public bool CrossModuleChosen { get; set; }

    /// <summary>Manual Testing waits for a module: the project has modules, none is chosen, and neither «Alle moduler» nor «På tvers av moduler» was
    /// chosen in this session.</summary>
    public bool WaitsForModule(Explorers.ArtifactExplorerState? state) => state is { HasModules: true, Module: null } && !AllModulesChosen && !CrossModuleChosen;

    /// <summary>«På tvers av moduler» is the current choice (no module held, the cross-module choice made).</summary>
    public bool IsCrossModule(Explorers.ArtifactExplorerState? state) => state is { HasModules: true, Module: null } && CrossModuleChosen;

    public void Begin()
    {
        Interlocked.Increment(ref _pending);
        Changed?.Invoke();
    }

    /// <param name="warning">Null when the save succeeded; otherwise what the person is told.</param>
    public void End(string? warning)
    {
        Warning = warning;
        if (Interlocked.Decrement(ref _pending) < 0) Interlocked.Exchange(ref _pending, 0);
        Changed?.Invoke();
    }
}
