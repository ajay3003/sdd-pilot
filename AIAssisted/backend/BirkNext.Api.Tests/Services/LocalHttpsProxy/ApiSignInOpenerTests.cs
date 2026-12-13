using BirkNext.Api.Services.BrowserCompanion;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.BrowserCompanion;
using BirkNext.CriticalE2E;
using BirkNext.LocalHttpsProxy;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-13 (user: «Can't we open the dedicated browser directly with /person and Anand as search criteria so that we don't have to check
/// sign-ins manually?»): «Open in dedicated browser» opens the API's page in the dedicated browser and types the search term there, through
/// typed Browser Companion commands — and sends NOTHING unless this environment's dedicated browser session is the one in use.
/// </summary>
public sealed class ApiSignInOpenerTests
{
    private const string Profile = "qa", Session = "s1", Origin = "https://app.example.test";
    private static readonly string Fingerprint = new('a', 64);

    private static LocalHttpsProxyStatus Proxy(string type = "QA", bool edge = true, int signedInCalls = 0) => new()
    {
        SessionId = Session, ProfileId = Profile, ContextFingerprint = Fingerprint, ProxyListening = true, EnvironmentType = type, TargetOrigin = Origin + "/",
        EdgeRunning = edge, AuthenticatedRequestsObserved = signedInCalls,
    };

    private sealed class StatusQuery(LocalHttpsProxyStatus? status) : ILocalHttpsProxyStatusQuery
    {
        public LocalHttpsProxyStatus? StatusForProfile(string profileId, string contextFingerprint) =>
            status is not null && status.ProfileId == profileId && status.ContextFingerprint == contextFingerprint ? status : null;
    }

    /// <summary>A companion whose page in tab t1 reloads on Navigate (a new instance on the route) and whose fields answer as scripted.</summary>
    public sealed class Companion : IBrowserCompanionService
    {
        public bool Connected = true;
        public List<BrowserCompanionLivePage> Pages = [new() { PageId = "t1-a", Origin = Origin, Route = "/", ContentScriptInstanceId = "a" }];
        public List<CompanionAutomationCommand> Sent { get; } = [];
        public int Windows;
        /// <summary>Selector value → found (visible and unique) or not.</summary>
        public Func<CompanionSelector, bool> Finds = s => s.Value.Contains("Søk etter", StringComparison.Ordinal);
        private readonly Dictionary<string, CompanionAutomationResult> _results = [];

        public BrowserCompanionStatus Status(string profileId) => new()
        {
            Live = new BrowserCompanionLiveSession { ProfileId = profileId, ExtensionConnected = Connected, LivePages = [.. Pages] },
        };
        public void OpenAutomationWindow(string profileId) => Windows++;
        public CompanionCommandDispatchResult Dispatch(CompanionAutomationCommand command)
        {
            Sent.Add(command);
            var passed = command.Action switch
            {
                CompanionActionKind.Navigate => true,
                CompanionActionKind.WaitForVisible or CompanionActionKind.Fill => Finds(command.Selector!),
                _ => false,
            };
            if (command.Action == CompanionActionKind.Navigate)
                Pages = [new() { PageId = "t1-b", Origin = Origin, Route = command.Value!, ContentScriptInstanceId = "b" }];
            _results[command.CommandId] = new CompanionAutomationResult
            {
                CommandId = command.CommandId, Status = passed ? CriticalE2EStatus.Passed : CriticalE2EStatus.Failed,
                SanitizedError = passed ? null : "Selector matched 2 elements; it must identify exactly one.",
            };
            return new CompanionCommandDispatchResult { Accepted = true, CommandId = command.CommandId };
        }
        public Task<CompanionAutomationResult> AwaitResultAsync(string commandId, CancellationToken cancellationToken) => Task.FromResult(_results[commandId]);
        public void CancelCommand(string commandId, string reason) { }

        public BrowserCompanionPairingChallenge StartPairing(BrowserCompanionPairingStartRequest request) => throw new NotSupportedException();
        public BrowserCompanionPairResult CompletePairing(BrowserCompanionPairRequest request, string extensionOrigin) => throw new NotSupportedException();
        public BrowserCompanionAcceptResult Heartbeat(BrowserCompanionHeartbeat heartbeat, string extensionOrigin) => throw new NotSupportedException();
        public BrowserCompanionAcceptResult AcceptEvidence(BrowserCompanionEvidenceEnvelope envelope, string extensionOrigin) => throw new NotSupportedException();
        public BrowserCompanionStatus Unpair(string profileId) => throw new NotSupportedException();
        public BrowserCompanionPairResult ValidateSession(string sessionId, string profileId, string extensionOrigin) => throw new NotSupportedException();
        public BrowserCompanionAcceptResult CompleteCommand(CompanionAutomationResultEnvelope envelope, string extensionOrigin) => throw new NotSupportedException();
    }

    private static ApiSignInOpener Opener(LocalHttpsProxyStatus? status, Companion companion) =>
        new(new StatusQuery(status), companion, NullLogger<ApiSignInOpener>.Instance) { PollInterval = TimeSpan.FromMilliseconds(1) };

    private static ApiSignInOpenRequest Request(string route = "/person", string? term = "Anand", string session = Session) =>
        new(session, Profile, Fingerprint, "/api/person", route, term);

    [Fact]
    public async Task Opens_the_page_in_the_signed_in_tab_waits_for_the_search_box_and_types_the_term()
    {
        var companion = new Companion();
        var result = await Opener(Proxy(), companion).OpenAsync(Request(), CancellationToken.None);

        result.Done.Should().BeTrue(result.Message);
        result.Message.Should().Be("Opened /person and searched for «Anand» in the dedicated browser.");
        result.Steps.Should().Equal("Opened /person in the dedicated browser.", "Searched for «Anand».");
        companion.Windows.Should().Be(1, "the companion is asked to poll quickly");
        companion.Sent.Select(c => c.Action).Should().Equal(CompanionActionKind.Navigate, CompanionActionKind.WaitForVisible, CompanionActionKind.Fill);
        companion.Sent[0].Value.Should().Be("/person");
        companion.Sent[0].PageId.Should().Be("t1-a", "the one page of the application that is open: the tab the tester signed in with");
        companion.Sent[1].PageId.Should().Be("t1-b", "after the load, the same tab's new page");
        companion.Sent[2].Value.Should().Be("Anand");
        companion.Sent[2].Selector.Should().Be(ApiSignInRecipes.SearchFields[0]);
        companion.Sent.Should().OnlyContain(c => c.TargetOrigin == Origin && c.ProfileId == Profile);
        companion.Sent.Should().NotContain(c => c.Action == CompanionActionKind.Click, "nothing that could change data is pressed");
    }

    [Fact]
    public async Task An_ambiguous_search_box_is_skipped_for_the_next_candidate_and_none_found_says_so()
    {
        var companion = new Companion { Finds = s => s.Value == "input[type=search]" };
        var result = await Opener(Proxy(), companion).OpenAsync(Request(), CancellationToken.None);
        result.Done.Should().BeTrue();
        companion.Sent.Last().Should().Match<CompanionAutomationCommand>(c => c.Action == CompanionActionKind.Fill && c.Selector!.Value == "input[type=search]");

        var none = new Companion { Finds = _ => false };
        var nothing = await Opener(Proxy(), none).OpenAsync(Request(), CancellationToken.None);
        nothing.Done.Should().BeFalse();
        nothing.Message.Should().Contain("found no single search box").And.Contain("Search for «Anand» by hand");
        none.Sent.Should().NotContain(c => c.Action == CompanionActionKind.Fill, "nothing is typed into a field that was not found uniquely");
    }

    [Fact]
    public async Task Without_a_search_term_only_the_page_is_opened()
    {
        var companion = new Companion();
        var result = await Opener(Proxy(), companion).OpenAsync(Request("/", null), CancellationToken.None);
        result.Done.Should().BeTrue();
        result.Message.Should().Be("Opened / in the dedicated browser.");
        companion.Sent.Select(c => c.Action).Should().Equal(CompanionActionKind.Navigate);
    }

    public static TheoryData<string, Func<Companion>, LocalHttpsProxyStatus?, ApiSignInOpenRequest, string> Refusals => new()
    {
        { "no proxy session", () => new Companion(), null, Request(), "Local HTTPS proxy is not running" },
        { "another session", () => new Companion(), Proxy(), Request(session: "old"), "Local HTTPS proxy is not running" },
        { "Production", () => new Companion(), Proxy("Production"), Request(), "Production" },
        { "no dedicated browser in use", () => new Companion(), Proxy(edge: false, signedInCalls: 0), Request(), "No dedicated browser is in use" },
        { "companion not connected", () => new Companion { Connected = false }, Proxy(), Request(), "Browser Companion in the dedicated browser is not connected" },
        { "no page of the application", () => new Companion { Pages = [] }, Proxy(), Request(), "No page of https://app.example.test is open" },
        { "two pages", () => new Companion { Pages = [new() { PageId = "t1-a", Origin = Origin, Route = "/" }, new() { PageId = "t2-a", Origin = Origin, Route = "/x" }] },
            Proxy(), Request(), "close all but the one you signed in with" },
        { "another origin", () => new Companion(), Proxy(), Request("https://evil.example/person"), "must be a path of the application" },
        { "protocol-relative", () => new Companion(), Proxy(), Request("//evil.example/x"), "must be a path of the application" },
        { "a term that is too long", () => new Companion(), Proxy(), Request(term: new string('x', 81)), "search term must be" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Nothing_is_sent_unless_this_environments_dedicated_browser_is_in_use(string why, Func<Companion> make, LocalHttpsProxyStatus? status, ApiSignInOpenRequest request, string reason)
    {
        var companion = make();
        var result = await Opener(status, companion).OpenAsync(request, CancellationToken.None);
        result.Done.Should().BeFalse(why);
        result.Message.Should().Contain(reason, why);
        companion.Sent.Should().BeEmpty($"{why}: no command reaches any browser");
        companion.Windows.Should().Be(0, why);
    }

    [Fact]
    public async Task A_browser_the_tester_pointed_at_the_proxy_counts_once_the_proxy_has_seen_its_signed_in_calls()
    {
        var companion = new Companion();
        var result = await Opener(Proxy(edge: false, signedInCalls: 3), companion).OpenAsync(Request(), CancellationToken.None);
        result.Done.Should().BeTrue(result.Message);
    }

    [Fact]
    public void The_start_page_is_kept_as_the_page_an_API_is_called_from()
    {
        var call = new ObservedCall { Host = "app.example.test", Path = "/api/autorisasjon/v1/me", RequestHeaders = [new ObservedField("Referer", "https://app.example.test/")] };
        ApiSignInOverview.PageOf(call).Should().Be("https://app.example.test/");
        ApiSignInOverview.PageOf(call with { RequestHeaders = [new ObservedField("Referer", "https://app.example.test/person?x=1")] }).Should().Be("https://app.example.test/person");
        ApiSignInOverview.PageOf(call with { RequestHeaders = [] }).Should().BeNull();
    }
}
