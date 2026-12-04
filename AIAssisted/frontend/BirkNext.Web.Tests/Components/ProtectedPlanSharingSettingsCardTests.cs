using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// System Settings → Manual Testing → Protected test plans (2026-12-04): the sharing folder (default I:\Direktoratet\LU\M2LB, changeable, off when
/// empty), its state, the plan files in it, and the import that shows what it adds before anything changes. Plus the plan page's save notice.
/// </summary>
public sealed class ProtectedPlanSharingSettingsCardTests : BunitContext
{
    private const string Default = @"I:\Direktoratet\LU\M2LB";
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();

    private static ProtectedPlanSharingView View(string folder = Default, string state = "ok", string origin = "default", params ProtectedPlanShareFile[] files) =>
        new(folder, origin, Default, null, null, state, state == "unavailable" ? $"The folder {folder} cannot be reached from this PC." : null, [.. files]);

    private static readonly ProtectedPlanShareFile KariFile = new("m03-manuell-integrasjonstest.kari.json", "m03-manuell-integrasjonstest", "M03 – Manuell integrasjonstest", 11, 4096, DateTimeOffset.UtcNow, null);

    private IRenderedComponent<ProtectedPlanSharingSettingsCard> Render(ProtectedPlanSharingView view)
    {
        _api.Setup(x => x.ProtectedPlanSharingAsync(It.IsAny<CancellationToken>())).ReturnsAsync((view, (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<ProtectedPlanSharingSettingsCard>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ppsh-folder]"));
        return cut;
    }

    [Fact]
    public void The_default_folder_is_shown_with_its_state_and_can_be_changed()
    {
        SaveProtectedPlanSharingRequest? sent = null;
        _api.Setup(x => x.SaveProtectedPlanSharingAsync(It.IsAny<SaveProtectedPlanSharingRequest>(), It.IsAny<CancellationToken>()))
            .Callback((SaveProtectedPlanSharingRequest r, CancellationToken _) => sent = r).ReturnsAsync((View(@"\\server\delt\M2LB", "ok", "saved"), (string?)null));
        var cut = Render(View(state: "unavailable"));

        cut.Find("[data-testid=ppsh-folder]").GetAttribute("value").Should().Be(Default);
        cut.Find("[data-testid=ppsh-state]").TextContent.Should().Be("Not reachable");
        cut.Find("[data-testid=ppsh-problem]").TextContent.Should().Contain("cannot be reached");
        cut.Find("[data-testid=ppsh-save]").HasAttribute("disabled").Should().BeTrue("nothing changed yet");

        cut.Find("[data-testid=ppsh-folder]").Input(@"\\server\delt\M2LB ");
        cut.Find("[data-testid=ppsh-save]").Click();

        sent!.Folder.Should().Be(@"\\server\delt\M2LB");
        cut.Find("[data-testid=ppsh-notice]").TextContent.Should().Contain(@"written to \\server\delt\M2LB");
        cut.Find("[data-testid=ppsh-state]").TextContent.Should().Be("Reachable");
        cut.Find("[data-testid=ppsh-default]").Should().NotBeNull("a saved folder can go back to the default");
    }

    [Fact]
    public void A_file_in_the_folder_is_previewed_and_only_added_after_confirmation()
    {
        var requests = new List<ImportProtectedPlanRequest>();
        var preview = new ProtectedPlanImportResult("m03-manuell-integrasjonstest", "M03 – Manuell integrasjonstest", Guid.NewGuid(), false,
            [new("MT-10", "Kollegas første test", null)], [new("MT-09", "Feil", "Was in this plan and was removed here; a removed case is not added again.")], 40);
        _api.Setup(x => x.ImportProtectedPlanAsync(It.IsAny<ImportProtectedPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ImportProtectedPlanRequest r, CancellationToken _) => requests.Add(r))
            .ReturnsAsync((ImportProtectedPlanRequest r, CancellationToken _) => (preview with { Applied = r.Apply }, (string?)null));
        var cut = Render(View(files: KariFile));

        cut.Find("[data-testid=ppsh-file]").TextContent.Should().Contain("m03-manuell-integrasjonstest.kari.json").And.Contain("11 test cases");
        cut.Find("[data-testid=ppsh-file-preview]").Click();

        requests.Should().ContainSingle().Which.Should().Be(new ImportProtectedPlanRequest(null, KariFile.Name, false));
        cut.Find("[data-testid=ppsh-added]").TextContent.Should().Contain("MT-10 Kollegas første test");
        cut.Find("[data-testid=ppsh-skipped]").TextContent.Should().Contain("not added again");

        cut.Find("[data-testid=ppsh-apply]").Click();
        requests.Last().Should().Be(new ImportProtectedPlanRequest(null, KariFile.Name, true));
        cut.Find("[data-testid=ppsh-notice]").TextContent.Should().Contain("1 test case was added").And.Contain("MT-10");
        cut.FindAll("[data-testid=ppsh-preview]").Should().BeEmpty();
    }

    [Fact]
    public void A_shared_plan_update_shows_the_projects_what_changes_and_what_is_imported_replaced_and_kept_before_it_is_applied()
    {
        var file = new ProtectedPlanShareFile("testplan-sprint-12-aaaabbbb.json", null, "Sprint 12", 3, 9000, DateTimeOffset.UtcNow, null)
            { Kind = "shared", Owner = "Kari", Revision = 9, LocalState = "update", LocalRevision = 7 };
        var preview = new SharedPlanImportPreview
        {
            ShareKey = "aaaabbbbccccddddeeeeffff00001111", PlanName = "Sprint 12", Owner = "Kari", Revision = 9, PublishedAt = DateTimeOffset.UtcNow, Cases = 3, Scenarios = 3,
            Projects = [new("import:b", "M2LB (m2lb-b.zip)", "m2lb", DateTimeOffset.UtcNow, 2, 3, true, true), new("import:a", "M2LB (m2lb.zip)", "m2lb", DateTimeOffset.UtcNow, 3, 3, true, false)],
            ExistingPlanId = Guid.NewGuid(), ExistingRevision = 7, ExistingProjectKey = "import:b",
            Changed = [new("c1", "Gyldig rapport", ["title", "steps"])], Removed = [new("c3", "Duplikat", [])], Unchanged = 1,
            Imported = ["3 test cases as Kari wrote them"], NotImported = ["Kari's run results: results you record are your own."],
            Overwritten = ["Your copy of version 7 is replaced by version 9"], Kept = ["Your run results and their history."],
        };
        var requests = new List<ImportSharedPlanRequest>();
        _api.Setup(x => x.ImportSharedPlanAsync(It.IsAny<ImportSharedPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ImportSharedPlanRequest r, CancellationToken _) => requests.Add(r))
            .ReturnsAsync((ImportSharedPlanRequest r, CancellationToken _) => (preview with { Applied = r.Apply }, (string?)null));
        var cut = Render(View(files: file));

        cut.Find("[data-testid=ppsh-file-state]").TextContent.Should().Be("Newer version 9 — you have 7");
        cut.Find("[data-testid=ppsh-file-shared]").TextContent.Should().Be("Update …");
        cut.Find("[data-testid=ppsh-file-shared]").Click();

        requests.Should().ContainSingle().Which.Should().Be(new ImportSharedPlanRequest(null, file.Name, null, false));
        cut.Find("[data-testid=ppsh-shared-summary]").TextContent.Should().Contain("Shared by Kari").And.Contain("You have version 7");
        var projects = cut.FindAll("[data-testid=ppsh-project]");
        projects.Should().HaveCount(2);
        projects[0].TextContent.Should().Contain("2 of 3 scenarios found").And.Contain("(recommended)");
        projects[0].QuerySelector("input")!.HasAttribute("checked").Should().BeTrue("the copy stays in its project unless another is chosen");
        cut.Find("[data-testid=ppsh-case-changed]").TextContent.Should().Contain("Gyldig rapport (title, steps)");
        cut.Find("[data-testid=ppsh-case-removed]").TextContent.Should().Contain("Duplikat");
        cut.Find("[data-testid=ppsh-imported]").TextContent.Should().Contain("as Kari wrote them");
        cut.Find("[data-testid=ppsh-not-imported]").TextContent.Should().Contain("Kari's run results");
        cut.Find("[data-testid=ppsh-overwritten]").TextContent.Should().Contain("replaced by version 9");
        cut.Find("[data-testid=ppsh-kept]").TextContent.Should().Contain("Your run results");

        projects[1].QuerySelector("input")!.Change(true);
        cut.Find("[data-testid=ppsh-shared-apply]").TextContent.Should().Be("Update to version 9");
        cut.Find("[data-testid=ppsh-shared-apply]").Click();
        requests.Last().Should().Be(new ImportSharedPlanRequest(null, file.Name, "import:a", true));
        cut.Find("[data-testid=ppsh-notice]").TextContent.Should().Contain("updated as a read-only copy in «M2LB (m2lb.zip)»");
    }

    [Fact]
    public void The_shared_badge_says_who_shares_the_plan_and_that_a_copy_cannot_be_edited()
    {
        var copy = Render<SharedPlanBadge>(p => p.Add(x => x.Owner, "Kari"));
        copy.Find("[data-testid=mpp-shared]").TextContent.Trim().Should().Be("Delt av Kari");
        copy.Find("[data-testid=mpp-shared]").GetAttribute("title").Should().Contain("Kan ikke endres her").And.Contain("Du kan: gjennomføre testene");
        var mine = Render<SharedPlanBadge>();
        mine.Find("[data-testid=mpp-shared]").TextContent.Trim().Should().Be("Delt");
    }

    [Fact]
    public void The_save_notice_says_where_the_plan_was_shared_or_why_not()
    {
        var plan = new TestPlanDraft { PlanName = "M03" };
        ManualTestingPlan.SharedNotice(plan, "Lagret.").Should().Be("Lagret.", "an ordinary plan is not shared");

        var shared = plan with { SharedExport = new(true, @"I:\Direktoratet\LU\M2LB\m03-manuell-integrasjonstest.ola.json", null, ["MT-10"], ["MT-10: mangler testdata"]) };
        ManualTestingPlan.SharedNotice(shared, "Lagret.").Should().Be(
            @"Lagret. Delt til I:\Direktoratet\LU\M2LB\m03-manuell-integrasjonstest.ola.json. Nye testtilfeller fikk test-ID MT-10. Før planen kan legges inn i BirkNext: MT-10: mangler testdata.");

        var notShared = plan with { SharedExport = new(false, null, "Delingsmappen finnes ikke.", [], []) };
        ManualTestingPlan.SharedNotice(notShared, "Lagret.").Should().Be("Lagret. Delingsmappen finnes ikke.");
    }
}
