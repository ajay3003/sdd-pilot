using System.Text.RegularExpressions;
using BirkNext.RuntimeSecurity;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-09 (US 52854 step 3): the GraphQL exposure source check. Per GraphQL module (a production project with <c>MapGraphQL</c>) it reads where
/// Nitro (<c>Tool.Enable</c>), introspection (<c>DisableIntrospection</c> / <c>AllowIntrospection</c>) and schema download
/// (<c>EnableSchemaRequests</c> / <c>EnableSchemaFileSupport</c>) are turned on, and which environment check decides it. A setting that takes a flag
/// (<c>.DisableIntrospection(!allowIntrospection)</c> in a helper) is followed to the call that sets the flag (<c>Program.cs</c>), named or positional
/// arguments, extension methods, and <c>var isLocal = …</c>. Syntax only: nothing is compiled or run, test projects are not read, no source text is
/// kept — facts with file:line. «Not found» says the source does not restrict it explicitly; only a runtime check says on or off.
/// </summary>
public static partial class GraphQlExposureSourceCheck
{
    public const int Version = 1;
    private const int MaxFiles = 8000, MaxFileChars = 1_000_000, MaxDepth = 4;

    private sealed record Code(string Path, string Text, string Project);

    [GeneratedRegex(@"\bMapGraphQL\s*(<[^>]*>)?\s*\(")]
    private static partial Regex MapGraphQl();
    [GeneratedRegex(@"\bTool\s*\.\s*Enable\s*=(?!=)|\bTool\s*=\s*(new\s*\w*\s*(\(\s*\))?\s*)?\{\s*Enable\s*=(?!=)")]
    private static partial Regex NitroSetting();
    [GeneratedRegex(@"\bMap(NitroApp|BananaCakePop)\s*\(")]
    private static partial Regex NitroMap();
    [GeneratedRegex(@"\b(?<m>DisableIntrospection|AllowIntrospection)\s*\(")]
    private static partial Regex IntrospectionSetting();
    [GeneratedRegex(@"\b(EnableSchemaRequests|EnableSchemaFileSupport)\s*=(?!=)")]
    private static partial Regex SchemaSetting();

