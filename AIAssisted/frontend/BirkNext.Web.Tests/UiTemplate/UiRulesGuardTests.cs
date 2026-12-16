using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-15 (user: «We need to follow some general rules… This happens again and again.»): the guards of AIAssisted/docs/ui-rules.md. Each guard
/// is a source scan of BirkNext.Web; what exists today is recorded per file in ui-rules-baseline.json, and a file may only go DOWN. A new violation
/// fails with the rule number and the fix. Each guard's baseline total is also capped below (<see cref="Ceilings"/>), so the baseline file cannot
/// grow either: lower the ceiling when a redesign job lowers the baseline. To record lower numbers after a fix:
///   set UI_RULES_WRITE_BASELINE=1 and run the UiRulesGuardTests (repo scripts / dotnet &lt;dll&gt; -filterVSTest "FullyQualifiedName~UiRulesGuardTests").
/// G1 (rule 1, kit only) is UiTemplateSourceScanTests; G8 (rule 17, guide + Feature Visibility) is FeatureVisibilityInventoryTests and
/// UserGuidePageTests.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class UiRulesGuardTests
{
    internal sealed record SourceFile(string Relative, string Text);

    internal sealed record Guard(string Id, int Rule, string Fix, Func<SourceFile, int> Count);

    internal static string BaselinePath => Path.Combine(UiTemplatePaths.Frontend, "BirkNext.Web.Tests", "UiTemplate", "ui-rules-baseline.json");
    internal static string InventoryPath => Path.Combine(UiTemplatePaths.RepositoryRoot, "AIAssisted", "docs", "readiness-page-inventory.md");

    /// <summary>The most each guard's baseline may hold in total (the count when the guards were introduced). Only ever lowered.</summary>
    internal static readonly Dictionary<string, int> Ceilings = new(StringComparer.Ordinal)
    {
        ["g2-product-title"] = 11,
        ["g3-long-text"] = 431,
        ["g3-paragraphs"] = 642,
        ["g4-file-reference"] = 6,
        ["g5-disabled-without-reason"] = 417,
        ["g5-icon-only-without-name"] = 0,
        ["g6-success-summary"] = 0,
        ["g6-repeated-readiness"] = 7,
        ["g6b-own-prerequisites"] = 53,
        ["g6c-readiness-outside-template"] = 16,
        ["g7-small-font"] = 1550,
        ["g7-far-end-status"] = 19,
    };

    // ── The rules' scans ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Rule 5: project and product names are evidence badges, never words of a title.</summary>
    internal static readonly string[] DeniedTitleWords = ["M2LB", "YARP", "Wolverine", "Terraform", "Azure Service Bus", "Service Bus", "Altinn"];

    /// <summary>Rule 3: the most words a literal paragraph or visible text parameter may have.</summary>
    internal const int MaxLiteralWords = 25;

    /// <summary>Rule 3: the most literal paragraphs (of 6 words or more) a page file may hold; each one above counts.</summary>
    internal const int MaxLiteralParagraphs = 6;

    /// <summary>Rule 3: the kit's smallest text token (--ui-font-size-sm) in rem.</summary>
    internal const double SmallestFontRem = 0.8125;

    private static readonly Regex RazorComments = new(@"@\*.*?\*@|<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex LineComments = new(@"(?m)^\s*//.*$", RegexOptions.Compiled);
    private static readonly Regex CssComments = new(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Denied = new(@"\b(?:" + string.Join("|", DeniedTitleWords.OrderByDescending(w => w.Length).Select(Regex.Escape)) + @")\b", RegexOptions.Compiled);
    private static readonly Regex Markup = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex RazorExpression = new(@"@\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)|@[\w.]+(?:\([^)]*\))?", RegexOptions.Compiled);
    private static readonly Regex Paragraph = new(@"<p\b[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex TextParameter = new(@"\b(?:Description|Lead|Help|Text|Message|Summary|Intro|Subtitle|Note|Hint)=""([^""@][^""]*)""", RegexOptions.Compiled);
    private static readonly Regex FileReference = new(@"\b[\w-]+\.(?:cs|json|tfvars|tf|ya?ml|xml|razor|csproj|bicep|ps1):\d+\b|\bappsettings(?:\.[\w-]+)?\.json\b", RegexOptions.Compiled);
    private static readonly Regex AllowedReferencePlaces = new(
        @"<(SourceRef|CodeChip|InfoTip|CopyText)\b[^>]*/>|<(SourceRef|CodeChip|InfoTip)\b.*?</\2>|\b(?:title|Title|Tooltip|Tip|SummaryTitle|StatusTooltip|AriaLabel|aria-label|CopyTooltip)=""[^""]*""|\bdata-[\w-]+=""[^""]*""",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex StringLiteral = new(@"""(?:[^""\\\r\n]|\\.)*""", RegexOptions.Compiled);
    private static readonly Regex OwnPrerequisites = new(
        @"(?<![.\w])(?:[Ff]orutsetning\w*|[Pp]rerequisites?)(?![\w(])|\bav \d+\b[^<\n""]{0,40}\bmangler\b|\b\d+ of \d+\b[^<\n""]{0,40}\bmissing\b|\b[Nn]este steg\b|\b[Nn]ext step\b",
        RegexOptions.Compiled);
    private static readonly Regex SuccessSummary = new(
        @"<(?:Alert\b[^>]*\bSeverity=""AlertSeverity\.Success""|Callout\b[^>]*(?:Color|Tone|Severity)=""[^""]*Success"")",
        RegexOptions.Compiled);
    private static readonly Regex AlertEnd = new(@"</Alert>|</Callout>", RegexOptions.Compiled);
    private static readonly Regex GreenWords = new(@"(?i)\b(?:ready|klar|no findings|ingen funn|all checks|alt er i orden|passed|bestått|healthy)\b", RegexOptions.Compiled);
    private static readonly Regex FontSize = new(@"font-size\s*:\s*(?:([\d.]+)(rem|px|em)\b|(xx-small|x-small|smaller))", RegexOptions.Compiled);
    private static readonly Regex CssRule = new(@"([^{}]+)\{([^{}]*)\}", RegexOptions.Compiled);

    internal static readonly Guard[] Guards =
    [
        new("g2-product-title", 5, "Use a generic title (e.g. «Gateway Review», «Infrastructure»); show the detected product as an evidence Tag (ReadinessPage Evidence).",
            f => f.Relative.EndsWith(".css", StringComparison.Ordinal) ? 0 : Titles(f.Text).Sum(t => Denied.Matches(t).Count)),
        new("g3-long-text", 3, $"Keep a paragraph or text parameter to {MaxLiteralWords} words; move the explanation to a tooltip, a fold-out or the user guide («Slik gjør du»).",
            f => !f.Relative.EndsWith(".razor", StringComparison.Ordinal) || IsGuide(f) ? 0
                : Paragraph.Matches(f.Text).Count(m => Words(Visible(m.Groups[1].Value)) > MaxLiteralWords)
                  + TextParameter.Matches(f.Text).Count(m => Words(m.Groups[1].Value) > MaxLiteralWords)),
        new("g3-paragraphs", 3, $"A page holds at most {MaxLiteralParagraphs} literal paragraphs: one purpose line, then cards and badges; explanations in tooltips, fold-outs or the guide.",
            f => !IsPage(f) || IsGuide(f) ? 0 : Math.Max(0, Paragraph.Matches(f.Text).Count(m => Words(Visible(m.Groups[1].Value)) >= 6) - MaxLiteralParagraphs)),
        new("g4-file-reference", 4, "No file names or file:line in visible text: use the kit SourceRef or CodeChip, a tooltip or the «Where this comes from» fold-out.",
            f => f.Relative.EndsWith(".razor", StringComparison.Ordinal) ? FileReference.Matches(AllowedReferencePlaces.Replace(f.Text, "")).Count
                : IsTextBuilder(f) ? StringLiteral.Matches(f.Text).Sum(m => FileReference.Matches(m.Value).Count) : 0),
        new("g5-disabled-without-reason", 10, "A disabled Button says why: DisabledReason=\"…\" (or Title), or put it in an ActionBar with DisabledReason.",
            f => ButtonTags(f).Count(t => Regex.IsMatch(t, @"\bDisabled=""(?!false"")") && !Regex.IsMatch(t, @"\b(?:DisabledReason|Title|title)="))),
        new("g5-icon-only-without-name", 10, "An icon-only Button needs AriaLabel=\"…\" (its accessible name) and a Title tooltip.",
            f => ButtonTags(f).Count(t => t.EndsWith("/>", StringComparison.Ordinal) && Regex.IsMatch(t, @"\bIcon(?:After)?=") && !Regex.IsMatch(t, @"\b(?:AriaLabel|aria-label|Title|title)="))),
        new("g6-success-summary", 6, "A green «ready / no findings» summary comes from the shared readiness engine (ReadinessPage / ReadinessCard), never a hand-coded success Alert or Callout.",
            f => !IsReviewPage(f) ? 0 : SuccessSummary.Matches(f.Text).Count(m => GreenWords.IsMatch(Visible(UntilClosed(f.Text, m.Index))))),
        new("g6-repeated-readiness", 7, "Readiness once per page: one pill in the title row and one card (ReadinessPage renders both); never a banner per tab.",
            f => !f.Relative.EndsWith(".razor", StringComparison.Ordinal) ? 0
                : new[] { @"<ReadinessCard\b|@\w*Readiness\w*Card\(", @"<ReadinessPill\b", @"<\w*Readiness\w*(?:Panel|Banner)\b" }
                    .Sum(p => Math.Max(0, Regex.Matches(f.Text, p).Count - 1))),
        new("g6b-own-prerequisites", 0, "Prerequisites are ReadinessEngine facts shown by ReadinessPage (pill + card); no page-built «forutsetninger», counters or «Neste steg» boxes.",
            f => !f.Relative.EndsWith(".razor", StringComparison.Ordinal) || IsGuide(f) || UsesReadinessKit(f.Text) ? 0
                : OwnPrerequisites.Matches(f.Text).Count),
        new("g6c-readiness-outside-template", 0, "A page that checks readiness before its action renders through the kit ReadinessPage (no ReadinessCard/ReadinessPill of its own); see readiness-page-inventory.md.",
            f => 0), // computed from the files and the inventory in Scan()
        new("g7-small-font", 3, $"Use the kit's text sizes (var(--ui-font-size-sm) is the smallest, {SmallestFontRem}rem); no smaller page font-size.",
            f => !f.Relative.EndsWith(".razor.css", StringComparison.Ordinal) ? 0 : FontSize.Matches(f.Text).Count(IsTooSmall)),
        new("g7-far-end-status", 8, "Put the status Tag next to its label (a kit Card or CheckRow), not at the far end of a full-width row (justify-content: space-between).",
            f => !f.Relative.EndsWith(".razor.css", StringComparison.Ordinal) ? 0
                : CssRule.Matches(f.Text).Count(m => Regex.IsMatch(m.Groups[1].Value, @"(?i)(?:row|item|line)\b") && Regex.IsMatch(m.Groups[2].Value, @"justify-content\s*:\s*space-between"))),
    ];

    // ── The tests ────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static TheoryData<string> GuardIds
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var guard in Guards) data.Add(guard.Id);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(GuardIds))]
    public void Each_guard_only_shrinks(string id)
    {
        var current = Scan();
        if (Environment.GetEnvironmentVariable("UI_RULES_WRITE_BASELINE") == "1")
        {
            Write(current);
            return;
        }
        var guard = Guards.Single(g => g.Id == id);
        var now = current.GetValueOrDefault(id) ?? [];
        var then = Read().GetValueOrDefault(id) ?? [];
        var grown = now.Where(f => f.Value > then.GetValueOrDefault(f.Key))
            .Select(f => $"{f.Key}: {id} {then.GetValueOrDefault(f.Key)} → {f.Value}. Rule {guard.Rule} (AIAssisted/docs/ui-rules.md): {guard.Fix}").ToList();
        var lowered = then.Where(f => now.GetValueOrDefault(f.Key) < f.Value).Select(f => $"{f.Key}: {id} {f.Value} → {now.GetValueOrDefault(f.Key)}").ToList();
        grown.Should().BeEmpty($"rule {guard.Rule} of AIAssisted/docs/ui-rules.md holds for new UI");
        lowered.Should().BeEmpty("a violation was fixed — well done; record it so it cannot come back: set UI_RULES_WRITE_BASELINE=1 and run the UiRulesGuardTests");
    }

    [Fact]
    public void The_baseline_never_grows_past_its_ceiling()
    {
        var baseline = Read();
        foreach (var guard in Guards)
        {
            var total = (baseline.GetValueOrDefault(guard.Id) ?? []).Values.Sum();
            total.Should().BeLessThanOrEqualTo(Ceilings[guard.Id], $"{guard.Id} may only shrink; a new violation is fixed, not added to ui-rules-baseline.json");
        }
        Ceilings.Keys.Should().BeEquivalentTo(Guards.Select(g => g.Id), "every guard has a ceiling");
    }

    /// <summary>G6d: the ReadinessPage migration queue is done when nothing is left on the G6c baseline. The coordinator removes the skip in the
    /// last migration job; this is the only skipped guard.</summary>
    [Fact(Skip = "until the migration queue completes")]
    public void Every_page_that_checks_readiness_uses_the_ReadinessPage_template()
    {
        (Read().GetValueOrDefault("g6c-readiness-outside-template") ?? []).Should().BeEmpty("every page in readiness-page-inventory.md marked «needed» has migrated");
    }

    /// <summary>G6c for new pages: every routable page is classified in the inventory, so a new page with an action cannot slip past the template.</summary>
    [Fact]
    public void Every_routable_page_is_in_the_readiness_page_inventory()
    {
        var inventory = Inventory();
        var listed = inventory.Select(r => r.Source).ToHashSet(StringComparer.Ordinal);
        var pages = Directory.EnumerateFiles(Path.Combine(UiTemplatePaths.Web, "Pages"), "*.razor", SearchOption.AllDirectories)
            .Select(f => (File: f, Text: File.ReadAllText(f)))
            .Where(p => Regex.IsMatch(p.Text, @"(?m)^@page\b") && !p.Text.Contains("RedirectOnlyPage", StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(UiTemplatePaths.Web, p.File).Replace('\\', '/')).ToList();
        pages.Should().NotBeEmpty();
        pages.Where(p => !listed.Contains(p)).Should().BeEmpty("every page is classified in AIAssisted/docs/readiness-page-inventory.md (needed / yes / not needed / other, with the reason)");
        foreach (var row in inventory)
        {
            File.Exists(Path.Combine(UiTemplatePaths.Web, row.Source)).Should().BeTrue($"the inventory row «{row.Page}» names an existing file ({row.Source})");
            row.Template.Should().MatchRegex(@"^(?:yes|needed|not needed|other)\b", $"«{row.Page}»: the template column is yes, needed, not needed (reason) or other (reason)");
            if (row.Template.StartsWith("needed", StringComparison.Ordinal)) row.Job.Should().NotBeNullOrWhiteSpace($"«{row.Page}» needs the template, so a job migrates it");
            if (row.Template.StartsWith("not needed", StringComparison.Ordinal) || row.Template.StartsWith("other", StringComparison.Ordinal))
                row.Template.Length.Should().BeGreaterThan(12, $"«{row.Page}» says why it does not need the template");
            if (row.Template.StartsWith("yes", StringComparison.Ordinal))
                OnTemplate(File.ReadAllText(Path.Combine(UiTemplatePaths.Web, row.Source))).Should().BeTrue($"«{row.Page}» is marked as using the template");
        }
    }

    [Fact]
    public void Headless_E2E_renders_through_the_ReadinessPage_template()
    {
        var text = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, "Pages", "HeadlessE2e.razor"));
        text.Should().Contain("<ReadinessPage ").And.NotContain("<ReadinessCard").And.NotContain("<ReadinessPill").And.NotContain("<PageTitleRow");
    }

    [Fact]
    public void The_scans_find_what_they_describe()
    {
        int Count(string id, string relative, string text) => Guards.Single(g => g.Id == id).Count(new SourceFile(relative, text));
        Count("g2-product-title", "Pages/X.razor", "<PageHeader Title=\"YARP Gateway Review\" /><h2>Azure Service Bus queues</h2><h3>Routes</h3>").Should().Be(2);
        Count("g2-product-title", "Services/X.cs", "new Tabs.TabItem(\"tf\", \"Terraform\")").Should().Be(1);
        var longText = string.Join(' ', Enumerable.Repeat("word", 26));
        Count("g3-long-text", "Pages/X.razor", $"<p>{longText}</p><p>short <strong>text</strong></p><Alert Description=\"{longText}\" />").Should().Be(2);
        Count("g3-paragraphs", "Pages/X.razor", "@page \"/x\"\n" + string.Concat(Enumerable.Repeat("<p>one two three four five six</p>", 8))).Should().Be(2);
        Count("g4-file-reference", "Pages/X.razor", "<span>OrderHandler.cs:42</span><SourceRef File=\"a/OrderHandler.cs\" Line=\"42\" /><span title=\"appsettings.json\">x</span> appsettings.QA.json").Should().Be(2);
        Count("g4-file-reference", "Services/XPresentation.cs", "var a = \"see main.tf:12\";").Should().Be(1);
        Count("g5-disabled-without-reason", "Pages/X.razor", "<Button Disabled=\"@x\" OnClick=\"() => Go()\">Run</Button><Button Disabled=\"@x\" DisabledReason=\"@why\">Run</Button><Button Disabled=\"false\">x</Button>").Should().Be(1);
        Count("g5-icon-only-without-name", "Pages/X.razor", "<Button Icon=\"IconName.Trash\" /><Button Icon=\"IconName.Trash\" AriaLabel=\"Delete\" /><Button Icon=\"IconName.Plus\">Add</Button>").Should().Be(1);
        Count("g6-success-summary", "Pages/XReview.razor", "<Alert Severity=\"AlertSeverity.Success\">Ready to run.</Alert><Alert Severity=\"AlertSeverity.Success\">Saved.</Alert>").Should().Be(1);
        Count("g6-repeated-readiness", "Pages/X.razor", "<ReadinessCard Report=\"@a\" /><ReadinessCard Report=\"@b\" /><ReadinessPill Report=\"@a\" />").Should().Be(1);
        Count("g6b-own-prerequisites", "Pages/X.razor", "<h2>Forutsetninger</h2><p>2 av 5 punkter mangler</p> @_overview.Prerequisites <Callout Title=\"Neste steg\" />").Should().Be(3);
        Count("g6b-own-prerequisites", "Pages/Y.razor", "<ReadinessPage Title=\"x\" /><h2>Forutsetninger</h2>").Should().Be(0, "a page on the template may name its prerequisites");
        Count("g7-small-font", "Pages/X.razor.css", ".a { font-size: 0.75rem; } .b { font-size: 12px; } .c { font-size: var(--ui-font-size-sm); } .d { font-size: .8125rem; }").Should().Be(2);
        Count("g7-far-end-status", "Pages/X.razor.css", ".x-row { display: flex; justify-content: space-between; } .x-head { justify-content: space-between; }").Should().Be(1);
    }

    [Fact]
    public void The_rules_and_the_agent_files_point_at_each_other()
    {
        var docs = Path.Combine(UiTemplatePaths.RepositoryRoot, "AIAssisted", "docs");
        var rules = File.ReadAllText(Path.Combine(docs, "ui-rules.md"));
        foreach (var template in new[] { "ReadinessPage", "ReviewPage", "ExplorerPage", "DashboardPage" }) rules.Should().Contain(template, "rule 0 names the four page templates");
        for (var rule = 0; rule <= 18; rule++) rules.Should().MatchRegex($@"(?m)^\#\#\# {rule}\. ", $"rule {rule} is in ui-rules.md");
        foreach (var agentFile in new[] { "AGENTS.md", "CLAUDE.md" })
        {
            var text = File.ReadAllText(Path.Combine(UiTemplatePaths.RepositoryRoot, agentFile));
            text.Should().Contain("AIAssisted/docs/ui-rules.md", $"{agentFile} links the rules").And.Contain("UiRulesGuardTests", $"{agentFile} says to run the guards");
        }
        File.ReadAllText(Path.Combine(UiTemplatePaths.RepositoryRoot, ".specify", "memory", "constitution.md")).Should().Contain("IV. Tester-first UI").And.Contain("ui-rules.md");
        File.ReadAllText(Path.Combine(docs, "ui-rules-checklist.md")).Should().Contain("baseline not grown");
    }

    // ── Scanning ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    internal static Dictionary<string, Dictionary<string, int>> Scan()
    {
        var result = Guards.ToDictionary(g => g.Id, _ => new Dictionary<string, int>(StringComparer.Ordinal));
        foreach (var file in Files())
            foreach (var guard in Guards)
            {
                var count = guard.Count(file);
                if (count > 0) result[guard.Id][file.Relative] = count;
            }

        // G6c: a kit ReadinessCard/ReadinessPill outside the template, or a page the inventory marks «needed» that is not on the template yet.
        var g6c = result["g6c-readiness-outside-template"];
        foreach (var file in Files().Where(f => f.Relative.EndsWith(".razor", StringComparison.Ordinal) && Regex.IsMatch(f.Text, @"<Readiness(?:Card|Pill)\b")))
            g6c[file.Relative] = 1;
        foreach (var row in Inventory().Where(r => r.Template.StartsWith("needed", StringComparison.Ordinal)))
        {
            var path = Path.Combine(UiTemplatePaths.Web, row.Source);
            if (File.Exists(path) && !OnTemplate(File.ReadAllText(path))) g6c[row.Source] = 1;
        }
        return result;
    }

    internal static IEnumerable<SourceFile> Files()
    {
        var sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(UiTemplatePaths.Web, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}wwwroot{sep}"))
            .Select(f => (Path: f, Relative: Path.GetRelativePath(UiTemplatePaths.Web, f).Replace('\\', '/')))
            .Where(f => f.Relative.EndsWith(".razor", StringComparison.Ordinal) || f.Relative.EndsWith(".razor.cs", StringComparison.Ordinal)
                        || f.Relative.EndsWith(".razor.css", StringComparison.Ordinal) || (f.Relative.StartsWith("Services/", StringComparison.Ordinal) && f.Relative.EndsWith(".cs", StringComparison.Ordinal)))
            .OrderBy(f => f.Relative, StringComparer.Ordinal)
            .Select(f => new SourceFile(f.Relative, Strip(f.Relative, File.ReadAllText(f.Path))))
            .ToList();
    }

    private static string Strip(string relative, string text) =>
        relative.EndsWith(".css", StringComparison.Ordinal) ? CssComments.Replace(text, "")
        : relative.EndsWith(".razor", StringComparison.Ordinal) ? LineComments.Replace(RazorComments.Replace(text, ""), "")
        : LineComments.Replace(text, "");

    private static IEnumerable<string> Titles(string text)
    {
        foreach (Match m in Regex.Matches(text, @"<(?:PageHeader|PageTitleRow|ReadinessPage|ReviewPage)\b[^>]*?\bTitle=""([^""]*)""")) yield return m.Groups[1].Value;
        foreach (Match m in Regex.Matches(text, @"<h([1-3])\b[^>]*>(.*?)</h\1>", RegexOptions.Singleline)) yield return Visible(m.Groups[2].Value);
        foreach (Match m in Regex.Matches(text, @"<PageTitle>(.*?)</PageTitle>", RegexOptions.Singleline)) yield return m.Groups[1].Value;
        foreach (Match m in Regex.Matches(text, @"new\s+(?:Tabs\.)?TabItem\(\s*""[^""]*""\s*,\s*""([^""]*)""")) yield return m.Groups[1].Value;
    }

    /// <summary>The alert or callout from its start to its end tag (at most 600 characters).</summary>
    private static string UntilClosed(string text, int start)
    {
        var length = Math.Min(600, text.Length - start);
        var end = AlertEnd.Match(text, start, length);
        return text.Substring(start, end.Success ? end.Index + end.Length - start : length);
    }

    private static string Visible(string html) => RazorExpression.Replace(Markup.Replace(html, " "), " ");

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));

    /// <summary>The user guide is where long explanations belong (rule 3), so the text budget does not apply to it.</summary>
    private static bool IsGuide(SourceFile f) => f.Relative.StartsWith("Components/Guide/", StringComparison.Ordinal) || f.Relative == "Pages/UserGuide.razor";

    private static bool IsPage(SourceFile f) => f.Relative.EndsWith(".razor", StringComparison.Ordinal) && Regex.IsMatch(f.Text, @"(?m)^@page\b");

    private static bool IsReviewPage(SourceFile f) => f.Relative.StartsWith("Pages/", StringComparison.Ordinal) && f.Relative.EndsWith(".razor", StringComparison.Ordinal)
        && Regex.IsMatch(f.Relative, "Review|Quality");

    /// <summary>The user-facing string builders: Presentation, Text and Names classes.</summary>
    private static bool IsTextBuilder(SourceFile f) => f.Relative.EndsWith(".cs", StringComparison.Ordinal) && Regex.IsMatch(Path.GetFileNameWithoutExtension(f.Relative), "(?:Presentation|Text|Names)$");

    /// <summary>The page renders through ReadinessPage, or through ReviewPage (which composes it).</summary>
    private static bool OnTemplate(string text) => Regex.IsMatch(text, @"<(?:ReadinessPage|ReviewPage)\b");

    private static bool UsesReadinessKit(string text) => Regex.IsMatch(text, @"<(?:Readiness(?:Page|Card|Pill)|ReviewPage)\b");

    private static bool IsTooSmall(Match m)
    {
        if (m.Groups[3].Success) return true;
        var value = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var rem = m.Groups[2].Value == "px" ? value / 16 : value;
        return rem < SmallestFontRem - 0.0001;
    }

    /// <summary>Every &lt;Button …&gt; tag (not ButtonGroup), read up to its closing &gt; outside quotes and parentheses (so «() =&gt; …» stays in).</summary>
    internal static IEnumerable<string> ButtonTags(SourceFile f)
    {
        if (!f.Relative.EndsWith(".razor", StringComparison.Ordinal)) yield break;
        var text = f.Text;
        foreach (Match m in Regex.Matches(text, @"<Button(?=[\s/>])"))
        {
            var inQuote = false;
            var depth = 0;
            for (var i = m.Index + m.Length; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '"') inQuote = !inQuote;
                else if (inQuote) continue;
                else if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
                else if (c == '>' && depth == 0 && text[i - 1] != '=')
                {
                    yield return text[m.Index..(i + 1)];
                    break;
                }
            }
        }
    }

    // ── The inventory ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    internal sealed record InventoryRow(string Page, string Source, string Action, string Today, string Template, string Job);

    /// <summary>The rows of the inventory's tables (columns: Page / tab · Source · Action · Readiness today · Template · Migrated by).</summary>
    internal static IReadOnlyList<InventoryRow> Inventory()
    {
        var rows = new List<InventoryRow>();
        foreach (var line in File.ReadAllLines(InventoryPath))
        {
            var cells = line.StartsWith('|')
                ? line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray()
                : Regex.Split(line.Trim(), @"\s{3,}");
            if (cells.Length < 6 || cells[0].StartsWith("Page", StringComparison.Ordinal) || cells[0].StartsWith("---", StringComparison.Ordinal)) continue;
            var source = Regex.Match(cells[1], "`([^`]+)`");
            if (!source.Success) continue;
            rows.Add(new InventoryRow(cells[0], source.Groups[1].Value, cells[2], cells[3], cells[4], cells[5]));
        }
        return rows;
    }

    private static Dictionary<string, Dictionary<string, int>> Read() =>
        File.Exists(BaselinePath) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int>>>(File.ReadAllText(BaselinePath)) ?? [] : [];

    private static readonly object WriteLock = new();

    private static void Write(Dictionary<string, Dictionary<string, int>> current)
    {
        var sorted = current.OrderBy(r => r.Key, StringComparer.Ordinal)
            .ToDictionary(r => r.Key, r => r.Value.OrderBy(f => f.Key, StringComparer.Ordinal).ToDictionary(f => f.Key, f => f.Value));
        var json = JsonSerializer.Serialize(sorted, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        lock (WriteLock) File.WriteAllText(BaselinePath, json.Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
    }
}
