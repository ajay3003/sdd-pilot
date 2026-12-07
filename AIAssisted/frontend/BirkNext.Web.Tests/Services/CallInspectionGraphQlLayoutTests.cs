using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-07 (user: Endpoint Discovery noise): a captured GraphQL query is shown laid out, not as one endless line.</summary>
public sealed class CallInspectionGraphQlLayoutTests
{
    [Fact]
    public void A_one_line_query_is_indented_by_its_selections_and_keeps_its_arguments_together()
    {
        var pretty = CallInspection.PrettyGraphQl("query SearchBarn($criteria: SearchInput!) { searchBarn(criteria: $criteria, first: 10) { totalCount items { id navn } } }");
        pretty.Should().Be(string.Join('\n',
            "query SearchBarn($criteria: SearchInput!) {",
            "  searchBarn(criteria: $criteria, first: 10) {",
            "    totalCount",
            "    items {",
            "      id",
            "      navn",
            "    }",
            "  }",
            "}"));
    }

    [Fact]
    public void Strings_are_kept_as_written_and_an_already_laid_out_query_is_left_alone()
    {
        CallInspection.PrettyGraphQl("{ a(q: \"x { y }\") { b } }").Should().Be("{\n  a(q: \"x { y }\") {\n    b\n  }\n}");
        var laid = "query {\n  a {\n    b\n  }\n}";
        CallInspection.PrettyGraphQl(laid).Should().Be(laid);
    }

    [Fact]
    public void The_status_meaning_does_not_repeat_the_reason_phrase_shown_beside_it()
    {
        CallInspection.StatusMeaning(200, "OK").Should().Be("The server answered with what was asked for.");
        CallInspection.StatusMeaning(401, "Unauthorized").Should().StartWith("Not signed in:", "a different reason phrase keeps the plain label");
    }
}
