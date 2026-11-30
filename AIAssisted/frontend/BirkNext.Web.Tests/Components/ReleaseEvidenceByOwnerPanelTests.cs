using BirkNext.Web.Components;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>Phase 2 / D1: the panel lists every owner, and without an application or environment none of them reads as evidence.</summary>
public sealed class ReleaseEvidenceByOwnerPanelTests : BunitContext
{
    [Fact]
    public void Without_an_application_or_environment_every_owner_is_listed_and_none_reads_as_evidence()
    {
        var cut = Render<ReleaseEvidenceByOwnerPanel>();

        cut.WaitForAssertion(() =>
        {
            var rows = cut.FindAll("[data-testid=reo-row]");
            rows.Select(r => r.GetAttribute("data-key")).Should().Equal("manual", "technical", "api", "integration", "frontend", "performance", "critical-e2e");
            rows.Should().NotContain(r => r.GetAttribute("data-state") == "Evidence" || r.GetAttribute("data-state") == "Problems");
            cut.Markup.Should().Contain("BirkNext does not combine these into a release decision");
            cut.Markup.Should().NotContain(">—<");
        }, timeout: TimeSpan.FromSeconds(2));
    }
}
