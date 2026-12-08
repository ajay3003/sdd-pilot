using System.IO.Compression;
using BirkNext.Dependencies;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BirkNext.Api.Services.DependencyReview;

/// <summary>
/// 2026-12-08 (gap #7 «M2LB.Common API changes»): the public API surface of each package a source publishes, read from the archive's C# files with
/// Roslyn syntax only (no build, no semantic model, nothing fetched). Public types and their public or protected members, as signatures as written.
/// Bounded: a package over the file or size limit is kept with <c>Complete = false</c> and the reason, so a comparison never claims more than it read.
/// A comparison over it says «possible breaking», never «breaking»: whether a consumer calls a removed member is not analysed.
/// </summary>
public static class PublicApiExtractor
{
    public const int MaxFilesPerPackage = 1500;
    public const long MaxCharsPerPackage = 4_000_000;
    public const int MaxMembersPerPackage = 20_000;

    public static List<SourcePublicApi> From(byte[] archive, IReadOnlyList<SourcePublishedPackage> published)
    {
        if (published.Count == 0) return [];
        try
        {
            using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
            var entries = zip.Entries.Where(e => e.Length > 0).Select(e => (Path: e.FullName.Replace('\\', '/').TrimStart('/'), Entry: e)).Where(e => e.Path.Length > 0).ToList();
            var tops = entries.Select(e => e.Path.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
            if (tops.Count == 1 && entries.All(e => e.Path.Contains('/'))) entries = [.. entries.Select(e => (e.Path[(tops[0].Length + 1)..], e.Entry))];
            var projectDirs = entries.Where(e => e.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(e => Dir(e.Path)).ToList();
            var result = new List<SourcePublicApi>();
            foreach (var package in published.DistinctBy(p => p.PackageId.ToLowerInvariant()))
            {
                var dir = Dir(package.Project);
                var files = entries.Where(e => e.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && Under(e.Path, dir) && !Generated(e.Path)
                    && OwningProject(e.Path, projectDirs) == dir).ToList();
                var members = new SortedSet<string>(StringComparer.Ordinal);
                string? limit = null;
                long chars = 0;
                if (files.Count > MaxFilesPerPackage) limit = $"{files.Count} C# files; the first {MaxFilesPerPackage} were read.";
                foreach (var (_, entry) in files.OrderBy(f => f.Path, StringComparer.Ordinal).Take(MaxFilesPerPackage))
                {
                    using var reader = new StreamReader(entry.Open());
                    var text = reader.ReadToEnd();
                    chars += text.Length;
                    if (chars > MaxCharsPerPackage) { limit ??= $"Over {MaxCharsPerPackage / 1_000_000}M characters of C#; the rest was not read."; break; }
                    foreach (var member in Members(text))
                    {
                        if (members.Count >= MaxMembersPerPackage) { limit ??= $"Over {MaxMembersPerPackage} public members; the rest was not kept."; break; }
                        members.Add(member);
                    }
                }
                result.Add(new SourcePublicApi(package.PackageId, package.Version, [.. members], limit is null, limit) { Files = Math.Min(files.Count, MaxFilesPerPackage) });
            }
            return result;
        }
        catch (InvalidDataException) { return []; }
    }

    /// <summary>The public surface of one C# file: «type Ns.Name» lines for types and «Ns.Type: signature» lines for members.</summary>
    public static IEnumerable<string> Members(string code)
    {
        var root = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest)).GetCompilationUnitRoot();
        foreach (var type in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(Visible))
        {
            var name = FullName(type);
            yield return $"type {name}{(type is TypeDeclarationSyntax t && t.TypeParameterList is { } tp ? Norm(tp.ToString()) : "")}{BaseList(type)}";
            if (type is EnumDeclarationSyntax e)
            {
                foreach (var value in e.Members) yield return $"{name}: {value.Identifier.Text}";
                continue;
            }
            if (type is not TypeDeclarationSyntax declaration) continue;
            var isInterface = declaration is InterfaceDeclarationSyntax;
            var isSealed = declaration.Modifiers.Any(SyntaxKind.SealedKeyword) || declaration is StructDeclarationSyntax || declaration is RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword };
            if (declaration is RecordDeclarationSyntax { ParameterList: { } positional })
                yield return $"{name}: {declaration.Identifier.Text}({Params(positional)})";
            foreach (var member in declaration.Members.Where(m => m is not BaseTypeDeclarationSyntax && (isInterface ? !m.Modifiers.Any(SyntaxKind.PrivateKeyword) : MemberVisible(m.Modifiers, isSealed))))
                if (Signature(member) is { } signature) yield return $"{name}: {signature}";
        }
        foreach (var d in root.DescendantNodes().OfType<DelegateDeclarationSyntax>().Where(d => d.Modifiers.Any(SyntaxKind.PublicKeyword) && Ancestors(d).All(TypeVisible)))
            yield return $"delegate {Namespace(d)}{d.Identifier.Text}: {Norm(d.ReturnType.ToString())} ({Params(d.ParameterList)})";
    }

    private static string? Signature(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => $"{Mods(m.Modifiers)}{Norm(m.ReturnType.ToString())} {m.Identifier.Text}{(m.TypeParameterList is { } tp ? Norm(tp.ToString()) : "")}({Params(m.ParameterList)})",
        ConstructorDeclarationSyntax c when !c.Modifiers.Any(SyntaxKind.StaticKeyword) => $"{Mods(c.Modifiers)}{c.Identifier.Text}({Params(c.ParameterList)})",
        PropertyDeclarationSyntax p => $"{Mods(p.Modifiers)}{Norm(p.Type.ToString())} {p.Identifier.Text} {Accessors(p.AccessorList, p.ExpressionBody is not null)}",
        IndexerDeclarationSyntax i => $"{Mods(i.Modifiers)}{Norm(i.Type.ToString())} this[{Params(i.ParameterList)}] {Accessors(i.AccessorList, i.ExpressionBody is not null)}",
        FieldDeclarationSyntax f => string.Join("; ", f.Declaration.Variables.Select(v => $"{Mods(f.Modifiers)}{Norm(f.Declaration.Type.ToString())} {v.Identifier.Text}")),
        EventFieldDeclarationSyntax e => string.Join("; ", e.Declaration.Variables.Select(v => $"{Mods(e.Modifiers)}event {Norm(e.Declaration.Type.ToString())} {v.Identifier.Text}")),
        EventDeclarationSyntax e => $"{Mods(e.Modifiers)}event {Norm(e.Type.ToString())} {e.Identifier.Text}",
        OperatorDeclarationSyntax o => $"operator {o.OperatorToken.Text}({Params(o.ParameterList)})",
        ConversionOperatorDeclarationSyntax c => $"{c.ImplicitOrExplicitKeyword.Text} operator {Norm(c.Type.ToString())}({Params(c.ParameterList)})",
        _ => null,
    };

    private static string Mods(SyntaxTokenList modifiers)
    {
        var kept = modifiers.Where(m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword) || m.IsKind(SyntaxKind.AbstractKeyword)
            || m.IsKind(SyntaxKind.VirtualKeyword) || m.IsKind(SyntaxKind.ConstKeyword) || m.IsKind(SyntaxKind.ReadOnlyKeyword)).Select(m => m.Text).ToList();
        return kept.Count == 0 ? "" : string.Join(" ", kept) + " ";
    }

    private static string Params(BaseParameterListSyntax list) => string.Join(", ", list.Parameters.Select(p =>
        $"{string.Join(" ", p.Modifiers.Select(m => m.Text).Append(Norm(p.Type?.ToString() ?? "")).Where(s => s.Length > 0))}{(p.Default is not null ? " = …" : "")}"));

    private static string Accessors(AccessorListSyntax? list, bool expressionBody) => expressionBody || list is null ? "{ get; }"
        : "{ " + string.Join(" ", list.Accessors.Where(a => !a.Modifiers.Any(SyntaxKind.PrivateKeyword) && !(a.Modifiers.Any(SyntaxKind.InternalKeyword) && !a.Modifiers.Any(SyntaxKind.ProtectedKeyword)))
            .Select(a => a.Keyword.Text + ";")) + " }";

    private static string BaseList(BaseTypeDeclarationSyntax type) => type.BaseList is { } b ? " : " + string.Join(", ", b.Types.Select(t => Norm(t.Type.ToString()))) : "";

    private static bool TypeVisible(BaseTypeDeclarationSyntax type) => type.Modifiers.Any(SyntaxKind.PublicKeyword)
        || (type.Parent is BaseTypeDeclarationSyntax && type.Modifiers.Any(SyntaxKind.ProtectedKeyword) && !type.Modifiers.Any(SyntaxKind.PrivateKeyword));

    private static IEnumerable<BaseTypeDeclarationSyntax> Ancestors(SyntaxNode node) => node.Ancestors().OfType<BaseTypeDeclarationSyntax>();

    private static bool Visible(BaseTypeDeclarationSyntax type) => TypeVisible(type) && Ancestors(type).All(TypeVisible);

    private static bool MemberVisible(SyntaxTokenList modifiers, bool sealedType) =>
        modifiers.Any(SyntaxKind.PublicKeyword) || (!sealedType && modifiers.Any(SyntaxKind.ProtectedKeyword) && !modifiers.Any(SyntaxKind.PrivateKeyword));

    private static string Namespace(SyntaxNode node)
    {
        var parts = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Select(n => n.Name.ToString()).Reverse().ToList();
        return parts.Count == 0 ? "" : string.Join(".", parts) + ".";
    }

    private static string FullName(BaseTypeDeclarationSyntax type) =>
        Namespace(type) + string.Join(".", Ancestors(type).Reverse().Select(a => a.Identifier.Text).Append(type.Identifier.Text));

    private static string Norm(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Replace("< ", "<").Replace(" >", ">").Trim();

    private static string Dir(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

    private static bool Under(string path, string dir) => dir.Length == 0 || path.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase);

    private static bool Generated(string path)
    {
        var p = "/" + path.ToLowerInvariant();
        return p.Contains("/obj/") || p.Contains("/bin/") || p.EndsWith(".g.cs") || p.EndsWith(".designer.cs") || p.EndsWith(".generated.cs");
    }

    /// <summary>The directory of the nearest project above the file (a file of a nested project belongs to that project, not the outer one).</summary>
    private static string? OwningProject(string path, IReadOnlyList<string> projectDirs) =>
        projectDirs.Where(d => Under(path, d)).OrderByDescending(d => d.Length).Cast<string?>().FirstOrDefault();
}

