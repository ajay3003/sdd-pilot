using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>Testoversikt's plan cards mark a seeded plan «Seedet» (2026-12-04), not «Beskyttet».</summary>
public sealed partial class ManualTestingWorkspaceTests
{
    [Fact]
    public void Testoversikt_marks_a_seeded_plan_Seedet_and_not_protected()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var seeded = new OverviewPlan(Guid.NewGuid(), "M2LB – Renovate-regler for skolenærvær-modulene", 6, 0, 6, 0, ["SkoleService"], DateTimeOffset.UtcNow) { Seeded = true };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((Overview() with { Plans = [.. Overview().Plans, seeded] }, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find($"[data-testid=mto-plan-card][data-plan='{seeded.Id}']"));

        var card = cut.Find($"[data-testid=mto-plan-card][data-plan='{seeded.Id}']");
        card.QuerySelector("[data-testid=mto-plan-seeded]")!.TextContent.Trim().Should().Be("Seedet");
        card.QuerySelector("[data-testid=mto-plan-protected]").Should().BeNull();
        card.GetAttribute("data-protected").Should().Be("false");
    }
}
