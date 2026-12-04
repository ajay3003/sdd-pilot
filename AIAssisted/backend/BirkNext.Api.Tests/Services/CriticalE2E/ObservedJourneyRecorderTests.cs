using BirkNext.Api.Services.CriticalE2E;
using BirkNext.Api.Services.CriticalE2E.Automation;
using BirkNext.CriticalE2E;
using FluentAssertions;
using Moq;
using Xunit;

namespace BirkNext.Api.Tests.Services.CriticalE2E;

/// <summary>
/// Journey recording (2026-12-04): the tester clicks through the application, the Browser Companion reports typed steps, BirkNext keeps
/// them only while recording and makes read-only draft flows — a step that changes data ends a draft before it.
/// </summary>
public sealed class ObservedJourneyRecorderTests : IDisposable
{
    private const string Profile = "qa", Origin = "https://m2lbqa.example.test";
    private static readonly string[] Approved = [Origin];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-oj-" + Guid.NewGuid().ToString("N"));
    private readonly ObservedJourneyRecorder _recorder;

    public ObservedJourneyRecorderTests() => _recorder = new ObservedJourneyRecorder(_dir, TimeProvider.System);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static ObservedJourneyEvent Page(string route, string? heading) => new() { Kind = ObservedJourneyEventKind.Page, PageOrigin = Origin, Route = route, Title = "M2LB", Heading = heading };

    private static ObservedJourneyEvent Step(ObservedJourneyEventKind kind, string route, string name, CompanionSelector? selector, string tag = "button", string? role = "button",
        string? inputType = null, string? label = null, string? option = null) => new()
    {
        Kind = kind, PageOrigin = Origin, Route = route, OptionText = option,
        Element = new CompanionElementDescriptor { TagName = tag, Role = role, AccessibleName = name, Label = label, InputType = inputType, Recommended = selector },
    };

    private static CompanionSelector Role(string role, string name) => new() { Kind = CompanionSelectorKind.Role, Role = role, Name = name };

    private void Record(params ObservedJourneyEvent[] steps) { foreach (var s in steps) _recorder.Accept(Profile, Approved, s); }

    [Fact]
    public void Steps_are_kept_only_while_recording_and_only_from_an_approved_origin()
    {
        _recorder.Accept(Profile, Approved, Page("/barn", "Barn")).Should().BeFalse("nothing is recording");
        _recorder.Start(new(Profile, "Søk barn"));
        _recorder.Accept(Profile, Approved, Page("/barn", "Barn") with { PageOrigin = "https://elsewhere.test" }).Should().BeFalse();
        _recorder.Accept(Profile, Approved, Page("/barn", "Barn")).Should().BeTrue();
        _recorder.Accept(Profile, Approved, Page("/barn", "Barn")).Should().BeTrue("the same page twice in a row is one step");
        _recorder.Current(Profile)!.Events.Should().ContainSingle();

        var stopped = _recorder.Stop(Profile)!;
        stopped.Pages.Should().Be(1);
        _recorder.IsRecording(Profile).Should().BeFalse();
        _recorder.Accept(Profile, Approved, Page("/barn/1", "Ola")).Should().BeFalse("stopped");
        File.Exists(Path.Combine(_dir, stopped.Id + ".json")).Should().BeTrue();
        _recorder.List().Should().ContainSingle(j => j.Id == stopped.Id && j.Name == "Søk barn");
    }

    [Fact]
    public void A_second_recording_in_the_same_environment_is_refused()
    {
        _recorder.Start(new(Profile, null));
        var again = () => _recorder.Start(new(Profile, null));
        again.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("Lagre", "button", null, true)]
    [InlineData("Send til godkjenning", "button", null, true)]
    [InlineData("Slett", "button", null, true)]
    [InlineData("Søk", "button", "submit", false)]
    [InlineData("Lagre", "tab", null, false)]
    [InlineData("Vis detaljer", "button", null, false)]
    [InlineData("Barneprofil", "link", null, false)]
    public void What_changes_data_is_decided_by_role_and_name(string name, string role, string? inputType, bool changes) =>
        ObservedJourneyRecorder.ChangesData(Step(ObservedJourneyEventKind.Click, "/", name, Role(role, name), role == "link" ? "a" : "button", role, inputType)).Should().Be(changes);

