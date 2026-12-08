using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// Manual Testing chooses the specification where the tester works (2026-11-19): Module, Feature and — when a feature has several —
/// Specification dropdowns that set the same choice the explorers save, and a line naming the specification in use. Nothing is chosen
/// automatically: an unchosen level shows "Choose …".
/// </summary>
public sealed class SpecificationScopePickerTests : BunitContext
{
    private readonly Mock<IArtifactExplorerContext> _explorer = new();
    private readonly Mock<IWorkspaceAutoSaveService> _save = new();
    private ArtifactExplorerState _state = null!;

    private static ExplorerArtifact Spec(string id, string path, string title, string module) =>
        new(id, WorkspaceArtifactType.Specification, title, "spec.md", path, ExplorerArtifactSource.SampleProject, null, null, 1, "Discovered",
            ExplorerArtifactCurrentness.Current, null, Module: module);

    private static readonly IReadOnlyList<ArtifactModuleRoleState> Modules =
        [new("HendelseAdapter", 4, null, null, Packs: 4), new("SkoleService", 2, "s", ExplorerSelectionReason.OnlyArtifact)];

    private static readonly IReadOnlyList<ArtifactPackSummary> Packs =
        [new("HendelseAdapter", "001-adapter", "001", "BiRK Hendelsesadapter", [WorkspaceArtifactType.Specification], 5),
         new("HendelseAdapter", "004-translate", "004", "Translate HendelseAdapter", [WorkspaceArtifactType.Specification], 6)];

