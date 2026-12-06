using BirkNext.Web.Pages.Admin;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-06 (System Settings leftovers): the overview's Refresh read only the build and runtime tiles again — the Configuration tile and the
/// menu badges kept the figures from page open. Documentation Health counts every routable page (redirect-only addresses excluded).
/// </summary>
public partial class SystemSettingsEnvironmentDiagnosticsTests
{
    [Fact]
    public void Overview_Refresh_reads_Configuration_Health_again_and_the_tile_and_badge_follow()
    {
        _handler.ConfigurationHealthJson = """{ "failCount": 2 }""";
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-config-health]").GetAttribute("data-state").Should().Be("issues"));
        var before = Issues(cut.Find("[data-testid=ss-config-health]").TextContent);
        before.Should().BeGreaterThanOrEqualTo(2, "the two failing checks are counted (other checks may add more)");
        cut.FindAll(".ss-nav-item").Single(b => b.TextContent.Contains("Configuration Health")).QuerySelector(".ss-nav-badge")!.TextContent.Should().Be(before.ToString());
        var reads = HealthReads();

        _handler.ConfigurationHealthJson = """{ "failCount": 0 }""";
        cut.Find("[data-testid=ss-overview-refresh]").Click();

        cut.WaitForAssertion(() => Issues(cut.Find("[data-testid=ss-config-health]").TextContent).Should().Be(before - 2));
        HealthReads().Should().BeGreaterThan(reads, "Refresh asks the server again");
        (cut.FindAll(".ss-nav-item").Single(b => b.TextContent.Contains("Configuration Health")).QuerySelector(".ss-nav-badge")?.TextContent ?? "0").Should().Be((before - 2).ToString(), "the menu badge follows");
        cut.Find("[data-testid=ss-overview-fresh]").TextContent.Should().Contain("read on Refresh");
    }

    [Fact]
    public void Documentation_Health_reports_no_page_or_settings_section_without_documentation()
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, "Documentation Health").Should().NotBeNull());
        FindButton(cut, "Documentation Health")!.Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Documentation Health"));
        cut.Markup.Should().NotContain("has no documentation entry", "every routable page and settings section is documented; redirect-only pages are not counted");
        cut.Markup.Should().NotContain("/technical-testing/integrations", "the retired Integrasjonstesting address only redirects");
    }

    private static int Issues(string label) => int.TryParse(label.Split(' ')[0], out var n) ? n : 0;

    private int HealthReads()
    {
        lock (_handler.Paths) return _handler.Paths.Count(p => p == "/api/admin/configuration-health");
    }
}
