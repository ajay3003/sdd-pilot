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
/// System Settings → Test Planning → Protected test plans (2026-12-04): the sharing folder (default I:\Direktoratet\LU\M2LB, changeable, off when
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

    /// <summary>2026-12-06 (System Settings leftovers): a failed read is a plain error with Retry; turning sharing off (an empty folder) and going
    /// back to the default folder ask first (the System Settings inline confirmation).</summary>
    [Fact]
    public void A_failed_read_shows_a_plain_error_and_Retry_reads_the_card_again()
    {
        _api.SetupSequence(x => x.ProtectedPlanSharingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(((ProtectedPlanSharingView?)null, "The sharing settings could not be read (HTTP 500)."))
            .ReturnsAsync((View(), (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<ProtectedPlanSharingSettingsCard>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ppsh-loading]").TextContent.Should().Contain("could not be read"));
        cut.Find("[data-testid=ppsh-loading]").GetAttribute("role").Should().Be("alert");

        cut.Find("[data-testid=ppsh-retry]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ppsh-folder]").GetAttribute("value").Should().Be(Default));
    }

    [Fact]
    public void Turning_sharing_off_and_using_the_default_ask_first()
    {
        var sent = new List<SaveProtectedPlanSharingRequest>();
        _api.Setup(x => x.SaveProtectedPlanSharingAsync(It.IsAny<SaveProtectedPlanSharingRequest>(), It.IsAny<CancellationToken>()))
            .Callback((SaveProtectedPlanSharingRequest r, CancellationToken _) => sent.Add(r))
            .ReturnsAsync((SaveProtectedPlanSharingRequest r, CancellationToken _) => (r.Folder is null ? View() : View(r.Folder, r.Folder.Length == 0 ? "off" : "ok", "saved"), (string?)null));
        var cut = Render(View(@"\\server\delt\M2LB", "ok", "saved"));

        cut.Find("[data-testid=ppsh-folder]").Input("");
        cut.Find("[data-testid=ppsh-save]").Click();
        cut.Find("[data-testid=ppsh-confirm]").TextContent.Should().Contain("Turn sharing off?");
        sent.Should().BeEmpty("asking saves nothing");
        cut.Find("[data-testid=ppsh-confirm-no]").Click();
        cut.FindAll("[data-testid=ppsh-confirm]").Should().BeEmpty();

        cut.Find("[data-testid=ppsh-default]").Click();
        cut.Find("[data-testid=ppsh-confirm]").TextContent.Should().Contain("Go back to the default folder").And.Contain(Default);
        cut.Find("[data-testid=ppsh-confirm-yes]").Click();
        cut.WaitForAssertion(() => sent.Should().ContainSingle().Which.Folder.Should().BeNull("null is the default folder"));

        cut.Find("[data-testid=ppsh-folder]").Input("");
        cut.Find("[data-testid=ppsh-save]").Click();
        cut.Find("[data-testid=ppsh-confirm-yes]").Click();
        cut.WaitForAssertion(() => sent.Should().HaveCount(2));
        sent[1].Folder.Should().Be("", "an empty folder turns sharing off");
        cut.Find("[data-testid=ppsh-notice]").TextContent.Should().Contain("Sharing is off");
    }

    private IRenderedComponent<TestPlanImportPanel> RenderImport(ProtectedPlanSharingView view, string? currentProject = null)
    {
        _api.Setup(x => x.ProtectedPlanSharingAsync(It.IsAny<CancellationToken>())).ReturnsAsync((view, (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<TestPlanImportPanel>(p => p.Add(x => x.CurrentProjectKey, currentProject));
        cut.WaitForAssertion(() => cut.Find("[data-testid=tpi-folder]"));
        return cut;
    }

    [Fact]
    public void System_Settings_keeps_only_the_folder_and_points_to_Testplaner_for_import()
    {
        var cut = Render(View(files: KariFile));
        cut.FindAll("[data-testid=ppsh-file]").Should().BeEmpty("importing lives on Testplaner (2026-12-04)");
        cut.Find("[data-testid=ppsh-import-link] a").GetAttribute("href").Should().Be("manual-testing/plans?create=import");
    }

    [Fact]
    public void Testplaner_import_previews_a_protected_file_and_only_adds_after_confirmation()
    {
        var requests = new List<ImportProtectedPlanRequest>();
        var preview = new ProtectedPlanImportResult("m03-manuell-integrasjonstest", "M03 – Manuell integrasjonstest", Guid.NewGuid(), false,
            [new("MT-10", "Kollegas første test", null)], [new("MT-09", "Feil", "Var i testplanen og er fjernet her; et fjernet testtilfelle legges ikke til igjen.")], 40);
        _api.Setup(x => x.ImportProtectedPlanAsync(It.IsAny<ImportProtectedPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ImportProtectedPlanRequest r, CancellationToken _) => requests.Add(r))
            .ReturnsAsync((ImportProtectedPlanRequest r, CancellationToken _) => (preview with { Applied = r.Apply }, (string?)null));
        var cut = RenderImport(View(files: KariFile));

        cut.Find("[data-testid=tpi-folder]").TextContent.Should().Contain(Default);
        cut.Find("[data-testid=tpi-file]").TextContent.Should().Contain("m03-manuell-integrasjonstest.kari.json").And.Contain("11 testtilfeller").And.Contain("beskyttet testplan");
        cut.Find("[data-testid=tpi-file-preview]").Click();

        requests.Should().ContainSingle().Which.Should().Be(new ImportProtectedPlanRequest(null, KariFile.Name, false));
        cut.Find("[data-testid=tpi-added]").TextContent.Should().Contain("MT-10 Kollegas første test");
        cut.Find("[data-testid=tpi-skipped]").TextContent.Should().Contain("legges ikke til igjen");

        cut.Find("[data-testid=tpi-apply]").Click();
        requests.Last().Should().Be(new ImportProtectedPlanRequest(null, KariFile.Name, true));
        cut.Find("[data-testid=tpi-notice]").TextContent.Should().Contain("1 testtilfelle lagt til").And.Contain("MT-10");
        cut.FindAll("[data-testid=tpi-preview]").Should().BeEmpty();
    }

    [Fact]
    public void Testplaner_import_of_a_shared_update_shows_projects_changes_and_what_is_imported_replaced_and_kept_before_it_is_applied()
    {
        var file = new ProtectedPlanShareFile("testplan-sprint-12-aaaabbbb.json", null, "Sprint 12", 3, 9000, DateTimeOffset.UtcNow, null)
            { Kind = "shared", Owner = "Kari", Revision = 9, LocalState = "update", LocalRevision = 7 };
        var preview = new SharedPlanImportPreview
        {
            ShareKey = "aaaabbbbccccddddeeeeffff00001111", PlanName = "Sprint 12", Owner = "Kari", Revision = 9, PublishedAt = DateTimeOffset.UtcNow, Cases = 3, Scenarios = 3,
            Projects = [new("import:b", "M2LB (m2lb-b.zip)", "m2lb", DateTimeOffset.UtcNow, 2, 3, true, true), new("import:a", "M2LB (m2lb.zip)", "m2lb", DateTimeOffset.UtcNow, 3, 3, true, false)],
            ExistingPlanId = Guid.NewGuid(), ExistingRevision = 7, ExistingProjectKey = "import:b",
            Changed = [new("c1", "Gyldig rapport", ["tittel", "teststeg"])], Removed = [new("c3", "Duplikat", [])], Unchanged = 1,
            Imported = ["3 testtilfeller slik Kari skrev dem"], NotImported = ["Testresultatene til Kari: resultatene du registrerer, er dine egne."],
            Overwritten = ["Kopien din av versjon 7 erstattes av versjon 9"], Kept = ["Testresultatene dine og historikken deres."],
        };
        var requests = new List<ImportSharedPlanRequest>();
        _api.Setup(x => x.ImportSharedPlanAsync(It.IsAny<ImportSharedPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ImportSharedPlanRequest r, CancellationToken _) => requests.Add(r))
            .ReturnsAsync((ImportSharedPlanRequest r, CancellationToken _) => (preview with { Applied = r.Apply }, (string?)null));
        var cut = RenderImport(View(files: file), currentProject: "import:a");

        cut.Find("[data-testid=tpi-file-state]").TextContent.Should().Be("Ny versjon 9 — du har 7");
        cut.Find("[data-testid=tpi-file-shared]").TextContent.Should().Be("Oppdater …");
        cut.Find("[data-testid=tpi-file-shared]").Click();

        requests.Should().ContainSingle().Which.Should().Be(new ImportSharedPlanRequest(null, file.Name, null, false));
        cut.Find("[data-testid=tpi-shared-summary]").TextContent.Should().Contain("Delt av Kari").And.Contain("Du har versjon 7");
        var projects = cut.FindAll("[data-testid=tpi-project]");
        projects.Should().HaveCount(2);
        projects[0].TextContent.Should().Contain("2 av 3 scenarioer funnet").And.Contain("(anbefalt)");
        projects[1].TextContent.Should().Contain("(valgt prosjekt)");
        projects[0].QuerySelector("input")!.HasAttribute("checked").Should().BeTrue("an update keeps the copy in its own project unless another is chosen");
        cut.Find("[data-testid=tpi-case-changed]").TextContent.Should().Contain("Gyldig rapport (tittel, teststeg)");
        cut.Find("[data-testid=tpi-case-removed]").TextContent.Should().Contain("Duplikat");
        cut.Find("[data-testid=tpi-imported]").TextContent.Should().Contain("slik Kari skrev dem");
        cut.Find("[data-testid=tpi-not-imported]").TextContent.Should().Contain("Testresultatene til Kari");
        cut.Find("[data-testid=tpi-overwritten]").TextContent.Should().Contain("erstattes av versjon 9");
        cut.Find("[data-testid=tpi-kept]").TextContent.Should().Contain("Testresultatene dine");

        projects[1].QuerySelector("input")!.Change(true);
        cut.Find("[data-testid=tpi-shared-apply]").TextContent.Should().Be("Oppdater til versjon 9");
        cut.Find("[data-testid=tpi-shared-apply]").Click();
        requests.Last().Should().Be(new ImportSharedPlanRequest(null, file.Name, "import:a", true));
        cut.Find("[data-testid=tpi-notice]").TextContent.Should().Contain("er oppdatert som en kopi som ikke kan endres, i «M2LB (m2lb.zip)»");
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
