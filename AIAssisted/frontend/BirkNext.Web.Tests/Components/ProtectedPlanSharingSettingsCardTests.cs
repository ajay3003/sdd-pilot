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
