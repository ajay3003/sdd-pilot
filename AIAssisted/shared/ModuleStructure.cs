namespace BirkNext.TestPlanning;

/// <summary>
/// The canonical module rule (moved here 2026-11-27 so the backend's Testoversikt and the browser's explorers use ONE implementation; the
/// explorers' <c>ArtifactModules</c> delegates to it). From folder structure only, never from file names or document text.
/// <para><b>Strong</b> module evidence is Spec-Kit structure: a folder that holds <c>.specify/</c>, or a <c>specs/&lt;feature&gt;/</c> folder holding a
/// canonical Spec-Kit document. That folder is a module root; a document belongs to the deepest root it lies under. A root at the project root, or
/// a document under no root, is project level (key <see cref="ProjectLevel"/>).</para>
/// </summary>
public static class ModuleStructure
{
    /// <summary>Key of the project level (documents outside every module root, or a root at the project root).</summary>
    public const string ProjectLevel = "";

    /// <summary>Testoversikt's name for the project's own Spec-Kit specifications (<c>specs/&lt;feature&gt;/…</c> at the project root): explicitly
    /// project-wide features, not a module.</summary>
    public const string ProjectWide = "Prosjektnivå";

    /// <summary>Testoversikt's name for documents outside every module root that are not the project's own Spec-Kit specifications (e.g.
    /// <c>docs/analysis/…</c>): no module association in the source structure.</summary>
    public const string Unassigned = "Uten modultilknytning";

    /// <summary>OpenSpec's own folder (<c>openspec/specs</c>, <c>openspec/changes</c>, <c>openspec/project.md</c> …).</summary>
    public const string OpenSpecFolder = "openspec";

    /// <summary>OpenSpec's own entries directly below <c>openspec/</c>: the structure that proves a folder named «openspec» is an OpenSpec tree.</summary>
    private static readonly HashSet<string> OpenSpecFolders = new(StringComparer.OrdinalIgnoreCase) { "specs", "changes", "schemas" };
    private static readonly HashSet<string> OpenSpecFiles = new(StringComparer.OrdinalIgnoreCase) { "project.md", "AGENTS.md", "config.yaml", "config.yml" };