    /// <summary>Reads the check from the import's files (path, content). Never throws for ordinary source.</summary>
    public static GraphQlExposureSourceResult Read(string importId, string archiveName, IEnumerable<(string Path, string Content)> files, DateTimeOffset now)
    {
        var all = files.Take(MaxFiles).Select(f => (Path: f.Path.Replace('\\', '/'), f.Content)).ToList();
        var projects = all.Where(f => f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Dir: f.Path.Contains('/') ? f.Path[..(f.Path.LastIndexOf('/') + 1)] : "", Name: System.IO.Path.GetFileNameWithoutExtension(f.Path))).ToList();
        var code = all.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && f.Content.Length <= MaxFileChars && !Excluded(f.Path))
            .Select(f => new Code(f.Path, f.Content, projects.Where(p => f.Path.StartsWith(p.Dir, StringComparison.Ordinal)).OrderByDescending(p => p.Dir.Length).Select(p => p.Name).FirstOrDefault() ?? TopFolder(f.Path)))
            .Where(c => !IsTestProject(c.Project)).ToList();

        var modules = new List<GraphQlSourceModule>();
        foreach (var group in code.GroupBy(c => c.Project, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var moduleCode = group.ToList();
            var endpoint = moduleCode.Select(c => (c, m: MapGraphQl().Match(c.Text))).FirstOrDefault(x => x.m.Success);
            if (endpoint.c is null) continue;
            var statement = Statement(endpoint.c.Text, endpoint.m.Index);
            modules.Add(new GraphQlSourceModule
            {
                Module = group.Key, EndpointFile = endpoint.c.Path, EndpointLine = LineOf(endpoint.c.Text, endpoint.m.Index),
                Settings = [Nitro(endpoint.c, endpoint.m.Index, statement, moduleCode, code), Introspection(moduleCode, code), Schema(moduleCode, code)],
            });
        }
        var limitations = new List<string> { "Read from the source only: whether a tool is on in a running service is checked by API Quality Review." };
        if (modules.Count == 0) limitations.Add("No production project with MapGraphQL was found in this import.");
        return new GraphQlExposureSourceResult { ImportId = importId, ArchiveName = archiveName, CapturedAt = now, AnalyzerVersion = Version, Modules = modules, Limitations = limitations };
    }

    private static bool Excluded(string path)
    {
        var lower = "/" + path.ToLowerInvariant();
        return lower.Contains("/bin/") || lower.Contains("/obj/") || lower.Contains("/node_modules/") || lower.Contains("/test/") || lower.Contains("/tests/") || lower.Contains("/docs/");
    }

    private static bool IsTestProject(string project) => project.Contains("Test", StringComparison.OrdinalIgnoreCase);
    /// <summary>Without a .csproj in the import: the deepest folder named like a project («M2LB.PersonService.Api»), else the top folder.</summary>
    private static string TopFolder(string path)
    {
        var folders = path.Split('/')[..^1];
        return folders.LastOrDefault(f => f.Contains('.')) ?? folders.FirstOrDefault() ?? "";
    }

    // ── The three tools ────────────────────────────────────────────────────────────────────────────────────────────────

    private static GraphQlSourceSetting Nitro(Code file, int at, string statement, List<Code> module, List<Code> all)
    {
        if (NitroSetting().Match(statement) is { Success: true } inChain)
            return FromExpression(GraphQlSourceTool.Nitro, file, at + inChain.Index + inChain.Length, invert: false, module, all);
        foreach (var c in module)
            if (NitroSetting().Match(c.Text) is { Success: true } m) return FromExpression(GraphQlSourceTool.Nitro, c, m.Index + m.Length, invert: false, module, all);
        foreach (var c in module)
            if (NitroMap().Match(c.Text) is { Success: true } m)
            {
                // MapNitroApp(...) inside «if (… IsLocal())» is Local; otherwise always on.
                var before = c.Text[Math.Max(0, m.Index - 300)..m.Index];
                var local = Regex.Match(before, @"if\s*\((?<e>[^)]*\))\s*\)?\s*\{?[^}]*$", RegexOptions.Singleline) is { Success: true } guard ? Evaluate(guard.Groups["e"].Value, c, module, all, 0) : null;
                return Setting(GraphQlSourceTool.Nitro, local is { } l ? Restrict(l, invert: false) : GraphQlSourceRestriction.OnOutsideLocal, local?.Check, c, m.Index, m.Value.TrimEnd('('), local?.SetAt);
            }
        return new() { Tool = GraphQlSourceTool.Nitro };
    }

    private static GraphQlSourceSetting Introspection(List<Code> module, List<Code> all)
    {
        foreach (var c in module)
            if (IntrospectionSetting().Match(c.Text) is { Success: true } m)
            {
                var disable = m.Groups["m"].Value == "DisableIntrospection";
                var args = Arguments(c.Text, m.Index + m.Length);
                // DisableIntrospection() without an argument: always off. AllowIntrospection() without one: always on.
                if (args.Count == 0 || args[0].Trim().Length == 0)
                    return Setting(GraphQlSourceTool.Introspection, disable ? GraphQlSourceRestriction.AlwaysOff : GraphQlSourceRestriction.OnOutsideLocal, "constant", c, m.Index, m.Value.TrimEnd('(') + "()", null);
                return FromValue(GraphQlSourceTool.Introspection, c, m.Index, args[0], invert: disable, module, all);
            }
        return new() { Tool = GraphQlSourceTool.Introspection };
    }

    private static GraphQlSourceSetting Schema(List<Code> module, List<Code> all)
    {
        var found = module.SelectMany(c => SchemaSetting().Matches(c.Text).Select(m => FromExpression(GraphQlSourceTool.SchemaDownload, c, m.Index + m.Length, invert: false, module, all))).ToList();
        // Both settings must be off for the schema not to be downloadable: the worst of them decides.
        return found.Count == 0 ? new() { Tool = GraphQlSourceTool.SchemaDownload } : found.OrderBy(s => Severity(s.Restriction)).First();
    }

    private static int Severity(GraphQlSourceRestriction r) => r switch
    {
        GraphQlSourceRestriction.OnOutsideLocal => 0, GraphQlSourceRestriction.Development => 1, GraphQlSourceRestriction.Unclear => 2,
        GraphQlSourceRestriction.NotFound => 3, GraphQlSourceRestriction.RestrictedToLocal => 4, _ => 5,
    };

    private static GraphQlSourceSetting FromExpression(GraphQlSourceTool tool, Code file, int valueStart, bool invert, List<Code> module, List<Code> all) =>
        FromValue(tool, file, valueStart, ExpressionAt(file.Text, valueStart), invert, module, all);

    private static GraphQlSourceSetting FromValue(GraphQlSourceTool tool, Code file, int at, string expression, bool invert, List<Code> module, List<Code> all)
    {
        var value = Evaluate(expression, file, module, all, 0);
        return Setting(tool, value is null ? GraphQlSourceRestriction.Unclear : Restrict(value, invert), value?.Check, file, at, expression.Trim(), value?.SetAt);
    }

    private static GraphQlSourceSetting Setting(GraphQlSourceTool tool, GraphQlSourceRestriction restriction, string? check, Code file, int at, string expression, string? setAt) => new()
    {
        Tool = tool, Restriction = restriction, EnvironmentCheck = check, File = file.Path, Line = LineOf(file.Text, at),
        Expression = expression.Length > 160 ? expression[..160] + " …" : expression, SetAt = setAt,
    };

    // ── Evaluating an expression to an environment condition ─────────────────────────────────────────────────────────

    /// <summary>What an expression is true for: Local, Development, Production, always (constant true) or never (constant false), possibly negated.</summary>
    private sealed record Condition(string Kind, bool Negated, string Check, string? SetAt);

    private static GraphQlSourceRestriction Restrict(Condition c, bool invert)
    {
        var inverted = c.Negated ^ invert;   // the tool is on when the condition is false
        return c.Kind switch
        {
            "true" => inverted ? GraphQlSourceRestriction.AlwaysOff : GraphQlSourceRestriction.OnOutsideLocal,
            "false" => inverted ? GraphQlSourceRestriction.OnOutsideLocal : GraphQlSourceRestriction.AlwaysOff,
            "Local" => inverted ? GraphQlSourceRestriction.OnOutsideLocal : GraphQlSourceRestriction.RestrictedToLocal,
            "Development" => inverted ? GraphQlSourceRestriction.OnOutsideLocal : GraphQlSourceRestriction.Development,
            "Production" => GraphQlSourceRestriction.OnOutsideLocal,
            _ => GraphQlSourceRestriction.Unclear,
        };
    }

    private static Condition? Evaluate(string expression, Code file, List<Code> module, List<Code> all, int depth)
    {
        var e = expression.Trim();
        var negated = false;
        while (true)
        {
            if (e.StartsWith('!')) { negated = !negated; e = e[1..].Trim(); continue; }
            if (e.StartsWith('(') && e.EndsWith(')') && Balanced(e[1..^1])) { e = e[1..^1].Trim(); continue; }
            break;
        }
        Condition With(string kind, string check, string? setAt = null) => new(kind, negated, check, setAt);
        if (e is "true" or "false") return With(e, "constant");
        if (Regex.IsMatch(e, @"\bIsLocal\s*\(\s*\)")) return With("Local", "IsLocal()");
        if (Regex.IsMatch(e, @"\bIsDevelopment\s*\(\s*\)")) return With("Development", "IsDevelopment()");
        if (Regex.IsMatch(e, @"\bIsProduction\s*\(\s*\)")) return With("Production", "IsProduction()");
        if (Regex.Match(e, @"\bIsEnvironment\s*\(\s*""(?<n>[^""]+)""\s*\)") is { Success: true } named)
            return named.Groups["n"].Value.Equals("Local", StringComparison.OrdinalIgnoreCase) ? With("Local", $"IsEnvironment(\"{named.Groups["n"].Value}\")")
                : named.Groups["n"].Value.Equals("Development", StringComparison.OrdinalIgnoreCase) ? With("Development", $"IsEnvironment(\"{named.Groups["n"].Value}\")") : null;
        if (depth >= MaxDepth || !Regex.IsMatch(e, @"^@?[A-Za-z_]\w*$")) return null;

        // A local variable in the same file: var isLocal = builder.Environment.IsLocal();
        // (Not a parameter's default value: «bool allowIntrospection = false» follows «(» or «,».)
        if (Regex.Match(file.Text, $@"(?<![(,]\s*)\b(var|bool)\s+{Regex.Escape(e)}\s*=(?!=)") is { Success: true } local)
            return Negate(Evaluate(ExpressionAt(file.Text, local.Index + local.Length), file, module, all, depth + 1), negated);

        // A parameter of the enclosing method: follow it to the calls that pass it (the module first, then the whole import).
        if (Regex.Match(file.Text, $@"\b(?<name>\w+)\s*(<[^>]*>)?\s*\((?<params>[^()]*\bbool\s+{Regex.Escape(e)}\b[^()]*)\)", RegexOptions.Singleline) is { Success: true } method)
        {
            var name = method.Groups["name"].Value;
            var parameters = Split(method.Groups["params"].Value);
            var index = parameters.FindIndex(p => Regex.IsMatch(p, $@"\bbool\s+{Regex.Escape(e)}\b"));
            var extension = parameters.Count > 0 && parameters[0].TrimStart().StartsWith("this ", StringComparison.Ordinal);
            var position = extension ? index - 1 : index;
            var results = new List<Condition>();
            foreach (var caller in module.Concat(all.Except(module)))
                foreach (Match call in Regex.Matches(caller.Text, $@"(?<![\w.]\s*(bool|void|static|IServiceCollection|IRequestExecutorBuilder)\s+)\b{Regex.Escape(name)}\s*(<[^>]*>)?\s*\("))
                {
                    if (ReferenceEquals(caller, file) && call.Index == method.Index) continue;
                    var args = Arguments(caller.Text, call.Index + call.Length);
                    var arg = args.FirstOrDefault(a => Regex.IsMatch(a, $@"^\s*{Regex.Escape(e)}\s*:")) is { } namedArg ? namedArg[(namedArg.IndexOf(':') + 1)..]
                        : position >= 0 && position < args.Count && !Regex.IsMatch(args[position], @"^\s*\w+\s*:(?!:)") ? args[position] : null;
                    if (arg is null) continue;
                    if (Evaluate(arg, caller, module, all, depth + 1) is { } value)
                        results.Add(value with { SetAt = $"{System.IO.Path.GetFileName(caller.Path)}:{LineOf(caller.Text, call.Index)} {name}(…)" });
                }
            if (results.Count == 0) return null;
            // Several callers: the least restrictive decides (one that turns it on outside Local is enough).
            var worst = results.OrderBy(r => Severity(Restrict(r, false))).First();
            return worst with { Negated = worst.Negated ^ negated };
        }
        return null;
    }

    private static Condition? Negate(Condition? c, bool negated) => c is null ? null : c with { Negated = c.Negated ^ negated };

    // ── Small syntax helpers ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The expression starting at <paramref name="start"/>, up to «;», «,», «)» or «}» at its own depth.</summary>
    private static string ExpressionAt(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length && i < start + 600; i++)
        {
            var ch = text[i];
            if (ch is '(' or '[' or '{') depth++;
            else if (ch is ')' or ']' or '}') { if (depth == 0) return text[start..i]; depth--; }
            else if (ch is ';' or ',' && depth == 0) return text[start..i];
        }
        return text[start..Math.Min(text.Length, start + 600)];
    }

    /// <summary>The arguments of a call whose «(» ends just before <paramref name="start"/>.</summary>
    private static List<string> Arguments(string text, int start)
    {
        var args = new List<string>();
        var depth = 0; var from = start;
        for (var i = start; i < text.Length && i < start + 2000; i++)
        {
            var ch = text[i];
            if (ch is '(' or '[' or '{') depth++;
            else if (ch is ')' or ']' or '}')
            {
                if (depth == 0) { var last = text[from..i]; if (last.Trim().Length > 0 || args.Count > 0) args.Add(last); return args; }
                depth--;
            }
            else if (ch == ',' && depth == 0) { args.Add(text[from..i]); from = i + 1; }
        }
        return args;
    }

    private static List<string> Split(string parameters) => [.. Arguments(parameters + ")", 0)];

    private static bool Balanced(string s)
    {
        var depth = 0;
        foreach (var ch in s) { if (ch == '(') depth++; else if (ch == ')' && --depth < 0) return false; }
        return depth == 0;
    }

    /// <summary>The fluent statement from <paramref name="start"/> to its «;» (bounded).</summary>
    private static string Statement(string text, int start)
    {
        var end = text.IndexOf(';', start);
        return text[start..(end < 0 ? Math.Min(text.Length, start + 1500) : Math.Min(end, start + 1500))];
    }

    private static int LineOf(string text, int index) => 1 + text.AsSpan(0, Math.Min(index, text.Length)).Count('\n');
}

