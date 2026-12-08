using System.IO.Compression;
using Path = System.IO.Path;
using System.Text.RegularExpressions;
using BirkNext.Dependencies;

namespace BirkNext.Api.Services.DependencyReview;

/// <summary>
/// 2026-12-08 (user: «how it's used in code … simple non tech language»): where each NuGet package is used, read at import from the archive's C#
/// files — a file uses a package when it has a <c>using</c> of the package's namespace (the package ID, or a namespace below it). Counted per
/// project that references the package, with how many of those files are app startup (Program.cs, Startup.cs) or web endpoints (controllers,
/// endpoint files). Bounded; nothing is built or fetched. A package used without its own namespace (set up by another package, build-time only)
/// shows no use — said as «no direct use found», never «unused».
/// </summary>
public static partial class PackageCodeUseExtractor
{
    public const int MaxFiles = 6000;
    public const long MaxChars = 30_000_000;

    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:\w+\s*=\s*)?(?<ns>[A-Za-z_][\w.]*)\s*;", RegexOptions.Multiline)]
    private static partial Regex Using();

    public static List<PackageCodeUse> From(byte[] archive, IReadOnlyList<DeclaredDependency> dependencies)
    {
        var nuget = dependencies.Where(d => d.Manager == "nuget" && d.DepType is not "sdk" and not "tool").ToList();
        if (nuget.Count == 0) return [];
        try
        {
            using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
            var entries = zip.Entries.Where(e => e.Length > 0).Select(e => (Path: e.FullName.Replace('\\', '/').TrimStart('/'), Entry: e)).Where(e => e.Path.Length > 0).ToList();
            var tops = entries.Select(e => e.Path.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
            if (tops.Count == 1 && entries.All(e => e.Path.Contains('/'))) entries = [.. entries.Select(e => (e.Path[(tops[0].Length + 1)..], e.Entry))];
            var projects = entries.Where(e => e.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(e => e.Path).ToList();
            var projectDirs = projects.GroupBy(Dir, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            // package → the projects that reference it
            var byProject = nuget.SelectMany(d => d.ReferencedBy.Append(d.OwnerFile).Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(p => (Project: p, d.PackageName)))
                .Distinct().GroupBy(x => x.Project, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(x => x.PackageName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase);
            var counts = new Dictionary<(string Package, string Project), (int Files, int Startup, int Endpoints)>();
            long chars = 0;
            var read = 0;
            foreach (var (path, entry) in entries.Where(e => e.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !Generated(e.Path)).OrderBy(e => e.Path, StringComparer.Ordinal))
            {
                if (++read > MaxFiles) break;
                var project = projectDirs.Where(p => p.Key.Length == 0 || path.StartsWith(p.Key + "/", StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.Key.Length).Select(p => p.Value).FirstOrDefault();
                if (project is null || !byProject.TryGetValue(project, out var packages)) continue;
                using var reader = new StreamReader(entry.Open());
                var text = reader.ReadToEnd();
                chars += text.Length;
                if (chars > MaxChars) break;
                var namespaces = Using().Matches(text).Select(m => m.Groups["ns"].Value).ToHashSet(StringComparer.Ordinal);
                if (namespaces.Count == 0) continue;
                var name = Path.GetFileName(path);
                var startup = name is "Program.cs" or "Startup.cs" || name.EndsWith("ServiceCollectionExtensions.cs", StringComparison.Ordinal);
                var endpoint = name.EndsWith("Controller.cs", StringComparison.Ordinal) || name.EndsWith("Endpoints.cs", StringComparison.Ordinal) || name.EndsWith("Endpoint.cs", StringComparison.Ordinal);
                foreach (var package in packages.Where(p => namespaces.Any(n => n.Equals(p, StringComparison.OrdinalIgnoreCase) || n.StartsWith(p + ".", StringComparison.OrdinalIgnoreCase))))
                {
                    var key = (package, project);
                    var c = counts.GetValueOrDefault(key);
                    counts[key] = (c.Files + 1, c.Startup + (startup ? 1 : 0), c.Endpoints + (endpoint ? 1 : 0));
                }
            }
            return [.. byProject.SelectMany(p => p.Value.Select(package => (Project: p.Key, Package: package)))
                .Select(x => counts.TryGetValue((x.Package, x.Project), out var c)
                    ? new PackageCodeUse(x.Package, x.Project, c.Files, c.Startup, c.Endpoints, IsTest(x.Project))
                    : new PackageCodeUse(x.Package, x.Project, 0, 0, 0, IsTest(x.Project)))
                .OrderBy(u => u.PackageId, StringComparer.OrdinalIgnoreCase).ThenBy(u => u.Project, StringComparer.OrdinalIgnoreCase)];
        }
        catch (InvalidDataException) { return []; }
    }

    private static bool IsTest(string project) => Regex.IsMatch(Path.GetFileNameWithoutExtension(project), @"(^|[.\-_])(Tests?|UnitTests|IntegrationTests|Specs)$", RegexOptions.IgnoreCase);

    private static string Dir(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

    private static bool Generated(string path)
    {
        var p = "/" + path.ToLowerInvariant();
        return p.Contains("/obj/") || p.Contains("/bin/") || p.EndsWith(".g.cs") || p.EndsWith(".designer.cs");
    }
}
