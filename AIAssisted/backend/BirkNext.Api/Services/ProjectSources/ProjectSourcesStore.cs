using System.Text.Json;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.ProjectImport;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.ProjectSources;

/// <summary>
/// Project Sources (2026-12-09): each project's sources (project, components, infrastructure) and the folder their ZIP files are in, kept in
/// App_Data (<c>project-sources.json</c>). Seeds (<c>Seeds/*.json</c>, embedded; M2LB) are applied on read and only add what is missing: a
/// seeded source the user removed is remembered and never added again, and every seeded value stays editable.
/// <para>BirkNext only reads the folder: it lists its ZIP files and opens one by its plain file name for an import. A path, a file outside the
/// folder or a file over the upload limit is refused; nothing is ever written to the folder and the files are never sent anywhere.</para>
/// </summary>
public sealed class ProjectSourcesStore
{
    public const int MaxListedFiles = 200;
    public const int MaxNameLength = 120;
    public const int MaxSources = 40;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly object _gate = new();
    private readonly IReadOnlyList<ProjectSourcesDefinition> _seeds;

    private sealed record Stored
    {
        public List<ProjectSourcesDefinition> Projects { get; init; } = [];
        /// <summary>Seed entries already applied ("m2lb", "m2lb/M2LB.zip"): applied once, so a removed one is never added back.</summary>
        public List<string> Seeded { get; init; } = [];
    }

