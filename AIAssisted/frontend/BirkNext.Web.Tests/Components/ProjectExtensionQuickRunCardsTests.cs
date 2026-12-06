using System.Net;
using BirkNext.Integrations;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-06: one-click cards for the project extensions that apply (Kode 6/7, then Skolenærvær) on the Technical Testing pages.</summary>
public sealed class ProjectExtensionQuickRunCardsTests : BunitContext
{
    [Fact]
    public void Both_extensions_apply_Kode67_first_then_Skolenaervaer()
    {
        var cards = ProjectExtensionQuickRunCards.For(_ => true);
        cards.Select(c => c.Route).Should().Equal(ProjectExtensionState.M01Route, ProjectExtensionState.SkolenaervaerRoute);
        cards[0].Title.Should().Be("Kode 6/7 – tilgang til graderte barn");
        cards[0].Text.Should().Contain("Kode 6- og Kode 7-barn");
        cards[1].Title.Should().Be("Skolenærvær – rapportmottak");
        cards[1].Text.Should().Contain("tørrkjøring").And.Contain("Lokal M2LB");
    }

    [Fact]
    public void Only_the_extensions_that_apply_get_a_card()
    {
        ProjectExtensionQuickRunCards.For(r => r == ProjectExtensionState.SkolenaervaerRoute).Select(c => c.Route).Should().Equal(ProjectExtensionState.SkolenaervaerRoute);
        ProjectExtensionQuickRunCards.For(r => r == ProjectExtensionState.M01Route).Select(c => c.Route).Should().Equal(ProjectExtensionState.M01Route);
        ProjectExtensionQuickRunCards.For(_ => false).Should().BeEmpty();
    }

    [Fact]
    public void Nothing_is_rendered_without_the_extension_state()
    {
        Render<ProjectExtensionQuickRunCards>().Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void Nothing_is_rendered_when_no_extension_applies()
    {
        Services.AddSingleton<ProjectExtensionState>();
        Render<ProjectExtensionQuickRunCards>().FindAll("[data-testid=pex-quickrun-cards]").Should().BeEmpty();
    }

    [Fact]
    public void A_card_opens_the_extension_page_where_all_tests_run()
    {
        // Skolenærvær applies when one of its recognised sources is bound in the environment.
        var journeys = new Mock<IIntegrationJourneysApiService>();
        var setup = new SourceSetupView
        {
            Packs =
            [
                new TestPackSourceSetup(MessageVerificationPresentation.PackId, "Skolenærvær",
                [
                    new TestPackSourceStatus(new TestPackSourceRole("skoleservice", "SkoleService", ""), TestPackSourceState.Bound)
                    {
                        Candidates = [new TestPackSourceCandidate(Guid.NewGuid(), "skole.zip", "fp", DateTimeOffset.UnixEpoch) { Bound = true }],
                    },
                ]),
            ],
        };
        journeys.Setup(j => j.SourceSetupAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ActiveEventApiResult<SourceSetupView>(setup, null, HttpStatusCode.OK));
        Services.AddSingleton(journeys.Object);
        Services.AddSingleton<ProjectExtensionState>();

        var cut = Render<ProjectExtensionQuickRunCards>();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=pex-quickrun-card]").Should().ContainSingle());
        cut.Find("[data-testid=pex-quickrun-card]").GetAttribute("data-route").Should().Be(ProjectExtensionState.SkolenaervaerRoute);
        cut.Find("[data-testid=pex-quickrun-open]").GetAttribute("href").Should().Be(ProjectExtensionState.SkolenaervaerRoute);
        cut.Find("[data-testid=pex-quickrun-open]").TextContent.Should().Be("Kjør alle tester");
    }
}
