using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// System Settings → Test Planning → Scenario classification (2026-12-04): the tab shows the project's rules (default rules seeded for its
/// application), the before/after figures, what needs attention (new and deleted modules, rules matching nothing), one click per specification,
/// rules a person adds, changes, restores or removes, «Restore default rules», and a source-based project (no specifications) differently.
/// Every change is a draft until «Save».
/// </summary>
public sealed class ScenarioClassificationSettingsCardTests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private SaveScenarioClassificationRequest? _saved;

    private static readonly (string Path, string Module)[] Docs =
    [
        ("SkoleService/specs/001-skoleservice/spec.md", "SkoleService"),
        ("HendelseAdapter/specs/001-birk-hendelse-adapter/spec.md", "HendelseAdapter"),
        ("SkoleService2/specs/001-new/spec.md", "SkoleService2"),
    ];

    private static readonly ScenarioClassificationRule Adapters = new()
        { Id = "m2lb-adapters", Pattern = "*Adapter/specs/*", Kind = ScenarioTestKind.Technical, Origin = ClassificationRuleOrigin.Seeded, Note = "Adapters" };
    private static readonly ScenarioClassificationRule Proxy = new()
        { Id = "m2lb-proxy", Pattern = "Proxy/specs/*", Kind = ScenarioTestKind.Technical, Origin = ClassificationRuleOrigin.Seeded };

    private static ScenarioClassificationSettings Settings(bool documents = true) => new()
    {
        ProjectKey = "library", Enabled = true, Seed = documents ? "m2lb" : null, SeedRules = [Adapters, Proxy], Rules = [Adapters, Proxy],
        KnownModules = ["SkoleService", "HendelseAdapter", "Proxy"],
    };

    /// <summary>A preview computed from the draft the tab sends (the same matching the server uses).</summary>
    private static ScenarioClassificationPreview Preview(ScenarioClassificationSettings draft, bool documents = true) => new()
    {
        Available = true, HasDocuments = documents, Total = 30,
        Manual = draft.Enabled ? 20 - draft.Rules.Count : 25, Technical = draft.Enabled ? 10 + draft.Rules.Count : 5, SavedManual = 18, SavedTechnical = 12,
        Documents = [.. Docs.Select(d =>
        {
            var rule = ScenarioClassification.RuleFor(d.Path, null, draft);
            return new ScenarioClassificationDocument(d.Path, d.Module, 10, rule?.Kind == ScenarioTestKind.Technical ? 0 : 10, rule?.Kind == ScenarioTestKind.Technical ? 10 : 0, 0,
                rule?.Id, rule is null ? null : ScenarioClassification.RuleReason(rule), 0);
        })],
        RuleMatches = draft.Rules.ToDictionary(r => r.Id, r => Docs.Count(d => ScenarioClassification.Matches(r.Pattern, d.Path))),
        Modules = [.. Docs.Select(d => d.Module)],
        MissingModules = [.. draft.Modules.Where(m => Docs.All(d => d.Module != m))],
    };

    private IRenderedComponent<ScenarioClassificationSettingsCard> Render(ScenarioClassificationSettings? settings = null, bool documents = true)
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(a => a.ClassificationAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((settings ?? Settings(documents), (string?)null));
        _api.Setup(a => a.ClassificationPreviewAsync(It.IsAny<ScenarioClassificationPreviewRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ScenarioClassificationPreviewRequest r, CancellationToken _) => (Preview(r.Settings!, documents), (string?)null));
        _api.Setup(a => a.SaveClassificationAsync(It.IsAny<SaveScenarioClassificationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SaveScenarioClassificationRequest r, CancellationToken _) =>
            {
                _saved = r;
                var result = r.ResetToSeed ? Settings(documents) : r.Settings! with { History = [new(DateTimeOffset.UtcNow, "tester", "lagret")] };
                return (result, (string?)null);
            });
        Services.AddSingleton(_api.Object);
        var cut = Render<ScenarioClassificationSettingsCard>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-figures]"));
        return cut;
    }

    private static IEnumerable<string?> RuleIds(IRenderedComponent<ScenarioClassificationSettingsCard> cut) =>
        cut.FindAll("[data-testid=scc-rule]").Select(r => r.GetAttribute("data-rule"));

    [Fact]
    public void Shows_the_project_its_default_rules_the_switch_and_the_before_after_figures()
    {
        var cut = Render();
        cut.Find("[data-testid=scc-project]").TextContent.Should().Contain("Library");
        cut.Find("[data-testid=scc-seed]").TextContent.Should().Be("Default rules for M2LB");
        cut.Find("[data-testid=scc-enabled]").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=scc-figure-manual]").GetAttribute("data-value").Should().Be("18");
        cut.Find("[data-testid=scc-figure-manual]").TextContent.Should().Contain("as saved");
        RuleIds(cut).Should().Equal("m2lb-adapters", "m2lb-proxy");
        cut.FindAll("[data-testid=scc-rule]").Should().OnlyContain(r => r.GetAttribute("data-origin") == "Default");
        cut.FindAll("[data-testid=scc-dirty]").Should().BeEmpty();
        cut.Find("[data-testid=scc-save]").HasAttribute("disabled").Should().BeTrue("nothing changed");
    }

    [Fact]
    public void Switching_the_rules_off_is_a_draft_until_Save_which_also_marks_the_current_modules_known()
    {
        var cut = Render();
        cut.Find("[data-testid=scc-enabled]").Change(false);
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-dirty]"));
        cut.Find("[data-testid=scc-off-note]").TextContent.Should().Contain("as before");
        _saved.Should().BeNull();

        cut.Find("[data-testid=scc-save]").Click();
        cut.WaitForAssertion(() => _saved.Should().NotBeNull());
        _saved!.Settings!.Enabled.Should().BeFalse();
        _saved.Settings.KnownModules.Should().Equal("SkoleService", "HendelseAdapter", "SkoleService2");
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-notice]").TextContent.Should().StartWith("Saved."));
    }

    [Fact]
    public void One_click_per_specification_adds_or_removes_a_rule_for_the_whole_document()
    {
        var cut = Render();
        var skole = cut.FindAll("[data-testid=scc-document]").Single(d => d.GetAttribute("data-path")!.StartsWith("SkoleService/"));
        skole.QuerySelector("[data-testid=scc-document-rule]")!.TextContent.Should().Contain("No rule");
        skole.QuerySelectorAll("[data-testid=scc-document-kind]").Single(b => b.GetAttribute("data-kind") == "Technical").Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-rule]").Should().HaveCount(3));
        var added = cut.FindAll("[data-testid=scc-rule]").Last();
        added.GetAttribute("data-origin").Should().Be("Yours");
        added.TextContent.Should().Contain("SkoleService/specs/001-skoleservice");

        cut.FindAll("[data-testid=scc-document]").Single(d => d.GetAttribute("data-path")!.StartsWith("SkoleService/"))
            .QuerySelectorAll("[data-testid=scc-document-kind]").Single(b => b.GetAttribute("data-kind") == "Auto").Click();
        cut.WaitForAssertion(() => RuleIds(cut).Should().Equal("m2lb-adapters", "m2lb-proxy"));
    }

    [Fact]
    public void A_changed_default_rule_can_be_restored_and_a_removed_one_brought_back()
    {
        var cut = Render();
        var adapters = cut.FindAll("[data-testid=scc-rule]").Single(r => r.GetAttribute("data-rule") == "m2lb-adapters");
        adapters.QuerySelector("[data-testid=scc-rule-kind]")!.Change(nameof(ScenarioTestKind.Manual));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-rule]").Single(r => r.GetAttribute("data-rule") == "m2lb-adapters").GetAttribute("data-origin").Should().Be("Changed"));
        cut.FindAll("[data-testid=scc-rule]").Single(r => r.GetAttribute("data-rule") == "m2lb-adapters").QuerySelector("[data-testid=scc-rule-restore]")!.Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-rule]").Single(r => r.GetAttribute("data-rule") == "m2lb-adapters").GetAttribute("data-origin").Should().Be("Default"));

        cut.FindAll("[data-testid=scc-rule]").Single(r => r.GetAttribute("data-rule") == "m2lb-proxy").QuerySelector("[data-testid=scc-rule-remove]")!.Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-removed-default]").GetAttribute("data-rule").Should().Be("m2lb-proxy"));
        cut.Find("[data-testid=scc-removed-default-restore]").Click();
        cut.WaitForAssertion(() => RuleIds(cut).Should().Contain("m2lb-proxy"));
        cut.FindAll("[data-testid=scc-removed-defaults]").Should().BeEmpty();
    }

    [Fact]
    public void Restore_default_rules_asks_first_then_resets_to_the_seed()
    {
        var cut = Render(Settings() with { Rules = [], TechnicalWords = ["Entra"] });
        cut.Find("[data-testid=scc-reset]").Click();
        cut.Find("[data-testid=scc-reset-confirm]").TextContent.Should().Contain("change log is kept");
        _saved.Should().BeNull("nothing happens before the confirmation");
        cut.Find("[data-testid=scc-reset-yes]").Click();
        cut.WaitForAssertion(() => _saved.Should().NotBeNull());
        _saved!.ResetToSeed.Should().BeTrue();
        cut.WaitForAssertion(() => RuleIds(cut).Should().Equal("m2lb-adapters", "m2lb-proxy"));
        cut.Find("[data-testid=scc-notice]").TextContent.Should().Contain("default rules are restored");
    }

    [Fact]
    public void New_and_deleted_modules_and_rules_matching_nothing_need_attention()
    {
        var cut = Render();
        var attention = cut.Find("[data-testid=scc-attention]");
        attention.QuerySelector("[data-testid=scc-new-module]")!.GetAttribute("data-module").Should().Be("SkoleService2");
        attention.QuerySelector("[data-testid=scc-new-module]")!.ClassList.Should().Contain("is-warn", "no rule covers the new module");
        attention.QuerySelector("[data-testid=scc-deleted-module]")!.GetAttribute("data-module").Should().Be("Proxy");
        attention.QuerySelector("[data-testid=scc-dead-rules]")!.TextContent.Should().Contain("1 rule match no specification");
        cut.FindAll("[data-testid=scc-rule]").Single(r => r.GetAttribute("data-rule") == "m2lb-proxy").QuerySelector("[data-testid=scc-rule-dead]").Should().NotBeNull();

        cut.Find("[data-testid=scc-new-module-technical]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-rule]").Last().TextContent.Should().Contain("SkoleService2/**"));
        cut.Find("[data-testid=scc-deleted-module-remove]").Click();
        cut.WaitForAssertion(() => RuleIds(cut).Should().NotContain("m2lb-proxy"));
        cut.FindAll("[data-testid=scc-deleted-module]").Should().BeEmpty();
    }

    [Fact]
    public void A_rule_is_added_by_choosing_module_specification_and_story()
    {
        var cut = Render();
        cut.Find("[data-testid=scc-add-open]").Click();
        cut.Find("[data-testid=scc-add-save]").HasAttribute("disabled").Should().BeTrue("nothing chosen yet");
        cut.Find("[data-testid=scc-add-module]").Change("SkoleService");
        cut.Find("[data-testid=scc-add-document]").Change("SkoleService/specs/001-skoleservice/spec.md");
        cut.Find("[data-testid=scc-add-story]").Input("us7");
        cut.Find("[data-testid=scc-add-note]").Input("Master data from the adapter");
        cut.Find("[data-testid=scc-add-preview]").TextContent.Should().Be("Rule: SkoleService/specs/001-skoleservice US7 → technical");
        cut.Find("[data-testid=scc-add-save]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-rule]").Should().HaveCount(3));
        cut.FindAll("[data-testid=scc-rule]").Last().TextContent.Should().Contain("US7").And.Contain("Master data from the adapter");
    }

    [Fact]
    public void A_project_without_specifications_is_source_based_with_folder_rules_and_the_source_types_open()
    {
        var cut = Render(documents: false);
        cut.Find("[data-testid=scc-source-project]").TextContent.Should().Contain("no specifications");
        cut.Find("[data-testid=scc-documents]").TextContent.Should().Contain("Modules and source folders");
        cut.Find("[data-testid=scc-advanced]").HasAttribute("open").Should().BeTrue("the source types decide most in such a project");
        cut.FindAll("[data-testid=scc-document]").First().QuerySelectorAll("[data-testid=scc-document-kind]").Single(b => b.GetAttribute("data-kind") == "Technical").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-rule]").Last().TextContent.Should().Contain("all sources"));
    }

    [Fact]
    public void Try_a_title_shows_the_kind_and_why_with_the_project_words()
    {
        var cut = Render(Settings() with { TechnicalWords = ["Entra"], IgnoredWords = ["user"] });
        cut.Find("[data-testid=scc-try-input]").Input("Rename identifiers to English");
        cut.Find("[data-testid=scc-try-result]").GetAttribute("data-kind").Should().Be("Technical");
        cut.Find("[data-testid=scc-try-input]").Input("User activated when assigned in Entra");
        cut.Find("[data-testid=scc-try-result]").TextContent.Should().Contain("Entra");
        cut.Find("[data-testid=scc-try-input]").Input("The caseworker sees the report");
        cut.Find("[data-testid=scc-try-result]").GetAttribute("data-kind").Should().Be("Manual");
    }

    [Fact]
    public void Words_and_source_types_are_edited_in_the_advanced_section()
    {
        var cut = Render();
        cut.Find("[data-testid=scc-words-technical] [data-testid=scc-word-input]").Input("wire");
        cut.Find("[data-testid=scc-words-technical] [data-testid=scc-word-input]").KeyDown("Enter");
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-words-technical] [data-testid=scc-word]").TextContent.Should().StartWith("wire"));
        cut.FindAll("[data-testid=scc-source-type]").Single(s => s.GetAttribute("data-type") == ClassificationSourceTypes.ApiOperation).Change(nameof(ScenarioTestKind.Manual));
        cut.Find("[data-testid=scc-unclear-technical]").Click();
        cut.Find("[data-testid=scc-save]").Click();
        cut.WaitForAssertion(() => _saved.Should().NotBeNull());
        _saved!.Settings!.TechnicalWords.Should().Equal("wire");
        _saved.Settings.SourceTypes.Should().ContainKey(ClassificationSourceTypes.ApiOperation).WhoseValue.Should().Be(ScenarioTestKind.Manual);
        _saved.Settings.UnclearText.Should().Be(ScenarioTestKind.Technical);
    }

    [Fact]
    public void Without_a_project_or_without_the_setting_the_tab_says_so()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(a => a.ClassificationAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync(((ScenarioClassificationSettings?)null, (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<ScenarioClassificationSettingsCard>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-loading]").TextContent.Should().Contain("not available"));
    }

    /// <summary>2026-12-06 (System Settings leftovers): a failed read was shown as «not available in this installation»; now it is a plain error
    /// with Retry that reads only this card again. The figures have their own Retry.</summary>
    [Fact]
    public void A_failed_read_is_an_error_with_Retry_not_not_available()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.SetupSequence(a => a.ClassificationAsync("library", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((ScenarioClassificationSettings?)null, "HTTP 500"))
            .ReturnsAsync((Settings(), (string?)null));
        _api.Setup(a => a.ClassificationPreviewAsync(It.IsAny<ScenarioClassificationPreviewRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ScenarioClassificationPreviewRequest r, CancellationToken _) => (Preview(r.Settings!), (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<ScenarioClassificationSettingsCard>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-load-error]").TextContent.Should().Contain("could not be read").And.Contain("HTTP 500"));
        cut.Find("[data-testid=scc-load-error]").GetAttribute("role").Should().Be("alert");
        cut.FindAll("[data-testid=scc-loading]").Should().BeEmpty("a failed read is not «not available»");

        cut.Find("[data-testid=scc-retry]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-figures]"));
        cut.FindAll("[data-testid=scc-load-error]").Should().BeEmpty();
    }

    [Fact]
    public void Figures_that_fail_to_count_have_their_own_Retry()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(a => a.ClassificationAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((Settings(), (string?)null));
        var previews = 0;
        _api.Setup(a => a.ClassificationPreviewAsync(It.IsAny<ScenarioClassificationPreviewRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ScenarioClassificationPreviewRequest r, CancellationToken _) => ++previews == 1 ? ((ScenarioClassificationPreview?)null, "busy") : (Preview(r.Settings!), (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<ScenarioClassificationSettingsCard>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-preview-missing]").TextContent.Should().Contain("could not be counted").And.Contain("busy"));
        cut.Find("[data-testid=scc-preview-retry]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-figures]"));
        _api.Verify(a => a.ClassificationAsync("library", It.IsAny<CancellationToken>()), Times.Once, "only the figures are counted again");
    }
}