    public ProjectSourcesStore(string directory, IReadOnlyList<ProjectSourcesDefinition>? seeds = null)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "project-sources.json");
        _seeds = seeds ?? EmbeddedSeeds();
    }

    public static string DefaultDirectory(IHostEnvironment environment) => ManualTestingDashboardSettingsStore.DefaultDirectory(environment);

    public static IReadOnlyList<ProjectSourcesDefinition> EmbeddedSeeds()
    {
        var assembly = typeof(ProjectSourcesStore).Assembly;
        var seeds = new List<ProjectSourcesDefinition>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("BirkNext.ProjectSourceSeeds.", StringComparison.Ordinal)).Order())
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            if (JsonSerializer.Deserialize<ProjectSourcesDefinition>(stream, Json) is { Key.Length: > 0 } seed) seeds.Add(seed with { SeededFrom = seed.Key });
        }
        return seeds;
    }

    /// <summary>Every project's sources, with the seeds applied (add-missing only).</summary>
    public IReadOnlyList<ProjectSourcesDefinition> All()
    {
        lock (_gate)
        {
            var stored = Load();
            if (ApplySeeds(stored)) Write(stored);
            return stored.Projects;
        }
    }

    public ProjectSourcesDefinition? Find(string key) =>
        All().FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The project's sources with the folder's state and its ZIP files (the import's suggestions).</summary>
    public ProjectSourcesView? View(string key) => Find(key) is { } project ? Describe(project) : null;

    public static ProjectSourcesView Describe(ProjectSourcesDefinition project)
    {
        if (project.Folder.Length == 0) return new() { Project = project, FolderState = "missing", FolderProblem = "No folder is set." };
        if (ProtectedPlanSharing.ValidateFolder(project.Folder) is { } invalid) return new() { Project = project, FolderState = "invalid", FolderProblem = invalid };
        try
        {
            if (!Directory.Exists(project.Folder))
                return new() { Project = project, FolderState = "missing", FolderProblem = $"{project.Folder} was not found. Is the drive connected?" };
            var files = ZipFiles(project.Folder)
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxListedFiles)
                .Select(f => new ProjectSourceFile(f.Name, f.Length, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero))).ToList();
            return new() { Project = project, Files = files };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new() { Project = project, FolderState = "missing", FolderProblem = $"{project.Folder} could not be read: {e.Message}" };
        }
    }

    /// <summary>How deep under the project's folder ZIP files are looked for (the folder itself is level 0).</summary>
    public const int MaxZipSearchDepth = 3;

    /// <summary>
    /// 2026-12-10 (user: «even if the path is I:\Direktoratet\LU\M2LB, it should find all ZIP source packages under …\Test-packages»): the
    /// .zip files in the folder and its subfolders (at most <see cref="MaxZipSearchDepth"/> levels down; hidden, system, linked and unreadable
    /// folders are skipped), one per file name. When a name is in several folders the one nearest the project's folder wins, then the newest.
    /// <para>2026-12-13 (user: journey-only ZIPs «M2LB-storystatus-v1.zip» were offered as Forslag): a folder holding the marker file
    /// <see cref="IgnoreMarker"/> is skipped with everything under it, so test-only data never becomes a suggestion or an importable file.</para>
    /// </summary>
    public static IReadOnlyList<FileInfo> ZipFiles(string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = MaxZipSearchDepth, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        var ignored = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        return new DirectoryInfo(root).EnumerateFiles("*.zip", options)
            .Where(f => f.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) && !UnderIgnoredFolder(root, f.DirectoryName!, ignored))
            .Select(f => (File: f, Depth: Path.GetRelativePath(root, f.FullName).Count(c => c == Path.DirectorySeparatorChar)))
            .GroupBy(x => x.File.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(x => x.Depth).ThenByDescending(x => x.File.LastWriteTimeUtc).First().File)
            .ToList();
    }

    /// <summary>The marker file that keeps a folder (and its subfolders) out of the ZIP suggestions: journey and test-only data.</summary>
    public const string IgnoreMarker = ".birknext-ignore";

    /// <summary>True when <paramref name="directory"/> or a folder between it and <paramref name="root"/> (both included) holds <see cref="IgnoreMarker"/>.</summary>
    private static bool UnderIgnoredFolder(string root, string directory, Dictionary<string, bool> cache)
    {
        for (var dir = Path.TrimEndingDirectorySeparator(directory); ; dir = Path.GetDirectoryName(dir)!)
        {
            if (!cache.TryGetValue(dir, out var marked)) cache[dir] = marked = File.Exists(Path.Combine(dir, IgnoreMarker));
            if (marked) return true;
            if (dir.Length <= root.Length || Path.GetDirectoryName(dir) is null) return false;
        }
    }

    public const int MaxBrowsedFolders = 500;

    /// <summary>
    /// 2026-12-09 («Browse…» for the folder with the ZIP files): the folders in <paramref name="path"/>, or the computer's ready drives when it is
    /// empty. A browser cannot give a page a folder's full path, so the backend on this computer lists folder names (and how many ZIP files each
    /// holds) for the user to pick one. Hidden and system folders are left out; nothing inside a file is read and nothing is written.
    /// </summary>
    public static ProjectSourcesFolderListing Browse(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            var drives = DriveInfo.GetDrives().Where(d => { try { return d.IsReady; } catch (IOException) { return false; } })
                .Select(d => new ProjectSourcesFolderEntry(d.RootDirectory.FullName, d.RootDirectory.FullName, 0)).ToList();
            return new() { Folders = drives };
        }
        if (ProtectedPlanSharing.ValidateFolder(path) is { } invalid) return new() { Path = path, Problem = invalid };
        try
        {
            var directory = new DirectoryInfo(path);
            if (!directory.Exists) return new() { Path = path, Parent = directory.Parent?.FullName, Problem = $"{path} was not found. Is the drive connected?" };
            var folders = new List<ProjectSourcesFolderEntry>();
            var truncated = false;
            foreach (var child in directory.EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                if ((child.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                if (folders.Count == MaxBrowsedFolders) { truncated = true; break; }
                int zips;
                try { zips = child.EnumerateFiles("*.zip", SearchOption.TopDirectoryOnly).Take(1000).Count(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { zips = 0; }
                folders.Add(new(child.Name, child.FullName, zips));
            }
            return new()
            {
                Path = directory.FullName, Parent = directory.Parent?.FullName, Folders = folders, Truncated = truncated,
                ZipFiles = directory.EnumerateFiles("*.zip", SearchOption.TopDirectoryOnly).Take(1000).Count(),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new() { Path = path, Problem = $"{path} could not be read: {e.Message}" };
        }
    }

    /// <summary>Why the definition cannot be saved (null when it can).</summary>
    public static string? Validate(ProjectSourcesDefinition project)
    {
        if (string.IsNullOrWhiteSpace(project.Key) || project.Key.Length > 60 || project.Key.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_'))
            return "The project key must be letters, digits, - or _ (at most 60).";
        if (string.IsNullOrWhiteSpace(project.ProjectName) || project.ProjectName.Trim().Length > MaxNameLength) return $"Give the project a name (at most {MaxNameLength} characters).";
        if (project.Folder.Length > 0 && ProtectedPlanSharing.ValidateFolder(project.Folder) is { } folder) return folder;
        if (project.Sources.Count > MaxSources) return $"At most {MaxSources} sources.";
        if (project.Sources.Count(s => s.Kind == ProjectSourceKind.Project) > 1) return "A project has one project source; add the others as components.";
        foreach (var source in project.Sources)
        {
            if (string.IsNullOrWhiteSpace(source.Name) || source.Name.Trim().Length > MaxNameLength) return $"Every source needs a name (at most {MaxNameLength} characters).";
            if (source.ZipFile.Length > 0 && FileNameProblem(source.ZipFile) is { } problem) return $"{source.Name}: {problem}";
        }
        var duplicate = project.Sources.GroupBy(s => s.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        return duplicate is null ? null : $"Two sources are named «{duplicate.Key}».";
    }

    /// <summary>Why <paramref name="fileName"/> is not a plain ZIP file name (null when it is).</summary>
    public static string? FileNameProblem(string fileName)
    {
        if (fileName.Length is 0 or > 200) return "Give the ZIP file name (at most 200 characters).";
        if (fileName != Path.GetFileName(fileName) || fileName.Contains('/') || fileName.Contains('\\') || fileName is "." or ".."
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return "Give only the file name, not a path.";
        return fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? null : "The file must be a .zip file.";
    }

    /// <summary>
    /// 2026-12-09 (one seeding rule: a delete stays deleted until you ask for it back): the seeded sources of <paramref name="key"/> that were
    /// removed are added again, as shipped (the seeded project itself when it was removed). Existing sources are never changed. Returns the names
    /// added, or null when BirkNext has no seed with this key.
    /// </summary>
    /// <summary>2026-12-09 (shared seed engine): each seed with how many of its sources are missing and how many differ from BirkNext's values.</summary>
    public IReadOnlyList<(ProjectSourcesDefinition Seed, int Missing, int Edited)> SeedSets() => [.. _seeds.Select(seed =>
    {
        var project = Find(seed.Key);
        if (project is null) return (seed, seed.Sources.Count, 0);
        var missing = seed.Sources.Count(o => !project.Sources.Any(s => string.Equals(s.Name, o.Name, StringComparison.OrdinalIgnoreCase)));
        var edited = seed.Sources.Count(o => project.Sources.FirstOrDefault(s => string.Equals(s.Name, o.Name, StringComparison.OrdinalIgnoreCase)) is { } s
            && (s.ZipFile != o.ZipFile || s.Kind != o.Kind || s.SpecFormat != o.SpecFormat || !s.Roles.SequenceEqual(o.Roles)))
            + (string.Equals(project.Folder, seed.Folder, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
        return (seed, missing, edited);
    })];

    public IReadOnlyList<string>? RestoreSeed(string key)
    {
        var seed = _seeds.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
        if (seed is null) return null;
        lock (_gate)
        {
            var stored = Load();
            var project = stored.Projects.FirstOrDefault(p => string.Equals(p.Key, seed.Key, StringComparison.OrdinalIgnoreCase));
            var before = project?.Sources.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            if (project is null) stored.Seeded.RemoveAll(e => string.Equals(e, seed.Key, StringComparison.OrdinalIgnoreCase));
            stored.Seeded.RemoveAll(e => seed.Sources.Any(s => string.Equals(e, SeedEntry(seed, s), StringComparison.OrdinalIgnoreCase)));
            ApplySeeds(stored);
            Write(stored);
            var after = stored.Projects.First(p => string.Equals(p.Key, seed.Key, StringComparison.OrdinalIgnoreCase));
            return [.. after.Sources.Select(s => s.Name).Where(n => !before.Contains(n))];
        }
    }

    /// <summary>2026-12-09: «Reset to default» — the project's folder and its seeded sources get BirkNext's values again (removed ones come back);
    /// sources the user added (no seeded source has their name or ZIP file) are kept, after the seeded ones. False when BirkNext has no such seed.</summary>
    public bool ResetSeed(string key)
    {
        var seed = _seeds.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
        if (seed is null) return false;
        lock (_gate)
        {
            var stored = Load();
            var index = stored.Projects.FindIndex(p => string.Equals(p.Key, seed.Key, StringComparison.OrdinalIgnoreCase));
            var added = index < 0 ? [] : stored.Projects[index].Sources.Where(s => !seed.Sources.Any(o =>
                string.Equals(o.Name, s.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(o.ZipFile, s.ZipFile, StringComparison.OrdinalIgnoreCase))).ToList();
            var reset = seed with { Sources = [.. seed.Sources, .. added] };
            if (index >= 0) stored.Projects[index] = reset; else stored.Projects.Add(reset);
            stored.Seeded.RemoveAll(e => string.Equals(e, seed.Key, StringComparison.OrdinalIgnoreCase) || e.StartsWith(seed.Key + "/", StringComparison.OrdinalIgnoreCase));
            stored.Seeded.Add(seed.Key);
            stored.Seeded.AddRange(seed.Sources.Select(s => SeedEntry(seed, s)));
            Write(stored);
            return true;
        }
    }

    /// <summary>Saves one project's sources (replacing the stored one with the same key). Returns the problem when refused.</summary>
    public string? Save(ProjectSourcesDefinition project)
    {
        project = Normalize(project);
        if (Validate(project) is { } problem) return problem;
        lock (_gate)
        {
            var stored = Load();
            ApplySeeds(stored);
            var index = stored.Projects.FindIndex(p => string.Equals(p.Key, project.Key, StringComparison.OrdinalIgnoreCase));
            var previous = index >= 0 ? stored.Projects[index] : null;
            project = project with { SeededFrom = previous?.SeededFrom ?? project.SeededFrom };
            if (index >= 0) stored.Projects[index] = project; else stored.Projects.Add(project);
            Write(stored);
            return null;
        }
    }

    /// <summary>Opens <paramref name="fileName"/> in the project's folder for reading, or says why not. Only a plain .zip file name in the folder.</summary>
    public (FileStream? Stream, string? Problem) Open(string key, string fileName, long maxBytes)
    {
        if (Find(key) is not { } project) return (null, "The project is not set up in Project Sources.");
        if (FileNameProblem(fileName) is { } name) return (null, name);
        if (project.Folder.Length == 0 || ProtectedPlanSharing.ValidateFolder(project.Folder) is not null) return (null, "The project has no usable folder.");
        try
        {
            if (!Directory.Exists(project.Folder)) return (null, $"{fileName} was not found in {project.Folder}.");
            // The plain name is matched against the folder's ZIP files (subfolders included), so no path from the caller is ever used.
            var file = ZipFiles(project.Folder).FirstOrDefault(f => string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase));
            if (file is null) return (null, $"{fileName} was not found in {project.Folder} or its subfolders.");
            if (file.Length > maxBytes) return (null, $"{fileName} is larger than {maxBytes / (1024 * 1024)} MB, the import limit.");
            return (new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (null, $"{fileName} could not be read: {e.Message}");
        }
    }

    private static ProjectSourcesDefinition Normalize(ProjectSourcesDefinition p) => p with
    {
        Key = p.Key.Trim(), ProjectName = p.ProjectName.Trim(), Folder = p.Folder.Trim() is { Length: > 0 } f ? Path.TrimEndingDirectorySeparator(f) : "",
        Sources = [.. p.Sources.Select(s => s with { Name = s.Name.Trim(), ZipFile = s.ZipFile.Trim(), Roles = [.. s.Roles.Where(r => r.Length > 0).Distinct()],
            Description = string.IsNullOrWhiteSpace(s.Description) ? null : s.Description.Trim() })],
    };

    private bool ApplySeeds(Stored stored)
    {
        var changed = false;
        foreach (var seed in _seeds)
        {
            var project = stored.Projects.FirstOrDefault(p => string.Equals(p.Key, seed.Key, StringComparison.OrdinalIgnoreCase));
            if (project is null)
            {
                if (stored.Seeded.Contains(seed.Key, StringComparer.OrdinalIgnoreCase)) continue;      // the user removed the seeded project
                stored.Projects.Add(seed);
                stored.Seeded.Add(seed.Key);
                stored.Seeded.AddRange(seed.Sources.Select(s => SeedEntry(seed, s)));
                changed = true;
                continue;
            }
            // A newer seed's sources: added once each; one the user removed or renamed is not added again.
            var missing = seed.Sources.Where(s => !stored.Seeded.Contains(SeedEntry(seed, s), StringComparer.OrdinalIgnoreCase)).ToList();
            if (missing.Count == 0) continue;
            var index = stored.Projects.IndexOf(project);
            var add = missing.Where(s => !project.Sources.Any(o => string.Equals(o.Name, s.Name, StringComparison.OrdinalIgnoreCase))
                && !(s.Kind == ProjectSourceKind.Project && project.Sources.Any(o => o.Kind == ProjectSourceKind.Project))).ToList();
            stored.Projects[index] = project with { Sources = [.. project.Sources, .. add] };
            stored.Seeded.AddRange(missing.Select(s => SeedEntry(seed, s)));
            changed = true;
        }
        return changed;
    }

    private static string SeedEntry(ProjectSourcesDefinition seed, ProjectSourceDefinition source) => $"{seed.Key}/{source.ZipFile}";

    private Stored Load()
    {
        if (!File.Exists(_path)) return new();
        try { return JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path), Json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private void Write(Stored stored)
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(stored, Json));
        File.Move(temp, _path, true);
    }
}
