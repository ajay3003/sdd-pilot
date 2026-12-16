using BirkNext.HeadlessE2E;
using BirkNext.Ui;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Readiness;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14 Headless E2E pages (Norwegian): Oversikt with prerequisites never greener than the facts (the user's word is «Bekreftet av bruker»),
/// Flyter with inputs from Test Data, Generer og gjennomgå with the diff (library collapsed), «Godkjenn og send» disabled with its reason and the
/// prefilled «Opprett pull request» link, Resultater with the TRX file picker and Blokkert kept apart from Feilet; hidden in Feature Visibility = a notice only; kit components only.
/// 2026-12-15 (Oppsett removed): the repository is the Git Sources link with the role «Test automation», the pipeline values are System Settings ›
/// Azure DevOps › Pipelines (AdoPipelinesSettings), the QA environment is the active
/// Target Environment shown on Oversikt, the test children are in Test Data (HeadlessE2eTestDataCard), and /headless-e2e/setup goes to Oversikt.
/// </summary>
public sealed class HeadlessE2ePageTests : BunitContext
{
    private const string PrUrl = "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests/pullrequestcreate?sourceRef=birknext/headless-e2e/20261214-0930&targetRef=main";
    private readonly Mock<IHeadlessE2eApiService> _api = new();
    private readonly FeatureVisibilityService _features = new();
    private FrontendAnalysisProfile? _active;
    private readonly FrontendAnalysisSettings _settings = new()
    {
        Profiles =
        [
            new() { Id = "m2lb-qa", Name = "M2LB QA", EnvironmentType = FrontendEnvironmentType.QA, TargetUrl = "https://m2lb-qa.example.test", RestBaseUrl = "https://m2lb-qa.example.test/api" },
            new() { Id = "m2lb-prod", Name = "M2LB PROD", EnvironmentType = FrontendEnvironmentType.Production, TargetUrl = "https://m2lb.example.test" },
        ],
    };
    private HeadlessE2eOverview _overview = Overview();
    private HeadlessE2ePrepareResult _prepare = Prepared();
    private HeadlessE2eSendRequest? _sentRequest;
    private HeadlessE2eSettingsUpdate? _savedUpdate;
    private (string Name, byte[] Content)? _importedFile;
    private List<HeadlessE2eRunView> _runs = [];
    // Phase 2 (Flyter)
    private List<HeadlessE2eFlowView> _flowList = [Flow()];
    private HeadlessE2eSavedCallsView? _savedCalls = new("M2LB QA", null,
    [
        new("s-search", "SearchBarn", "GraphQL", "Person", "POST", "/api/person/graphql", "SearchBarn", "Query", 200, DateTimeOffset.Parse("2026-12-14T08:00:00Z"), true, null),
        new("s-tjenester", "GetTjenesterForBarn", "GraphQL", "Tjeneste", "POST", "/api/tjeneste/graphql", "GetTjenesterForBarn", "Query", 200, DateTimeOffset.Parse("2026-12-14T08:01:00Z"), true, null),
        new("s-mutation", "LagreNotat", "GraphQL", "Person", "POST", "/api/person/graphql", "LagreNotat", "Mutation", 200, DateTimeOffset.Parse("2026-12-14T08:02:00Z"), true,
            "Bare spørringer (query) kan være med; en GraphQL-mutation endrer data."),
    ]);
    private static readonly IReadOnlyList<HeadlessE2eTestDataOption> Options =
    [
        new("{testdata:qa-testbarn/anand-ordinaert/birkId}", "qa-testbarn › anand-ordinaert › birkId", "B022-0059"),
        new("{testdata:qa-testbarn/anand-k1/birkId}", "qa-testbarn › anand-k1 › birkId", "B022-0098"),
    ];
    private HeadlessE2eProposeRequest? _proposed;
    private HeadlessE2eFlowEdit? _edited;
    private (string Id, string By)? _approved;
    private HeadlessE2eApproveRequest? _approveRequest;
    private string? _deleted;
    // Proof of concept: checks, flows from code, refresh, identities.
    private HeadlessE2eSendCheck _sendCheck = new("p1", true, [new("approved", "Bare godkjente testflyter", HeadlessE2eCheckState.Ok, "1 testflyt, godkjent slik den er.")], DateTimeOffset.Parse("2026-12-14T09:30:00Z"));
    private HeadlessE2eSourceView _source = new("Ingen operasjoner funnet. Importer M2LB under Prosjektkilder (Source Analysis) først; da kan testflyter foreslås fra koden.", null, [], []);
    private HeadlessE2eCodeProposeRequest? _fromCode;
    private bool? _pipelineCreated;
    private string? _refreshed;

    private static HeadlessE2eOverview Overview(params HeadlessE2eFlowResultView[] flows) => new()
    {
        Prerequisites =
        [
            new("git", "Git og Git Credential Manager på denne maskinen", HeadlessE2ePrerequisiteState.Found, "Funnet", "Git 2.47."),
            new("repository", "Repoet M2lbE2eTests: skrivetilgang for grener", HeadlessE2ePrerequisiteState.NotConfirmed, "Opprettet – tilgang ikke bekreftet", "Bekreftes ved første push.", "Åpne System Settings › Git Sources", "/admin/system-settings?section=git-sources#gss-test-automation"),
            new("role", "testbruker01 har rolle som kan lese B022-0059", HeadlessE2ePrerequisiteState.UserConfirmed, "Bekreftet av bruker (manuelt)", "Første grønne kjøring bekrefter det."),
            new("secret", "Variabelgruppe M2lbE2eTests med hemmelig E2E_TEST_PASSWORD (Pipelines › Library), og pipelinen har tilgang til gruppen", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet", "Bekreftes av en TRX."),
        ],
        Flows = flows.Length > 0 ? flows : [new("hl-e2e:barneprofil", "Barneprofil", HeadlessE2eStatus.IkkeKjort, null, "Ingen resultater importert ennå.", [])],
        BirkNextVersion = "1.0.0",
    };

    private static HeadlessE2ePrepareResult Prepared(params HeadlessE2eDriftView[] drift) => new()
    {
        PreviewId = "p1", State = HeadlessE2ePrepareState.Ready, Message = "9 fil(er) endres; 1 testflyt(er) er lagt til eller endret.", Branch = "birknext/headless-e2e/20261214-0930",
        Flows = [new("hl-e2e:barneprofil", "Barneprofil", "lagt til")], Drift = drift,
        Files =
        [
            new("tests/Flows/BarneprofilTests.cs", HeadlessE2eFileChangeKind.Added, false, "diff --git a/x b/x\n@@ -0,0 +1,2 @@\n+public sealed class BarneprofilTests\n+{\n", false),
            new("testdata/qa.json", HeadlessE2eFileChangeKind.Added, false, "@@ -0,0 +1 @@\n+{ \"child.birkId\": \"B022-0059\" }\n", false),
            new("lib/BirkNext.E2E.Runtime/E2eRunner.cs", HeadlessE2eFileChangeKind.Added, true, "@@ -0,0 +1 @@\n+namespace BirkNext.E2E.Runtime;\n", false),
        ],
        PullRequestTitle = "Headless E2E: 1 testflyt oppdatert (BirkNext 1.0.0)", PullRequestDescription = "Generert av BirkNext.",
    };

    private static HeadlessE2eFlowView Flow() => new("hl-e2e:barneprofil", "Barneprofil", "Saksbehandler åpner barnets profil.", "Hovedsaksbehandler", "Leser bare", "BirkNext (levert med, godkjent for første versjon)",
        [new("child.birkId", "Testbarnets BirkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}", "B022-0059", null)],
        [new(1, "Søk etter barnet", "/api/person", "GraphQL", "POST", "/api/person/graphql", "SearchBarn", "query SearchBarn { x }", "{\"birkId\":\"{input:child.birkId}\"}", ["barnId fra $.data.x"], ["Ett treff"], "Source:M2LB")],
        [new(5, "Henvisning og handlingsplan", "Ingen API ennå (stub i M2LB-frontenden).")], []);

    /// <summary>A flow proposed from saved calls (stand-in values; B022-0059 comes from Test Data).</summary>
    private static HeadlessE2eFlowView SavedCallsFlow() => new("hl-e2e:barn-og-tjenester", "Barn og tjenester", "Saksbehandler søker opp barnet og ser tjenestene.", "Hovedsaksbehandler", "Leser bare", "Ikke godkjent",
        [new("child.birkId", "Testbarnets BirkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}", "B022-0059", null)],
        [
            new(1, "SearchBarn", "/api/person", "GraphQL", "POST", "/api/person/graphql", "SearchBarn", "query SearchBarn { x }", "{\"criteria\":{\"birkId\":\"{input:child.birkId}\"}}", ["barnRegistreringId fra data.searchBarn.results[0].barnRegistreringId"], ["HTTP-status er 2xx"], "Lagret kall")
            {
                Key = "s1", SourceCall = "SearchBarn (lagret 14.12.2026 09:00)",
                CheckItems = [new(0, "HTTP-status er 2xx", "Status", true, "Kallet svarte 200"), new(1, "data.searchBarn.totalCount finnes", "Present", false, "Feltet var med i svaret")],
            },
            new(2, "GetTjenesterForBarn", "/api/tjeneste", "GraphQL", "POST", "/api/tjeneste/graphql", "GetTjenesterForBarn", "query T { x }", "{\"barnId\":\"{var:barnRegistreringId}\"}", [], ["HTTP-status er 2xx"], "Lagret kall")
            {
                Key = "s2", CheckItems = [new(0, "HTTP-status er 2xx", "Status", true, "Kallet svarte 200")],
            },
        ], [], [])
    {
        Source = "SavedCalls", SourceText = "Lagrede kall", State = HeadlessE2eFlowState.Utkast, StateReason = "Ikke godkjent ennå.",
        Variables = [new("barnRegistreringId", 1, "SearchBarn", "data.searchBarn.results[0].barnRegistreringId", ["Steg 2 «GetTjenesterForBarn»: variables.barnId"])],
        Notes = ["Spørringsparameteren «token» er tatt ut."],
    };

    public HeadlessE2ePageTests()
    {
        _api.Setup(a => a.OverviewAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (_overview, (string?)null));
        _api.Setup(a => a.FlowsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((IReadOnlyList<HeadlessE2eFlowView>?)_flowList, (string?)null));
        _api.Setup(a => a.SavedCallsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (_savedCalls, (string?)null));
        _api.Setup(a => a.TestDataOptionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((IReadOnlyList<HeadlessE2eTestDataOption>?)Options, (string?)null));
        _api.Setup(a => a.ProposeAsync(It.IsAny<HeadlessE2eProposeRequest>(), It.IsAny<CancellationToken>()))
            .Callback<HeadlessE2eProposeRequest, CancellationToken>((r, _) => _proposed = r)
            .ReturnsAsync(() => new HeadlessE2eProposeResult(true, "Foreslått testflyt «Barn og tjenester» med 2 steg; 1 kall er ikke tatt med. Se over og godkjenn den.", SavedCallsFlow(),
                [new("s-mutation", "LagreNotat", "Bare spørringer (query) kan være med; en GraphQL-mutation endrer data.")], []));
        _api.Setup(a => a.EditFlowAsync(It.IsAny<string>(), It.IsAny<HeadlessE2eFlowEdit>(), It.IsAny<CancellationToken>()))
            .Callback<string, HeadlessE2eFlowEdit, CancellationToken>((_, e, _) => _edited = e)
            .ReturnsAsync(() => new HeadlessE2eFlowActionResult(true, "Lagret. Godkjenn testflyten for å generere den.", SavedCallsFlow() with { Name = _edited!.Name }, []));
        _api.Setup(a => a.ApproveFlowAsync(It.IsAny<string>(), It.IsAny<HeadlessE2eApproveRequest>(), It.IsAny<CancellationToken>()))
            .Callback<string, HeadlessE2eApproveRequest, CancellationToken>((id, r, _) => { _approved = (id, r.ApprovedBy); _approveRequest = r; })
            .ReturnsAsync(() => new HeadlessE2eFlowActionResult(true, "«Barn og tjenester» er godkjent.", SavedCallsFlow() with { State = HeadlessE2eFlowState.Godkjent, ApprovedBy = "Ajay", StateReason = "Godkjent av Ajay" }, []));
        _api.Setup(a => a.DeleteFlowAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<string, CancellationToken>((id, _) => _deleted = id).ReturnsAsync((string?)null);
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (new HeadlessE2eSettingsView
        {
            TestAccountFromUnattendedLogin = "testbruker01@example.test", WorkingFolder = @"C:\App_Data\headless-e2e\repository", GitVersion = "2.47.0", CredentialManagerFound = true, RoleConfirmedByUser = true,
            IntegrationReporter = "skolenaervaer-reporter-default", ApprovedAltinnApps = ["buf/skolenaervaer"],
            IntegrationChildOptions = [new("skolenaervaer-child-default", "Skolenærvær default child"), new("nattlig-barn", "Nattlig integrasjonsbarn")],
            IntegrationReporterOptions = [new("skolenaervaer-reporter-default", "Skolenærvær default reporter")],
        }, (string?)null));
        _api.Setup(a => a.SaveSettingsAsync(It.IsAny<HeadlessE2eSettingsUpdate>(), It.IsAny<CancellationToken>()))
            .Callback<HeadlessE2eSettingsUpdate, CancellationToken>((u, _) => _savedUpdate = u).ReturnsAsync(() => (new HeadlessE2eSettingsView(), (IReadOnlyList<string>)[]));
        _api.Setup(a => a.PrepareAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _prepare);
        _api.Setup(a => a.SendAsync(It.IsAny<HeadlessE2eSendRequest>(), It.IsAny<CancellationToken>()))
            .Callback<HeadlessE2eSendRequest, CancellationToken>((r, _) => _sentRequest = r)
            .ReturnsAsync(() => new HeadlessE2eSendResult { Sent = true, Branch = "birknext/headless-e2e/20261214-0930", PullRequestCreateUrl = PrUrl, PullRequestTitle = "Headless E2E: 1 testflyt oppdatert (BirkNext 1.0.0)", PullRequestDescription = "Generert av BirkNext.", Message = "Grenen er sendt." });
        _api.Setup(a => a.RunsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((IReadOnlyList<HeadlessE2eRunView>?)_runs, (string?)null));
        _api.Setup(a => a.ImportAsync(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, byte[], CancellationToken>((n, c, _) => _importedFile = (n, c))
            .ReturnsAsync(() => new HeadlessE2eImportResult(true, "Importert.", Run()));
        _api.Setup(a => a.SendCheckAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => ((HeadlessE2eSendCheck?)_sendCheck, (string?)null));
        _api.Setup(a => a.SetupCheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((HeadlessE2eSetupCheck?)new HeadlessE2eSetupCheck(
        [
            new("git", "Git på denne maskinen", HeadlessE2eCheckState.Ok, "Git 2.47.0 er funnet."),
            new("gcm", "Pålogging mot Azure DevOps (Git Credential Manager)", HeadlessE2eCheckState.Unknown, "Kan ikke leses uten å spørre deg om pålogging.",
                "Klon repoet én gang med git i et terminalvindu.", "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests"),
            new("testdata", "Test Data for godkjente testflyter", HeadlessE2eCheckState.Problem, "Test Data «us51990-barn» finnes ikke.", "Velg Test Data under Testflyter eller i Test Data.", "/headless-e2e/flows"),
        ], DateTimeOffset.Parse("2026-12-14T09:30:00Z")), (string?)null));
        _api.Setup(a => a.SourceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((HeadlessE2eSourceView?)_source, (string?)null));
        _api.Setup(a => a.ProposeFromCodeAsync(It.IsAny<HeadlessE2eCodeProposeRequest>(), It.IsAny<CancellationToken>()))
            .Callback<HeadlessE2eCodeProposeRequest, CancellationToken>((r, _) => _fromCode = r)
            .ReturnsAsync(() => new HeadlessE2eProposeResult(true, "Foreslått testflyt «Barneprofil fra kode» med 1 steg. Se over og godkjenn den.", SavedCallsFlow() with { Name = "Barneprofil fra kode", Source = "SourceCode", SourceText = "Forslag fra kode" }, [], []));
        _api.Setup(a => a.PipelineCreatedAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).Callback<bool, CancellationToken>((c, _) => _pipelineCreated = c).ReturnsAsync((string?)null);
        _api.Setup(a => a.RefreshPreviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => ((HeadlessE2eRefreshPreview?)new HeadlessE2eRefreshPreview(true,
            "1 steg har en endret operasjon.", [new("s2", "GetTjenesterForBarn", "POST /api/tjeneste/graphql\nquery T { x }", "POST /api/tjeneste/graphql\nquery T { x kjonn }", true)]), (string?)null));
        _api.Setup(a => a.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<string, CancellationToken>((id, _) => _refreshed = id)
            .ReturnsAsync(() => new HeadlessE2eFlowActionResult(true, "Oppdatert. Testflyten er et Utkast til du godkjenner den på nytt.", SavedCallsFlow() with { State = HeadlessE2eFlowState.Utkast }, []));
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(s => s.IsLoaded).Returns(true);
        settings.SetupGet(s => s.Settings).Returns(() => _settings);
        settings.SetupGet(s => s.ActiveProfile).Returns(() => _active);
        _features.ApplyLocalFlags(new FeatureVisibilityDto());
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(settings.Object);
        Services.AddSingleton(_features);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static HeadlessE2eRunView Run() => new()
    {
        Id = "r1", FileName = "headless-e2e.trx", ImportedAt = DateTimeOffset.Parse("2026-12-15T06:00:00Z"),
        Flows = [new("hl-e2e:barneprofil", "Barneprofil", HeadlessE2eStatus.Blokkert, "Rolle", "Steg 1: QA svarte 403. testbruker01 mangler rollen.",
            [new(1, "Søk etter barnet", HeadlessE2eStatus.Blokkert, "403"), new(2, "Hent barnet", HeadlessE2eStatus.IkkeKjort, "Ikke kjørt"), new(5, "Henvisning og handlingsplan", HeadlessE2eStatus.IkkeDekket, "Ingen API ennå.")])],
    };

    private IRenderedComponent<BirkNext.Web.Pages.HeadlessE2e> Page(string route = "headless-e2e")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/" + route);
        var cut = Render<BirkNext.Web.Pages.HeadlessE2e>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-page]").GetAttribute("aria-busy").Should().Be("false"), TimeSpan.FromSeconds(5));
        return cut;
    }

    /// <summary>2026-12-15 (layout): Testflyter is list → detail; one testflyt opens alone with ?flow=&lt;id&gt;.</summary>
    private static string FlowRoute(string flowId) => HeadlessE2ePresentation.FlowHref(flowId).TrimStart('/');

    /// <summary>2026-12-15 (layout): «Ny testflyt» is one menu; the chosen form opens as a card above the list.</summary>
    private static void ChooseNewFlow(IRenderedComponent<BirkNext.Web.Pages.HeadlessE2e> cut, string kind)
    {
        cut.Find($"[data-testid=he-new-flow-from-{kind}]").Click();
        cut.WaitForAssertion(() => cut.Find(kind switch { "plan" => "[data-testid=he-from-plan]", "code" => "[data-testid=he-from-code]", _ => "[data-testid=he-new-flow]" }));
    }

    /// <summary>2026-12-15 (user: «use the COMMON readiness check»): Oversikt shows ONE kit ReadinessCard from the shared engine — missing = blocker,
    /// «bekreftes ved første kjøring» (the user's word, not confirmed yet) = limit, never green — and the title row's ReadinessPill says the same.</summary>
    [Fact]
    public void The_overview_is_one_readiness_card_from_the_shared_engine_and_the_users_word_is_never_green()
    {
        var cut = Page();
        cut.Find("[data-testid=he-page]").GetAttribute("data-view").Should().Be(HeadlessE2ePresentation.OverviewView);
        var card = cut.Find("[data-testid=he-readiness-card]");
        card.GetAttribute("data-state").Should().Be(nameof(ToolReadinessState.NotReady), "no QA environment is active");
        cut.Find("[data-testid=he-readiness-pill]").GetAttribute("data-state").Should().Be(nameof(ToolReadinessState.NotReady), "the pill and the card never disagree");
        cut.Find("[data-testid=he-readiness-card-state]").TextContent.Should().Be("Ikke klar");
        var items = cut.FindAll("[data-testid=he-readiness-card-items] li");
        items.Where(i => i.GetAttribute("data-blocking") == "true").Select(i => i.TextContent).Should().ContainSingle().Which.Should().Contain("QA-miljø for testene");
        items.Where(i => i.GetAttribute("data-blocking") == "false").Select(i => i.QuerySelector(".ui-readiness-item > span:not(.ui-tag)")!.TextContent)
            .Should().BeEquivalentTo(["Repoet M2lbE2eTests: skrivetilgang for grener", "testbruker01 har rolle som kan lese B022-0059",
                "Variabelgruppe M2lbE2eTests med hemmelig E2E_TEST_PASSWORD (Pipelines › Library), og pipelinen har tilgang til gruppen"], "not confirmed yet and the user's word are limits, never ok");
        cut.FindAll("[data-testid=he-prereq]").Should().BeEmpty("the hand-built rows are gone");
        cut.FindAll("[data-testid=he-prereq-headline]").Should().BeEmpty("the card's state is the summary");
        cut.Find("[data-testid=he-no-results]").TextContent.Should().Contain("Resultater");
        cut.Markup.Should().NotContain("NuGet").And.NotContain("PAT");
    }

    /// <summary>2026-12-15 («too much text»): the visible prose on Oversikt in the default state stays short — the explanations are in the items'
    /// fold-outs, tooltips and the guide. Counts every visible paragraph and line of text except headings, table cells, tags and buttons.</summary>
    [Fact]
    public void Oversikt_keeps_its_visible_text_within_the_budget()
    {
        var cut = Page();
        var root = cut.Find("[data-testid=he-page]");
        // Closed fold-outs are not visible: what is inside a closed <details> is not counted.
        var prose = root.QuerySelectorAll("p, .ui-readiness-line, .ui-readiness-item > span, .ui-empty-body")
            .Where(e => e.Closest("table") is null && e.Closest("details:not([open])") is null)
            .Select(e => e.TextContent).ToList();
        var words = prose.Sum(t => t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
        words.Should().BeLessThanOrEqualTo(120, $"a tester reads Oversikt in about 10 seconds; visible text was: {string.Join(" | ", prose)}");
        cut.Find("[data-testid=he-lead]").TextContent.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.Should().BeLessThanOrEqualTo(15);
    }

    [Fact]
    public void Flows_show_the_steps_the_Test_Data_input_and_the_part_that_is_not_covered()
    {
        var cut = Page(FlowRoute("hl-e2e:barneprofil"));
        var flow = cut.Find("[data-testid=he-flow]");
        flow.GetAttribute("data-flow").Should().Be("hl-e2e:barneprofil");
        cut.Find("[data-testid=he-flow-classification]").TextContent.Should().Contain("Leser bare");
        cut.Find("[data-testid=he-flow-inputs]").TextContent.Should().Contain("B022-0059");
        cut.FindAll("[data-testid=he-flow-step]").Should().HaveCount(1);
        cut.Find("[data-testid=he-flow-not-covered]").TextContent.Should().Contain("Ikke dekket").And.Contain("stub");
    }

    [Fact]
    public void Generate_shows_the_diff_with_the_library_collapsed_and_send_says_why_it_is_disabled()
    {
        ReadyEnvironment();
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.FindAll("[data-testid=he-send]").Should().BeEmpty("nothing to send before generating");
        cut.Find("[data-testid=he-prepare]").Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=he-file]").Should().HaveCount(2));
        cut.Find("[data-testid=he-library-group]").HasAttribute("open").Should().BeFalse("the library is its own group, collapsed by default");
        cut.FindAll("[data-testid=he-library-file]").Should().ContainSingle();
        cut.Find("[data-testid=he-file][data-path='testdata/qa.json'] [data-kind=added]").TextContent.Should().Contain("B022-0059");
        cut.Find("[data-testid=he-branch]").TextContent.Should().Contain("birknext/headless-e2e/20261214-0930");
        var send = cut.Find("[data-testid=he-send]");
        send.HasAttribute("disabled").Should().BeTrue();
        send.GetAttribute("title").Should().Be("Kjør «Sjekk før sending» og få alle punktene grønne først.", "sending is closed until the check passed");
        cut.Find("[data-testid=he-send-check]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-check-summary]").GetAttribute("data-passed").Should().Be("true"));
        cut.Find("[data-testid=he-send]").GetAttribute("title").Should().Be("Skriv hvem som godkjenner.");
        cut.Find("[data-testid=he-send-why]").TextContent.Should().Contain("Skriv hvem som godkjenner.");
    }

    [Fact]
    public void Approve_and_send_pushes_and_offers_the_prefilled_pull_request_link_with_copyable_title_and_description()
    {
        ReadyEnvironment();
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-approved-by]"));
        cut.Find("[data-testid=he-send-check]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-check-summary]"));
        cut.Find("[data-testid=he-approved-by]").Input("Ajay");
        cut.Find("[data-testid=he-send]").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid=he-send]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-result]").GetAttribute("data-sent").Should().Be("true"));
        _sentRequest.Should().Be(new HeadlessE2eSendRequest("p1", "Ajay", false));
        cut.Find("[data-testid=he-open-pr]").GetAttribute("href").Should().Be(PrUrl);
        cut.Find("[data-testid=he-open-pr]").TextContent.Should().Contain("Opprett pull request");
        cut.Find("[data-testid=he-sent-title-text]").TextContent.Should().Be("Headless E2E: 1 testflyt oppdatert (BirkNext 1.0.0)");
        cut.Find("[data-testid=he-sent-description-text]").TextContent.Should().Contain("Generert av BirkNext.");
    }

    /// <summary>2026-12-15 (common readiness): «Godkjenn og send» is closed by the same report as Oversikt — its first blocker is the reason;
    /// generating stays open (it only writes BirkNext's own working folder).</summary>
    [Fact]
    public void Approve_and_send_is_closed_by_the_readiness_reports_first_blocker()
    {
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").HasAttribute("disabled").Should().BeFalse("generating is a preview, not a send");
        cut.Find("[data-testid=he-prepare]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-check]"));
        cut.Find("[data-testid=he-send-check]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-check-summary]"));
        cut.Find("[data-testid=he-approved-by]").Input("Ajay");
        var send = cut.Find("[data-testid=he-send]");
        send.HasAttribute("disabled").Should().BeTrue("no QA environment is chosen in the header");
        send.GetAttribute("title").Should().Be("Rett dette først (Oversikt): " + HeadlessE2ePresentation.EnvironmentTitle);
    }

    [Fact]
    public void Hand_edits_must_be_confirmed_before_sending()
    {
        ReadyEnvironment();
        _prepare = Prepared(new HeadlessE2eDriftView("lib/BirkNext.E2E.Runtime/E2eRunner.cs", "Endret utenfor BirkNext", true));
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-drift]").TextContent.Should().Contain("E2eRunner.cs"));
        cut.Find("[data-testid=he-send-check]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-check-summary]"));
        cut.Find("[data-testid=he-approved-by]").Input("Ajay");
        cut.Find("[data-testid=he-send]").GetAttribute("title").Should().Contain("Bekreft");
        cut.Find("[data-testid=he-confirm-overwrite]").Change(true);
        cut.Find("[data-testid=he-send]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Results_import_the_chosen_TRX_file_and_show_Blokkert_with_its_cause_apart_from_Feilet()
    {
        var cut = Page(HeadlessE2ePresentation.ResultsRoute);
        cut.Find("[data-testid=he-results-empty]");
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("<TestRun/>", "headless-e2e.trx"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-import-result]").TextContent.Should().Contain("Importert"));
        _importedFile!.Value.Name.Should().Be("headless-e2e.trx");
        var flow = cut.Find("[data-testid=he-flow-result]");
        flow.GetAttribute("data-status").Should().Be(nameof(HeadlessE2eStatus.Blokkert));
        cut.Find("[data-testid=he-flow-status]").TextContent.Should().Be("Blokkert · Rolle");
        cut.FindAll("[data-testid=he-step]").Select(s => s.GetAttribute("data-status")).Should().Equal(nameof(HeadlessE2eStatus.Blokkert), nameof(HeadlessE2eStatus.IkkeKjort), nameof(HeadlessE2eStatus.IkkeDekket));
        cut.Markup.Should().NotContain(">Feilet<");
    }

    [Fact]
    public void A_file_of_another_kind_is_refused_before_anything_is_sent()
    {
        var cut = Page(HeadlessE2ePresentation.ResultsRoute);
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("x", "results.xml"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-trx-status]").GetAttribute("data-refused").Should().Be("true"));
        _importedFile.Should().BeNull();
    }

    // ── 2026-12-15: System Settings › Azure DevOps › Pipelines (was the Oppsett tab) ─────────────────────────────────────────────────────

    private IRenderedComponent<BirkNext.Web.Components.AzureDevOps.AdoPipelinesSettings> SettingsCard()
    {
        var cut = Render<BirkNext.Web.Components.AzureDevOps.AdoPipelinesSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-pipelines-group]"));
        return cut;
    }

    [Fact]
    public void Settings_have_no_password_token_or_environment_field_and_save_only_their_own_fields()
    {
        var target = new HeadlessE2eTargetInput("m2lb-qa", "M2LB QA", "QA", "https://m2lb-qa.example.test", "https://m2lb-qa.example.test");
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (new HeadlessE2eSettingsView
        {
            TestAccountFromUnattendedLogin = "testbruker01@example.test", Target = target, RoleConfirmedByUser = true, IntegrationChild = "nattlig-barn", IntegrationChildMarked = true,
            WorkingFolder = @"C:\App_Data\headless-e2e\repository", GitVersion = "2.47.0", CredentialManagerFound = true,
        }, (string?)null));
        var cut = SettingsCard();

        cut.FindAll("input[type=password]").Should().BeEmpty("BirkNext never takes a password or token for Headless E2E");
        cut.FindAll("select").Should().BeEmpty("the QA environment is the active Target Environment, not a choice here");
        cut.Markup.Should().NotContain("M2LB PROD");
        cut.Find("[data-testid=he-test-account]").GetAttribute("placeholder").Should().Contain("testbruker01@example.test");
        cut.FindAll("[data-testid=he-repo-url], [data-testid=he-target-branch]").Should().BeEmpty("the repository is set in System Settings › Git Sources");
        cut.Find("[data-testid=ado-pipelines-git-sources]").GetAttribute("href").Should().Be("/admin/system-settings?section=git-sources#gss-test-automation");
        foreach (var (id, testId) in new[] { ("ado-pipelines-variables", "ado-pipelines-group"), ("ado-pipelines-identities", "ado-pipelines-identities"), ("ado-pipelines-idporten", "ado-pipelines-idporten") })
            cut.Find($"#{id}").GetAttribute("data-testid").Should().Be(testId, "Oversikt deep-links to each card");
        cut.Find("[data-testid=he-variable-group]").Input("M2lbE2eTests-QA");
        cut.Find("[data-testid=he-save]").Click();

        cut.WaitForAssertion(() => _savedUpdate.Should().NotBeNull());
        _savedUpdate!.VariableGroup.Should().Be("M2lbE2eTests-QA");
        _savedUpdate.Target.Should().Be(target, "the saved environment is sent back unchanged");
        _savedUpdate.RepositoryUrl.Should().Be(HeadlessE2eNames.DefaultRepositoryUrl, "the repository is sent back as read (Git Sources decides it)");
        _savedUpdate.RoleConfirmedByUser.Should().BeTrue("the Test Data confirmation is kept");
        _savedUpdate.IntegrationChild.Should().BeNull("null keeps the integration child Test Data saved");
        _savedUpdate.IntegrationChildMarked.Should().BeNull();
        _savedUpdate.IntegrationReporter.Should().BeNull();
        cut.Find("[data-testid=ado-pipelines-saved]");
    }

    [Fact]
    public void Settings_list_the_identities_with_their_password_variable_fold_the_variable_names_and_save_the_identities()
    {
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (new HeadlessE2eSettingsView
        {
            TestAccount = "testbruker01@example.test",
            Identities =
            [
                new("testbruker01", "testbruker01@example.test", "E2E_TEST_PASSWORD", true, HeadlessE2ePrerequisiteState.Found, "Testkontoen", "Hovedidentiteten."),
                new("testbruker-begrenset", "", "E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET", false, HeadlessE2ePrerequisiteState.Missing, "Mangler", "Skriv kontoen."),
            ],
        }, (string?)null));
        var cut = SettingsCard();

        cut.Find("[data-testid=he-identity][data-name=testbruker-begrenset]").TextContent.Should().Contain("E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET").And.Contain("Mangler");
        cut.Find("details[data-testid=ado-pipelines-variables-fold]").HasAttribute("open").Should().BeFalse("the variable names are folded");
        cut.Find("details[data-testid=ado-pipelines-idporten-fold]").HasAttribute("open").Should().BeFalse("the ID-porten TEST names are folded");
        cut.Find("details[data-testid=he-identities-fold]").HasAttribute("open").Should().BeFalse("the other identities are folded");
        cut.Find("[data-testid=ado-pipelines-variable-names-text]").TextContent.Should().Contain("E2E_TEST_PASSWORD").And.Contain("E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET");
        cut.Find("[data-testid=ado-pipelines-idporten-names-text]").TextContent.Should().Contain("IDPORTEN_TEST_CLIENT_SECRET").And.Contain("E2E_INTEGRATION_CHILD_PID");
        cut.Find("[data-testid=he-identity-account-0]").Input("testbruker-begrenset@example.test");
        cut.Find("[data-testid=he-save]").Click();

        cut.WaitForAssertion(() => _savedUpdate.Should().NotBeNull());
        _savedUpdate!.Identities.Should().Equal(new HeadlessE2eIdentityInput("testbruker-begrenset", "testbruker-begrenset@example.test"));
    }

    [Fact]
    public void Settings_are_hidden_with_Headless_E2E_and_read_nothing()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { HeadlessE2E = false });
        var cut = Render<BirkNext.Web.Components.AzureDevOps.AdoPipelinesSettings>();
        cut.Find("[data-testid=ado-pipelines-hidden]").TextContent.Should().Contain("Feature Visibility");
        cut.FindAll("[data-testid=ado-pipelines-group]").Should().BeEmpty();
        _api.Verify(a => a.SettingsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Settings_use_kit_components_only()
    {
        var cut = SettingsCard();
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("table").Should().OnlyContain(t => t.ClassList.Contains("ui-table"));
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon"));
    }

    [Fact]
    public void Hidden_in_Feature_Visibility_shows_only_the_reason_and_the_settings_link()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { HeadlessE2E = false });
        var cut = Page();
        cut.Find("[data-testid=he-hidden]").TextContent.Should().Contain("Feature Visibility");
        cut.Find("[data-testid=he-hidden-settings]").GetAttribute("href").Should().Be(HeadlessE2ePresentation.FeatureVisibilityHref);
        cut.FindAll("[data-testid=he-views]").Should().BeEmpty();
        _api.Verify(a => a.OverviewAsync(It.IsAny<CancellationToken>()), Times.Never, "nothing is read for a hidden page");
    }

    [Theory]
    [InlineData("headless-e2e")]
    [InlineData("headless-e2e/flows")]
    [InlineData("headless-e2e/flows?flow=hl-e2e%3Abarneprofil")]
    [InlineData("headless-e2e/review")]
    [InlineData("headless-e2e/results")]
    public void The_pages_use_kit_components_only(string route)
    {
        var cut = Page(route);
        if (route.EndsWith("review")) { cut.Find("[data-testid=he-prepare]").Click(); cut.WaitForAssertion(() => cut.Find("[data-testid=he-library-group]")); }
        cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("table").Should().OnlyContain(t => t.ClassList.Contains("ui-table"), "tables come from the kit (Testflyter lists flows and variables)");
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon"));
        cut.Markup.EnumerateRunes().Where(r => r.Value is (>= 0x2190 and <= 0x21FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x1F300 and <= 0x1FAFF))
            .Should().BeEmpty("no Unicode arrows, triangles or emoji");
    }

    [Fact]
    public void Only_QA_test_and_dev_Target_Environments_can_be_chosen_and_the_API_origin_is_derived()
    {
        HeadlessE2ePresentation.Targets(_settings.Profiles).Select(t => t.Id).Should().Equal("m2lb-qa");
        HeadlessE2ePresentation.ViewOf("headless-e2e/results?x=1").Should().Be(HeadlessE2ePresentation.ResultsView);
        HeadlessE2ePresentation.ViewOf("headless-e2e").Should().Be(HeadlessE2ePresentation.OverviewView);
    }

    // ── Phase 2: Flyter ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_flow_is_proposed_from_chosen_saved_calls_and_a_call_that_changes_data_cannot_be_chosen()
    {
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);
        ChooseNewFlow(cut, "calls");
        cut.Find("[data-testid=he-saved-calls-env]").TextContent.Should().Contain("M2LB QA");
        var mutation = cut.Find("[data-testid=he-call-s-mutation]");
        mutation.HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=he-saved-call][data-call=s-mutation]").TextContent.Should().Contain("GraphQL-mutation endrer data");
        cut.Find("[data-testid=he-propose]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=he-propose-why]").TextContent.Should().Contain("Velg minst ett lagret kall.");

        cut.Find("[data-testid=he-call-s-tjenester]").Change(true);
        cut.Find("[data-testid=he-call-s-search]").Change(true);
        cut.Find("[data-testid=he-propose-why]").TextContent.Should().Contain("Gi testflyten et navn.");
        cut.FindAll("[data-testid=he-chosen-order] .ui-reorder-content").Select(c => c.TextContent.Trim()).Should().Equal("GetTjenesterForBarn", "SearchBarn");
        cut.Find("[data-testid=he-new-flow-name]").Input("Barn og tjenester");
        cut.Find("[data-testid=he-propose]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-flow-message]").TextContent.Should().Contain("Foreslått testflyt"));
        _proposed.Should().BeEquivalentTo(new HeadlessE2eProposeRequest("Barn og tjenester", ["s-tjenester", "s-search"]), "the order is the order the calls were chosen (and moved) in");
        cut.Find("[data-testid=he-propose-refused]").TextContent.Should().Contain("LagreNotat");
        var row = cut.Find("[data-testid=he-flow-row][data-flow='hl-e2e:barn-og-tjenester']");
        row.TextContent.Should().Contain("Lagrede kall").And.Contain("Utkast").And.Contain("Ikke kjørt");
        cut.FindAll("[data-testid=he-new-flow]").Should().BeEmpty("the form closes when the draft is made");
        cut.Find("[data-testid=he-flow-open-new]").GetAttribute("href").Should().Be(HeadlessE2ePresentation.FlowHref("hl-e2e:barn-og-tjenester"), "the message links to the new draft");
    }

    [Fact]
    public void A_flow_shows_where_each_variable_comes_from_and_is_used_and_the_checks_that_are_off()
    {
        _flowList = [Flow() with { Seeded = true, State = HeadlessE2eFlowState.Godkjent, StateReason = "Godkjent av BirkNext (levert med)" }, SavedCallsFlow()];
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);

        cut.FindAll("[data-testid=he-flow-row]").Should().HaveCount(2);
        var seeded = cut.Find("[data-testid=he-flow-row][data-flow='hl-e2e:barneprofil']");
        seeded.QuerySelector(".ui-seed-tag").Should().NotBeNull("a shipped flow carries the seed mark");
        seeded.QuerySelector("[data-testid=he-flow-state]")!.ClassList.Should().Contain(c => c.Contains("success"), "approved and nothing missing");

        cut = Page(FlowRoute("hl-e2e:barn-og-tjenester"));
        var card = cut.Find("[data-testid=he-flow][data-flow='hl-e2e:barn-og-tjenester']");
        var variable = card.QuerySelector("[data-testid=he-flow-variable]")!;
        variable.TextContent.Should().Contain("barnRegistreringId").And.Contain("Steg 1 «SearchBarn»").And.Contain("data.searchBarn.results[0].barnRegistreringId").And.Contain("Steg 2 «GetTjenesterForBarn»");
        card.QuerySelectorAll("[data-testid=he-flow-checks] li[data-enabled=false]").Should().ContainSingle().Which.TextContent.Should().Contain("Av");
        card.QuerySelector("[data-testid=he-flow-inputs]")!.TextContent.Should().Contain("B022-0059").And.Contain("child.birkId");
        card.TextContent.Should().Contain("SearchBarn (lagret 14.12.2026 09:00)");
    }

    [Fact]
    public void An_approved_flow_that_cannot_be_generated_is_never_shown_green()
    {
        _flowList = [Flow() with { State = HeadlessE2eFlowState.Godkjent, StateReason = "Godkjent av Ajay", Problems = ["Test Data «qa-testbarn» finnes ikke."] }];
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);

        var state = cut.Find("[data-testid=he-flow-state]");
        state.ClassList.Should().NotContain(c => c.Contains("success"));
        state.GetAttribute("title").Should().Contain("Kan likevel ikke genereres nå").And.Contain("qa-testbarn");
    }

    [Fact]
    public void Godkjenn_flyt_says_why_it_is_disabled_and_approves_with_the_name()
    {
        _flowList = [SavedCallsFlow() with { Problems = ["Velg Test Data for «verdi.1»."], ApproveBlockedReason = "Rett det som står under «Kan ikke godkjennes ennå» først." }];
        var cut = Page(FlowRoute("hl-e2e:barn-og-tjenester"));
        cut.Find("[data-testid=he-approve]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=he-approve-why]").TextContent.Should().Contain("Rett det som står under");
        cut.Find("[data-testid=he-flow-problems]").TextContent.Should().Contain("verdi.1");

        _flowList = [SavedCallsFlow()];
        cut = Page(FlowRoute("hl-e2e:barn-og-tjenester"));
        cut.Find("[data-testid=he-approve-why]").TextContent.Should().Contain("Skriv hvem som godkjenner.");
        cut.Find("[data-testid^=he-approve-by]").Input("Ajay");
        cut.Find("[data-testid=he-approve]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-flow-detail-state]").TextContent.Should().Be("Godkjent for kjøring"));
        _approved.Should().Be(("hl-e2e:barn-og-tjenester", "Ajay"));
    }

    [Fact]
    public void Editing_removes_a_step_turns_a_check_on_and_rebinds_the_input_to_other_Test_Data()
    {
        _flowList = [SavedCallsFlow()];
        var cut = Page(FlowRoute("hl-e2e:barn-og-tjenester"));
        cut.Find("[data-testid=he-edit]").Click();

        cut.Find("[data-testid=he-edit-name]").Input("Barn og tjenester (kort)");
        cut.Find("[data-testid=he-edit-check-s1-1]").Change(true);
        cut.FindAll("[data-testid=he-edit-remove-step]")[1].Click();
        cut.Find("[data-testid='he-edit-input-child.birkId']").Change("{testdata:qa-testbarn/anand-k1/birkId}");
        cut.FindAll("[data-testid=he-approve]").Should().BeEmpty("approval waits until the edit is saved or cancelled");
        cut.Find("[data-testid=he-edit-save]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-flow-message]").TextContent.Should().Contain("Lagret"));
        _edited!.Name.Should().Be("Barn og tjenester (kort)");
        _edited.Steps.Should().ContainSingle().Which.Should().BeEquivalentTo(new HeadlessE2eStepEdit("s1", "SearchBarn", [true, true]));
        _edited.Inputs.Should().ContainSingle().Which.Should().Be(new HeadlessE2eInputBinding("child.birkId", "{testdata:qa-testbarn/anand-k1/birkId}"));
        cut.FindAll("[data-testid=he-flow-edit]").Should().BeEmpty();
    }

    [Fact]
    public void Deleting_a_flow_asks_first()
    {
        var confirm = new Mock<IConfirmService>();
        confirm.Setup(c => c.AskAsync(It.IsAny<ConfirmOptions>())).ReturnsAsync(true);
        Services.AddSingleton(confirm.Object);
        _flowList = [Flow() with { Seeded = true }];
        var cut = Page(FlowRoute("hl-e2e:barneprofil"));

        cut.Find("[data-testid=he-delete]").Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=he-flow]").Should().BeEmpty());
        cut.Find("[data-testid=he-flows]").GetAttribute("data-mode").Should().Be("list", "a deleted flow goes back to the list");
        cut.Find("[data-testid=he-flow-message]").TextContent.Should().Contain("er slettet");
        _deleted.Should().Be("hl-e2e:barneprofil");
        confirm.Verify(c => c.AskAsync(It.Is<ConfirmOptions>(o => o.Message!.Contains("Gjenopprett manglende") && o.Danger)));
    }

    [Fact]
    public void Generate_names_the_flows_that_are_not_approved()
    {
        _prepare = Prepared() with { NotGenerated = ["Barn og tjenester: Utkast – godkjenn testflyten under Testflyter for å generere den."] };
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-not-generated]").TextContent.Should().Contain("Barn og tjenester: Utkast"));
    }

    // ── Integration flows (2026-12-14) ───────────────────────────────────────────────────────────────────────────────────────

    private static HeadlessE2eFlowView IntegrationFlow() => new("hl-e2e:skolenaervaer-rapport", "Skolenærvær rapport", "Beviser kjeden så langt den kan leses.",
        "PRIV i Altinn TT02 (syntetisk innsender)", "Endrer data", "Ikke godkjent",
        [new("integration.child", "Syntetisk barn merket for integrasjonsflyter", "{oppsett:integrasjonsbarn}", "nattlig-barn", null),
         new("integration.reporter", "Syntetisk innsender (ID-porten TEST)", "{oppsett:innsender}", "skolenaervaer-reporter-default", null)], [], [], [])
    {
        IsIntegration = true, Seeded = true, State = HeadlessE2eFlowState.Utkast, StateReason = "Utkast: genereres ikke før testflyten er godkjent.",
        ChangesDataText = "Endrer data i TT02/QA: sender inn buf/skolenaervaer som den syntetiske innsenderen for det syntetiske barnet. Kjøres bare om natten.",
        RunReference = "Kjøringen følges på Altinn-instansen (inst-…).", Coverage = "2 av 7 stadier kan observeres",
        Stages =
        [
            new(1, "Send inn rapporten i Altinn TT02", "Start", "Altinn TT02 (buf/skolenaervaer)", "Syntetisk innsender «skolenaervaer-reporter-default» (ID-porten TEST)", true, "Sendt inn") { ChangesData = true },
            new(2, "Altinn-instansen er avsluttet", "Vent til", "Altinn TT02 instans-API", "Syntetisk innsender «skolenaervaer-reporter-default» (ID-porten TEST)", true, "Avsluttet")
            { WaitLimit = "10 min", WaitAssumed = true, WaitSource = "Ingen målte tider; standardgrense" },
            new(3, "MU har mottatt og lagret meldingen", "Vent til", "MU", "Ingen – kan ikke leses", false, "Lagret") { WaitLimit = "10 min", WaitAssumed = true, NotObservableReason = "MU har ikke noe lese-API." },
        ],
    };

    private static HeadlessE2eFlowResultView IntegrationResult() => new("hl-e2e:skolenaervaer-rapport", "Skolenærvær rapport", HeadlessE2eStatus.Blokkert, "Tidsavbrudd",
        "Tidsavbrudd i «Altinn-instansen er avsluttet, 10 min». Siste tilstand: prosessen står på Task_1.",
        [
            new(1, "Send inn rapporten i Altinn TT02", HeadlessE2eStatus.Bestatt, "Sendt inn") { Reference = "inst-6a1b2c3d", Elapsed = "4 s" },
            new(2, "Altinn-instansen er avsluttet", HeadlessE2eStatus.Blokkert, "Tidsavbrudd etter 10 min.") { Reference = "inst-6a1b2c3d", Elapsed = "600 s" },
            new(3, "MU har mottatt og lagret meldingen", HeadlessE2eStatus.IkkeObserverbar, "Ikke observerbar (Ikke vurdert): MU har ikke noe lese-API."),
            new(4, "MM har validert", HeadlessE2eStatus.IkkeNadd, "Ikke nådd: stadium 2 stoppet kjeden."),
        ])
    { IsIntegration = true, Coverage = "2 av 7 stadier kan observeres" };

    [Fact]
    public void An_integration_flow_shows_its_chain_with_identities_wait_limits_and_what_cannot_be_observed()
    {
        _flowList = [Flow(), IntegrationFlow()];
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);

        cut.Find("[data-testid=he-flow-row][data-flow='hl-e2e:skolenaervaer-rapport'] [data-testid=he-flow-integration]").TextContent.Should().Be("Integrasjon");
        cut.FindAll("[data-testid=he-flow-row][data-flow='hl-e2e:barneprofil'] [data-testid=he-flow-integration]").Should().BeEmpty();
        cut = Page(FlowRoute("hl-e2e:skolenaervaer-rapport"));
        var flow = cut.Find("[data-testid=he-flow][data-flow='hl-e2e:skolenaervaer-rapport']");
        flow.QuerySelector("[data-testid=he-flow-changes-data]")!.TextContent.Should().Contain("Endrer data i TT02/QA").And.Contain("inst-…");
        flow.QuerySelector("[data-testid=he-flow-coverage]")!.TextContent.Should().StartWith("2 av 7 stadier kan observeres");
        var stages = flow.QuerySelectorAll("[data-testid=he-flow-stage]");
        stages.Select(s => s.GetAttribute("data-observable")).Should().Equal("true", "true", "false");
        stages[0].QuerySelector("[data-testid=he-stage-identity]")!.TextContent.Should().Contain("ID-porten TEST");
        stages[1].QuerySelector("[data-testid=he-stage-wait]")!.TextContent.Should().Be("Tidsgrense 10 min");
        stages[1].QuerySelector("[data-testid=he-stage-wait-assumed]")!.TextContent.Should().Be("antatt");
        stages[2].QuerySelector("[data-testid=he-stage-not-observable]")!.TextContent.Should().Be("Ikke observerbar");
        stages[2].TextContent.Should().Contain("MU har ikke noe lese-API.");
        stages[2].QuerySelector("details[data-testid=he-stage-source]")!.HasAttribute("open").Should().BeFalse("the evidence is folded under «Kilde»");
        stages[1].QuerySelector("[data-testid=he-stage-source]")!.TextContent.Should().Contain("Ingen målte tider; standardgrense", "the wait limit's source is under «Kilde»");
        flow.QuerySelector("[data-testid=he-flow-step-list]").Should().BeNull("an integration flow has stages, not steps");
    }

    [Fact]
    public void An_integration_flow_is_approved_only_with_the_confirmation_that_it_creates_data()
    {
        _flowList = [IntegrationFlow()];
        var cut = Page(FlowRoute("hl-e2e:skolenaervaer-rapport"));
        cut.Find("[data-testid^=he-approve-by]").Input("Ajay");
        cut.Find("[data-testid=he-approve]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=he-approve-why]").TextContent.Should().Contain("Denne testflyten oppretter data");

        cut.Find("input[data-testid=he-confirm-creates-data]").Change(true);
        cut.Find("[data-testid=he-approve]").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid=he-approve]").Click();

        cut.WaitForAssertion(() => _approveRequest.Should().Be(new HeadlessE2eApproveRequest("Ajay", true)));
    }

    [Fact]
    public void Generate_marks_integration_flows_as_nightly_only()
    {
        _prepare = Prepared() with { Flows = [new("hl-e2e:barneprofil", "Barneprofil", "uendret"), new("hl-e2e:skolenaervaer-rapport", "Skolenærvær rapport", "lagt til") { IsIntegration = true }] };
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-review-integration]").TextContent.Should().Be("Integrasjon · kjøres bare om natten"));
        cut.FindAll("[data-testid=he-review-integration]").Should().ContainSingle();
        cut.Find("[data-testid=he-review-integration-note]").TextContent.Should().Contain("Category!=Integrasjon");
    }

    [Fact]
    public void Results_show_an_integration_run_as_a_chain_with_reference_and_time_and_never_greener()
    {
        _runs = [Run() with { Flows = [IntegrationResult()] }];
        var cut = Page(HeadlessE2ePresentation.ResultsRoute);

        var flow = cut.Find("[data-testid=he-flow-result][data-flow='hl-e2e:skolenaervaer-rapport']");
        flow.QuerySelector("[data-testid=he-flow-status]")!.TextContent.Should().Be("Blokkert · Tidsavbrudd");
        flow.QuerySelectorAll("[data-testid=he-chain] [data-stage]").Select(s => s.GetAttribute("data-state"))
            .Should().Equal(nameof(StageState.Done), nameof(StageState.Blocked), nameof(StageState.NotApplicable), nameof(StageState.NotChecked));
        var rows = flow.QuerySelectorAll("[data-testid=he-stage]");
        rows[0].TextContent.Should().Contain("inst-6a1b2c3d").And.Contain("4 s");
        rows[1].TextContent.Should().Contain("600 s");
        rows[2].GetAttribute("data-status").Should().Be(nameof(HeadlessE2eStatus.IkkeObserverbar));
        rows[2].TextContent.Should().Contain("Ikke observerbar");
        rows[3].TextContent.Should().Contain("Ikke nådd");
        flow.QuerySelector("[data-testid=he-flow-coverage]")!.TextContent.Should().StartWith("2 av 7 stadier kan observeres");
    }

    // ── 2026-12-15: Test Data › Headless E2E (was on the Oppsett tab) ─────────────────────────────────────────────────────────

    private IRenderedComponent<BirkNext.Web.Components.HeadlessE2eTestDataCard> TestDataCard(BirkNext.Web.Components.HeadlessE2eTestDataCard.CardKind kind)
    {
        var cut = Render<BirkNext.Web.Components.HeadlessE2eTestDataCard>(p => p.Add(c => c.Kind, kind));
        cut.WaitForAssertion(() => cut.FindAll(".ui-spinner, [data-testid=td-headless-error]").Should().BeEmpty());
        return cut;
    }

    [Fact]
    public void Test_Data_marks_the_integration_child_with_its_registration_id_and_shows_the_default_reporter_read_only()
    {
        var cut = TestDataCard(BirkNext.Web.Components.HeadlessE2eTestDataCard.CardKind.Integration);
        cut.Find("#td-headless-integration").GetAttribute("data-testid").Should().Be("td-headless-integration", "Oversikt deep-links to it");
        cut.Find("input[data-testid=td-headless-child-marked]").HasAttribute("disabled").Should().BeTrue("choose the child first");
        cut.Find("[data-testid=td-headless-reporter]").TextContent.Should().Contain("skolenaervaer-reporter-default").And.Contain("Reporter (ID-porten TEST)");
        cut.FindAll("[data-testid=td-headless-reporter] select, [data-testid=td-headless-reporter] input").Should().BeEmpty("the reporter is not a separate choice");
        cut.FindAll("input[type=password]").Should().BeEmpty();
        cut.Find("[data-testid=td-headless-integration-save]").HasAttribute("disabled").Should().BeTrue("nothing changed yet");

        cut.Find("[data-testid=td-headless-child]").Change("nattlig-barn");
        cut.Find("input[data-testid=td-headless-child-marked]").Change(true);
        cut.Find("[data-testid=td-headless-registrering]").Input("00000000-0000-4000-8000-000000000001");
        cut.Find("[data-testid=td-headless-integration-save]").Click();

        cut.WaitForAssertion(() => _savedUpdate.Should().NotBeNull());
        _savedUpdate!.Should().BeEquivalentTo(new { IntegrationChild = "nattlig-barn", IntegrationChildMarked = (bool?)true, IntegrationChildRegistrering = "00000000-0000-4000-8000-000000000001", RoleConfirmedByUser = true });
        _savedUpdate.IntegrationReporter.Should().BeNull("the reporter keeps what is saved (else the Test Data › Altinn default)");
        _savedUpdate.Identities.Should().BeNull("identities are not touched from Test Data");
    }

    [Fact]
    public void Test_Data_confirms_on_the_test_child_that_the_test_account_sees_it_and_never_calls_it_verified()
    {
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (new HeadlessE2eSettingsView { RoleConfirmedByUser = false, VariableGroup = "M2lbE2eTests" }, (string?)null));
        var cut = TestDataCard(BirkNext.Web.Components.HeadlessE2eTestDataCard.CardKind.Role);
        cut.Find("#td-headless-role").GetAttribute("data-testid").Should().Be("td-headless-role");
        cut.Find("[data-testid=td-headless-role]").TextContent.Should().Contain("The test account sees test child B022-0059 in QA");
        cut.Find("[data-testid=td-headless-role-state]").TextContent.Should().Be("Not confirmed");
        cut.Find("[data-testid=td-headless-role-save]").HasAttribute("disabled").Should().BeTrue("nothing changed yet");

        cut.Find("input[data-testid=td-headless-role-confirmed]").Change(true);
        cut.Find("[data-testid=td-headless-role-save]").Click();

        cut.WaitForAssertion(() => _savedUpdate.Should().NotBeNull());
        _savedUpdate!.RoleConfirmedByUser.Should().BeTrue();
        _savedUpdate.VariableGroup.Should().Be("M2lbE2eTests", "the other settings are sent back as saved");
        _savedUpdate.IntegrationChild.Should().BeNull();
    }

    [Fact]
    public void The_Test_Data_cards_are_not_there_when_Headless_E2E_is_hidden()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { HeadlessE2E = false });
        var cut = Render<BirkNext.Web.Components.HeadlessE2eTestDataCard>();
        cut.Markup.Trim().Should().BeEmpty();
        _api.Verify(a => a.SettingsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("headless-e2e/flows")]
    [InlineData("headless-e2e/flows?flow=hl-e2e%3Askolenaervaer-rapport")]
    [InlineData("headless-e2e/results")]
    public void Integration_views_use_kit_components_only(string route)
    {
        _flowList = [IntegrationFlow()];
        _runs = [Run() with { Flows = [IntegrationResult()] }];
        var cut = Page(route);
        cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("table").Should().OnlyContain(t => t.ClassList.Contains("ui-table"));
        cut.FindAll("ol").Should().OnlyContain(o => o.ClassList.Any(c => c.StartsWith("ui-") || c.StartsWith("hlf-")));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon"));
        cut.Markup.EnumerateRunes().Where(r => r.Value is (>= 0x2190 and <= 0x21FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x1F300 and <= 0x1FAFF))
            .Should().BeEmpty("no Unicode arrows, triangles or emoji");
    }

    // ── Proof of concept (2026-12-14) ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_overview_names_the_one_next_step_and_the_pipeline_step_is_confirmed_with_a_button()
    {
        _active = _settings.Profiles[0];
        Saved(QaTarget);
        _overview = Overview() with
        {
            NextStep = new("pipeline", "Opprett pipelinen i Azure DevOps", "Når pull requesten er godkjent: opprett pipelinen fra azure-pipelines.yml.", "Pipelinen er opprettet", "#pipeline", 5, 6)
            { ExternalHref = "https://dev.azure.com/Smidig/Testdokumentasjon/_build?view=folders&newPipeline=true", ExternalText = "Opprett pipeline i Azure DevOps" },
            SourceGroups = [new("Seeded", "Levert med BirkNext", [new("hl-e2e:barneprofil", "Barneprofil", HeadlessE2eFlowState.Godkjent, null,
                [new("hl-e2e:barneprofil", DateTimeOffset.Parse("2026-12-14T09:00:00Z"), "Sendt", "Sendt til grenen birknext/headless-e2e/20261214-0930 (godkjent av Ajay)", PrUrl)])])],
        };
        var cut = Page();

        var next = cut.Find("[data-testid=he-next-step]");
        next.GetAttribute("data-key").Should().Be("pipeline");
        next.TextContent.Should().Contain("Neste: Opprett pipelinen i Azure DevOps");
        next.TextContent.Should().NotContain("Når pull requesten er godkjent", "one line: the explanation is the button's tooltip");
        cut.Find("[data-testid=he-next-step-action]").GetAttribute("title").Should().Contain("azure-pipelines.yml");
        cut.Find("[data-testid=he-next-step-external]").GetAttribute("href").Should().Contain("newPipeline=true");
        cut.Find("[data-testid=he-history-event][data-kind=Sendt]").TextContent.Should().Contain("birknext/headless-e2e/20261214-0930");
        cut.Find("[data-testid=he-next-step-action]").Click();
        cut.WaitForAssertion(() => _pipelineCreated.Should().BeTrue());
    }

    /// <summary>2026-12-15 (BLOCKER «Neste steg» contradicted the list): while something blocks, the next step IS the card's first blocker — no
    /// separate box, whatever the backend said; the backend's «setup» step is never shown when nothing blocks.</summary>
    [Fact]
    public void Neste_steg_is_always_the_first_blocker_of_the_readiness_report_never_a_satisfied_prerequisite()
    {
        _overview = Overview() with { NextStep = new("flow", "Lag en testflyt", "Det finnes ingen testflyter.", "Åpne Testflyter", "/headless-e2e/flows", 2, 6) };
        var cut = Page();
        cut.FindAll("[data-testid=he-next-step]").Should().BeEmpty("something blocks: the card's first blocker is the next step");
        cut.Find("[data-testid=he-readiness-card-line]").TextContent.Should().StartWith("QA-miljø for testene");

        _active = _settings.Profiles[0];
        Saved(QaTarget);
        _overview = Overview() with
        {
            Prerequisites = [.. Overview().Prerequisites, new("environment", "QA-miljø for testene", HeadlessE2ePrerequisiteState.Missing, "Mangler", "Velg et QA-miljø.")],
            NextStep = new("setup", "Fullfør oppsettet", "QA-miljø for testene: Mangler.", "Åpne Target Environments", "/admin/system-settings?section=target-environments", 1, 6),
        };
        cut = Page();
        cut.Find("[data-testid=he-readiness-card]").GetAttribute("data-state").Should().NotBe(nameof(ToolReadinessState.NotReady), "the active QA environment is in use");
        cut.FindAll("[data-testid=he-next-step]").Should().BeEmpty("never a step whose prerequisite is satisfied");

        var report = HeadlessE2ePresentation.Readiness(Overview().Prerequisites, HeadlessE2ePresentation.Environment(null, null));
        HeadlessE2ePresentation.VisibleNextStep(new("flow", "Lag en testflyt", "x", "Åpne", "/x", 2, 6), report).Should().BeNull();
        report.RunDisabledReason.Should().StartWith("QA-miljø for testene");
    }

    [Fact]
    public void A_failed_send_check_keeps_sending_closed_and_names_where_to_fix_it()
    {
        _sendCheck = new("p1", false,
        [
            new("approved", "Bare godkjente testflyter", HeadlessE2eCheckState.Ok, "1 testflyt."),
            new("secrets", "Ingen hemmeligheter eller personidentifikatorer", HeadlessE2eCheckState.Problem, "tests/Flows/BarneprofilTests.cs linje 12: token (JWT).", "Fjern verdien fra testflyten.", "/headless-e2e/flows"),
        ], DateTimeOffset.Parse("2026-12-14T09:30:00Z"));
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-check]"));
        cut.Find("[data-testid=he-send-check]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-check-summary]").GetAttribute("data-passed").Should().Be("false"));
        cut.Find("[data-testid=he-check-item][data-key=secrets]").GetAttribute("data-state").Should().Be(nameof(HeadlessE2eCheckState.Problem));
        cut.Find("[data-testid=he-approved-by]").Input("Ajay");
        cut.Find("[data-testid=he-send]").HasAttribute("disabled").Should().BeTrue();
        _sentRequest.Should().BeNull();
    }

    [Fact]
    public void Sjekk_oppsettet_shows_what_it_could_not_read_as_unknown_never_green_with_the_Azure_DevOps_link()
    {
        var cut = Page();
        cut.Find("[data-testid=he-readiness-card-check-again]").TextContent.Should().Contain("Sjekk på nytt");
        cut.Find("[data-testid=he-readiness-card-check-again]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-readiness-card-checked]"));
        var items = cut.FindAll("[data-testid=he-readiness-card-items] li");
        var gcm = items.Single(i => i.TextContent.Contains("Pålogging mot Azure DevOps"));
        gcm.GetAttribute("data-blocking").Should().Be("false", "what BirkNext cannot read is a limit, never green");
        gcm.QuerySelector("a")!.GetAttribute("href").Should().Be("https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests");
        items.Single(i => i.TextContent.Contains("Test Data for godkjente testflyter")).GetAttribute("data-blocking").Should().Be("true");
        items.Should().NotContain(i => i.TextContent.Contains("Git på denne maskinen"), "an ok check is not missing");
    }

    [Fact]
    public void Without_imported_code_the_from_code_section_says_where_to_import_and_with_it_proposes_from_a_page()
    {
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);
        ChooseNewFlow(cut, "code");
        cut.Find("[data-testid=he-source-empty]").TextContent.Should().Contain("Importer M2LB under Prosjektkilder");

        _source = new(null, "M2LB.zip · abcdef12 · 14.12.2026 09:00",
            [new("graphql:/api/person:getBarn", "getBarn", "GraphQL-skjema", "/api/person", "GraphQL", null, ["barnRegistreringId: UUID!"], "schema.graphql#getBarn"),
             new("graphql:/api/person:updateBarn", "updateBarn", "GraphQL-skjema", "/api/person", "GraphQL", "En GraphQL-mutation endrer data.", ["input: BarnInput!"], "schema.graphql#updateBarn")],
            [new("BarnProfil", "Pages/BarnProfil.razor", ["graphql:/api/person:getBarn"], 1, 0)]);
        cut = Page(HeadlessE2ePresentation.FlowsRoute);
        ChooseNewFlow(cut, "code");
        cut.Find("[data-testid=he-code-operation][data-refused=true] input").HasAttribute("disabled").Should().BeTrue("a mutation can never be chosen");
        cut.Find("[data-testid=he-code-propose-page]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=he-code-page-why]").TextContent.Should().Contain("Velg en side");
        cut.Find("[data-testid=he-code-page]").Change("BarnProfil");
        cut.Find("[data-testid=he-code-name]").Input("Barneprofil fra kode");
        cut.Find("[data-testid=he-code-propose-page]").Click();

        cut.WaitForAssertion(() => _fromCode.Should().Be(new HeadlessE2eCodeProposeRequest("Barneprofil fra kode", "BarnProfil", null, false, false)));
    }

    [Fact]
    public void An_outdated_flow_cannot_be_approved_until_the_difference_is_seen_and_it_is_refreshed_to_an_Utkast()
    {
        _flowList = [SavedCallsFlow() with { State = HeadlessE2eFlowState.Utdatert, StateReason = "Steg 2 «GetTjenesterForBarn»: operasjonen er endret i et nyere lagret kall." }];
        var cut = Page(FlowRoute("hl-e2e:barn-og-tjenester"));
        cut.Find("[data-testid^=he-approve-by]").Input("Ajay");
        cut.Find("[data-testid=he-approve]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=he-approve-why]").TextContent.Should().Contain("Oppdater fra nyeste kall først");

        cut.Find("[data-testid=he-refresh-preview]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-refresh-diff]").TextContent.Should().Contain("kjonn"));
        cut.Find("[data-testid=he-refresh]").Click();
        cut.WaitForAssertion(() => _refreshed.Should().Be("hl-e2e:barn-og-tjenester"));
        _approved.Should().BeNull("refreshing never approves");
    }

    [Fact]
    public void A_stage_that_is_not_implemented_is_neither_green_nor_a_failure_and_an_indirect_stage_says_who_confirms_it()
    {
        _flowList = [IntegrationFlow() with
        {
            Stages =
            [
                new(4, "M2LB-mottaket har levert rapporten til SkoleService", "Vent til", "M2LB MeldingsutvekslerReceiver", "Ingen – kan ikke leses", false, "Levert")
                { ConfirmedBy = 6, Covers = "SN-API-02 steg 2", NotObservableReason = "Mottaket har ikke noe lese-API (Program.cs:99)." },
                new(7, "Bufdata har fått perioden", "Vent til", "Bufdata", "Ingen – kan ikke leses", false, "Mottatt")
                { Implemented = false, Covers = "SN-API-08 steg 3", NotObservableReason = "Ikke implementert ennå (bekreftet av produkteier 2026-12-14)." },
            ],
        }];
        var cut = Page(FlowRoute("hl-e2e:skolenaervaer-rapport"));
        var stages = cut.FindAll("[data-testid=he-flow-stage]");
        stages[0].QuerySelector("[data-testid=he-stage-confirmed-by]")!.TextContent.Should().Be("Bekreftet indirekte av stadium 6");
        stages[0].QuerySelector("[data-testid=he-stage-covers]")!.TextContent.Should().Be("SN-API-02 steg 2");
        stages[1].QuerySelector("[data-testid=he-stage-not-implemented]")!.TextContent.Should().Be("Ikke implementert");
        stages[1].QuerySelector("[data-testid=he-stage-not-observable]").Should().BeNull();

        _runs = [Run() with { Flows = [IntegrationResult() with { Steps = [new(7, "Bufdata har fått perioden", HeadlessE2eStatus.IkkeImplementert, "Ikke implementert (utenfor dommen).")] }] }];
        cut = Page(HeadlessE2ePresentation.ResultsRoute);
        var row = cut.Find("[data-testid=he-stage]");
        row.GetAttribute("data-status").Should().Be(nameof(HeadlessE2eStatus.IkkeImplementert));
        row.TextContent.Should().Contain("Ikke implementert");
        cut.Find("[data-testid=he-chain] [data-stage]").GetAttribute("data-state").Should().Be(nameof(StageState.NotApplicable));
        HeadlessE2ePresentation.TestStatusOf(HeadlessE2eStatus.IkkeImplementert).Should().NotBe(TestStatus.Passed).And.NotBe(TestStatus.Failed);
    }

    [Fact]
    public void A_blocked_result_says_where_to_fix_it()
    {
        _runs = [Run() with { Flows = [Run().Flows[0] with { FixText = "Legg den manglende variabelen inn i variabelgruppen M2lbE2eTests.", FixHref = "https://dev.azure.com/Smidig/Testdokumentasjon/_library?itemType=VariableGroups" }] }];
        var cut = Page(HeadlessE2ePresentation.ResultsRoute);
        var fix = cut.Find("[data-testid=he-flow-fix]");
        fix.TextContent.Should().Contain("variabelgruppen");
        fix.QuerySelector("a")!.GetAttribute("href").Should().Contain("_library?itemType=VariableGroups");
    }

    // ── Testflyt (2026-12-14): steps that refer to Technical Testing cases, protected flows, «Slik gjør du» ──

    private static readonly Guid PlanId = Guid.Parse("5b0e9f1e-1a2b-4c3d-8e9f-0a1b2c3d4e5f");

    private static TestflowCasesView Cases() => new(null,
    [
        new(PlanId, "US 51990 Skoletjeneste",
        [
            new("c1", "US51990-01", "Hent skoletjenesten", "US51990-01", TestflowReadinessState.Ready, "Klar for generering", "Kallet, Test Data og sjekkene kan brukes.", [], [], false, true, []),
            new("c2", "US51990-02", "Lagre skoletjenesten", "US51990-02", TestflowReadinessState.NotReady, "Ikke klar", "Mangler: endrer data (mutation).", ["endrer data (mutation)"], [], false, true,
                [new("hl-e2e:skoletjeneste", "Skoletjeneste", 2)]),
        ]),
    ]);

    [Theory]
    [InlineData(HeadlessE2ePresentation.Route, "headless-e2e-innhold")]
    [InlineData(HeadlessE2ePresentation.FlowsRoute, "headless-e2e-testflyt")]
    [InlineData(HeadlessE2ePresentation.ReviewRoute, "headless-e2e-generer")]
    [InlineData(HeadlessE2ePresentation.ResultsRoute, "headless-e2e-resultater")]
    public void Each_tab_has_a_Slik_gjor_du_link_with_a_tooltip_to_its_part_of_the_guide(string route, string anchor)
    {
        var cut = Page(route);
        var link = cut.Find("[data-testid=he-guide-link]");
        link.TextContent.Should().Contain("Slik gjør du");
        link.GetAttribute("href").Should().Be($"/user-guide#{anchor}");
        link.GetAttribute("title").Should().NotBeNullOrWhiteSpace("the link says what the guide part covers");
    }

    [Fact]
    public void A_testflyt_is_made_from_testplan_cases_and_a_case_that_is_not_ready_cannot_be_chosen()
    {
        TestflowFromCasesRequest? sent = null;
        _api.Setup(a => a.TestflowCasesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((TestflowCasesView?)Cases(), (string?)null));
        _api.Setup(a => a.ProposeFromCasesAsync(It.IsAny<TestflowFromCasesRequest>(), It.IsAny<CancellationToken>()))
            .Callback<TestflowFromCasesRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(() => new HeadlessE2eProposeResult(true, "Foreslått testflyt «Skoletjeneste US 51990» med 1 steg.", SavedCallsFlow() with { Name = "Skoletjeneste US 51990" }, [], []));
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);
        ChooseNewFlow(cut, "plan");

        cut.Find("[data-testid=he-from-plan-plan]").Change(PlanId.ToString());
        var cases = cut.FindAll("[data-testid=he-plan-case]");
        cases.Should().HaveCount(2);
        cases[0].QuerySelector("[data-testid=he-case-readiness]")!.TextContent.Should().Be("Klar for generering");
        cases[1].GetAttribute("data-state").Should().Be(nameof(TestflowReadinessState.NotReady));
        cut.Find("[data-testid=he-plan-case-c2]").HasAttribute("disabled").Should().BeTrue("a case that is not ready cannot be a step");
        cases[1].TextContent.Should().Contain("endrer data").And.Contain("Brukt i Skoletjeneste, steg 2");
        cut.Find("[data-testid=he-from-plan-make]").HasAttribute("disabled").Should().BeTrue();

        cut.Find("[data-testid=he-plan-case-c1]").Change(true);
        cut.Find("input[data-testid=he-from-plan-name]").Input("Skoletjeneste US 51990");
        cut.Find("[data-testid=he-from-plan-make]").Click();

        cut.WaitForAssertion(() => sent.Should().NotBeNull());
        sent!.PlanId.Should().Be(PlanId);
        sent.CaseIds.Should().Equal("c1");
        sent.Name.Should().Be("Skoletjeneste US 51990");
    }

    [Fact]
    public void A_step_shows_its_case_the_flow_shows_what_it_covers_and_an_outdated_case_offers_Oppdater_fra_testtilfellet()
    {
        var cover = new TestflowCoverView(1, "US51990-01", "Hent skoletjenesten", PlanId, "US 51990 Skoletjeneste", "c1");
        var flow = SavedCallsFlow();
        _flowList = [flow with
        {
            State = HeadlessE2eFlowState.Utdatert, OutdatedByCase = true, StateReason = "Steg 1: testtilfellet US51990-01 er endret i testplanen «US 51990 Skoletjeneste».",
            Covers = [cover], Steps = [flow.Steps[0] with { Case = cover }, .. flow.Steps.Skip(1)],
        }];
        _api.Setup(a => a.CaseRefreshPreviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => ((HeadlessE2eRefreshPreview?)new HeadlessE2eRefreshPreview(true,
            "1 steg er endret i testtilfellet.", [new("s1", "SearchBarn", "data.x finnes", "data.x finnes\ndata.y = 1", true)]), (string?)null));
        string? refreshed = null;
        _api.Setup(a => a.CaseRefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<string, CancellationToken>((id, _) => refreshed = id)
            .ReturnsAsync(() => new HeadlessE2eFlowActionResult(true, "Oppdatert fra testtilfellet. Testflyten er et Utkast til du godkjenner den på nytt.", flow with { State = HeadlessE2eFlowState.Utkast }, []));
        var cut = Page(FlowRoute("hl-e2e:barn-og-tjenester"));

        cut.Markup.Should().Contain("Dekker:");
        cut.Find("[data-testid=he-step-case]").TextContent.Should().Contain("US51990-01");
        cut.Find("[data-testid=he-flow-detail-state]").TextContent.Should().Be("Utdatert");
        cut.Find("[data-testid=he-approve]").HasAttribute("disabled").Should().BeTrue("a testflyt is never approved silently after its case changed");

        cut.Find("[data-testid=he-case-refresh-preview]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-case-refresh-message]").TextContent.Should().Contain("endret i testtilfellet"));
        cut.Find("[data-testid=he-case-refresh]").Click();
        cut.WaitForAssertion(() => refreshed.Should().Be("hl-e2e:barn-og-tjenester"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-flow-detail-state]").TextContent.Should().Be("Utkast"));
    }

    [Fact]
    public void A_protected_testflyt_cannot_be_edited_or_deleted_and_offers_Lag_kopi()
    {
        string? copied = null;
        _flowList = [Flow() with { Seeded = true, Protected = true, State = HeadlessE2eFlowState.Godkjent, StateReason = "Godkjent av BirkNext (levert med)" }];
        _api.Setup(a => a.CopyFlowAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<string, CancellationToken>((id, _) => copied = id)
            .ReturnsAsync(() => new HeadlessE2eFlowActionResult(true, "Kopiert til «Barneprofil (kopi)».", Flow() with { FlowId = "hl-e2e:barneprofil-kopi", Name = "Barneprofil (kopi)" }, []));
        var cut = Page(FlowRoute("hl-e2e:barneprofil"));

        cut.Find("[data-testid=he-edit]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=he-edit]").GetAttribute("title").Should().Contain("Lag kopi");
        cut.Find("[data-testid=he-delete]").HasAttribute("disabled").Should().BeTrue();
        cut.Markup.Should().Contain("Fra BirkNext");
        cut.Find("[data-testid=he-copy]").Click();
        cut.WaitForAssertion(() => copied.Should().Be("hl-e2e:barneprofil"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-flow]").GetAttribute("data-flow").Should().Be("hl-e2e:barneprofil-kopi", "the copy opens so it can be changed"));
        cut.Find("[data-testid=he-flow-message]").TextContent.Should().Contain("Kopiert til");
    }

    // ── Layout (2026-12-15): list → detail, grouped prerequisites, one empty state, field status on Oppsett ──

    [Fact]
    public void Testflyter_lists_the_flows_and_opens_one_at_a_time_with_a_deep_link_and_a_way_back()
    {
        _flowList = [Flow(), SavedCallsFlow(), IntegrationFlow()];
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);

        cut.Find("[data-testid=he-flows]").GetAttribute("data-mode").Should().Be("list");
        cut.FindAll("[data-testid=he-flow-row]").Should().HaveCount(3);
        cut.FindAll("[data-testid=he-flow]").Should().BeEmpty("no flow's details are shown under the list");
        cut.FindAll("[data-testid=he-new-flow], [data-testid=he-from-plan], [data-testid=he-from-code]").Should().BeEmpty("the forms open from «Ny testflyt»");
        cut.Find("[data-testid=he-new-flow-menu]").TextContent.Should().Contain("Ny testflyt");
        cut.Find("[data-testid=he-flow-row][data-flow='hl-e2e:barn-og-tjenester'] [data-testid=he-flow-open]").GetAttribute("href")
            .Should().Be("/headless-e2e/flows?flow=hl-e2e%3Abarn-og-tjenester");

        Services.GetRequiredService<NavigationManager>().NavigateTo("/" + FlowRoute("hl-e2e:barn-og-tjenester"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-flows]").GetAttribute("data-mode").Should().Be("detail"));
        cut.FindAll("[data-testid=he-flow]").Should().ContainSingle().Which.GetAttribute("data-flow").Should().Be("hl-e2e:barn-og-tjenester");
        cut.FindAll("[data-testid=he-flow-row]").Should().BeEmpty("the detail shows only the chosen flow");
        cut.Find("[data-testid=he-flow-back]").GetAttribute("href").Should().Be("/headless-e2e/flows");
        cut.Find("[data-testid=he-page]").GetAttribute("data-view").Should().Be(HeadlessE2ePresentation.FlowsView);

        Services.GetRequiredService<NavigationManager>().NavigateTo("/headless-e2e/flows");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=he-flow-row]").Should().HaveCount(3));

        cut = Page("headless-e2e/flows#testflyt-hl-e2e-barneprofil");
        cut.Find("[data-testid=he-flow]").GetAttribute("data-flow").Should().Be("hl-e2e:barneprofil", "the older #testflyt-… links still open the flow");

        cut = Page(FlowRoute("hl-e2e:finnes-ikke"));
        cut.Find("[data-testid=he-flow-not-found]").TextContent.Should().Contain("hl-e2e:finnes-ikke");
        cut.FindAll("[data-testid=he-flow-row]").Should().HaveCount(3);
    }

    [Fact]
    public void In_a_flows_detail_the_inputs_are_terms_with_their_meaning_and_the_warnings_stay_above_the_approval()
    {
        _flowList = [SavedCallsFlow() with { Problems = ["Velg Test Data for «verdi.1»."], ApproveBlockedReason = "Rett det som står under «Kan ikke godkjennes ennå» først." }];
        var cut = Page(FlowRoute("hl-e2e:barn-og-tjenester"));

        var input = cut.Find("[data-testid=he-flow-inputs] [data-term='child.birkId']");
        input.QuerySelector("dt .ui-description-list-mono")!.TextContent.Should().Be("child.birkId");
        input.QuerySelector("dt .ui-description-list-note")!.TextContent.Should().Be("Testbarnets BirkId");
        input.QuerySelector("dd")!.TextContent.Should().Be("B022-0059");
        cut.Find("[data-testid=he-flow-inputs]").ClassList.Should().Contain("ui-description-list-wide");
        cut.FindAll("h3").Select(h => h.TextContent).Should().NotContain("Godkjenn", "the field «Godkjent av» names it; no second heading");
        var markup = cut.Find("[data-testid=he-flow]").InnerHtml;
        markup.IndexOf("data-testid=\"he-flow-problems\"", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("data-testid=\"he-approve\"", StringComparison.Ordinal), "setup and warnings above the action");
        cut.Find("[data-testid=he-flow-badges]").QuerySelectorAll("[role=group]").Should().HaveCount(2, "status tags and facts are two groups");

        _flowList = [IntegrationFlow() with { RequiredRole = "PRIV i Altinn TT02 (syntetisk innsender); SkoleService:ViewReport for barnet for testkontoen" }];
        cut = Page(FlowRoute("hl-e2e:skolenaervaer-rapport"));
        cut.Find("[data-testid=he-flow-role]").TextContent.Should().Be("Roller: 2 identiteter", "the tag stays short");
        cut.Find("[data-testid=he-flow-role]").GetAttribute("title").Should().Contain("SkoleService:ViewReport", "the whole text is the tooltip");
        cut.FindAll("[data-testid=he-flow-roles] dd").Select(d => d.TextContent).Should().Equal("PRIV i Altinn TT02 (syntetisk innsender)", "SkoleService:ViewReport for barnet for testkontoen");
    }

    [Fact]
    public void The_overview_lists_blockers_first_with_their_fix_and_the_variable_names_only_in_the_fold_out()
    {
        _overview = Overview() with
        {
            Prerequisites =
            [
                .. Overview().Prerequisites,
                new("pipeline", "Pipeline i Azure DevOps", HeadlessE2ePrerequisiteState.Verified, "Bekreftet (1 kjøring(er) importert)", "Resultater fra pipelinen er importert."),
                new("integration-child", "Syntetisk barn for integrasjon", HeadlessE2ePrerequisiteState.Missing, "Mangler", "Velg barnet.", "Åpne Test Data", HeadlessE2ePresentation.TestDataIntegrationHref,
                    ["IDPORTEN_TEST_CHILD_PID", "M2lbE2eTests"]),
            ],
        };
        var cut = Page();

        var items = cut.FindAll("[data-testid=he-readiness-card-items] li");
        items.TakeWhile(i => i.GetAttribute("data-blocking") == "true").Select(i => i.QuerySelector(".ui-readiness-item > span:not(.ui-tag)")!.TextContent).Should().Contain("Syntetisk barn for integrasjon");
        items.Should().NotContain(i => i.TextContent.Contains("Pipeline i Azure DevOps"), "what is in order is not listed as missing");
        var child = items.Single(i => i.TextContent.Contains("Syntetisk barn for integrasjon"));
        child.QuerySelector("a.ui-readiness-fix")!.GetAttribute("href").Should().Be(HeadlessE2ePresentation.TestDataIntegrationHref, "one fix link, straight to where it is fixed");
        var more = child.QuerySelector("details")!;
        more.HasAttribute("open").Should().BeFalse("the explanation is folded");
        more.QuerySelectorAll("[data-testid=he-readiness-card-code]").Select(c => c.QuerySelector("code")!.TextContent).Should().Equal("IDPORTEN_TEST_CHILD_PID", "M2lbE2eTests");
    }

    [Fact]
    public void The_overview_shows_one_empty_state_without_results_a_compact_table_with_them_and_one_line_for_the_testflyter()
    {
        _overview = Overview() with
        {
            SourceGroups = [new("Seeded", "Levert med BirkNext", [new("hl-e2e:barneprofil", "Barneprofil", HeadlessE2eFlowState.Godkjent, null, []), new("hl-e2e:kode67", "Kode 6 og 7", HeadlessE2eFlowState.Utkast, null, [])])],
        };
        var cut = Page();
        cut.FindAll("[data-testid=he-no-results]").Should().ContainSingle();
        cut.FindAll("[data-testid=he-flow-result]").Should().BeEmpty("no card per flow that only says «no results»");
        cut.Find("[data-testid=he-flows-summary]").TextContent.Should().Contain("2 testflyter: 1 godkjent, 1 utkast");
        cut.Find("[data-testid=he-flows-open]").GetAttribute("href").Should().Be("/headless-e2e/flows");
        cut.FindAll("[data-testid=he-group-flow]").Should().BeEmpty("the flows are listed under Testflyter, not here");

        var run = Run();
        _overview = Overview(run.Flows[0]) with { LatestRun = run };
        cut = Page();
        cut.FindAll("[data-testid=he-no-results]").Should().BeEmpty();
        var row = cut.Find("[data-testid=he-latest-table] [data-testid=he-latest-flow]");
        row.GetAttribute("data-status").Should().Be(nameof(HeadlessE2eStatus.Blokkert));
        row.QuerySelector("[data-testid=he-flow-status]")!.TextContent.Should().Be("Blokkert · Rolle");
        row.QuerySelector("[data-testid=he-flow-status]")!.ClassList.Should().NotContain(c => c.Contains("success"));
    }

    // ── 2026-12-15: the QA environment is the active Target Environment; old Oppsett links go to Oversikt ───────────────────────

    private static readonly HeadlessE2eTargetInput QaTarget = new("m2lb-qa", "M2LB QA", "QA", "https://m2lb-qa.example.test", "https://m2lb-qa.example.test");

    /// <summary>The active QA environment, saved for Headless E2E: nothing about the environment blocks.</summary>
    private void ReadyEnvironment()
    {
        _active = _settings.Profiles[0];
        Saved(QaTarget);
    }

    private void Saved(HeadlessE2eTargetInput? target) =>
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (new HeadlessE2eSettingsView { Target = target, RoleConfirmedByUser = true }, (string?)null));

    /// <summary>2026-12-15: the separate environment/repository box is gone — «Skriver til: M2lbE2eTests (målgren develop)» is the repository fact's
    /// fold-out, and a missing link is the fact's one fix (Git Sources with the role preselected).</summary>
    [Fact]
    public void The_repository_is_the_repository_facts_detail_and_a_missing_link_is_its_one_fix()
    {
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (new HeadlessE2eSettingsView
        {
            RepositoryUrl = "https://dev.azure.com/org/p/_git/M2lbE2eTests", RepositoryName = "M2lbE2eTests", TargetBranch = "develop", RepositoryLinked = true,
        }, (string?)null));
        var cut = Page();
        cut.FindAll("[data-testid=he-environment], [data-testid=he-repository-text]").Should().BeEmpty("no separate box under «Neste steg»");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=he-readiness-card-tip]").Select(t => t.TextContent).Should().Contain(t => t.Contains("Skriver til: M2lbE2eTests (målgren develop)")));

        _overview = Overview() with
        {
            Prerequisites = [new("repository", "Repo for testautomatisering", HeadlessE2ePrerequisiteState.Missing, "Mangler", "Ingen repo har rollen «Test automation».",
                "Koble test-automatiseringsrepoet", "/admin/system-settings?section=git-sources&role=test-automation#gss-test-automation")],
        };
        cut = Page();
        var repo = cut.FindAll("[data-testid=he-readiness-card-items] li").Single(i => i.TextContent.Contains("Repo for testautomatisering"));
        repo.GetAttribute("data-blocking").Should().Be("true");
        var fix = repo.QuerySelector("a.ui-readiness-fix")!;
        fix.GetAttribute("href").Should().Be("/admin/system-settings?section=git-sources&role=test-automation#gss-test-automation");
        fix.TextContent.Trim().Should().Be("Koble test-automatiseringsrepoet");
    }

    private void WithEnvironmentRow(HeadlessE2ePrerequisiteState state) => _overview = Overview() with
    {
        Prerequisites = [.. Overview().Prerequisites, new("environment", "QA-miljø for testene", state, state == HeadlessE2ePrerequisiteState.Found ? "Valgt" : "Mangler", "M2LB QA.")],
    };

    private AngleSharp.Dom.IElement? EnvironmentItem(IRenderedComponent<BirkNext.Web.Pages.HeadlessE2e> cut) =>
        cut.FindAll("[data-testid=he-readiness-card-items] li").FirstOrDefault(i => i.TextContent.Contains("QA-miljø"));

    /// <summary>State 1 of 3 (user: «the QA environment FOLLOWS the active Target Environment»): nothing saved and QA active → taken into use
    /// automatically — no button, no «ikke tatt i bruk», the prerequisite is in order.</summary>
    [Fact]
    public void An_active_QA_environment_with_nothing_saved_is_taken_into_use_automatically()
    {
        _active = _settings.Profiles[0];
        Saved(null);
        _api.Setup(a => a.SaveSettingsAsync(It.IsAny<HeadlessE2eSettingsUpdate>(), It.IsAny<CancellationToken>()))
            .Callback<HeadlessE2eSettingsUpdate, CancellationToken>((u, _) => _savedUpdate = u)
            .ReturnsAsync(() => (new HeadlessE2eSettingsView { Target = _savedUpdate!.Target, RoleConfirmedByUser = true }, (IReadOnlyList<string>)[]));
        WithEnvironmentRow(HeadlessE2ePrerequisiteState.Missing);
        var cut = Page();

        _savedUpdate!.Target.Should().Be(QaTarget, "it follows the active environment without a button");
        EnvironmentItem(cut).Should().BeNull("the environment is in order, so it is not missing");
        cut.Markup.Should().NotContain("ikke tatt i bruk").And.NotContain("Bruk det aktive miljøet");
        _api.Verify(a => a.SaveSettingsAsync(It.IsAny<HeadlessE2eSettingsUpdate>(), It.IsAny<CancellationToken>()), Times.Once, "once, never in a loop");
    }

    /// <summary>State 2 of 3: an EARLIER saved environment differs from the active one → «Lagret: X, aktivt nå: Y» and «Bruk det aktive miljøet»
    /// (a limit, never green, never switched silently).</summary>
    [Fact]
    public void When_the_saved_environment_differs_from_the_active_one_Oversikt_says_both_and_switches_only_on_request()
    {
        _active = new FrontendAnalysisProfile { Id = "m2lb-qa2", Name = "M2LB QA2", EnvironmentType = FrontendEnvironmentType.QA, TargetUrl = "https://m2lb-qa2.example.test", RestBaseUrl = "https://m2lb-qa2.example.test/api" };
        Saved(QaTarget);
        WithEnvironmentRow(HeadlessE2ePrerequisiteState.Found);
        var cut = Page();

        var item = EnvironmentItem(cut)!;
        item.TextContent.Should().Contain("lagret: M2LB QA, aktivt nå: M2LB QA2");
        item.GetAttribute("data-blocking").Should().Be("false", "a limit: never greener, never a blocker");
        _savedUpdate.Should().BeNull("nothing is switched silently");

        item.QuerySelector("[data-testid=he-readiness-card-fix-action]")!.TextContent.Should().Contain("Bruk det aktive miljøet");
        item.QuerySelector("[data-testid=he-readiness-card-fix-action]")!.Click();
        cut.WaitForAssertion(() => _savedUpdate.Should().NotBeNull());
        _savedUpdate!.Target.Should().Be(new HeadlessE2eTargetInput("m2lb-qa2", "M2LB QA2", "QA", "https://m2lb-qa2.example.test", "https://m2lb-qa2.example.test"));
        _savedUpdate.RoleConfirmedByUser.Should().BeTrue("only the environment changes");
    }

    /// <summary>State 3 of 3: the active environment is not QA (or none) → Mangler, and the fix opens the header context bar's environment menu,
    /// not Target Environments; whatever was saved, never greener.</summary>
    [Theory]
    [InlineData(FrontendEnvironmentType.Local)]
    [InlineData(FrontendEnvironmentType.Test)]
    [InlineData(null)]
    public void With_a_non_QA_or_no_active_environment_the_environment_is_missing_and_points_to_the_context_bar(FrontendEnvironmentType? type)
    {
        _active = type is { } t ? new FrontendAnalysisProfile { Id = "local", Name = "Local", EnvironmentType = t, TargetUrl = "https://local.example.test", RestBaseUrl = "https://local.example.test/api" } : null;
        Saved(QaTarget);
        WithEnvironmentRow(HeadlessE2ePrerequisiteState.Found);
        var requests = new ContextBarRequests();
        var opened = 0;
        requests.EnvironmentMenuRequested += () => { opened++; return Task.CompletedTask; };
        Services.AddSingleton(requests);
        var cut = Page();

        var item = EnvironmentItem(cut)!;
        item.GetAttribute("data-blocking").Should().Be("true", "never greener than the active environment, whatever was saved");
        if (type is not null) item.TextContent.Should().Contain("testmiljøet i toppen er Local");
        item.QuerySelectorAll("a").Should().BeEmpty("the fix is the context bar's menu, not a link to Target Environments");
        cut.Find("[data-testid=he-readiness-card-line]").TextContent.Should().StartWith("QA-miljø for testene");
        _savedUpdate.Should().BeNull("a non-QA environment is never taken into use");

        item.QuerySelector("[data-testid=he-readiness-card-fix-action]")!.Click();
        cut.WaitForAssertion(() => opened.Should().Be(1));
    }

    [Theory]
    [InlineData("headless-e2e?tab=setup")]
    [InlineData("headless-e2e/flows?tab=setup")]
    public void An_old_Oppsett_link_opens_Oversikt(string route)
    {
        var cut = Page(route);
        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => nav.ToBaseRelativePath(nav.Uri).Should().Be("headless-e2e"));
        cut.Find("[data-testid=he-page]").GetAttribute("data-view").Should().Be(HeadlessE2ePresentation.OverviewView);
        cut.FindAll("[data-testid=he-tab-setup]").Should().BeEmpty("there is no Oppsett tab");
        cut.Find("[data-testid=he-views]").TextContent.Should().NotContain("Oppsett");
    }

    [Fact]
    public void The_old_setup_address_redirects_to_Oversikt_and_is_not_a_page_to_document()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/headless-e2e/setup");
        Render<BirkNext.Web.Pages.HeadlessE2eSetupRedirect>();
        nav.ToBaseRelativePath(nav.Uri).Should().Be("headless-e2e");
        typeof(BirkNext.Web.Pages.HeadlessE2eSetupRedirect).GetCustomAttributes(typeof(RedirectOnlyPageAttribute), false).Should().ContainSingle();
        HeadlessE2ePresentation.IsOldSetupAddress("headless-e2e/setup").Should().BeTrue();
        HeadlessE2ePresentation.IsOldSetupAddress("headless-e2e?x=1&tab=setup").Should().BeTrue();
        HeadlessE2ePresentation.IsOldSetupAddress("headless-e2e/results?tab=results").Should().BeFalse();
    }
}
