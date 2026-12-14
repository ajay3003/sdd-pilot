using BirkNext.HeadlessE2E;
using BirkNext.Ui;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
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
/// prefilled «Opprett pull request» link, Resultater with the TRX file picker and Blokkert kept apart from Feilet, Oppsett without any password or
/// token field and never a production Target Environment; hidden in Feature Visibility = a notice only; kit components only.
/// </summary>
public sealed class HeadlessE2ePageTests : BunitContext
{
    private const string PrUrl = "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests/pullrequestcreate?sourceRef=birknext/headless-e2e/20261214-0930&targetRef=main";
    private readonly Mock<IHeadlessE2eApiService> _api = new();
    private readonly FeatureVisibilityService _features = new();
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

    private static HeadlessE2eOverview Overview(params HeadlessE2eFlowResultView[] flows) => new()
    {
        Prerequisites =
        [
            new("git", "Git og Git Credential Manager på denne maskinen", HeadlessE2ePrerequisiteState.Found, "Funnet", "Git 2.47."),
            new("repository", "Repoet M2lbE2eTests: skrivetilgang for grener", HeadlessE2ePrerequisiteState.NotConfirmed, "Opprettet – tilgang ikke bekreftet", "Bekreftes ved første push.", "Åpne Oppsett", "/headless-e2e/setup"),
            new("role", "testbruker01 har rolle som kan lese B022-0059", HeadlessE2ePrerequisiteState.UserConfirmed, "Bekreftet av bruker (manuelt)", "Første grønne kjøring bekrefter det."),
            new("secret", "Variabelgruppe M2lbE2eTests med hemmelig E2E_TEST_PASSWORD (Pipelines › Library), og pipelinen har tilgang til gruppen", HeadlessE2ePrerequisiteState.NotConfirmed, "Ikke bekreftet", "Bekreftes av en TRX."),
        ],
        Flows = flows.Length > 0 ? flows : [new("hl-e2e:barneprofil", "Barneprofil", HeadlessE2eStatus.IkkeKjort, null, "Ingen resultater importert ennå.", [])],
        BirkNextVersion = "1.0.0",
    };

    private static HeadlessE2ePrepareResult Prepared(params HeadlessE2eDriftView[] drift) => new()
    {
        PreviewId = "p1", State = HeadlessE2ePrepareState.Ready, Message = "9 fil(er) endres; 1 flyt(er) er lagt til eller endret.", Branch = "birknext/headless-e2e/20261214-0930",
        Flows = [new("hl-e2e:barneprofil", "Barneprofil", "lagt til")], Drift = drift,
        Files =
        [
            new("tests/Flows/BarneprofilTests.cs", HeadlessE2eFileChangeKind.Added, false, "diff --git a/x b/x\n@@ -0,0 +1,2 @@\n+public sealed class BarneprofilTests\n+{\n", false),
            new("testdata/qa.json", HeadlessE2eFileChangeKind.Added, false, "@@ -0,0 +1 @@\n+{ \"child.birkId\": \"B022-0059\" }\n", false),
            new("lib/BirkNext.E2E.Runtime/E2eRunner.cs", HeadlessE2eFileChangeKind.Added, true, "@@ -0,0 +1 @@\n+namespace BirkNext.E2E.Runtime;\n", false),
        ],
        PullRequestTitle = "Headless E2E: 1 flyt oppdatert (BirkNext 1.0.0)", PullRequestDescription = "Generert av BirkNext.",
    };

    private static HeadlessE2eFlowView Flow() => new("hl-e2e:barneprofil", "Barneprofil", "Saksbehandler åpner barnets profil.", "Hovedsaksbehandler", "Leser bare", "BirkNext (levert med, godkjent for første versjon)",
        [new("child.birkId", "Testbarnets BirkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}", "B022-0059", null)],
        [new(1, "Søk etter barnet", "/api/person", "GraphQL", "POST", "/api/person/graphql", "SearchBarn", "query SearchBarn { x }", "{\"birkId\":\"{input:child.birkId}\"}", ["barnId fra $.data.x"], ["Ett treff"], "Source:M2LB")],
        [new(5, "Henvisning og handlingsplan", "Ingen API ennå (stub i M2LB-frontenden).")], []);

