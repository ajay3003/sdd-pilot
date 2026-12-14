using BirkNext.Web.PlaywrightTests.Fixtures;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 (user: «yes build it based on your suggestions»): the «M01 – Gradert tilgang (Kode 6/7)» page is gone (replaces
/// Kode67QuickRunWorkflowTests and Kode67SecurityWorkflowTests). The old address opens API Quality Review → Automated testplans with the Kode 6/7
/// API testplan selected; each case says who it runs as («Kjør som», a case handler from Test Data) and, in QA without a sign-in as that person,
/// Run is disabled with a tooltip naming the person. Nothing is sent. Not run in this round (written with the change).
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class Kode67InApiQualityReviewWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    [BrowserFact]
    public async Task The_old_page_opens_the_Kode67_testplan_and_each_case_says_who_it_runs_as()
    {
        await _fixture.Context.AddInitScriptAsync("""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: 'pw-k67-qa', profiles: [{ id: 'pw-k67-qa',
              name: 'PW Kode67 QA', environmentType: 'QA', targetUrl: 'https://m2lbqa.example.invalid/',
              authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
            """);
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            // 2026-12-11 (first run): the Kode 6/7 plan is seeded for M2LB only — without an import with M2LB's service folders the isolated
            // database has no such plan and the tab lists no case. The pipeline archive has the six service folders.
            var project = SyntheticProjects.NewName("PwK67");
            await SyntheticProjects.ImportAndUseAsync(page, project, PipelineReviewSecurityWorkflowTests.PipelineArchive(project));
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/security-classification-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/api-quality-review\?view=testplaner&plan=m2lb-kode67-api-ende-til-ende"), new() { Timeout = 120000 });

            var runAs = page.Locator("[data-testid=atp-case][data-case] [data-testid=atp-case-run-as]");
            await Assertions.Expect(runAs.First).ToContainTextAsync("Runs as", new() { Timeout = 120000 });
            var notReady = page.Locator("[data-testid=atp-case]:has([data-testid=atp-case-run-as][data-ready=false])").First;
            await Assertions.Expect(notReady.GetByTestId("atp-run")).ToBeDisabledAsync(new() { Timeout = 60000 });
            await Assertions.Expect(notReady.GetByTestId("atp-run")).ToHaveAttributeAsync("title", new System.Text.RegularExpressions.Regex("No sign-in as"));
            Assert.Empty(pageErrors);
        }
        finally
        {
            output.WriteLine(page.Url);
            await page.CloseAsync();
        }
    }
}
