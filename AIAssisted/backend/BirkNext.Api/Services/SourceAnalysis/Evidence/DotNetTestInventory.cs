using System.Text.RegularExpressions;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.SourceAnalysis.Evidence;

/// <summary>
/// CI/CD analyzer v5 (2026-12-14, test-lead audit of Pipeline Review: «which tests does each pipeline really run?»). Two static readings the
/// pipeline analyzer adds to its evidence:
/// - the .NET projects and solutions of the snapshot: which projects are test projects and why, their framework, whether they carry the TRX
///   report extension, which runner «dotnet test» uses for them (global.json, project properties) and the environment-variable opt-ins their
///   test code checks before running a test;
/// - what one .NET build/test command selects (<see cref="Parse"/>): targets, filter, result format, --no-build. The script text is never stored.
/// Nothing is resolved against a pipeline here: Pipeline Review does that from this evidence.
/// </summary>
internal static class DotNetTestInventory
{
    private static Regex R(string p) => new(p, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ProjectFile = R(@"\.(cs|fs|vb)proj$");
    private static readonly Regex SolutionFile = R(@"\.slnx?$");
    private static readonly Regex Package = R(@"<PackageReference\s+(?:Include|Update)\s*=\s*""([^""]+)""");
    private static readonly Regex EnvRead = R(@"GetEnvironmentVariable\(\s*""([A-Za-z_][A-Za-z0-9_]{1,80})""\s*\)(?:\s*(?:==|\.Equals\()\s*""([^""]{0,20})"")?");
    /// <summary>A skip construct near the variable read: Assert.SkipUnless/SkipWhen (xUnit v3), Skip.If/IfNot (Xunit.SkippableFact), Skip = …,
    /// Assert.Skip, Assume (NUnit), Assert.Inconclusive (MSTest).</summary>
    private static readonly Regex SkipNear = R(@"\bSkip(Unless|When|If|IfNot)?\b|\bSkip\s*=|Assert\.Skip|\bAssume\.|Assert\.Inconclusive|\bIgnore\(");

    /// <summary>Projects and solutions of the snapshot (names, paths and the facts above — no code is stored).</summary>
    public static (List<DotNetProjectInfo> Projects, List<DotNetSolutionInfo> Solutions) Read(SourceEvidenceContext context)
    {
        var byPath = context.Files.GroupBy(f => f.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var projectFiles = context.Files.Where(f => ProjectFile.IsMatch(f.Path)).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        var projectDirs = projectFiles.Select(f => f.Directory).ToList();
        var code = context.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.Path.EndsWith(".fs", StringComparison.OrdinalIgnoreCase)).ToList();
        var projects = new List<DotNetProjectInfo>();
        foreach (var file in projectFiles)
        {
            var text = file.Content;
            var name = System.IO.Path.GetFileNameWithoutExtension(file.Path);
            var ancestors = Ancestors(file.Directory).ToList();
            var props = ancestors.Select(d => byPath.GetValueOrDefault(d.Length == 0 ? "Directory.Build.props" : $"{d}/Directory.Build.props")).OfType<EvidenceFile>().ToList();
            var packages = Package.Matches(text).Select(m => m.Groups[1].Value).ToList();
            var inherited = props.SelectMany(p => Package.Matches(p.Content).Select(m => m.Groups[1].Value)).ToList();
            var all = packages.Concat(inherited).ToList();
            bool Has(string prefix) => all.Any(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            var sdk = Regex.Match(text, @"<Project\s+Sdk\s*=\s*""([^""/]+)", RegexOptions.IgnoreCase).Groups[1].Value;
            var testBasis = Regex.IsMatch(text, @"<IsTestProject>\s*true", RegexOptions.IgnoreCase) ? "IsTestProject"
                : sdk.StartsWith("MSTest.Sdk", StringComparison.OrdinalIgnoreCase) ? "MSTest.Sdk"
                : Has("Microsoft.NET.Test.Sdk") ? "Microsoft.NET.Test.Sdk"
                : all.FirstOrDefault(p => Regex.IsMatch(p, @"^(xunit(\.v3)?|NUnit|MSTest(\.TestFramework)?|TUnit)$", RegexOptions.IgnoreCase)) is { } framework ? framework
                : Regex.IsMatch(name, @"(^|[.\-])(Tests?|UnitTests|IntegrationTests|E2ETests|Specs)$", RegexOptions.IgnoreCase) ? $"name ends in .{name[(name.LastIndexOfAny(['.', '-']) + 1)..]}"
                : null;
            if (Regex.IsMatch(text, @"<IsTestProject>\s*false", RegexOptions.IgnoreCase)) testBasis = null;
            var isTest = testBasis is not null;
            var (runner, runnerBasis) = isTest ? Runner(text, props, ancestors, byPath) : (null, null);
            projects.Add(new DotNetProjectInfo
            {
                Path = SourceEvidenceRedaction.SafePath(file.Path), Name = SourceEvidenceRedaction.SafePath(name), IsTest = isTest, TestBasis = testBasis,
                Framework = !isTest ? null : Has("xunit.v3") ? "xUnit v3" : Has("xunit") ? "xUnit" : Has("NUnit") ? "NUnit" : Has("MSTest") || sdk.StartsWith("MSTest", StringComparison.OrdinalIgnoreCase) ? "MSTest" : Has("TUnit") ? "TUnit" : null,
                TrxReport = isTest && (Has("Microsoft.Testing.Extensions.TrxReport") || sdk.StartsWith("MSTest.Sdk", StringComparison.OrdinalIgnoreCase)),
                Runner = runner, RunnerBasis = runnerBasis,
                OptIns = isTest ? OptIns(code.Where(c => Owner(c.Path, projectDirs) == file.Directory)) : [],
            });
        }
        var solutions = context.Files.Where(f => SolutionFile.IsMatch(f.Path)).OrderBy(f => f.Path, StringComparer.Ordinal)
            .Select(f => new DotNetSolutionInfo(SourceEvidenceRedaction.SafePath(f.Path), SolutionProjects(f).Select(SourceEvidenceRedaction.SafePath).Distinct(StringComparer.Ordinal).ToList()))
            .ToList();
        return (projects, solutions);
    }

    /// <summary>The project paths a .sln or .slnx lists, normalized against the solution's folder.</summary>
    internal static IEnumerable<string> SolutionProjects(EvidenceFile solution)
    {
        var raw = solution.Path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
            ? Regex.Matches(solution.Content, @"<Project\s+[^>]*?Path\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value)
            : Regex.Matches(solution.Content, @"^Project\(""\{[^}]+\}""\)\s*=\s*""[^""]*""\s*,\s*""([^""]+\.(?:cs|fs|vb)proj)""", RegexOptions.IgnoreCase | RegexOptions.Multiline).Select(m => m.Groups[1].Value);
        foreach (var p in raw)
        {
            var path = p.Replace('\\', '/');
            yield return SourceArchitecture.ArchitectureInput.Normalize(solution.Directory.Length == 0 ? path : $"{solution.Directory}/{path}");
        }
    }

    private static IEnumerable<string> Ancestors(string dir)
    {
        var d = dir;
        while (true)
        {
            yield return d;
            if (d.Length == 0) yield break;
            d = d.Contains('/') ? d[..d.LastIndexOf('/')] : "";
        }
    }

    /// <summary>The deepest project folder that holds a file — the project the code belongs to.</summary>
    private static string? Owner(string path, List<string> projectDirs) =>
        projectDirs.Where(d => d.Length == 0 || path.StartsWith(d + "/", StringComparison.Ordinal)).OrderByDescending(d => d.Length).FirstOrDefault();

    /// <summary>Which runner «dotnet test» uses for the project: a project or Directory.Build.props property, else the nearest global.json «test.runner».</summary>
    private static (string?, string?) Runner(string project, List<EvidenceFile> props, List<string> ancestors, Dictionary<string, EvidenceFile> byPath)
    {
        const string Mtp = "Microsoft.Testing.Platform";
        if (Regex.IsMatch(project, @"<TestingPlatformDotnetTestSupport>\s*true", RegexOptions.IgnoreCase)) return (Mtp, "TestingPlatformDotnetTestSupport in the project");
        if (props.FirstOrDefault(p => Regex.IsMatch(p.Content, @"<TestingPlatformDotnetTestSupport>\s*true", RegexOptions.IgnoreCase)) is { } prop) return (Mtp, $"TestingPlatformDotnetTestSupport in {SourceEvidenceRedaction.SafePath(prop.Path)}");
        foreach (var dir in ancestors)
            if (byPath.GetValueOrDefault(dir.Length == 0 ? "global.json" : $"{dir}/global.json") is { } global)
            {
                var runner = Regex.Match(global.Content, @"""test""\s*:\s*\{[^}]*""runner""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
                if (!runner.Success) return (null, null);
                var value = runner.Groups[1].Value;
                return (value.Contains("Testing.Platform", StringComparison.OrdinalIgnoreCase) ? Mtp : value.Equals("VSTest", StringComparison.OrdinalIgnoreCase) ? "VSTest" : SourceEvidenceRedaction.SafePath(value),
                    $"test.runner in {SourceEvidenceRedaction.SafePath(global.Path)}");
            }
        return (null, null);
    }

    /// <summary>Environment variables read next to a skip construct in test code: the test runs only when the variable is set (an opt-in).</summary>
    internal static List<TestOptInSwitch> OptIns(IEnumerable<EvidenceFile> files)
    {
        var list = new List<TestOptInSwitch>();
        foreach (var file in files)
        {
            // xUnit v3 «[Fact(SkipUnless = nameof(Enabled))]»: the member that reads the variable is named by the attribute.
            var skipMembers = Regex.Matches(file.Content, @"\bSkip(?:Unless|When)\s*=\s*nameof\(\s*(\w+)\s*\)").Select(x => x.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            foreach (Match m in EnvRead.Matches(file.Content))
            {
                // The statement around the read (from the previous «;», «{» or «}» to the next «;»), so a read next to a skip is not taken for one.
                var start = Math.Max(Math.Max(0, m.Index - 400), file.Content.LastIndexOfAny([';', '{', '}'], Math.Max(0, m.Index - 1)) + 1);
                var next = file.Content.IndexOf(';', m.Index);
                var window = file.Content[start..(next < 0 ? Math.Min(file.Content.Length, m.Index + m.Length + 200) : Math.Min(next, m.Index + m.Length + 400))];
                if (!SkipNear.IsMatch(window) && !skipMembers.Any(name => Regex.IsMatch(window, $@"\b{Regex.Escape(name)}\b\s*(=>|=|\{{)"))) continue;
                list.Add(new TestOptInSwitch(m.Groups[1].Value, m.Groups[2].Success ? SourceEvidenceRedaction.SafePath(m.Groups[2].Value) : null, SourceEvidenceRedaction.SafePath(file.Path), file.Line(m.Index)));
            }
        }
        return [.. list.DistinctBy(o => (o.Variable, o.Value)).Take(10)];
    }

    /// <summary>The opt-in variables a pipeline file sets («NAME: 1» under env/variables, «- name: NAME», «export NAME=…», «NAME=1 dotnet test»).</summary>
    public static List<string> OptInsSet(string pipeline, IEnumerable<string> variables) =>
        [.. variables.Distinct(StringComparer.Ordinal).Where(v => Regex.IsMatch(pipeline, $@"(^|[\s{{,]){Regex.Escape(v)}\s*[:=]|name\s*:\s*['""]?{Regex.Escape(v)}\b", RegexOptions.Multiline))];

    // ── One command ────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly HashSet<string> ValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--project", "--solution", "--test-modules", "--filter", "--logger", "-l", "--results-directory", "--configuration", "-c", "--framework", "-f", "--runtime", "-r",
        "--settings", "-s", "--report-trx-filename", "--output", "-o", "--arch", "-a", "--os", "--verbosity", "-v", "--collect", "--diag", "-d", "--environment", "-e",
        "--test-adapter-path", "--max-parallel-test-modules", "--treenode-filter", "--blame-hang-timeout", "--blame-crash-dump-type", "--blame-hang-dump-type",
        "--property", "-p", "--source", "--coverage-output", "--coverage-output-format", "--timeout", "--minimum-expected-tests", "--results-dir", "--root-directory",
    };

    /// <summary>
    /// What «dotnet test …» or «dotnet build …» selects, from the text after the command up to the end of the statement (a pipe, «&amp;&amp;», «;»
    /// or the line end; «\» and «`» continue a line). Targets are the positional argument, «--project», «--solution» and «--test-modules» values.
    /// </summary>
    public static PipelineProjectSelection Parse(string command, string arguments, string? workingDirectory)
    {
        var tokens = Tokens(arguments);
        var targets = new List<string>();
        string? filter = null;
        var formats = new List<string>();
        string? option = null;
        var noBuild = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            string? Value() { if (t.Contains('=') && t.StartsWith("--", StringComparison.Ordinal)) return t[(t.IndexOf('=') + 1)..]; return i + 1 < tokens.Count ? tokens[++i] : null; }
            var name = t.Contains('=') && t.StartsWith("--", StringComparison.Ordinal) ? t[..t.IndexOf('=')] : t;
            switch (name.ToLowerInvariant())
            {
                case "--project" or "--solution" or "--test-modules": if (Value() is { } p) targets.Add(p); continue;
                case "--filter" or "--treenode-filter": filter = Value(); continue;
                case "--logger" or "-l":
                    if (Value() is { } logger && logger.Split(';')[0].Trim().ToLowerInvariant() is var fmt && fmt is not ("console" or "")) { formats.Add(fmt); option ??= $"--logger {fmt}"; }
                    continue;
                case "--no-build": noBuild = true; continue;
                case "--": continue;
            }
            if (Regex.Match(name, @"^--report-([a-z\-]+)$", RegexOptions.IgnoreCase) is { Success: true } report && !report.Groups[1].Value.EndsWith("filename", StringComparison.OrdinalIgnoreCase))
            {
                var fmt = report.Groups[1].Value.ToLowerInvariant() switch { "xunit-trx" or "trx" => "trx", var x => x };
                formats.Add(fmt); option ??= name;
                continue;
            }
            if (name.StartsWith('-')) { if (ValueOptions.Contains(name) && !t.Contains('=')) i++; continue; }
            targets.Add(t);
        }
        return new PipelineProjectSelection
        {
            Command = command, Targets = [.. targets.Select(Clean).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Take(8)],
            WorkingDirectory = workingDirectory is null ? null : Clean(workingDirectory), Filter = filter is null ? null : SourceEvidenceRedaction.SafeText(filter.Trim('"', '\'')),
            ResultFormats = [.. formats.Distinct(StringComparer.Ordinal)], ResultsOption = option is null ? null : SourceEvidenceRedaction.SafePath(option), NoBuild = noBuild,
        };
    }

    /// <summary>A target or folder as a display-safe path: quotes trimmed, backslashes as slashes.</summary>
    public static string Clean(string value) => SourceEvidenceRedaction.SafePath(value.Trim().Trim('"', '\'').Replace('\\', '/'));

    /// <summary>Shell-like tokens of one statement: quotes group, «\»/«`» continuations are spaces, a pipe, «&amp;&amp;», «||», «;» or «&gt;» ends it.</summary>
    private static List<string> Tokens(string text)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        char? quote = null;
        var t = Regex.Replace(text, @"[\\`][ \t]*\r?\n", " ");
        for (var i = 0; i < t.Length; i++)
        {
            var c = t[i];
            if (quote is not null) { if (c == quote) quote = null; else current.Append(c); continue; }
            if (c is '"' or '\'') { quote = c; continue; }
            if (c is '\n' or ';' or '|' or '>' || (c == '&' && i + 1 < t.Length && t[i + 1] == '&')) break;
            if (char.IsWhiteSpace(c)) { if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); } continue; }
            current.Append(c);
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }
}
