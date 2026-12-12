using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-12 (final hardening): «Kjørt x av y» on Testplaner was missing for a seeded testplan after a result was recorded. The overview behind
/// it now renders as soon as it is read — a slow or failing technical discovery can no longer hide it — the list says when it is in
/// (data-overview-loaded), and the chip names its unit (scenarioer; the Testrapport counts testtilfeller).
/// </summary>
public sealed class SavedPlansRunChipTests : BunitContext
{
    private static readonly Guid Seeded = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public SavedPlansRunChipTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static TestPlanDraftSummary Plan() =>
        new(Seeded, "project:m2lb", "M2LB – Renovate", null, 7, 11, 11, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Scenarios = 11, ProjectName = "M2LB", Kind = ScenarioTestKind.Technical, Seeded = true };

    private static ManualTestingOverview Overview() => new()
    {
        ProjectKey = "m2lb",
        Plans = [new(Seeded, "M2LB – Renovate", 11, 11, 0, 0, [], DateTimeOffset.UtcNow) { Seeded = true, Execution = new PlanExecutionCounts(11, 10, 0, 1, 0) }],
    };

    private IRenderedComponent<SavedPlans> List(ITestPlanSuggestionsApiService api) =>
        Render<SavedPlans>(p => p.Add(x => x.Workspace, new TestPlanWorkspace { ProjectKey = "m2lb", CanWrite = true, Drafts = [Plan()] })
            .Add(x => x.Api, api).Add(x => x.Audience, "technical"));

    [Fact]
    public void The_run_chip_shows_on_a_seeded_testplan_even_when_the_technical_discovery_fails()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.OverviewAsync("m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((Overview(), (string?)null));
        api.Setup(x => x.TechnicalDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("discovery down"));

        var cut = List(api.Object);

        cut.WaitForAssertion(() =>
        {
            cut.Find(".msb-plans").GetAttribute("data-overview-loaded").Should().Be("true");
            var chip = cut.Find($"[data-testid=mt-plan][data-plan='{Seeded}'] [data-testid=mt-plan-run]");
            chip.TextContent.Should().Be("Kjørt 1 av 11 scenarioer · 1 feilet");
            (chip.GetAttribute("data-ran"), chip.GetAttribute("data-total")).Should().Be(("1", "11"));
            chip.GetAttribute("title").Should().Contain("Testrapporten teller testtilfeller");
        });
    }

    [Fact]
    public void The_run_chip_shows_while_the_technical_discovery_is_still_loading()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.OverviewAsync("m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((Overview(), (string?)null));
        var pending = new TaskCompletionSource<(ScenarioDiscoveryResult?, string?)>();
        api.Setup(x => x.TechnicalDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).Returns(pending.Task);

        var cut = List(api.Object);

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plan-run]").TextContent.Should().StartWith("Kjørt 1 av 11 scenarioer"));
        pending.SetResult((null, null));
    }

    [Fact]
    public void Before_the_overview_is_read_the_list_says_so_and_shows_no_chip()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.OverviewAsync("m2lb", It.IsAny<CancellationToken>())).Returns(new TaskCompletionSource<(ManualTestingOverview?, string?)>().Task);

        var cut = List(api.Object);

        cut.Find(".msb-plans").GetAttribute("data-overview-loaded").Should().Be("false");
        cut.FindAll("[data-testid=mt-plan-run]").Should().BeEmpty();
    }

    [Theory]
    [InlineData(1, 11, 1, "Kjørt 1 av 11 scenarioer · 1 feilet")]
    [InlineData(0, 1, 0, "Kjørt 0 av 1 scenario")]
    [InlineData(3, 3, 0, "Kjørt 3 av 3 scenarioer")]
    public void The_chip_text_names_scenarioer(int ran, int total, int failed, string expected) =>
        SavedPlans.RunChipText(ran, total, failed).Should().Be(expected);
}
