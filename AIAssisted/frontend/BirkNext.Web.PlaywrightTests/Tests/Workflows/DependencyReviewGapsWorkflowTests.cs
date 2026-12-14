using BirkNext.JourneyData;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14 (test-lead audit of an M2LB story): Dependency Review › Build &amp; supply chain on a SYNTHETIC multi-module source built at test time
/// (<see cref="DependencyReviewGapsSource"/>, journey-data/dependency-review-gaps; nothing is written to testdata). A test lead imports the source,
/// reviews it and reads: the package at three versions inside one source by module, the indirect packages (one lock file: partly checked), the
/// override reference, NU1608 in a test project and NU1903 in a production project, the ignore file's exception — and the headline names every
/// limit. Then a second import without a lock file says «Indirect packages not checked: no lock file in source». Nothing leaves the machine:
/// the source review contacts no registry or advisory source.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class DependencyReviewGapsWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";

    /// <summary>Imports the synthetic source as a new project and reviews it in Dependency Review; returns the result locator.</summary>
    private async Task<ILocator> ImportAndReviewAsync(IPage page, string name, byte[] zip)
    {
        await SyntheticProjects.ImportAndUseAsync(page, name, zip);
        await page.GotoAsync(Url("dependency-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("dr-landing-primary")).ToContainTextAsync(name, new() { Timeout = 240000 });
        var run = page.GetByTestId("dr-landing-run");
        await Assertions.Expect(run).ToBeEnabledAsync(new() { Timeout = 240000 });
        await run.ClickAsync();
        var result = page.GetByTestId("dr-result");
        await Assertions.Expect(result).ToBeVisibleAsync(new() { Timeout = 300000 });
        await Assertions.Expect(page.GetByTestId("dr-landing-reviewed")).ToBeVisibleAsync(new() { Timeout = 120000 });
        output.WriteLine($"{name}: reviewed · {await page.GetByTestId("dr-result-identity").InnerTextAsync()}");
        return result;
    }

    [BrowserFact]
    public async Task A_test_lead_sees_versions_inside_one_source_indirect_packages_build_settings_and_ignore_files()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();

        // 1. Import the synthetic source (its own package family, so its .Common package is private) and review it.
        var name = SyntheticProjects.NewName("DrGaps");
        await ImportAndReviewAsync(page, name, DependencyReviewGapsSource.Zip(name, lockFile: true, ignoreEntries: true));

        // 2. The Summary says how much there is to look at and opens the section.
        var summary = page.GetByTestId("dr-summary-supply-chain");
        await Assertions.Expect(summary).ToContainTextAsync("to look at", new() { Timeout = 60000 });
        await summary.GetByRole(AriaRole.Button).ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=dr-section][data-section=supply-chain]")).ToHaveAttributeAsync("aria-current", "true");
        var panel = page.GetByTestId("dr-supply-chain");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        var headline = page.GetByTestId("dr-sc-headline");
        await Assertions.Expect(headline).ToHaveAttributeAsync("data-state", "ReadyWithLimits");
        var line = await page.GetByTestId("dr-sc-summary").InnerTextAsync();
        output.WriteLine($"[1] Headline: {(await headline.InnerTextAsync()).Replace('\n', ' ')}");

        // 3. Gap 1: three versions of the own .Common package inside one source, by module, with the reason it matters.
        var row = page.GetByTestId("dr-sc-in-source-row");
        await Assertions.Expect(row).ToHaveCountAsync(1);
        await Assertions.Expect(row).ToContainTextAsync($"{name}.Common: 6.6.0 in 4 projects · 6.3.0 in PersonService (2) · 6.2.0 in MeldingsutvekslerReceiver (2)");
        await Assertions.Expect(page.GetByTestId("dr-sc-in-source")).ToContainTextAsync("Older modules may still carry what the newer version fixed.");

        // 4. Gap 2: one lock file of eight projects, the private package's own dependencies, the override.
        await Assertions.Expect(page.GetByTestId("dr-sc-indirect-coverage")).ToHaveAttributeAsync("data-state", "Partial");
        await Assertions.Expect(page.GetByTestId("dr-sc-indirect-coverage")).ToContainTextAsync("1 of 8 projects");
        await Assertions.Expect(page.GetByTestId("dr-sc-private")).ToContainTextAsync($"{name}.Common's own dependencies are not checked");
        await Assertions.Expect(page.Locator("[data-testid=dr-sc-override][data-package='Microsoft.Bcl.Cryptography']")).ToContainTextAsync("Override of an indirect version");
        await page.GetByTestId("dr-sc-indirect-list-toggle").ClickAsync();
        await Assertions.Expect(page.GetByTestId("dr-sc-indirect-package").Filter(new() { HasText = DependencyReviewGapsSource.VulnerableTransitive })).ToHaveCountAsync(1);

        // 5. Gap 3: NU1608 in the test project is context (its meaning in the tooltip); NU1903 in production is to look at.
        var nu1608 = page.Locator("[data-testid=dr-sc-build-finding][data-code=NU1608]");
        await Assertions.Expect(nu1608).ToContainTextAsync($"NU1608 suppressed in {name}.Proxy.Integration (test project)");
        (await nu1608.Locator(".ui-check-row-label").GetAttributeAsync("title")).Should().StartWith("Dependency version outside the declared range");
        await Assertions.Expect(page.Locator("[data-testid=dr-sc-build-finding][data-code=NU1903]")).ToHaveAttributeAsync("data-concern", "Attention");
        line.Should().Contain($"NU1903 suppressed in {name}.PersonService.Api").And.Contain("1 of 8 projects", "the headline names every limit");

        // 6. Gap 4: the ignore file's exception, and the comments-only Trivy file has none.
        await Assertions.Expect(page.Locator("[data-testid=dr-sc-ignore-entry]")).ToHaveAttributeAsync("data-id", DependencyReviewGapsSource.AdvisoryId);
        await Assertions.Expect(page.Locator("[data-testid=dr-sc-ignore-file][data-path='.trivyignore']")).ToContainTextAsync("No active exceptions");
        var problems = new List<string>();
        await RealM2lbChecks.NoHorizontalScrollAsync(page, "Build & supply chain", problems);
        problems.Should().BeEmpty();

        // 7. A deep link opens the section on the stored review.
        await page.GotoAsync(Url("dependency-review?section=supply-chain"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("[data-testid=dr-section][data-section=supply-chain]")).ToHaveAttributeAsync("aria-current", "true", new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId("dr-sc-in-source-row")).ToHaveCountAsync(1, new() { Timeout = 60000 });

        // 8. Another source without a lock file: indirect packages are honestly not checked — never «no advisories».
        var bare = SyntheticProjects.NewName("DrGapsNoLock");
        await ImportAndReviewAsync(page, bare, DependencyReviewGapsSource.Zip(bare, lockFile: false, ignoreEntries: false));
        await page.Locator("[data-testid=dr-section][data-section=supply-chain]").ClickAsync();
        await Assertions.Expect(page.GetByTestId("dr-sc-indirect-coverage")).ToHaveAttributeAsync("data-state", "NotChecked", new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByTestId("dr-sc-indirect-coverage")).ToContainTextAsync("Indirect packages not checked: no lock file in source");
        await Assertions.Expect(page.GetByTestId("dr-sc-summary")).ToContainTextAsync("Indirect packages not checked: no lock file in source");
        await Assertions.Expect(page.Locator("[data-testid=dr-sc-ignore-file][data-path='.vulnerable-packages-ignore']")).ToContainTextAsync("No active exceptions");
        output.WriteLine($"[8] {bare}: {(await page.GetByTestId("dr-sc-summary").InnerTextAsync()).Replace('\n', ' ')}");

        pageErrors.Should().BeEmpty();
    }
}
