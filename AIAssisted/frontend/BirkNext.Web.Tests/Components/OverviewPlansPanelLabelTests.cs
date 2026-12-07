using BirkNext.Web.Components.ManualTesting;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-07 (user: «Too much text», M2LB – Ytelsestest on Teknisk testoversikt; «Fix in both Technical and Manual testing»): a plan card
/// shows the first three parts of the plan's label and «+N»; both overviews use the same panel.</summary>
public sealed class OverviewPlansPanelLabelTests
{
    [Fact]
    public void A_long_label_shows_three_parts_and_the_count_of_the_rest()
    {
        OverviewPlansPanel.ShortLabel("Ytelse · SkoleService · MeldingsutvekslerReceiver · PersonService · HendelseService · TjenesteService · Frontend")
            .Should().Be("Ytelse · SkoleService · MeldingsutvekslerReceiver +4");
        OverviewPlansPanel.ShortLabel("Admin (Frontend) · AutorisasjonService").Should().Be("Admin (Frontend) · AutorisasjonService");
        OverviewPlansPanel.ShortLabel("Iterasjon 14 · US 52582 · US 52747").Should().Be("Iterasjon 14 · US 52582 · US 52747");
    }
}