/// <summary>Gap #7: the public API difference of one package between two imports of the source that publishes it.</summary>
public static class PublicApiDiff
{
    /// <summary>The type or member a line is about («Ns.Type: Name» / «type Ns.Type»), so a changed signature is told apart from a removal.</summary>
    public static string Key(string line)
    {
        if (line.StartsWith("type ", StringComparison.Ordinal)) return "type " + line[5..].Split([' ', '<', ':'], 2)[0];
        if (line.StartsWith("delegate ", StringComparison.Ordinal)) return line.Split(':', 2)[0];
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0) return line;
        var owner = line[..colon];
        var sig = line[(colon + 2)..];
        var paren = sig.IndexOf('(');
        var head = paren >= 0 ? sig[..paren] : sig.Split(" {", 2)[0];
        var name = head.Trim().Split(' ').Last();
        return $"{owner}: {name}";
    }

    public static PublicApiChange Compare(string repository, SourcePublicApi before, SourcePublicApi after, DateTimeOffset beforeAt, DateTimeOffset afterAt)
    {
        var old = before.Members.ToHashSet(StringComparer.Ordinal);
        var now = after.Members.ToHashSet(StringComparer.Ordinal);
        var removedLines = old.Except(now).ToList();
        var addedLines = now.Except(old).ToList();
        var addedKeys = addedLines.GroupBy(Key).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var removedKeys = removedLines.GroupBy(Key).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        // Overloads make one key hold several lines: a key on both sides is «changed», with every line of it shown.
        var changed = removedKeys.Keys.Where(addedKeys.ContainsKey).Order(StringComparer.Ordinal)
            .Select(k => new PublicApiChangedMember(k, [.. removedKeys[k].Order(StringComparer.Ordinal)], [.. addedKeys[k].Order(StringComparer.Ordinal)])).ToList();
        var changedKeys = changed.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        return new PublicApiChange
        {
            Repository = repository, PackageId = after.PackageId, FromVersion = before.Version, ToVersion = after.Version, FromAt = beforeAt, ToAt = afterAt,
            Removed = [.. removedLines.Where(l => !changedKeys.Contains(Key(l))).Order(StringComparer.Ordinal)],
            Added = [.. addedLines.Where(l => !changedKeys.Contains(Key(l))).Order(StringComparer.Ordinal)],
            Changed = changed, Complete = before.Complete && after.Complete,
            Limits = [.. new[] { before.Limit is { } b ? $"Before: {b}" : null, after.Limit is { } a ? $"Now: {a}" : null }.OfType<string>()],
        };
    }
}
