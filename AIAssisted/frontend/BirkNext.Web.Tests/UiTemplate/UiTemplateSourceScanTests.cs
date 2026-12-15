using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// «UI Template» source scan: finds old-school UI in BirkNext.Web's markup — the browser's confirm()/alert(), emoji and symbol glyphs used as
/// icons, raw &lt;button&gt; instead of the kit's Button/Chip, page-local chip/pill/badge/tag classes, tables without styling, inline colours
/// and bare «Loading…» text. What exists today is recorded per file in ui-template-baseline.json; a file may only go DOWN. New old-school UI
/// fails the test with the file, the rule and how to fix it. When a page has been moved to the kit, write the lower numbers:
///   set UI_TEMPLATE_WRITE_BASELINE=1 and run: dotnet test --filter Category=UiTemplate
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class UiTemplateSourceScanTests
{
    internal sealed record Rule(string Id, string Fix, Func<string, int> Count);

    private static readonly Regex Comments = new(@"@\*.*?\*@|<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex ClassAttribute = new("class=\"([^\"]*)\"", RegexOptions.Compiled);

    internal static readonly Rule[] Rules =
    [
        new("native-dialog", "Use IConfirmService.AskAsync (kit dialog) instead of the browser's confirm()/alert().",
            s => Regex.Matches(s, "Invoke(?:Void)?Async(?:<[^>]+>)?\\(\\s*\"(?:confirm|alert|prompt)\"").Count),
        new("glyph-icon", "Use <Icon Name=\"IconName.…\" /> (Aksel) instead of an emoji or symbol character.",
            s => s.EnumerateRunes().Count(IsGlyph)),
        new("raw-button", "Use the kit's <Button>, <Chip> or <ToggleGroup> instead of a raw <button>.",
            s => Regex.Matches(s, @"<button\b").Count),
        new("local-pill", "Use <Tag> (static label), <Chip> (interactive) or <Badge> (count) instead of a page-local chip/pill/badge/tag class.",
            s => ClassAttribute.Matches(s).Sum(m => m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(IsLocalPill))),
        new("bare-table", "Use the kit's <Table> (or class=\"ui-table\") so tables share one look.",
            s => Regex.Matches(s, @"<table\b(?![^>]*\bclass=)").Count),
        new("inline-colour", "Use a kit colour (Color=UiColor.… or var(--ui-color-…)) instead of a literal colour in style=.",
            s => Regex.Matches(s, "style=\"[^\"]*(?:#[0-9a-fA-F]{3,8}\\b|rgba?\\()").Count),
        new("loading-text", "Use <Spinner Label=\"…\" /> (or <Skeleton />) instead of bare «Loading…» text.",
            s => Regex.Matches(s, @">\s*(?:Loading|Laster)\b[^<]{0,40}?(?:\.\.\.|…)\s*<").Count),
        // 2026-12-15 (ui-rules.md rule 1, guard G1): every raw form control and disclosure is a kit component, and settings use the kit's cards.
        new("raw-input", "Use the kit's <TextInput>, <NumberInput>, <Checkbox>, <Radio>, <Switch> or <FilePicker> instead of a raw <input>.",
            s => Regex.Matches(s, @"<input\b").Count),
        new("raw-select", "Use the kit's <Select>, <EnumSelect> or <ValueSelect> instead of a raw <select>.",
            s => Regex.Matches(s, @"<select\b").Count),
        new("raw-details", "Use the kit's <Details> (reported open state, @ondetailstoggle) instead of a raw <details>.",
            s => Regex.Matches(s, @"<details\b").Count),
        new("raw-table", "Use the kit's <Table> instead of a raw <table>.",
            s => Regex.Matches(s, @"<table\b").Count),
        new("settings-class", "Use the kit's Card, FormStack and Switch instead of page-local settings-* classes.",
            s => ClassAttribute.Matches(s).Sum(m => m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(t => t.StartsWith("settings-", StringComparison.Ordinal)))),
    ];

    [Fact]
    public void Old_school_UI_only_shrinks()
    {
        var current = Scan();
        if (Environment.GetEnvironmentVariable("UI_TEMPLATE_WRITE_BASELINE") == "1")
        {
            Write(current);
            return;
        }

        var baseline = Read();
        var grown = new List<string>();
        var lowered = new List<string>();
        foreach (var rule in Rules)
        {
            var now = current.GetValueOrDefault(rule.Id) ?? [];
            var then = baseline.GetValueOrDefault(rule.Id) ?? [];
            foreach (var (file, count) in now)
                if (count > then.GetValueOrDefault(file))
                    grown.Add($"{file}: {rule.Id} {then.GetValueOrDefault(file)} → {count}. {rule.Fix}");
            foreach (var (file, count) in then)
                if (now.GetValueOrDefault(file) < count) lowered.Add($"{file}: {rule.Id} {count} → {now.GetValueOrDefault(file)}");
        }

        grown.Should().BeEmpty("new UI uses the BirkNext UI kit (frontend/BirkNext.Ui; see /ui-kit)");
        lowered.Should().BeEmpty("old-school UI was removed — well done; record it so it cannot come back: set UI_TEMPLATE_WRITE_BASELINE=1 and run the UiTemplate tests");
    }

    [Fact]
    public void The_rules_find_what_they_describe()
    {
        int Count(string id, string markup) => Rules.Single(r => r.Id == id).Count(markup);
        Count("native-dialog", "await JS.InvokeAsync<bool>(\"confirm\", \"Delete?\")").Should().Be(1);
        Count("glyph-icon", "<span>📭</span> <span>✓</span> 2 → 3").Should().Be(2, "arrows in text are words, not icons");
        Count("raw-button", "<button class=\"x\">a</button><Button>b</Button>").Should().Be(1);
        Count("local-pill", "<span class=\"mt-chip status-pill ui-tag dr-badge\">").Should().Be(3);
        Count("bare-table", "<table><table class=\"ui-table\"><Table>").Should().Be(1);
        Count("inline-colour", "<span style=\"color:#b91c1c\"></span><span style=\"width:2rem\"></span>").Should().Be(1);
        Count("loading-text", "<p>Loading testplans…</p><p>Laster ...</p>").Should().Be(2);
        Count("raw-input", "<input type=\"text\" /><TextInput Label=\"x\" /><InputText />").Should().Be(1);
        Count("raw-select", "<select><option>a</option></select><Select />").Should().Be(1);
        Count("raw-details", "<details><summary>x</summary></details><Details Summary=\"y\" />").Should().Be(1);
        Count("raw-table", "<table class=\"ui-table\"><Table>").Should().Be(1);
        Count("settings-class", "<div class=\"settings-card ui-card settings-row\">").Should().Be(2);
    }

    [Fact]
    public void The_kit_itself_is_clean()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(UiTemplatePaths.Kit, "Components"), "*.razor"))
        {
            var text = Comments.Replace(File.ReadAllText(file), "");
            foreach (var rule in Rules.Where(r => !r.Id.StartsWith("raw-", StringComparison.Ordinal)))
                rule.Count(text).Should().Be(0, $"{Path.GetFileName(file)} breaks {rule.Id} (the kit's own controls are the only raw buttons, inputs, selects, details and tables)");
        }
    }

    internal static Dictionary<string, Dictionary<string, int>> Scan()
    {
        var result = Rules.ToDictionary(r => r.Id, _ => new Dictionary<string, int>(StringComparer.Ordinal));
        var sep = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(UiTemplatePaths.Web, "*.razor", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(UiTemplatePaths.Web, "*.razor.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}"));
        foreach (var file in files)
        {
            var text = Comments.Replace(File.ReadAllText(file), "");
            var relative = Path.GetRelativePath(UiTemplatePaths.Web, file).Replace('\\', '/');
            foreach (var rule in Rules)
            {
                var count = rule.Count(text);
                if (count > 0) result[rule.Id][relative] = count;
            }
        }
        return result;
    }

    private static bool IsGlyph(Rune r) => r.Value is
        (>= 0x2300 and <= 0x23FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x2B00 and <= 0x2BFF) or (>= 0x1F300 and <= 0x1FAFF);

    private static bool IsLocalPill(string token) =>
        !token.StartsWith("ui-", StringComparison.Ordinal) && Regex.IsMatch(token, @"(?:^|-)(?:chip|pill|badge|tag)s?$");

    private static Dictionary<string, Dictionary<string, int>> Read()
    {
        if (!File.Exists(UiTemplatePaths.Baseline)) return [];
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int>>>(File.ReadAllText(UiTemplatePaths.Baseline)) ?? [];
    }

    private static void Write(Dictionary<string, Dictionary<string, int>> current)
    {
        var sorted = current.OrderBy(r => r.Key, StringComparer.Ordinal)
            .ToDictionary(r => r.Key, r => r.Value.OrderBy(f => f.Key, StringComparer.Ordinal).ToDictionary(f => f.Key, f => f.Value));
        var json = JsonSerializer.Serialize(sorted, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(UiTemplatePaths.Baseline, json.Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
    }
}
