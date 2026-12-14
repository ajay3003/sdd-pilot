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
        public List<string> Capabilities = [];
        private int _reloads;
        public List<CompanionAutomationCommand> Sent { get; } = [];
        public int Windows;
        /// <summary>Selector value → found (visible and unique) or not.</summary>
        public Func<CompanionSelector, bool> Finds = s => s.Value.Contains("Søk etter", StringComparison.Ordinal);
        private readonly Dictionary<string, CompanionAutomationResult> _results = [];
        /// <summary>Known gaps 2026-12-14: what the page shows for each hit candidate (VerifySelectors); per read, so a list can change.</summary>
        public Func<int, CompanionSelector, CompanionSelectorCheck>? Hits;
        private int _hitReads;
        /// <summary>The route a Click on the chosen hit opens in the same tab (null = the click opens nothing).</summary>
        public string? ClickOpens;

        public BrowserCompanionStatus Status(string profileId) => new()
        {
            Live = new BrowserCompanionLiveSession { ProfileId = profileId, ExtensionConnected = Connected, LivePages = [.. Pages], Capabilities = [.. Capabilities] },
        };
        public void OpenAutomationWindow(string profileId) => Windows++;
        public CompanionCommandDispatchResult Dispatch(CompanionAutomationCommand command)
        {
            Sent.Add(command);
            var passed = command.Action switch
            {
                CompanionActionKind.Navigate or CompanionActionKind.OpenTab => true,
                CompanionActionKind.WaitForVisible or CompanionActionKind.Fill => Finds(command.Selector!) && Pages.Any(p => p.PageId == command.PageId),
                CompanionActionKind.VerifySelectors => Hits is not null,
                CompanionActionKind.Click => Hits is not null || Finds(command.Selector!),
                _ => false,
            };
            List<CompanionSelectorCheck>? checks = null;
            if (command.Action == CompanionActionKind.VerifySelectors && Hits is not null)
            {
                var read = _hitReads++;
                checks = [.. command.Selectors!.Select(s => Hits(read, s) with { Selector = s })];
            }
            if (command.Action == CompanionActionKind.Click && ClickOpens is not null && Pages.FirstOrDefault(p => p.PageId == command.PageId) is { } clickedIn)
                Pages = [.. Pages.Select(p => p == clickedIn ? p with { PageId = $"{p.TabKey}-z", Route = ClickOpens } : p)];
            // Navigate reloads the bound tab (same TabKey, a new instance «b», «c», …); OpenTab adds tab t9 on the route.
            if (command.Action == CompanionActionKind.Navigate && Pages.FirstOrDefault(p => p.PageId == command.PageId) is { } bound)
            {
                var instance = ((char)('b' + _reloads++)).ToString();
                Pages = [.. Pages.Select(p => p == bound ? p with { PageId = $"{p.TabKey}-{instance}", Route = command.Value!, ContentScriptInstanceId = instance } : p)];
            }
            if (command.Action == CompanionActionKind.OpenTab)
                Pages = [.. Pages, new() { PageId = "t9-n", Origin = Origin, Route = command.Value!, ContentScriptInstanceId = "n" }];
            _results[command.CommandId] = new CompanionAutomationResult
            {
                CommandId = command.CommandId, Status = passed ? CriticalE2EStatus.Passed : CriticalE2EStatus.Failed,
                SanitizedError = passed ? null : "Selector matched 2 elements; it must identify exactly one.",
                SelectorChecks = checks,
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

    private static ApiSignInOpener Opener(LocalHttpsProxyStatus? status, Companion companion, TransientAuthenticatedApiContextStore? attended = null) =>
        new(new StatusQuery(status), companion, NullLogger<ApiSignInOpener>.Instance, attended) { PollInterval = TimeSpan.FromMilliseconds(1) };

    private static ApiSignInOpenRequest Request(string route = "/person", string? term = "Anand", string session = Session) =>
        new(session, Profile, Fingerprint, "/api/person", route, term);

    // ── Known gaps 2026-12-14: open the first search hit when it isn't a link ──────────────────────────────────────────────────────────────

    private static ApiSignInOpenRequest ProfileRequest() => Request() with { OpenResult = "/person/" };

    private static readonly string RowButton = ApiSignInRecipes.ResultHits("/person/")[2].Value;
    private static readonly string Row = ApiSignInRecipes.ResultHits("/person/")[3].Value;

    /// <summary>M2LB's PersonTable after a search with one hit: no link; one row with a click handler and an «Åpne profil» button in it.</summary>
    private static CompanionSelectorCheck M2lbOneHit(int read, CompanionSelector s) =>
        s.Value == RowButton ? new() { MatchCount = 1, Visible = true, Enabled = true, TagName = "button", Role = "button", AccessibleName = "Ajay Barn Anand – Åpne profil" }
        : s.Value == Row ? new() { MatchCount = 1, Visible = true, Enabled = true, TagName = "tr", Role = "row" }
        : new() { MatchCount = 0 };

    private static Companion SelectorVerifying(Func<int, CompanionSelector, CompanionSelectorCheck> hits, string? clickOpens = "/person/0b1c") =>
        new() { Capabilities = [CompanionCapabilities.SelectorVerify], Hits = hits, ClickOpens = clickOpens };

    private static ApiSignInOpener HitOpener(Companion companion) =>
        new(new StatusQuery(Proxy()), companion, NullLogger<ApiSignInOpener>.Instance) { PollInterval = TimeSpan.FromMilliseconds(1), HitPollInterval = TimeSpan.FromMilliseconds(1) };

    [Fact]
    public async Task A_hit_that_is_a_table_row_with_a_button_inside_is_opened_through_that_button_and_the_profile_page_is_confirmed()
    {
        var companion = SelectorVerifying(M2lbOneHit);

        var result = await HitOpener(companion).OpenAsync(ProfileRequest(), CancellationToken.None);

        result.Done.Should().BeTrue(result.Message);
        result.Message.Should().Be("Searched for «Anand» on /person and opened the first hit in the dedicated browser.");
        result.Steps.Last().Should().Be("Opened the first hit (/person/0b1c).");
        result.HitOpened.Should().BeTrue();
        var click = companion.Sent.Single(c => c.Action == CompanionActionKind.Click);
        click.Selector!.Value.Should().Be(RowButton, "the button inside the only result row is the most specific candidate that matched");
        companion.Sent.Count(c => c.Action == CompanionActionKind.VerifySelectors).Should().Be(2, "the hit is chosen on two equal reads in a row");
        companion.Sent.First(c => c.Action == CompanionActionKind.VerifySelectors).Selectors.Should().BeEquivalentTo(ApiSignInRecipes.ResultHits("/person/"));
    }

    [Fact]
    public async Task Several_hits_are_never_guessed_and_the_tester_opens_the_first_by_hand()
    {
        var companion = SelectorVerifying((_, s) => s.Value == RowButton ? new() { MatchCount = 3, Visible = true, Enabled = true, TagName = "button" } : new() { MatchCount = 0 });

        var result = await HitOpener(companion).OpenAsync(ProfileRequest(), CancellationToken.None);

        result.Done.Should().BeTrue();
        result.Message.Should().Be("Searched for «Anand» on /person, but 3 hits were shown and BirkNext does not guess which one; open the hit for «Anand» by hand in that tab.");
        result.Steps.Last().Should().Be("Did not open a hit: 3 hits were shown and BirkNext does not guess which one.");
        result.HitOpened.Should().BeFalse("the progress line must not say the hit was opened");
        companion.Sent.Should().NotContain(c => c.Action == CompanionActionKind.Click);
    }

    [Fact]
    public async Task A_click_that_opens_no_profile_page_is_not_reported_as_opened()
    {
        var companion = SelectorVerifying(M2lbOneHit, clickOpens: null);
        var opener = new ApiSignInOpener(new StatusQuery(Proxy()), companion, NullLogger<ApiSignInOpener>.Instance)
        { PollInterval = TimeSpan.FromMilliseconds(1), HitPollInterval = TimeSpan.FromMilliseconds(1), HitOpenWait = TimeSpan.FromMilliseconds(20) };

        var result = await opener.OpenAsync(ProfileRequest(), CancellationToken.None);

        result.Message.Should().Be("Searched for «Anand» on /person, but the click opened no /person/… page; open the hit for «Anand» by hand in that tab.");
        result.Steps.Last().Should().Be("Clicked the only hit, but no /person/… page opened.");
    }

    [Fact]
    public async Task The_list_shown_before_the_search_is_not_clicked_while_the_hits_still_change()
    {
        // First read: the unit list (one row) is still shown; then the search shows two hits.
        var companion = SelectorVerifying((read, s) => s.Value == RowButton
            ? new() { MatchCount = read == 0 ? 1 : 2, Visible = true, Enabled = true, TagName = "button" } : new() { MatchCount = 0 });

        var result = await HitOpener(companion).OpenAsync(ProfileRequest(), CancellationToken.None);

        result.Message.Should().Contain("2 hits were shown").And.Contain("open the hit for «Anand» by hand");
        companion.Sent.Should().NotContain(c => c.Action == CompanionActionKind.Click);
    }

    [Fact]
    public void The_most_specific_candidate_that_shows_anything_decides_and_a_button_that_may_change_data_is_never_pressed()
    {
        CompanionSelectorCheck None() => new() { MatchCount = 0 };
        CompanionSelectorCheck One(string tag, string? name = null, bool visible = true, bool enabled = true) =>
            new() { Selector = new() { Value = tag }, MatchCount = 1, Visible = visible, Enabled = enabled, TagName = tag, AccessibleName = name };

        ApiSignInRecipes.ChooseHit([None(), None(), None(), None()]).Waiting.Should().BeTrue();
        ApiSignInRecipes.ChooseHit([One("a"), None(), One("button"), One("tr")]).Selector!.Value.Should().Be("a", "a link to the page wins");
        ApiSignInRecipes.ChooseHit([None(), One("span"), One("button"), One("tr")]).Selector!.Value.Should().Be("span", "an element with the link role is next");
        ApiSignInRecipes.ChooseHit([None(), None(), None(), One("tr")]).Selector!.Value.Should().Be("tr", "the row itself is the last resort");
        ApiSignInRecipes.ChooseHit([None(), None(), One("button", "Slett barn"), One("tr")]).Why.Should().Be("the only button in the hit may change data");
        ApiSignInRecipes.ChooseHit([None(), None(), One("button", enabled: false), One("tr")]).Why.Should().Be("the hit is not visible or not enabled");
    }

    [Fact]
    public async Task A_companion_without_selector_checks_still_follows_only_a_link()
    {
        var companion = new Companion { Finds = s => s.Value.Contains("Søk etter", StringComparison.Ordinal) || s.Value.StartsWith("a[href^=", StringComparison.Ordinal) };

        var result = await Opener(Proxy(), companion).OpenAsync(ProfileRequest(), CancellationToken.None);

        result.Message.Should().Be("Searched for «Anand» on /person and opened the first hit in the dedicated browser.");
        companion.Sent.Single(c => c.Action == CompanionActionKind.Click).Selector!.Value.Should().Be("a[href^=\"/person/\"]");
        companion.Sent.Should().NotContain(c => c.Action == CompanionActionKind.VerifySelectors);
    }

    [Fact]
    public async Task Opens_the_page_in_the_signed_in_tab_waits_for_the_search_box_and_types_the_term()
    {
        var companion = new Companion();
        var result = await Opener(Proxy(), companion).OpenAsync(Request(), CancellationToken.None);

        result.Done.Should().BeTrue(result.Message);
        result.Message.Should().Be("Opened /person and searched for «Anand» in the dedicated browser.");
        result.Steps.Should().Equal("Opened /person in the dedicated browser (the only tab of the application).", "Searched for «Anand».");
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
        { "no page of the application, and a companion that cannot open a tab", () => new Companion { Pages = [] }, Proxy(), Request(), "No page of https://app.example.test is open" },
        { "two tabs that cannot be told apart, and a companion that cannot open a tab",
            () => new Companion { Pages = [new() { PageId = "t1-a", Origin = Origin, Route = "/" }, new() { PageId = "t2-a", Origin = Origin, Route = "/x" }] },
            Proxy(), Request(), "cannot tell which one you signed in with" },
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

    // ── 2026-12-13 (audit G3, user: «fix»): several tabs of the application ─────────────────────────────────────────────────────────────────

    private const string Host = "app.example.test";

    private static BrowserCompanionLivePage Tab(string tab, string route = "/", string origin = Origin, List<string>? areas = null, long activatedAt = 0, int registered = 0) =>
        new() { PageId = $"{tab}-a", Origin = origin, Route = route, ContentScriptInstanceId = "a", ApiAreas = areas ?? [], ActivatedAt = activatedAt,
            RegisteredAt = new DateTimeOffset(2026, 12, 13, 9, 0, registered, TimeSpan.Zero) };

    /// <summary>The proxy holds the dedicated browser's sign-in for Autorisasjon (the start page's call), as after the tester signed in.</summary>
    private static TransientAuthenticatedApiContextStore SignedInToAutorisasjon()
    {
        var store = new TransientAuthenticatedApiContextStore();
        var jwt = "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("""{"oid":"a","aud":"api://autorisasjon","exp":4102444800}""")).TrimEnd('=') + ".sig";
        ((ITransientCredentialSink)store).Store(Profile, Fingerprint, Host, ApprovedHostSet.Create(Origin + "/", null), jwt, DateTimeOffset.UtcNow.AddMinutes(30), "JWT",
            "hash", observedPath: "/api/autorisasjon/v1/me");
        return store;
    }

    [Fact]
    public async Task With_two_tabs_open_the_tab_whose_calls_carried_the_sign_in_is_used_even_when_another_was_used_later()
    {
        var companion = new Companion
        {
            Pages = [Tab("t1", areas: [$"{Host}/api/autorisasjon"], activatedAt: 1000), Tab("t2", "/start", activatedAt: 5000)],
        };

        var result = await Opener(Proxy(), companion, SignedInToAutorisasjon()).OpenAsync(Request(), CancellationToken.None);

        result.Done.Should().BeTrue(result.Message);
        result.Steps[0].Should().Be("Opened /person in the dedicated browser (the tab you signed in with).");
        companion.Sent.Select(c => c.Action).Should().Equal(CompanionActionKind.Navigate, CompanionActionKind.WaitForVisible, CompanionActionKind.Fill);
        companion.Sent[0].PageId.Should().Be("t1-a", "tab 1 called Autorisasjon with the sign-in; tab 2 never did");
        companion.Sent.Skip(1).Should().OnlyContain(c => c.PageId == "t1-b", "the search is typed in the same tab after it loaded /person");
        companion.Pages.Single(p => p.TabKey == "t2").PageId.Should().Be("t2-a", "the other tab is not touched");
    }

    [Fact]
    public async Task With_two_tabs_and_no_sign_in_shown_the_tab_used_last_is_used()
    {
        var companion = new Companion { Pages = [Tab("t1", activatedAt: 1000), Tab("t2", "/start", activatedAt: 5000)] };

        var result = await Opener(Proxy(), companion).OpenAsync(Request(), CancellationToken.None);

        result.Done.Should().BeTrue(result.Message);
        companion.Sent[0].PageId.Should().Be("t2-a");
        result.Steps[0].Should().Be("Opened /person in the dedicated browser (the tab of the application you used last).");
    }

    [Fact]
    public async Task When_no_tab_can_be_told_apart_the_page_opens_in_a_new_tab_and_no_open_tab_is_touched()
    {
        var companion = new Companion { Capabilities = [CompanionCapabilities.OpenTab], Pages = [Tab("t1"), Tab("t2", "/start")] };

        var result = await Opener(Proxy(), companion).OpenAsync(Request(), CancellationToken.None);

        result.Done.Should().BeTrue(result.Message);
        result.Message.Should().Be("Opened /person and searched for «Anand» in a new tab of the dedicated browser.");
        result.Steps[0].Should().StartWith("Opened /person in a new tab of the dedicated browser (2 tabs of the application were open and none showed which one you signed in with)");
        companion.Sent.Select(c => c.Action).Should().Equal(CompanionActionKind.OpenTab, CompanionActionKind.WaitForVisible, CompanionActionKind.Fill);
        companion.Sent[0].Should().Match<CompanionAutomationCommand>(c => c.PageId == null && c.Value == "/person" && c.TargetOrigin == Origin);
        companion.Sent.Skip(1).Should().OnlyContain(c => c.PageId == "t9-n", "the search goes to the new tab");
        companion.Sent.Should().NotContain(c => c.Action == CompanionActionKind.Navigate, "no open tab is navigated");
    }

    [Fact]
    public async Task With_no_page_of_the_application_open_the_page_opens_in_a_new_tab()
    {
        var companion = new Companion { Capabilities = [CompanionCapabilities.OpenTab], Pages = [] };
        var result = await Opener(Proxy(), companion).OpenAsync(Request(), CancellationToken.None);
        result.Done.Should().BeTrue(result.Message);
        companion.Sent[0].Action.Should().Be(CompanionActionKind.OpenTab);
        result.Steps[0].Should().Be("Opened /person in a new tab of the dedicated browser (no page of the application was open).");
    }

    [Fact]
    public async Task A_tab_of_another_origin_is_never_used_however_it_looks()
    {
        var companion = new Companion
        {
            Pages = [Tab("t7", "/person", origin: "https://other.example.test", areas: [$"{Host}/api/autorisasjon"], activatedAt: 9000), Tab("t1", activatedAt: 1000)],
        };

        var result = await Opener(Proxy(), companion, SignedInToAutorisasjon()).OpenAsync(Request(), CancellationToken.None);

        result.Done.Should().BeTrue(result.Message);
        companion.Sent.Should().OnlyContain(c => c.PageId!.StartsWith("t1-", StringComparison.Ordinal) && c.TargetOrigin == Origin);
    }

    [Fact]
    public async Task Sign_in_to_all_remaining_keeps_using_the_tab_of_the_previous_sign_in()
    {
        var companion = new Companion { Pages = [Tab("t1", activatedAt: 5000), Tab("t2", "/start", activatedAt: 1000)] };
        var opener = Opener(Proxy(), companion);

        (await opener.OpenAsync(Request(), CancellationToken.None)).Done.Should().BeTrue();
        // The tester switches to tab 2 in between; the next API still goes to the tab BirkNext used.
        companion.Pages = [.. companion.Pages.Select(p => p.TabKey == "t2" ? p with { ActivatedAt = 9000 } : p)];
        companion.Sent.Clear();
        var second = await opener.OpenAsync(Request("/", null) with { Api = "/api/autorisasjon" }, CancellationToken.None);

        second.Done.Should().BeTrue(second.Message);
        companion.Sent.Single().PageId.Should().StartWith("t1-");
        second.Steps[0].Should().Be("Opened / in the dedicated browser (the tab used for the previous sign-in).");
    }

    [Fact]
    public void The_tab_choice_in_order()
    {
        var signedIn = new HashSet<string>([$"{Host}/api/autorisasjon"], StringComparer.OrdinalIgnoreCase);
        ApiSignInOpener.ChooseTab([], signedIn, null).Page.Should().BeNull("nothing open: a new tab");
        ApiSignInOpener.ChooseTab([Tab("t1")], signedIn, null).Page!.TabKey.Should().Be("t1", "one tab: that one");
        ApiSignInOpener.ChooseTab([Tab("t1"), Tab("t2")], signedIn, null).Page.Should().BeNull("two tabs, nothing tells them apart: a new tab, never a guess");
        ApiSignInOpener.ChooseTab([Tab("t1", activatedAt: 7), Tab("t2", activatedAt: 7)], signedIn, null).Page.Should().BeNull("a tie is not an answer");
        ApiSignInOpener.ChooseTab([Tab("t1"), Tab("t2")], signedIn, "t2").Page!.TabKey.Should().Be("t2", "the previous sign-in's tab");
        ApiSignInOpener.ChooseTab([Tab("t1", areas: [$"{Host}/api/autorisasjon"]), Tab("t2")], signedIn, "t2").Page!.TabKey.Should().Be("t1",
            "a tab that carried the sign-in beats a remembered one that did not");
        ApiSignInOpener.ChooseTab([Tab("t1", areas: [$"{Host}/api/other"]), Tab("t2")], signedIn, null).Page.Should().BeNull("a 2xx on an API without a sign-in shows nothing");
        ApiSignInOpener.ChooseTab([Tab("t1", areas: [$"{Host}/api/autorisasjon"], registered: 5), Tab("t2", areas: [$"{Host}/api/autorisasjon"], registered: 1)], signedIn, null)
            .Page!.TabKey.Should().Be("t2", "both carry it and none was used later: the one open longest");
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
