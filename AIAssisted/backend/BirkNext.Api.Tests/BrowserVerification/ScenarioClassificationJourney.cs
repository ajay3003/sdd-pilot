using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>Runs only when the isolated host is configured AND <c>BIRKNEXT_M2LB_CLASSIFICATION_ARCHIVE</c> names the analysed M2LB archive.</summary>
public sealed class M2lbClassificationFactAttribute : FactAttribute
{
    public M2lbClassificationFactAttribute([System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null, [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1) : base(sourceFilePath, sourceLineNumber)
    {
        if (IsolatedBrowserHost.NotConfiguredReason() is { } reason) Skip = reason;
        else if (Environment.GetEnvironmentVariable(ScenarioClassificationJourney.ArchiveVariable) is not { Length: > 0 })
            Skip = $"{ScenarioClassificationJourney.ArchiveVariable} is not set (path to the M2LB archive of 2026-12-03, testdata/M2LB.zip).";
    }
}

/// <summary>
/// Scenario classification rules (2026-12-04) with the REAL M2LB archive the default rules were written from (M2LB.zip, import 2026-12-03), through
/// the real pages in the isolated host (which starts projects with the rules OFF, so every other journey verifies «off = as before»):
/// <list type="number">
/// <item>Rules off: Testoversikt's «Klassifiseringsregler» tile says «Av»; the figures of Testoversikt and Finn og forstå are read.</item>
/// <item>The M2LB default rules are recognised for the import (seed «m2lb») and switched on through the API — every one of them matches a document
/// of the real archive, and no module is new or missing.</item>
/// <item>Rules on: the tile shows the server's count; Testoversikt's acceptance scenarios and Finn og forstå's «Manuell» drop by at least SkoleService
/// US7's acceptance scenarios (counted independently from the archive's own spec.md), «Teknisk» rises by the same, and the totals are unchanged.</item>
/// <item>Switched off again: exactly the figures of step 1.</item>
/// </list>
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class ScenarioClassificationJourney(IsolatedBrowserHost host)
{
    public const string ArchiveVariable = "BIRKNEXT_M2LB_CLASSIFICATION_ARCHIVE";
    private const long ExpectedSize = 11569233;
    private const string ExpectedSha256 = "98c4c23c88a0c3aab4eddfef0cbe002b0560b01536209f9001aee42d03974560";

    [M2lbClassificationFact]
    public async Task M2LB_default_rules_move_technical_work_out_of_the_manual_figures_and_off_restores_them()
    {
        var bytes = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(ArchiveVariable)!);
        bytes.LongLength.Should().Be(ExpectedSize, "the named archive must be the M2LB.zip the rules were written from");
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant().Should().Be(ExpectedSha256);
        var us7 = AcceptanceScenariosOf(bytes, "SkoleService/specs/001-skoleservice/spec.md", "7");
        us7.Should().Be(12, "the independent count of SkoleService US7's acceptance scenarios in the archive");

        var context = await host.NewContextAsync();
        var s = await TestOverviewBrowserSession.OpenAsync(host, context);
        await s.ImportArchiveAsync("M2LB-rules", bytes, timeoutMs: 900000);
        var request = await s.Page.RunAndWaitForRequestAsync(
            () => ModuleFirstSteps.GotoChoosingAllModulesAsync(s.Page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
            r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
        var key = Uri.UnescapeDataString(KeyRe().Match(request.Url).Groups[1].Value);
        var off = await ReadFiguresAsync(s.Page);

        // 1. Rules off (the isolated host's start). Since 2026-12-04 the «Klassifiseringsregler» tile is shown only when the rules need attention.
        (off.TileState ?? "off").Should().Be("off");
        var settings = await TestOverviewCaseSeeding.GetAsync<ScenarioClassificationSettings>(host, s.Page, $"api/test-plan-suggestions/classification?projectKey={Uri.EscapeDataString(key)}");
        settings.Should().NotBeNull();
        settings!.Enabled.Should().BeFalse();
        settings.Seed.Should().Be("m2lb", "the M2LB default rules are recognised for the import");
        settings.Rules.Should().HaveCount(31);

        // 2. Switched on.
        await TestOverviewCaseSeeding.SendAsync<ScenarioClassificationSettings>(host, s.Page, "PUT", "api/test-plan-suggestions/classification",
            new SaveScenarioClassificationRequest(key, settings with { Enabled = true }));
        var status = await TestOverviewCaseSeeding.GetAsync<ScenarioClassificationStatus>(host, s.Page, $"api/test-plan-suggestions/classification/status?projectKey={Uri.EscapeDataString(key)}");
        status!.Enabled.Should().BeTrue();
        status.RulesWithoutMatch.Should().BeEmpty("every default rule matches a document of the archive it was written from");
        status.NewModules.Should().BeEmpty("the seed knows every module of the archive");
        status.DeletedModules.Should().BeEmpty();
        status.TechnicalByRules.Should().BeGreaterThanOrEqualTo(us7);

        // 3. Rules on. Nothing needs attention (no new, deleted or unmatched), so the tile is not shown; when it is, it shows the server's count.
        var on = await ReadFiguresAsync(s.Page);
        if (on.TileState is not null) on.TileTechnical.Should().Be(status.TechnicalByRules, "the tile shows the server's count");
        // 2026-12-04: Testoversikt applies the rules to its own rows, so whole technical documents leave its figures — their acceptance scenarios AND
        // their requirements without a scenario — whatever the discovery covered. Independent counts from the archive's own documents:
        var technicalScenarios = us7 + TechnicalDocuments.Sum(d => AcceptanceScenariosOf(bytes, d, null));
        var technicalRequirements = TechnicalDocuments.Sum(d => RequirementIdsOf(bytes, d));
        technicalScenarios.Should().BeGreaterThan(us7, "the premise: the technical documents hold acceptance scenarios");
        technicalRequirements.Should().BePositive("the premise: and requirements");
        (off.Acceptance - on.Acceptance).Should().BeGreaterThanOrEqualTo(technicalScenarios, "Testoversikt leaves the rules' technical scenarios out of its figures");
        (off.Requirements - on.Requirements).Should().BeGreaterThan(0, "and the technical documents' requirements without a scenario");
        await WriteFiguresAsync(s.Page, key, off, on);
        on.Acceptance.Should().Be(ExpectedManualAcceptance, "M2LB.zip with the default rules: the acceptance scenarios left for manual testing");
        on.Requirements.Should().Be(ExpectedManualRequirements, "and the requirements without a scenario");
        (off.Manual - on.Manual).Should().BeGreaterThanOrEqualTo(us7, "Finn og forstå's «Manuell» follows the rules");
        (on.Technical - off.Technical).Should().Be(off.Manual - on.Manual, "what leaves «Manuell» arrives in «Teknisk»");
        on.All.Should().Be(off.All, "nothing is deleted");

        // 4. Off again = exactly as before.
        await TestOverviewCaseSeeding.SendAsync<ScenarioClassificationSettings>(host, s.Page, "PUT", "api/test-plan-suggestions/classification",
            new SaveScenarioClassificationRequest(key, settings with { Enabled = false }));
        var again = await ReadFiguresAsync(s.Page);
        again.Should().Be(off);
    }

    private sealed record Figures(string? TileState, int? TileTechnical, int Acceptance, int Requirements, int Manual, int Technical, int All);

    /// <summary>Whole documents the M2LB default rules make technical (one per kind of rule: a module pattern, a document, the analysis folder).</summary>
    private static readonly string[] TechnicalDocuments =
        ["CdcReplay/specs/001-translate-adr-029/spec.md", "Proxy/specs/001-proxy-initial-setup/spec.md", "Proxy/specs/002-adr026-health-checks/spec.md",
         "Frontend/specs/004-settings-devmode/spec.md", "TjenesteService/specs/006-remove-ingest-duplicate/spec.md"];

    /// <summary>
    /// Testoversikt's manual figures for M2LB.zip with the default rules on (measured 2026-12-04 in this journey). The rules alone: this journey
    /// runs no discovery. A complete discovery classifies 7 more acceptance scenarios as technical (by their content, and requirements traced to a
    /// technical story), which gives the backend's figure of 339 (SourceDrivenPlanningTests.M2lbClassificationFigures, the «DIFF» lines).
    /// </summary>
    private const int ExpectedManualAcceptance = 346, ExpectedManualRequirements = 428;

    /// <summary>Testoversikt's tile and acceptance scenarios, then Finn og forstå's Manuell/Teknisk/Alle — as the pages show them.</summary>
    private async Task<Figures> ReadFiguresAsync(IPage page)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mto-kpis").WaitForAsync(new() { Timeout = 300000 });
        var tile = page.Locator("[data-testid=mto-widget][data-widget='metric.classificationRules']");
        await page.Locator("[data-testid=mto-basis-part][data-key=acceptance]").WaitForAsync(new() { Timeout = 120000 });
        var shown = await tile.CountAsync() > 0;
        var state = shown ? await tile.GetAttributeAsync("data-state") : null;
        // 2026-12-06: the count is no longer shown in Manual Testing (no technical figures there); the tile keeps it as an attribute.
        int? technical = shown && await tile.GetAttributeAsync("data-technical-by-rules") is { Length: > 0 } byRules ? int.Parse(byRules) : null;
        var acceptance = int.Parse((await page.Locator("[data-testid=mto-basis-part][data-key=acceptance]").GetAttributeAsync("data-value"))!);
        var requirements = int.Parse((await page.Locator("[data-testid=mto-basis-part][data-key=requirements]").GetAttributeAsync("data-value"))!);

        await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 300000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 600000 });
        await page.GetByTestId("mtd-kind-view").WaitForAsync(new() { Timeout = 120000 });
        await page.WaitForTimeoutAsync(3000); // the complete figures arrive from the server after the page's own
        async Task<int> View(string view) => Number(await page.Locator($"[data-testid=mtd-kind-view-option][data-view={view}] .mtw-seg-n").InnerTextAsync());
        return new(state, technical, acceptance, requirements, await View("Manual"), await View("Technical"), await View("All"));
    }

