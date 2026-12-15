using BirkNext.TestEvidence;
using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using BirkNext.Web.Services.ProjectEvidence;
using BirkNext.Web.Models;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Utviklertestgjennomgang (2026-12-02): a REVIEW page, not a test plan. Compact groups; an opened group says what the developer tests check, what is
/// unknown, at most two questions, and records the reviewer's decision with a rationale; clarifications with an owner; a finding becomes a draft case
/// in an ordinary plan only after a decision.
/// </summary>
public sealed class ManualTestingDeveloperReviewTests : BunitContext
{
    private static readonly Guid Snapshot = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private static readonly Guid ReviewId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid OrdinaryPlan = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private readonly Mock<IDeveloperTestReviewApiService> _api = new();
    private readonly Mock<ITestPlanSuggestionsApiService> _plans = new();

    private static DevReviewGroup Group(string id, string name, string module, DevReviewPriority priority, params DevReviewQuestion[] questions) => new()
    {
        GroupId = id, Module = module, Project = $"M2LB.{module}.Tests", ClassName = name.Replace(" ", ""), DisplayName = name, Tests = 12, Analyzed = 12, Priority = priority,
        Questions = [.. questions], Facts = ["12 utviklertester i testklassen X.", "Simulerte avhengigheter: MockPersonService."],
        Unknowns = ["Om testene har kjørt og bestått, vises ikke her: dette er kildebevis, ikke kjøringer."], EvidenceFingerprint = "fp-" + id, GroupingBasis = "Testklassen X",
        Track = DevReviewTrack.Manual, TrackReason = "Gjelder et skjermbilde brukerne ser (komponenttest).", Title = "Skjermbilde: " + name + " — " + module,
        About = ["Dette gjelder et skjermbilde i " + module + "."], AboutBasis = "begrepslisten",
        Known = ["Det finnes 12 utviklertester for dette.", "Testene bruker simulerte versjoner av andre deler av systemet, ikke de ekte."],
        Meaning = "Dette er noe brukerne ser.", NextStep = "Vurder om skjermbildet er prøvd med ekte data og riktige tilganger.", SuggestedStatus = DevReviewStatus.ManualTestProposed,
        PlainQuestions = ["Er skjermbildet prøvd sammen med de ekte tjenestene og med riktige brukertilganger?"],
    };

    private static DevReviewQuestion Q(string rule, string text) => new(rule, 1, text, "Fordi …", ["evidence"], "Begrensning");

    private static readonly DevReviewGroup Reports = Group("g1", "Skole › Received reports page", "Frontend", DevReviewPriority.Medium,
        Q("DEV-005", "Er den sammenhengende arbeidsflyten verifisert i et integrert testmiljø?"), Q("DEV-004", "Er integrasjonen mot den faktiske avhengigheten verifisert andre steder?"),
        Q("DEV-013", "Er relevant tilgangskontroll tilstrekkelig verifisert?"));
    private static readonly DevReviewGroup Hendelse = Group("g2", "End to end", "HendelseService", DevReviewPriority.High, Q("DEV-015", "Testen er merket ende-til-ende …")) with
    {
        Track = DevReviewTrack.Technical, Title = "Ende-til-ende (teknisk): End to end — HendelseService", SuggestedStatus = DevReviewStatus.TechnicalTestProposed,
    };

    private static DevReviewPlanView View(params DevReviewPlanGroupState[] groups) =>
        new(ReviewId, "Utviklertestgjennomgang – M2LB", 4, "library", new DevReviewPlanContent { SnapshotId = Snapshot }, new DevReviewModel { Groups = [Reports, Hendelse] },
            [.. groups], DateTimeOffset.UtcNow, "anna");

    private static DevReviewPlanGroupState State(DevReviewGroup g, DevReviewDecision? decision = null, bool reassess = false, List<DevReviewClarification>? clarifications = null) =>
        new(new DevReviewPlanGroup(g.GroupId, g.Module, g.DisplayName, g.Tests, g.EvidenceFingerprint), g, decision, reassess, reassess ? "Testene er endret siden vurderingen." : null, [], clarifications ?? [],
            decision is null ? [] : [decision]);

