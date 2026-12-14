using System.Net;
using Bunit;
using BirkNext.Integrations;
using BirkNext.Web.Models;
using BirkNext.Web.Components;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Components;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-11: the Skolenærvær tab of Integration Quality Review (the former Skolenærvær Testing page, migrated). The Skolenærvær pack is the reference test pack's page, rendered from the pack's generic descriptor: one grouped navigation (Overview ·
/// Journeys · Verify · History), one view at a time (?tab=). Without a Target Environment it reports Not ready and calls no environment-scoped
/// API. With one, it summarizes the shared engines' own readiness — every status naming its dimension — groups blockers by their category
/// metadata, hands Utdanningsdata off to the shared Active Event tests, embeds the shared journey panel only as a nav-less view, and reads the
/// canonical Integration Quality Review evidence binding instead of choosing a snapshot.
/// </summary>
public sealed class SkoleNaervaerPackTests : BunitContext
{
    private readonly Mock<IIntegrationCatalogApiService> _integrations = new();
    private readonly FakeJourneys _journeys = new();
    private FrontendAnalysisContext _context = new();

    public SkoleNaervaerPackTests()
    {
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).ReturnsAsync(() => _context);
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(_integrations.Object);
        Services.AddSingleton<IIntegrationJourneysApiService>(_journeys);
        Services.AddSingleton(new Mock<IWorkspaceSessionService>().Object);
        Services.AddSingleton(new Mock<IReportExportService>().Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private void WithTarget(params IntegrationEvidenceBinding[] bindings)
    {
        _context = new FrontendAnalysisContext { ActiveProfile = new FrontendAnalysisProfile { Id = "dev", Name = "DEV" } };
        _integrations.Setup(a => a.GetCatalogAsync(It.IsAny<FrontendAnalysisProfile>(), It.IsAny<CancellationToken>())).ReturnsAsync(new IntegrationCatalog());
        _integrations.SetupSourceSnapshots([], "dev");
        _integrations.Setup(a => a.ListEvidenceBindingsAsync("dev", It.IsAny<CancellationToken>())).ReturnsAsync(bindings);
    }

    private IRenderedComponent<SkoleNaervaerPack> Open(string? tab = null)
    {
        if (tab is not null) Services.GetRequiredService<NavigationManager>().NavigateTo($"integration-quality-review?view=skolenaervaer&tab={tab}");
        return Render<SkoleNaervaerPack>();
    }

    private static string State(AngleSharp.Dom.IElement cell) => cell.QuerySelector(".ui-tag")!.TextContent;

    // ── Navigation ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void One_grouped_navigation_from_the_pack_descriptor_with_deep_links()
    {
        var page = Open();

        page.FindAll("[data-testid=snt-nav]").Should().ContainSingle("the page has exactly one primary navigation");
        page.FindAll("[data-testid=snt-nav] a").Select(a => a.TextContent).Should().Equal(["Oversikt", "Flyter", "Sikkerhet", "Verifisering", "Historikk"], "five top-level areas (Norwegian inside the English page), never eight equal tabs");
        // Path-qualified links: with <base href="/"> a bare "?tab" or "#id" would leave the page. An area opens its first view.
        page.FindAll("[data-testid=snt-nav] a").Select(a => a.GetAttribute("href")).Should().Equal("integration-quality-review?view=skolenaervaer", "integration-quality-review?view=skolenaervaer&tab=utdanningsdata",
            "integration-quality-review?view=skolenaervaer&tab=security", "integration-quality-review?view=skolenaervaer&tab=message-verification", "integration-quality-review?view=skolenaervaer&tab=history");
        page.FindAll("[data-testid=snt-nav] a[aria-current=page]").Select(a => a.TextContent).Should().Equal("Oversikt");
        page.FindAll("[data-testid=snt-subnav]").Should().BeEmpty("the overview has no secondary navigation");
        page.FindAll(".snt-panel").Should().ContainSingle().Which.Id.Should().Be("snt-overview");
        _journeys.Calls.Should().Contain("test-packs", "the navigation comes from the pack's own descriptor");
    }

    [Theory]
    [InlineData("utdanningsdata", "Flyter")]
    [InlineData("rapportmottak", "Flyter")]
    [InlineData("periodeavslutning", "Flyter")]
    [InlineData("message-verification", "Verifisering")]
    [InlineData("architecture-rules", "Verifisering")]
    [InlineData("history", "Historikk")]
    public void Old_deep_links_open_their_view_under_its_area(string tab, string area)
    {
        var page = Open(tab);
        page.Find("[data-testid=snt-nav] a[aria-current=page]").TextContent.Should().Be(area);
        if (area == "Historikk") { page.FindAll("[data-testid=snt-subnav]").Should().BeEmpty(); return; }
        page.Find($"[data-testid=snt-subtab-{tab}]").GetAttribute("aria-current").Should().Be("page");
    }

    [Fact]
    public void Journeys_and_Verify_have_secondary_navigation_and_verification_kinds_are_labelled_apart()
    {
        var journeys = Open("rapportmottak");
        journeys.FindAll("[data-testid=snt-subnav] a").Select(a => a.TextContent).Should().Equal("Utdanningsdata", "Rapportmottak", "Periodeavslutning");
        journeys.Find("[data-testid=snt-subnav]").GetAttribute("aria-label").Should().Be("Flyter: visninger");

        // 2026-12-11: kit Tabs; what kind of verification a view is lives in its tooltip, not in section captions.
        var verify = Open("message-verification");
        verify.FindAll("[data-testid=snt-subnav] a").Select(a => a.TextContent).Should().Equal("Runtime Message Verification", "Source / Architecture Checks");
        verify.FindAll("[data-testid=snt-subnav] a").Should().OnlyContain(a => !string.IsNullOrWhiteSpace(a.GetAttribute("title")));
    }

    [Fact]
    public void The_navigation_follows_the_descriptor_not_hard_coded_views()
    {
        _journeys.Descriptor = FakeJourneys.SkolenaervaerDescriptor() with
        {
            Navigation = [.. FakeJourneys.SkolenaervaerDescriptor().Navigation.Where(group => group.Label != "Verify")],
        };
        var page = Open();
        page.FindAll("[data-testid=snt-nav] a").Select(a => a.TextContent).Should().NotContain("Verifisering");
    }

    [Fact]
    public void AJourneyOpenButton_ShowsThatSection_AndMovesFocusToItsHeading()
    {
        var page = Open();

        page.FindAll("[data-testid=snt-journey-open]").Single(b => b.GetAttribute("aria-label") == "Åpne Rapportmottak").Click();

        page.FindAll(".snt-panel").Should().ContainSingle().Which.Id.Should().Be("snt-rapport");
        JSInterop.VerifyInvoke("birknextFocusElement").Arguments.Should().Equal("snt-rapport-heading");
        page.Find("#snt-rapport-heading").GetAttribute("tabindex").Should().Be("-1");
    }

    [Fact]
    public void A_tab_link_moves_focus_to_the_new_views_heading()
    {
        var page = Open();
        page.Find("[data-testid=snt-area-History]").Click();
        Services.GetRequiredService<NavigationManager>().NavigateTo("integration-quality-review?view=skolenaervaer&tab=history");
        page.WaitForAssertion(() => JSInterop.Invocations.Where(i => i.Identifier == "birknextFocusElement").Select(i => i.Arguments[0]).Should().Contain("snt-history-heading"));
    }

    [Theory]
    [InlineData("rapportmottak")]
    [InlineData("periodeavslutning")]
    public void No_nested_journey_navigation_is_embedded(string tab)
    {
        WithTarget();
        var page = Open(tab);
        if (tab == "rapportmottak") { page.WaitForAssertion(() => page.Find("[data-testid=snt-open-run]")); page.Find("[data-testid=snt-open-run]").Click(); }

        page.WaitForAssertion(() => page.FindAll("[data-testid=ijp-panel]").Should().ContainSingle());
        page.Find("[data-testid=ijp-panel]").GetAttribute("data-embedded").Should().Be("true");
        page.FindAll("[data-testid=ijp-tabs], [data-testid=ijp-packs], [role=tablist], #ijp-heading").Should().BeEmpty("the shared journey panel is hosted without its own navigation");
        page.FindAll("nav").Select(n => n.GetAttribute("data-testid")).Should().BeSubsetOf(["snt-nav", "snt-subnav"], "only the page's own area and view navigation");
    }

    // ── Without / while loading a Target Environment ────────────────────────────────────────────────────────────────

    [Fact]
    public void WithoutTargetEnvironment_ShowsNotReady_AndCallsNoEnvironmentScopedApi()
    {
        var page = Open();

        page.Find("[data-testid=snt-target]").TextContent.Should().Be("Ikke valgt");
        page.Find("[data-testid=snt-env-context]").TextContent.Should().Contain("Velg et målmiljø");
        page.Find("[data-testid=snt-select-environment]").TextContent.Should().Be("Velg målmiljø");
        page.Find("[data-testid=snt-journeys-not-ready]").TextContent.Should().Contain("Ikke vurdert").And.Contain("Ingenting har feilet");
        page.FindAll("[data-testid=snt-journey-status]").Select(State).Should().OnlyContain(s => s == "Not assessed", "absent context is not a failure");
        page.FindAll("[data-testid=snt-attention-select-environment]").Should().HaveCount(3);
        page.FindAll("a[href='/admin/system-settings?section=target-environments']").Select(a => a.GetAttribute("data-testid")).Should().NotContain((string?)null, "no anonymous repeated environment buttons");
        page.FindAll("[data-testid=snt-journey-status]").Should().OnlyContain(cell => cell.TextContent.StartsWith("Execution readiness:"), "a status always names its dimension");
        _integrations.Invocations.Should().BeEmpty();
        _journeys.Calls.Should().Equal("test-packs");
    }

    [Fact]
    public void WhileTheTargetIsStillLoading_NothingIsCalledNotReady()
    {
        var pending = new TaskCompletionSource<FrontendAnalysisContext>();
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).Returns(pending.Task);
        Services.AddSingleton(factory.Object);

        var page = Render<SkoleNaervaerPack>();
        page.FindAll("[data-testid=snt-journey-status]").Select(State).Should().OnlyContain(s => s == "Loading");
        page.FindAll("[data-testid=snt-journeys-not-ready]").Should().BeEmpty("it is not yet known that no Target Environment is selected");

        pending.SetResult(new FrontendAnalysisContext());
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-journey-status]").Select(State).Should().OnlyContain(s => s == "Not assessed"));
        page.FindAll("[data-testid=snt-journeys-not-ready]").Should().ContainSingle();
    }

    // ── Overview ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Overview_summarizes_each_journey_by_dimension_without_embedding_other_features()
    {
        WithTarget();
        var page = Open();

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-journey]").Should().HaveCount(3));
        string Cell(string journey, string label) => State(page.Find($"[data-journey={journey}] td[data-label='{label}']"));
        Cell("utdanningsdata", "Integration").Should().Be("Not applicable", "the sample journey declares no integration requirement");
        Cell("utdanningsdata", "Execution").Should().Be("Blocked");
        Cell("utdanningsdata", "Test Data").Should().Be("Not assessed", "no readiness dimension was reported — never guessed");
        page.Find("[data-journey=rapportmottak] [data-testid=snt-attention-count]").TextContent.Should().Be("2 issues", "grouped tester actions, not raw checks");
        page.Find("[data-journey=rapportmottak] [data-testid=snt-attention-action]").GetAttribute("aria-label").Should().Contain("owner:", "one primary owner action per journey");
        var attention = page.Find("[data-journey=rapportmottak] [data-testid=snt-journey-blockers]").TextContent;
        attention.Should().StartWith("2 issues · ", "the count and the action are separate text, never run together");
        page.Find("[data-journey=utdanningsdata] th").TextContent.Should().Contain("BiRK → Debezium → Event Hub → SkoleAdapter → Utdanning");
        page.FindAll("[data-testid=ijp-panel], [data-testid=atp-panel], [data-testid=mvp], [data-testid=act-panel]").Should().BeEmpty("no feature is rendered inline on the overview");
        page.FindAll("[data-testid=snt-journey-open]").Select(b => b.GetAttribute("aria-label")).Should().Equal("Åpne Utdanningsdata", "Åpne Rapportmottak", "Åpne Periodeavslutning");
        page.FindAll("[data-testid=snt-journeys] th[role=columnheader]").Select(th => th.TextContent).Should().Equal("Flyt", "Integrasjon", "Kontrakt", "Testdata", "Kjøring", "Verifisering", "Trenger oppfølging", "Handling");
    }

    [Fact]
    public void Overview_matrix_reads_the_shared_readiness_dimensions_and_counts_attention_by_owner()
    {
        WithTarget();
        var pack = IntegrationJourneyPanelTests.SamplePack();
        JourneyReadinessDimension Dim(JourneyDimension d, string label, JourneyDimensionState state, string owner, string key, bool optional = false) => new(d, label, state, $"{label} evidence", owner, key, optional);
        _journeys.Pack = pack with
        {
            Journeys = [.. pack.Journeys.Select(j => j.Journey.JourneyId != "rapportmottak" ? j : j with
            {
                Assessment = JourneyAssessmentState.ExecutedNotVerified,
                Dimensions =
                [
                    Dim(JourneyDimension.Integration, "Integration", JourneyDimensionState.Partial, "Target Environment → Integration Catalog", "integrations"),
                    Dim(JourneyDimension.Contracts, "Contracts", JourneyDimensionState.ReviewRequired, "Integration Quality Review / Contract & Schema Evidence", "source-contracts"),
                    Dim(JourneyDimension.TestData, "Test Data", JourneyDimensionState.Missing, "Test Data", "test-data"),
                    Dim(JourneyDimension.Execution, "Execution", JourneyDimensionState.Blocked, "Target Environment / execution safety", "execution-settings"),
                    Dim(JourneyDimension.Verification, "Verification", JourneyDimensionState.Partial, "Runtime evidence / Verify", "verify"),
                    Dim(JourneyDimension.Delivery, "Delivery", JourneyDimensionState.Partial, "Pipeline Review", "pipeline-review", optional: true),
                ],
            })],
        };
        var page = Open();

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-journey]").Should().HaveCount(3));
        string Cell(string label) => State(page.Find($"[data-journey=rapportmottak] td[data-label='{label}']"));
        (Cell("Integration"), Cell("Contract"), Cell("Test Data"), Cell("Verification")).Should().Be(("Partial", "Review required", "Missing", "Not verified"),
            "verification is an outcome; observability is its reason");
        page.Find("[data-journey=rapportmottak] [data-testid=snt-observability]").TextContent.Should().Be("Some steps observable");
        page.Find("[data-journey=rapportmottak] [data-testid=snt-matrix-assessment]").TextContent.Should().Be("Last run: Executed · not verified", "executed is not verified");
        page.Find("[data-testid=snt-attention-summary]").TextContent.Should().Be("5 things need attention: 1 integration not enabled for active runs, 1 contracts, 1 test data, 1 execution, 1 verification",
            "an optional dimension (delivery) never needs attention");
        page.FindAll("[data-testid=snt-attention-category] a").Select(a => a.GetAttribute("href")).Should().Contain("/test-data")
            .And.Contain("/source-analysis?area=quality-evidence&view=contracts").And.Contain("/admin/system-settings?section=target-environments");
    }

    [Fact]
    public void A_journey_shows_each_dimension_with_its_owner_and_never_edits_shared_configuration()
    {
        WithTarget();
        var pack = IntegrationJourneyPanelTests.SamplePack();
        _journeys.Pack = pack with
        {
            Journeys = [.. pack.Journeys.Select(j => j.Journey.JourneyId != "rapportmottak" ? j : j with
            {
                Dimensions = [new(JourneyDimension.TestData, "Test Data", JourneyDimensionState.Missing, "Approved Test Data is missing for a required role — a journey prerequisite, not a product defect.", "Test Data", "test-data")
                    { Items = ["Reporter: missing"], Provenance = "Test Data catalog (shared)" }],
            })],
        };
        var page = Open("rapportmottak");

        page.WaitForAssertion(() => page.FindAll("[data-testid=journey-dimension]").Should().ContainSingle());
        var row = page.Find("[data-testid=journey-dimension]");
        row.QuerySelector("[data-testid=journey-dimension-state]")!.TextContent.Should().Be("Missing");
        row.QuerySelector("[data-testid=journey-dimension-owner]")!.TextContent.Should().Be("Test Data");
        row.QuerySelector("[data-testid=journey-dimension-action]")!.GetAttribute("href").Should().Be("/test-data");
        row.QuerySelectorAll("input, select, textarea").Should().BeEmpty("the test pack links to the owner instead of editing shared Test Data");
    }

    [Fact]
    public void The_security_area_projects_the_shared_classification_evidence_without_its_own_source_or_context()
    {
        WithTarget();
        var classification = new Mock<IClassificationReviewApiService>();
        classification.Setup(a => a.ConsumersAsync("dev", It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new SecurityClassificationConsumerAssessment("skolenaervaer", "Skolenærvær", "Gradert tilgang across the Skolenærvær journeys", null, null,
                [new("bufdata-exclusion", "Bufdata exclusion rule", SecurityRequirementState.NotTested, "The Bufdata dataset must not contain fødselsnummer or DUF.", "No runtime evidence for this domain rule yet.", "Skolenærvær Testing") { DomainSpecific = true }],
                "1 of 1 requirement(s) not verified yet."),
        ]);
        Services.AddSingleton(classification.Object);
        var page = Open("security");

        page.WaitForAssertion(() => page.FindAll("[data-testid=sc-consumer]").Should().ContainSingle().Which.GetAttribute("data-consumer").Should().Be("skolenaervaer"));
        page.Find("#snt-security-heading").TextContent.Should().Be("Security / Gradert tilgang");
        page.Find("[data-testid=sc-open-full-review]").GetAttribute("href").Should().Be("/api-quality-review?view=testplaner&plan=m2lb-kode67-api-ende-til-ende#testplaner");
        page.Find("[data-testid=snt-security-legend]").TextContent.Should().Contain("ikke kjøretidsverifisering").And.Contain("never makes it Passed").And.Contain("never runs from this tab");
        page.Find("[data-testid=snt-security]").QuerySelectorAll("input, select, textarea").Should().BeEmpty("no duplicate source selection or test context");
        classification.Verify(a => a.SaveContextAsync(It.IsAny<string>(), It.IsAny<ClassificationTestContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private sealed class FakeTopology(IReadOnlyList<BirkNext.IntegrationTopology.TopologyPathResult> paths) : IIntegrationTopologyApiService
    {
        public Task<(BirkNext.IntegrationTopology.IntegrationTopologyView? View, string? Error)> GetAsync(string environmentId, IReadOnlyList<BirkNext.IntegrationTopology.TopologyObservation> observations, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(BirkNext.IntegrationTopology.IntegrationTopologyView? View, string? Error)> DiscoverAsync(string environmentId, IReadOnlyList<BirkNext.IntegrationTopology.TopologyObservation> observations, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(IReadOnlyList<BirkNext.IntegrationTopology.TopologyPathResult>? Paths, string? Error)> PathsAsync(string environmentId, string profileId, IReadOnlyList<BirkNext.IntegrationTopology.TopologyObservation> observations, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<BirkNext.IntegrationTopology.TopologyPathResult>?, string?)>((paths, null));
    }

    [Fact]
    public void Expected_topology_is_collapsed_to_counts_and_expected_is_never_observed()
    {
        static BirkNext.IntegrationTopology.TopologyPathStep Step(string label, BirkNext.IntegrationTopology.TopologyPathState state, bool observed) =>
            new(label, "A", "B", state, default, observed, null, "detail");
        Services.AddSingleton<IIntegrationTopologyApiService>(new FakeTopology(
        [
            new("skolenaervaer", "rapport", "Rapportmottak", [Step("Altinn → MU", BirkNext.IntegrationTopology.TopologyPathState.Unresolved, false), Step("MU → MM", BirkNext.IntegrationTopology.TopologyPathState.Unresolved, false)]),
            new("skolenaervaer", "education", "Utdanningsdata", [Step("Event Hub → SkoleAdapter", BirkNext.IntegrationTopology.TopologyPathState.Resolved, false)]),
        ]));
        WithTarget();
        var page = Open();
        page.WaitForAssertion(() => page.Find("[data-testid=tp-summary]").TextContent.Should().Be("3 expected connections · 2 unresolved"));
        page.Find("[data-testid=snt-topology] h3").TextContent.Should().Be("Forventet topologi");
        page.Find("[data-testid=tp-details-toggle]").GetAttribute("aria-expanded").Should().Be("false", "the expected topology is collapsed by default");
        page.Find("[data-testid=tp-open]").GetAttribute("href").Should().Be("/integration-topology");
        page.Find("[data-testid=tp-details-toggle]").Click();
        page.FindAll("[data-testid=tp-step][data-state=Unresolved]").Should().HaveCount(2).And.OnlyContain(step => !step.TextContent.Contains("observed: yes"), "expected-only connections are never shown as observed");
    }

    [Fact]
    public void MessageVerification_IsAvailableOnTheOverview_ExactlyWhenTheBackendListsItAsRunnable()
    {
        WithTarget();
        var pack = IntegrationJourneyPanelTests.SamplePack();
        _journeys.Pack = pack with
        {
            Journeys = [.. pack.Journeys.Select(view => view.Journey.JourneyId == "rapportmottak" ? view with { RunnableScenarios = ["message-verification"] } : view)],
        };
        var page = Open();

        page.WaitForAssertion(() => State(page.Find("[data-testid=snt-verify-item][data-view=message-verification]")).Should().Be("Available (read-only)"));
        State(page.Find("[data-journey=rapportmottak] [data-testid=snt-journey-status]")).Should().Be("Ready", "a runnable scenario is execution readiness, never a pass");

        _journeys.Pack = IntegrationJourneyPanelTests.SamplePack();
        var notRunnable = Render<SkoleNaervaerPack>();
        notRunnable.WaitForAssertion(() => State(notRunnable.Find("[data-testid=snt-verify-item]")).Should().Be("Not available"));
    }

    [Fact]
    public void Source_evidence_is_the_canonical_IQR_binding_never_a_selection_of_its_own()
    {
        var binding = new IntegrationEvidenceBinding { EnvironmentId = "dev", IntegrationId = "dev:altinn:report-intake", SnapshotId = Guid.NewGuid(), ArchiveName = "skole.zip", Fingerprint = new string('a', 64) };
        WithTarget(binding);
        var pack = IntegrationJourneyPanelTests.SamplePack();
        _journeys.Pack = pack with
        {
            Journeys = [.. pack.Journeys.Select(view => view.Journey.JourneyId == "rapportmottak"
                ? view with { MatchedIntegrations = [new("report-intake", "dev:altinn:report-intake", "Report intake", IntegrationKind.HttpApi, true, "Configured.")] } : view)],
        };
        var page = Open();
        page.WaitForAssertion(() => page.Find("[data-testid=snt-source]").TextContent.Should().Contain("skole.zip").And.Contain("bound in Integration Quality Review"));
        page.FindAll("select").Should().BeEmpty("no snapshot is selected on the pack page");
    }

    private static TestPackSourceGuidance AltinnGuidance() => new("skolenaervaer",
    [
        new(new BirkNext.SourceDomains.SourceConfigurationRequirement("altinn-app-route", "Altinn app (org/app)", "Application.Route", "Altinn Skolenærvær app", "OpenAPI / Swagger document", "Which app.", "Integration Quality Review → Extensions → Altinn")
            { PrerequisiteKey = "altinn-app", ConsumerField = "App identifier" }, BirkNext.SourceDomains.SourceSuggestionState.Suggested)
        {
            Value = "buf/skolenaervaer", BoundSources = ["skole.zip"],
            Candidates = [new("buf/skolenaervaer", [new BirkNext.SourceDomains.SourceConfigurationValue { SemanticKey = "Application.Route", Value = "buf/skolenaervaer", Artifact = "skolenaervaer.json", Location = "paths" }])],
        },
        new(new BirkNext.SourceDomains.SourceConfigurationRequirement("altinn-test-server", "Altinn test server", "Environment.Server.Test", "Altinn Skolenærvær app", "OpenAPI / Swagger document", "TT02 host.", "Backend Altinn test endpoints")
            { PrerequisiteKey = "altinn-environment" }, BirkNext.SourceDomains.SourceSuggestionState.AvailableNotBound) { UnboundSources = ["newer.zip"] },
    ]);

    [Fact]
    public void The_overview_summarizes_source_requirements_by_state_and_never_claims_runtime()
    {
        WithTarget();
        _journeys.Guidance = AltinnGuidance();
        var page = Open();
        page.WaitForAssertion(() => page.Find("[data-testid=snt-source-requirements-summary]").TextContent
            .Should().Be("1 of 2 configuration values known (0 stored · 1 from canonical source evidence); 1 unresolved. Kjøretidsverifisering er noe annet."));
        page.Find("[data-testid=snt-source-values]").Should().NotBeNull("the values stay collapsed");
    }

    private static BirkNext.SourceDomains.SourceConfigurationSuggestion Suggestion(string key, string? value) =>
        new(new BirkNext.SourceDomains.SourceConfigurationRequirement(key, key, "Endpoint." + key, "App", "Configuration", "p", "IQR"),
            value is null ? BirkNext.SourceDomains.SourceSuggestionState.SourceMissing : BirkNext.SourceDomains.SourceSuggestionState.Suggested) { Value = value };

    [Fact]
    public void Configuration_counts_render_as_text_never_as_a_raw_razor_expression()
    {
        WithTarget();
        _journeys.Guidance = new("skolenaervaer", [Suggestion("a", "https://a.example.test"), Suggestion("b", null), Suggestion("c", null)]);
        var page = Open();
        page.WaitForAssertion(() => page.Find("[data-testid=snt-config-known]"));
        var known = page.Find("[data-testid=snt-config-known]").TextContent;
        known.Should().MatchRegex(@"^\d+ av 3 kjent");
        known.Should().NotContain("Suggestions.Count").And.NotContain("{").And.NotContain("}", "the @if after \"known\" was printed as text (Razor read known@if as an e-mail address)");
        page.Markup.Should().NotContain("configuration.Suggestions");
    }

    [Fact]
    public void Overview_has_seven_guided_steps_and_the_attention_counts_keep_items_and_groups_apart()
    {
        WithTarget();
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-steps] [data-testid=gsl-step]").Should().HaveCount(7));
        page.FindAll("[data-testid=snt-steps] [data-testid=gsl-step]").Select(s => s.GetAttribute("data-step"))
            .Should().Equal("sources", "integrations", "test-data", "journeys", "execution", "verify", "history");
        page.FindAll("[data-testid=snt-steps] [aria-current=step]").Count.Should().BeLessThanOrEqualTo(1);
        page.Find("[data-testid=snt-steps] [data-step=verify]").TextContent.Should().Contain("executed is not verified").And.Contain("no live journey runs from this overview");
        page.Find("[data-testid=snt-steps] [data-step=history]").TextContent.Should().Contain("a historical pass is not current readiness");
        if (page.FindAll("[data-testid=snt-attention-counting]").Count > 0)
            page.Find("[data-testid=snt-attention-counting]").TextContent.Should().Contain("root-cause group").And.Contain("grouping never removes an item");
    }

    [Fact]
    public void A_blocker_says_what_kind_of_input_it_needs_and_shows_its_source_guidance_collapsed()
    {
        WithTarget();
        _journeys.Guidance = new("skolenaervaer",
        [
            new(new BirkNext.SourceDomains.SourceConfigurationRequirement("altinn-auth-scheme", "Authentication scheme", "Authentication.Scheme", "Altinn Skolenærvær app", "OpenAPI / Swagger document",
                "How callers authenticate.", "Local execution config") { PrerequisiteKey = "altinn-auth" }, BirkNext.SourceDomains.SourceSuggestionState.Suggested)
            {
                Value = "Bearer JWT", BoundSources = ["skole.zip"],
                Candidates = [new("Bearer JWT", [new BirkNext.SourceDomains.SourceConfigurationValue { SemanticKey = "Authentication.Scheme", Value = "Bearer JWT", Artifact = "skolenaervaer.json", Location = "components.securitySchemes.AltinnToken" }])],
            },
        ]);
        var page = Open("rapportmottak");
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-attention-item]").Should().HaveCount(2));
        page.FindAll("[data-testid=snt-attention-item] [data-testid=snt-kind]").Select(kind => kind.TextContent).Should().Equal("Trenger: Source-derived configuration", "Trenger: Source evidence");
        var auth = page.Find("[data-testid=snt-attention-item][data-key=altinn-auth]");
        auth.QuerySelector("[data-testid=snt-blocker-guidance] .disclosure-toggle")!.GetAttribute("aria-expanded").Should().Be("false");
        auth.QuerySelector("[data-testid=snt-blocker-guidance] .disclosure-toggle")!.Click();
        page.Find("[data-testid=snt-attention-item][data-key=altinn-auth] [data-testid=sgl-value]").TextContent.Should().Be("Bearer JWT");
        page.Find("[data-testid=snt-attention-item][data-key=altinn-auth] [data-testid=sgl-runtime]").TextContent.Should().Be("No — declared in source only");
        page.FindAll("[data-testid=snt-attention-item][data-key='source:MM'] [data-testid=snt-blocker-guidance]").Should().BeEmpty();
    }

    [Fact]
    public void Rapportmottak_offers_to_apply_safe_bound_values_only_on_an_explicit_click_and_reports_what_was_stored()
    {
        WithTarget();
        _journeys.Guidance = new("skolenaervaer",
        [
            new(new BirkNext.SourceDomains.SourceConfigurationRequirement("altinn-app-route", "Altinn app (org/app)", "Application.Route", "App", "Configuration", "p", "IQR")
                { ConsumerField = "App identifier", AutoApply = true }, BirkNext.SourceDomains.SourceSuggestionState.Suggested) { Value = "buf/skolenaervaer", BoundSources = ["hub.zip"] },
            new(new BirkNext.SourceDomains.SourceConfigurationRequirement("altinn-event-webhook", "Report intake webhook", "Endpoint.EventWebhook", "MU", "Configuration", "p", "IQR")
                { ConsumerField = "Endpoint reference", AutoApply = true }, BirkNext.SourceDomains.SourceSuggestionState.Suggested) { Value = "https://hub.invalid/hook", ConfiguredValue = "https://explicit.invalid" },
            new(new BirkNext.SourceDomains.SourceConfigurationRequirement("altinn-test-server", "Altinn test server", "Environment.Server.Test", "App", "Configuration", "p", "Backend"),
                BirkNext.SourceDomains.SourceSuggestionState.Suggested) { Value = "https://x.invalid" },
        ]);
        _journeys.ApplyResult = new([new("altinn-app-route", "Altinn app (org/app)", "buf/skolenaervaer", "Configuration hub/appsettings.Development.json → Altinn:StorageAppId (line 14)")],
            [new("altinn-event-webhook", "Report intake webhook", "A value is already configured; it is kept.")]);
        var page = Open("rapportmottak");
        page.WaitForAssertion(() => page.Find("[data-testid=snt-review-apply]").TextContent.Should().Be("Se over og lagre 1 verdi",
            "only an auto-applicable, unconfigured suggestion counts"));
        _journeys.Calls.Should().NotContain("apply-source", "nothing is applied by opening the page");
        page.Find("[data-testid=snt-review-apply]").Click();
        page.Find("[data-testid=snt-apply-preview]").TextContent.Should().Contain("buf/skolenaervaer", "exactly what will be persisted is shown first");
        _journeys.Calls.Should().NotContain("apply-source", "reviewing is not applying");
        page.Find("[data-testid=snt-apply-source]").TextContent.Should().Be("Lagre 1 verdi");
        page.Find("[data-testid=snt-apply-source]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=snt-applied-item]").TextContent.Should().Contain("buf/skolenaervaer").And.Contain("Altinn:StorageAppId"));
        page.Find("[data-testid=snt-apply-result]").TextContent.Should().Contain("Connected Systems → Altinn").And.Contain("ikke verifisert under kjøring");
        page.Find("[data-testid=snt-not-applied-item]").TextContent.Should().Contain("already configured; it is kept");
    }

    private static TestPackSourceGuidance ThreeSources() => new("skolenaervaer", [])
    {
        Sources =
        [
            new(new TestPackSourceRole("mu", "MU (Meldingsutveksleren)", "hub") { Capabilities = ["Altinn webhook"], Journeys = ["rapportmottak"], ComponentTokens = ["Meldingsutveksler"] },
                TestPackSourceState.Bound) { BoundArchives = ["Tiltak 2 - Sikkert digitalt økosystem (1).zip"], NextAction = "Open IQR Evidence", NextActionTarget = "iqr-evidence" },
            new(new TestPackSourceRole("m2lb", "M2LB", "downstream") { Capabilities = ["MM", "Skoletjenesten"], Journeys = ["utdanningsdata", "rapportmottak", "periodeavslutning"],
                ComponentTokens = ["Skoletjenesten", "MM"] }, TestPackSourceState.AvailableNotBound)
                { AvailableArchives = ["M2LB (2).zip"], NextAction = "Configure the integration in Target Environment → Integration Catalog, then bind it in IQR Evidence", NextActionTarget = "target-environment-integrations" },
            new(new TestPackSourceRole("altinn-app", "Altinn Skolenærvær application", "app") { RequiresApiDocument = true, ExpectedArtifact = "OpenAPI / Swagger document", Journeys = ["rapportmottak"] },
                TestPackSourceState.Missing) { NextAction = "Import it in Source Analysis", NextActionTarget = "source-analysis" },
        ],
    };

    [Fact]
    public void The_overview_shows_each_logical_source_with_its_state_snapshot_and_owner_action()
    {
        WithTarget();
        _journeys.Guidance = ThreeSources();
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-source-card]").Should().HaveCount(3));
        var cards = page.FindAll("[data-testid=snt-source-card]");
        cards.Select(card => card.QuerySelector("[data-testid=snt-source-state]")!.TextContent).Should().Equal("Bound", "Available · needs binding", "Missing");
        cards[0].QuerySelector("[data-testid=snt-source-archive]")!.TextContent.Should().Be("Kilde: Tiltak 2 - Sikkert digitalt økosystem (1).zip");
        cards[0].QuerySelector("[data-testid=snt-source-action]").Should().BeNull("a bound source needs no action");
        cards[1].QuerySelector("[data-testid=snt-source-archive]")!.TextContent.Should().Be("Tilgjengelig: M2LB (2).zip");
        cards[1].QuerySelector("[data-testid=snt-source-action]")!.GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments&tab=integrations");
        cards[2].QuerySelector("[data-testid=snt-source-archive]")!.TextContent.Should().Be("Forventet: OpenAPI / Swagger document");
        cards[2].QuerySelector("[data-testid=snt-source-action]")!.GetAttribute("href").Should().Be("/source-analysis");
        page.Find("[data-testid=snt-journey][data-journey=rapportmottak] [data-testid=snt-journey-sources]").TextContent
            .Should().Be("Source: MU (Meldingsutveksleren) bound · M2LB available · needs binding · Altinn Skolenærvær application missing");
        page.Find("[data-testid=snt-journey][data-journey=utdanningsdata] [data-testid=snt-journey-sources]").TextContent.Should().Be("Source: M2LB available · needs binding");
        page.FindAll("[data-testid=snt-workspace]").Should().BeEmpty("no project workspace is needed for this pack, so none is shown as a warning");
        page.Find("[data-testid=snt-source]").TextContent.Should().StartWith("Fra bindingene under Setup & evidence");
        page.FindAll("[data-testid=snt-source-summary]").Select(s => s.QuerySelector("[data-testid=snt-source-summary-state]")!.TextContent).Should().Equal("Bound", "Available · needs binding", "Missing");
        page.Find("[data-testid=snt-source-setup-details-body]").HasAttribute("hidden").Should().BeTrue("source cards are details, not the default view");
        page.Markup.Should().NotContain("skolenaervaer.json", "the BirkNext OpenAPI fixture is never a manual source");
    }

    [Fact]
    public void The_navigation_is_one_compact_tab_bar_without_list_markup()
    {
        WithTarget();
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-nav] a.ui-tab").Should().HaveCount(5));
        page.FindAll("[data-testid=snt-nav] ul, [data-testid=snt-nav] li").Should().BeEmpty("no bullets, even before styles load");
    }

    [Fact]
    public void A_rule_names_the_source_it_needs_and_what_is_available_for_it()
    {
        WithTarget();
        _journeys.Rules = new ArchitectureRuleReport("skolenaervaer", null, null,
            [new("mm-no-person", "MM performs no Person lookup", "MM", "Person", ArchitectureRuleExpectation.MustNotDependOn, ArchitectureRuleOutcome.NotAssessed,
                "Not assessed — this rule requires M2LB source evidence. The currently bound source is MU (Meldingsutveksleren). M2LB (2).zip is available but not bound.", [], "")],
            ["Each rule is assessed against the bound source of the logical source it needs."])
        {
            RuleSources = [new("mm-no-person", "m2lb", "M2LB", null, "M2LB (2).zip", TestPackSourceState.AvailableNotBound)],
        };
        var page = Open("architecture-rules");
        page.WaitForAssertion(() => page.Find("[data-testid=snt-rule-source]").TextContent.Should().Be("Needs M2LB · available: M2LB (2).zip (not bound)"));
        page.Find("[data-testid=snt-rule-reason]").TextContent.Should().StartWith("Not assessed — this rule requires M2LB source evidence").And.NotContain("not found");
        page.Find("[data-testid=snt-rules-provenance]").TextContent.Should().Contain("per rule");
    }

    [Fact]
    public void Without_a_binding_the_overview_says_so()
    {
        WithTarget();
        var page = Open();
        page.WaitForAssertion(() => page.Find("[data-testid=snt-source]").TextContent.Should().Contain("No source evidence bound to this pack's integrations"));
        page.Find("[data-testid=snt-source]").TextContent.Should().EndWith("until a snapshot is bound · Åpne Setup & evidence", "the summary and its link are separate text");
        page.FindAll("[data-testid=snt-journeys-not-ready]").Should().BeEmpty();
    }

    // ── Rapportmottak ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Rapportmottak_shows_status_blockers_and_collapsed_details_before_its_action_then_the_run()
    {
        WithTarget();
        var page = Open("rapportmottak");

        page.WaitForAssertion(() => page.Find("[data-testid=snt-status]").TextContent.Should().Contain("Execution readiness").And.Contain("Blocked"));
        var order = new[] { "snt-status", "snt-needs-attention", "snt-rapport-details", "snt-open-run-note", "snt-rapport-actions", "snt-rapport-run" }
            .Select(id => page.Markup.IndexOf($"data-testid=\"{id}\"", StringComparison.Ordinal)).ToList();
        order.Should().OnlyContain(position => position >= 0).And.BeInAscendingOrder("2026-12-13 layout rule: status, blockers and the collapsed technical details first, then the action, then the run");
        page.FindAll("[data-testid=snt-rapport-actions] button, [data-testid=snt-rapport-actions] a").Select(e => e.TextContent)
            .Should().Equal("Forbered Rapportmottak-kjøring", "Se Altinn-oppsett");
        page.Find("[data-testid=snt-open-run]").ClassList.Should().Contain("ui-btn-secondary", "no strong run action while clearly blocked");
        page.Find("[data-testid=snt-configure-altinn]").GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments&tab=external&profile=dev&focus=altinn");

        // Tester actions grouped, each with an owner and one action; the raw checks stay behind a disclosure.
        page.FindAll("[data-testid=snt-blocker-group]").Select(group => group.GetAttribute("data-group")).Should().Equal("source", "authentication");
        page.FindAll("[data-testid=snt-blocker-owner]").Select(o => o.TextContent).Should().Equal("Owner: Prosjektkilder", "Owner: Target Environment");
        page.Find("[data-testid=snt-blocker-details-body]").HasAttribute("hidden").Should().BeTrue("the prerequisite checks are collapsed");
        page.FindAll("[data-testid=snt-attention-item]").Select(li => li.GetAttribute("data-key")).Should().Equal("altinn-auth", "source:MM");
        page.FindAll("[data-testid=snt-attention-item] [data-testid=snt-source-badge]").Should().OnlyContain(badge => badge.TextContent == "Kilde: BirkNext");
        page.FindAll("[data-testid=snt-resolved], [data-testid=snt-resolved-none]").Should().BeEmpty("\"Resolved automatically: 0\" is not shown");

        var expected = IntegrationJourneyPanelTests.SamplePack().Journeys.Single(view => view.Journey.JourneyId == "rapportmottak").Prerequisites;
        page.FindAll("[data-testid=snt-prerequisite]").Select(li => $"{li.GetAttribute("data-key")}={li.GetAttribute("data-state")}")
            .Should().BeEquivalentTo(expected.Select(p => $"{p.Key}={p.State}"), "every prerequisite appears once in the technical details, with the backend's state");
        page.FindAll("[data-testid=snt-rapport-details] .disclosure-toggle").Should().OnlyContain(t => t.GetAttribute("aria-expanded") == "false", "technical details are collapsed");

        page.Find("[data-testid=snt-rapport-run-toggle]").GetAttribute("aria-expanded").Should().Be("false");
        page.Find("[data-testid=snt-open-run]").Click();
        page.Find("[data-testid=snt-rapport-run-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        page.FindAll("#snt-rapport [data-testid=ijp-panel][data-embedded=true]").Should().ContainSingle();
        page.FindAll("#snt-rapport [data-testid=ijp-prerequisites]").Should().BeEmpty("the page presents the prerequisites once, grouped");
        _journeys.Started.Should().BeEmpty("opening the run page starts nothing");
    }

    private void WithRapportmottakRows(params string[] unresolved)
    {
        var pack = IntegrationJourneyPanelTests.SamplePack();
        _journeys.Pack = pack with
        {
            Journeys = [.. pack.Journeys.Select(view => view.Journey.JourneyId != "rapportmottak" ? view
                : view with { Prerequisites = [.. BirkNext.Web.Tests.Services.SkoleNaervaerReadinessPresentationTests.Rows(unresolved)] })],
        };
    }

    [Fact]
    public void Rapportmottak_shows_source_reference_runtime_and_active_execution_as_separate_dimensions()
    {
        WithTarget();
        WithRapportmottakRows("client-secret");
        _journeys.Pack = _journeys.Pack with { EnvironmentTrusted = false, EnvironmentDetail = "Not enrolled for execution." };
        _journeys.Guidance = new TestPackSourceGuidance("skolenaervaer", [])
        {
            Sources =
            [
                new(new TestPackSourceRole("mu", "MU (Meldingsutveksleren)", "") { Journeys = ["rapportmottak"] }, TestPackSourceState.AvailableNotBound)
                    { AvailableArchives = ["Tiltak 2.zip"], Candidates = [new(Guid.NewGuid(), "Tiltak 2.zip", new string('a', 64), DateTimeOffset.UnixEpoch)] },
                new(new TestPackSourceRole("altinn-app", "Altinn application/API", "") { Journeys = ["rapportmottak"], Provider = TestPackSourceProvider.TestPackReference },
                    TestPackSourceState.ReferenceAvailable),
            ],
        };
        var page = Open("rapportmottak");

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-readiness-dimension]").Should().HaveCount(4));
        page.FindAll("[data-testid=snt-readiness-dimension]").Select(d => d.TextContent.Replace("\n", " ").Split(':').Last().Trim()).Should().Equal(
            "Available · needs binding", "Available", "Not verified", "Not allowed");
        page.Find("[data-testid=snt-readiness-dimensions]").TextContent.Should().Contain("MU (Meldingsutveksleren) source").And.Contain("Altinn application/API reference")
            .And.Contain("Runtime").And.Contain("Active execution").And.NotContain("Missing");
        page.Find("[data-testid=snt-execution-note]").QuerySelector("a")!.GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments");
    }

    [Fact]
    public void Rapportmottak_shows_what_was_resolved_and_from_where_and_only_the_unresolved_input()
    {
        WithTarget();
        WithRapportmottakRows("client-secret");
        var page = Open("rapportmottak");

        page.WaitForAssertion(() => page.Find("[data-testid=snt-tt02-decision]").GetAttribute("data-code").Should().Be("B"));
        page.Find("[data-testid=snt-tt02-decision]").TextContent.Should().Contain("ID-porten configuration incomplete").And.Contain("TT02 submission readiness")
            .And.NotContain("B.", "the internal root-cause order is not a formal classification, so no letter is shown");
        page.Find("[data-testid=snt-resolved]").GetAttribute("data-count").Should().Be("17");
        page.Find("[data-testid=snt-resolved-item][data-key=idporten-client] .snt-source").TextContent.Should().Be("Integration Quality Review");
        page.Find("[data-testid=snt-resolved-item][data-key=redirect-uri] .snt-source").TextContent.Should().Be("Local execution config");
        page.Find("[data-testid=snt-resolved-item][data-key=synthetic-data] .snt-source").TextContent.Should().Be("Test Data");
        page.FindAll("[data-testid=snt-attention-item]").Select(li => li.GetAttribute("data-key")).Should().Equal("client-secret");
        page.Find("[data-testid=snt-attention-item]").GetAttribute("data-category").Should().Be("Authentication");
        page.Find("[data-testid=snt-blocker-group]").GetAttribute("data-group").Should().Be("authentication");
        page.Find("[data-testid=snt-blocker-group]").TextContent.Should().Contain("ID-porten-testoppsett").And.Contain("1 check incomplete");

        // The missing secret points to its owner, Target Environment → Connected Systems → Altinn — never a terminal or PowerShell helper.
        var action = page.Find("[data-testid=snt-attention-item] a");
        action.TextContent.Should().Be("View Altinn setup");
        action.GetAttribute("href").Should().Contain("section=target-environments").And.Contain("tab=external").And.Contain("focus=altinn");
        page.Find("[data-testid=snt-group-local-toggle]").Click();
        page.Find("[data-testid=snt-local-setup]").TextContent.Should().Contain("Target Environment → Connected Systems → Altinn").And.Contain("Kjøringen lagrer ingenting selv")
            .And.NotContain(".ps1").And.NotContain("PowerShell").And.NotContain("restart the backend from");
    }

    [Fact]
    public void Rapportmottak_groups_many_low_level_checks_into_at_most_six_owner_aware_actions_without_trusted_wording()
    {
        WithTarget();
        var unresolved = SkoleNaervaerReadinessPresentation.RunInputs.Where(key => key != "public-metadata").Take(15).ToArray();
        WithRapportmottakRows(unresolved);
        _journeys.Pack = _journeys.Pack with { EnvironmentTrusted = false, EnvironmentDetail = "Not in TargetEnvironments:Trusted (technical)." };
        var page = Open("rapportmottak");

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-blocker-group]").Should().NotBeEmpty());
        var groups = page.FindAll("[data-testid=snt-blocker-group]");
        groups.Count.Should().BeInRange(1, 6, "tester actions, not a wall of checks");
        groups.Sum(g => int.Parse(g.QuerySelector("[data-testid=snt-blocker-checks]")!.TextContent.Split(' ')[0])).Should()
            .Be(page.FindAll("[data-testid=snt-check-list] [data-testid=snt-attention-item]").Count, "every underlying check is still counted and listed in the details");
        groups.Should().OnlyContain(g => g.QuerySelector("[data-testid=snt-blocker-owner]") != null && g.QuerySelector("[data-testid=snt-blocker-action]") != null);
        page.FindAll("[data-testid=snt-blocker-action].btn-primary").Should().HaveCountLessThanOrEqualTo(1, "at most one strong next action");
        var visible = string.Join(" ", page.FindAll("#snt-rapport > *").Where(e => e.Closest("[hidden]") is null && e.GetAttribute("data-testid") != "snt-rapport-details").Select(e => e.TextContent));
        visible.Should().NotContain("Trusted environment").And.NotContain("Not trusted").And.NotContain("TargetEnvironments:Trusted");
    }

    [Fact]
    public void ArchitectureRules_blocked_by_one_missing_binding_are_summarized_once_with_the_rules_behind_a_disclosure()
    {
        WithTarget();
        string[] rules = ["mm-no-person", "adapter-forwards", "utdanning-person", "report-person"];
        _journeys.Rules = new ArchitectureRuleReport("skolenaervaer", null, null,
            [.. rules.Select(id => new ArchitectureRuleFinding(id, id, "A", "B", ArchitectureRuleExpectation.MustDependOn, ArchitectureRuleOutcome.NotAssessed,
                "Not assessed — this rule requires M2LB source evidence. M2LB (2).zip is available but not bound.", [], ""))], [])
        {
            RuleSources = [.. rules.Select(id => new ArchitectureRuleSource(id, "m2lb", "M2LB", null, "M2LB (2).zip", TestPackSourceState.AvailableNotBound))],
        };
        var page = Open("architecture-rules");

        page.WaitForAssertion(() => page.Find("[data-testid=snt-rules-summary-count]").TextContent.Should().Be("4 rules cannot be assessed"));
        page.Find("[data-testid=snt-rules-summary-reason]").TextContent.Should().Be("Reason: M2LB source evidence is available but not bound.");
        page.Find("[data-testid=snt-rules-summary-action]").TextContent.Should().Be("Bind M2LB evidence");
        page.Find("[data-testid=snt-rules-summary-action]").GetAttribute("href").Should().Be("/integration-quality-review?view=setup-evidence");
        page.Find("[data-testid=snt-rules-details-body]").HasAttribute("hidden").Should().BeTrue("the affected rules are behind a disclosure");
        page.FindAll("[data-testid=snt-rule]").Should().HaveCount(4, "each rule stays inspectable");
        page.FindAll("[data-testid=snt-rule-evidence]").Should().OnlyContain(e => e.TextContent.StartsWith("Available · needs binding"), "an unbound source is never \"Missing\"");
        page.FindAll("[data-testid=snt-rule-assessment]").Should().OnlyContain(a => a.TextContent == "Not assessed", "missing evidence is never pass or fail");
    }

    /// <summary>D3 (2026-12-12, ToolTabsRealM2lbTests): the M2LB source is bound through Education CDC / Period Closed; when neither is configured the
    /// summary's action adds one of them first (IQR Evidence offered only «Altinn report intake» — a dead end).</summary>
    [Fact]
    public void ArchitectureRules_whose_source_needs_an_unconfigured_integration_lead_to_adding_that_integration_first()
    {
        WithTarget();
        string[] rules = ["mm-no-person", "adapter-forwards"];
        _journeys.Rules = new ArchitectureRuleReport("skolenaervaer", null, null,
            [.. rules.Select(id => new ArchitectureRuleFinding(id, id, "A", "B", ArchitectureRuleExpectation.MustDependOn, ArchitectureRuleOutcome.NotAssessed,
                "Not assessed — this rule requires M2LB source evidence.", [], ""))], [])
        {
            RuleSources = [.. rules.Select(id => new ArchitectureRuleSource(id, "m2lb", "M2LB", null, "M2LB.zip", TestPackSourceState.AvailableNotBound))],
        };
        _journeys.Guidance = new TestPackSourceGuidance("skolenaervaer", [])
        {
            Sources =
            [
                new(new TestPackSourceRole("m2lb", "M2LB", "downstream") { Journeys = ["utdanningsdata"], ComponentTokens = ["Skoletjenesten"] }, TestPackSourceState.AvailableNotBound)
                {
                    AvailableArchives = ["M2LB.zip"],
                    Detail = "M2LB source is available (M2LB.zip), but it is bound through Education CDC or Period Closed, and none of them is configured in this target environment yet.",
                    NextAction = "Add Education CDC or Period Closed in Target Environment → Integrations (Review & add), then bind the source in IQR Evidence",
                    NextActionTarget = "target-environment-integrations",
                },
            ],
        };
        var page = Open("architecture-rules");

        page.WaitForAssertion(() => page.Find("[data-testid=snt-rules-summary-action]").TextContent.Should().Be("Add the integration for M2LB"));
        page.Find("[data-testid=snt-rules-summary-action]").GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments&tab=integrations");
        page.Find("[data-testid=snt-rules-summary-reason]").TextContent.Should().Contain("Education CDC or Period Closed").And.Contain("none of them is configured");
    }

    /// <summary>Known gaps 2026-12-14: an integration added from the proposal but not recognized is named with what it needs, and the action
    /// completes that integration instead of adding another.</summary>
    [Fact]
    public void ArchitectureRules_whose_integration_was_added_but_not_identified_say_what_it_needs_and_lead_to_completing_it()
    {
        WithTarget();
        _journeys.Rules = new ArchitectureRuleReport("skolenaervaer", null, null,
            [new ArchitectureRuleFinding("mm-no-person", "mm-no-person", "A", "B", ArchitectureRuleExpectation.MustDependOn, ArchitectureRuleOutcome.NotAssessed,
                "Not assessed — this rule requires M2LB source evidence.", [], "")], [])
        {
            RuleSources = [new ArchitectureRuleSource("mm-no-person", "m2lb", "M2LB", null, "M2LB.zip", TestPackSourceState.AvailableNotBound)],
        };
        const string needs = "the CDC source table dbo.Utdanning or dbo.ManglendeSkoletilbud (Source, or a CDC topic that names it)";
        _journeys.Guidance = new TestPackSourceGuidance("skolenaervaer", [])
        {
            Sources =
            [
                new(new TestPackSourceRole("m2lb", "M2LB", "downstream") { Journeys = ["utdanningsdata"], ComponentTokens = ["Skoletjenesten"] }, TestPackSourceState.AvailableNotBound)
                {
                    AvailableArchives = ["M2LB.zip"],
                    Unidentified = [new("dev:eventhub:education-cdc", "Education CDC (synthetic test)", "Skolenærvær – Education CDC", needs)],
                    Detail = $"1 integration added but not identified: Education CDC (synthetic test) needs {needs}.",
                    NextAction = $"Open Education CDC (synthetic test) in Target Environment → Integrations and set {needs}, then bind the source in IQR Evidence",
                    NextActionTarget = "target-environment-integrations",
                },
            ],
        };
        var page = Open("architecture-rules");

        page.WaitForAssertion(() => page.Find("[data-testid=snt-rules-summary-action]").TextContent.Should().Be("Complete Education CDC (synthetic test) in Integrations"));
        page.Find("[data-testid=snt-rules-summary-action]").GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments&tab=integrations");
        page.Find("[data-testid=snt-rules-summary-reason]").TextContent.Should().Be($"Reason: 1 integration added but not identified: Education CDC (synthetic test) needs {needs}.");
    }

    /// <summary>D2 (2026-12-12, ToolTabsRealM2lbTests): leaving the pack while it still loads crashed the next page — the rest of the load read the
    /// token of a disposed CancellationTokenSource (ObjectDisposedException). The load now ends quietly.</summary>
    [Fact]
    public async Task Leaving_the_pack_while_it_still_loads_ends_the_load_quietly()
    {
        WithTarget();
        _journeys.PacksGate = new TaskCompletionSource();
        var page = Open();
        page.WaitForAssertion(() => _journeys.Calls.Should().Contain("packs"));

        await page.InvokeAsync(() => page.Instance.Dispose());
        _journeys.PacksGate.SetResult();
        await Task.Delay(200);

        Renderer.UnhandledException.IsCompleted.Should().BeFalse("the cut-short load must not surface an error on the next page");
    }

    [Fact]
    public void Rapportmottak_HasNoEditableCopyOfConfiguration()
    {
        WithTarget();
        WithRapportmottakRows("idporten-client");
        var page = Open("rapportmottak");

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-attention-item]").Should().ContainSingle());
        page.Find("[data-testid=snt-attention-item] a").GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments&tab=external&profile=dev&focus=altinn",
            "the Altinn environment is configured once in Target Environment → Connected Systems → Altinn, never again on the run page");
        var outsideRun = page.FindAll("#snt-rapport input, #snt-rapport select, #snt-rapport textarea").Where(field => field.Closest("[data-testid=ijp-panel]") is null && field.Closest("[data-testid=atp-panel]") is null);
        outsideRun.Should().BeEmpty("client id, scopes, redirect, secret, reporter and child are resolved from their owners, never re-entered here");
    }

    [Fact]
    public void Rapportmottak_AllResolved_IsReadyForASupervisedFirstSubmission_Only()
    {
        WithTarget();
        WithRapportmottakRows();
        var page = Open("rapportmottak");

        page.WaitForAssertion(() => page.Find("[data-testid=snt-tt02-decision]").GetAttribute("data-code").Should().Be("A"));
        page.Find("[data-testid=snt-tt02-decision]").TextContent.Should().Contain("Ready for first supervised TT02 submission").And.Contain("explicit confirmation");
        page.Find("[data-testid=snt-nothing-unresolved]").TextContent.Should().Contain("Kjørbar betyr ikke bestått");
        _journeys.Started.Should().BeEmpty("ready never starts a submission");
    }

    // ── Utdanningsdata / Periodeavslutning ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Utdanningsdata_runs_here_through_the_shared_Active_Event_tests()
    {
        WithTarget();
        var page = Open("utdanningsdata");

        page.Find("#snt-education [data-testid=snt-flow]").TextContent.Should().Contain("BiRK → Debezium → Event Hub → SkoleAdapter → Utdanning");
        page.WaitForAssertion(() => page.Find("[data-testid=snt-provider]").TextContent.Should().Contain("Felles Active Event-tester").And.Contain("skolenaervaer.cdc"));
        page.Find("[data-testid=snt-handoff-readiness]").TextContent.Should().Be("Blokkert");
        // 2026-12-11: no ping-pong — the shared Active Event tests run on this tab (every send confirmed; the engine's guards unchanged).
        page.Find("[data-testid=snt-education-run]").GetAttribute("data-blocked").Should().Be("true");
        page.FindAll("[data-testid=snt-open-active-tests]").Should().BeEmpty("no link away to another page");
        page.FindAll("[data-testid=ijp-panel]").Should().BeEmpty("the journey runner is not used for a delegated journey");
        page.Find("#snt-education").TextContent.Should().NotContain("Altinn");
    }

    [Fact]
    public void Periodeavslutning_keeps_its_semantics_and_shows_steps_with_separate_state_columns()
    {
        WithTarget();
        var page = Open("periodeavslutning");

        page.Find("[data-testid=snt-period-operator]").TextContent.Should().StartWith("Periodeavslutning styres av driften.")
            .And.Contain("utsetter bare låsingen").And.Contain("BirkNext låser aldri en periode");
        page.Find("[data-testid=snt-period-semantics]").TextContent.Should().Be("Godtatt av Service Bus er ikke det samme som behandlet av Bufdata.");
        page.WaitForAssertion(() => page.FindAll("#snt-period [data-testid=ijp-steps] th[role=columnheader]").Select(th => th.TextContent)
            .Should().Equal("Step", "Configured", "Observed", "Verified", "Assessment"));
        var step = page.Find("#snt-period [data-testid=ijp-step]");
        step.QuerySelector("[data-testid=ijp-step-configured]")!.TextContent.Should().Be("Not applicable");
        step.QuerySelector("[data-testid=ijp-step-observed]")!.TextContent.Should().Be("No observer");
        step.QuerySelector("[data-testid=ijp-step-verified]")!.TextContent.Should().Be("No verifier");
        step.QuerySelector("[data-testid=ijp-step-assessment]")!.TextContent.Should().Be(IntegrationJourneyPresentation.Step(JourneyStepState.NotAssessed), "a missing observer is Not assessed, never a failure");
        page.Find("[data-testid=snt-blocker-group]").GetAttribute("data-group").Should().Be("integration");
    }

    // ── Verify ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void MessageVerification_HasItsOwnView_WithAProperEmptyStateWithoutATarget()
    {
        var without = Open("message-verification");
        without.Find("#snt-verification-heading").TextContent.Should().Be("Runtime Message Verification");
        without.Find("[data-testid=snt-verification-not-ready]").TextContent.Should().Contain("Ingenting er lest");
        without.Find("[data-testid=snt-verification-scope]").TextContent.Should().Contain("gjør ikke flyten klar").And.Contain("Executed, not verified");
        without.FindAll("[data-testid=snt-verification-not-ready] a").Should().BeEmpty("the one environment action is in the shared page context");
        without.Find("[data-testid=snt-select-environment]").GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments");
        without.FindAll("[data-testid=mvp]").Should().BeEmpty("nothing is loaded without a Target Environment");
    }

    [Fact]
    public void MessageVerificationView_RendersTheFeature_WithATarget()
    {
        WithTarget();
        var page = Open("message-verification");
        page.WaitForAssertion(() => page.FindAll("#snt-verification [data-testid=mvp]").Should().ContainSingle());
        page.Find("#snt-verification").TextContent.Should().Contain("Bare lesing: ingenting sendes");
    }

    [Fact]
    public void ArchitectureRules_show_rule_evidence_source_evidence_assessment_and_reason_separately()
    {
        WithTarget();
        var page = Open("architecture-rules");

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-rule]").Should().HaveCount(2));
        page.FindAll("[data-testid=snt-rule-results] th[role=columnheader]").Select(th => th.TextContent).Should().Equal("Regel", "Kilde som trengs", "Bevis", "Vurdering", "Begrunnelse");
        page.FindAll("[data-testid=snt-rule]").Select(r => string.Join("|", r.QuerySelectorAll("td").Select(td => td.TextContent))).Should().Equal(
            "source.zip|Inconclusive — component not found in source|Not assessed|Not source verified.",
            "source.zip|1 dependency reference in source|Potential deviation|Potential deviation.");
        page.Find("[data-testid=snt-rules-provenance]").TextContent.Should().Be("Evidence source: Source Analysis snapshot source.zip");
        page.Find("[data-testid=snt-rules-limitations]").TextContent.Should().Contain("source structure only");
        page.Find("[data-testid=snt-rule-results]").ParentElement!.GetAttribute("role").Should().Be("region");
        page.FindAll("[data-testid=snt-person-lookup]").Should().BeEmpty("rules come from the pack's metadata, not a static list");
    }

    [Fact]
    public void ArchitectureRules_without_a_binding_are_not_assessed_and_name_the_candidate_only_as_non_authoritative()
    {
        WithTarget();
        _journeys.Rules = new ArchitectureRuleReport("skolenaervaer", null, null,
        [
            new("mm-no-person", "MM performs no Person lookup", "MM", "Person", ArchitectureRuleExpectation.MustNotDependOn, ArchitectureRuleOutcome.NotAssessed,
                "Not assessed: source evidence not bound. Bind a Source Analysis snapshot to one of this pack's integrations in Integration Quality Review → Evidence.", [], ""),
        ],
        [
            "Architecture rules are assessed only against the Source Analysis snapshot bound in Integration Quality Review → Evidence.",
            "Not authoritative: newest.zip (SHA-256 abcdef012345) is a stored snapshot with architecture evidence, but it is not bound, so it was not assessed.",
        ]);
        var page = Open("architecture-rules");

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-rule]").Should().ContainSingle());
        page.Find("[data-testid=snt-rule]").QuerySelectorAll("td").Select(td => td.TextContent).Should().StartWith(["Not bound"]).And.Contain("Not assessed");
        page.Find("[data-testid=snt-rules-provenance]").TextContent.Should().Contain("no Source Analysis snapshot is bound").And.NotContain("newest.zip");
        page.Find("[data-testid=snt-rules-limitations]").TextContent.Should().Contain("Not authoritative: newest.zip");
        page.Markup.Should().NotContain("Conforms").And.NotContain("Potential deviation");
    }

    // ── History ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void History_is_filters_runs_and_export_only()
    {
        WithTarget();
        var page = Open("history");

        // 2026-12-11: ONE history (dry runs, journey runs, Utdanningsdata runs, period locks) in a kit Table; an empty one says so plainly.
        page.WaitForAssertion(() => page.Find("#snt-history [data-testid=snt-history-empty]").TextContent.Should().Contain("Ingen kjøringer ennå"));
        page.FindAll("#snt-history [data-testid=snt-history-table], #snt-history [data-testid=ijp-tabs], #snt-history [data-testid=ijp-overview]").Should().BeEmpty();
        _journeys.Calls.Should().Contain("history");
    }

    /// <summary>2026-12-13 (TEST-REPORT open observation: «the record button state is not restored after reload»): «Allerede registrert» lived
    /// only in the page's memory, so after a reload the button was enabled again and the server answered «allerede registrert». The page now reads
    /// the server's registered runs with the history: a registered run is disabled with the reason, another run stays registrable.</summary>
    [Fact]
    public void After_a_reload_a_run_the_server_already_registered_shows_Allerede_registrert_and_another_run_stays_registrable()
    {
        WithTarget();
        _context = new FrontendAnalysisContext { ActiveProfile = new FrontendAnalysisProfile { Id = "dev", Name = "DEV", EnvironmentType = FrontendEnvironmentType.Local } };
        var registered = new LocalPeriodLockRun(Guid.NewGuid(), "dev", "2026-11", LocalPeriodLockOutcome.Locked, 200, "Låst.", DateTimeOffset.UnixEpoch.AddDays(2));
        var fresh = new LocalPeriodLockRun(Guid.NewGuid(), "dev", "2026-10", LocalPeriodLockOutcome.Locked, 200, "Låst.", DateTimeOffset.UnixEpoch.AddDays(1));
        _journeys.Locks.AddRange([registered, fresh]);
        _journeys.RecordedRuns.Add($"lock-{registered.Id:N}");
        var projection = new Mock<ICurrentWorkspaceProjection>();
        projection.Setup(p => p.GetAsync()).ReturnsAsync(BirkNext.Web.Tests.Services.WorkspaceSnapshots.AllRoles(project: "import:m"));
        Services.AddSingleton(projection.Object);

        var page = Open("history");

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-record]").Should().HaveCount(2));
        var first = page.Find($"[data-testid=snt-record][data-run=lock-{registered.Id:N}]");
        first.HasAttribute("disabled").Should().BeTrue("the server says this run is already registered");
        first.GetAttribute("title").Should().StartWith("Allerede registrert");
        page.Find($"[data-testid=snt-record][data-run=lock-{fresh.Id:N}]").HasAttribute("disabled").Should().BeFalse("a run the server has not registered stays registrable");
        _journeys.Calls.Should().Contain("recorded:import:m");
    }

    [Fact]
    public void ReturningFromIdPortenTest_OpensTheRapportmottakRun()
    {
        WithTarget();
        Services.GetRequiredService<NavigationManager>().NavigateTo("integration-quality-review?view=skolenaervaer&altinn-sign-in=done");
        var page = Render<SkoleNaervaerPack>();

        page.FindAll(".snt-panel").Should().ContainSingle().Which.Id.Should().Be("snt-rapport");
        page.WaitForAssertion(() => page.Find("[data-testid=snt-rapport-run-toggle]").GetAttribute("aria-expanded").Should().Be("true"));
    }

    private sealed class FakeJourneys : IIntegrationJourneysApiService
    {
        public IntegrationJourneyPackView Pack { get; set; } = IntegrationJourneyPanelTests.SamplePack();
        public TestPackDescriptor Descriptor { get; set; } = SkolenaervaerDescriptor();
        public ArchitectureRuleReport? Rules { get; set; }
        public TestPackSourceGuidance? Guidance { get; set; }
        public BirkNext.SourceDomains.SourceConfigurationApplyResult? ApplyResult { get; set; }

        public Task<ActiveEventApiResult<BirkNext.SourceDomains.SourceConfigurationApplyResult>> ApplySourceGuidanceAsync(string environmentId, string packId, CancellationToken ct = default)
        {
            Calls.Add("apply-source");
            return Task.FromResult(new ActiveEventApiResult<BirkNext.SourceDomains.SourceConfigurationApplyResult>(ApplyResult, ApplyResult is null ? "refused" : null, HttpStatusCode.OK));
        }

        public Task<ActiveEventApiResult<TestPackSourceGuidance>> SourceGuidanceAsync(string environmentId, string packId, CancellationToken ct = default)
        {
            Calls.Add("source-guidance");
            return Task.FromResult(new ActiveEventApiResult<TestPackSourceGuidance>(Guidance, Guidance is null ? "none" : null, HttpStatusCode.OK));
        }
        public List<string> Calls { get; } = [];
        public List<IntegrationJourneyRunRequest> Started { get; } = [];

        /// <summary>The descriptor the backend's generic describer produces for the Skolenærvær pack (see TestPackArchitectureTests).</summary>
        public static TestPackDescriptor SkolenaervaerDescriptor() => new()
        {
            PackId = "skolenaervaer", PackVersion = "1", DisplayName = "Skolenærvær Testing",
            Journeys =
            [
                new("utdanningsdata", "Utdanningsdata", "BiRK → Debezium → Event Hub → SkoleAdapter → Utdanning", JourneyExecutionMode.DelegatedToActiveEvent, "skolenaervaer.cdc"),
                new("rapportmottak", "Rapportmottak", "Altinn → MU → MM → Skolenærværsrapport", JourneyExecutionMode.JourneyRunner, null),
                new("periodeavslutning", "Periodeavslutning", "Skolenærværsrapport → Service Bus → Bufdata", JourneyExecutionMode.JourneyRunner, null),
            ],
            VerificationViews = [new("message-verification", "Runtime Message Verification", TestPackViewKind.Verification, "rapportmottak", "message-verification", "Read-only verification of what happened to one message.")],
            RuleIds = ["mm-no-person", "rapport-person"], SupportsHistory = true,
            Navigation =
            [
                new("Overview", [new("overview", "Overview", TestPackViewKind.Overview)]),
                new("Journeys", [new("utdanningsdata", "Utdanningsdata", TestPackViewKind.Journey, "utdanningsdata"), new("rapportmottak", "Rapportmottak", TestPackViewKind.Journey, "rapportmottak"),
                    new("periodeavslutning", "Periodeavslutning", TestPackViewKind.Journey, "periodeavslutning")]),
                new("Security", [new("security", "Security / Gradert tilgang", TestPackViewKind.Security, Description: "From the shared Security Classification evidence.")]),
                new("Verify", [new("message-verification", "Runtime Message Verification", TestPackViewKind.Verification, "rapportmottak", "message-verification"), new("architecture-rules", "Source / Architecture Checks", TestPackViewKind.Rules)]),
                new("History", [new("history", "History", TestPackViewKind.History)]),
            ],
        };

        public Task<ActiveEventApiResult<IReadOnlyList<TestPackDescriptor>>> TestPacksAsync(CancellationToken ct = default)
        {
            Calls.Add("test-packs");
            return Task.FromResult(new ActiveEventApiResult<IReadOnlyList<TestPackDescriptor>>([Descriptor], null, HttpStatusCode.OK));
        }

        /// <summary>When set, the pack read waits for it (a load still in flight when the tester leaves the page).</summary>
        public TaskCompletionSource? PacksGate { get; set; }

        public async Task<ActiveEventApiResult<IReadOnlyList<IntegrationJourneyPackView>>> PacksAsync(string environmentId, CancellationToken ct = default)
        {
            Calls.Add("packs");
            if (PacksGate is { } gate) await gate.Task;
            return new ActiveEventApiResult<IReadOnlyList<IntegrationJourneyPackView>>([Pack], null, HttpStatusCode.OK);
        }

        public Task<ActiveEventApiResult<ArchitectureRuleReport>> RulesAsync(string environmentId, string packId, CancellationToken ct = default)
        {
            Calls.Add("rules");
            if (Rules is { } rules) return Task.FromResult(new ActiveEventApiResult<ArchitectureRuleReport>(rules, null, HttpStatusCode.OK));
            return Task.FromResult(new ActiveEventApiResult<ArchitectureRuleReport>(new ArchitectureRuleReport(packId, Guid.NewGuid(), "source.zip",
            [
                new("rapport-person", "Skolenærværsrapport owns the Person lookup", "Skolenærværsrapport", "Person", ArchitectureRuleExpectation.MustDependOn, ArchitectureRuleOutcome.NotAssessed,
                    "Not source verified.", [], "Source Analysis snapshot source.zip"),
                new("mm-no-person", "MM performs no Person lookup", "MM", "Person", ArchitectureRuleExpectation.MustNotDependOn, ArchitectureRuleOutcome.PotentialDeviation,
                    "Potential deviation.", [new("MM/Program.cs", 42, "AddHttpClient<IPersonClient>", "Http dependency")], "Source Analysis snapshot source.zip"),
            ], ["Rules are evaluated on source structure only. They do not prove which calls happen at runtime."]), null, HttpStatusCode.OK));
        }

        public Task<ActiveEventApiResult<IntegrationJourneyRun>> StartAsync(IntegrationJourneyRunRequest request, CancellationToken ct = default)
        {
            Started.Add(request);
            return Task.FromResult(new ActiveEventApiResult<IntegrationJourneyRun>(null, "Not in this test.", HttpStatusCode.BadRequest));
        }

        public Task<ActiveEventApiResult<IntegrationJourneyRun>> GetAsync(Guid runId, CancellationToken ct = default) =>
            Task.FromResult(new ActiveEventApiResult<IntegrationJourneyRun>(null, "Not found.", HttpStatusCode.NotFound));

        public Task<ActiveEventApiResult<IReadOnlyList<IntegrationJourneyRunSummary>>> HistoryAsync(string environmentId, string packId, string? journeyId, JourneyRunState? state, CancellationToken ct = default)
        {
            Calls.Add("history");
            return Task.FromResult(new ActiveEventApiResult<IReadOnlyList<IntegrationJourneyRunSummary>>([], null, HttpStatusCode.OK));
        }

        // ── Skolenærvær med ett klikk (2026-12-06) ──
        public SkoleNaervaerDryRunResult? DryRun { get; set; }
        public List<SkoleNaervaerDryRun> StoredDryRuns { get; } = [];
        public List<LocalPeriodLockRun> Locks { get; } = [];
        public List<LocalPeriodLockRequest> LockRequests { get; } = [];
        public SkoleNaervaerCleanupResult? Cleanup { get; set; }

        public Task<ActiveEventApiResult<SkoleNaervaerDryRunResult>> SkoleNaervaerDryRunAsync(string environmentId, CancellationToken ct = default)
        {
            Calls.Add($"sn-dry-run:{environmentId}");
            if (DryRun?.Run is { } run) StoredDryRuns.Insert(0, run);
            return Task.FromResult(new ActiveEventApiResult<SkoleNaervaerDryRunResult>(DryRun, DryRun is null ? "Not available." : null, HttpStatusCode.OK));
        }

        public Task<ActiveEventApiResult<IReadOnlyList<SkoleNaervaerDryRun>>> SkoleNaervaerDryRunsAsync(string environmentId, CancellationToken ct = default)
        {
            Calls.Add("sn-dry-runs");
            return Task.FromResult(new ActiveEventApiResult<IReadOnlyList<SkoleNaervaerDryRun>>([.. StoredDryRuns], null, HttpStatusCode.OK));
        }

        public Task<ActiveEventApiResult<LocalPeriodLockRun>> SkoleNaervaerLocalPeriodLockAsync(LocalPeriodLockRequest request, CancellationToken ct = default)
        {
            LockRequests.Add(request);
            var run = new LocalPeriodLockRun(Guid.NewGuid(), request.EnvironmentId, request.Period, LocalPeriodLockOutcome.AlreadyLocked, 409, $"Perioden {request.Period} er allerede låst.", DateTimeOffset.UnixEpoch);
            Locks.Insert(0, run);
            return Task.FromResult(new ActiveEventApiResult<LocalPeriodLockRun>(run, null, HttpStatusCode.OK));
        }

        public Task<ActiveEventApiResult<IReadOnlyList<LocalPeriodLockRun>>> SkoleNaervaerLocalPeriodLocksAsync(string environmentId, CancellationToken ct = default)
        {
            Calls.Add("sn-locks");
            return Task.FromResult(new ActiveEventApiResult<IReadOnlyList<LocalPeriodLockRun>>([.. Locks], null, HttpStatusCode.OK));
        }

        /// <summary>2026-12-13: the runs the server has registered in testplaner.</summary>
        public List<string> RecordedRuns { get; } = [];

        public Task<ActiveEventApiResult<IReadOnlyList<string>>> RecordedIntegrationReviewRunsAsync(string projectKey, CancellationToken ct = default)
        {
            Calls.Add($"recorded:{projectKey}");
            return Task.FromResult(new ActiveEventApiResult<IReadOnlyList<string>>([.. RecordedRuns], null, HttpStatusCode.OK));
        }

        public Task<ActiveEventApiResult<SkoleNaervaerCleanupResult>> SkoleNaervaerCleanupAsync(string environmentId, CancellationToken ct = default)
        {
            Calls.Add($"sn-cleanup:{environmentId}");
            if (Cleanup is not null) { StoredDryRuns.Clear(); Locks.Clear(); }
            return Task.FromResult(new ActiveEventApiResult<SkoleNaervaerCleanupResult>(Cleanup, Cleanup is null ? "Not available." : null, HttpStatusCode.OK));
        }
    }

    // ── Skolenærvær med ett klikk (2026-12-06) ──────────────────────────────────────────────────────────────────────────

    private static SkoleNaervaerDryRun DryRun(params SkoleNaervaerDryRunScenario[] scenarios) => new(Guid.NewGuid(), "dev", DateTimeOffset.UnixEpoch, scenarios);

    private static SkoleNaervaerDryRunScenario DryScenario(string id, bool ready, string? note = null) =>
        new("rapportmottak", "Rapportmottak", id, $"Scenario {id}", ready, ready, ready ? [] : ["Mangler Altinn-app."], note);

    private void WithTargetOfType(FrontendEnvironmentType type)
    {
        WithTarget();
        _context.ActiveProfile.EnvironmentType = type;
    }

    [Fact]
    public void Without_a_Target_Environment_there_is_no_one_click_panel()
    {
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-nav]").Should().ContainSingle());
        page.FindAll("[data-testid=snt-quickrun]").Should().BeEmpty();
        _journeys.Calls.Should().NotContain(c => c.StartsWith("sn-"), "nothing environment-scoped is read without an environment");
    }

    [Fact]
    public void The_one_click_panel_shows_once_an_environment_is_active_and_links_to_the_real_call_testplan()
    {
        WithTargetOfType(FrontendEnvironmentType.Development);
        var page = Open();

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-quickrun]").Should().ContainSingle());
        page.Find("[data-testid=snt-run-all]").TextContent.Should().Be("Kjør alle tester");
        page.Find("[data-testid=snt-cleanup]").TextContent.Should().Be("Rydd opp etter kjøring");
        page.FindAll("[data-testid=snt-dry-run]").Should().BeEmpty("nothing has run yet");
        page.Find("[data-testid=snt-real-calls-aqr]").GetAttribute("href").Should().Be(ApiTestPlansPresentation.Href("m2lb-skolenaervaer-api-ende-til-ende"));
        _journeys.Calls.Should().Contain("sn-dry-runs").And.NotContain(c => c.StartsWith("sn-default-setup"), "the default setup is applied by the seed engine only");
        _journeys.Calls.Should().NotContain("sn-locks", "period locks are read for a Local environment only");
    }

    [Fact]
    public void The_one_click_run_comes_after_the_view_and_after_its_own_setup_and_its_result_after_it()
    {
        WithTargetOfType(FrontendEnvironmentType.Development);
        _journeys.DryRun = new SkoleNaervaerDryRunResult(DryRun(DryScenario("a", true), DryScenario("b", false)), null);
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-run-all]").Should().ContainSingle());
        page.Find("[data-testid=snt-run-all]").Click();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-dry-run]").Should().ContainSingle());

        // 2026-12-13 layout rule: the view's own setup (Oversikt) first; in the one-click panel the default setup and the real-call
        // alternative above «Kjør alle tester», the stored dry run after it.
        var order = new[] { "snt-context", "snt-quickrun", "snt-default-setup", "snt-real-calls", "snt-run-bar", "snt-run-all", "snt-dry-run" }
            .Select(id => page.Markup.IndexOf($"data-testid=\"{id}\"", StringComparison.Ordinal)).ToList();
        order.Should().OnlyContain(position => position >= 0).And.BeInAscendingOrder();
        page.Find("[data-testid=snt-run-bar]").HasAttribute("data-ui-action-bar").Should().BeTrue("the kit ActionBar holds the run");
        page.Find("[data-testid=snt-cleanup]").Closest("[data-testid=snt-run-bar]").Should().NotBeNull("no control was lost in the move");
    }

    [Fact]
    public void The_default_setup_names_its_owners_and_is_never_applied_by_opening_the_tab()
    {
        WithTargetOfType(FrontendEnvironmentType.Development);
        var page = Open();

        page.WaitForAssertion(() => page.Find("[data-testid=snt-default-setup]").TextContent.Should()
            .Contain("Connected Systems → Altinn").And.Contain("Integration Catalog"));
        _journeys.Calls.Should().NotContain(c => c.StartsWith("sn-default-setup"));
    }

    [Fact]
    public void Run_all_starts_the_dry_run_and_shows_the_stored_scenarios()
    {
        WithTargetOfType(FrontendEnvironmentType.Development);
        _journeys.DryRun = new SkoleNaervaerDryRunResult(DryRun(DryScenario("a", true, "Ekte innsending krever Local Tester trust."), DryScenario("b", false)), null);
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-run-all]").Should().ContainSingle());

        page.Find("[data-testid=snt-run-all]").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-dry-run]").Should().ContainSingle());
        _journeys.Calls.Should().Contain("sn-dry-run:dev");
        var run = page.Find("[data-testid=snt-dry-run]");
        run.GetAttribute("data-ready").Should().Be("1");
        run.GetAttribute("data-blocked").Should().Be("1");
        run.TextContent.Should().Contain("1 av 2 scenarioer er klare – 1 mangler noe (se under).");
        var scenarios = page.FindAll("[data-testid=snt-dry-run-scenario]");
        scenarios.Select(s => s.GetAttribute("data-ready")).Should().Equal("true", "false");
        scenarios[0].TextContent.Should().Contain("Rapportmottak – Scenario a").And.Contain("XML laget");
        scenarios[1].TextContent.Should().Contain("Mangler Altinn-app.");
        page.Find("[data-testid=snt-real-send-note]").TextContent.Should().Be("Ekte innsending krever Local Tester trust.");
        page.FindAll("[data-testid=snt-dry-run-count]").Should().BeEmpty("one stored run");

        page.Find("[data-testid=snt-run-all]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=snt-dry-run-count]").TextContent.Should().StartWith("2 lagrede kjøringer"));
    }

    [Fact]
    public void A_refused_run_says_why_and_stores_nothing()
    {
        WithTargetOfType(FrontendEnvironmentType.Development);
        _journeys.DryRun = new SkoleNaervaerDryRunResult(null, "Skolenærvær-pakken gjelder ikke dette målmiljøet.");
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-run-all]").Should().ContainSingle());

        page.Find("[data-testid=snt-run-all]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=snt-quickrun-message]").TextContent.Should().Be("Skolenærvær-pakken gjelder ikke dette målmiljøet."));
        page.FindAll("[data-testid=snt-dry-run]").Should().BeEmpty();
    }

    [Fact]
    public void Cleanup_removes_the_stored_runs_and_says_what_it_removed()
    {
        WithTargetOfType(FrontendEnvironmentType.Development);
        _journeys.StoredDryRuns.Add(DryRun(DryScenario("a", true)));
        _journeys.StoredDryRuns.Add(DryRun(DryScenario("a", true)));
        _journeys.Cleanup = new SkoleNaervaerCleanupResult("dev", 2, 0, "En låst periode forblir låst.");
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-dry-run]").Should().ContainSingle("stored runs are read on load"));
        page.Find("[data-testid=snt-dry-run-count]").TextContent.Should().StartWith("2 lagrede kjøringer");

        page.Find("[data-testid=snt-cleanup]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=snt-quickrun-message]").TextContent.Should()
            .Be("Ryddet: 2 tørrkjøringer og 0 periodelåsforsøk fjernet. En låst periode forblir låst."));
        _journeys.Calls.Should().Contain("sn-cleanup:dev");
        page.FindAll("[data-testid=snt-dry-run]").Should().BeEmpty();
    }

    [Fact]
    public void A_refused_cleanup_shows_the_error_and_keeps_the_runs()
    {
        WithTargetOfType(FrontendEnvironmentType.Development);
        _journeys.StoredDryRuns.Add(DryRun(DryScenario("a", true)));
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-dry-run]").Should().ContainSingle());

        page.Find("[data-testid=snt-cleanup]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=snt-quickrun-message]").TextContent.Should().Be("Not available."));
        page.FindAll("[data-testid=snt-dry-run]").Should().ContainSingle();
    }

    [Theory]
    [InlineData(FrontendEnvironmentType.Development)]
    [InlineData(FrontendEnvironmentType.Test)]
    [InlineData(FrontendEnvironmentType.QA)]
    [InlineData(FrontendEnvironmentType.Production)]
    public void The_period_lock_is_not_offered_outside_a_Local_environment(FrontendEnvironmentType type)
    {
        WithTargetOfType(type);
        var page = Open();
        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-quickrun]").Should().ContainSingle());
        page.FindAll("[data-testid=snt-period-lock]").Should().BeEmpty();
    }

    [Fact]
    public void A_Local_environment_offers_the_period_lock_and_an_existing_lock_is_not_a_failure()
    {
        WithTargetOfType(FrontendEnvironmentType.Local);
        var page = Open();

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-period-lock]").Should().ContainSingle());
        _journeys.Calls.Should().Contain("sn-locks");
        page.Find("[data-testid=snt-lock-url]").GetAttribute("value").Should().Be(SkoleNaervaerQuickRun.DefaultSkoleServiceUrl);
        page.Find("[data-testid=snt-lock-period]").Change("2026-10");

        page.Find("[data-testid=snt-lock-run]").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=snt-lock-entry]").Should().ContainSingle());
        var request = _journeys.LockRequests.Should().ContainSingle().Subject;
        request.EnvironmentId.Should().Be("dev");
        request.EnvironmentType.Should().Be("Local");
        request.SkoleServiceUrl.Should().Be(SkoleNaervaerQuickRun.DefaultSkoleServiceUrl);
        request.Period.Should().Be("2026-10");
        var entry = page.Find("[data-testid=snt-lock-entry]");
        entry.GetAttribute("data-outcome").Should().Be("AlreadyLocked");
        entry.QuerySelector(".ui-tag")!.GetAttribute("data-color").Should().Be("Success");
        entry.QuerySelector(".ui-tag")!.TextContent.Should().Be("Allerede låst");
        page.Find("[data-testid=snt-quickrun-message]").TextContent.Should().Be("Perioden 2026-10 er allerede låst.");
    }

    [Fact]
    public void Rapportmottak_execution_splits_manual_and_automated_from_connected_systems_and_verification_stays_not_verified()
    {
        WithTarget();
        var altinn = new Mock<IAltinnEnvironmentApiService>();
        altinn.Setup(a => a.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ActiveEventApiResult<AltinnEnvironmentView>(new AltinnEnvironmentView
        {
            ManualReadiness = new("manual", "Manual test readiness", AltinnReadinessState.Ready, ""),
            AutomatedReadiness = new("automated", "Automated BirkNext execution", AltinnReadinessState.Blocked, "Unattended client incomplete"),
        }, null));
        Services.AddSingleton(altinn.Object);
        _journeys.Pack = IntegrationJourneyPanelTests.SamplePack();
        var page = Open();

        page.WaitForAssertion(() => page.FindAll("[data-journey=rapportmottak] [data-testid=snt-exec-manual]").Should().ContainSingle());
        page.Find("[data-journey=rapportmottak] [data-testid=snt-exec-manual] .ui-tag").TextContent.Should().Be("Manual: Ready");
        page.Find("[data-journey=rapportmottak] [data-testid=snt-exec-automated] .ui-tag").TextContent.Should().Be("Automated: Blocked", "never one generic Not ready");
        State(page.Find("[data-journey=rapportmottak] td[data-label='Verification']")).Should().Be("Not verified", "no runtime evidence is not a failure and never Ready");
        page.FindAll("[data-journey=utdanningsdata] [data-testid=snt-exec-manual]").Should().BeEmpty("only a journey with an Altinn system has that split");
        altinn.Verify(a => a.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        altinn.VerifyNoOtherCalls();
        _integrations.Invocations.Select(i => i.Method.Name).Should().OnlyContain(name => name.StartsWith("List") || name.StartsWith("Get"), "the page reads; it never writes configuration");
    }
}