/// <summary>2026-12-09: the GraphQL exposure source checks of a project's imports (the latest few, so a new import can be compared with the one it
/// replaced). JSON files beside the DPIA documents; facts with file:line only, never source text.</summary>
public sealed class GraphQlExposureSourceStore(string directory)
{
    private const int Keep = 6;
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);
    private readonly object _gate = new();

    public static string DefaultDirectory(IHostEnvironment environment) =>
        System.IO.Path.Combine(BirkNext.Api.Services.TestPlanning.ManualTestingDashboardSettingsStore.DefaultDirectory(environment), "graphql-exposure");

    private string FileOf(string projectKey)
    {
        var safe = new string(projectKey.Trim().ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray()).Trim('.');
        if (safe.Length == 0) throw new ArgumentException("Prosjektet mangler.");
        return System.IO.Path.Combine(directory, safe + ".json");
    }

    /// <summary>The archive family an import belongs to: «M2LB (11).zip» and «M2LB.zip» are the same source, imported again.</summary>
    public static string FamilyOf(string archiveName)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(archiveName.Replace('\\', '/').Split('/')[^1]).Trim();
        stem = Regex.Replace(stem, @"\s*\(\d+\)$", "").Trim();
        return "archive-" + (stem.Length == 0 ? "unnamed" : stem);
    }

    /// <summary>Newest first (the project's own file holds its import; a family file holds the latest imports of the same archive).</summary>
    private List<GraphQlExposureSourceResult> ReadFile(string key)
    {
        try
        {
            var file = FileOf(key);
            return File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<List<GraphQlExposureSourceResult>>(File.ReadAllText(file), Json) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    /// <summary>The project's check and, when the same archive was imported before, the check of the import before it (newest first; at most 2).</summary>
    public List<GraphQlExposureSourceResult> Read(string projectKey)
    {
        lock (_gate)
        {
            if (ReadFile(projectKey).FirstOrDefault() is not { } current) return [];
            var family = ReadFile(FamilyOf(current.ArchiveName));
            var previous = family.SkipWhile(r => !string.Equals(r.ImportId, current.ImportId, StringComparison.Ordinal)).Skip(1).FirstOrDefault()
                ?? (family.Any(r => r.ImportId == current.ImportId) ? null : family.FirstOrDefault(r => r.CapturedAt < current.CapturedAt));
            return previous is null ? [current] : [current, previous];
        }
    }

    public void Save(string projectKey, GraphQlExposureSourceResult result)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            Write(projectKey, [result]);
            var family = FamilyOf(result.ArchiveName);
            Write(family, [.. ReadFile(family).Where(r => !string.Equals(r.ImportId, result.ImportId, StringComparison.Ordinal)).Prepend(result).Take(Keep)]);
        }
    }

    private void Write(string key, List<GraphQlExposureSourceResult> list)
    {
        var file = FileOf(key);
        var temp = file + ".tmp";
        File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(list, Json));
        File.Move(temp, file, overwrite: true);
    }
}
