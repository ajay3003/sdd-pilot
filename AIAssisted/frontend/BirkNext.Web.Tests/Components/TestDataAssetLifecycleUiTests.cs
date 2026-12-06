using BirkNext.Integrations;
using BirkNext.PerformanceTests;
using BirkNext.TestData;
using BirkNext.Web.Components;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using R = BirkNext.PerformanceTests.PerformanceScenarioRuntime;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// Test Data asset lifecycle in the browser: protected defaults are editable but never deletable, Edit shows id/type/role/scope read-only and the
/// value only there, a value change of a used asset asks for confirmation, Delete is usage-aware (Replace references… or Delete and mark references
/// unresolved), Reset Test Data previews before it runs, and consumers show a deleted alias as missing. The values here are placeholders, not identifiers.
/// </summary>
public sealed class TestDataAssetLifecycleUiTests : BunitContext
{
    private const string ChildId = "altinn-local:child:skolenaervaer-child-default";
    private readonly Mock<ITestDataApiService> _api = new();
    private TestDataCatalogView _catalog;

    private static TestDataAssetSummary Child(int version = 0, bool modified = false) => new()
    {
        Id = ChildId, Alias = "skolenaervaer-child-default", Label = "Skolenærvær default child", Kind = TestDataKind.EntityReference, EntityType = "person",
        Capabilities = ["child", "person"], Approval = TestDataApproval.Approved, Status = TestDataAssetStatus.Approved, Source = "Approved local test data", SourceId = "altinn-local",
        Ownership = TestDataOwnership.ProtectedDefault, ValueEditable = true, ValueVersion = version, ValueModified = modified, DataType = TestDataDataType.SimpleValues,
    };

    private static TestDataAssetSummary Observed(string alias, int consumers = 0, TestDataApproval approval = TestDataApproval.Unapproved) => new()
    {
        Id = $"registered:{alias}", Alias = alias, Kind = TestDataKind.Scalar, Approval = approval, Status = approval == TestDataApproval.Approved ? TestDataAssetStatus.Approved : TestDataAssetStatus.NeedsReview,
        Source = "Registered assets", SourceId = "registered", Ownership = TestDataOwnership.Registered, Consumers = consumers, DataType = TestDataDataType.SimpleValues, Environment = "development",
    };

    private static readonly TestDataAssetUsage ScenarioUsage = new("observed-id-development", "Performance scenario", "def-1", "Baseline check", "Step 2 (Get user) · brukerId") { EnvironmentId = "dev" };

    public TestDataAssetLifecycleUiTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _catalog = new([Child(), Observed("observed-id-development", consumers: 1), Observed("observed-unused")], [], []);
        _api.Setup(a => a.CatalogAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (_catalog, (string?)null));
        _api.Setup(a => a.ConsumersAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new TestDataConsumerView([], [], new TestDataOverview(3, 0, 0, 0, 0, 0, 0, 0, 0)), (string?)null));
        _api.Setup(a => a.ReferencesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((IReadOnlyList<TestDataAssetUsage>?)[ScenarioUsage], (string?)null));
        Services.AddSingleton(_api.Object);
        var journeys = new Mock<IIntegrationJourneysApiService>();
        journeys.Setup(j => j.IntegrationTemplatesAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ActiveEventApiResult<IReadOnlyList<IntegrationTemplateView>>([], null));
        Services.AddSingleton(journeys.Object);
    }

    private IRenderedComponent<TestDataAssetDialog> Dialog(TestDataAssetSummary asset, TestDataAssetDialog.Mode mode, List<string?>? closed = null) =>
        Render<TestDataAssetDialog>(p => p.Add(x => x.Asset, asset).Add(x => x.Initial, mode).Add(x => x.Assets, _catalog.Assets)
            .Add(x => x.OnClose, (string? message) => closed?.Add(message)));

    [Fact]
    public void The_table_marks_protected_defaults_offers_edit_but_no_delete_and_shows_usage_counts()
    {
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("test-data?section=assets");
        var page = Render<TestDataPage>();
        page.WaitForAssertion(() => page.FindAll("[data-testid=td-asset]").Should().HaveCount(3));

        var child = page.Find("[data-testid=td-asset][data-alias=skolenaervaer-child-default]");
        child.QuerySelector("[data-testid=td-protected]")!.TextContent.Should().Be("Protected default");
        child.QuerySelector("[data-testid=td-edit]").Should().NotBeNull();
        child.QuerySelector("[data-testid=td-delete]").Should().BeNull("a protected default is never deletable");
        child.QuerySelector("[data-testid=td-not-deletable]")!.TextContent.Should().Contain("Protected").And.Contain("cannot be deleted", "the reason is text, not colour");
        child.QuerySelector("[data-testid=td-not-deletable] .visually-hidden").Should().BeNull("sighted keyboard users see the reason too, not only a tooltip");
        child.QuerySelector("[data-testid=td-not-deletable-why]")!.TextContent.Should().Contain("cannot be deleted");
        child.QuerySelector("[data-testid=td-used-count]")!.TextContent.Should().Be(TestDataPresentation.UsedBy(0));

        var used = page.Find("[data-testid=td-asset][data-alias=observed-id-development]");
        used.QuerySelector("[data-testid=td-used-count]")!.TextContent.Should().Be(TestDataPresentation.UsedBy(1));
        used.QuerySelector("[data-testid=td-view-usages]").Should().NotBeNull();
        used.QuerySelector("[data-testid=td-delete]")!.ClassList.Should().Contain("is-danger", "Delete is the danger item of the row's «…» menu");
        used.QuerySelector("[data-testid=td-delete]")!.GetAttribute("role").Should().Be("menuitem");
        page.Markup.Should().NotContain("SYNTHETIC", "no value is ever rendered in the table");
    }

    /// <summary>The backend's built-in set list: one set whose second item is missing while <paramref name="missing"/>.</summary>
    private static TestDataBuiltInDefaults BuiltIns(bool missing) => new(missing,
    [
        new("kode67", "Kode 6/7 (M01 – Gradert tilgang)", "authored",
        [
            new("kode67-barn", "Kode 6/7 – syntetiske barn", true, false),
            new("kode67-not-in-catalog", null, !missing, false),
        ]),
    ]);

    [Fact]
    public void Missing_built_in_defaults_show_a_neutral_notice_and_restore_names_them_by_label()
    {
        var removed = true;
        _api.Setup(a => a.BuiltInDefaultsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => BuiltIns(removed));
        _api.Setup(a => a.RestoreBuiltInDefaultsAsync(null, It.IsAny<CancellationToken>()))
            .Callback(() => removed = false)
            .ReturnsAsync(((IReadOnlyList<string>?)["skolenaervaer-child-default", "kode67-not-in-catalog"], (string?)null));
        var page = Render<TestDataPage>();

        var notice = page.WaitForElement("[data-testid=td-builtins-removed]").TextContent;
        notice.Should().Contain("Some built-in Test Data is missing (deleted or reset): 1 item in Kode 6/7 (M01 – Gradert tilgang)").And.Contain("restore it or add your own");
        notice.Should().NotContain("Reset everything", "the notice also shows after a tester deleted one item or after Reset Test Data only");
        page.Find("[data-testid=td-builtins-restore]").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=td-builtins-removed]").Should().BeEmpty());
        page.Find("[data-testid=td-builtins-message]").TextContent.Should().Be("Restored: Skolenærvær default child, kode67-not-in-catalog.",
            "labels from the reloaded catalog, the alias only when an item has no label");
        _api.Verify(a => a.RestoreBuiltInDefaultsAsync(null, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public void Deleting_a_built_in_item_shows_the_restore_notice_without_a_page_reload()
    {
        var removed = false;
        _api.Setup(a => a.BuiltInDefaultsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => BuiltIns(removed));
        _api.Setup(a => a.DeleteAsync("registered:observed-unused", false, It.IsAny<CancellationToken>()))
            .Callback(() => removed = true)
            .ReturnsAsync((new TestDataDeleteResult("registered:observed-unused", "observed-unused", true, "Deleted observed-unused.", []), (string?)null));
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("test-data?section=assets");
        var page = Render<TestDataPage>();
        page.WaitForAssertion(() => page.Find("[data-testid=td-page]").GetAttribute("aria-busy").Should().Be("false"));
        page.FindAll("[data-testid=td-builtins-removed]").Should().BeEmpty();

        page.Find("[data-testid=td-asset][data-alias=observed-unused] [data-testid=td-delete]").Click();
        page.WaitForElement("[data-testid=tda-delete]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=td-builtins-removed]").TextContent.Should().Contain("Some built-in Test Data is missing"));
        _api.Verify(a => a.RestoreBuiltInDefaultsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never(), "nothing is restored by itself");
    }

    [Fact]
    public void Reset_Test_Data_says_built_in_data_is_removed_and_how_to_bring_it_back()
    {
        var cut = Render<TestDataResetPanel>();
        var text = cut.Find("[data-testid=tdreset]").TextContent;
        text.Should().Contain("including the built-in Kode 6/7 data").And.Contain("Restore built-in defaults");
        cut.Find("#tdreset-heading").TextContent.Should().Be("Reset Test Data");
        cut.FindAll("[data-testid=tdr]").Should().BeEmpty("the reset panel no longer shares ids with the readiness component");
    }

    [Fact]
    public void Readiness_without_an_Altinn_test_says_so_in_plain_words()
    {
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("test-data?section=messages");
        var page = Render<TestDataPage>();
        page.WaitForAssertion(() => page.Find("[data-testid=td-tester-readiness-none]").TextContent
            .Should().Be("No Altinn test is set up for this environment, so there is nothing to check here."));
        page.Markup.Should().NotContain("test pack declares", "no developer vocabulary in the empty readiness state");
    }

    [Fact]
    public void Without_a_removal_there_is_no_restore_notice()
    {
        var page = Render<TestDataPage>();
        page.WaitForAssertion(() => page.Find("[data-testid=td-page]").GetAttribute("aria-busy").Should().Be("false"));
        page.FindAll("[data-testid=td-builtins-removed]").Should().BeEmpty();
    }

    [Fact]
    public void Protected_default_modified_is_a_neutral_marker()
    {
        _catalog = new([Child(version: 1, modified: true)], [], []);
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("test-data?section=assets");
        var page = Render<TestDataPage>();
        page.WaitForAssertion(() => page.Find("[data-testid=td-protected]").TextContent.Should().Be("Protected default · Modified"));
        page.Find("[data-testid=td-protected]").ClassList.Should().Contain("td-pill-neutral");
    }

    [Fact]
    public void Edit_shows_id_type_role_scope_read_only_and_saves_a_changed_value_after_the_impact_confirmation()
    {
        var childUsage = new TestDataAssetUsage("skolenaervaer-child-default", "Performance scenario", "def-2", "Child lookup", "Step 1 · childId");
        _api.Setup(a => a.EditViewAsync(ChildId, It.IsAny<CancellationToken>())).ReturnsAsync((new TestDataEditView
        {
            Asset = Child(), Role = "Child", Value = "SYNTHETIC-OLD", ValueEditable = true, LabelEditable = true, CanRestoreDefault = true, Usages = [childUsage],
        }, (string?)null));
        _api.Setup(a => a.EditAsync(ChildId, It.IsAny<TestDataEditRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestDataEditResult(true, "Test Data asset updated.", true, Child(1, true), [childUsage]), (string?)null));
        var closed = new List<string?>();
        var cut = Dialog(Child(), TestDataAssetDialog.Mode.Edit, closed);

        cut.WaitForAssertion(() => cut.Find("[data-testid=tda-id]").TextContent.Should().Be(ChildId));
        cut.Find("[data-testid=tda-role]").TextContent.Should().Be("Child");
        cut.Find("[data-testid=tda-scope]").TextContent.Should().Be("Shared");
        cut.Find("[data-testid=tda-type]").TextContent.Should().Be("Simple values / parameters");
        cut.Find("[data-testid=tda-usage-summary]").TextContent.Should().Be("Used by 1");
        cut.FindAll("[data-testid=tda-id] input").Should().BeEmpty("the canonical id is read-only");
        cut.Find("label[for$='-value']").TextContent.Should().Contain("child identifier", "the value field is labelled with its role");

        cut.Find("[data-testid=tda-value]").Change("SYNTHETIC-NEW");
        cut.Find("[data-testid=tda-save]").Click();

        cut.Find("[data-testid=tda-impact]").TextContent.Should().Contain("Update Test Data asset?").And.Contain("Child lookup").And.Contain("affects future uses");
        _api.Verify(a => a.EditAsync(It.IsAny<string>(), It.IsAny<TestDataEditRequest>(), It.IsAny<CancellationToken>()), Times.Never, "nothing is saved before the confirmation");

        cut.Find("[data-testid=tda-save-confirm]").Click();

        cut.WaitForAssertion(() => closed.Should().ContainSingle().Which.Should().StartWith("Test Data asset updated."));
        _api.Verify(a => a.EditAsync(ChildId, It.Is<TestDataEditRequest>(r => r.Value == "SYNTHETIC-NEW"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void A_payload_edit_never_offers_an_in_place_value_change()
    {
        var fixture = new TestDataAssetSummary { Id = "schema-studio:report", Alias = "report", Kind = TestDataKind.Structured, MediaType = "application/xml", Ownership = TestDataOwnership.Generated };
        _api.Setup(a => a.EditViewAsync(fixture.Id, It.IsAny<CancellationToken>())).ReturnsAsync((new TestDataEditView
        {
            Asset = fixture, ValueNote = "An XML/JSON payload is never changed in place. Regenerate it as a new draft from Test Data → Create XML fixture; the approved version stays unchanged.",
        }, (string?)null));
        var cut = Dialog(fixture, TestDataAssetDialog.Mode.Edit);
        cut.WaitForAssertion(() => cut.Find("[data-testid=tda-value-note]").TextContent.Should().Contain("new draft"));
        cut.FindAll("[data-testid=tda-value]").Should().BeEmpty();
        cut.FindAll("[data-testid=tda-save]").Should().BeEmpty();
    }

    [Fact]
    public void Deleting_an_unused_asset_asks_a_simple_confirmation()
    {
        _api.Setup(a => a.DeleteAsync("registered:observed-unused", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestDataDeleteResult("registered:observed-unused", "observed-unused", true, "Deleted observed-unused.", []), (string?)null));
        var closed = new List<string?>();
        var cut = Dialog(Observed("observed-unused"), TestDataAssetDialog.Mode.Delete, closed);

        cut.WaitForAssertion(() => cut.Find("[data-testid=tda-delete-simple]").TextContent.Should().Contain("cannot be undone"));
        cut.Find("[data-testid=tda]").GetAttribute("role").Should().Be("alertdialog");
        cut.Find("[data-testid=tda-delete]").Click();

        cut.WaitForAssertion(() => closed.Should().Equal("Deleted observed-unused."));
    }

    [Fact]
    public void Deleting_a_used_asset_lists_its_usages_and_offers_replace_or_delete_and_mark_unresolved()
    {
        var cut = Dialog(Observed("observed-id-development", 1), TestDataAssetDialog.Mode.Delete);

        cut.WaitForAssertion(() => cut.Find("[data-testid=tda-usage]").TextContent.Should().Contain("Performance scenario").And.Contain("Baseline check").And.Contain("Step 2 (Get user) · brukerId"));
        cut.Find("[data-testid=tda-usage] a").GetAttribute("href").Should().Be("performance-test-review?definition=def-1");
        cut.Find("[data-testid=tda-delete-warning]").TextContent.Should().Contain("leave these references unresolved");
        cut.FindAll("[data-testid=tda-delete]").Should().BeEmpty("an in-use asset has no plain Delete");
        cut.Find("[data-testid=tda-replace]").TextContent.Should().Be("Replace references…");
        cut.Find("[data-testid=tda-delete-unresolved]").TextContent.Should().Be("Delete and mark references unresolved");
        _api.Verify(a => a.DeleteAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Replace_references_lists_only_backend_compatible_assets_then_replaces_and_deletes_the_original()
    {
        var approved = Observed("approved-user-01", approval: TestDataApproval.Approved);
        _api.Setup(a => a.ReplacementsAsync("registered:observed-id-development", It.IsAny<CancellationToken>())).ReturnsAsync(((IReadOnlyList<TestDataAssetSummary>?)[approved], (string?)null));
        _api.Setup(a => a.ReplaceAsync("registered:observed-id-development", approved.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestDataReplaceResult(true, "1 reference now uses approved-user-01.", 1, []), (string?)null));
        _api.Setup(a => a.DeleteAsync("registered:observed-id-development", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestDataDeleteResult("registered:observed-id-development", "observed-id-development", true, "Deleted.", []), (string?)null));
        var closed = new List<string?>();
        var cut = Dialog(Observed("observed-id-development", 1), TestDataAssetDialog.Mode.Delete, closed);
        cut.WaitForAssertion(() => cut.Find("[data-testid=tda-replace]"));

        cut.Find("[data-testid=tda-replace]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=tda-replacement]").Should().ContainSingle());
        cut.Find("[data-testid=tda-affected]").TextContent.Should().Be("1 affected reference");
        cut.Find("[data-testid=tda-replace-delete]").HasAttribute("disabled").Should().BeTrue("nothing is chosen for the tester");
        cut.Find("[data-testid=tda-replacement]").Change(true);
        cut.Find("[data-testid=tda-replace-delete]").Click();

        cut.WaitForAssertion(() => closed.Should().ContainSingle().Which.Should().Contain("approved-user-01").And.Contain("observed-id-development was deleted"));
        _api.Verify(a => a.DeleteAsync("registered:observed-id-development", false, It.IsAny<CancellationToken>()), Times.Once, "the original is deleted only after the references moved");
    }

    [Fact]
    public void Reset_Test_Data_previews_before_running_and_summarises_actual_counts()
    {
        _api.Setup(a => a.ResetPreviewAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new TestDataResetPreview
        {
            ProtectedDefaults = ["skolenaervaer-child-default", "skolenaervaer-reporter-default"], AssetsToRemove = ["observed-bruker-id-development", "observed-id-development"],
            AffectedReferences = [ScenarioUsage],
        }, (string?)null));
        _api.Setup(a => a.ResetAsync(0, It.IsAny<CancellationToken>())).ReturnsAsync((new TestDataResetResult(
            new TestDataResetSummary { ProtectedDefaultsPreserved = 2, AssetsRemoved = 2, ReferencesRequiringRemapping = 1 }, [ScenarioUsage with { Unresolved = true }]), (string?)null));
        var cut = Render<TestDataResetPanel>();

        cut.Find("[data-testid=tdreset-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=tdreset-will-preserve]").TextContent.Should().Contain("2 protected assets").And.Contain("current values"));
        cut.Find("[data-testid=tdreset-will-remove]").TextContent.Should().Contain("2 assets").And.Contain("0 XML fixtures");
        cut.Find("[data-testid=tdreset-will-affect]").TextContent.Should().Contain("1 consumer reference");
        _api.Verify(a => a.ResetAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never, "the preview never resets");

        cut.Find("[data-testid=tdreset-confirm]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=tdreset-summary]").TextContent.Should().Contain("Test Data reset complete"));
        cut.Find("[data-testid=tdreset-preserved]").TextContent.Should().Be("2 protected assets preserved (2 protected defaults, 0 protected fixtures)");
        cut.Find("[data-testid=tdreset-removed]").TextContent.Should().Be("2 Test Data assets removed");
        cut.Find("[data-testid=tdreset-remap]").TextContent.Should().Be("1 consumer reference requires remapping");
    }

    [Fact]
    public void A_scenario_mapping_to_a_deleted_alias_is_a_missing_reference_never_a_fallback()
    {
        var definition = new PerformanceTestDefinition
        {
            Scenario = new PerformanceScenario
            {
                Steps = [new HttpPerformanceStep { RelativePath = "/api/users/{brukerId}", DataMappings = [new ScenarioDataMapping("brukerId", ["observed-id-development"], TestDataDataType.SimpleValues, "path")] }],
            },
        };

        R.Rows(definition.Scenario, 0).Single().Problem.Should().BeNull("without the catalog, the mapping is not judged");
        R.Rows(definition.Scenario, 0, new HashSet<string>(["approved-user-01"])).Single().Problem.Should().Be("Test Data reference missing: observed-id-development no longer exists — remap this value");
        R.Readiness(definition, 0, new HashSet<string>(["approved-user-01"])).Status.Should().NotBe(StepStatus.Ready);
    }

    [Fact]
    public void A_fixture_built_from_an_earlier_value_is_reported_as_mapped_test_data_changed()
    {
        var fixture = new TestDataAssetSummary
        {
            Alias = "report", Ownership = TestDataOwnership.Generated,
            Provenance = [new(TestDataValueVersions.Label, "skolenaervaer-child-default@v0")],
        };
        TestDataValueVersions.Changed(fixture, [Child(version: 0)]).Should().BeEmpty();
        TestDataValueVersions.Changed(fixture, [Child(version: 1)]).Should().Equal([("skolenaervaer-child-default", false)]);
        TestDataValueVersions.Changed(fixture, []).Should().Equal([("skolenaervaer-child-default", true)]);
        TestDataValueVersions.Format([Child(version: 2), Observed("a")]).Should().Be("a@v0; skolenaervaer-child-default@v2");
    }

    [Fact]
    public void The_canonical_valid_report_is_a_protected_fixture_without_delete_and_reset_keeps_it_in_the_workspace()
    {
        var report = new TestDataAssetSummary { Id = "schema-studio:skolenaervaer-valid-report", Alias = "skolenaervaer-valid-report", Kind = TestDataKind.Structured,
            MediaType = "application/xml", Ownership = TestDataOwnership.Generated, Approval = TestDataApproval.Approved,
            ProtectionKind = TestDataProtectionKinds.CanonicalFixture, ProtectionReason = "Required baseline data for Skolenærvær." };
        var userXml = report with { Id = "schema-studio:my-valid-report", Alias = "my-valid-report", ProtectionKind = null, ProtectionReason = null };

        report.ProtectionLabel.Should().Be("Protected fixture");
        report.Deletable.Should().BeFalse();
        report.WhyNotDeletable.Should().StartWith("This Test Data asset is protected and cannot be deleted");
        userXml.IsProtected.Should().BeFalse("approved is not protected");
        userXml.Deletable.Should().BeTrue();
        TestDataAssetWorkspace.ResettableFixtures([report, userXml]).Select(a => a.Alias).Should().Equal("my-valid-report");

        var dialog = Dialog(report, TestDataAssetDialog.Mode.Usages);
        dialog.Find("[data-testid=tda-protected]").TextContent.Should().Be("Protected fixture");
        dialog.Find("[data-testid=tda-protection]").TextContent.Should().Contain("Canonical Test Pack fixture").And.Contain("Required baseline data for Skolenærvær");
    }

    [Fact]
    public void View_usages_names_the_connected_system_requirement_environment_and_status_in_text()
    {
        _api.Setup(a => a.ReferencesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((IReadOnlyList<TestDataAssetUsage>?)
        [
            new("observed-id-development", "Connected system", "env:altinn", "Altinn — buf/skolenaervaer", "Valid report payload")
                { AssetId = "registered:observed-id-development", EnvironmentId = "env", EnvironmentName = "Test (TT02)" },
        ], (string?)null));
        var cut = Dialog(Observed("observed-id-development", 1), TestDataAssetDialog.Mode.Usages);
        cut.WaitForAssertion(() => cut.Find("[data-testid=tda-usage-consumer]").TextContent.Should().Be("Altinn — buf/skolenaervaer"));
        cut.Find("[data-testid=tda-usage]").GetAttribute("data-consumer").Should().Be("Connected system");
        cut.Find("[data-testid=tda-usage-requirement]").TextContent.Should().Be("Requirement: Valid report payload");
        cut.Find("[data-testid=tda-usage-environment]").TextContent.Should().Be("Environment: Test (TT02)");
        cut.Find("[data-testid=tda-usage-status]").TextContent.Should().Be("Resolved");
    }
}
