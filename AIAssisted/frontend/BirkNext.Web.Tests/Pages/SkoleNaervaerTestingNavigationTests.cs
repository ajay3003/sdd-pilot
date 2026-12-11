using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>2026-12-11: Skolenærvær Testing is merged into Integration Quality Review → Skolenærvær — no menu item, Feature Visibility entry or
/// documentation feature of its own; the old address redirects with its query and fragment.</summary>
public sealed class SkoleNaervaerTestingNavigationTests
{
    [Fact]
    public void Skolenaervaer_has_no_menu_item_of_its_own_and_is_found_through_Integration_Quality_Review()
    {
        var items = NavigationCatalog.Sections.SelectMany(section => section.Items).ToList();
        items.Should().NotContain(item => item.Route == ProjectExtensionState.LegacySkolenaervaerRoute || item.Label == "Skolenærvær Testing");
        items.Single(item => item.Route == "integration-quality-review").Aliases.Should().Contain("Skolenærvær");
    }

    [Fact]
    public void Documentation_lists_the_tab_under_Integration_Quality_Review_only()
    {
        DocumentationCatalog.Features.Should().NotContain(item => item.FeatureId == "extensions/skolenaervaer");
        DocumentationCatalog.DetailFor("integration-quality-review").Purpose.Should().Contain("Skolenærvær tab");
    }

    [Theory]
    [InlineData("http://localhost/extensions/skolenaervaer", "integration-quality-review?view=skolenaervaer")]
    [InlineData("http://localhost/extensions/skolenaervaer?tab=rapportmottak&setup=continue", "integration-quality-review?view=skolenaervaer&tab=rapportmottak&setup=continue")]
    [InlineData("http://localhost/extensions/skolenaervaer?tab=rapportmottak&altinn-sign-in=done#snt-rapport", "integration-quality-review?view=skolenaervaer&tab=rapportmottak&altinn-sign-in=done#snt-rapport")]
    [InlineData("http://localhost/extensions/skolenaervaer?view=other&tab=history", "integration-quality-review?view=skolenaervaer&tab=history")]
    public void The_old_address_redirects_to_the_tab_keeping_query_and_fragment(string from, string to) =>
        SkoleNaervaerRedirect.Target(from).Should().Be(to);

    [Fact]
    public void Pack_links_point_at_the_tab()
    {
        TestPackPresentation.PageHref("skolenaervaer").Should().Be("integration-quality-review?view=skolenaervaer");
        TestPackPresentation.ViewHref("skolenaervaer", "rapportmottak", setup: true).Should().Be("integration-quality-review?view=skolenaervaer&tab=rapportmottak&setup=continue");
        IntegrationReviewPrerunPresentation.ResolveView("skolenaervaer").Should().Be(IntegrationReviewPackTabs.Skolenaervaer.Key);
        foreach (var old in new[] { "test-verify", "active-tests", "extensions", "test-configuration" })
            IntegrationReviewPrerunPresentation.ResolveView(old).Should().Be(IntegrationReviewPrerunPresentation.SetupView);
    }
}
