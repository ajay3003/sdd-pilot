using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using P = BirkNext.Web.Services.ApiTestPlansPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-11 (user: «yes build it based on your suggestions»; «Also update userguide..remove from feature visibility»): the «M01 – Gradert tilgang
/// (Kode 6/7)» page is gone. Its checks are the Kode 6/7 API testplan in API Quality Review → Automated testplans: the old address redirects there,
/// «Kode 6/7» as a tool reads as API Quality Review, nothing in the sidebar or on Teknisk testoversikt points at the page, and a case's «Kjør som»
/// shows who it runs as — with Run disabled, saying which person lacks a sign-in. (Replaces Kode67QuickRunTests and the page's own tests; the
/// backend part is in ApiCaseRunAsTests.)
/// </summary>
public sealed class Kode67InApiQualityReviewTests : BunitContext
{
    private const string PersonB = "kode67-saksbehandlere/saksbehandler-b";

    [Fact]
    public void The_old_address_opens_the_Kode67_testplan_in_API_Quality_Review()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("security-classification-review");

        Render<SecurityClassificationReviewRedirect>();

        nav.Uri.Should().EndWith("/api-quality-review?view=testplaner&plan=m2lb-kode67-api-ende-til-ende#testplaner");
        typeof(SecurityClassificationReviewRedirect).GetCustomAttributes(typeof(RedirectOnlyPageAttribute), false).Should().ContainSingle();
    }

    [Fact]
    public void Kode67_as_a_tool_is_API_Quality_Review()
    {
        CaseTools.Parse("Manuell; Kode 6/7").Should().Equal(CaseTools.Manual, CaseTools.ApiQualityReview);
        CaseTools.Parse("API Quality Review; Endpoint Discovery; Kode 6/7").Should().Equal(CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery);
        CaseToolOptions.Route(CaseTools.Kode67).Should().Be(P.Kode67Href);
        CaseToolOptions.RunLabel(CaseTools.Kode67).Should().Be("Kjør automatisk i API Quality Review", "the result comes back to the case");
        CaseToolOptions.RunHref(CaseTools.Kode67, P.Kode67PlanKey).Should().Be(P.RunHref(P.Kode67PlanKey));
        CaseToolOptions.All.Should().NotContain(CaseTools.Kode67, "a new case picks API Quality Review");
    }

    [Fact]
    public void Nothing_in_the_sidebar_or_on_Teknisk_testoversikt_opens_the_old_page()
    {
        NavigationCatalog.Sections.SelectMany(s => s.Items).Should().NotContain(i => i.Route == ProjectExtensionState.M01Route);
        NavigationCatalog.Sections.Should().NotContain(s => s.Id == "extensions", "the section had only the Kode 6/7 page left");
        NavigationCatalog.Sections.SelectMany(s => s.Items).Single(i => i.Route == "api-quality-review").SearchTerms.Should().Contain(["Kode 6/7", "Gradert tilgang"],
            "searching for the old page finds its new home");
        ProjectExtensionQuickRunCards.For(_ => true).Select(c => c.Route).Should().NotContain(ProjectExtensionState.M01Route);
        TechnicalTestingPresentation.ExtensionLinks(TechnicalArea.Api, new HashSet<string> { ProjectExtensionState.M01Route })
            .Should().Equal(("API Quality Review → Kode 6/7-testplan", P.Kode67Href.TrimStart('/')));
        FeatureVisibilityTaxonomy.ContextualRoutes.Should().Contain(r => r.Template == "security-classification-review" && r.Kind == ContextualRouteKind.Redirect);
    }

    [Fact]
    public void A_case_run_as_a_person_without_a_sign_in_says_who_is_missing()
    {
        var row = Row(PersonB);
        var missing = new Dictionary<string, ApiCaseRunAsStatus> { [PersonB] = new(PersonB, "Saksbehandler B – uten gradert tilgang", false, "No sign-in as Saksbehandler B – uten gradert tilgang. Sign in as this person …") };
        var ready = new Dictionary<string, ApiCaseRunAsStatus> { [PersonB] = missing[PersonB] with { Ready = true } };

        P.CannotRun(row, false, true, missing).Should().StartWith("No sign-in as Saksbehandler B");
        P.CannotRun(row, false, true, ready).Should().BeNull();
        P.CannotRun(row, false, true).Should().BeNull("not known yet: the backend checks again when it runs");
        P.RunAsLabel(PersonB, missing).Should().Be("Saksbehandler B – uten gradert tilgang");
        P.RunAsLabel(PersonB, null).Should().Be(PersonB);
    }

    [Fact]
    public void The_panel_shows_who_a_case_runs_as_and_disables_Run_with_the_reason()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var plan = ApiTestPlansPresentationTests.Plan("Kode 6/7 – API-kall ende til ende", P.Kode67PlanKey, Row(PersonB).Case);
        var plans = new Mock<ITestPlanSuggestionsApiService>();
        plans.Setup(p => p.ApiTestPlansAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(([plan], null));
        var proxy = new Mock<ILocalHttpsProxyApiService>();
        proxy.Setup(p => p.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus());
        proxy.Setup(p => p.ApiCaseRunsAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>?>())).ReturnsAsync([]);
        proxy.Setup(p => p.RunAsStatusAsync(It.IsAny<ApiCaseRunAsStatusRequest>())).ReturnsAsync(
            [new ApiCaseRunAsStatus(PersonB, "Saksbehandler B – uten gradert tilgang", false, "No sign-in as Saksbehandler B – uten gradert tilgang.")]);
        Services.AddSingleton(plans.Object);
        Services.AddSingleton(proxy.Object);
        var profile = new FrontendAnalysisProfile { Id = "qa", Name = "M2LB QA", TargetUrl = "https://m2lbqa.example.no/", EnvironmentType = FrontendEnvironmentType.QA };

        var cut = Render<ApiTestPlansPanel>(p => p.Add(x => x.ProfileId, "qa").Add(x => x.ProjectKey, "m2lb").Add(x => x.Profile, profile));

        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-case-run-as]").TextContent.Should().Contain("Runs as Saksbehandler B – uten gradert tilgang"));
        cut.Find("[data-testid=atp-case-run-as]").GetAttribute("data-ready").Should().Be("false");
        cut.Find("[data-testid=atp-case-run-as]").GetAttribute("title").Should().Contain("«Kjør som»").And.Contain(PersonB);
        var run = cut.Find("[data-testid=atp-run]");
        run.HasAttribute("disabled").Should().BeTrue();
        run.GetAttribute("title").Should().Contain("No sign-in as Saksbehandler B");
        proxy.Verify(p => p.RunAsStatusAsync(It.Is<ApiCaseRunAsStatusRequest>(r => r.RunAs.SequenceEqual(new[] { PersonB }) && r.EnvironmentType == "QA")), Times.Once);
    }

    private static P.CaseRow Row(string runAs)
    {
        var c = ApiTestPlansPresentationTests.Case("K67-API-09", "GET /api/autorisasjon/v1/users/{id}/barn", "K67-API-09", "{id} = 4c3ff654-dd13-46ab-982e-431860c833ef", "status: 200") with { RunAs = runAs };
        return new P.CaseRow(c, ["Kode 6/7 – API-kall ende til ende"], Guid.NewGuid(), "Kode 6/7 – API-kall ende til ende", null);
    }
}