    /// <summary>The server's Testoversikt rows per document with the rules on (manual = no «Teknisk» decision), written to the evidence folder
    /// (classification-figures.txt) so a figure that differs can be traced to its document.</summary>
    private async Task WriteFiguresAsync(IPage page, string key, Figures off, Figures on)
    {
        var overview = await TestOverviewCaseSeeding.GetAsync<ManualTestingOverview>(host, page, $"api/test-plan-suggestions/project/overview?projectKey={Uri.EscapeDataString(key)}");
        if (overview is null) return;
        static string K(string? path, string identity) => $"{(path ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant()}|{identity}";
        var technical = overview.MethodDecisions.Where(d => d.Kind == ScenarioTestKind.Technical && d.SourceIdentity is not null)
            .Select(d => K(d.SpecificationPath, d.SourceIdentity!)).ToHashSet(StringComparer.Ordinal);
        var text = new System.Text.StringBuilder($"page off {off}{Environment.NewLine}page on {on}{Environment.NewLine}");
        foreach (var spec in overview.Specifications.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
            text.AppendLine($"{spec.Path} | scenarios {spec.Scenarios.Count(x => !x.RequirementOnly)} → manual {spec.Scenarios.Count(x => !x.RequirementOnly && !technical.Contains(K(spec.Path, x.Identity)))}"
                + $" | requirements {spec.Scenarios.Count(x => x.RequirementOnly)} → manual {spec.Scenarios.Count(x => x.RequirementOnly && !technical.Contains(K(spec.Path, x.Identity)))}");
        Directory.CreateDirectory(host.EvidenceDirectory);
        await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "classification-figures.txt"), text.ToString());
    }

    private static int Number(string text) => int.Parse(Regex.Replace(text, @"[^\d]", ""));

    /// <summary>An independent count: the acceptance scenarios («n. **Given**») under one user story (null = every story) of one specification in the archive.</summary>
    private static int AcceptanceScenariosOf(byte[] archive, string specification, string? story)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        var entry = zip.Entries.Single(e => e.FullName.Replace('\\', '/').EndsWith(specification, StringComparison.Ordinal));
        using var reader = new StreamReader(entry.Open());
        var count = 0;
        var inStory = false;
        foreach (var line in reader.ReadToEnd().Split('\n'))
        {
            if (StoryHeadingRe().Match(line) is { Success: true } heading) { inStory = story is null || heading.Groups[1].Value == story; continue; }
            if (inStory && line.StartsWith("## ", StringComparison.Ordinal)) inStory = false;
            if (inStory && ScenarioRe().IsMatch(line)) count++;
        }
        return count;
    }

    /// <summary>An independent count: the distinct requirement ids («FR-001») one specification in the archive names.</summary>
    private static int RequirementIdsOf(byte[] archive, string specification)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        var entry = zip.Entries.Single(e => e.FullName.Replace('\\', '/').EndsWith(specification, StringComparison.Ordinal));
        using var reader = new StreamReader(entry.Open());
        return RequirementRe().Matches(reader.ReadToEnd()).Select(m => m.Value).Distinct(StringComparer.Ordinal).Count();
    }

    [GeneratedRegex(@"\bFR-\d+[a-z]?\b")]
    private static partial Regex RequirementRe();

    [GeneratedRegex(@"projectKey=([^&]+)")]
    private static partial Regex KeyRe();

    [GeneratedRegex(@"^#{2,4}\s*(?:User Story|Brukerhistorie)\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex StoryHeadingRe();

    [GeneratedRegex(@"^\s*\d+\.\s*\*\*(?:Given|Gitt)\*\*", RegexOptions.IgnoreCase)]
    private static partial Regex ScenarioRe();
}
