using BirkNext.Web.Pages;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>2026-12-09 (user: «weird UI»): the rule-check cards stay short — at most four rule numbers, a long answer cut at its first sentence or
/// colon; the whole text is behind «Show all».</summary>
public class DependencyReviewRuleCheckTextTests
{
    [Fact]
    public void Rule_numbers_are_cut_after_four_and_a_long_answer_after_its_first_sentence()
    {
        DependencyReview.RcRulesShort([1, 2]).Should().Be("#1 #2");
        DependencyReview.RcRulesShort([.. Enumerable.Range(1, 23)]).Should().Be("#1 #2 #3 #4 +19");

        DependencyReview.RcShort("Merged automatically for 17 of 19 checked.").Should().Be("Merged automatically for 17 of 19 checked.");
        var groups = "Some update types share a pull request: " + string.Join("; ", Enumerable.Range(1, 20).Select(i => $"«Module{i} - NuGet packages» takes patch and minor"));
        DependencyReview.RcShort(groups).Should().Be("Some update types share a pull request …");
        var noBreak = new string('x', 300);
        DependencyReview.RcShort(noBreak).Should().HaveLength(162).And.EndWith(" …");
    }
}
