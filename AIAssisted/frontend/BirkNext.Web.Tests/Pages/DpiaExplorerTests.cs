using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// The DPIA explorer (2026-12-06): one box with every DPIA and risk document of the latest import, grouped by kind; a risk matrix before and after
/// the measures whose cells filter the risks; review findings with the testplan cases that verify them; and plain empty states.
/// </summary>
public sealed class DpiaExplorerTests : BunitContext
{
    private static readonly DpiaDocument Assessment = new()
    {
        Id = "json:docs/analysis/dpia-kilder", Title = "DPIA for Skolenærvær", Kind = DpiaDocumentKind.Assessment, Paths = ["docs/analysis/dpia-kilder/del1.json"],
        Meta = [new("Behandlingsansvarlig", "Bufdir")], OpenQuestions = [new("Del 1", "Hvor lenge lagres data? [AVKLARES med jurist]")],
        Risks =
        [
            new DpiaRisk { Id = "PV-01", Scenario = "Uautorisert tilgang", Area = "Konfidensialitet", S = 4, K = 4, S2 = 2, K2 = 4, NewMeasures = "Tilgangsstyring" },
            new DpiaRisk { Id = "PV-02", Scenario = "Feil data", Area = "Integritet", S = 2, K = 3, S2 = 1, K2 = 3 },
        ],
        ResidualRisk = "Akseptabel etter tiltak.",
    };

    private static readonly DpiaDocument Review = new()
    {
        Id = "md:docs/analysis/skolenaervaer-code-review-dpia.md", Title = "DPIA-gjennomgang", Kind = DpiaDocumentKind.Review, Paths = ["docs/analysis/skolenaervaer-code-review-dpia.md"],
        Findings =
        [
            new DpiaFinding { Id = "DP-19", Title = "Tilgang på felt- og radnivå", Severity = "High", Status = "Reported", Text = "Graderte felter skal skjules." },
            new DpiaFinding { Id = "DP-02", Title = "Logging", Severity = "Low", Text = "Oppslag logges." },
        ],
        Cases = [new DpiaCaseLink("DP-19", "m2lb-sikkerhetstest", "M2LB – Sikkerhetstest", "SI-16", "DPIA: tilgang på felt- og radnivå")],
    };