    private IRenderedComponent<SpecificationScopePicker> Open(ArtifactExplorerState state, Action? changed = null)
    {
        _state = state;
        _explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => _state);
        _explorer.Setup(x => x.ClearSelectionAsync(It.IsAny<WorkspaceArtifactType>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _save.Setup(x => x.FlushAsync()).ReturnsAsync(true);
        Services.AddSingleton(_explorer.Object);
        Services.AddSingleton(_save.Object);
        return Render<SpecificationScopePicker>(p => p.Add(x => x.Changed, () => changed?.Invoke()));
    }

    private static ArtifactExplorerState State(ExplorerArtifactStatus status, IReadOnlyList<ExplorerArtifact>? artifacts = null, ExplorerArtifact? selected = null,
        string? module = null, string? pack = null, bool packRequired = false, bool packs = false) =>
        new(WorkspaceArtifactType.Specification, status, "m2lb", "M2LB", artifacts ?? [], selected, Modules: Modules, Module: module,
            Packs: packs ? Packs : null, Pack: pack, PackRequired: packRequired);

    [Fact]
    public void Without_a_chosen_module_it_asks_for_one_and_choosing_it_sets_the_shared_choice()
    {
        var changed = 0;
        var cut = Open(State(ExplorerArtifactStatus.SelectionRequired), () => changed++);
        cut.Find("[data-testid=ssp-current]").GetAttribute("data-state").Should().Be("module");
        cut.FindAll("[data-testid=ssp-module] option").Select(o => o.TextContent).Should().Equal("Alle moduler", "HendelseAdapter — 4 funksjoner", "SkoleService — 2 spesifikasjoner");
        cut.FindAll("[data-testid=ssp-feature]").Should().BeEmpty("a feature list waits for the module");

        _state = State(ExplorerArtifactStatus.SelectionRequired, module: "HendelseAdapter", packRequired: true, packs: true);
        cut.Find("[data-testid=ssp-module]").Change("HendelseAdapter");

        _explorer.Verify(x => x.SelectModuleAsync("HendelseAdapter", It.IsAny<CancellationToken>()));
        _save.Verify(x => x.FlushAsync(), "the choice is saved like one made in the explorers");
        _save.Verify(x => x.SaveNowAsync(), Times.Never, "the auto-save already saves the change: no second full save");
        changed.Should().Be(1);
        cut.Find("[data-testid=ssp-current]").GetAttribute("data-state").Should().Be("feature");
        cut.FindAll("[data-testid=ssp-feature] option").Select(o => o.TextContent).Should().Equal("Alle spesifikasjoner", "BiRK Hendelsesadapter (001-adapter)", "Translate HendelseAdapter (004-translate)");
    }

    /// <summary>V4 round 3 (2026-11-29): the page shows a new choice before the workspace save finishes (seconds on M2LB). A reload in that window
    /// silently restored the previous module (Testoversikt kept SkoleService after Teknisk testoversikt showed «Hele prosjektet»). The window is
    /// now explicit: data-saving and «Lagrer valget …» until the save has finished.</summary>
    [Fact]
    public void A_change_is_marked_as_saving_until_the_workspace_save_has_finished()
    {
        var cut = Open(State(ExplorerArtifactStatus.Loaded, module: "SkoleService"));
        var flush = new TaskCompletionSource<bool>();
        _save.Setup(x => x.FlushAsync()).Returns(flush.Task);
        cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("false");

        _state = State(ExplorerArtifactStatus.SelectionRequired);
        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");

        _explorer.Verify(x => x.SelectModuleAsync(null, It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("(all-modules)", "the new choice is shown before the save");
        cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("true", "the save has not finished: a reload now would lose the choice");
        cut.Find("[data-testid=ssp-saving]").TextContent.Should().Contain("Lagrer valget");

        flush.SetResult(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("false"));
        cut.FindAll("[data-testid=ssp-saving]").Should().BeEmpty();
        cut.FindAll("[data-testid=ssp-save-warning]").Should().BeEmpty();
    }

    /// <summary>V4 round 4 (2026-11-29): the dropdowns are enabled again while the first choice is still being saved, so a second choice can start
    /// before the first save finished. Before: the first save's completion cleared the saving state although the second choice was not yet saved —
    /// the page claimed a durable choice and a reload then lost it. The saving state now lasts until the LAST pending save has finished.</summary>
    [Fact]
    public void A_second_choice_during_a_pending_save_stays_marked_as_saving_until_its_own_save_has_finished()
    {
        var cut = Open(State(ExplorerArtifactStatus.Loaded, module: "SkoleService"));
        var first = new TaskCompletionSource<bool>();
        var second = new TaskCompletionSource<bool>();
        var flushes = new Queue<Task<bool>>([first.Task, second.Task]);
        _save.Setup(x => x.FlushAsync()).Returns(() => flushes.Dequeue());

        _state = State(ExplorerArtifactStatus.SelectionRequired);
        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");
        cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("true");
        _state = State(ExplorerArtifactStatus.Loaded, module: "SkoleService");
        cut.Find("[data-testid=ssp-module]").Change("SkoleService");

        first.SetResult(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("true", "the second choice is not saved yet"));
        cut.Find("[data-testid=ssp]").GetAttribute("aria-busy").Should().Be("true");

        second.SetResult(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("false"));
        cut.FindAll("[data-testid=ssp-save-warning]").Should().BeEmpty();
    }

    /// <summary>V4 round 4 (2026-11-29), found in the browser: Testoversikt re-creates its picker when the workspace changes — which the choice itself
    /// causes. The new picker showed «saved» while the save started by the old one was still held; a reload then lost the choice. The pending save
    /// lives in the session's <see cref="ScopeSaveTracker"/>, so a picker created during the save still says it is saving, until the save returned.</summary>
    [Fact]
    public void A_picker_created_while_a_choice_is_still_being_saved_shows_that_save_until_it_has_finished()
    {
        Services.AddSingleton(new ScopeSaveTracker());
        var first = Open(State(ExplorerArtifactStatus.Loaded, module: "SkoleService"));
        var flush = new TaskCompletionSource<bool>();
        _save.Setup(x => x.FlushAsync()).Returns(flush.Task);
        _state = State(ExplorerArtifactStatus.SelectionRequired);
        first.Find("[data-testid=ssp-module]").Change("(all-modules)");

        first.Instance.Dispose(); // the page re-renders and replaces the picker (as Testoversikt does on a workspace change)
        var second = Render<SpecificationScopePicker>();
        second.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("true", "the choice made in the replaced picker is not saved yet");
        second.Find("[data-testid=ssp-saving]").TextContent.Should().Contain("Lagrer valget");

        flush.SetResult(false);
        second.WaitForAssertion(() => second.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("false"));
        second.Find("[data-testid=ssp-save-warning]").TextContent.Should().Contain("forsvinner ved ny innlasting", "a failed save is reported by the picker now shown");
    }

    /// <summary>With two pending saves the warning follows the save that finished LAST (a flush reports whether anything is still unsaved).</summary>
    [Fact]
    public void With_two_pending_saves_the_warning_follows_the_save_that_finished_last()
    {
        var cut = Open(State(ExplorerArtifactStatus.Loaded, module: "SkoleService"));
        var first = new TaskCompletionSource<bool>();
        var second = new TaskCompletionSource<bool>();
        var flushes = new Queue<Task<bool>>([first.Task, second.Task]);
        _save.Setup(x => x.FlushAsync()).Returns(() => flushes.Dequeue());

        _state = State(ExplorerArtifactStatus.SelectionRequired);
        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");
        _state = State(ExplorerArtifactStatus.Loaded, module: "SkoleService");
        cut.Find("[data-testid=ssp-module]").Change("SkoleService");
        second.SetResult(false);
        first.SetResult(false);

        cut.WaitForAssertion(() => cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("false"));
        cut.Find("[data-testid=ssp-save-warning]").TextContent.Should().Contain("forsvinner ved ny innlasting");
    }

    [Fact]
    public void A_failed_save_ends_the_saving_state_and_says_the_choice_is_not_kept()
    {
        var cut = Open(State(ExplorerArtifactStatus.Loaded, module: "SkoleService"));
        _save.Setup(x => x.FlushAsync()).ReturnsAsync(false);
        _state = State(ExplorerArtifactStatus.SelectionRequired);

        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");

        cut.Find("[data-testid=ssp]").GetAttribute("data-saving").Should().Be("false");
        cut.Find("[data-testid=ssp-save-warning]").TextContent.Should().Contain("forsvinner ved ny innlasting");
    }

    [Fact]
    public void Choosing_a_feature_names_the_specification_in_use_and_points_to_a_new_discovery()
    {
        var cut = Open(State(ExplorerArtifactStatus.SelectionRequired, module: "HendelseAdapter", packRequired: true, packs: true));
        var spec = Spec("h4", "HendelseAdapter/specs/004-translate/spec.md", "Translate HendelseAdapter", "HendelseAdapter");
        _state = State(ExplorerArtifactStatus.Loaded, [spec], spec, module: "HendelseAdapter", pack: "004-translate", packs: true);

        cut.Find("[data-testid=ssp-feature]").Change("004-translate");

        _explorer.Verify(x => x.SelectPackAsync("004-translate", "HendelseAdapter", It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=ssp-current]").TextContent.Should().Contain("Translate HendelseAdapter").And.Contain("HendelseAdapter/specs/004-translate/spec.md");
        cut.Find("[data-testid=ssp-feature]").GetAttribute("value").Should().Be("004-translate");
        cut.FindAll("[data-testid=ssp-specification] option").Select(o => o.TextContent).Should().Equal("Alle dokumenter", "Translate HendelseAdapter (HendelseAdapter/specs/004-translate/spec.md)");
        cut.Find("[data-testid=ssp-changed]").TextContent.Should().Contain("kom fra den forrige");
        cut.Find("[data-testid=ssp-discover]").GetAttribute("href").Should().Be("manual-testing/discover", "2026-12-08: Finn og forstå finds the scenarios when it opens");
    }

    [Fact]
    public void Where_discovery_runs_on_the_page_Discover_now_runs_it_there()
    {
        var spec = Spec("h4", "HendelseAdapter/specs/004-translate/spec.md", "Translate HendelseAdapter", "HendelseAdapter");
        _state = State(ExplorerArtifactStatus.SelectionRequired, module: "HendelseAdapter", packRequired: true, packs: true);
        _explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => _state);
        _save.Setup(x => x.FlushAsync()).ReturnsAsync(true);
        Services.AddSingleton(_explorer.Object);
        Services.AddSingleton(_save.Object);
        var discovered = 0;
        var cut = Render<SpecificationScopePicker>(p => p.Add(x => x.Discover, () => discovered++));
        _state = State(ExplorerArtifactStatus.Loaded, [spec], spec, module: "HendelseAdapter", pack: "004-translate", packs: true);

        cut.Find("[data-testid=ssp-feature]").Change("004-translate");
        cut.Find("[data-testid=ssp-discover]").Click();

        discovered.Should().Be(1);
        cut.FindAll("[data-testid=ssp-changed]").Should().BeEmpty("the notice is answered");
    }

    [Fact]
    public void Several_specifications_in_a_module_are_a_third_list_and_choosing_one_selects_it()
    {
        var main = Spec("s", "SkoleService/specs/001-skoleservice/spec.md", "SkoleService", "SkoleService");
        var other = Spec("d", "SkoleService/docs/avhengigheter.md", "Avhengigheter", "SkoleService");
        var cut = Open(State(ExplorerArtifactStatus.Loaded, [main, other], main, module: "SkoleService"));

        cut.FindAll("[data-testid=ssp-specification] option").Select(o => o.TextContent).Should().Contain("Alle spesifikasjoner").And.HaveCount(3);
        cut.Find("[data-testid=ssp-specification]").Change("d");

        _explorer.Verify(x => x.Select(WorkspaceArtifactType.Specification, "d", null));
    }

    [Fact]
    public void The_project_level_module_can_be_chosen_although_its_key_is_empty()
    {
        var withProject = State(ExplorerArtifactStatus.SelectionRequired) with { Modules = [.. Modules, new ArtifactModuleRoleState(ArtifactModules.ProjectLevel, 12, null, null, Packs: 4)] };
        var cut = Open(withProject);
        var option = cut.FindAll("[data-testid=ssp-module] option").Last();
        option.GetAttribute("value").Should().NotBeNullOrEmpty("an empty value would be the placeholder");
        cut.Find("[data-testid=ssp-module]").Change(option.GetAttribute("value"));
        _explorer.Verify(x => x.SelectModuleAsync(ArtifactModules.ProjectLevel, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public void Selectors_keep_clear_options_after_a_value_is_selected()
    {
        var main = Spec("s", "SkoleService/specs/001-skoleservice/spec.md", "Feature Specification: SkoleService", "SkoleService");
        var other = Spec("d", "SkoleService/docs/avhengigheter-bestilling.md", "Avhengigheter for SkoleService før go-live", "SkoleService");
        var cut = Open(State(ExplorerArtifactStatus.Loaded, [main, other], main, module: "SkoleService"));

        cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("SkoleService");
        cut.FindAll("[data-testid=ssp-module] option").First().TextContent.Should().Be("Alle moduler");
        cut.FindAll("[data-testid=ssp-specification] option").First().TextContent.Should().Be("Alle spesifikasjoner");
    }

    [Fact]
    public void Clearing_module_clears_specification_selection_and_returns_to_application_scope()
    {
        var main = Spec("s", "SkoleService/specs/001-skoleservice/spec.md", "Feature Specification: SkoleService", "SkoleService");
        var cut = Open(State(ExplorerArtifactStatus.Loaded, [main], main, module: "SkoleService"));

        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");

        _explorer.Verify(x => x.ClearSelectionAsync(WorkspaceArtifactType.Specification, null, null, false, It.IsAny<CancellationToken>()));
        _explorer.Verify(x => x.SelectModuleAsync(null, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public void Clearing_specification_preserves_module_and_clears_only_its_document_choice()
    {
        var main = Spec("s", "SkoleService/specs/001-skoleservice/spec.md", "Feature Specification: SkoleService", "SkoleService");
        var other = Spec("d", "SkoleService/docs/avhengigheter-bestilling.md", "Avhengigheter for SkoleService før go-live", "SkoleService");
        var cut = Open(State(ExplorerArtifactStatus.Loaded, [main, other], main, module: "SkoleService"));

        cut.Find("[data-testid=ssp-specification]").Change("");

        _explorer.Verify(x => x.ClearSelectionAsync(WorkspaceArtifactType.Specification, "SkoleService", null, true, It.IsAny<CancellationToken>()));
        _explorer.Verify(x => x.SelectModuleAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Clearing_feature_returns_to_module_scope()
    {
        var doc = Spec("h4", "HendelseAdapter/specs/004-translate/spec.md", "Translate HendelseAdapter", "HendelseAdapter");
        var feature = Open(State(ExplorerArtifactStatus.Loaded, [doc], doc, module: "HendelseAdapter", pack: "004-translate", packs: true));
        feature.Find("[data-testid=ssp-feature]").Change("");
        _explorer.Verify(x => x.ClearSelectionAsync(WorkspaceArtifactType.Specification, "HendelseAdapter", null, false, It.IsAny<CancellationToken>()));
        _explorer.Verify(x => x.SelectPackAsync(null, "HendelseAdapter", It.IsAny<CancellationToken>()));
    }

    [Fact]
    public void Clearing_document_preserves_its_specification_pack()
    {
        var docs = Open(State(ExplorerArtifactStatus.Loaded, [Main, Dependencies], Main, module: "SkoleService"));
        docs.Find("[data-testid=ssp-specification]").Change("");
        _explorer.Verify(x => x.ClearSelectionAsync(WorkspaceArtifactType.Specification, "SkoleService", null, true, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public void A_feature_without_its_own_specification_says_so()
    {
        var cut = Open(State(ExplorerArtifactStatus.Empty, module: "HendelseAdapter", pack: "001-adapter", packs: true));
        cut.Find("[data-testid=ssp-current]").GetAttribute("data-state").Should().Be("none");
        cut.Find("[data-testid=ssp-current]").TextContent.Should().Contain("BiRK Hendelsesadapter har ingen egen spesifikasjon");
    }

    // ── 2026-11-24: choosing the second specification of SkoleService ───────────────────────────────────────

    private static readonly ExplorerArtifact Main = Spec("s1", "SkoleService/specs/001-skoleservice/spec.md", "Feature Specification: SkoleService", "SkoleService");
    private static readonly ExplorerArtifact Dependencies = Spec("s2", "SkoleService/docs/avhengigheter-bestilling.md", "Avhengigheter for SkoleService før go-live", "SkoleService");

    private static ArtifactExplorerState Skole(ExplorerArtifact selected) => State(ExplorerArtifactStatus.Loaded, [Main, Dependencies], selected, module: "SkoleService");

    [Fact]
    public void The_second_specification_stays_chosen_and_switching_back_and_forth_works()
    {
        var changed = 0;
        var cut = Open(Skole(Main), () => changed++);
        _explorer.Setup(x => x.Select(WorkspaceArtifactType.Specification, It.IsAny<string>(), null))
            .Callback<WorkspaceArtifactType, string, string?>((_, id, _) => _state = Skole(id == "s2" ? Dependencies : Main));

        foreach (var (id, name) in new[] { ("s2", "Avhengigheter"), ("s1", "Feature Specification"), ("s2", "Avhengigheter") })
        {
            cut.Find("[data-testid=ssp-specification]").Change(id);
            cut.Find("[data-testid=ssp-specification]").GetAttribute("value").Should().Be(id);
            cut.Find("[data-testid=ssp-current]").TextContent.Should().Contain(name);
            cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("SkoleService", "the module stays chosen");
            cut.FindAll("[data-testid=ssp-refused]").Should().BeEmpty();
        }
        changed.Should().Be(3);
    }

    [Fact]
    public void A_choice_that_cannot_be_used_is_said_plainly_and_the_dropdown_shows_the_specification_in_use()
    {
        var cut = Open(Skole(Main));
        // The explorers keep using the first specification (for example a document that is no longer available).
        _explorer.Setup(x => x.Select(WorkspaceArtifactType.Specification, It.IsAny<string>(), null));

        cut.Find("[data-testid=ssp-specification]").Change("s2");

        cut.Find("[data-testid=ssp-refused]").TextContent.Should().Contain("«Avhengigheter for SkoleService før go-live» kunne ikke brukes her")
            .And.Contain("«Feature Specification: SkoleService» brukes fortsatt");
        cut.Find("[data-testid=ssp-specification]").GetAttribute("value").Should().Be("s1", "the dropdown is redrawn from the real state");
        cut.Find("[data-testid=ssp-current]").TextContent.Should().Contain("Feature Specification");
    }

    [Fact]
    public void A_choice_that_could_not_be_saved_is_reported()
    {
        var cut = Open(Skole(Main));
        _save.Setup(x => x.FlushAsync()).ReturnsAsync(false);
        _explorer.Setup(x => x.Select(WorkspaceArtifactType.Specification, It.IsAny<string>(), null)).Callback(() => _state = Skole(Dependencies));

        cut.Find("[data-testid=ssp-specification]").Change("s2");

        cut.WaitForAssertion(() => cut.Find("[data-testid=ssp-save-warning]").TextContent.Should().Contain("kunne ikke lagres"));
        cut.Find("[data-testid=ssp-specification]").GetAttribute("value").Should().Be("s2", "the choice is still used in this session");
    }

    [Fact]
    public void Once_chosen_the_dropdowns_are_collapsed_under_Endre_and_the_pages_actions_stay_visible()
    {
        _state = Skole(Main);
        _explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => _state);
        Services.AddSingleton(_explorer.Object);
        Services.AddSingleton(_save.Object);
        var cut = Render<SpecificationScopePicker>(p => p.Add(x => x.Actions, (Microsoft.AspNetCore.Components.RenderFragment)(b =>
        {
            b.OpenElement(0, "button"); b.AddAttribute(1, "data-testid", "page-action"); b.AddContent(2, "Oppdag på nytt"); b.CloseElement();
        })));

        // UX pass (2026-11-25): a chosen specification is one status line; the dropdowns are under a closed «Endre modul eller spesifikasjon».
        var choose = cut.Find("[data-testid=ssp-choose]");
        choose.HasAttribute("open").Should().BeFalse("a specification is in use");
        choose.QuerySelector("summary")!.TextContent.Should().Be("Endre modul eller spesifikasjon");
        choose.QuerySelector("[data-testid=ssp-module]").Should().NotBeNull();
        choose.QuerySelector("[data-testid=ssp-specification]").Should().NotBeNull();
        cut.Find("[data-testid=ssp-current]").TextContent.Should().StartWith("Krav og scenarioer hentes fra");
        choose.QuerySelector("[data-testid=ssp-actions]").Should().BeNull("the page's actions are not hidden with the dropdowns");
        cut.Find("[data-testid=ssp-actions] [data-testid=page-action]").TextContent.Should().Be("Oppdag på nytt");
    }

    /// <summary>2026-12-02: on Testoversikt and Finn og forstå (ExpandedByDefault) «Velg modul og spesifikasjon» is open on entry even with a
    /// specification in use, and stays open through a change (a constant value: a tester's own fold is never undone by a re-render).</summary>
    [Fact]
    public void Expanded_by_default_the_dropdowns_are_shown_at_once_even_with_a_specification_in_use()
    {
        _state = Skole(Main);
        _explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => _state);
        _explorer.Setup(x => x.ClearSelectionAsync(It.IsAny<WorkspaceArtifactType>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _save.Setup(x => x.FlushAsync()).ReturnsAsync(true);
        Services.AddSingleton(_explorer.Object);
        Services.AddSingleton(_save.Object);
        var cut = Render<SpecificationScopePicker>(p => p.Add(x => x.ExpandedByDefault, true));

        var choose = cut.Find("[data-testid=ssp-choose]");
        choose.HasAttribute("open").Should().BeTrue("expanded on entry although a specification is in use");
        choose.GetAttribute("data-expanded-default").Should().Be("true");
        cut.Find("[data-testid=ssp-module]").Should().NotBeNull("the module and specification lists are visible at once");
        cut.Find("[data-testid=ssp-specification]").Should().NotBeNull();
        choose.QuerySelector("summary")!.TextContent.Should().Be("Endre modul eller spesifikasjon", "the existing Norwegian label is kept");

        // A module change (busy, then done) never changes the value: the section is open throughout.
        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");
        cut.WaitForAssertion(() => cut.Find("[data-testid=ssp]").GetAttribute("aria-busy").Should().Be("false"));
        cut.Find("[data-testid=ssp-choose]").HasAttribute("open").Should().BeTrue();
        _explorer.Verify(x => x.SelectModuleAsync(null, It.IsAny<CancellationToken>()), Times.Once(), "the selection still works");
    }

    [Fact]
    public void With_nothing_to_choose_the_pages_actions_keep_their_place()
    {
        _state = new ArtifactExplorerState(WorkspaceArtifactType.Specification, ExplorerArtifactStatus.Empty, "p", "P", []);
        _explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => _state);
        Services.AddSingleton(_explorer.Object);
        var cut = Render<SpecificationScopePicker>(p => p.Add(x => x.Actions, (Microsoft.AspNetCore.Components.RenderFragment)(b =>
        {
            b.OpenElement(0, "button"); b.AddAttribute(1, "data-testid", "page-action"); b.AddContent(2, "Oppdag scenarioer"); b.CloseElement();
        })));

        cut.Find("[data-testid=ssp-actions] [data-testid=page-action]").Should().NotBeNull();
        cut.FindAll("[data-testid=ssp-specification]").Should().BeEmpty();
    }

    /// <summary>2026-12-06 («show an empty module as default; Alle moduler takes long»): Manual Testing starts on an empty «Velg modul»;
    /// «Alle moduler» is an explicit choice, remembered for the session, and the empty option is then gone.</summary>
    [Fact]
    public void Module_first_starts_on_an_empty_module_and_Alle_moduler_is_an_explicit_choice()
    {
        var tracker = new ScopeSaveTracker();
        Services.AddSingleton(tracker);
        _state = State(ExplorerArtifactStatus.SelectionRequired);
        _explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => _state);
        _explorer.Setup(x => x.ClearSelectionAsync(It.IsAny<WorkspaceArtifactType>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _save.Setup(x => x.FlushAsync()).ReturnsAsync(true);
        Services.AddSingleton(_explorer.Object);
        Services.AddSingleton(_save.Object);
        var cut = Render<SpecificationScopePicker>(p => p.Add(x => x.ModuleFirst, true));

        cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("", "nothing is chosen: the empty option is shown, not «Alle moduler»");
        cut.FindAll("[data-testid=ssp-module] option").Select(o => o.TextContent).Should().Equal("Velg modul", "Alle moduler", "HendelseAdapter — 4 funksjoner", "SkoleService — 2 spesifikasjoner");
        cut.Find("[data-testid=ssp-current]").TextContent.Should().Contain("«Alle moduler» henter hele prosjektet og tar lengre tid");
        tracker.WaitsForModule(_state).Should().BeTrue();

        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");

        tracker.AllModulesChosen.Should().BeTrue();
        tracker.WaitsForModule(_state).Should().BeFalse("«Alle moduler» was chosen");
        cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("(all-modules)");
        cut.FindAll("[data-testid=ssp-module-empty]").Should().BeEmpty();
    }

    [Fact]
    public void Without_module_first_no_module_still_shows_Alle_moduler()
    {
        var cut = Open(State(ExplorerArtifactStatus.SelectionRequired));
        cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("(all-modules)");
        cut.FindAll("[data-testid=ssp-module-empty]").Should().BeEmpty();
    }
}
