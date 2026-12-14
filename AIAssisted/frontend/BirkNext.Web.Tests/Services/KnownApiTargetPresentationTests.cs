using BirkNext.RuntimeAuthentication;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>Known gaps 2026-12-14: AQR «Add as target» — the row's action, the question it asks and the Target Environment fields it saves.</summary>
public sealed class KnownApiTargetPresentationTests
{
    private static FrontendAnalysisProfile Qa() => new() { Id = "qa", Name = "QA", EnvironmentType = FrontendEnvironmentType.QA, TargetUrl = "https://app.qa.acme.test" };

    private static readonly KnownApiTarget Person = new("Person", "https://app.qa.acme.test/api/person", "Gateway Review (route person in QA)");
    private static readonly KnownApiTarget GraphQl = new("Graphql", "https://app.qa.acme.test/graphql", "an earlier session");

    [Fact]
    public void Each_row_offers_add_as_target_with_a_tooltip_that_says_it_asks_first()
    {
        var row = KnownApiTargetPresentation.Rows([Person], Qa(), canSave: true).Single();

        row.ActionLabel.Should().Be("Add as target");
        row.ActionTooltip.Should().StartWith("Asks first").And.Contain("API base URL of QA");
        row.ActionDisabledReason.Should().BeNull();
        row.Note.Should().Be("Known from Gateway Review (route person in QA).");
    }

    [Fact]
    public void A_disabled_action_says_why()
    {
        KnownApiTargetPresentation.Rows([Person], Qa(), canSave: false).Single().ActionDisabledReason.Should().Contain("cannot be changed from this page");
        var already = Qa();
        already.RestBaseUrl = Person.Url + "/";
        KnownApiTargetPresentation.Rows([Person], already, canSave: true).Single().ActionDisabledReason.Should().Be("QA already uses this address as its API base URL.");
    }

    [Fact]
    public void Adding_a_rest_api_sets_the_api_base_url_and_allows_its_host_like_the_editor()
    {
        var profile = Qa();

        KnownApiTargetPresentation.Apply(profile, Person).Should().Be("API base URL");

        profile.RestBaseUrl.Should().Be(Person.Url);
        profile.AllowedRestHosts.Should().Equal("app.qa.acme.test");
        profile.GraphQlEndpoint.Should().BeNull();
    }

    [Fact]
    public void Adding_a_graphql_api_sets_the_graphql_endpoint()
    {
        var profile = Qa();

        KnownApiTargetPresentation.Apply(profile, GraphQl).Should().Be("GraphQL endpoint");

        profile.GraphQlEndpoint.Should().Be(GraphQl.Url);
        profile.AllowedGraphQlEndpoints.Should().Equal(GraphQl.Url);
        profile.RestBaseUrl.Should().BeNull();
    }

    [Fact]
    public void The_question_names_the_field_the_current_value_and_the_origin()
    {
        var profile = Qa();
        profile.RestBaseUrl = "https://old.qa.acme.test/api";

        var (title, message) = KnownApiTargetPresentation.Confirm(profile, Person);

        title.Should().Be("Add Person as an API target?");
        message.Should().Contain("API base URL of «QA»").And.Contain("It is https://old.qa.acme.test/api now.").And.Contain("Gateway Review");
    }
}
