using System.Text.RegularExpressions;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// Flicker guard (2026-12-13, the Pipeline Review › Flow flicker): never flip state on a browser-reported event — set the value the browser
/// reports. The browser fires «toggle» on a details element for the user's click AND for every render that adds or removes «open»
/// (and when an open element is created), so a handler that flips (<c>x = !x</c>, <c>_open = _open == id ? null : id</c>) or ignores the
/// reported state turns its own render into another toggle and the disclosure opens/closes for ever.
/// Rules, over every .razor/.razor.cs in BirkNext.Web and BirkNext.Ui (comments ignored):
///  • no raw <c>@ontoggle</c>: use the kit's &lt;Details Open/OpenChanged&gt; or <c>@ondetailstoggle="e =&gt; … e.Open …"</c>;
///  • an <c>OpenChanged</c>/<c>@ondetailstoggle</c> handler takes the reported value, uses it, and does not flip or toggle-by-id.
/// No baseline: there is nothing to grandfather.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class FlickerGuardSourceScanTests
{
    private static readonly Regex Comments = new(@"@\*.*?\*@|<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex RawToggle = new(@"@ontoggle\b", RegexOptions.Compiled);
    private static readonly Regex Handler = new("(?<attr>\\bOpenChanged|@ondetailstoggle)=\"(?<value>[^\"]*)\"", RegexOptions.Compiled);
    private static readonly Regex Lambda = new(@"^@?\(*\s*(?:\((?<params>[^)]*)\)|(?<params>\w+))\s*=>\s*(?<body>.*?)\)*$", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex MethodGroup = new(@"^@?(?<name>[A-Za-z_]\w*)$", RegexOptions.Compiled);
    private static readonly Regex Flip = new(@"(?<target>[\w.]+)\s*=\s*!\s*\k<target>\b", RegexOptions.Compiled);
    private static readonly Regex FlipById = new(@"(?<target>[\w.]+)\s*=\s*\k<target>\s*==\s*[^?;]+\?\s*null\s*:", RegexOptions.Compiled);

    [Fact]
    public void Browser_reported_toggles_set_the_reported_state_and_never_flip()
    {
        var hits = new List<string>();
        foreach (var (relative, text, all) in Files())
            hits.AddRange(Check(text, all).Select(h => $"{relative}: {h}"));

        hits.Should().BeEmpty("a toggle handler must set the state the browser reports (kit Details OpenChanged=\"v => _x = v\" or " +
            "@ondetailstoggle=\"e => _x = e.Open\"); flipping or ignoring it makes the page flicker — see FlickerGuardSourceScanTests");
    }

    [Fact]
    public void The_rules_find_what_they_describe()
    {
        Check("<details @ontoggle=\"LoadAsync\">", "").Should().ContainSingle().Which.Should().Contain("@ontoggle");
        Check("<Details OpenChanged=\"v => _open = !_open\" />", "").Should().ContainSingle().Which.Should().Contain("flips");
        Check("<Details OpenChanged=\"() => _open = !_open\" />", "").Should().NotBeEmpty();
        Check("<Details OpenChanged=\"@(() => Load())\" />", "").Should().ContainSingle().Which.Should().Contain("ignores");
        Check("<Details OpenChanged=\"@((bool open) => _openId = _openId == p.Id ? null : p.Id)\" />", "").Should().NotBeEmpty();
        Check("<details @ondetailstoggle=\"e => _x = !_x\">", "").Should().NotBeEmpty();
        Check("<Details OpenChanged=\"Toggle\" />", "private void Toggle() => _open = !_open;").Should().ContainSingle().Which.Should().Contain("Toggle");
        Check("<Details OpenChanged=\"SetOpen\" />", "private void SetOpen(bool open) { _open = !_open; }").Should().ContainSingle().Which.Should().Contain("flips");

        Check("<Details OpenChanged=\"v => _lastRunOpen = v\" />", "").Should().BeEmpty();
        Check("<Details OpenChanged=\"@((bool open) => SetPipelineOpen(p.Id, open))\" />", "").Should().BeEmpty();
        Check("<details open=\"@_f\" @ondetailstoggle=\"e => _f = e.Open\">", "").Should().BeEmpty();
        Check("<details @ondetailstoggle=\"e => e.Open ? LoadAsync() : Task.CompletedTask\">", "").Should().BeEmpty();
        Check("<details @ondetailstoggle=\"Toggled\">", "private Task Toggled(DetailsToggleEventArgs e) { _open = e.Open; return Task.CompletedTask; }").Should().BeEmpty();
        Check("<Details @bind-Open=\"_open\" />", "").Should().BeEmpty();
    }

    internal static IEnumerable<string> Check(string text, string code)
    {
        foreach (Match m in RawToggle.Matches(text))
            yield return $"raw @ontoggle on line {text[..m.Index].Count(c => c == '\n') + 1}: use the kit's <Details Open/OpenChanged> or @ondetailstoggle=\"e => … e.Open …\" (the plain toggle event carries no state)";

        foreach (Match m in Handler.Matches(text))
        {
            var (attr, value) = (m.Groups["attr"].Value, m.Groups["value"].Value.Trim());
            if (Lambda.Match(value) is { Success: true } lambda)
            {
                var parameter = lambda.Groups["params"].Value.Split(',').Last().Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
                var body = lambda.Groups["body"].Value;
                if (Flip.IsMatch(body) || FlipById.IsMatch(body))
                    yield return $"{attr}=\"{value}\" flips instead of setting the reported state";
                else if (parameter is "" or "_" || !Regex.IsMatch(body, $@"\b{Regex.Escape(parameter)}\b"))
                    yield return $"{attr}=\"{value}\" ignores the reported state: take it (v => _x = v / e => _x = e.Open)";
            }
            else if (MethodGroup.Match(value) is { Success: true } group)
            {
                var name = group.Groups["name"].Value;
                var declarations = Regex.Matches(code, $@"\b(?:void|Task)\s+{Regex.Escape(name)}\s*\((?<params>[^)]*)\)\s*(?<body>=>[^;]*;|\{{)").ToList();
                if (declarations.Count == 0) continue; // declared elsewhere (a base class): not something the scan can read
                if (declarations.All(d => d.Groups["params"].Value.Trim().Length == 0))
                    yield return $"{attr}=\"{name}\": {name}() takes no value — it ignores the reported state";
                else if (declarations.Any(d => Flip.IsMatch(Body(code, d)) || FlipById.IsMatch(Body(code, d))))
                    yield return $"{attr}=\"{name}\": {name} flips instead of setting the reported state";
            }
        }
    }

    private static string Body(string code, Match declaration)
    {
        var body = declaration.Groups["body"];
        if (body.Value.StartsWith("=>", StringComparison.Ordinal)) return body.Value;
        var depth = 0;
        for (var i = body.Index; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}' && --depth == 0) return code[body.Index..(i + 1)];
        }
        return code[body.Index..];
    }

    private static IEnumerable<(string Relative, string Text, string All)> Files()
    {
        var sep = Path.DirectorySeparatorChar;
        foreach (var root in new[] { UiTemplatePaths.Web, UiTemplatePaths.Kit })
        {
            var files = Directory.EnumerateFiles(root, "*.razor", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}"));
            foreach (var file in files)
            {
                var text = Comments.Replace(File.ReadAllText(file), c => new string('\n', c.Value.Count(ch => ch == '\n'))); // keeps line numbers
                var codeBehind = file + ".cs";
                var all = File.Exists(codeBehind) ? text + "\n" + File.ReadAllText(codeBehind) : text;
                yield return (Path.GetRelativePath(UiTemplatePaths.Frontend, file).Replace('\\', '/'), text, all);
            }
        }
    }
}
