using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Testplaner restructure (2026-12-02): one action → one form → one preview → one result. Before, «+ Ny testplan», «Foreslå testplan» and «Lag
/// E2E-testplan» exposed overlapping forms on one long page (the suggestion was a start method inside Ny testplan; the E2E panel could be open at
/// the same time). The default page shows the project, the plan counts, the three actions and the plans; each action opens only its own form,
/// named in the address (?create=new|suggested|e2e), and every form starts clean.
/// </summary>
public sealed class ManualTestingTestplanerModesTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid ArchivedId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private readonly List<CreateProjectTestPlanRequest> _requests = [];
    private readonly List<SuggestPlanRequest> _asked = [];

    private static TestPlanDraftSummary Summary(Guid id, string name) =>
        new(id, "project:library", name, null, 3, 2, 1, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow);

    private static readonly SuggestedPlanPreset Module = new("module:Loans", SuggestedPlanPresetKind.Module, "Modul Loans", "Fra Loans/specs/.", 4);
    private static readonly SuggestedPlanPreset Pack = new("pack:journeys", SuggestedPlanPresetKind.TestPack, "Testpakke Reiser", "Fra testpakken.", 2);

    private void Setup(bool plans = true, int overLimit = 0)
    {
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace
            {
                ProjectKey = "library", GuideKey = "project:library", CanWrite = true,
                Drafts = plans ? [Summary(PlanId, "Library – aktiv plan")] : [], ArchivedDrafts = plans ? [Summary(ArchivedId, "Library – arkivert plan")] : [],
            }, (string?)null));
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Returns((CreateProjectTestPlanRequest r, CancellationToken _) =>
            {
                _requests.Add(r);
                return Task.FromResult<(TestPlanDraft?, string?)>((new TestPlanDraft { Id = Guid.NewGuid(), PlanName = r.PlanName ?? "", ProjectKey = "library" }, null));
            });
        _api.Setup(x => x.E2EPlanCountsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new E2EPlanCounts(true, null, [new(SuggestedE2EMethod.Manual, 2, 0, 0), new(SuggestedE2EMethod.Technical, 1, 0, 0), new(SuggestedE2EMethod.Both, 3, 0, 0)]), (string?)null));
        // One server evaluation for every form: E2E answers by method, scope and candidate policy; a preset suggestion by its presets.
        _api.Setup(x => x.SuggestPlanAsync(It.IsAny<SuggestPlanRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SuggestPlanRequest r, CancellationToken _) =>
            {
                _asked.Add(r);
                var confirmed = new SuggestedPlanItem("f1", "Lån til retur", "Applikasjonsnivå", "Guide", [], [SuggestedPlanFlag.SourceConfirmedE2E]);
                var candidate = new SuggestedPlanItem("f2", "Reservasjon", "Applikasjonsnivå", "Guide", [], [SuggestedPlanFlag.E2ECandidate]);
                var inModule = new SuggestedPlanItem("f3", "Lån i modulen", "Loans", "Specification", ["module:Loans"], [SuggestedPlanFlag.SourceConfirmedE2E]);
                List<SuggestedPlanItem> included = r.Options.OnlyE2E
                    ? r.PresetIds.Contains(Module.Id) ? [inModule] : r.Options.IncludeE2ECandidates ? [confirmed, candidate] : [confirmed]
                    : r.PresetIds.Count > 0 ? [new SuggestedPlanItem("s1", "Lån", "Loans", "Specification", [Module.Id], [])] : [];
                List<SuggestedPlanItem> excluded = [.. Enumerable.Range(0, overLimit).Select(i => new SuggestedPlanItem($"x{i}", $"Over {i}", "Loans", "Specification", [], [], SuggestedPlanExclusion.OverLimit))];
                return (new SuggestedPlanPreview
                {
                    DiscoveryId = "disc-1", Limit = 300, Chosen = r.PresetIds, Options = r.Options, Presets = [Module, Pack], Included = included, Excluded = excluded,
                    E2EMethods = r.Options.OnlyE2E ? [new(SuggestedE2EMethod.Manual, included.Count, 0, overLimit), new(SuggestedE2EMethod.Technical, 0, 0, 0), new(SuggestedE2EMethod.Both, included.Count, 0, overLimit)] : [],
                    ProposedName = "Forslag",
                }, (string?)null);
            });
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private NavigationManager Nav => Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<ManualTesting> Open(string url = "manual-testing/plans")
    {
        Nav.NavigateTo(url);
        var cut = Render<ManualTesting>();
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        return cut;
    }

    private static readonly string[] Forms = ["mt-new-plan-form", "mt-suggest-form", "mt-e2e-panel"];

    private static string[] OpenForms(IRenderedComponent<ManualTesting> cut) => [.. Forms.Where(f => cut.FindAll($"[data-testid={f}]").Count > 0)];

    // ── Default page ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_default_page_shows_the_project_the_plan_counts_four_actions_and_the_plans_and_no_form()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-plans-project]").TextContent.Should().Be("Library");
        var counts = cut.Find("[data-testid=mt-plans-counts]");
        (counts.GetAttribute("data-active"), counts.GetAttribute("data-archived")).Should().Be(("1", "1"));
        counts.TextContent.Should().Be("1 aktive · 1 arkiverte testplaner");
        cut.FindAll("[data-testid=mt-create-action]").Select(a => a.GetAttribute("data-mode")).Should().Equal("New", "Suggested", "E2E", "Import");
        cut.FindAll(".mt-create-explain").Should().HaveCount(4, "each action says what it makes");
        OpenForms(cut).Should().BeEmpty("no creation form is rendered by default");
        cut.FindAll("[data-testid=mt-transfer]").Should().BeEmpty("«Overfør» belongs to each plan in the list (no duplicate page button)");
        cut.Find("[data-testid=mt-plans]").Should().NotBeNull("the plans are on the default page");
        cut.FindAll("[data-testid=mt-plan]").Should().ContainSingle("active plans first");
        cut.Find("[data-testid=mt-plan-export]").Should().NotBeNull("each plan keeps its own Overfør");
        cut.Find("[data-testid=mt-plans-archived]").Click();
        cut.FindAll("[data-testid=mt-plan]").Single().GetAttribute("data-plan").Should().Be(ArchivedId.ToString(), "the archived plans one click away");
    }

    [Fact]
    public void Without_any_plan_the_page_is_still_useful_actions_and_an_empty_list_that_says_so()
    {
        Setup(plans: false);
        var cut = Open();

        cut.Find("[data-testid=mt-plans-counts]").TextContent.Should().Be("0 aktive · 0 arkiverte testplaner");
        cut.FindAll("[data-testid=mt-create-action] button").Should().HaveCount(4).And.OnlyContain(b => !b.HasAttribute("disabled"));
        cut.Find("[data-testid=mt-plans-none]").TextContent.Should().StartWith("Ingen testplan ennå.");
    }

    // ── One action → one form ────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("mt-new-plan", "new", "mt-new-plan-form")]
    [InlineData("mt-suggest-plan", "suggested", "mt-suggest-form")]
    [InlineData("mt-e2e-plan", "e2e", "mt-e2e-panel")]
    public void Each_action_opens_only_its_own_form_named_in_the_address(string action, string query, string form)
    {
        Setup();
        var cut = Open();

        cut.Find($"[data-testid={action}]").Click();

        cut.WaitForAssertion(() => OpenForms(cut).Should().Equal(form));
        Nav.Uri.Should().EndWith($"manual-testing/plans?create={query}");
        cut.Find($"[data-testid={action}]").GetAttribute("aria-pressed").Should().Be("true");
        cut.FindAll("[data-testid=mt-create-action] button").Should().HaveCount(4, "the other actions stay visible (no hidden creation action)");
        cut.FindAll(".mt-create-explain").Should().BeEmpty("the actions are a compact row while a form is open");
        cut.FindAll("[data-testid=mt-plans]").Should().ContainSingle("the plan list stays on the page");
    }

    [Fact]
    public void Ny_testplan_has_no_scenario_source_and_no_E2E_choice()
    {
        Setup();
        var cut = Open("manual-testing/plans?create=new");

        cut.FindAll("[data-testid=mt-new-plan-suggested]").Should().BeEmpty();
        cut.FindAll("[data-testid=mt-new-plan-selection]").Should().BeEmpty();
        cut.FindAll("[data-testid=sgp]").Should().BeEmpty();
        cut.FindAll("[data-testid=mt-e2e-method]").Should().BeEmpty();
        cut.FindAll("[data-testid=mt-new-plan-from-template], [data-testid=mt-new-plan-empty]").Should().HaveCount(2);
        cut.FindAll(".ui-btn-primary").Select(b => b.GetAttribute("data-testid")).Where(id => id != "mt-plan-open").Should().Equal(["mt-new-plan-create"], "one primary action in the form (each saved plan row has its own «Åpne testplan»)");
    }

    // ── Form state isolation, Cancel, Back, reload ───────────────────────────────────────────────────────────────

    [Fact]
    public void Switching_forms_never_carries_a_value_into_another_form_and_every_start_is_clean()
    {
        Setup();
        var cut = Open();

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-name]").Input("Min egen plan");
        cut.Find("[data-testid=mt-new-plan-empty]").Change(true);

        cut.Find("[data-testid=mt-suggest-plan]").Click();
        cut.WaitForAssertion(() => OpenForms(cut).Should().Equal("mt-suggest-form"));
        cut.Find("[data-testid=mt-new-plan-name]").GetAttribute("value").Should().NotBe("Min egen plan", "Foreslå testplan has its own draft");

        cut.Find("[data-testid=mt-e2e-plan]").Click();
        cut.WaitForAssertion(() => OpenForms(cut).Should().Equal("mt-e2e-panel"));
        cut.Find("[data-testid=mt-e2e-skip-planned]").Change(true);
        cut.Find("[data-testid=mt-e2e-candidates]").Change(false);

        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.WaitForAssertion(() => OpenForms(cut).Should().Equal("mt-new-plan-form"));
        cut.Find("[data-testid=mt-new-plan-name]").GetAttribute("value").Should().NotBe("Min egen plan", "a new start is a new draft");
        cut.Find("[data-testid=mt-new-plan-from-template]").HasAttribute("checked").Should().BeTrue("the default again, not the earlier «Helt tom»");

        cut.Find("[data-testid=mt-e2e-plan]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-panel]"));
        cut.Find("[data-testid=mt-e2e-skip-planned]").HasAttribute("checked").Should().BeFalse("the E2E policies start at their defaults");
        cut.Find("[data-testid=mt-e2e-candidates]").HasAttribute("checked").Should().BeTrue();
        _requests.Should().BeEmpty("switching creates nothing");
    }

    [Fact]
    public void Avbryt_closes_the_form_replaces_its_address_and_creates_nothing()
    {
        Setup();
        var cut = Open();
        cut.Find("[data-testid=mt-suggest-plan]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-suggest-form]"));

        cut.Find("[data-testid=mt-new-plan-cancel]").Click();

        cut.WaitForAssertion(() => OpenForms(cut).Should().BeEmpty());
        Nav.Uri.Should().EndWith("manual-testing/plans");
        _requests.Should().BeEmpty();
        cut.FindAll(".mt-create-explain").Should().HaveCount(4, "back on the default page");
    }

    [Fact]
    public void The_browser_Back_from_a_form_closes_it_and_a_reload_reopens_the_same_form_clean()
    {
        Setup();
        var cut = Open();
        cut.Find("[data-testid=mt-new-plan]").Click();
        cut.Find("[data-testid=mt-new-plan-name]").Input("Halvferdig");

        Nav.NavigateTo("manual-testing/plans"); // the address Back returns to
        cut.WaitForAssertion(() => OpenForms(cut).Should().BeEmpty());

        // A reload of ?create=new: the form, clean (nothing typed before is kept in it).
        var reloaded = Open("manual-testing/plans?create=new");
        reloaded.WaitForAssertion(() => OpenForms(reloaded).Should().Equal("mt-new-plan-form"));
        reloaded.Find("[data-testid=mt-new-plan-name]").GetAttribute("value").Should().MatchRegex(@"^Testplan \d{4}-\d{2}-\d{2}");
    }

    [Fact]
    public void After_a_plan_is_created_the_form_closes_and_the_one_result_is_shown_above_the_plans()
    {
        Setup();
        var cut = Open("manual-testing/plans?create=new");

        cut.Find("[data-testid=mt-new-plan-create]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-new-plan-done]").TextContent.Should().StartWith("Testplan opprettet"));
        OpenForms(cut).Should().BeEmpty();
        Nav.Uri.Should().EndWith("manual-testing/plans", "the done form's address is replaced");
        cut.FindAll("[data-testid=mt-e2e-result]").Should().BeEmpty("one result");
    }

    // ── Foreslå testplan: exact preview → create, the limit said ─────────────────────────────────────────────────

    [Fact]
    public void Foresla_testplan_folds_the_advanced_choices_and_says_the_limit_and_what_it_leaves_out()
    {
        Setup(overLimit: 4);
        var cut = Open("manual-testing/plans?create=suggested");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=sgp-preset-check]").Should().HaveCount(2));

        cut.Find($"[data-testid=sgp-preset][data-preset='{Module.Id}'] [data-testid=sgp-preset-check]").Change(true);

        cut.WaitForAssertion(() => cut.Find("[data-testid=sgp-limit]").GetAttribute("data-over").Should().Be("4"));
        cut.Find("[data-testid=sgp-limit]").TextContent.Should().StartWith("Grense: høyst 300 scenarioer per testplan. 4 scenarioer over grensen tas ikke med");
        cut.Find("[data-testid=sgp-advanced]").HasAttribute("open").Should().BeFalse();
        cut.Find("[data-testid=mt-new-plan-create]").Click();
        cut.WaitForAssertion(() => _requests.Should().ContainSingle());
        _requests[0].CandidateIds.Should().Equal(["s1"], "exactly the previewed scenarios");
        _requests[0].DiscoveryId.Should().Be("disc-1");
    }

    // ── Lag E2E-testplan: scope and candidate policy, exact preview → create ─────────────────────────────────────

    [Fact]
    public void E2E_scope_and_candidate_policy_are_sent_with_the_preview_and_the_plan_takes_exactly_that_preview()
    {
        Setup();
        var cut = Open("manual-testing/plans?create=e2e");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-create]").HasAttribute("disabled").Should().BeFalse());
        _asked[^1].PresetIds.Should().BeEmpty("the whole project by default");
        cut.FindAll("[data-testid=mt-e2e-scope] option").Select(o => o.TextContent).Should().Equal("Hele prosjektet (alle moduler)", "Testpakke Reiser", "Modul Loans");

        cut.Find("[data-testid=mt-e2e-candidates]").Change(false);
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-create]").TextContent.Trim().Should().Be("Opprett E2E-testplan (Manuell E2E, 1 scenario)"));
        _asked[^1].Options.IncludeE2ECandidates.Should().BeFalse();

        cut.Find("[data-testid=mt-e2e-scope]").Change(Module.Id);
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-panel]").GetAttribute("data-scope").Should().Be(Module.Id));
        _asked[^1].PresetIds.Should().Equal(Module.Id);
        _asked[^1].Options.Should().Be(SuggestedPlanOptions.E2EPlan(SuggestedE2EMethod.Manual) with { IncludeE2ECandidates = false }, "the one E2E evaluation with the form's policies");
        cut.Find("[data-testid=mt-e2e-count][data-method=Manual]").TextContent.Should().Be("1 E2E-scenario tas med", "the counts are the chosen scope's");

        cut.Find("[data-testid=mt-e2e-create]").Click();
        cut.WaitForAssertion(() => _requests.Should().ContainSingle());
        _requests[0].CandidateIds.Should().Equal(["f3"], "exactly the shown preview of the chosen scope");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-reach]").TextContent.Should().Be("Alle moduler – E2E-scenarioer: Manuell E2E 2 · Teknisk E2E 1 · Begge 3.",
            "the line under the action stays the whole project's, never the scope's"));
    }

    // ── Fidelity audit (2026-12-02): a plan of «Begge» cases is not «technical» alone ────────────────────────────────────────────────────────

    private static DiscoveredScenario Flow(string id, string capability, ScenarioCandidateType type) => new()
    {
        CandidateId = id, ProjectKey = "library", CapabilityId = capability, Type = type, Title = $"Flow {id}", SourceIdentity = "tss-" + id,
        CanonicalKey = capability == ScenarioOwnership.IntegrationJourneys ? $"journey:pack:j:{id}" : $"guide:{id}",
        Steps = [new DiscoveredStep($"Start {id}", null)], ExpectedBehaviour = $"Outcome {id}",
        Evidence = [new CandidateEvidenceRef("source", $"Library/{id}")],
    };

    [Fact]
    public void A_plans_technical_line_names_technical_only_cases_apart_from_cases_tested_both_ways()
    {
        Setup();
        var guide = Flow("guide", ScenarioOwnership.SystemGuide, ScenarioCandidateType.BusinessE2E);
        var journey = Flow("jr", ScenarioOwnership.IntegrationJourneys, ScenarioCandidateType.Integration);
        var (g, j) = (TestWorkClassifier.Classify(guide), TestWorkClassifier.Classify(journey));
        (g.ManualDefault, g.TechnicalDefault, j.ManualDefault, j.TechnicalDefault).Should().Be((true, true, false, true), "fixture premise: the guide flow is «Begge», the journey Teknisk");
        _api.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingOverview
        {
            ProjectKey = "library",
            Cases = [new OverviewCase { PlanId = PlanId, CaseId = "c-guide", Title = "Guide", ScenarioIdentity = "tss-guide" },
                     new OverviewCase { PlanId = PlanId, CaseId = "c-jr", Title = "Journey", ScenarioIdentity = "tss-jr" }],
        }, (string?)null));
        _api.Setup(x => x.TechnicalDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ScenarioDiscoveryResult { DiscoveryId = "d", ProjectKey = "library", Candidates = [guide, journey] }, (string?)null));
        var cut = Open();

        cut.WaitForAssertion(() => cut.Find($"[data-testid=mt-plan][data-plan='{PlanId}'] [data-testid=mt-plan-technical]"));
        var line = cut.Find($"[data-testid=mt-plan][data-plan='{PlanId}'] [data-testid=mt-plan-technical]");
        (line.GetAttribute("data-technical"), line.GetAttribute("data-both")).Should().Be(("1", "1"));
        line.TextContent.Should().StartWith("1 teknisk og 1 både manuelle og tekniske (Begge) testtilfeller", "a «Begge» case is not called technical alone");
    }

    [Fact]
    public void Scenarios_over_the_plan_limit_are_said_with_their_count_before_anything_is_created()
    {
        Setup(overLimit: 12);
        var cut = Open("manual-testing/plans?create=e2e");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-e2e-limit]").GetAttribute("data-over").Should().Be("12"));
        cut.Find("[data-testid=mt-e2e-limit]").TextContent.Should().Contain("12 scenarioer over grensen tas ikke med");
        cut.Find("[data-testid=mt-e2e-count][data-method=Manual]").TextContent.Should().Contain("12 over grensen");
    }
}
