using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BirkNext.Dependencies;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.DependencyReview;

/// <summary>
/// 2026-12-14 (test-lead audit of an M2LB story): the supply-chain evidence Dependency Review did not read — build settings that hide problems
/// (NoWarn, WarningsNotAsErrors, TreatWarningsAsErrors, NuGetAudit*), vulnerability ignore files, direct references that only raise an indirect
/// version, version differences inside one source and the coverage of indirect (lock-file) packages. Offline and read-only: nothing is built,
/// restored or fetched, MSBuild conditions are not evaluated, and «not read» is always said as such (never «none»).
/// </summary>
public static partial class SupplyChainEvidence
{
    // ── Which archive files are read ────────────────────────────────────────────────────────────────────────────────────────

    private static readonly string[] IgnoreFileNames = [".vulnerable-packages-ignore", ".nuget-audit-ignore", ".trivyignore", ".snyk", "osv-scanner.toml"];

    /// <summary>Files read only for these checks (manifests and Directory.Build.props are already read by the inventory).</summary>
    public static bool IsSupplyChainFile(string path)
    {
        var name = Path.GetFileName(path.Replace('\\', '/'));
        return name.Equals("Directory.Build.targets", StringComparison.OrdinalIgnoreCase) || IgnoreFileNames.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The snapshot evidence: projects, build settings with their findings, ignore files, and override references (code use optional).</summary>
    public static SourceSupplyChainEvidence From(IReadOnlyList<RepositoryFile> files, IReadOnlyList<DeclaredDependency> dependencies, IReadOnlyList<PackageCodeUse>? codeUse = null)
    {
        var projects = files.Where(f => f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(f => f.Path).Order(StringComparer.Ordinal).ToList();
        var (settings, suppress) = BuildSettings(files);
        var ignore = IgnoreFiles(files);
        if (suppress.Count > 0)
        {
            var bySource = suppress.GroupBy(s => s.File, StringComparer.Ordinal).Select(g => new VulnerabilityIgnoreFile(g.Key, "NuGetAuditSuppress (MSBuild)", g.Count()));
            ignore = new VulnerabilityIgnoreReport([.. ignore.Files, .. bySource], [.. ignore.Entries, .. suppress]);
        }
        return new SourceSupplyChainEvidence
        {
            Projects = projects, BuildSettings = settings, BuildSettingFindings = Findings(settings), IgnoreFiles = ignore,
            Overrides = Overrides(files, dependencies, codeUse),
        };
    }

    // ── Gap 1: version differences inside one source ────────────────────────────────────────────────────────────────────────

    private static readonly HashSet<string> Containers = new(["src", "source", "sources", "test", "tests", "tools", "samples", "apps", "services", "libs", "packages", "modules"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The module a file belongs to: its first folder, skipping generic containers (src, tests …); «(root)» for a root file.</summary>
    public static string Module(string path)
    {
        var dirs = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1).ToList();
        if (dirs.Count == 0) return "(root)";
        return dirs.FirstOrDefault(d => !Containers.Contains(d)) ?? dirs[0];
    }

    private static bool Exact(DeclaredDependency d) =>
        !d.IsRange && d.CurrentValue is { Length: > 0 } v && !v.Contains("$(", StringComparison.Ordinal) && !v.Contains('*') && v.IndexOfAny(['[', '(', ',']) < 0;

    /// <summary>The same package (same manager) at two or more exact versions inside one source, grouped by module; newest version first.</summary>
    public static List<InSourceVersionDifference> InSourceVersions(string repository, IReadOnlyList<DeclaredDependency> dependencies)
    {
        var result = new List<InSourceVersionDifference>();
        foreach (var group in dependencies.Where(Exact).GroupBy(d => (d.Manager, Name: d.PackageName.ToLowerInvariant())).OrderBy(g => g.Key.Name, StringComparer.Ordinal))
        {
            var uses = group.SelectMany(d => (d.ReferencedBy.Count > 0 ? d.ReferencedBy : [d.OwnerFile]).Select(p => (Version: d.CurrentValue!.Trim(), Project: p)))
                .Distinct().ToList();
            var versions = uses.GroupBy(u => u.Version, StringComparer.OrdinalIgnoreCase).ToList();
            if (versions.Count < 2) continue;
            result.Add(new InSourceVersionDifference(repository, group.Key.Manager, group.First().PackageName,
                [.. versions.OrderByDescending(v => v.Key, VersionComparer.Instance).Select(v => new InSourceVersionUse(v.Key, v.Select(x => x.Project).Distinct().Count(),
                    [.. v.GroupBy(x => Module(x.Project), StringComparer.Ordinal).OrderByDescending(m => m.Count()).ThenBy(m => m.Key, StringComparer.Ordinal)
                        .Select(m => new InSourceModuleUse(m.Key, [.. m.Select(x => x.Project).Distinct().Order(StringComparer.Ordinal)]))]))]));
        }
        return result;
    }

    /// <summary>Numeric version order (6.10.0 &gt; 6.9.0); a pre-release is below its release; unparseable parts compare as text.</summary>
    public sealed class VersionComparer : IComparer<string>
    {
        public static readonly VersionComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (x == y) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            var (xc, xp) = Split(x);
            var (yc, yp) = Split(y);
            var xs = xc.Split('.');
            var ys = yc.Split('.');
            for (var i = 0; i < Math.Max(xs.Length, ys.Length); i++)
            {
                var a = i < xs.Length ? xs[i] : "0";
                var b = i < ys.Length ? ys[i] : "0";
                var c = long.TryParse(a, out var na) && long.TryParse(b, out var nb) ? na.CompareTo(nb) : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
            }
            if (xp is null && yp is null) return 0;
            if (xp is null) return 1;
            if (yp is null) return -1;
            return string.Compare(xp, yp, StringComparison.OrdinalIgnoreCase);
        }

        private static (string Core, string? Pre) Split(string v)
        {
            var t = v.Trim().Split('+')[0];
            var dash = t.IndexOf('-');
            return dash < 0 ? (t, null) : (t[..dash], t[(dash + 1)..]);
        }
    }

    // ── Gap 2: indirect packages, private packages, overrides ───────────────────────────────────────────────────────────────

    private static string Dir(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

    /// <summary>Lock-file coverage: Checked when every project has a committed packages.lock.json, Partial when some do, NotChecked when none,
    /// NotKnown when the snapshot was analysed before lock files were read.</summary>
    public static IndirectPackageCoverage Coverage(SourceDependencyEvidence evidence)
    {
        var projects = evidence.SupplyChain?.Projects is { Count: > 0 } p ? p
            : [.. evidence.Managers.Where(m => m.Manager == "nuget").SelectMany(m => m.Files).Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal)];
        var indirect = evidence.ResolvedPackages.Where(r => r.Transitive).Select(r => (r.PackageId.ToLowerInvariant(), r.Resolved)).Distinct().Count();
        if (evidence.LockFiles is null) return new(IndirectCheckState.NotKnown, [], 0, projects.Count, 0);
        if (evidence.LockFiles.Count == 0) return new(IndirectCheckState.NotChecked, [], 0, projects.Count, 0);
        var lockDirs = evidence.LockFiles.Select(Dir).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var covered = projects.Count(p => lockDirs.Contains(Dir(p)));
        var state = projects.Count == 0 || covered == projects.Count ? IndirectCheckState.Checked : covered == 0 ? IndirectCheckState.NotChecked : IndirectCheckState.Partial;
        return new(state, [.. evidence.LockFiles], covered, projects.Count, indirect);
    }

    private static readonly string[] DefaultPrivateFamilies = ["Buf", "Bufdir"];

    private static string Family(string name) => name.Split('.')[0];

    /// <summary>An own package family: the source's own name family (M2LB.* in M2LB), a family the reviewed sources publish, or Buf / Bufdir.
    /// Such names are never looked up publicly (the existing rule), so their own dependencies are only seen through lock files.</summary>
    public static bool IsPrivate(string packageName, string repository, IEnumerable<string> publishedPackageIds) =>
        Family(packageName).Equals(Family(repository), StringComparison.OrdinalIgnoreCase)
        || DefaultPrivateFamilies.Contains(Family(packageName), StringComparer.OrdinalIgnoreCase)
        || publishedPackageIds.Any(p => Family(p).Equals(Family(packageName), StringComparison.OrdinalIgnoreCase));

    public static List<IndirectPackage> Indirect(string repository, SourceDependencyEvidence evidence) =>
        [.. evidence.ResolvedPackages.Where(r => r.Transitive).GroupBy(r => (Id: r.PackageId.ToLowerInvariant(), r.Resolved))
            .Select(g => new IndirectPackage(g.First().PackageId, g.Key.Resolved, [.. g.Select(r => r.LockFile).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                IsPrivate(g.First().PackageId, repository, evidence.PublishedPackages.Select(p => p.PackageId))))
            .OrderBy(p => p.PackageId, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Version, VersionComparer.Instance)];

    /// <summary>Declared own-family packages this source does not build itself, and whether every project using them has a lock file.</summary>
    public static List<PrivatePackageNote> PrivatePackages(string repository, SourceDependencyEvidence evidence)
    {
        var published = evidence.PublishedPackages.Select(p => p.PackageId).ToList();
        var lockDirs = (evidence.LockFiles ?? []).Select(Dir).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. evidence.Dependencies.Where(d => d.Manager == "nuget" && d.DepType is not "sdk" and not "tool" && IsPrivate(d.PackageName, repository, published)
                && !published.Contains(d.PackageName, StringComparer.OrdinalIgnoreCase))
            .GroupBy(d => d.PackageName, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PrivatePackageNote(g.First().PackageName, evidence.LockFiles is { Count: > 0 }
                && g.SelectMany(d => d.ReferencedBy.Count > 0 ? d.ReferencedBy : [d.OwnerFile]).Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).All(p => lockDirs.Contains(Dir(p)))))];
    }

    /// <summary>Packages often referenced directly only to raise the version another package brings in, with the packages that bring them in.</summary>
    private static readonly (string Package, string[] BroughtInBy)[] KnownIndirect =
    [
        ("Microsoft.Bcl.Cryptography", ["Aspire.Hosting.*", "Azure.Identity", "Microsoft.Data.SqlClient", "System.Security.Cryptography.Pkcs", "Microsoft.Identity.*"]),
        ("System.Security.Cryptography.Xml", ["Microsoft.AspNetCore.*", "Microsoft.IdentityModel.*", "Sustainsys.*"]),
        ("System.Security.Cryptography.Pkcs", ["Microsoft.Data.SqlClient", "Azure.Identity", "System.Security.Cryptography.Xml"]),
        ("Microsoft.CodeAnalysis.Common", ["WireMock.Net*", "Microsoft.CodeAnalysis.*", "Microsoft.EntityFrameworkCore.Design"]),
        ("Microsoft.CodeAnalysis.CSharp", ["WireMock.Net*", "Microsoft.EntityFrameworkCore.Design"]),
        ("System.Text.Json", ["Microsoft.Extensions.*", "Azure.*", "Microsoft.AspNetCore.*"]),
        ("System.Formats.Asn1", ["Azure.*", "System.Security.Cryptography.*", "Microsoft.Data.SqlClient"]),
        ("System.IdentityModel.Tokens.Jwt", ["Microsoft.Identity.*", "Microsoft.AspNetCore.Authentication.*"]),
        ("Microsoft.IdentityModel.JsonWebTokens", ["Microsoft.Identity.*", "Microsoft.AspNetCore.Authentication.*"]),
        ("Microsoft.Data.SqlClient", ["Microsoft.EntityFrameworkCore.SqlServer", "Aspire.*"]),
        ("Azure.Identity", ["Microsoft.Data.SqlClient", "Aspire.*", "Azure.Extensions.*"]),
        ("System.Net.Http", ["*"]),
        ("System.Text.RegularExpressions", ["*"]),
        ("System.Private.Uri", ["*"]),
    ];

    [GeneratedRegex(@"transitive|indirect|overrid|\bpin(?:s|ned)?\b|raise|lift|bump|GHSA-|CVE-\d|vulnerab|advisor|security fix|NU190\d", RegexOptions.IgnoreCase)]
    private static partial Regex OverrideComment();

    [GeneratedRegex(@"<!--(.*?)-->", RegexOptions.Singleline)]
    private static partial Regex XmlComment();

    private static bool Glob(string pattern, string name) => RenovatePolicyEvaluator.Glob(pattern).IsMatch(name);

    /// <summary>
    /// Direct references whose purpose seems to be to raise an indirect version. «Override of an indirect version» when a comment next to the
    /// reference says so, or another referenced package brings it in (lock file or a known dependency) and the code does not use it directly;
    /// «Direct reference (may override an indirect version)» when that is only likely (used directly, code use not known, or a runtime package
    /// the code does not use). Neutral: an override is a normal way to take a fix.
    /// </summary>
    public static List<OverrideReference> Overrides(IReadOnlyList<RepositoryFile> files, IReadOnlyList<DeclaredDependency> dependencies, IReadOnlyList<PackageCodeUse>? codeUse)
    {
        var byPath = files.GroupBy(f => f.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Content, StringComparer.Ordinal);
        var lockParents = LockParents(files);
        var nuget = dependencies.Where(d => d.Manager == "nuget" && d.DepType is not "sdk" and not "tool").ToList();
        var result = new List<OverrideReference>();
        foreach (var dep in nuget)
        {
            var projects = (dep.ReferencedBy.Count > 0 ? dep.ReferencedBy : [dep.OwnerFile]).Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();
            var siblings = nuget.Where(o => !ReferenceEquals(o, dep) && (o.ReferencedBy.Count > 0 ? o.ReferencedBy : [o.OwnerFile]).Intersect(projects, StringComparer.Ordinal).Any())
                .Select(o => o.PackageName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var uses = codeUse?.Where(u => u.PackageId.Equals(dep.PackageName, StringComparison.OrdinalIgnoreCase) && projects.Contains(u.Project, StringComparer.OrdinalIgnoreCase)).ToList();
            bool? usedDirectly = uses is null || uses.Count == 0 ? null : uses.Any(u => u.Files > 0);

            if (byPath.TryGetValue(dep.OwnerFile, out var content) && CommentAbove(content, dep.Line) is { } comment && OverrideComment().IsMatch(comment))
            {
                result.Add(new(dep.PackageName, dep.CurrentValue, dep.OwnerFile, dep.Line, DirectReferenceRole.OverrideOfIndirect, $"A comment next to the reference says so: «{Clip(comment)}»"));
                continue;
            }
            var parent = projects.SelectMany(p => lockParents.TryGetValue((Dir(p), dep.PackageName.ToLowerInvariant()), out var ps) ? ps : []).FirstOrDefault(p => siblings.Contains(p, StringComparer.OrdinalIgnoreCase))
                ?? projects.SelectMany(p => lockParents.TryGetValue((Dir(p), dep.PackageName.ToLowerInvariant()), out var ps) ? ps : []).FirstOrDefault();
            var how = parent is not null ? $"{parent} also brings it in (lock file)" : null;
            if (how is null && KnownIndirect.FirstOrDefault(k => k.Package.Equals(dep.PackageName, StringComparison.OrdinalIgnoreCase)) is { Package: not null } known
                && siblings.FirstOrDefault(s => known.BroughtInBy.Any(b => b != "*" && Glob(b, s))) is { } knownParent)
                how = $"a known dependency of {knownParent}, which the same project references";
            if (how is not null)
            {
                result.Add(usedDirectly == false
                    ? new(dep.PackageName, dep.CurrentValue, dep.OwnerFile, dep.Line, DirectReferenceRole.OverrideOfIndirect, $"{Cap(how)}, and the code does not use it directly.")
                    : new(dep.PackageName, dep.CurrentValue, dep.OwnerFile, dep.Line, DirectReferenceRole.MayOverrideIndirect,
                        $"{Cap(how)}; {(usedDirectly == true ? "the code also uses it directly" : "whether the code uses it directly is not known")}."));
                continue;
            }
            if (usedDirectly == false && KnownIndirect.Any(k => k.Package.Equals(dep.PackageName, StringComparison.OrdinalIgnoreCase)))
                result.Add(new(dep.PackageName, dep.CurrentValue, dep.OwnerFile, dep.Line, DirectReferenceRole.MayOverrideIndirect,
                    "The code does not use it directly, and it is a package often referenced only to raise the version another package brings in."));
        }
        return [.. result.OrderBy(r => r.PackageName, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.File, StringComparer.Ordinal)];
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Clip(string s)
    {
        var t = Regex.Replace(s, @"\s+", " ").Trim();
        return t.Length > 160 ? t[..160] + "…" : t;
    }

    /// <summary>The XML comment on the reference's own line or ending at most three lines above it (nothing but blank or other reference lines
    /// between).</summary>
    internal static string? CommentAbove(string content, int line)
    {
        if (line <= 0) return null;
        var lines = content.Replace("\r\n", "\n").Split('\n');
        if (line > lines.Length) return null;
        var same = XmlComment().Match(lines[line - 1]);
        if (same.Success) return same.Groups[1].Value;
        var end = -1;
        for (var i = line - 2; i >= Math.Max(0, line - 4); i--)
        {
            if (lines[i].Contains("-->", StringComparison.Ordinal)) { end = i; break; }
            if (lines[i].Trim().Length > 0 && !lines[i].Contains("<PackageReference", StringComparison.OrdinalIgnoreCase) && !lines[i].Contains("<PackageVersion", StringComparison.OrdinalIgnoreCase)) return null;
        }
        if (end < 0) return null;
        var start = end;
        while (start >= 0 && !lines[start].Contains("<!--", StringComparison.Ordinal)) start--;
        if (start < 0) return null;
        var text = string.Join('\n', lines[start..(end + 1)]);
        return XmlComment().Match(text) is { Success: true } m ? m.Groups[1].Value : null;
    }

    /// <summary>(project folder, package) → the packages in that folder's packages.lock.json that depend on it.</summary>
    internal static Dictionary<(string Dir, string Package), List<string>> LockParents(IReadOnlyList<RepositoryFile> files)
    {
        var result = new Dictionary<(string, string), List<string>>();
        foreach (var file in files.Where(f => SourceDependencyEvidenceExtractor.IsLockFile(f.Path)))
        {
            try
            {
                using var doc = JsonDocument.Parse(file.Content);
                if (!doc.RootElement.TryGetProperty("dependencies", out var frameworks) || frameworks.ValueKind != JsonValueKind.Object) continue;
                foreach (var framework in frameworks.EnumerateObject().Where(f => f.Value.ValueKind == JsonValueKind.Object))
                    foreach (var package in framework.Value.EnumerateObject())
                    {
                        if (!package.Value.TryGetProperty("dependencies", out var children) || children.ValueKind != JsonValueKind.Object) continue;
                        foreach (var child in children.EnumerateObject())
                        {
                            var key = (Dir(file.Path), child.Name.ToLowerInvariant());
                            if (!result.TryGetValue(key, out var parents)) result[key] = parents = [];
                            if (!parents.Contains(package.Name, StringComparer.OrdinalIgnoreCase)) parents.Add(package.Name);
                        }
                    }
            }
            catch (JsonException) { }
        }
        return result;
    }

    // ── Gap 3: build settings ───────────────────────────────────────────────────────────────────────────────────────────────

    private static XDocument? Xml(string content)
    {
        try { return XDocument.Parse(content, LoadOptions.SetLineInfo); }
        catch (System.Xml.XmlException) { return null; }
    }

    private static RepositoryFile? Nearest(IReadOnlyList<RepositoryFile> files, string name, string dir, string? above = null) =>
        files.Where(f => Path.GetFileName(f.Path).Equals(name, StringComparison.OrdinalIgnoreCase))
            .Where(f => { var d = Dir(f.Path); return (d.Length == 0 || dir == d || dir.StartsWith(d + "/", StringComparison.Ordinal)) && (above is null || d.Length < above.Length && (d.Length == 0 || above.StartsWith(d + "/", StringComparison.Ordinal))); })
            .OrderByDescending(f => f.Path.Length).FirstOrDefault();

    private static bool ImportsParent(string content) =>
        content.Contains("GetPathOfFileAbove", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(content, @"<Import\s+Project=""[^""]*\.\.[^""]*Directory\.Build\.(props|targets)""", RegexOptions.IgnoreCase);

    private static readonly Regex TestName = new(@"(^|[.\-_])(Tests?|UnitTests?|IntegrationTests?|Integration|Unit|Specs?|E2ETests?|ContractTests?|AcceptanceTests?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly string[] TestPackages = ["Microsoft.NET.Test.Sdk", "xunit", "xunit.v3", "NUnit", "MSTest.TestFramework", "MSTest", "Microsoft.Testing.Platform", "TUnit"];

    /// <summary>A test project: IsTestProject, a test framework reference, a test-like name or a tests folder.</summary>
    public static bool IsTestProject(string path, string content)
    {
        if (Regex.IsMatch(content, @"<IsTestProject>\s*true\s*</IsTestProject>", RegexOptions.IgnoreCase)) return true;
        if (TestPackages.Any(p => Regex.IsMatch(content, $@"<PackageReference\s+Include=""{Regex.Escape(p)}""", RegexOptions.IgnoreCase))) return true;
        if (TestName.IsMatch(Path.GetFileNameWithoutExtension(path))) return true;
        return path.Replace('\\', '/').Split('/').SkipLast(1).Any(s => s.Equals("tests", StringComparison.OrdinalIgnoreCase) || s.Equals("test", StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> Codes(string value) =>
        [.. value.Split([';', ',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim()).Where(c => c.Length > 0 && !c.StartsWith("$(", StringComparison.Ordinal))];

    private static bool? Bool(string value) => value.Trim().ToLowerInvariant() switch { "true" => true, "false" => false, _ => null };

    /// <summary>Per project: the settings after the nearest Directory.Build.props (and its parent when it imports it), Directory.Packages.props,
    /// the csproj and the nearest Directory.Build.targets — in MSBuild order, later files win. Also every NuGetAuditSuppress item.</summary>
    public static (List<ProjectBuildSettings> Settings, List<VulnerabilityIgnoreEntry> Suppress) BuildSettings(IReadOnlyList<RepositoryFile> files)
    {
        var settings = new List<ProjectBuildSettings>();
        var suppress = new Dictionary<(string, string), VulnerabilityIgnoreEntry>();
        foreach (var project in files.Where(f => f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            var dir = Dir(project.Path);
            var chain = new List<RepositoryFile>();
            if (Nearest(files, "Directory.Build.props", dir) is { } props)
            {
                if (ImportsParent(props.Content) && Nearest(files, "Directory.Build.props", dir, Dir(props.Path)) is { } parent) chain.Add(parent);
                chain.Add(props);
            }
            if (Nearest(files, "Directory.Packages.props", dir) is { } central) chain.Add(central);
            chain.Add(project);
            if (Nearest(files, "Directory.Build.targets", dir) is { } targets)
            {
                if (ImportsParent(targets.Content) && Nearest(files, "Directory.Build.targets", dir, Dir(targets.Path)) is { } parent) chain.Add(parent);
                chain.Add(targets);
            }

            var noWarn = new List<string>();
            var notAsErrors = new List<string>();
            bool? treat = null, audit = null;
            string? level = null, mode = null;
            var used = new List<string>();
            foreach (var file in chain)
            {
                if (Xml(file.Content) is not { } xml) continue;
                var touched = false;
                foreach (var e in xml.Descendants().Where(e => e.Parent?.Name.LocalName == "PropertyGroup"))
                {
                    var value = e.Value;
                    switch (e.Name.LocalName)
                    {
                        case "NoWarn": Merge(noWarn, value, "$(NoWarn)"); touched = true; break;
                        case "WarningsNotAsErrors": Merge(notAsErrors, value, "$(WarningsNotAsErrors)"); touched = true; break;
                        case "TreatWarningsAsErrors": treat = Bool(value) ?? treat; touched = true; break;
                        case "NuGetAudit": audit = Bool(value) ?? audit; touched = true; break;
                        case "NuGetAuditLevel": level = value.Trim(); touched = true; break;
                        case "NuGetAuditMode": mode = value.Trim(); touched = true; break;
                    }
                }
                foreach (var item in xml.Descendants().Where(e => e.Name.LocalName == "NuGetAuditSuppress"))
                {
                    var include = item.Attribute("Include")?.Value ?? item.Attribute("Update")?.Value;
                    if (string.IsNullOrWhiteSpace(include)) continue;
                    var id = include.TrimEnd('/').Split('/')[^1];
                    suppress.TryAdd((file.Path, id.ToUpperInvariant()), new VulnerabilityIgnoreEntry(file.Path, ((System.Xml.IXmlLineInfo)item).LineNumber, id, null, null, include, "NuGetAuditSuppress"));
                    touched = true;
                }
                if (touched) used.Add(file.Path);
            }
            settings.Add(new ProjectBuildSettings
            {
                Project = project.Path, Name = Path.GetFileNameWithoutExtension(project.Path), Module = Module(project.Path), TestProject = IsTestProject(project.Path, project.Content),
                NoWarn = noWarn, WarningsNotAsErrors = notAsErrors, TreatWarningsAsErrors = treat, NuGetAudit = audit, NuGetAuditLevel = level, NuGetAuditMode = mode,
                Files = [.. used.OrderBy(f => f == project.Path ? 0 : 1)],
            });
        }
        return (settings, [.. suppress.Values.OrderBy(s => s.File, StringComparer.Ordinal).ThenBy(s => s.Line)]);

        static void Merge(List<string> list, string value, string self)
        {
            if (!value.Contains(self, StringComparison.OrdinalIgnoreCase)) list.Clear();
            foreach (var code in Codes(value)) if (!list.Contains(code, StringComparer.OrdinalIgnoreCase)) list.Add(code);
        }
    }

    /// <summary>The settings worth saying. Suppressed or not-as-error NU190x and audit off / audit of direct packages only → Attention; other
    /// NuGet codes and a raised audit level → Info. Compiler and analyzer codes are listed with the project, not as findings.</summary>
    public static List<BuildSettingFinding> Findings(IReadOnlyList<ProjectBuildSettings> settings)
    {
        var result = new List<BuildSettingFinding>();
        foreach (var s in settings)
        {
            var file = s.Files.FirstOrDefault() ?? s.Project;
            foreach (var code in s.NoWarn.Where(c => c.StartsWith("NU", StringComparison.OrdinalIgnoreCase)))
                result.Add(new(s.Project, s.Name, s.TestProject, code.ToUpperInvariant(), "NoWarn", DependencySupplyChainText.IsAuditCode(code) ? BuildSettingConcern.Attention : BuildSettingConcern.Info,
                    DependencySupplyChainText.CodeMeaning(code) + (DependencySupplyChainText.IsAuditCode(code) ? " Suppressing it hides vulnerability evidence." : ""), file));
            foreach (var code in s.WarningsNotAsErrors.Where(c => c.StartsWith("NU", StringComparison.OrdinalIgnoreCase)))
                result.Add(new(s.Project, s.Name, s.TestProject, code.ToUpperInvariant(), "WarningsNotAsErrors", DependencySupplyChainText.IsAuditCode(code) ? BuildSettingConcern.Attention : BuildSettingConcern.Info,
                    DependencySupplyChainText.CodeMeaning(code) + (s.TreatWarningsAsErrors == true ? " It stays a warning although TreatWarningsAsErrors is on." : ""), file));
            if (s.NuGetAudit == false)
                result.Add(new(s.Project, s.Name, s.TestProject, "NuGetAudit", "NuGetAudit", BuildSettingConcern.Attention, DependencySupplyChainText.CodeMeaning("NuGetAudit"), file, "false"));
            if (s.NuGetAuditMode is { Length: > 0 } mode && mode.Equals("direct", StringComparison.OrdinalIgnoreCase))
                result.Add(new(s.Project, s.Name, s.TestProject, "NuGetAuditMode", "NuGetAuditMode", BuildSettingConcern.Attention,
                    DependencySupplyChainText.CodeMeaning("NuGetAuditMode") + " Indirect packages are not audited by restore.", file, mode));
            if (s.NuGetAuditLevel is { Length: > 0 } level && !level.Equals("low", StringComparison.OrdinalIgnoreCase))
                result.Add(new(s.Project, s.Name, s.TestProject, "NuGetAuditLevel", "NuGetAuditLevel", BuildSettingConcern.Info, DependencySupplyChainText.CodeMeaning("NuGetAuditLevel"), file, level));
        }
        return result;
    }

    // ── Gap 4: vulnerability ignore files ───────────────────────────────────────────────────────────────────────────────────

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex Date();

    private static string Kind(string name) => name.ToLowerInvariant() switch
    {
        ".vulnerable-packages-ignore" => "Vulnerable-packages ignore file",
        ".nuget-audit-ignore" => "NuGet audit ignore file",
        ".trivyignore" => "Trivy ignore file",
        ".snyk" => "Snyk policy",
        "osv-scanner.toml" => "OSV-Scanner configuration",
        _ => "Ignore file",
    };

    /// <summary>Every ignore file in source and its active (non-comment) entries.</summary>
    public static VulnerabilityIgnoreReport IgnoreFiles(IReadOnlyList<RepositoryFile> files)
    {
        var found = new List<VulnerabilityIgnoreFile>();
        var entries = new List<VulnerabilityIgnoreEntry>();
        foreach (var file in files.Where(f => IgnoreFileNames.Contains(Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase)).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file.Path).ToLowerInvariant();
            var kind = Kind(name);
            var own = name switch
            {
                ".snyk" => Snyk(file, kind),
                "osv-scanner.toml" => Osv(file, kind),
                _ => LineList(file, kind, name == ".trivyignore"),
            };
            found.Add(new VulnerabilityIgnoreFile(file.Path, kind, own.Count));
            entries.AddRange(own);
        }
        return new VulnerabilityIgnoreReport(found, entries);
    }

    /// <summary>«&lt;id&gt; [package] [YYYY-MM-DD] [why]» per line; # starts a comment. Trivy: «CVE-… exp:YYYY-MM-DD».</summary>
    private static List<VulnerabilityIgnoreEntry> LineList(RepositoryFile file, string kind, bool trivy)
    {
        var result = new List<VulnerabilityIgnoreEntry>();
        var lines = file.Content.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) continue;
            string? package = null, until = null;
            var rest = new List<string>();
            foreach (var t in tokens.Skip(1))
            {
                if (until is null && Date().IsMatch(t)) until = t;
                else if (trivy && t.StartsWith("exp:", StringComparison.OrdinalIgnoreCase)) until = t[4..];
                else if (package is null && until is null && !trivy) package = t;
                else rest.Add(t);
            }
            result.Add(new VulnerabilityIgnoreEntry(file.Path, i + 1, tokens[0], package, until, rest.Count > 0 ? string.Join(' ', rest) : null, kind));
        }
        return result;
    }

    /// <summary>Snyk: the keys under «ignore:» (one per vulnerability id), with «expires:» when given.</summary>
    private static List<VulnerabilityIgnoreEntry> Snyk(RepositoryFile file, string kind)
    {
        var result = new List<VulnerabilityIgnoreEntry>();
        var lines = file.Content.Replace("\r\n", "\n").Split('\n');
        var inIgnore = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Split('#')[0].TrimEnd();
            if (line.Length == 0) continue;
            var indent = line.Length - line.TrimStart().Length;
            if (indent == 0) { inIgnore = line.StartsWith("ignore:", StringComparison.Ordinal); continue; }
            if (!inIgnore) continue;
            var trimmed = line.Trim();
            if (indent <= 2 && trimmed.EndsWith(':') && !trimmed.StartsWith('-'))
                result.Add(new VulnerabilityIgnoreEntry(file.Path, i + 1, trimmed.TrimEnd(':').Trim('\'', '"'), null, null, null, kind));
            else if (trimmed.TrimStart('-', ' ').StartsWith("expires:", StringComparison.Ordinal) && result.Count > 0 && result[^1].Until is null)
                result[^1] = result[^1] with { Until = trimmed.TrimStart('-', ' ')["expires:".Length..].Trim().Trim('\'', '"') };
            else if (trimmed.TrimStart('-', ' ').StartsWith("reason:", StringComparison.Ordinal) && result.Count > 0 && result[^1].Reason is null)
                result[^1] = result[^1] with { Reason = trimmed.TrimStart('-', ' ')["reason:".Length..].Trim().Trim('\'', '"') };
        }
        return result;
    }

    /// <summary>OSV-Scanner: each [[IgnoredVulns]] id, with ignoreUntil and reason.</summary>
    private static List<VulnerabilityIgnoreEntry> Osv(RepositoryFile file, string kind)
    {
        var result = new List<VulnerabilityIgnoreEntry>();
        var lines = file.Content.Replace("\r\n", "\n").Split('\n');
        var inBlock = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Split('#')[0].Trim();
            if (line.StartsWith('[')) { inBlock = line.Equals("[[IgnoredVulns]]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inBlock || line.Split('=', 2) is not [var key, var value]) continue;
            value = value.Trim().Trim('"', '\'');
            switch (key.Trim())
            {
                case "id": result.Add(new VulnerabilityIgnoreEntry(file.Path, i + 1, value, null, null, null, kind)); break;
                case "ignoreUntil" when result.Count > 0: result[^1] = result[^1] with { Until = value.Length >= 10 ? value[..10] : value }; break;
                case "reason" when result.Count > 0: result[^1] = result[^1] with { Reason = value }; break;
            }
        }
        return result;
    }

    /// <summary>The supply-chain fields of one repository review, from its snapshot evidence. Evidence a snapshot does not have stays null
    /// («not known»); in-source version differences come from the declarations and are always compared.</summary>
    public static RepositoryDependencyReview Apply(RepositoryDependencyReview review, SourceDependencyEvidence evidence)
    {
        var chain = evidence.SupplyChain;
        return review with
        {
            InSourceVersionDifferences = InSourceVersions(review.Repository, review.Dependencies),
            IndirectCoverage = Coverage(evidence),
            IndirectPackages = evidence.LockFiles is null ? null : Indirect(review.Repository, evidence),
            Overrides = chain?.Overrides,
            PrivatePackages = PrivatePackages(review.Repository, evidence),
            BuildSettings = chain?.BuildSettings,
            BuildSettingFindings = chain?.BuildSettingFindings,
            IgnoreFiles = chain is null ? null : WithRenovate(chain.IgnoreFiles, review),
        };
    }

    /// <summary>The source's ignore files plus what the parsed Renovate configuration ignores (ignoreDeps, vulnerabilityAlerts switched off).</summary>
    public static VulnerabilityIgnoreReport WithRenovate(VulnerabilityIgnoreReport report, RepositoryDependencyReview review)
    {
        var used = review.ConfigFiles.FirstOrDefault(f => f.Used)?.Path ?? "renovate.json";
        var entries = review.IgnoreDeps.Select(d => new VulnerabilityIgnoreEntry(used, 0, d, d, null, "Renovate does not update this package, security updates included", "Renovate ignoreDeps")).ToList();
        if (review.RepositorySettings.TryGetValue("vulnerabilityAlerts", out var alerts) && Regex.IsMatch(alerts, @"""enabled""\s*:\s*false", RegexOptions.IgnoreCase))
            entries.Add(new VulnerabilityIgnoreEntry(used, 0, "vulnerabilityAlerts off", null, null, "Renovate opens no security update PRs", "Renovate vulnerabilityAlerts"));
        if (entries.Count == 0) return report;
        return new VulnerabilityIgnoreReport([.. report.Files, new VulnerabilityIgnoreFile(used, "Renovate configuration", entries.Count)], [.. report.Entries, .. entries]);
    }
}
