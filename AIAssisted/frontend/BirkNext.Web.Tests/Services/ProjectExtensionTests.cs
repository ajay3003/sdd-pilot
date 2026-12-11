using BirkNext.Applicability;
using BirkNext.Integrations;
using BirkNext.Web.Services;
using FluentAssertions;
using T = BirkNext.Web.Services.TechnicalTestingPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Prosjektutvidelser (2026-12-01): a project extension is shown only for the project it belongs to, in the workspace where its work happens —
/// Technical Testing (Skolenærvær with Integrations, M01 with APIs &amp; contracts) and Test Management; never Manual Testing (M01 is technical only).
/// </summary>
public sealed class ProjectExtensionTests
{
    private static readonly Guid Project = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("22222222-0000-0000-0000-000000000002");

    private static SourceSetupView Setup(Guid snapshot, bool bound = false) => new()
    {
        Packs = [new TestPackSourceSetup("skolenaervaer", "Skolenærvær", [new TestPackSourceStatus(new TestPackSourceRole("mu", "MU", ""), TestPackSourceState.AvailableNotBound)
            { Candidates = [new TestPackSourceCandidate(snapshot, "Tiltak 2.zip", "f", DateTimeOffset.UtcNow) { Bound = bound }] }])],
    };

    [Fact]
    public void Skolenaervaer_applies_only_when_one_of_its_sources_is_the_selected_project_s_or_is_bound()
    {
        ProjectExtensionState.PackApplies(Setup(Project), "skolenaervaer", [Project]).Should().BeTrue();
        ProjectExtensionState.PackApplies(Setup(Other), "skolenaervaer", [Project]).Should().BeFalse("its source belongs to another application");
        ProjectExtensionState.PackApplies(Setup(Other, bound: true), "skolenaervaer", [Project]).Should().BeTrue("the active environment binds it");
        ProjectExtensionState.PackApplies(null, "skolenaervaer", [Project]).Should().BeFalse("nothing read, nothing shown");
        ProjectExtensionState.PackApplies(Setup(Project), "another-pack", [Project]).Should().BeFalse();
    }

    [Fact]
    public void M01_applies_only_when_the_extension_is_enabled_for_the_project()
    {
        ProjectExtensionState.M01Applies(new ReviewApplicability { Status = ApplicabilityStatus.Applicable }).Should().BeTrue();
        ProjectExtensionState.M01Applies(new ReviewApplicability { Status = ApplicabilityStatus.NotApplicable }).Should().BeFalse();
        ProjectExtensionState.M01Applies(null).Should().BeFalse("not read");
    }

    [Fact]
    public void Each_extension_sits_with_the_area_it_belongs_to_and_only_when_it_applies()
    {
        IReadOnlySet<string> both = new HashSet<string> { ProjectExtensionState.SkolenaervaerRoute, ProjectExtensionState.M01Route };
        T.ExtensionLinks(TechnicalArea.Integration, both).Should().Equal(("Integration Quality Review → Skolenærvær", "integration-quality-review?view=skolenaervaer"));
        T.ExtensionLinks(TechnicalArea.Api, both).Should().Equal(("API Quality Review → Kode 6/7-testplan", "api-quality-review?view=testplaner&plan=m2lb-kode67-api-ende-til-ende#testplaner"));
        T.ExtensionLinks(TechnicalArea.Frontend, both).Should().BeEmpty();
        T.ExtensionLinks(TechnicalArea.Integration, new HashSet<string>()).Should().BeEmpty();
        T.ExtensionLinks(TechnicalArea.Api, null).Should().BeEmpty();
    }

    [Fact]
    public void Technical_Testing_and_Test_Management_hold_the_extensions_and_Manual_Testing_never_does()
    {
        var technical = WorkspaceViews.Of(WorkspaceView.TechnicalTester);
        // 2026-12-11: the Skolenærvær pack is a tab of Integration Quality Review and Kode 6/7 a testplan in API Quality Review (both under
        // Verktøy), so no workspace has a «Prosjektutvidelser» group or section any more.
        technical.Groups!.Should().NotContain(g => g.Id == "tt-extensions");
        WorkspaceViews.Of(WorkspaceView.TestLead).Groups!.Should().NotContain(g => g.Id == "tl-extensions");
        technical.Modules.Should().NotContain(ProjectExtensionState.M01Route).And.Contain("integration-quality-review").And.Contain("api-quality-review");
        WorkspaceViews.Of(WorkspaceView.ManualTesting).Modules.Should().NotContain(ProjectExtensionState.M01Route);
        WorkspaceViews.Of(WorkspaceView.ManualTesting).Modules.Should().NotContain(ProjectExtensionState.LegacySkolenaervaerRoute);
        NavigationCatalog.Sections.Should().NotContain(s => s.Id == "extensions");
    }
}