    private void Setup(DevReviewPlanView? view = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        var package = new ProjectEvidencePackage("import-lib", "Library", "lib.zip", "sha", DateTimeOffset.UnixEpoch, Snapshot, [], new Dictionary<WorkspaceArtifactType, int>(), 0, [], [], [], null);
        var evidence = new Mock<IProjectEvidenceService>();
        evidence.Setup(e => e.Peek(It.IsAny<string?>())).Returns(new ProjectEvidenceView(null, null, null, null, [], [], [package], []));
        Services.AddSingleton(evidence.Object);
        var explorer = new Mock<IArtifactExplorerContext>();
        explorer.SetupGet(e => e.CurrentScope).Returns("import:import-lib");
        Services.AddSingleton(explorer.Object);
        var summary = new TestPlanDraftSummary(OrdinaryPlan, "project:library", "Ordinær testplan", null, 2, 3, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow);
        _plans.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = [summary] }, (string?)null));
        _plans.Setup(x => x.DraftAsync(OrdinaryPlan, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanDraft { Id = OrdinaryPlan, ProjectKey = "library", GuideKey = "project:library", PlanName = "Ordinær testplan", Revision = 2 }, (string?)null));
        Services.AddSingleton(_plans.Object);
        _api.Setup(x => x.PreviewAsync("library", Snapshot, null, It.IsAny<CancellationToken>())).ReturnsAsync((new DevReviewModel
        {
            SnapshotId = Snapshot, Declarations = 24, Analyzed = 24, Groups = [Reports, Hendelse],
            Modules = [new("Frontend", 1, 12, 0, 1), new("HendelseService", 1, 12, 1, 0)],
        }, (string?)null));
        _api.Setup(x => x.PlansAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync(([], (string?)null));
        if (view is not null) _api.Setup(x => x.PlanAsync(ReviewId, Snapshot, It.IsAny<CancellationToken>())).ReturnsAsync((view, (string?)null));
        Services.AddSingleton(_api.Object);
    }

    private IRenderedComponent<ManualTestingDeveloperReview> Open(string url)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var cut = Render<ManualTestingDeveloperReview>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dtr-loading]").Should().BeEmpty());
        return cut;
    }

    [Fact]
    public void The_create_view_previews_the_groups_by_module_and_creates_a_review_not_a_test_plan()
    {
        Setup();
        _api.Setup(x => x.CreateAsync(It.IsAny<CreateDevReviewPlanRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((View(State(Reports)), (string?)null));
        Services.GetRequiredService<NavigationManager>().NavigateTo("technical-testing/plans?tab=utviklertester");
        var cut = Render<ManualTestingDeveloperReview>(p => p.Add(x => x.Embedded, true)); // the start is Testplaner's second tab
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dtr-loading]").Should().BeEmpty());
        cut.Find("[data-testid=dtr-preview-summary]").TextContent.Should().Contain("24").And.Contain("2").And.Contain("grupper");
        cut.FindAll("[data-testid=dtr-page]").Should().BeEmpty("embedded: no page heading of its own");
        cut.FindAll("h1").Should().BeEmpty();
        cut.FindAll("[data-testid=dtr-module]").Select(m => m.GetAttribute("data-module")).Should().Equal("Frontend", "HendelseService");
        cut.Find("[data-testid=dtr-module][data-module=Frontend]").Change(true);
        cut.Find("[data-testid=dtr-preview-count]").TextContent.Should().Contain("1").And.Contain("grupper");
        cut.Find("[data-testid=dtr-create-submit]").Click();
        _api.Verify(x => x.CreateAsync(It.Is<CreateDevReviewPlanRequest>(r => r.ProjectKey == "library" && r.SnapshotId == Snapshot && r.Modules!.SequenceEqual(new[] { "Frontend" })), It.IsAny<CancellationToken>()));
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith($"technical-testing/developer-review?plan={ReviewId}");
    }

    [Fact]
    public void Groups_are_compact_and_an_opened_group_speaks_plainly_with_the_technical_evidence_folded()
    {
        Setup(View(State(Reports), State(Hendelse)));
        var cut = Open($"manual-testing/developer-review?plan={ReviewId}");
        // 2026-12-07: the review is Technical Testing's, so it opens on «Teknisk vurdering»; the user-facing groups are one tab away.
        cut.FindAll("[data-testid=dtr-group]").Select(g => g.GetAttribute("data-group")).Should().Equal(["g2"]);
        cut.FindAll("[data-testid=dtr-detail]").Should().BeEmpty("collapsed by default");
        cut.Find("[data-testid=dtr-track][data-track=Manual]").TextContent.Should().Contain("Brukernær (manuell)").And.Contain("1");
        cut.Find("[data-testid=dtr-track][data-track=Technical]").TextContent.Should().Contain("Teknisk vurdering").And.Contain("1");
        cut.Find("[data-testid=dtr-track][data-track=Manual]").Click();
        cut.Find("[data-testid=dtr-group] .dtr-group-name").TextContent.Should().Be("Skjermbilde: Skole › Received reports page — Frontend");
        cut.Find("[data-testid=dtr-group] .dtr-group-class").TextContent.Should().Be("Skole›Receivedreportspage · Frontend", "the class name small under the Norwegian title");

        cut.Find("[data-testid=dtr-group][data-group=g1] [data-testid=dtr-group-toggle]").Click();
        cut.Find("[data-testid=dtr-about]").TextContent.Should().Contain("Hva handler dette om?").And.Contain("skjermbilde");
        cut.Find("[data-testid=dtr-known]").TextContent.Should().Contain("simulerte versjoner").And.NotContain("MockPersonService", "type names stay in the evidence");
        cut.Find("[data-testid=dtr-meaning]").TextContent.Should().Contain("Hva betyr dette for testingen?").And.NotContain("manuell tester");
        cut.FindAll("[data-testid=dtr-plain-question]").Should().HaveCount(1);
        cut.Find("[data-testid=dtr-next]").TextContent.Should().Contain("ekte data");
        cut.Find("[data-testid=dtr-suggested]").TextContent.Should().Contain("Foreslå manuell test");
        cut.Find("[data-testid=dtr-status][data-status=ManualTestProposed]").HasAttribute("checked").Should().BeTrue("the suggestion is preselected");
        var evidence = cut.Find("[data-testid=dtr-evidence]");
        evidence.HasAttribute("open").Should().BeFalse("the technical details only when asked for");
        evidence.QuerySelector("[data-testid=dtr-facts]")!.TextContent.Should().Contain("MockPersonService", "the technical facts are in the evidence");
        evidence.QuerySelectorAll("[data-testid=dtr-question]").Select(q => q.GetAttribute("data-rule")).Should().Equal("DEV-005", "DEV-004", "DEV-013");

        cut.Find("[data-testid=dtr-track][data-track=Technical]").Click();
        cut.FindAll("[data-testid=dtr-group]").Select(g => g.GetAttribute("data-group")).Should().Equal(["g2"]);
    }

    [Fact]
    public void The_evidence_disclosure_follows_the_reported_state_and_a_render_echo_changes_nothing()
    {
        // 2026-12-13 flicker rule: the browser also fires «toggle» when a render writes «open». The handler used to flip, so an echo (or a
        // details element the browser kept open across a group change) turned into the opposite state and loaded the evidence again.
        Setup(View(State(Reports), State(Hendelse)));
        _api.Setup(x => x.GroupAsync("library", Snapshot, "g1", 0, 50, It.IsAny<CancellationToken>())).ReturnsAsync(((DevReviewGroupPage?)null, (string?)null));
        var cut = Open($"manual-testing/developer-review?plan={ReviewId}");
        cut.Find("[data-testid=dtr-track][data-track=Manual]").Click();
        cut.Find("[data-testid=dtr-group][data-group=g1] [data-testid=dtr-group-toggle]").Click();

        void Report(bool open) => cut.InvokeAsync(() => cut.Find("[data-testid=dtr-evidence]").TriggerEventAsync("ondetailstoggle", new BirkNext.Ui.DetailsToggleEventArgs { Open = open })).GetAwaiter().GetResult();
        Report(true);
        cut.Find("[data-testid=dtr-evidence]").HasAttribute("open").Should().BeTrue("the user opened it");
        Report(true); // the echo of the render that wrote «open»
        cut.Find("[data-testid=dtr-evidence]").HasAttribute("open").Should().BeTrue("an echo of the same state must not close it");
        _api.Verify(x => x.GroupAsync("library", Snapshot, "g1", 0, 50, It.IsAny<CancellationToken>()), Times.Once());
        Report(false);
        cut.Find("[data-testid=dtr-evidence]").HasAttribute("open").Should().BeFalse("the user closed it");
        Report(false); // echo again
        _api.Verify(x => x.GroupAsync("library", Snapshot, "g1", 0, 50, It.IsAny<CancellationToken>()), Times.Once(), "closing never loads");
    }

    [Fact]
    public void A_decision_needs_a_rationale_and_is_recorded_with_its_status_never_passed_or_failed()
    {
        var decided = new DevReviewDecision { GroupId = "g1", Status = DevReviewStatus.PossibleGap, Rationale = "Tilgang er ikke testet mot ekte tjeneste", Reviewer = "anna", At = DateTimeOffset.UtcNow };
        Setup(View(State(Reports), State(Hendelse)));
        _api.Setup(x => x.DecideAsync(ReviewId, It.IsAny<DevReviewDecisionRequest>(), Snapshot, It.IsAny<CancellationToken>()))
            .ReturnsAsync((View(State(Reports, decided), State(Hendelse)), (string?)null));
        var cut = Open($"manual-testing/developer-review?plan={ReviewId}");
        cut.Find("[data-testid=dtr-track][data-track=Manual]").Click();
        cut.Find("[data-testid=dtr-group][data-group=g1] [data-testid=dtr-group-toggle]").Click();
        cut.FindAll("[data-testid=dtr-status]").Select(s => s.GetAttribute("data-status")).Should().Equal(
            ["NoFurtherTest", "TechnicalTestProposed", "ManualTestProposed", "NeedsClarification"], "the everyday choices; the rare ones are behind «Mer»");
        cut.FindAll(".dtr-choice-when").Should().HaveCount(4).And.OnlyContain(w => w.TextContent.StartsWith("Bruk når:"));
        cut.Find("[data-testid=dtr-more]").Click();
        cut.FindAll("[data-testid=dtr-status]").Select(s => s.GetAttribute("data-status")).Should().Equal(
            "NoFurtherTest", "TechnicalTestProposed", "ManualTestProposed", "NeedsClarification", "PossibleGap", "NotRelevant");
        cut.Find("[data-testid=dtr-page]").TextContent.Should().NotContain("Bestått").And.NotContain("Feilet");
        cut.Find("[data-testid=dtr-status][data-status=PossibleGap]").Change(true);
        cut.Find("[data-testid=dtr-save]").HasAttribute("disabled").Should().BeTrue("a rationale is required");
        cut.Find("[data-testid=dtr-save-why]").TextContent.Should().Contain("begrunnelse");
        cut.Find("[data-testid=dtr-rationale]").Input("Tilgang er ikke testet mot ekte tjeneste");
        cut.Find("[data-testid=dtr-save]").Click();
        _api.Verify(x => x.DecideAsync(ReviewId, It.Is<DevReviewDecisionRequest>(r => r.GroupId == "g1" && r.Status == DevReviewStatus.PossibleGap && r.BaseRevision == 4), Snapshot, It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=dtr-group][data-group=g1]").GetAttribute("data-status").Should().Be("PossibleGap");
        cut.Find("[data-testid=dtr-sum-gaps]").TextContent.Should().Contain("1 mulige dekningshull");
    }

    [Fact]
    public void A_clarification_names_who_answers_and_a_follow_up_needs_a_finding_first()
    {
        Setup(View(State(Reports), State(Hendelse)));
        _api.Setup(x => x.AddClarificationAsync(ReviewId, It.IsAny<DevReviewClarificationRequest>(), Snapshot, It.IsAny<CancellationToken>()))
            .ReturnsAsync((View(State(Reports, clarifications: [new DevReviewClarification { Id = "c1", GroupId = "g1", Question = "Brukes ekte PersonService i QA?", Owner = "utvikler" }]), State(Hendelse)), (string?)null));
        var cut = Open($"manual-testing/developer-review?plan={ReviewId}");
        cut.Find("[data-testid=dtr-track][data-track=Manual]").Click();
        cut.Find("[data-testid=dtr-group][data-group=g1] [data-testid=dtr-group-toggle]").Click();
        cut.Find("[data-testid=dtr-followup-why]").TextContent.Should().Contain("Registrer først");
        cut.FindAll("[data-testid=dtr-followup-form]").Should().BeEmpty("no draft case before a finding");
        cut.Find("[data-testid=dtr-clarification-question]").Input("Brukes ekte PersonService i QA?");
        cut.Find("[data-testid=dtr-clarification-owner]").Input("utvikler");
        cut.Find("[data-testid=dtr-clarification-add]").Click();
        _api.Verify(x => x.AddClarificationAsync(ReviewId, It.Is<DevReviewClarificationRequest>(r => r.Owner == "utvikler" && r.GroupId == "g1"), Snapshot, It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=dtr-clarification]").TextContent.Should().Contain("svarer: utvikler");
    }

    [Fact]
    public void A_finding_becomes_a_draft_case_in_an_ordinary_plan_and_a_changed_group_asks_for_a_new_review()
    {
        var gap = new DevReviewDecision { GroupId = "g1", Status = DevReviewStatus.PossibleGap, Rationale = "Mangler", Reviewer = "anna", At = DateTimeOffset.UtcNow };
        Setup(View(State(Reports, gap, reassess: true), State(Hendelse)));
        _api.Setup(x => x.FollowUpAsync(ReviewId, It.IsAny<DevReviewFollowUpRequest>(), Snapshot, It.IsAny<CancellationToken>()))
            .ReturnsAsync((View(State(Reports, gap) with { FollowUps = [new("g1", OrdinaryPlan, "manual-1", "Manual", "Rapportliste med ekte tjenester", "anna", DateTimeOffset.UtcNow)] }, State(Hendelse)), (string?)null));
        var cut = Open($"manual-testing/developer-review?plan={ReviewId}");
        cut.Find("[data-testid=dtr-track][data-track=Manual]").Click();
        cut.Find("[data-testid=dtr-group][data-group=g1] [data-testid=dtr-group-reassess]").TextContent.Should().Contain("Trenger ny vurdering");
        cut.Find("[data-testid=dtr-group][data-group=g1] [data-testid=dtr-group-toggle]").Click();
        cut.Find("[data-testid=dtr-reassess-why]").TextContent.Should().Contain("er beholdt", "the earlier decision is kept");
        cut.Find("[data-testid=dtr-followup-plan]").Change(OrdinaryPlan.ToString());
        cut.Find("[data-testid=dtr-followup-title]").Input("Rapportliste med ekte tjenester");
        cut.Find("[data-testid=dtr-followup-create]").Click();
        _api.Verify(x => x.FollowUpAsync(ReviewId, It.Is<DevReviewFollowUpRequest>(r => r.TargetPlanId == OrdinaryPlan && r.TargetPlanRevision == 2 && r.Kind == "Manual" && r.Title == "Rapportliste med ekte tjenester"), Snapshot, It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=dtr-followup]").TextContent.Should().Contain("manuelt testtilfelle, utkast");
    }

    /// <summary>2026-12-07 redesign: accepting the suggestion is one click with a written rationale, and the next group still to decide opens.</summary>
    [Fact]
    public void Godta_forslaget_saves_the_suggestion_with_its_rationale_and_opens_the_next_group()
    {
        var accepted = new DevReviewDecision { GroupId = "g1", Status = DevReviewStatus.ManualTestProposed, Rationale = "x", Reviewer = "anna", At = DateTimeOffset.UtcNow };
        var other = Group("g3", "Skole › Send report page", "Frontend", DevReviewPriority.Normal);
        Setup(View(State(Reports), State(other), State(Hendelse)));
        _api.Setup(x => x.DecideAsync(ReviewId, It.IsAny<DevReviewDecisionRequest>(), Snapshot, It.IsAny<CancellationToken>()))
            .ReturnsAsync((View(State(Reports, accepted), State(other), State(Hendelse)), (string?)null));
        var cut = Open($"technical-testing/developer-review?plan={ReviewId}");
        cut.Find("[data-testid=dtr-progress]").TextContent.Should().Contain("0").And.Contain("av 3 vurdert");
        cut.Find("[data-testid=dtr-track][data-track=Manual]").Click();
        cut.Find("[data-testid=dtr-next-open]").Click();
        cut.Find("[data-testid=dtr-group][data-group=g1]").ClassList.Should().Contain("is-open", "«Start med første» opens the first group to decide");
        cut.Find("[data-testid=dtr-rationale]").GetAttribute("placeholder").Should().Contain("forslagets begrunnelse", "no own words needed for the suggestion");
        cut.Find("[data-testid=dtr-save]").HasAttribute("disabled").Should().BeFalse();

        cut.Find("[data-testid=dtr-accept]").Click();
        _api.Verify(x => x.DecideAsync(ReviewId, It.Is<DevReviewDecisionRequest>(r => r.GroupId == "g1" && r.Status == DevReviewStatus.ManualTestProposed
            && r.Rationale!.StartsWith("Godtok forslaget «Foreslå manuell test».") && r.Rationale.Contains("ekte data")), Snapshot, It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=dtr-group][data-group=g3]").ClassList.Should().Contain("is-open", "the next group to decide opens");
        cut.Find("[data-testid=dtr-message]").TextContent.Should().Contain("Forslaget er godtatt");
        cut.Find("[data-testid=dtr-progress]").TextContent.Should().Contain("1").And.Contain("av 3 vurdert");
        cut.Find("[data-testid=dtr-progress] .ui-progress[role=progressbar]").GetAttribute("aria-valuetext").Should().Be("1 av 3 vurdert");

        cut.Find("[data-testid=dtr-status][data-status=NoFurtherTest]").Change(true);
        cut.Find("[data-testid=dtr-save]").HasAttribute("disabled").Should().BeTrue("another choice than the suggestion needs the reviewer's own words");
        cut.Find("[data-testid=dtr-save-why]").TextContent.Should().Contain("noe annet enn forslaget");
    }

    [Fact]
    public void Status_chips_filter_the_cards_and_a_weak_requirement_link_can_be_dismissed()
    {
        var gap = new DevReviewDecision { GroupId = "g1", Status = DevReviewStatus.PossibleGap, Rationale = "Mangler", Reviewer = "anna", At = DateTimeOffset.UtcNow };
        var linked = Hendelse with { AboutBasis = "kravet FR-012", About = ["**FR-012**: Systemet skal varsle saksbehandler. Varselet skal komme innen 5 minutter."] };
        Setup(View(State(Reports, gap), State(linked)));
        var cut = Open($"technical-testing/developer-review?plan={ReviewId}");
        cut.Find("[data-testid=dtr-track][data-track=All]").Click();
        cut.FindAll("[data-testid=dtr-filter-status]").Should().BeEmpty("one filter for status: the chips");
        cut.Find("[data-testid=dtr-sum-gaps]").Click();
        cut.FindAll("[data-testid=dtr-group]").Select(g => g.GetAttribute("data-group")).Should().Equal(["g1"]);
        cut.Find("[data-testid=dtr-sum-gaps]").GetAttribute("aria-pressed").Should().Be("true");
        cut.Find("[data-testid=dtr-chip-clear]").Click();
        cut.FindAll("[data-testid=dtr-group]").Should().HaveCount(2);

        cut.Find("[data-testid=dtr-group][data-group=g2] [data-testid=dtr-group-toggle]").Click();
        cut.Find("[data-testid=dtr-about-text]").TextContent.Should().Contain("FR-012: Systemet skal varsle saksbehandler.").And.NotContain("**").And.NotContain("5 minutter");
        cut.Find("[data-testid=dtr-about-more]").Click();
        cut.Find("[data-testid=dtr-about-text]").TextContent.Should().Contain("innen 5 minutter");
        cut.Find("[data-testid=dtr-requirement-link]").TextContent.Should().Be("Svak kobling til krav");
        cut.Find("[data-testid=dtr-irrelevant-link]").Click();
        cut.Find("[data-testid=dtr-status][data-status=NotRelevant]").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=dtr-rationale]").GetAttribute("value").Should().StartWith("Koblingen til kravet er ikke relevant");
    }

    [Fact]
    public void The_create_view_picks_modules_with_Alle_and_Ingen_and_a_saved_review_continues()
    {
        Setup();
        _api.Setup(x => x.PlansAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync(([new DevReviewPlanSummary(ReviewId, "Gjennomgang A", 3, 10, 4, 1, 0, DateTimeOffset.UtcNow)], (string?)null));
        Services.GetRequiredService<NavigationManager>().NavigateTo("technical-testing/plans?tab=utviklertester");
        var cut = Render<ManualTestingDeveloperReview>(p => p.Add(x => x.Embedded, true));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dtr-loading]").Should().BeEmpty());
        cut.Find("[data-testid=dtr-modules-chosen]").TextContent.Should().Be("ingen valgt = alle");
        cut.Find("[data-testid=dtr-modules-all]").Click();
        cut.FindAll("[data-testid=dtr-module]").Should().OnlyContain(m => m.HasAttribute("checked"));
        cut.Find("[data-testid=dtr-modules-chosen]").TextContent.Should().Be("2 av 2 valgt");
        cut.Find("[data-testid=dtr-modules-none]").Click();
        cut.FindAll("[data-testid=dtr-module]").Should().OnlyContain(m => !m.HasAttribute("checked"));
        cut.Find("[data-testid=dtr-name]").Should().NotBeNull("the review can be named");
        cut.Find("[data-testid=dtr-plan-open]").TextContent.Should().Be("Fortsett");
        cut.Find("[data-testid=dtr-plan]").TextContent.Should().Contain("4 av 10 vurdert");
        // 2026-12-13: the review's progress is the neutral kit ProgressBar (not the Bestått green), with its numbers for screen readers.
        var bar = cut.Find("[data-testid=dtr-plan-progress]");
        (bar.GetAttribute("role"), bar.GetAttribute("aria-valuenow"), bar.GetAttribute("aria-valuemax"), bar.GetAttribute("aria-valuetext"), bar.GetAttribute("data-tone"))
            .Should().Be(("progressbar", "4", "10", "4 av 10 vurdert", "None"));
        bar.ClassList.Should().Contain("ui-progress").And.Contain("ui-color-accent");
    }

    /// <summary>
    /// 2026-12-03: Testplaner has two tabs in the Finn og forstå style — «Testplaner» (default) and «Utviklertestgjennomgang». The review starts in
    /// the second tab (no separate button); the tab is in the address, a switch is a history entry, and each tab keeps its own choices.
    /// 2026-12-06 (user): the tabs are Technical Testing → Testplaner's; Manual Testing → Testplaner has none, and its old address sends there.
    /// </summary>
    [Fact]
    public void Manual_Testing_Testplaner_has_no_review_tab_and_its_old_address_opens_Technical_Testing()
    {
        Setup();
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("manual-testing/plans");
        var cut = Render<ManualTesting>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans-body]"));
        cut.FindAll("[data-testid^=mt-plans-tab-]").Should().BeEmpty();
        cut.Markup.Should().NotContain("Utviklertestgjennomgang");
        nav.NavigateTo("manual-testing/plans?tab=utviklertester");
        cut.WaitForAssertion(() => nav.Uri.Should().EndWith("technical-testing/plans?tab=utviklertester"));
    }

    [Fact]
    public void Testplaner_has_three_tabs_and_the_review_starts_in_the_second()
    {
        Setup();
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("technical-testing/plans");
        var cut = Render<TechnicalTestingPlans>();
        // 2026-12-15 (ReadinessPage migration): the kit tabs of the page template (mt-plans-tab-<key>, data-key).
        cut.WaitForAssertion(() => cut.FindAll("[data-testid^=mt-plans-tab-]").Should().HaveCount(3));
        cut.Find("[data-testid=mt-plans-views]").ClassList.Should().Contain("ui-tabs", "the kit tabs");
        cut.FindAll("[data-testid^=mt-plans-tab-]").Select(t => (t.GetAttribute("data-key"), t.TextContent.Trim(), t.GetAttribute("aria-selected")))
            .Should().Equal(("testplaner", "Testplaner", "true"), ("utviklertester", "Utviklertestgjennomgang", "false"), ("kildesjekk-graphql", "Kildesjekk GraphQL", "false"));   // 2026-12-09: + Kildesjekk GraphQL
        cut.Markup.Should().NotContain("Gjennomgå utviklertester", "no second way into the review");
        cut.FindAll("[data-testid=mt-tabpanel][data-tab=utviklertester]").Should().BeEmpty("the developer tests are read only when the tab is opened");
        _api.Verify(x => x.PreviewAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>?>(), It.IsAny<CancellationToken>()), Times.Never);

        cut.Find("[data-testid=mt-plans-tab-utviklertester]").Click();
        nav.Uri.Should().EndWith("technical-testing/plans?tab=utviklertester");
        cut.WaitForAssertion(() => cut.Find("[data-testid=dtr-create]"));
        var review = cut.Find("[data-testid=mt-tabpanel][data-tab=utviklertester]");
        review.HasAttribute("hidden").Should().BeFalse();
        cut.Find("[data-testid=mt-plans-lead]").TextContent.Should().Contain("De tekniske testplanene", "one purpose line for the page, no second lede in the tab");
        review.QuerySelector("h1").Should().BeNull("the page has one heading");
        cut.Find("[data-testid=mt-tabpanel][data-tab=testplaner]").HasAttribute("hidden").Should().BeTrue();
        cut.Find("[data-testid=mt-plans-tab-utviklertester]").GetAttribute("aria-selected").Should().Be("true");
        cut.Find("[data-testid=dtr-module][data-module=Frontend]").Change(true);

        cut.Find("[data-testid=mt-plans-tab-testplaner]").Click();
        nav.Uri.Should().EndWith("technical-testing/plans");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-tabpanel][data-tab=utviklertester]").HasAttribute("hidden").Should().BeTrue());
        cut.Find("[data-testid=mt-tabpanel][data-tab=testplaner]").HasAttribute("hidden").Should().BeFalse();

        nav.NavigateTo("technical-testing/plans?tab=utviklertester"); // Back
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-tabpanel][data-tab=utviklertester]").HasAttribute("hidden").Should().BeFalse());
        cut.Find("[data-testid=dtr-module][data-module=Frontend]").HasAttribute("checked").Should().BeTrue("the tab keeps its own choices");
        _api.Verify(x => x.PreviewAsync("library", Snapshot, null, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public void The_review_page_without_a_review_sends_to_the_tab_and_a_review_links_back_to_it()
    {
        Setup(View(State(Reports)));
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("technical-testing/developer-review");
        Render<ManualTestingDeveloperReview>();
        nav.Uri.Should().EndWith("technical-testing/plans?tab=utviklertester");

        var cut = Open($"technical-testing/developer-review?plan={ReviewId}");
        cut.Find("[data-testid=dtr-back]").GetAttribute("href").Should().Be("technical-testing/plans?tab=utviklertester");
        var planMenu = File.ReadAllText(Path.Combine(Repo(), "frontend", "BirkNext.Web", "Pages", "ManualTestingPlan.razor"));
        planMenu.Should().NotContain("data-testid=\"mtp-devreview\"", "2026-12-08: the review is reached from Testplaner, not from one plan's menu");
        TechnicalTestingPresentation.DeveloperReviewTabRoute.Should().Be("technical-testing/plans?tab=utviklertester");

        // 2026-12-06: an old manual-testing link to one review opens it in Technical Testing.
        nav.NavigateTo($"manual-testing/developer-review?plan={ReviewId}");
        Render<ManualTestingDeveloperReview>();
        nav.Uri.Should().EndWith($"technical-testing/developer-review?plan={ReviewId}");
    }

    private static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "frontend", "BirkNext.Web"))) return dir.FullName;
        throw new DirectoryNotFoundException();
    }
}