    [Fact]
    public void A_recording_becomes_read_only_drafts_split_at_a_step_that_changes_data()
    {
        _recorder.Start(new(Profile, "Iterasjon 14"));
        Record(
            Page("/barn/sok", "Søk etter barn"),
            Step(ObservedJourneyEventKind.Fill, "/barn/sok", "Navn eller fødselsnummer", new() { Kind = CompanionSelectorKind.Label, Value = "Navn eller fødselsnummer" }, "input", "textbox", "search", "Navn eller fødselsnummer"),
            Step(ObservedJourneyEventKind.Click, "/barn/sok", "Søk", Role("button", "Søk")),
            Step(ObservedJourneyEventKind.Click, "/barn/sok", "Ola Nordmann", Role("link", "Ola Nordmann"), "a", "link"),
            Page("/barn/7", "Barneprofil"),
            Step(ObservedJourneyEventKind.Select, "/barn/7", "Tjeneste", new() { Kind = CompanionSelectorKind.Label, Value = "Tjeneste" }, "select", "combobox", option: "Fosterhjem"),
            Step(ObservedJourneyEventKind.Click, "/barn/7", "Lagre", Role("button", "Lagre")),
            Page("/barn/7/historikk", "Historikk"),
            Step(ObservedJourneyEventKind.Click, "/barn/7/historikk", "Uten velger", null));
        var journey = _recorder.Get(_recorder.Stop(Profile)!.Id)!;

        var result = ObservedJourneyDrafts.Build(journey, new(Profile, "env-qa", "M2LB"));

        result.Flows.Should().HaveCount(2);
        result.LeftOut.Should().Be(1);
        result.WithoutSelector.Should().Be(1);
        var first = result.Flows[0];
        first.Steps.Select(s => s.BrowserAction).Should().Equal(
            CompanionActionKind.Navigate, CompanionActionKind.WaitForRoute, CompanionActionKind.AssertVisible, CompanionActionKind.Fill, CompanionActionKind.Click,
            CompanionActionKind.Click, CompanionActionKind.WaitForRoute, CompanionActionKind.AssertVisible, CompanionActionKind.Select, CompanionActionKind.AssertVisible);
        first.Steps.Should().NotContain(s => s.Description.Contains("Lagre") && s.BrowserAction == CompanionActionKind.Click, "a step that changes data is never in a draft");
        first.Steps[0].Value.Should().Be("/barn/sok");
        first.Steps.Single(s => s.BrowserAction == CompanionActionKind.Fill).Value.Should().Be("${data:navn_eller_fodselsnummer}", "the typed value was never recorded");
        first.Steps.Single(s => s.BrowserAction == CompanionActionKind.Select).Value.Should().Be("Fosterhjem");
        first.Steps[^1].Should().Match<CriticalE2EStepDefinition>(s => s.IsFinalAssertion && s.Selector!.Name == "Barneprofil");
        (first.Enabled, first.Kind, first.Source, first.Module, first.EnvironmentId).Should().Be((false, CriticalE2EFlowKind.Diagnostic, CriticalE2EFlowSource.ObservedJourney, "M2LB", "env-qa"));
        first.Description.Should().Contain("stops before «Lagre»").And.Contain("navn_eller_fodselsnummer");
        first.ConfigurationProblem().Should().BeNull("a draft is a complete flow, only disabled");

        var second = result.Flows[1];
        second.Steps[0].Value.Should().Be("/barn/7/historikk", "the next draft opens the next page directly");
        second.Steps[^1].Selector!.Name.Should().Be("Historikk");
        second.Description.Should().Contain("no unique selector");
    }

