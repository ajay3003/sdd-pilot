using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// The Change Review page (2026-12-06): changed documents and DPIA documents in one list, what changed and what to check for the chosen one,
/// Accept as reviewed (only with write permission), and a plain state when nothing changed.
/// </summary>
public sealed class ChangeReviewTests : BunitContext
{
    private const string Before = "# Spec\n## Requirements\n- FR-001: Register a person.\n";
    private const string After = "# Spec\n## Requirements\n- FR-001: Register a person with a national id.\n- FR-002: Delete on request.\n";

    private static SddLifecycleState State(bool changed)
    {
        var state = new SddLifecycleState();
        void Add(string content, int n) => state.Revisions.Add(new SddArtifactRevision
        {
            Role = "Specification", FileName = "specs/001/spec.md", SourceReference = "specs/001/spec.md", Content = content, Fingerprint = "fp-" + content.Length,
            WorkspaceScope = "m2lb", Revision = n, CapturedAt = new DateTimeOffset(2026, 12, n, 8, 0, 0, TimeSpan.Zero),
        });
        Add(Before, 1);
        Add(changed ? After : Before, 2);
        return state;
    }

    private Mock<ITestPlanSuggestionsApiService> Setup(bool changed, bool canWrite, List<DpiaDocumentChanges>? dpia = null)
    {
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "m2lb", "M2LB")).Object);
        var session = new Mock<IWorkspaceSessionService>();
        session.SetupGet(x => x.SddLifecycle).Returns(State(changed));
        Services.AddSingleton(session.Object);
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.ChangeReviewBaselinesAsync("m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((new ChangeReviewBaselines("m2lb", [], canWrite), (string?)null));
        api.Setup(x => x.DpiaChangesAsync("m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((dpia ?? [], (string?)null));
        api.Setup(x => x.ChangeReviewCasesAsync("m2lb", "specs/001/spec.md", It.IsAny<CancellationToken>())).ReturnsAsync((
            new List<ChangeReviewCase> { new(Guid.NewGuid(), "M2LB – Funksjonell", "TC-01", "Registrer person", ["FR-001"], true) }, (string?)null));
        api.Setup(x => x.AcceptReviewedAsync(It.IsAny<AcceptDocumentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AcceptDocumentRequest r, CancellationToken _) => (new ChangeReviewBaselines("m2lb", [new ReviewedDocument(r.Key, r.Fingerprint, DateTimeOffset.UtcNow, "Tester")], true), (string?)null));
        Services.AddSingleton(api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        return api;
    }

    private IRenderedComponent<ChangeReview> Open()
    {
        var cut = Render<ChangeReview>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=change-review-loading]").Should().BeEmpty());
        return cut;
    }

    [Fact]
    public void A_changed_document_shows_what_changed_and_the_testplan_cases_to_check()
    {
        Setup(changed: true, canWrite: true);
        var cut = Open();

        cut.Find("[data-testid=change-review-kpi-documents]").TextContent.Should().Contain("1");
        cut.FindAll("[data-testid=change-review-item]").Should().ContainSingle();
        cut.WaitForAssertion(() => cut.Find("[data-testid=change-review-ids]").TextContent.Should().Contain("FR-001").And.Contain("FR-002"));
        cut.Find("[data-testid=change-review-sections]").TextContent.Should().Contain("Requirements");
        cut.Find("[data-testid=change-review-flow] [aria-current=step]").GetAttribute("data-step").Should().Be("2");

        cut.FindAll("[data-testid=change-review-tab]").Single(t => t.GetAttribute("data-tab") == "check").Click();
        var cases = cut.Find("[data-testid=change-review-cases]");
        cases.TextContent.Should().Contain("TC-01").And.Contain("Needs a decision").And.Contain("FR-001");
        cases.QuerySelector("a")!.GetAttribute("href").Should().Contain("area=prepare").And.Contain("case=TC-01");
    }

    [Fact]
    public void Accepting_makes_the_current_version_the_reviewed_one()
    {
        var api = Setup(changed: true, canWrite: true);
        var cut = Open();

        cut.WaitForAssertion(() => cut.Find("[data-testid=change-review-accept]"));
        cut.Find("[data-testid=change-review-accept]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=change-review-message]").TextContent.Should().Contain("spec.md v2 is the reviewed version"));
        api.Verify(x => x.AcceptReviewedAsync(It.Is<AcceptDocumentRequest>(r => r.Fingerprint == "fp-" + After.Length && r.ProjectKey == "m2lb"), It.IsAny<CancellationToken>()), Times.Once);
        cut.FindAll("[data-testid=change-review-item]").Should().BeEmpty();
        cut.Find("[data-testid=change-review-none]");
        cut.Find("[data-testid=change-review-flow] [aria-current=step]").GetAttribute("data-step").Should().Be("4");
    }

    [Fact]
    public void Without_write_permission_the_page_is_read_only()
    {
        Setup(changed: true, canWrite: false);
        var cut = Open();

        cut.WaitForAssertion(() => cut.Find("[data-testid=change-review-read-only]"));
        cut.FindAll("[data-testid=change-review-accept]").Should().BeEmpty();
    }

    [Fact]
    public void Nothing_changed_reads_as_nothing_to_review_and_lists_the_documents_up_to_date()
    {
        Setup(changed: false, canWrite: true);
        var cut = Open();

        cut.Find("[data-testid=change-review-none]").TextContent.Should().Contain("Nothing to review");
        cut.Find("[data-testid=change-review-up-to-date]").TextContent.Should().Contain("specs/001/spec.md");
    }

    [Fact]
    public void A_changed_DPIA_lists_its_risk_changes()
    {
        var dpia = new DpiaDocumentChanges("json:docs/dpia-kilder", "DPIA for M2LB", DpiaDocumentKind.Assessment, null, "abc",
            [new DpiaChange("risk", "PV-16", "added", "New risk: Lekkasje", After: "S3×K4 → S2×K4"), new DpiaChange("evidence", "PV-11", "changed", "Source evidence weakened", "Partial · S3×K4", "Contradicts · S4×K4")]);
        Setup(changed: false, canWrite: true, dpia: [dpia]);
        var cut = Open();

        cut.FindAll("[data-testid=change-review-dpia-item]").Should().ContainSingle();
        cut.WaitForAssertion(() => cut.Find("[data-testid=change-review-dpia-changes]").TextContent.Should().Contain("PV-16").And.Contain("Source evidence weakened"));
        cut.Find("[data-testid=change-review-accept-dpia]");
    }
}