    private Mock<ITestPlanSuggestionsApiService> Api(DpiaSourceList? list)
    {
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "m2lb", "M2LB")).Object);
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.DpiaSourcesAsync("m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((list, (string?)null));
        api.Setup(x => x.DpiaDocumentAsync("m2lb", Assessment.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Assessment, (string?)null));
        api.Setup(x => x.DpiaDocumentAsync("m2lb", Review.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Review, (string?)null));
        Services.AddSingleton(api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        return api;
    }

    private IRenderedComponent<DpiaExplorer> Open(DpiaSourceList? list, string? doc = null)
    {
        Api(list);
        Services.GetRequiredService<NavigationManager>().NavigateTo(doc is null ? "dpia-explorer" : $"dpia-explorer?doc={Uri.EscapeDataString(doc)}");
        var cut = Render<DpiaExplorer>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dpia-loading]").Should().BeEmpty());
        return cut;
    }

    private static DpiaSourceList Both => new(true, DateTimeOffset.UtcNow, [Assessment.Summary(), Review.Summary()]);

    [Fact]
    public void The_box_lists_every_document_grouped_by_kind_and_opens_the_assessment_first()
    {
        var cut = Open(Both);

        cut.FindAll("[data-testid=dpia-document] optgroup").Select(g => g.GetAttribute("label")).Should().Equal("DPIAs", "DPIA reviews");
        cut.FindAll("[data-testid=dpia-document] option").Should().HaveCount(2);
        cut.WaitForAssertion(() => cut.Find("[data-testid=dpia-title]").TextContent.Should().Be("DPIA for Skolenærvær"));
        cut.Find("[data-testid=dpia-kpi-high]").TextContent.Should().Contain("1").And.Contain("0");
    }

    [Fact]
    public void A_matrix_cell_filters_the_risks_and_after_measures_scores_are_shown()
    {
        var cut = Open(Both);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dpia-matrix]").Should().HaveCount(2));

        var before = cut.FindAll("[data-testid=dpia-matrix]")[0];
        var cell = before.QuerySelectorAll("[data-testid=dpia-cell]").Single(c => c.GetAttribute("data-s") == "4" && c.GetAttribute("data-k") == "4");
        cell.GetAttribute("data-count").Should().Be("1");
        cell.ClassList.Should().Contain("dx-lvl-high");
        cell.Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dpia-risk]").Select(r => r.GetAttribute("data-id")).Should().Equal("PV-01"));
        cut.Find("[data-testid=dpia-risk-after]").TextContent.Should().Contain("= 8");
        cut.Find("[data-testid=dpia-clear-filter]").Click();
        cut.FindAll("[data-testid=dpia-risk]").Should().HaveCount(2);
    }

    [Fact]
    public void A_review_shows_findings_with_the_testplan_cases_that_verify_them()
    {
        var cut = Open(Both, Review.Id);

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dpia-finding]").Should().HaveCount(2));
        var dp19 = cut.FindAll("[data-testid=dpia-finding]").Single(f => f.GetAttribute("data-id") == "DP-19");
        dp19.QuerySelector("[data-testid=dpia-finding-case]")!.TextContent.Should().Contain("SI-16").And.Contain("Sikkerhetstest");
        cut.FindAll("[data-testid=dpia-finding]").Single(f => f.GetAttribute("data-id") == "DP-02").TextContent.Should().Contain("Not in a testplan");

        cut.FindAll("[data-testid=dpia-finding-filter]").Single(b => b.GetAttribute("data-filter") == "tested").Click();
        cut.FindAll("[data-testid=dpia-finding]").Select(f => f.GetAttribute("data-id")).Should().Equal("DP-19");
    }

    [Fact]
    public void Open_questions_mark_what_the_document_says_is_not_settled()
    {
        var cut = Open(Both);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dpia-tab]").Should().NotBeEmpty());
        cut.FindAll("[data-testid=dpia-tab]").Single(t => t.GetAttribute("data-tab") == "questions").Click();

        cut.Find("[data-testid=dpia-question] mark.dx-clarify").TextContent.Should().Be("[AVKLARES med jurist]");
    }

    [Fact]
    public void Checked_risks_show_the_evidence_adjusted_matrix_badge_score_and_evidence_lines()
    {
        var contradicted = new DpiaRiskEvidence
        {
            Status = DpiaEvidenceStatus.Contradicts, S = 3, K = 4, Reason = "The source contradicts a measure the document counts as in place; no reduction is credited.",
            Measures =
            [
                new DpiaMeasureCheck
                {
                    Origin = "existing", Statement = "Ingen passord brukes.", Status = DpiaEvidenceStatus.Contradicts, Reason = "Deployable source does the opposite.",
                    Controls = [new DpiaControlCheck
                    {
                        Control = "secrets", Label = "No keys or passwords in source", Status = DpiaEvidenceStatus.Contradicts, AgainstFiles = 1,
                        Against = [new DpiaEvidenceRef("PersonService/src/Api/appsettings.json", 18, "\"ApiKey\": (value hidden)")],
                    }],
                },
                new DpiaMeasureCheck { Origin = "new", Statement = "Avklare rutinen.", Status = DpiaEvidenceStatus.NotCheckable },
            ],
        };
        var doc = Assessment with
        {
            SourceFiles = 1200,
            Risks = [new DpiaRisk { Id = "PV-11", Scenario = "Nøkler", Area = "Tillit", S = 3, K = 4, S2 = 1, K2 = 4, Evidence = contradicted }],
        };
        Api(new DpiaSourceList(true, DateTimeOffset.UtcNow, [doc.Summary()]))
            .Setup(x => x.DpiaDocumentAsync("m2lb", doc.Id, It.IsAny<CancellationToken>())).ReturnsAsync((doc, (string?)null));
        Services.GetRequiredService<NavigationManager>().NavigateTo("dpia-explorer");
        var cut = Render<DpiaExplorer>();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dpia-matrix]").Select(m => m.GetAttribute("data-basis")).Should().Equal("before", "after", "evidence"));
        cut.Find("[data-testid=dpia-kpi-evidence]").TextContent.Should().Contain("0").And.Contain("of 1").And.Contain("1 contradicted");

        cut.FindAll("[data-testid=dpia-tab]").Single(t => t.GetAttribute("data-tab") == "risks").Click();
        cut.Find("[data-testid=dpia-risk-evidence]").GetAttribute("data-status").Should().Be("Contradicts");
        cut.Find("[data-testid=dpia-risk-evidence-score]").TextContent.Should().Contain("= 12");
        cut.Find("[data-testid=dpia-risk] .dx-card-head").Click();
        var evidence = cut.Find("[data-testid=dpia-evidence]");
        evidence.QuerySelectorAll("[data-testid=dpia-measure]").Should().ContainSingle("the organisational measure is counted, not listed");
        evidence.TextContent.Should().Contain("PersonService/src/Api/appsettings.json:18").And.Contain("(value hidden)").And.Contain("1 measure is organisational");
    }

    [Theory]
    [InlineData(false, "dpia-not-captured")]
    [InlineData(true, "dpia-none")]
    public void An_import_without_documents_says_so_plainly(bool captured, string state)
    {
        var cut = Open(new DpiaSourceList(captured, captured ? DateTimeOffset.UtcNow : null, []));
        cut.FindAll($"[data-testid={state}]").Should().ContainSingle();
        cut.FindAll("[data-testid=dpia-picker]").Should().BeEmpty();
    }
}
