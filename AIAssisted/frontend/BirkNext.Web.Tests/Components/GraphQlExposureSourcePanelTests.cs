using BirkNext.RuntimeSecurity;
using BirkNext.TestPlanning;
using BirkNext.Web.Components.TechnicalTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-09 (US 52854 step 3): «Kildesjekk GraphQL» — per module what the source says, a module the testplan names but the import lacks,
/// links to GQX-01..03 of the seeded plan, and what changed since the import before. Never «bestått».</summary>
public sealed class GraphQlExposureSourcePanelTests : BunitContext
{
    private static GraphQlSourceModule Module(string name, GraphQlSourceRestriction nitro) => new()
    {
        Module = name, EndpointFile = $"src/{name}/Program.cs", EndpointLine = 80,
        Settings =
        [
            new() { Tool = GraphQlSourceTool.Nitro, Restriction = nitro, EnvironmentCheck = "IsLocal()", File = $"src/{name}/Program.cs", Line = 80 },
            new() { Tool = GraphQlSourceTool.Introspection, Restriction = GraphQlSourceRestriction.RestrictedToLocal, EnvironmentCheck = "IsLocal()", File = $"src/{name}/GraphQLExtensions.cs", Line = 26, SetAt = "Program.cs:46 AddPersonGraphQL(…)" },
        ],
    };

    private static GraphQlExposureSourceView View() => new()
    {
        PlanKey = GraphQlSourceText.PlanKey, ExpectedModules = ["PersonService", "SkoleService"],
        Results =
        [
            new() { ImportId = "b", ArchiveName = "M2LB (11).zip", CapturedAt = DateTimeOffset.UnixEpoch.AddDays(1), Modules = [Module("M2LB.PersonService.Api", GraphQlSourceRestriction.RestrictedToLocal)] },
            new() { ImportId = "a", ArchiveName = "M2LB.zip", CapturedAt = DateTimeOffset.UnixEpoch, Modules = [Module("M2LB.PersonService.Api", GraphQlSourceRestriction.Development)] },
        ],
    };

    private static TestPlanDraftSummary Plan() => new(Guid.Parse("11111111-1111-1111-1111-111111111111"), "g", "GraphQL-eksponering", null, 1, 6, 0, 0, 0, 0, 0, "x", DateTimeOffset.UnixEpoch)
    { SeedKey = GraphQlSourceText.PlanKey, Kind = ScenarioTestKind.Technical };

    [Fact]
    public void Shows_each_tool_with_where_it_is_set_the_missing_module_the_change_and_links_to_the_plan_cases()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(a => a.GraphQlExposureSourceAsync("import:b", It.IsAny<CancellationToken>())).ReturnsAsync((View(), (string?)null));
        var cut = Render<GraphQlExposureSourcePanel>(p => p.Add(x => x.ProjectKey, "import:b").Add(x => x.Api, api.Object).Add(x => x.Drafts, [Plan()]));

        var module = cut.Find("[data-testid=gqs-module]");
        module.GetAttribute("data-module").Should().Be("M2LB.PersonService.Api");
        cut.FindAll("[data-testid=gqs-setting]").Select(r => r.GetAttribute("data-restriction")).Should().Equal("RestrictedToLocal", "RestrictedToLocal", "NotFound");
        cut.Markup.Should().Contain("Program.cs:46 AddPersonGraphQL(…)").And.Contain("Ikke funnet – bare en kjøring viser om det er på");
        cut.Find("[data-testid=gqs-missing]").GetAttribute("data-module").Should().Be("SkoleService");
        cut.Find("[data-testid=gqs-change]").TextContent.Should().Contain("Nitro").And.Contain("Bare i Local");
        cut.FindAll("[data-testid=gqs-case]").Select(a => a.GetAttribute("href")).Should().Equal(
            "technical-testing/plan?draft=11111111-1111-1111-1111-111111111111&case=GQX-01",
            "technical-testing/plan?draft=11111111-1111-1111-1111-111111111111&case=GQX-02",
            "technical-testing/plan?draft=11111111-1111-1111-1111-111111111111&case=GQX-03");
        cut.Markup.Should().NotContain("Bestått").And.NotContain("bestått");
    }

    [Fact]
    public void Without_a_captured_check_it_asks_for_a_new_import()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(a => a.GraphQlExposureSourceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((new GraphQlExposureSourceView(), (string?)null));
        var cut = Render<GraphQlExposureSourcePanel>(p => p.Add(x => x.ProjectKey, "import:x").Add(x => x.Api, api.Object));
        cut.Find("[data-testid=gqs-none]").TextContent.Should().Contain("Importer prosjektet på nytt");
    }
}