    public HeadlessE2ePageTests()
    {
        _api.Setup(a => a.OverviewAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (_overview, (string?)null));
        _api.Setup(a => a.FlowsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((IReadOnlyList<HeadlessE2eFlowView>?)[Flow()], (string?)null));
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (new HeadlessE2eSettingsView { TestAccountFromUnattendedLogin = "testbruker01@example.test", WorkingFolder = @"C:\App_Data\headless-e2e\repository", GitVersion = "2.47.0", CredentialManagerFound = true, RoleConfirmedByUser = true }, (string?)null));
        _api.Setup(a => a.SaveSettingsAsync(It.IsAny<HeadlessE2eSettingsUpdate>(), It.IsAny<CancellationToken>()))
            .Callback<HeadlessE2eSettingsUpdate, CancellationToken>((u, _) => _savedUpdate = u).ReturnsAsync(() => (new HeadlessE2eSettingsView(), (IReadOnlyList<string>)[]));
        _api.Setup(a => a.PrepareAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _prepare);
        _api.Setup(a => a.SendAsync(It.IsAny<HeadlessE2eSendRequest>(), It.IsAny<CancellationToken>()))
            .Callback<HeadlessE2eSendRequest, CancellationToken>((r, _) => _sentRequest = r)
            .ReturnsAsync(() => new HeadlessE2eSendResult { Sent = true, Branch = "birknext/headless-e2e/20261214-0930", PullRequestCreateUrl = PrUrl, PullRequestTitle = "Headless E2E: 1 flyt oppdatert (BirkNext 1.0.0)", PullRequestDescription = "Generert av BirkNext.", Message = "Grenen er sendt." });
        _api.Setup(a => a.RunsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => ((IReadOnlyList<HeadlessE2eRunView>?)_runs, (string?)null));
        _api.Setup(a => a.ImportAsync(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .Callback<string, byte[], CancellationToken>((n, c, _) => _importedFile = (n, c))
            .ReturnsAsync(() => new HeadlessE2eImportResult(true, "Importert.", Run()));
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(s => s.IsLoaded).Returns(true);
        settings.SetupGet(s => s.Settings).Returns(() => _settings);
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

    [Fact]
    public void The_overview_lists_the_prerequisites_and_the_users_word_is_never_green()
    {
        var cut = Page();
        cut.Find("[data-testid=he-page]").GetAttribute("data-view").Should().Be(HeadlessE2ePresentation.OverviewView);
        cut.Find("[data-testid=he-prereq-headline]").TextContent.Should().Contain("ikke bekreftet ennå");
        var rows = cut.FindAll("[data-testid=he-prereq]");
        rows.Should().HaveCount(4);
        cut.Find("[data-testid=he-prereq][data-key=role]").GetAttribute("data-status").Should().Be(nameof(CheckState.Warning), "the user's word is not a verification");
        cut.Find("[data-testid=he-prereq][data-key=role]").TextContent.Should().Contain("Bekreftet av bruker (manuelt)");
        cut.Find("[data-testid=he-prereq][data-key=repository]").TextContent.Should().Contain("Opprettet – tilgang ikke bekreftet");
        cut.Find("[data-testid=he-prereq][data-key=git]").GetAttribute("data-status").Should().Be(nameof(CheckState.Passed));
        cut.Find("[data-testid=he-no-results]").TextContent.Should().Contain("Resultater");
        cut.Markup.Should().NotContain("NuGet").And.NotContain("PAT");
    }

    [Fact]
    public void Flows_show_the_steps_the_Test_Data_input_and_the_part_that_is_not_covered()
    {
        var cut = Page(HeadlessE2ePresentation.FlowsRoute);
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
        send.GetAttribute("title").Should().Be("Skriv hvem som godkjenner.");
        cut.Find("[data-testid=he-send-why]").TextContent.Should().Contain("Skriv hvem som godkjenner.");
    }

    [Fact]
    public void Approve_and_send_pushes_and_offers_the_prefilled_pull_request_link_with_copyable_title_and_description()
    {
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-approved-by]"));
        cut.Find("[data-testid=he-approved-by]").Input("Ajay");
        cut.Find("[data-testid=he-send]").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid=he-send]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=he-send-result]").GetAttribute("data-sent").Should().Be("true"));
        _sentRequest.Should().Be(new HeadlessE2eSendRequest("p1", "Ajay", false));
        cut.Find("[data-testid=he-open-pr]").GetAttribute("href").Should().Be(PrUrl);
        cut.Find("[data-testid=he-open-pr]").TextContent.Should().Contain("Opprett pull request");
        cut.Find("[data-testid=he-sent-title-text]").TextContent.Should().Be("Headless E2E: 1 flyt oppdatert (BirkNext 1.0.0)");
        cut.Find("[data-testid=he-sent-description-text]").TextContent.Should().Contain("Generert av BirkNext.");
    }

    [Fact]
    public void Hand_edits_must_be_confirmed_before_sending()
    {
        _prepare = Prepared(new HeadlessE2eDriftView("lib/BirkNext.E2E.Runtime/E2eRunner.cs", "Endret utenfor BirkNext", true));
        var cut = Page(HeadlessE2ePresentation.ReviewRoute);
        cut.Find("[data-testid=he-prepare]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=he-drift]").TextContent.Should().Contain("E2eRunner.cs"));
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

    [Fact]
    public void Setup_has_no_password_or_token_field_offers_no_production_environment_and_saves_the_choice()
    {
        var cut = Page(HeadlessE2ePresentation.SetupRoute);
        cut.FindAll("input[type=password]").Should().BeEmpty("BirkNext never takes a password or token for Headless E2E");
        cut.Markup.Should().NotContain("M2LB PROD");
        cut.Find("[data-testid=he-test-account]").GetAttribute("placeholder").Should().Contain("testbruker01@example.test");
        cut.Find("input[data-testid=he-read-only]").HasAttribute("disabled").Should().BeTrue("read-only is locked in the first version");
        cut.Find("[data-testid=he-target]").Change("m2lb-qa");
        cut.Find("[data-testid=he-save]").Click();

        cut.WaitForAssertion(() => _savedUpdate.Should().NotBeNull());
        _savedUpdate!.Target.Should().Be(new HeadlessE2eTargetInput("m2lb-qa", "M2LB QA", "QA", "https://m2lb-qa.example.test", "https://m2lb-qa.example.test"));
        cut.Find("[data-testid=he-settings-saved]");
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
    [InlineData("headless-e2e/review")]
    [InlineData("headless-e2e/results")]
    [InlineData("headless-e2e/setup")]
    public void The_pages_use_kit_components_only(string route)
    {
        var cut = Page(route);
        if (route.EndsWith("review")) { cut.Find("[data-testid=he-prepare]").Click(); cut.WaitForAssertion(() => cut.Find("[data-testid=he-library-group]")); }
        cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("table").Should().BeEmpty();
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
}
