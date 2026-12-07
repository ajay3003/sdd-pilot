using Bunit;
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
        card.QuerySelector("[data-testid=mto-plan-seeded]")!.TextContent.Trim().Should().Be("Fra BirkNext");
        card.QuerySelector("[data-testid=mto-plan-protected]").Should().BeNull();
        card.GetAttribute("data-protected").Should().Be("false");
        // Its own section, right after the protected plans.
        card.Closest("[data-testid=mto-plan-group]")!.GetAttribute("data-kind").Should().Be("seeded");
    }

    [Fact]
    public void Seeded_plans_get_their_own_Testoversikt_section_after_the_protected_ones()
    {
        OverviewPlan P(string name) => new(Guid.NewGuid(), name, 1, 0, 1, 0, [], DateTimeOffset.UtcNow);
        var groups = OverviewPlanGroups.Of([P("Annen"), P("M03") with { Permanent = true }, P("M2LB – Iterasjon 14") with { Seeded = true, Published = true }]);
        groups.Select(g => g.Kind).Should().Equal("protected", "seeded", "other");
        groups.Single(g => g.Kind == "seeded").Title.Should().Be("Testplaner fra BirkNext");
        groups.Single(g => g.Kind == "seeded").Plans.Select(p => p.Name).Should().Equal("M2LB – Iterasjon 14");
    }
}
