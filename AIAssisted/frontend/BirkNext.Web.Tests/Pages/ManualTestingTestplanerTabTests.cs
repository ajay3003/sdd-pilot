using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using M = BirkNext.Web.Services.ManualTestingPresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// «3. Testplaner» (2026-11-25): the last Manual Testing tab owns the project's test plans — «+ Ny testplan» (a clean draft every time, named
/// «Testplan yyyy-MM-dd HH-mm-ss» in local time, its own request id so a double click or retry never creates two), the saved test plans and
/// «Overfør testplan» (file by default). The other tabs keep their focus; the plan page links here.
/// </summary>
public sealed partial class ManualTestingTestplanerTabTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid NewId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private readonly Mock<ITestPlanSuggestionsApiService> _plans = new();
    private readonly List<CreateProjectTestPlanRequest> _requests = [];

    private static TestPlanDraftSummary Summary() =>
        new(PlanId, "project:library", "Library – test plan", null, 3, 2, 1, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow);

    private void Setup(bool canWrite = true, Func<CreateProjectTestPlanRequest, Task<(TestPlanDraft?, string?)>>? create = null)
    {
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _plans.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = canWrite, Drafts = [Summary()] }, (string?)null));
        _plans.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(((ScenarioDiscoveryResult?)null, (string?)null));
        _plans.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Returns((CreateProjectTestPlanRequest r, CancellationToken _) =>
            {
                _requests.Add(r);
                return create?.Invoke(r) ?? Task.FromResult<(TestPlanDraft?, string?)>((new TestPlanDraft { Id = NewId, PlanName = r.PlanName ?? "", ProjectKey = "library" }, null));
            });
        _plans.Setup(x => x.DraftAsync(PlanId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanDraft { Id = PlanId, PlanName = "Library – test plan", ProjectKey = "library" }, (string?)null));
        Services.AddSingleton(_plans.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<ManualTesting> Open(string url = "manual-testing/plans")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var cut = Render<ManualTesting>();
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        return cut;
    }

    // ── Presentation ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_list_menu_shares_an_ordinary_plan_says_protected_plans_share_on_save_and_offers_nothing_for_a_copy()
    {
        // 2026-12-04: «Del testplan» was only in the plan page's menu; testers looked for it in Testplaner.
        Setup();
        var protectedPlan = Summary() with { Id = Guid.NewGuid(), PlanName = "M2LB – Admin", Permanent = true };
        var copy = Summary() with { Id = Guid.NewGuid(), PlanName = "Delt plan", SharedBy = "Kari" };
        _plans.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = [Summary(), protectedPlan, copy] }, (string?)null));
        ShareTestPlanRequest? sent = null;
        _plans.Setup(x => x.SetSharingAsync(PlanId, It.IsAny<ShareTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, ShareTestPlanRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((new TestPlanDraft { Id = PlanId, PlanName = "Library – test plan", ProjectKey = "library",
                SharedExport = new(true, @"I:\Direktoratet\LU\M2LB\testplan-library-44444444.json", null, [], []) }, (string?)null));
        var cut = Open();
        AngleSharp.Dom.IElement Row(Guid id) => cut.Find($"[data-testid=mt-plan][data-plan='{id}']");

        Row(protectedPlan.Id).QuerySelector("[data-testid=mt-plan-share]").Should().BeNull("a protected plan is shared by every save");
        var auto = Row(protectedPlan.Id).QuerySelector("[data-testid=mt-plan-auto-shared]")!;
        (auto.TextContent.Trim(), auto.GetAttribute("aria-disabled"), auto.HasAttribute("disabled")).Should().Be(("Deles automatisk når du lagrer", "true", false),
            "aria-disabled, not disabled: the tooltip must show on hover and focus");
        auto.GetAttribute("title").Should().StartWith("Kan ikke velges:", "the tooltip says why").And.Contain("Hva skjer: hver gang testplanen lagres", "and what happens instead")
            .And.Contain("Systeminnstillinger → Manual Testing");
        Row(protectedPlan.Id).QuerySelector("[data-testid=mt-plan-permanent]")!.GetAttribute("title").Should()
            .Contain("Opprettes: automatisk").And.Contain("én gang per installasjon").And.Contain("overskrives aldri").And.Contain("Deles automatisk", "the badge says when it is created and what happens to it");
        Row(copy.Id).QuerySelector("[data-testid=mt-plan-share]").Should().BeNull("a copy of another tester's plan is theirs to share");
        Row(copy.Id).QuerySelector("[data-testid=mt-plan-add-scenarios]").Should().BeNull("a shared copy cannot be changed here");

        var share = Row(PlanId).QuerySelector("[data-testid=mt-plan-share]")!;
        share.TextContent.Trim().Should().Be("Del testplan");
        share.GetAttribute("title").Should().StartWith("Del testplan: skriver testplanen til delingsmappen", "the tooltip says what it does");
        BirkNext.Web.Components.ManualTesting.SavedPlans.ShareTitle(true, "lagre eller forkast endringene først.").Should().StartWith("Ikke tilgjengelig nå: lagre eller forkast endringene først. Slutt å dele:",
            "an unavailable item says why first, then what it does");
        share.Click();
        cut.WaitForAssertion(() => sent.Should().Be(new ShareTestPlanRequest(3, true)));
        cut.Find("[data-testid=mt-plans-message]").TextContent.Should().Contain("deles nå").And.Contain(@"Delt til I:\Direktoratet\LU\M2LB\testplan-library-44444444.json");
    }

    [Fact]
    public void Testplaner_is_the_third_and_last_tab()
    {
        M.Stages.Select(s => s.Id).Should().Equal("discover", "plan", "plans");
        M.Stages[^1].Title.Should().Be("Testplaner");
        M.Stages[^1].Route.Should().Be("manual-testing/plans");
        M.TransferRoute(PlanId).Should().Be($"manual-testing/plans?transfer={PlanId}");
    }

    [Fact]
    public void The_suggested_name_is_local_date_and_time_with_seconds()
    {
        M.SuggestedPlanName(new DateTime(2026, 11, 25, 9, 5, 7, DateTimeKind.Local)).Should().Be("Testplan 2026-11-25 09-05-07");
        M.SuggestedPlanName(new DateTime(2026, 11, 25, 23, 59, 59)).Should().Be("Testplan 2026-11-25 23-59-59");
        M.SuggestedPlanName(new DateTime(2026, 11, 25, 9, 5, 7)).Should().MatchRegex(@"^Testplan \d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}$", "no colons: the name also works as a file name");
    }

    [Fact]
    public void An_old_export_link_opens_the_transfer_on_the_Testplaner_tab()
    {
        M.CanonicalRoute(null, PlanId.ToString(), "export", null, null).Should().Be(M.TransferRoute(PlanId));
        M.CanonicalRoute(null, null, "export", null, null).Should().Be(M.PlansRoute);
    }

    // ── Page ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_tab_shows_a_visible_primary_new_test_plan_button_and_the_saved_test_plans()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=twh-stage][data-stage=plans]").GetAttribute("aria-current").Should().Be("page");
        var button = cut.Find("[data-testid=mt-new-plan]");
        button.TextContent.Should().Be("+ Ny testplan");
        button.ClassList.Should().Contain("btn-primary");
        button.HasAttribute("disabled").Should().BeFalse();
        cut.Find("#mt-plans-title").TextContent.Should().Be("Lagrede testplaner");
        cut.Find("[data-testid=mt-plan-export]").GetAttribute("href").Should().Be(M.TransferRoute(PlanId));
        cut.Markup.Should().NotContain("Lagrede planer").And.NotContain("Ny plan<");
    }

    [Fact]
    public void Without_write_access_the_button_is_disabled_and_says_why()
    {
        Setup(canWrite: false);
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mt-new-plan-why]").TextContent.Should().Contain("ikke tilgang til å opprette testplaner");
    }

    [Fact]
    public void A_new_test_plan_starts_clean_and_is_created_empty_with_its_own_request_id()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        var name = cut.Find("[data-testid=mt-new-plan-name]").GetAttribute("value");
        name.Should().MatchRegex(@"^Testplan \d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}$");
        cut.Find("[data-testid=mt-new-plan-create]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-done]").TextContent.Should().Contain("Testplan opprettet"));
        _requests.Should().ContainSingle();
        var request = _requests[0];
        request.AllowEmpty.Should().BeTrue("a new test plan starts without cases");
        request.CandidateIds.Should().BeEmpty("nothing of another plan is carried over");
        request.DraftId.Should().BeNull("a new test plan never adds to an existing one");
        request.CreationRequestId.Should().NotBeNullOrWhiteSpace();
        request.PlanName.Should().Be(name);
        cut.Find("[data-testid=mt-new-plan-open]").GetAttribute("href").Should().Be($"{M.PlanRoute}?draft={NewId}");
    }

    [Fact]
    public void Each_start_is_a_new_draft_with_a_new_request_id()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-create]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-done]"));
        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-create]").Click();
        cut.WaitForAssertion(() => _requests.Should().HaveCount(2));

        _requests[0].CreationRequestId.Should().NotBe(_requests[1].CreationRequestId, "a second test plan is a second request");
    }

    [Fact]
    public void Cancel_creates_nothing()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-cancel]").Click();

        cut.FindAll("[data-testid=mt-new-plan-form]").Should().BeEmpty();
        _requests.Should().BeEmpty();
    }

    [Fact]
    public void A_failed_save_keeps_the_draft_and_a_retry_reuses_its_request_id()
    {
        var fail = true;
        Setup(create: r => Task.FromResult<(TestPlanDraft?, string?)>(fail ? (null, "Serveren svarte ikke.") : (new TestPlanDraft { Id = NewId, PlanName = r.PlanName ?? "" }, null)));
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-name]").Input("Regresjon uke 48");
        cut.Find("[data-testid=mt-new-plan-create]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-error]"));
        cut.Find("[data-testid=mt-new-plan-name]").GetAttribute("value").Should().Be("Regresjon uke 48", "the tester's name is kept");

        fail = false;
        cut.Find("[data-testid=mt-new-plan-create]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-done]"));
        _requests.Should().HaveCount(2);
        _requests[1].CreationRequestId.Should().Be(_requests[0].CreationRequestId, "a retry of the same draft is deduplicated on the server");
    }

    [Fact]
    public void A_double_click_sends_one_request()
    {
        var gate = new TaskCompletionSource<(TestPlanDraft?, string?)>();
        Setup(create: _ => gate.Task);
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        var create = cut.Find("[data-testid=mt-new-plan-create]");
        create.Click();
        cut.Find("[data-testid=mt-new-plan-create]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mt-new-plan-create]").TextContent.Should().Be("Oppretter …");
        gate.SetResult((new TestPlanDraft { Id = NewId, PlanName = "x" }, null));
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-done]"));

        _requests.Should().ContainSingle();
    }

    [Fact]
    public void Create_query_opens_the_form()
    {
        Setup();
        var cut = Open("manual-testing/plans?create=1");
        cut.Find("[data-testid=mt-new-plan-form]").Should().NotBeNull();
    }

    [Fact]
    public void Transfer_opens_for_the_plan_on_file_export()
    {
        Setup();
        var cut = Open($"manual-testing/plans?transfer={PlanId}");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-transfer-panel]"));
        cut.Find("[data-testid=atp-panel]").GetAttribute("data-method").Should().Be("file", "file export is the default, every time");
        cut.Find("[data-testid=atp-method-file]").GetAttribute("aria-selected").Should().Be("true");
    }

    // ── Ny testplan: Fra mal / Helt tom / Fra valgte scenarioer (2026-11-26) ─────────────────────────────────────────

    [Fact]
    public void Fra_mal_is_the_default_shows_the_template_structure_and_sends_the_template_id()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-from-template]").HasAttribute("checked").Should().BeTrue("«Fra mal» is the default");
        cut.FindAll("[data-testid=mt-new-plan-template-suite]").Select(s => s.TextContent).Should().Equal("Ende til ende", "Integrasjon", "Komponent", "Uklassifisert");
        cut.Find("[data-testid=mt-new-plan-template-note]").TextContent.Should().StartWith("Oppretter testgrupper uten scenarioer. Legg til scenarioer etter opprettelse");
        cut.Find("[data-testid=mt-new-plan-template]").Change(TestPlanTemplateRules.IntegrationId);
        cut.FindAll("[data-testid=mt-new-plan-template-suite]").Select(s => (s.TextContent, s.GetAttribute("data-depth"))).Should().Equal(
            ("Integrasjoner", "0"), ("Tjenesteintegrasjoner", "1"), ("Meldingsflyt", "1"));
        cut.Find("[data-testid=mt-new-plan-create]").Click();

        cut.WaitForAssertion(() => _requests.Should().ContainSingle());
        (_requests[0].TemplateId, _requests[0].AllowEmpty, _requests[0].CandidateIds.Count).Should().Be((TestPlanTemplateRules.IntegrationId, true, 0));
    }

    [Fact]
    public void Helt_tom_testplan_sends_no_template_and_no_scenarios()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-empty]").Change(true);
        cut.FindAll("[data-testid=mt-new-plan-template]").Should().BeEmpty();
        cut.Find("[data-testid=mt-new-plan-create]").Click();

        cut.WaitForAssertion(() => _requests.Should().ContainSingle());
        (_requests[0].TemplateId, _requests[0].AllowEmpty, _requests[0].CandidateIds.Count).Should().Be(((string?)null, true, 0));
    }

    [Fact]
    public void Custom_templates_from_the_installation_are_offered_and_archived_ones_are_not()
    {
        _plans.Setup(x => x.TemplatesAsync(false, It.IsAny<CancellationToken>())).ReturnsAsync(([.. TestPlanTemplateRules.BuiltIn,
            new TestPlanTemplate { Id = "custom:1", Name = "Regresjon", Suites = [new("a", "Smoke")] },
            new TestPlanTemplate { Id = "custom:2", Name = "Gammel", Archived = true, Suites = [new("a", "X")] }], (string?)null));
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-template]").TextContent.Should().Contain("Regresjon (egen mal)"));
        cut.Find("[data-testid=mt-new-plan-template]").TextContent.Should().NotContain("Gammel");
    }

    // ── «Kopier testplan» (2026-11-26) ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Copying_a_plan_previews_what_is_copied_says_results_reset_and_creates_only_on_confirmation()
    {
        DuplicatePlanRequest? sent = null;
        _plans.Setup(x => x.DuplicatePreviewAsync(PlanId, It.IsAny<CancellationToken>())).ReturnsAsync((new DuplicatePlanPreview(PlanId, "Library – test plan", 4, 3, 2, 1, 1), (string?)null));
        _plans.Setup(x => x.DuplicateAsync(PlanId, It.IsAny<DuplicatePlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, DuplicatePlanRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((new TestPlanDraft { Id = NewId, PlanName = "Sprint 13" }, (string?)null));
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-plan-copy]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plan-copy-preview]").TextContent.Should().Contain("4 testgrupper · 3 scenarioer (1 uten testtilfelle) · 2 testtilfeller"));
        cut.Find("[data-testid=mt-plan-copy-reset]").TextContent.Should().Contain("Testresultater kopieres ikke. Alle scenarioer starter som Ikke kjørt.").And.Contain("må godkjennes på nytt");
        _plans.Verify(x => x.DuplicateAsync(It.IsAny<Guid>(), It.IsAny<DuplicatePlanRequest>(), It.IsAny<CancellationToken>()), Times.Never, "nothing is copied before confirmation");

        cut.Find("[data-testid=mt-plan-copy-name]").Input("Sprint 13");
        cut.Find("[data-testid=mt-plan-copy-sprint]").Input("Sprint 13");
        cut.Find("[data-testid=mt-plan-copy-confirm]").Click();
        cut.WaitForAssertion(() => sent.Should().NotBeNull());
        (sent!.PlanName, sent.SprintLabel).Should().Be(("Sprint 13", "Sprint 13"));
        sent.CreationRequestId.Should().NotBeNullOrWhiteSpace("a retry reuses the request id");
    }

    /// <summary>«Foreslå testplan» (2026-12-01; own form since the Testplaner restructure 2026-12-02): its own form with the suggestion panel —
    /// not «Ny testplan»'s form, no E2E-only choice (that is «Lag E2E-testplan») — and nothing is created until the tester reviews and confirms.</summary>
    [Fact]
    public void Foresla_testplan_opens_its_own_form_with_the_suggestion_panel()
    {
        Setup();
        _plans.Setup(x => x.SuggestPlanAsync(It.IsAny<SuggestPlanRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SuggestPlanRequest r, CancellationToken _) => (new SuggestedPlanPreview
            {
                DiscoveryId = "disc-7", Chosen = r.PresetIds, Limit = 300, ProposedName = "Forslag – Modul SkoleService",
                Presets = [new("module:SkoleService", SuggestedPlanPresetKind.Module, "Modul SkoleService", "Fra SkoleService/specs/.", 3)],
            }, (string?)null));
        var cut = Open();
        cut.FindAll("[data-testid=mt-new-plan-form]").Should().BeEmpty("nothing is open before a choice");
        cut.Find("[data-testid=mt-plans-shared]").TextContent.Should().Contain("felles for manuell og teknisk testing", "the page says the plans are shared");
        cut.Find("[data-testid=mt-plans-shared]").TextContent.Should().Contain("finnes bare her", "2026-12-01: Technical Testing has no plans page of its own");

        cut.Find("[data-testid=mt-suggest-plan]").Click();

        cut.Find("[data-testid=mt-suggest-form]").Should().NotBeNull();
        cut.FindAll("[data-testid=mt-new-plan-form]").Should().BeEmpty("«Ny testplan»'s form is not shown with it");
        cut.FindAll("[data-testid=mt-e2e-panel]").Should().BeEmpty();
        cut.FindAll("[data-testid=mt-new-plan-methods]").Should().BeEmpty("without scenarios chosen in Finn og forstå the presets are the only source: no choice to make");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=sgp-preset-check]").Should().ContainSingle("the suggestion panel is shown at once"));
        cut.FindAll("[data-testid=sgp-focus]").Should().BeEmpty("end-to-end-only plans are «Lag E2E-testplan», not offered twice");
        cut.Find("[data-testid=sgp-advanced]").HasAttribute("open").Should().BeFalse("«Ta også med» is folded while nothing is changed");
        _plans.Verify(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never(), "nothing is created by opening it");
    }

    /// <summary>«Foreslått testplan» (2026-11-30): the plan is created from exactly the reviewed suggestion — its discovery and its included scenarios —
    /// named after the presets until the tester writes a name; with nothing included, nothing is created and the tester is told why.</summary>
    [Fact]
    public void Foreslatt_testplan_creates_a_draft_of_exactly_the_included_scenarios_of_the_reviewed_suggestion()
    {
        Setup();
        var included = false;
        _plans.Setup(x => x.SuggestPlanAsync(It.IsAny<SuggestPlanRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SuggestPlanRequest r, CancellationToken _) => (new SuggestedPlanPreview
            {
                DiscoveryId = "disc-7", Chosen = r.PresetIds, Limit = 300, ProposedName = "Forslag – Modul SkoleService",
                Presets = [new("module:SkoleService", SuggestedPlanPresetKind.Module, "Modul SkoleService", "Fra SkoleService/specs/.", 3)],
                Included = r.PresetIds.Count == 0 || !included ? [] : [new SuggestedPlanItem("c1", "Valid report", "SkoleService", "Specification", ["module:SkoleService"], []),
                    new SuggestedPlanItem("c2", "Correction", "SkoleService", "Specification", ["module:SkoleService"], [])],
                Excluded = r.PresetIds.Count == 0 ? [] : [new SuggestedPlanItem("c3", "FR-027", "SkoleService", "Specification", ["module:SkoleService"], [SuggestedPlanFlag.RequirementOnly],
                    SuggestedPlanExclusion.RequirementWithoutScenario)],
            }, (string?)null));
        var cut = Open();
        cut.Find("[data-testid=mt-suggest-plan]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=sgp-preset-check]").Should().ContainSingle());

        // Nothing included: nothing is created.
        cut.Find("[data-testid=sgp-preset-check]").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=sgp-included-count]").TextContent.Should().Be("0"));
        cut.Find("[data-testid=mt-new-plan-create]").HasAttribute("disabled").Should().BeTrue("2026-12-01: an empty suggestion cannot even be submitted");
        _requests.Should().BeEmpty();

        included = true;
        cut.Find("[data-testid=sgp-opt-technical]").Change(true); // any change reads the suggestion again
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-create]").TextContent.Should().Be("Opprett utkast med 2 scenarioer"));
        cut.Find("[data-testid=mt-new-plan-name]").GetAttribute("value").Should().StartWith("Forslag – Modul SkoleService (");
        cut.Find("[data-testid=mt-new-plan-create]").Click();
        cut.WaitForAssertion(() => _requests.Should().ContainSingle());
        var sent = _requests[0];
        (sent.DiscoveryId, sent.AllowEmpty, sent.TemplateId).Should().Be(("disc-7", false, (string?)null));
        sent.CandidateIds.Should().Equal("c1", "c2");
        sent.Structure.Should().NotBeNullOrWhiteSpace();
    }

    // ── «Lag E2E-testplan for hele prosjektet» (2026-12-02): Manuell E2E / Teknisk E2E / Begge, exact counts first, the shown preview is created ──

    private static readonly List<SuggestedE2EMethodCount> Counts =
    [
        new(SuggestedE2EMethod.Manual, 2, 0, 0, InOtherActivePlan: 1),
        new(SuggestedE2EMethod.Technical, 1, 0, 0),
        new(SuggestedE2EMethod.Both, 3, 0, 0, InOtherActivePlan: 1),
    ];

    private readonly List<SuggestPlanRequest> _asked = [];

    /// <summary>The server's preview for the asked method: Manuell takes f1+f2 (f2 also in «Plan A»), Teknisk f3, Begge all three.</summary>
    private void E2EPreviews()
    {
        _plans.Setup(x => x.E2EPlanCountsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((new E2EPlanCounts(true, null, Counts), (string?)null));
        _plans.Setup(x => x.SuggestPlanAsync(It.IsAny<SuggestPlanRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SuggestPlanRequest r, CancellationToken _) =>
            {
                _asked.Add(r);
                var f1 = new SuggestedPlanItem("f1", "Melding til Altinn", "Applikasjonsnivå", "Guide", [], [SuggestedPlanFlag.SourceConfirmedE2E]);
                var f2 = new SuggestedPlanItem("f2", "Fravær til skole", "Applikasjonsnivå", "Guide", [], [SuggestedPlanFlag.E2ECandidate, SuggestedPlanFlag.InOtherActivePlan], PlannedIn: "Plan A");
                var f3 = new SuggestedPlanItem("f3", "Kø til Service Bus", "Applikasjonsnivå", "TestPack", [], [SuggestedPlanFlag.SourceConfirmedE2E, SuggestedPlanFlag.TechnicalMethod]);
                List<SuggestedPlanItem> included = r.Options.E2EMethod switch { SuggestedE2EMethod.Technical => [f3], SuggestedE2EMethod.Both => [f1, f2, f3], _ => [f1, f2] };
                return (new SuggestedPlanPreview
                {
                    DiscoveryId = "disc-9", Limit = 300, Options = r.Options, Included = included, E2EMethods = Counts,
                    ProposedName = SuggestedTestPlans.ProposedName([], [], r.Options),
                }, (string?)null);
            });
    }

    [Fact]
    public void Lag_E2E_testplan_shows_the_three_method_counts_and_creates_exactly_the_shown_manual_preview()
    {
        Setup();
        E2EPreviews();
        var cut = Open();

        var button = cut.Find("[data-testid=mt-e2e-plan]");
        button.TextContent.Trim().Should().Be("Lag E2E-testplan");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-reach]").TextContent.Should().Be("Alle moduler – E2E-scenarioer: Manuell E2E 2 · Teknisk E2E 1 · Begge 3."));
        _asked.Should().BeEmpty("the line reads only the counts");

        button.Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-panel]").GetAttribute("data-method").Should().Be("Manual", "Manuell E2E is chosen from Testplaner"));
        cut.Find("[data-testid=mt-e2e-panel]").GetAttribute("data-scope").Should().Be("project", "the whole project unless the tester narrows it");
        cut.Find("[data-testid=mt-e2e-scope] option[selected]").TextContent.Should().Be("Hele prosjektet (alle moduler)");
        cut.Find("[data-testid=mt-e2e-limit]").TextContent.Should().Be("Grense: høyst 300 scenarioer per testplan.", "the plan limit is said, never a silent cut");
        _asked.Should().ContainSingle().Which.Options.Should().Be(SuggestedPlanOptions.E2EPlan(SuggestedE2EMethod.Manual), "the same options as the counts");
        _asked[0].Options.SkipPlanned.Should().BeFalse("a scenario in another active plan is included and marked, never silently left out");
        cut.FindAll("[data-testid=mt-e2e-count]").Select(c => c.TextContent).Should().Equal(
            "2 E2E-scenarioer tas med (1 også i en annen aktiv testplan)", "1 E2E-scenario tas med", "3 E2E-scenarioer tas med (1 også i en annen aktiv testplan)");
        _requests.Should().BeEmpty("nothing is created before «Opprett»");
        cut.Find("[data-testid=mt-e2e-create]").TextContent.Trim().Should().Be("Opprett E2E-testplan (Manuell E2E, 2 scenarioer)");

        cut.Find("[data-testid=mt-e2e-create]").Click();

        cut.WaitForAssertion(() => _requests.Should().ContainSingle());
        (_requests[0].DiscoveryId, _requests[0].AllowEmpty).Should().Be(("disc-9", false));
        _requests[0].CandidateIds.Should().Equal(["f1", "f2"], "exactly the shown preview's scenarios");
        _requests[0].PlanName.Should().StartWith("Forslag – Manuell ende-til-ende – hele prosjektet (");
        var result = cut.Find("[data-testid=mt-e2e-result]");
        result.GetAttribute("data-ok").Should().Be("true");
        result.TextContent.Should().Contain("(Manuell E2E) opprettet med 2 E2E-scenarioer").And.Contain("1 kildebekreftede, 1 kandidater").And.Contain("1 er også i en annen aktiv testplan");
        cut.FindAll("[data-testid=mt-e2e-panel]").Should().BeEmpty();
    }

    [Fact]
    public void Lag_E2E_testplan_Teknisk_and_Begge_are_explicit_choices_and_create_their_own_preview()
    {
        Setup();
        E2EPreviews();
        var cut = Open();
        cut.Find("[data-testid=mt-e2e-plan]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-create]").HasAttribute("disabled").Should().BeFalse());

        cut.Find("[data-testid=mt-e2e-method][data-method=Technical] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-create]").TextContent.Trim().Should().Be("Opprett E2E-testplan (Teknisk E2E, 1 scenario)"));
        _asked[^1].Options.E2EMethod.Should().Be(SuggestedE2EMethod.Technical);

        cut.Find("[data-testid=mt-e2e-method][data-method=Both] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-create]").TextContent.Trim().Should().Be("Opprett E2E-testplan (Begge, 3 scenarioer)"));
        cut.Find("[data-testid=mt-e2e-create]").Click();

        cut.WaitForAssertion(() => _requests.Should().ContainSingle());
        _requests[0].CandidateIds.Should().Equal(["f1", "f2", "f3"], "Begge takes manual and technical flows");
    }

    [Fact]
    public void Lag_E2E_testplan_leaves_out_scenarios_in_another_active_plan_only_when_asked()
    {
        Setup();
        E2EPreviews();
        var cut = Open();
        cut.Find("[data-testid=mt-e2e-plan]").Click();
        cut.WaitForAssertion(() => _asked.Should().ContainSingle());

        cut.Find("[data-testid=mt-e2e-skip-planned]").Change(true);

        cut.WaitForAssertion(() => _asked.Should().HaveCount(2));
        _asked[^1].Options.Should().Be(SuggestedPlanOptions.E2EPlan(SuggestedE2EMethod.Manual, skipPlanned: true));
    }

    [Fact]
    public void Lag_E2E_testplan_from_Technical_Testing_opens_with_Teknisk_E2E_chosen()
    {
        Setup();
        E2EPreviews();

        var cut = Open("manual-testing/plans?create=e2e-technical");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-panel]").GetAttribute("data-method").Should().Be("Technical"));
        _asked.Should().ContainSingle().Which.Options.E2EMethod.Should().Be(SuggestedE2EMethod.Technical);
        _requests.Should().BeEmpty("opening shows the counts; nothing is created");
    }

    [Fact]
    public void Lag_E2E_testplan_creates_nothing_when_the_choice_takes_no_scenario_and_says_so()
    {
        Setup();
        _plans.Setup(x => x.SuggestPlanAsync(It.IsAny<SuggestPlanRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SuggestPlanRequest r, CancellationToken _) => (new SuggestedPlanPreview
            {
                DiscoveryId = "disc-9", Limit = 300, Options = r.Options, ProposedName = "Forslag – Manuell ende-til-ende – hele prosjektet",
                Excluded = [new SuggestedPlanItem("f3", "Teknisk flyt", "Applikasjonsnivå", "TestPack", [], [], SuggestedPlanExclusion.TechnicalMethod)],
                E2EMethods = [new(SuggestedE2EMethod.Manual, 0, 0, 0), new(SuggestedE2EMethod.Technical, 1, 0, 0), new(SuggestedE2EMethod.Both, 1, 0, 0)],
            }, (string?)null));
        var cut = Open();

        cut.Find("[data-testid=mt-e2e-plan]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-none]").TextContent.Should().Contain("ingenting å opprette"));
        cut.Find("[data-testid=mt-e2e-create]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mt-e2e-count][data-method=Technical]").TextContent.Should().Be("1 E2E-scenario tas med", "the other choices are counted too");
        _requests.Should().BeEmpty();
    }

    [Fact]
    public void Without_a_current_discovery_the_line_says_why_and_no_error_is_raised()
    {
        Setup();
        _plans.Setup(x => x.E2EPlanCountsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new E2EPlanCounts(false, "Scenarioene er ikke lest ennå.", []), (string?)null));

        var cut = Open();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-reach]").TextContent.Should().Be("Alle moduler: Scenarioene er ikke lest ennå."));
        _plans.Verify(x => x.SuggestPlanAsync(It.IsAny<SuggestPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never, "the page load never asks for a preview");
    }
}
