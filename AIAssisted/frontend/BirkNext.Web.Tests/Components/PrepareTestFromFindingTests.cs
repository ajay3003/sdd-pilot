using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>Phase 2 / D3: «Prepare test from finding» — explicit, keeps the finding as the case's origin, never twice, never without a stored run.</summary>
public sealed class PrepareTestFromFindingTests : BunitContext
{
    private const string Key = "AQR-AUTH-01|target-1|GET /api/children";
    private static readonly Guid PlanId = Guid.NewGuid();
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();

    private void Host(List<FindingOriginLink>? links = null, ScenarioTestKind planKind = ScenarioTestKind.Manual)
    {
        _api.Setup(a => a.ProjectAsync("proj", "env-qa", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "proj", Drafts = [new TestPlanDraftSummary(PlanId, "project:proj", "Sprint 12", null, 3, 0, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Kind = planKind }] }, (string?)null));
        _api.Setup(a => a.FindingOriginsAsync("proj", It.IsAny<CancellationToken>())).ReturnsAsync((links ?? [], (string?)null));
        Services.AddSingleton(_api.Object);
        Services.AddScoped(sp => new FindingTestPreparation(sp, () => Task.FromResult<(string?, string?)>(("proj", "env-qa"))));
    }

    private IRenderedComponent<PrepareTestFromFinding> Render(string? runId = "run-1") => Render<PrepareTestFromFinding>(p => p
        .Add(c => c.Review, TestCaseOrigin.ApiQualityReview).Add(c => c.RunId, runId).Add(c => c.FindingKey, Key)
        .Add(c => c.FindingTitle, "Endpoint answers without authentication").Add(c => c.Severity, "High").Add(c => c.EnvironmentId, "env-qa")
        .Add(c => c.Purpose, "Require a token").Add(c => c.DefaultKind, ScenarioTestKind.Technical));

    [Fact]
    public void A_finding_already_prepared_links_to_exactly_its_case_and_offers_no_second_one()
    {
        Host([new FindingOriginLink($"{TestCaseOrigin.ApiQualityReview}|{Key}", PlanId, "Sprint 12", "manual-abc", "Verify auth")]);
        var cut = Render();
        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid=ptf-open-case]").GetAttribute("href").Should().Be($"manual-testing/plan?draft={PlanId}&case=manual-abc");
            cut.FindAll("[data-testid=ptf-start]").Should().BeEmpty();
        });
    }

    /// <summary>D1 (2026-12-12, ToolTabsStandInTests): a case prepared in a technical testplan opens in Technical Testing; the Manual Testing editor
    /// said «Testplanen i lenken finnes ikke (lenger)» for it.</summary>
    [Theory]
    [InlineData(ScenarioTestKind.Technical, "technical-testing/plan")]
    [InlineData(ScenarioTestKind.Both, "technical-testing/plan")]
    [InlineData(ScenarioTestKind.Manual, "manual-testing/plan")]
    public void A_prepared_case_opens_in_the_workspace_its_testplan_belongs_to(ScenarioTestKind kind, string route)
    {
        Host([new FindingOriginLink($"{TestCaseOrigin.ApiQualityReview}|{Key}", PlanId, "Sprint 12", "manual-abc", "Verify auth")], kind);
        var cut = Render();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ptf-open-case]").GetAttribute("href").Should().Be($"{route}?draft={PlanId}&case=manual-abc"));
    }

    [Fact]
    public void Without_a_stored_run_no_test_is_prepared()
    {
        Host();
        var cut = Render(runId: null);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=ptf-no-run]").Should().ContainSingle());
        cut.FindAll("[data-testid=ptf-start]").Should().BeEmpty();
    }

    [Fact]
    public void Preparing_adds_one_case_to_the_chosen_plan_at_its_current_revision_with_the_finding_as_origin()
    {
        Host();
        _api.Setup(a => a.DraftAsync(PlanId, It.IsAny<CancellationToken>())).ReturnsAsync((new TestPlanDraft { Id = PlanId, PlanName = "Sprint 12", Revision = 7 }, (string?)null));
        AddManualTestCaseRequest? sent = null;
        _api.Setup(a => a.AddManualCaseAsync(PlanId, It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, AddManualTestCaseRequest, CancellationToken>((_, r, _) => sent = r)
            .ReturnsAsync(() => (new TestPlanDraft
            {
                Id = PlanId, PlanName = "Sprint 12", Revision = 8,
                Cases = [new TestCaseDraft { Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, Owner = "proj", ScenarioId = "manual-new" },
                    Generated = new TestCaseContent { Title = sent!.Title }, Origin = sent.Origin }],
            }, (string?)null));
        var cut = Render();

        cut.WaitForElement("[data-testid=ptf-start]").Click();
        cut.Find("[data-testid=ptf-plan]").Change(PlanId.ToString());
        cut.Find("[data-testid=ptf-title]").Input("Verify GET /api/children requires authentication");
        cut.Find("[data-testid=ptf-add]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ptf-open-case]").GetAttribute("href").Should().Be($"manual-testing/plan?draft={PlanId}&case=manual-new"));
        sent!.BaseRevision.Should().Be(7, "the plan's current revision is read first");
        sent.TestKind.Should().Be(ScenarioTestKind.Technical);
        sent.Origin!.Should().BeEquivalentTo(new { Review = TestCaseOrigin.ApiQualityReview, RunId = "run-1", FindingKey = Key, Severity = "High", EnvironmentId = "env-qa" });
        _api.Verify(a => a.AddManualCaseAsync(It.IsAny<Guid>(), It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(TestCaseOrigin.ApiQualityReview, "api-quality-review?run=r1&tab=findings")]
    [InlineData(TestCaseOrigin.FrontendQualityReview, "frontend-quality-review?storedRun=r1")]
    [InlineData(TestCaseOrigin.IntegrationReview, "integration-quality-review?run=r1")]
    public void A_cases_origin_opens_exactly_its_review_run(string review, string href) =>
        FindingTestPreparation.OriginHref(new TestCaseOrigin { Review = review, RunId = "r1", FindingKey = "k" }).Should().Be(href);

    /// <summary>2026-12-03: a case prepared from a developer-test review group opens that review (Planlegg og klargjør and Technical Testing show the
    /// origin the same way as for the other reviews); a run id that is not a review id gives no link rather than a wrong one.</summary>
    [Fact]
    public void A_developer_test_review_origin_opens_the_review_and_is_named()
    {
        var plan = Guid.Parse("77777777-7777-7777-7777-777777777777");
        FindingTestPreparation.OriginHref(new TestCaseOrigin { Review = TestCaseOrigin.DeveloperTestReview, RunId = plan.ToString("N"), FindingKey = "dtr1-abc" })
            .Should().Be($"technical-testing/developer-review?plan={plan}");
        FindingTestPreparation.OriginHref(new TestCaseOrigin { Review = TestCaseOrigin.DeveloperTestReview, RunId = "not-a-plan", FindingKey = "dtr1-abc" }).Should().BeEmpty();
        TestCaseOrigin.ReviewLabel(TestCaseOrigin.DeveloperTestReview).Should().Be("Utviklertestgjennomgang");
    }
}
