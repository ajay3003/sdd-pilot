using BirkNext.HeadlessE2E;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 (missing things 3.4): «Klar for generering» on a Technical Testing case follows the editor live. While the case has unsaved changes
/// the readiness is computed from the editor's state with the same shared mapping (TestflowCases) and marked «(ikke lagret)»; without unsaved
/// changes it is the saved case's readiness from the server. Computed from the parameters, so re-rendering with the same input changes nothing.
/// </summary>
public sealed class TestflowCaseStatusTests : BunitContext
{
    private static readonly Guid Plan = Guid.NewGuid();

    private void Host(TestflowReadinessState saved)
    {
        var api = new Mock<IHeadlessE2eApiService>();
        var readiness = saved == TestflowReadinessState.Ready
            ? new TestflowCaseReadiness(saved, [], [])
            : new TestflowCaseReadiness(saved, ["mangler operasjon (REST-rute eller GraphQL-operasjon)"], []);
        api.Setup(a => a.TestflowCasesAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new TestflowCasesView(null,
            [new TestflowPlanView(Plan, "Teknisk", [new TestflowCaseView("c1", "US51990-01", "Rapportmåned", "US51990-01", saved, readiness.Text, readiness.Detail,
                readiness.Missing, readiness.Limits, false, true, [new TestflowCaseUse("hl-e2e:skolenaervaer-lesing", "Skolenærvær lesing", 1)])])]), (string?)null));
        Services.AddSingleton(api.Object);
    }

    private static TestflowCaseInput Input(IReadOnlyDictionary<string, string> technical) =>
        new("c1", "US51990-01", "Rapportmåned", ScenarioTestKind.Technical, TestExecutionMethod.Automated, technical);

    [Fact]
    public void Without_unsaved_changes_the_saved_readiness_is_shown()
    {
        Host(TestflowReadinessState.NotReady);
        var cut = Render<TestflowCaseStatus>(p => p.Add(x => x.PlanId, Plan).Add(x => x.CaseId, "c1"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-testflow-readiness]").TextContent.Should().Contain("Ikke klar for generering"));
        cut.Find("[data-testid=mtp-testflow]").HasAttribute("data-unsaved").Should().BeFalse();
        cut.Find("[data-testid=mtp-testflow-readiness]").TextContent.Should().NotContain(TestflowCaseStatus.UnsavedSuffix);
        cut.Find("[data-testid=mtp-testflow-used]").TextContent.Should().Contain("Skolenærvær lesing, steg 1");
    }

    [Fact]
    public void An_unsaved_edit_is_reflected_live_from_the_editor_state_and_marked_ikke_lagret_until_saved()
    {
        Host(TestflowReadinessState.Ready);
        var cut = Render<TestflowCaseStatus>(p => p.Add(x => x.PlanId, Plan).Add(x => x.CaseId, "c1"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-testflow-readiness]").TextContent.Should().Contain("Klar for generering"));

        // The tester clears the operation in the editor (not saved): the readiness is the mapping of the editor's state.
        var live = Input(new Dictionary<string, string>());
        var expected = TestflowCases.Readiness(live);
        expected.State.Should().Be(TestflowReadinessState.NotReady, "a case without an operation cannot be a step");
        cut.Render(p => p.Add(x => x.Live, live));

        var tag = cut.Find("[data-testid=mtp-testflow-readiness]");
        tag.TextContent.Should().Contain($"{expected.Text} {TestflowCaseStatus.UnsavedSuffix}");
        tag.GetAttribute("title").Should().Contain("ikke er lagret");
        cut.Find("[data-testid=mtp-testflow]").GetAttribute("data-state").Should().Be(nameof(TestflowReadinessState.NotReady));
        cut.Find("[data-testid=mtp-testflow]").GetAttribute("data-unsaved").Should().Be("true");
        cut.Find("[data-testid=mtp-testflow-detail]").TextContent.Should().Be(expected.Detail);
        cut.Find("[data-testid=mtp-testflow-used]").TextContent.Should().Contain("Skolenærvær lesing", "where the case is used is the saved fact");

        // The same input again renders the same thing (computed from parameters, nothing toggled by events).
        var before = cut.Markup;
        cut.Render(p => p.Add(x => x.Live, live));
        cut.Markup.Should().Be(before);

        // After «Lagre» the page passes no live input: the saved readiness again, without the mark.
        cut.Render(p => p.Add(x => x.Live, (TestflowCaseInput?)null));
        cut.Find("[data-testid=mtp-testflow-readiness]").TextContent.Should().NotContain(TestflowCaseStatus.UnsavedSuffix);
        cut.Find("[data-testid=mtp-testflow]").HasAttribute("data-unsaved").Should().BeFalse();
    }

    [Fact]
    public void Hidden_when_Headless_E2E_is_hidden_even_with_unsaved_changes()
    {
        Host(TestflowReadinessState.Ready);
        var visibility = new FeatureVisibilityService();
        visibility.ApplyLocalFlags(new FeatureVisibilityDto { HeadlessE2E = false });
        Services.AddSingleton(visibility);
        var cut = Render<TestflowCaseStatus>(p => p.Add(x => x.PlanId, Plan).Add(x => x.CaseId, "c1").Add(x => x.Live, Input(new Dictionary<string, string>())));

        cut.FindAll("[data-testid=mtp-testflow]").Should().BeEmpty();
    }
}