    [Fact]
    public void Creating_drafts_saves_them_and_remembers_them_on_the_recording()
    {
        _recorder.Start(new(Profile, "Kort"));
        Record(Page("/", "Forside"), Step(ObservedJourneyEventKind.Click, "/", "Barn", Role("link", "Barn"), "a", "link"), Page("/barn", "Barn"));
        var id = _recorder.Stop(Profile)!.Id;
        var critical = new Mock<ICriticalE2EService>();
        critical.Setup(c => c.SaveFlow(It.IsAny<CriticalE2EFlowDefinition>())).Returns((CriticalE2EFlowDefinition f) => f with { Id = "flow-1" });

        var result = _recorder.CreateDrafts(id, new(Profile, "env-qa", null), critical.Object);

        result.FlowIds.Should().Equal("flow-1");
        _recorder.Get(id)!.DraftFlowIds.Should().Equal("flow-1");
        _recorder.List().Single(j => j.Id == id).Drafts.Should().Be(1);
    }

    [Fact]
    public void Drafts_are_refused_while_recording_and_an_unknown_id_is_not_read_from_disk()
    {
        _recorder.Start(new(Profile, null));
        var id = _recorder.Current(Profile)!.Id;
        var whileRecording = () => _recorder.CreateDrafts(id, new(Profile, "env", null), Mock.Of<ICriticalE2EService>());
        whileRecording.Should().Throw<InvalidOperationException>();
        _recorder.Get("../../secrets").Should().BeNull();
        _recorder.Delete("..\\x").Should().BeFalse();
    }

    [Fact]
    public void A_check_added_while_recording_becomes_the_drafts_final_assertion()
    {
        _recorder.Start(new(Profile, "Med kontroll"));
        Record(Page("/barn/sok", "Søk etter barn"), Step(ObservedJourneyEventKind.Click, "/barn/sok", "Ola Nordmann", Role("link", "Ola Nordmann"), "a", "link"), Page("/barn/7", "Barneprofil"));
        var status = new CompanionElementDescriptor { PageOrigin = Origin, PageRoute = "/barn/7", TagName = "span", AccessibleName = "Aktiv", TestId = "barn-status",
            Recommended = new() { Kind = CompanionSelectorKind.TestId, Value = "barn-status" } };
        var check = _recorder.AddCheck(new(Profile, status, CheckText: true));
        check.Kind.Should().Be(ObservedJourneyEventKind.Check);
        check.ExpectedText.Should().Be("Aktiv");
        _recorder.Accept(Profile, Approved, check with { Seq = 0 }).Should().BeFalse("a check never comes from the page");

        var flow = ObservedJourneyDrafts.Build(_recorder.Get(_recorder.Stop(Profile)!.Id)!, new(Profile, "env-qa", null)).Flows.Single();

        var last = flow.Steps[^1];
        (last.BrowserAction, last.Expected, last.Match, last.IsFinalAssertion).Should().Be((CompanionActionKind.AssertText, "Aktiv", CompanionTextMatch.Contains, true));
        last.Selector!.Value.Should().Be("barn-status");
        flow.Steps.Count(s => s.IsFinalAssertion).Should().Be(1, "the heading check is not added on top");
        flow.ConfigurationProblem().Should().BeNull();
    }

    [Fact]
    public void A_check_needs_a_recording_and_a_selector()
    {
        var element = new CompanionElementDescriptor { TagName = "h1", AccessibleName = "Barn", Recommended = Role("heading", "Barn") };
        var noRecording = () => _recorder.AddCheck(new(Profile, element, false));
        noRecording.Should().Throw<InvalidOperationException>();
        _recorder.Start(new(Profile, null));
        var noSelector = () => _recorder.AddCheck(new(Profile, element with { Recommended = null }, false));
        noSelector.Should().Throw<ArgumentException>();
        var noText = () => _recorder.AddCheck(new(Profile, element with { AccessibleName = null }, true));
        noText.Should().Throw<ArgumentException>();
        _recorder.AddCheck(new(Profile, element, false)).ExpectedText.Should().BeNull("a visibility check");
    }
}