    /// <summary>
    /// The index of the <c>openspec</c> folder of an OpenSpec tree in <paramref name="segments"/> (folders and file), or -1. Strong structure only
    /// (2026-12-01): the folder must hold <c>specs/</c> or <c>changes/</c> on the path, or the path is one of OpenSpec's own files directly in it
    /// (<c>project.md</c>, <c>AGENTS.md</c>, <c>config.yaml</c>). A folder that is merely named «openspec» (<c>docs/openspec/notes.md</c>) is not one.
    /// </summary>
    public static int OpenSpecIndex(string[] segments)
    {
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (!segments[i].Equals(OpenSpecFolder, StringComparison.OrdinalIgnoreCase)) continue;
            var next = segments[i + 1];
            if (i + 1 < segments.Length - 1 ? OpenSpecFolders.Contains(next) : OpenSpecFiles.Contains(next)) return i;
        }
        return -1;
    }

    /// <summary>True when <paramref name="path"/> lies in an OpenSpec tree (<see cref="OpenSpecIndex"/>).</summary>
    public static bool IsOpenSpecPath(string? path) => !string.IsNullOrWhiteSpace(path) && OpenSpecIndex(Segments(path)) >= 0;

    private static readonly HashSet<string> SpecKitDocuments = new(StringComparer.OrdinalIgnoreCase)
    {
        "spec", "specification", "plan", "tasks", "data-model", "research", "quickstart",
    };

    public static string[] Segments(string path) =>
        path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ── Components (2026-12-07, user: «treat component also like module») ─────────────────────────────────────────────────────────────────
    // A project can hold several imports: its main application and components (another source line, e.g. Tiltak 2 or a Terraform repository).
    // Every import keeps its own paths, so a component's root «specs/» was mixed into the main project's «Prosjektnivå» and a folder with the same
    // name merged with the main project's module. Wherever imports are combined (discovery, Testoversikt, the explorers), a component's paths are
    // placed under one first folder «[Component name]/…»; that folder is the component's module root, and the component's own module folders are
    // modules under it («[Tiltak 2]/PersonAdapter»). The main import's paths are never changed.

    /// <summary>True for a component folder «[name]» (the first segment of a component's path).</summary>
    public static bool IsComponentSegment(string? segment) => segment is { Length: > 2 } s && s[0] == '[' && s[^1] == ']';

    /// <summary>The component folder «[name]» a path lies in, or null for the main import's paths.</summary>
    public static string? ComponentRoot(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Segments(path) is { Length: > 0 } s && IsComponentSegment(s[0]) ? s[0] : null;

    /// <summary>The component folder of a component name: «[Tiltak 2]» (brackets in the name are removed).</summary>
    public static string ComponentFolder(string component) => $"[{component.Replace("[", "").Replace("]", "").Replace('/', '-').Replace('\\', '-').Trim()}]";

    /// <summary>
    /// <paramref name="path"/> as a path of <paramref name="component"/> («[Tiltak 2]/specs/001-x/spec.md»); unchanged for the main import
    /// (no component) and for a path that already lies in a component. The ONE rule every reader that combines imports uses.
    /// </summary>
    public static string WithComponent(string? component, string path)
    {
        if (string.IsNullOrWhiteSpace(component) || string.IsNullOrEmpty(path) || ComponentRoot(path) is not null) return path;
        return ComponentFolder(component) + "/" + path.Replace('\\', '/').TrimStart('/');
    }

    /// <summary>A module key for people: «[Tiltak 2]/PersonAdapter» → «Tiltak 2 / PersonAdapter»; any other key unchanged.</summary>
    public static string DisplayName(string module) =>
        ComponentRoot(module) is { } root ? string.Join(" / ", [root[1..^1], .. Segments(module)[1..]]) : module;

    /// <summary>The module root this one path proves on its own (strong evidence), or null. The project root is "".</summary>
    public static string? StrongRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var segments = Segments(path);
        var folders = segments[..^1];
        var specify = Array.FindIndex(folders, f => f.Equals(".specify", StringComparison.OrdinalIgnoreCase));
        if (specify >= 0) return string.Join('/', folders[..specify]);
        // OpenSpec (2026-12-01): the folder holding «openspec/» is the root, like «.specify/». A capability (openspec/specs/<cap>/spec.md) and a change
        // (openspec/changes/<id>/…, archive included) are never modules of their own: root «openspec/» is the project level, «M/openspec/…» is module M.
        var openSpec = OpenSpecIndex(segments);
        if (openSpec >= 0) return string.Join('/', folders[..openSpec]);
        var specs = Array.FindLastIndex(folders, f => f.Equals("specs", StringComparison.OrdinalIgnoreCase));
        if (specs >= 0 && specs == folders.Length - 2 && SpecKitDocuments.Contains(System.IO.Path.GetFileNameWithoutExtension(segments[^1])))
            return string.Join('/', folders[..specs]);
        // A component's folder is its module root whatever lies in it (its sources too): nothing of a component is the main project's level.
        return folders.Length > 0 && IsComponentSegment(folders[0]) ? folders[0] : null;
    }

    /// <summary>The module roots evidenced by <paramref name="paths"/> (strong Spec-Kit structure only). The project root is "".</summary>
    public static IReadOnlySet<string> RootsOf(IEnumerable<string?> paths)
    {
        var roots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
            if (StrongRoot(path) is { } root) roots.Add(root);
        return roots;
    }

    /// <summary>The module key of a document: its deepest non-project root, else <see cref="ProjectLevel"/>.</summary>
    public static string ModuleOf(string? path, IReadOnlySet<string> roots)
    {
        if (string.IsNullOrWhiteSpace(path)) return ProjectLevel;
        var normalized = string.Join('/', Segments(path));
        return roots.Where(r => r.Length > 0 && normalized.StartsWith(r + "/", StringComparison.Ordinal))
            .OrderByDescending(r => r.Length).FirstOrDefault() ?? ComponentRoot(normalized) ?? ProjectLevel;
    }

    /// <summary>
    /// Testoversikt's module of a document: its module root (<c>HendelseService/docs/…Testspesifikasjon.md</c> → <c>HendelseService</c>), else
    /// <see cref="ProjectWide"/> for the project root's own <c>specs/</c> folder, else <see cref="Unassigned"/>.
    /// </summary>
    public static string OverviewModule(string? path, IReadOnlySet<string> roots)
    {
        var module = ModuleOf(path, roots);
        if (module.Length > 0) return module;
        var segments = string.IsNullOrWhiteSpace(path) ? [] : Segments(path);
        return segments.Length >= 2 && (segments[0].Equals("specs", StringComparison.OrdinalIgnoreCase) || OpenSpecIndex(segments) == 0)
            ? ProjectWide : Unassigned;
    }

    /// <summary>
    /// 2026-12-08 (user: «Connect testplan cases to modules … go ahead with your audit + risk prevention»): the ONE module of a test case.
    /// <list type="number">
    /// <item>The module of its specification (or source scenario) when it has one — the source structure always wins, so a case is never moved away
    /// from the module its scenario lies in.</item>
    /// <item>Else its «System eller komponent» field, but only when that names a module the project actually has (case and spacing ignored; the
    /// project's spelling is used). Free text («Annet …», a renamed or removed module) never creates a module row: the case stays
    /// <see cref="Unassigned"/>, so counts cannot grow from typing.</item>
    /// </list>
    /// One module per case, never several: the same case is never counted twice.
    /// </summary>
    public static (string Module, CaseModuleSource Source) OfCase(string? specificationModule, string? systemField, IEnumerable<string> knownModules)
    {
        if (!string.IsNullOrWhiteSpace(specificationModule) && specificationModule != Unassigned) return (specificationModule, CaseModuleSource.Specification);
        return MatchModule(systemField, knownModules) is { } m ? (m, CaseModuleSource.CaseField) : (Unassigned, CaseModuleSource.None);
    }

    /// <summary>The project's module a typed name means (trimmed, case ignored), or null. «Prosjektnivå» and «Uten modultilknytning» are never modules.</summary>
    public static string? MatchModule(string? name, IEnumerable<string> knownModules)
    {
        var n = name?.Trim();
        if (string.IsNullOrEmpty(n)) return null;
        return knownModules.FirstOrDefault(k => k is { Length: > 0 } && k != ProjectWide && k != Unassigned && string.Equals(k.Trim(), n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Why a document is in its Testoversikt module, in the tester's words.</summary>
    public static string WhyOverviewModule(string? path, IReadOnlySet<string> roots) => OverviewModule(path, roots) switch
    {
        ProjectWide when IsOpenSpecPath(path) => "Prosjektets OpenSpec-spesifikasjoner i openspec/ på rotnivå: en capability gjelder hele prosjektet, ikke én modul.",
        ProjectWide => "Prosjektets egne spesifikasjoner i specs/ på rotnivå: gjelder hele prosjektet, ikke én modul.",
        Unassigned => "Dokumentet ligger utenfor alle modulmapper (ingen Spec-Kit-modul over det).",
        var c when ComponentRoot(c) == c => $"Dokument fra komponenten {DisplayName(c)} (en egen import i prosjektet).",
        var c when ComponentRoot(c) is not null => $"Dokument i modulen {DisplayName(c)} i komponenten {ComponentRoot(c)![1..^1]}.",
        var m => StrongRoot(path) == m ? $"Spesifikasjon i modulen {m}." : $"Dokument under modulmappen {m}.",
    };
}

/// <summary>Where a test case's module comes from (<see cref="ModuleStructure.OfCase"/>).</summary>
public enum CaseModuleSource
{
    /// <summary>No module: «Uten modultilknytning».</summary>
    None,
    /// <summary>The specification or source scenario the case belongs to.</summary>
    Specification,
    /// <summary>The case's own «System eller komponent» field (only when it names a module of the project).</summary>
    CaseField,
}
