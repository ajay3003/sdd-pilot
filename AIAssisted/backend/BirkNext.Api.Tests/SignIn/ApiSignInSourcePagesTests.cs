using BirkNext.Api.Services.CriticalE2E.Suggestions;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.SignIn;
using BirkNext.LocalHttpsProxy;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.SignIn;

/// <summary>
/// 2026-12-14 (coordinator: «APIs except person don't have pages»): the page that signs in to an API is read from the imported source — the
/// services a page injects and the API path each service's implementation names — never guessed from the API's name. Generic «Acme» fixture.
/// </summary>
public sealed class ApiSignInSourcePagesTests
{
    private const string Host = "app.example.test";

    private static readonly SourceFile[] Ui =
    [
        new("Modules/Members/Pages/MemberSearchPage.razor", """
            @page "/members"
            @inject NavigationManager Nav
            <MemberSearch OnMemberSelected="@OpenMember" />
            @code {
                private void OpenMember(string id) => Nav.NavigateTo($"/members/{id}");
            }
            """),
        new("Modules/Members/Components/MemberSearch.razor", """
            @inject IMemberService Members
            <input type="search" aria-label="Search for member" />
            """),
        new("Modules/Members/Pages/MemberProfilePage.razor", """
            @page "/members/{Id}"
            @inject IMemberService Members
            @inject IEventService Events
            @inject IPlanService Plans
            <h1>Member</h1>
            """),
        new("Modules/Schools/Pages/SchoolPage.razor", """
            @page "/schools"
            @inject Acme.Schools.ISchoolService Schools
            <h1>Schools</h1>
            """),
    ];

    private static readonly SourceFile[] Code =
    [
        new("Services/MemberService.cs", """public sealed class MemberService(HttpClient http) : IMemberService { public Task Get() => http.GetAsync("api/members/graphql"); }"""),
        new("Services/EventService.cs", """public sealed class EventService(HttpClient http) : IEventService { const string Base = "/api/events/v1"; }"""),
        new("Services/PlanService.cs", """public class PlanService : BaseClient, IPlanService { string Url => "api/plans/graphql"; }"""),
        new("Services/SchoolService.cs", """namespace Acme.Schools; public sealed class SchoolService : ISchoolService { string U = "/api/schools/graphql"; }"""),
        new("Services/ReportService.cs", """public sealed class ReportService : IReportService { string U = "/api/reports"; }"""),
    ];

    private static IReadOnlyList<ApiSignInSourcePages.SignInPage> Pages() => ApiSignInSourcePages.Pages(SourceUiExtractor.Extract(Ui, Code));

    [Fact]
    public void One_page_signs_in_to_every_api_its_injected_services_call()
    {
        var profile = Pages().Single(p => p.Route == "/members/{Id}");
        profile.Apis.Should().BeEquivalentTo(["/api/members", "/api/events", "/api/plans"]);
        Pages().Single(p => p.Route == "/schools").Apis.Should().Equal(["/api/schools"], "a namespaced @inject type is matched by its name");
        Pages().Should().NotContain(p => p.Apis.Contains("/api/reports"), "no page injects the report service");
    }

    [Fact]
    public void A_page_with_a_route_parameter_is_reached_by_searching_and_opening_the_first_hit()
    {
        var profile = Pages().Single(p => p.Route == "/members/{Id}");
        profile.RouteParameter.Should().BeTrue();
        profile.SearchRoute.Should().Be("/members", "the search page's result navigates to the profile");
        profile.ResultPrefix.Should().Be("/members/");

        var area = new ApiSignInArea("Events", "/api/events", ApiSignInState.NotSignedIn, null, null, null, "")
            { SignInRoute = profile.Route, SearchRoute = profile.SearchRoute };
        var recipe = ApiSignInRecipes.For(area, $"https://{Host}/")!;
        recipe.Route.Should().Be("/members");
        recipe.Search.Should().BeTrue();
        recipe.OpenResult.Should().Be("/members/");
        recipe.Describe("Anand").Should().Be("opens /members and searches for «Anand» and opens the first hit");
    }

    [Fact]
    public void The_overview_names_the_source_page_and_never_guesses_one()
    {
        var known = new[]
        {
            new KnownApi($"{Host}/api/events", true, null, [], ApiSignInKnownApis.FromAreas),
            new KnownApi($"{Host}/api/plans", true, null, [], ApiSignInKnownApis.FromAreas),
            new KnownApi($"{Host}/api/reports", true, null, [], ApiSignInKnownApis.FromAreas),
        };
        var list = ApiSignInOverview.Build([], [], [], DateTimeOffset.UtcNow, known, Pages());

        var events = list.Single(a => a.Path == "/api/events");
        events.SignInRoute.Should().Be("/members/{Id}");
        events.SearchRoute.Should().Be("/members");
        events.AlsoSignsIn.Should().BeEquivalentTo(["Members", "Plans"], "one profile page signs in to all three");
        events.Advice.Should().Contain("search on /members and open the first hit");

        var reports = list.Single(a => a.Path == "/api/reports");
        reports.Page.Should().BeNull("no page is made up from the API's name");
        reports.SignInRoute.Should().BeNull();
        reports.Advice.Should().Contain(ApiSignInRecipes.NoPage);
        ApiSignInRecipes.For(reports, $"https://{Host}/").Should().BeNull("no page known → no button");
    }

    [Fact]
    public void No_guessed_routes_remain_in_the_overview()
    {
        var source = File.ReadAllText(BirkNext.Api.Tests.Infrastructure.SourceTree.Ai("backend", "BirkNext.Api", "Services", "LocalHttpsProxy", "ApiSignInOverview.cs"));
        source.Should().NotContain("LikelyPage", "a page is never guessed from an API's name");
        var workflow = File.ReadAllText(BirkNext.Api.Tests.Infrastructure.SourceTree.Ai("frontend", "BirkNext.Web", "Services", "AuthenticationWorkflow.cs"));
        workflow.Should().NotContain("var page = $\"{t!.Scheme}://{t.Authority}/{segments[1]}\"");
    }
}
