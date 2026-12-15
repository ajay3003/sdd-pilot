using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// Export to Azure DevOps (Plan &amp; prepare): Excel is the default, every case shows why it is or is not in the file, destination values are shown
/// as "confirm in Azure DevOps" (never verified offline), blocking problems disable the download, the download goes through the browser with the
/// file the server built, update mode asks for ids and an explicit confirmation, settings are saved only with write permission.
/// </summary>
public sealed class AdoExportWizardTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private readonly Mock<IAdoExportApiService> _api = new();
    private readonly List<AdoExportRequest> _previews = [];
    private AdoExportRequest? _file;

    private static TestPlanDraft Draft() => new()
    {
        Id = PlanId, GuideKey = "project:library", ProjectKey = "library", PlanName = "Library plan", Revision = 4,
        Cases =
        [
            new() { Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, Owner = "library", ScenarioId = "c1" }, Review = TestCaseReviewState.Accepted, Generated = new() { Title = "Borrow" } },
            new() { Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, Owner = "library", ScenarioId = "c2" }, Generated = new() { Title = "Return" } },
        ],
    };

    private static AdoExportPreview Preview(bool canDownload, AdoExportRequest r) => new()
    {
        ProjectKey = "library", DraftId = PlanId, PlanName = "Library plan", PlanRevision = 4, TotalCases = 2, SelectedCases = 1, ReadyCases = canDownload ? 1 : 0,
        CasesNeedingAttention = canDownload ? 0 : 1, CanDownload = canDownload, Headers = [.. AdoExport.Headers],
        Cases =
        [
            new() { CaseId = "c1", CaseKey = $"{PlanId:N}/c1", Title = "Borrow", Review = "Approved", Included = true, Steps = 2,
                Issues = canDownload ? [] : [new(AdoIssueLevel.Blocking, "1 step needs an expected result.", "c1")] },
            new() { CaseId = "c2", CaseKey = $"{PlanId:N}/c2", Title = "Return", Review = "Prepared", Included = false, ExcludedReason = "Not approved yet — choose \"Include cases that are not approved\" to export it", Steps = 1 },
        ],
        Rows = canDownload ? [new("", "Test Case", "Borrow", 1, "Open", "Shown", "Library\\Loans", "", "Design", null), new("", "Test Case", "Borrow", 2, "Lend", "Lent", "Library\\Loans", "", "Design", null)] : [],
        Fields =
        [
            new("Area Path", r.Profile.AreaPath, string.IsNullOrEmpty(r.Profile.AreaPath) ? AdoFieldCheck.Missing : AdoFieldCheck.NeedsConfirmationInAzureDevOps, "x"),
            new("State", "Design", AdoFieldCheck.NeedsConfirmationInAzureDevOps, "Proposed category"),
        ],
        Issues = canDownload ? [new(AdoIssueLevel.Info, "Good to know.")] : [new(AdoIssueLevel.Blocking, "1 step needs an expected result.", "c1")],
    };

    private IRenderedComponent<AdoExportWizard> Open(bool canDownload = true, bool canWrite = true, bool dirty = false, AdoExportProfile? profile = null)
    {
        _api.Setup(x => x.ProfileAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((profile ?? new AdoExportProfile { AreaPath = "Library\\Loans" }, (string?)null));
        _api.Setup(x => x.HistoryAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync(([], (string?)null));
        _api.Setup(x => x.PreviewAsync(It.IsAny<AdoExportRequest>(), It.IsAny<CancellationToken>()))
            .Callback<AdoExportRequest, CancellationToken>((r, _) => _previews.Add(r))
            .ReturnsAsync((AdoExportRequest r, CancellationToken _) => (Preview(canDownload, r), (string?)null));
        _api.Setup(x => x.FileAsync(It.IsAny<AdoExportRequest>(), It.IsAny<CancellationToken>()))
            .Callback<AdoExportRequest, CancellationToken>((r, _) => _file = r)
            .ReturnsAsync((AdoExportRequest r, CancellationToken _) => (new AdoExportFile($"library-plan-azure-test-plans-r4.{(r.Profile.Format == AdoExportFormat.Xlsx ? "xlsx" : "csv")}", "x", "QUJD", 2, 1), (string?)null));
        _api.Setup(x => x.SaveProfileAsync("library", It.IsAny<AdoExportProfile>(), It.IsAny<CancellationToken>())).ReturnsAsync((string _, AdoExportProfile p, CancellationToken _) => (p, (string?)null));
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<AdoExportWizard>(p => p.Add(x => x.Draft, Draft()).Add(x => x.ProjectKey, "library").Add(x => x.CanWrite, canWrite).Add(x => x.Dirty, dirty));
        cut.WaitForAssertion(() => cut.Find("[data-testid=adx-counts]"));
        return cut;
    }

    [Fact]
    public void Excel_is_the_default_every_case_says_whether_it_is_in_the_file_and_the_saved_revision_is_requested()
    {
        var cut = Open();

        cut.Find("[data-testid=adx-format-xlsx]").HasAttribute("checked").Should().BeTrue();
        _previews.First().Should().Match<AdoExportRequest>(r => r.ProjectKey == "library" && r.DraftId == PlanId && r.PlanRevision == 4 && r.Profile.Format == AdoExportFormat.Xlsx
            && r.Mode == AdoExportMode.CreateNew && r.CaseIds.Count == 0);
        cut.FindAll("[data-testid=adx-case]").Select(c => (c.GetAttribute("data-case"), c.GetAttribute("data-state"))).Should().Equal(("c1", "ready"), ("c2", "excluded"));
        cut.Find("[data-case=c2] [data-testid=adx-case-why]").TextContent.Should().StartWith("Not approved yet");
        cut.Find("[data-testid=adx-ready]").TextContent.Should().Be("1 klare");
        cut.Find("[data-field='Area Path']").TextContent.Should().Contain("Bekreft i Azure DevOps", "an offline export never claims the path exists");
        cut.Find("[data-testid=adx-boundary]").TextContent.Should().Contain("Å laste ned er ikke å importere");
        cut.Find("[data-testid=adx-howto]").TextContent.Should().Contain("Import test cases from CSV/XLSX");
    }

    [Fact]
    public void A_blocking_problem_disables_the_download_and_links_to_the_case()
    {
        var cut = Open(canDownload: false);

        cut.Find("[data-testid=adx-download-xlsx]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=adx-download-csv]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=adx-issues-blocking]").TextContent.Should().Contain("Borrow: 1 step needs an expected result.");
        cut.Find("[data-testid=adx-case-open]").GetAttribute("href").Should().Be($"manual-testing/plan?draft={PlanId}&case=c1");
        cut.Find("[data-testid=adx-attention]").TextContent.Should().Be("1 må rettes");
    }

    [Fact]
    public void In_Technical_Testing_the_case_link_stays_in_Technical_Testing()
    {
        // 2026-12-08 (audit): the old Test Plan Suggestions address always redirected to Manual Testing.
        var cut = Open(canDownload: false);
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("technical-testing/plans?transfer=" + PlanId);
        cut.Render();
        cut.Find("[data-testid=adx-case-open]").GetAttribute("href").Should().Be($"{TechnicalTestingPresentation.PlanRoute}?draft={PlanId}&case=c1");
    }

    [Fact]
    public void Downloading_asks_the_server_for_the_file_in_the_chosen_format_and_hands_it_to_the_browser()
    {
        var cut = Open();
        var download = JSInterop.SetupVoid("downloadBase64File", _ => true); download.SetVoidResult();

        cut.Find("[data-testid=adx-download-csv]").Click();

        cut.WaitForAssertion(() => _file.Should().NotBeNull());
        _file!.Profile.Format.Should().Be(AdoExportFormat.Csv);
        cut.WaitForAssertion(() => cut.Find("[data-testid=adx-downloaded]").TextContent.Should().Contain("1 testtilfelle, 2 rader").And.Contain("Importer den i Azure DevOps").And.Contain("Ingenting er endret i Azure DevOps"));
        download.Invocations.Single().Arguments.Should().Equal("library-plan-azure-test-plans-r4.csv", "QUJD", "x");
    }

    [Fact]
    public void Destination_and_selection_changes_are_checked_again_and_choosing_an_unapproved_case_includes_it()
    {
        var cut = Open();
        cut.Find("[data-testid=adx-area]").Change("Library\\Returns");
        _previews.Last().Profile.AreaPath.Should().Be("Library\\Returns");

        cut.Find("[data-case=c2] [data-testid=adx-case-select]").Change(true);
        _previews.Last().Should().Match<AdoExportRequest>(r => r.IncludeNotApproved && r.CaseIds.OrderBy(x => x).SequenceEqual(new[] { "c1", "c2" }));
        cut.Find("[data-case=c1] [data-testid=adx-case-select]").Change(false);
        _previews.Last().CaseIds.Should().Equal("c2");
        cut.Find("[data-testid=adx-select-none]").Click();
        _previews.Last().CaseIds.Should().ContainSingle().Which.Should().NotBe("c1").And.NotBe("c2");
        // 2026-12-03 (CLS browser journey): the boxes show what the file will hold — after «Velg ingen» nothing is ticked, and ticking one sends it.
        cut.FindAll("[data-testid=adx-case-select]").Should().OnlyContain(b => !b.HasAttribute("checked"), "«Velg ingen» leaves nothing ticked");
        cut.Find("[data-case=c1] [data-testid=adx-case-select]").Change(true);
        _previews.Last().CaseIds.Should().Equal(["c1"]);
        cut.Find("[data-case=c1] [data-testid=adx-case-select]").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-case=c2] [data-testid=adx-case-select]").HasAttribute("checked").Should().BeFalse("an eligible case outside the explicit selection is not ticked");
    }

    [Fact]
    public void Update_mode_asks_for_azure_devops_ids_and_an_explicit_confirmation()
    {
        var cut = Open();
        cut.FindAll("[data-testid=adx-update]").Should().BeEmpty("creating new test cases is the default");

        cut.Find("[data-testid=adx-mode-update]").Change(true);
        cut.Find("[data-testid=adx-update]").TextContent.Should().Contain("erstatter ALLE steg").And.Contain("gjetter den aldri");
        cut.Find("[data-testid=adx-existing-id]").Change("4711");
        cut.Find("[data-testid=adx-confirm-ids]").Change(true);
        _previews.Last().Should().Match<AdoExportRequest>(r => r.Mode == AdoExportMode.UpdateExisting && r.ExistingIdsConfirmed && r.ExistingIds["c1"] == "4711");
    }

    [Fact]
    public void Field_defaults_belong_to_System_Settings_and_a_change_here_is_for_this_export_only()
    {
        var cut = Open(canWrite: true);
        cut.Find("[data-testid=adx-fields-summary]").TextContent.Should().Contain(@"Area Path: Library\Loans").And.Contain("Excel");
        cut.Find("[data-testid=adx-settings-link]").GetAttribute("href").Should().Be("admin/system-settings?section=azure-devops&tab=test-plans");
        cut.Find("[data-testid=adx-fields-edit]").HasAttribute("open").Should().BeFalse("the field editor is closed by default");
        cut.FindAll("[data-testid=adx-save-profile]").Should().BeEmpty("Manual Testing never saves the project's defaults");

        cut.Find("[data-testid=adx-state]").Change("Ready");
        _previews.Last().Profile.State.Should().Be("Ready", "the changed value is used for this export");
        cut.Find("[data-testid=adx-fields-summary]").TextContent.Should().Contain("Status: Ready").And.Contain("endret for denne eksporten");
        _api.Verify(x => x.SaveProfileAsync(It.IsAny<string>(), It.IsAny<AdoExportProfile>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Unsaved_plan_edits_are_flagged()
    {
        var readOnly = Open(canWrite: false, dirty: true);
        readOnly.Find("[data-testid=adx-dirty]").TextContent.Should().Contain("bruker den lagrede testplanen");
    }

    [Fact]
    public void The_check_is_compact_and_the_details_and_import_guide_are_closed()
    {
        var cut = Open();
        cut.Find("[data-testid=adx-can-download]").TextContent.Should().StartWith("Klar for eksport.");
        cut.Find("[data-testid=adx-check-details]").HasAttribute("open").Should().BeFalse();
        cut.Find("[data-testid=adx-check-details] [data-testid=adx-fields]").Should().NotBeNull("the field check is inside «Kontroller før overføring»");
        cut.Find("[data-testid=adx-check-details] summary").TextContent.Should().StartWith("Kontroller før overføring");
        cut.Find("[data-testid=adx-howto-details]").HasAttribute("open").Should().BeFalse();
        cut.Find("[data-testid=adx-howto-details] summary").TextContent.Should().Be("Vis importveiledning");
        cut.Find("[data-testid=adx-howto-details] [data-testid=adx-format-note]").Should().NotBeNull();
    }

    [Fact]
    public void A_click_right_after_editing_a_field_is_not_lost_while_the_export_is_checked_again()
    {
        var cut = Open();
        var pending = new TaskCompletionSource<(AdoExportPreview?, string?)>();
        _api.Setup(x => x.PreviewAsync(It.IsAny<AdoExportRequest>(), It.IsAny<CancellationToken>())).Returns(pending.Task);

        // In a browser the field's change fires on the click that leaves it: the re-check starts in the same moment as the click.
        cut.Find("[data-testid=adx-area]").Change("Library\\Returns");
        cut.Find("[data-testid=adx-download-xlsx]").HasAttribute("disabled").Should().BeFalse("a re-check never disables the download, so the click is not lost");
        cut.Find("[data-testid=adx-download-xlsx]").Click();
        _api.Verify(x => x.FileAsync(It.IsAny<AdoExportRequest>(), It.IsAny<CancellationToken>()), Times.Never, "the download waits for the running re-check");

        pending.SetResult((Preview(true, new AdoExportRequest { Profile = new AdoExportProfile { AreaPath = "Library\\Returns" } }), null));
        cut.WaitForAssertion(() => _api.Verify(x => x.FileAsync(It.Is<AdoExportRequest>(r => r.Profile.AreaPath == "Library\\Returns"), It.IsAny<CancellationToken>()), Times.Once));
    }

    [Fact]
    public void A_failed_check_shows_the_error_with_a_retry_and_labels_are_accessible()
    {
        _api.Setup(x => x.ProfileAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((new AdoExportProfile(), (string?)null));
        _api.Setup(x => x.HistoryAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync(([], (string?)null));
        _api.Setup(x => x.PreviewAsync(It.IsAny<AdoExportRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(((AdoExportPreview?)null, "The plan was saved again (revision 5)."));
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<AdoExportWizard>(p => p.Add(x => x.Draft, Draft()).Add(x => x.ProjectKey, "library"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=adx-error]").TextContent.Should().Contain("revision 5"));
        cut.Find("[data-testid=adx-retry]");
        cut.FindAll("fieldset.adx-step > legend").Select(l => l.TextContent.Trim()).Should().Equal("1 Velg testtilfeller", "2 Felter i Azure DevOps", "3 Kontroll", "4 Forhåndsvis og last ned");
        cut.FindAll("[data-testid=adx-configure] input:not([type=radio]):not([type=checkbox])").Should().OnlyContain(i => i.Closest("label") != null, "every field has a visible label");
    }

    [Fact]
    public void A_remembered_azure_devops_id_is_prefilled_and_marked_and_typing_a_new_one_replaces_it()
    {
        var cut = Open(profile: new AdoExportProfile { AreaPath = "Library", KnownTestCaseIds = new() { [$"{PlanId:N}/c1"] = "4711" } });

        cut.Find("[data-testid=adx-mode-update]").Change(true);
        cut.Find("[data-testid=adx-existing-id]").GetAttribute("value").Should().Be("4711", "the id confirmed in an earlier export is not asked for again");
        cut.Find("[data-testid=adx-existing-id-remembered]").TextContent.Should().Contain("Husket fra en tidligere eksport");
        cut.Find("[data-testid=adx-existing-id]").Change("4800");
        cut.FindAll("[data-testid=adx-existing-id-remembered]").Should().BeEmpty();
        _previews.Last().ExistingIds["c1"].Should().Be("4800");
    }

    [Fact]
    public void Source_references_are_on_by_default_and_can_be_left_out()
    {
        var cut = Open();
        cut.Find("[data-testid=adx-source-refs]").HasAttribute("checked").Should().BeTrue();
        _previews.First().Profile.IncludeSourceReferences.Should().BeTrue();
        cut.Find("[data-testid=adx-source-refs]").Change(false);
        _previews.Last().Profile.IncludeSourceReferences.Should().BeFalse();
    }

    [Fact]
    public void Export_settings_changed_but_not_saved_survive_a_reload_of_the_tab_and_saving_them_clears_that()
    {
        var key = TabDraftStore.ExportSettingsKey("library");
        JSInterop.Setup<string?>("sessionStorage.getItem", i => (string?)i.Arguments[0] == key)
            .SetResult(System.Text.Json.JsonSerializer.Serialize(new AdoExportProfile { AreaPath = @"Library\Manual", AssignedTo = "tester@example.org" }));
        var remembered = new AdoExportProfile { AreaPath = @"Library\Loans", KnownTestCaseIds = new() { [$"{PlanId:N}/c1"] = "4711" } };
        var cut = Open(profile: remembered);

        cut.Find("[data-testid=adx-area]").GetAttribute("value").Should().Be(@"Library\Manual", "the tab kept what the tester typed");
        cut.Find("[data-testid=adx-settings-unsaved]").TextContent.Should().Contain("tatt vare på fra før siden ble lastet på nytt").And.Contain("gjelder bare denne eksporten");
        cut.Find("[data-testid=adx-fields-edit]").HasAttribute("open").Should().BeTrue("values changed for this export are shown");
        _previews.Last().Profile.AreaPath.Should().Be(@"Library\Manual");
        _previews.Last().Profile.KnownTestCaseIds.Should().ContainKey($"{PlanId:N}/c1", "remembered Azure DevOps ids always come from the project");

        cut.Find("[data-testid=adx-assigned]").Change("lead@example.org");
        cut.WaitForAssertion(() => JSInterop.Invocations["sessionStorage.setItem"].Last().Arguments[1]!.ToString().Should().Contain("lead@example.org"));
        _api.Verify(x => x.SaveProfileAsync(It.IsAny<string>(), It.IsAny<AdoExportProfile>(), It.IsAny<CancellationToken>()), Times.Never, "the project's defaults change only in System Settings");
    }

    [Fact]
    public void Rarely_needed_export_options_are_collapsed_under_Advanced_and_update_mode_keeps_it_open()
    {
        var cut = Open();
        var advanced = cut.Find("[data-testid=adx-advanced]");
        advanced.HasAttribute("open").Should().BeFalse();
        advanced.QuerySelectorAll("[data-testid=adx-destination]").Should().ContainSingle();
        advanced.QuerySelectorAll("[data-testid=adx-mode-update]").Should().ContainSingle();
        cut.Find("[data-testid=adx-area]").Closest("[data-testid=adx-advanced]").Should().BeNull("Area Path stays in view");
        cut.Find("[data-testid=adx-mode-update]").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=adx-advanced]").HasAttribute("open").Should().BeTrue("the ids to confirm are never hidden"));
    }

    [Fact]
    public void Settings_equal_to_the_saved_ones_say_nothing_and_are_not_kept()
    {
        var cut = Open();
        cut.FindAll("[data-testid=adx-settings-unsaved]").Should().BeEmpty();
        cut.Find("[data-testid=adx-area]").Change(@"Library\Other");
        cut.WaitForAssertion(() => cut.Find("[data-testid=adx-settings-unsaved]").TextContent.Should().Contain("gjelder bare denne eksporten"));
        cut.Find("[data-testid=adx-area]").Change(@"Library\Loans");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=adx-settings-unsaved]").Should().BeEmpty());
        JSInterop.Invocations["sessionStorage.removeItem"].Should().NotBeEmpty("a value changed back is no longer kept");
    }

    [Fact]
    public void An_older_check_that_answers_last_never_replaces_the_newer_one()
    {
        // Seen in the browser 2026-11-25: two checks overlapped and the older answer (no Area Path) arrived last.
        var cut = Open();
        var answers = new Queue<TaskCompletionSource<(AdoExportPreview?, string?)>>();
        var requests = new List<AdoExportRequest>();
        _api.Setup(x => x.PreviewAsync(It.IsAny<AdoExportRequest>(), It.IsAny<CancellationToken>()))
            .Returns((AdoExportRequest r, CancellationToken _) => { requests.Add(r); var t = new TaskCompletionSource<(AdoExportPreview?, string?)>(); answers.Enqueue(t); return t.Task; });
        cut.Find("[data-testid=adx-area]").Change("");
        cut.Find("[data-testid=adx-area]").Change(@"Library\Newer");
        answers.Should().HaveCount(2);
        var (older, newer) = (answers.Dequeue(), answers.Dequeue());
        cut.InvokeAsync(() => newer.SetResult((Preview(true, requests[1]), null)));
        cut.InvokeAsync(() => older.SetResult((Preview(false, requests[0]), null)));
        cut.WaitForAssertion(() => cut.Find("[data-field='Area Path']").TextContent.Should().Contain(@"Library\Newer"));
        cut.FindAll("[data-testid=adx-issues-blocking]").Should().BeEmpty("the older answer is ignored");
        cut.Find("[data-testid=adx-download-xlsx]").HasAttribute("disabled").Should().BeFalse();
    }
}
