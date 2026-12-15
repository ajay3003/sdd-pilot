using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-15 (header context bar + Headless E2E «too much text»): the kit's ContextBar («Prosjekt: M2LB ▾» + «Testmiljø: QA ▾»), EnvironmentPicker
/// (never production, unknown kinds hidden, attention when nothing is chosen), CodeChip (a copyable technical name) and ClampText («Vis mer»).
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class ContextBarKitTests : BunitContext
{
    public ContextBarKitTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    private static readonly IReadOnlyList<EnvironmentPicker.Option> Environments =
    [
        new("local", "Local", "Local", "Din egen maskin"),
        new("qa", "M2LB QA", "QA", "Felles QA-miljø"),
        new("prod", "M2LB Prod", "Production", "Produksjon"),
        new("odd", "Mystery", "Custom"),
        new("test", "M2LB Test", "Test", Disabled: true, DisabledReason: "Mangler frontend-adresse"),
    ];

    [Fact]
    public void EnvironmentPicker_never_offers_production_or_an_unknown_kind_and_says_why_a_choice_is_disabled()
    {
        var cut = Render<EnvironmentPicker>(p => p.Add(e => e.Options, Environments).Add(e => e.Value, "qa").Add(e => e.TestId, "env"));
        var keys = cut.FindAll("[data-testid=env-option]").Select(o => o.GetAttribute("data-key")).ToList();
        keys.Should().BeEquivalentTo(["local", "qa", "test"], "production and unknown kinds are hidden, not shown disabled");
        cut.Find("[data-testid=env-trigger]").TextContent.Should().Contain("Testmiljø: M2LB QA");
        cut.Find("[data-testid=env]").ClassList.Should().NotContain("is-attention");
        cut.Find("[data-testid=env-trigger]").GetAttribute("title").Should().NotBeNullOrWhiteSpace("the trigger has a tooltip");
        var disabled = cut.Find("[data-testid=env-option][data-key=test]");
        disabled.GetAttribute("aria-disabled").Should().Be("true");
        disabled.GetAttribute("title").Should().Be("Mangler frontend-adresse");
        cut.Find("[data-testid=env-option][data-key=qa]").GetAttribute("aria-checked").Should().Be("true");
    }

    [Fact]
    public void EnvironmentPicker_without_a_choice_or_with_a_production_value_reads_not_chosen_in_the_attention_colour()
    {
        foreach (var value in new string?[] { null, "prod" })
        {
            var cut = Render<EnvironmentPicker>(p => p.Add(e => e.Options, Environments).Add(e => e.Value, value).Add(e => e.TestId, "env"));
            cut.Find("[data-testid=env-trigger]").TextContent.Should().Contain("Testmiljø: ikke valgt");
            cut.Find("[data-testid=env]").ClassList.Should().Contain("is-attention");
        }
        var en = Render<EnvironmentPicker>(p => p.Add(e => e.Options, Environments).Add(e => e.Norwegian, false).Add(e => e.TestId, "env"));
        en.Find("[data-testid=env-trigger]").TextContent.Should().Contain("Environment: not chosen");
    }

    [Fact]
    public void EnvironmentPicker_reports_a_new_choice_once_and_never_the_current_or_a_disabled_one()
    {
        var chosen = new List<string>();
        var cut = Render<EnvironmentPicker>(p => p.Add(e => e.Options, Environments).Add(e => e.Value, "qa").Add(e => e.TestId, "env")
            .Add(e => e.ValueChanged, (string k) => chosen.Add(k)));
        cut.Find("[data-testid=env-trigger]").Click();
        cut.Find("[data-testid=env-option][data-key=qa]").Click();
        cut.Find("[data-testid=env-trigger]").Click();
        cut.Find("[data-testid=env-option][data-key=test]").Click();
        cut.Find("[data-testid=env-trigger]").Click();
        cut.Find("[data-testid=env-option][data-key=local]").Click();
        chosen.Should().Equal("local");
    }

    [Fact]
    public void ContextBar_shows_project_and_environment_and_when_muted_both_menus_are_disabled_with_the_reason()
    {
        var projects = new List<ContextBar.ProjectOption> { new("app:1", "M2LB", "M2LB-prosjektet"), new("app:2", "Annet") };
        var cut = Render<ContextBar>(p => p.Add(c => c.Projects, projects).Add(c => c.Project, "app:1").Add(c => c.Environments, Environments)
            .Add(c => c.Environment, "qa").Add(c => c.ManageProjectsText, "Administrer prosjekter").Add(c => c.ManageEnvironmentsText, "Administrer testmiljøer"));
        cut.Find("[data-testid=context-bar-project-trigger]").TextContent.Should().Contain("Prosjekt: M2LB");
        cut.Find("[data-testid=context-bar-environment-trigger]").TextContent.Should().Contain("Testmiljø: M2LB QA");
        cut.Find("[data-testid=context-bar-project-trigger]").GetAttribute("title").Should().NotBeNullOrWhiteSpace();
        cut.Find("[data-testid=context-bar-environment-trigger]").GetAttribute("title").Should().Contain("alle sider");
        cut.FindAll("[data-testid=context-bar-project-option]").Should().HaveCount(2);
        cut.FindAll("[data-testid=context-bar-project-manage]").Should().ContainSingle();
        cut.FindAll("[data-testid=context-bar-environment-option][data-key=prod]").Should().BeEmpty("never production");

        var muted = Render<ContextBar>(p => p.Add(c => c.Projects, projects).Add(c => c.Project, "app:1").Add(c => c.Environments, Environments)
            .Add(c => c.Environment, "qa").Add(c => c.Muted, true).Add(c => c.MutedReason, "Brukes ikke på denne siden").Add(c => c.Norwegian, false));
        muted.Find("[data-testid=context-bar]").GetAttribute("data-muted").Should().Be("true");
        muted.Find("[data-testid=context-bar-project-trigger]").HasAttribute("disabled").Should().BeTrue();
        muted.Find("[data-testid=context-bar-environment-trigger]").HasAttribute("disabled").Should().BeTrue();
        muted.Find("[data-testid=context-bar-project-trigger]").GetAttribute("title").Should().Be("Brukes ikke på denne siden");
        muted.Find("[data-testid=context-bar-project-trigger]").TextContent.Should().Contain("Project: M2LB", "English on English pages");
    }

    [Fact]
    public void CodeChip_shows_the_name_in_monospace_with_a_named_copy_button()
    {
        var cut = Render<CodeChip>(p => p.Add(c => c.Text, "E2E_TEST_PASSWORD").Add(c => c.TestId, "chip"));
        cut.Find("[data-testid=chip] code").TextContent.Should().Be("E2E_TEST_PASSWORD");
        var copy = cut.Find("[data-testid=chip-copy]");
        copy.GetAttribute("aria-label").Should().Be("Kopier E2E_TEST_PASSWORD");
        copy.GetAttribute("title").Should().Be("Kopier");
    }

    [Fact]
    public void ClampText_clamps_only_a_long_text_keeps_all_of_it_in_the_page_and_toggles_with_Vis_mer()
    {
        var shortText = Render<ClampText>(p => p.Add(c => c.Text, "Kort.").Add(c => c.TestId, "clamp"));
        shortText.FindAll("[data-testid=clamp-more]").Should().BeEmpty();
        shortText.Find("[data-testid=clamp]").ClassList.Should().NotContain("is-clamped");

        var text = string.Join(" ", Enumerable.Repeat("Et langt avsnitt om testflyten.", 12));
        var cut = Render<ClampText>(p => p.Add(c => c.Text, text).Add(c => c.TestId, "clamp"));
        cut.Find("[data-testid=clamp] p").TextContent.Should().Be(text, "the whole text stays in the page");
        cut.Find("[data-testid=clamp]").ClassList.Should().Contain("is-clamped");
        cut.Find("[data-testid=clamp-more]").TextContent.Trim().Should().Be("Vis mer");
        cut.Find("[data-testid=clamp-more]").Click();
        cut.Find("[data-testid=clamp]").GetAttribute("data-expanded").Should().Be("true");
        cut.Find("[data-testid=clamp-more]").TextContent.Trim().Should().Be("Vis mindre");
    }
}
