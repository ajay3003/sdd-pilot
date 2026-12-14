using System.Text.RegularExpressions;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14 (Testflyt): every «Slik gjør du» link on the Headless E2E tabs and every «Neste steg» link points to an anchor that exists in the
/// user guide chapter «Slik lager du automatiserte headless-tester», so a renamed guide part can never leave a stale link.
/// </summary>
public sealed class HeadlessE2eGuideLinkTests
{
    private static readonly string Source = string.Join("\n", DocumentationCatalog.ReadGuideSource(typeof(UserGuide).Assembly)!);
    private static readonly HashSet<string> Anchors = Regex.Matches(Source, "\\bid=\"([^\"@]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void Every_anchor_the_Headless_E2E_pages_link_to_exists_in_the_guide()
    {
        HeadlessE2ePresentation.GuideAnchors.Should().NotBeEmpty();
        foreach (var anchor in HeadlessE2ePresentation.GuideAnchors) Anchors.Should().Contain(anchor, $"«Slik gjør du» or «Neste steg» links to #{anchor}");
        var chapter = UserGuideContent.Topics.Single(t => t.Id == "headless-e2e-slik");
        chapter.Anchors.Should().Contain(HeadlessE2ePresentation.GuideAnchors, "the chapter owns every part the pages link to");
    }

    [Theory]
    [InlineData(HeadlessE2ePresentation.OverviewView, "headless-e2e-innhold")]
    [InlineData(HeadlessE2ePresentation.FlowsView, "headless-e2e-testflyt")]
    [InlineData(HeadlessE2ePresentation.ReviewView, "headless-e2e-generer")]
    [InlineData(HeadlessE2ePresentation.ResultsView, "headless-e2e-resultater")]
    [InlineData(HeadlessE2ePresentation.SetupView, "headless-e2e-oppsett")]
    public void Each_tab_links_to_its_part_of_the_chapter_with_a_tooltip(string view, string anchor)
    {
        var (a, tooltip) = HeadlessE2ePresentation.GuideFor(view);
        a.Should().Be(anchor);
        tooltip.Should().NotBeNullOrWhiteSpace();
        HeadlessE2ePresentation.GuideHref(a).Should().Be($"/user-guide#{anchor}");
    }

    [Fact]
    public void The_chapter_has_a_table_of_contents_that_links_to_its_own_parts()
    {
        var toc = Regex.Match(Source, "<nav id=\"headless-e2e-innhold\"[\\s\\S]*?</nav>").Value;
        toc.Should().NotBeEmpty();
        foreach (Match link in Regex.Matches(toc, "href=\"/user-guide#([^\"]+)\"")) Anchors.Should().Contain(link.Groups[1].Value);
        Regex.Matches(toc, "href=\"/user-guide#").Count.Should().BeGreaterThanOrEqualTo(11);
    }
}
