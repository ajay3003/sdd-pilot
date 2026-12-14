using BirkNext.CriticalE2E;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestData;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-13 (user: «Can't we open the dedicated browser directly with /person and Anand as search criteria so that we don't have to check
/// sign-ins manually?»): the action per API is data (page + search), the search term comes from Test Data (never a name in code), the sign-ins
/// are then checked by themselves — briefly and bounded — and nothing is sent without the dedicated browser's proxy session.
/// </summary>
public sealed class ApiSignInAssistTests
{
    private const string App = "https://app.example.test";

    private static ApiSignInArea Area(string name, ApiSignInState state, string? page, params ApiSignInOperation[] ops) =>
        new(name, "/api/" + name.ToLowerInvariant(), state, null, null, page, "Advice.") { Operations = [.. ops] };

    private static TestDataDatasetRow Child(string id, string name, string birkId, string kode) =>
        new(id, [new("navn", TestDataPrimitive.String, name), new("birkId", TestDataPrimitive.BirkId, birkId), new("kode", TestDataPrimitive.Enum, kode)]);

    private static TestDataResourceView Dataset(string alias, string label, string? environment, params TestDataDatasetRow[] rows) => new()
    {
        Alias = alias, Label = label, EnvironmentId = environment, Content = new TestDataResourceContent { Kind = TestDataResourceKind.Dataset, Rows = [.. rows] },
    };

    // ── The action is data ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_recipe_is_the_page_of_the_operation_a_tester_uses_and_a_search_when_that_operation_searches()
    {
        var person = Area("Person", ApiSignInState.NotSignedIn, $"{App}/person", new ApiSignInOperation("GetBarn", $"{App}/person/1", 4), new ApiSignInOperation("SearchBarn", null, 0));
        var recipe = ApiSignInRecipes.For(person, App + "/")!;
        recipe.Should().BeEquivalentTo(new ApiSignInRecipe { Api = "/api/person", Route = "/person", Search = true, Operation = "SearchBarn" },
            "the search is what a tester does; GetBarn's page (/person/1) is not where to start");
        recipe.Describe("Anand").Should().Be("opens /person and searches for «Anand»");

        var access = Area("Autorisasjon", ApiSignInState.Refused, $"{App}/", new ApiSignInOperation("GET /api/autorisasjon/v1/me", $"{App}/", 2));
        ApiSignInRecipes.For(access, App)!.Should().Match<ApiSignInRecipe>(r => r.Route == "/" && !r.Search);
        ApiSignInRecipes.For(access, App)!.Describe("Anand").Should().Be("opens /", "no search on a page whose API is not a search");

        ApiSignInRecipes.For(person with { State = ApiSignInState.SignedIn }, App).Should().BeNull("nothing to do when signed in");
        ApiSignInRecipes.For(person with { State = ApiSignInState.NoSignInNeeded }, App).Should().BeNull();
        ApiSignInRecipes.For(Area("X", ApiSignInState.NotSignedIn, "https://other.example.test/x"), App).Should().BeNull("never a page of another origin");
        ApiSignInRecipes.For(Area("X", ApiSignInState.NotSignedIn, null), App).Should().BeNull("no page known");
        ApiSignInRecipes.For(person, null).Should().BeNull("no Target Environment address");
    }

    [Theory]
    [InlineData("/person", true)]
    [InlineData("/", true)]
    [InlineData("person", false)]
    [InlineData("//evil.example/x", false)]
    [InlineData("/x\\y", false)]
    [InlineData("/a b", false)]
    [InlineData("https://evil.example/x", false)]
    [InlineData("/javascript://x", false)]
    public void Only_a_path_on_the_application_is_a_route(string route, bool safe) => ApiSignInRecipes.SafeRoute(route).Should().Be(safe);

    [Fact]
    public void The_search_term_is_trimmed_and_bounded()
    {
        ApiSignInRecipes.SafeTerm("  Anand ").Should().Be("Anand");
        ApiSignInRecipes.SafeTerm("A").Should().BeNull("M2LB needs at least two characters");
        ApiSignInRecipes.SafeTerm(new string('x', 81)).Should().BeNull();
        ApiSignInRecipes.SafeTerm("An\u0007and").Should().BeNull();
        ApiSignInRecipes.SearchFields.Should().OnlyContain(s => s.Kind == CompanionSelectorKind.Css && !s.Value.Contains("button", StringComparison.OrdinalIgnoreCase),
            "only input fields are ever typed into");
    }

    // ── The term comes from Test Data ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_term_is_the_surname_of_the_first_ordinary_QA_test_child()
    {
        var qa = Dataset("qa-testbarn", "M2LB QA – alle testbarn", null,
            Child("k1", "M2LB K1 Kværne", "B026-0744", "Kode7"), Child("k2", "M2LB K2 Anand", "B022-0108", "Kode6"), Child("o", "M2LB Ajaybarn Anand", "B022-0059", "Ordinaert"));
        var other = Dataset("kode67-barn", "Kode 6/7 – testbarn", null, Child("a", "M2LB K2 Anand", "B022-0108", "Kode6"));
        var notChildren = Dataset("saksbehandlere", "Saksbehandlere", null, new TestDataDatasetRow("a", [new("navn", TestDataPrimitive.String, "Saksbehandler A")]));

        var term = ApiSignInSearchTerms.Choose([other, notChildren, qa], "qa-profile", "QA")!;

        term.Should().Be(new ApiSignInSearchTerm("Anand", "M2LB Ajaybarn Anand", "M2LB QA – alle testbarn", "qa-testbarn"),
            "the dataset that names the environment type, its first ordinary child (no Kode 6/7, no protected address), the surname");
    }

    [Fact]
    public void Test_children_of_this_environment_come_first_and_another_environments_are_never_used()
    {
        var shared = Dataset("shared", "QA testbarn", null, Child("a", "Ola Nordmann", "B001-0001", "Ordinaert"));
        var mine = Dataset("mine", "Mine", "qa-profile", Child("b", "Kari Hansen", "B001-0002", "Kode6"));
        var foreign = Dataset("foreign", "Theirs", "other-profile", Child("c", "Per Berg", "B001-0003", "Ordinaert"));

        ApiSignInSearchTerms.Choose([shared, foreign, mine], "qa-profile", "QA")!.Term.Should().Be("Hansen", "a child of this environment, even when not ordinary");
        ApiSignInSearchTerms.Choose([foreign], "qa-profile", "QA").Should().BeNull();
        ApiSignInSearchTerms.Choose([], "qa-profile", "QA").Should().BeNull();
        ApiSignInSearchTerms.Choose(null, "qa-profile", "QA").Should().BeNull();
    }

    // ── The automatic check ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_check_stops_when_signed_in_at_the_limit_when_stopped_or_without_a_session()
    {
        string[] person = ["/api/person"];
        IReadOnlyList<ApiSignInArea> waiting = [Area("Person", ApiSignInState.NotSignedIn, null)];
        IReadOnlyList<ApiSignInArea> done = [Area("Person", ApiSignInState.SignedIn, null)];

        ApiSignInPolling.Decide(waiting, person, TimeSpan.FromSeconds(10), false).Should().Be(ApiSignInWatch.Continue);
        ApiSignInPolling.Decide(done, person, TimeSpan.FromSeconds(10), false).Should().Be(ApiSignInWatch.SignedIn);
        ApiSignInPolling.Decide(waiting, person, ApiSignInPolling.Limit, false).Should().Be(ApiSignInWatch.TimedOut);
        ApiSignInPolling.Decide(waiting, person, TimeSpan.FromSeconds(10), true).Should().Be(ApiSignInWatch.Stopped, "the tester left");
        ApiSignInPolling.Decide(null, person, TimeSpan.FromSeconds(10), false).Should().Be(ApiSignInWatch.Stopped, "no proxy session any more");
        ApiSignInPolling.Decide([], person, TimeSpan.FromSeconds(10), false).Should().Be(ApiSignInWatch.Continue, "not listed yet = not signed in yet");
        ApiSignInPolling.Interval.Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(3));
        ApiSignInPolling.Limit.Should().Be(TimeSpan.FromSeconds(60));
    }

    private sealed class Harness
    {
        public LocalHttpsProxySessionRequest? Session = new("s1", "qa", new string('a', 64));
        public List<ApiSignInOpenRequest> Opened { get; } = [];
        public Queue<IReadOnlyList<ApiSignInArea>?> Reads { get; } = new();
        public int Checks, Delays;
        public DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        public ApiSignInOpenResult Answer = new(true, "Opened.");
        private IReadOnlyList<ApiSignInArea>? _last;

        /// <summary>Each read answers the next queued list; when the queue is empty, the last one again.</summary>
        public ApiSignInAssistant Assistant() => new(() => Session, () => App + "/",
            request => { Opened.Add(request); return Task.FromResult(Answer); },
            () => { Checks++; if (Reads.Count > 0) _last = Reads.Dequeue(); return Task.FromResult(_last); },
            () => Task.CompletedTask,
            (wait, ct) => { ct.ThrowIfCancellationRequested(); Delays++; Now += wait; return Task.CompletedTask; },
            () => Now);
    }

    private static readonly ApiSignInArea Person = Area("Person", ApiSignInState.NotSignedIn, $"{App}/person", new ApiSignInOperation("SearchBarn", null, 0));

    [Fact]
    public async Task Open_sends_the_page_and_the_Test_Data_term_then_checks_by_itself_until_signed_in()
    {
        var h = new Harness();
        h.Reads.Enqueue([Person]);
        h.Reads.Enqueue([Person with { State = ApiSignInState.SignedIn }]);
        var assistant = h.Assistant();
        await assistant.LoadTermAsync("qa", "QA", () => Task.FromResult<IReadOnlyList<TestDataResourceView>?>(
            [Dataset("qa-testbarn", "M2LB QA – alle testbarn", null, Child("o", "M2LB Ajaybarn Anand", "B022-0059", "Ordinaert"))]));
        assistant.Term.Should().Be("Anand");

        await assistant.OpenAsync([Person]);

        h.Opened.Should().ContainSingle().Which.Should().Be(new ApiSignInOpenRequest("s1", "qa", new string('a', 64), "/api/person", "/person", "Anand"));
        h.Checks.Should().Be(2, "read again every few seconds until /api/person is signed in, then stopped");
        assistant.Progress["/api/person"].Should().Be(new ApiSignInProgress(ApiSignInStepState.SignedIn, "Waiting for /api/person… signed in"));
        assistant.Watching.Should().BeFalse();
    }

    [Fact]
    public async Task The_tester_can_write_another_term_and_a_page_without_search_gets_none()
    {
        var h = new Harness();
        h.Reads.Enqueue([Person with { State = ApiSignInState.SignedIn }, Area("Autorisasjon", ApiSignInState.SignedIn, null)]);
        var assistant = h.Assistant();
        assistant.Term = " Mortensen ";
        await assistant.OpenAsync([Person, Area("Autorisasjon", ApiSignInState.NotSignedIn, $"{App}/", new ApiSignInOperation("GET /api/autorisasjon/v1/me", $"{App}/", 1))]);

        h.Opened.Select(o => (o.Route, o.SearchTerm)).Should().Equal(("/person", "Mortensen"), ("/", null));
    }

    [Fact]
    public async Task After_the_limit_the_line_says_what_to_do_by_hand()
    {
        var h = new Harness();
        h.Reads.Enqueue([Person]);
        var assistant = h.Assistant();
        await assistant.WatchAsync(["/api/person"]);

        h.Checks.Should().Be((int)(ApiSignInPolling.Limit / ApiSignInPolling.Interval), "bounded: at most one read per interval for 60 s");
        assistant.Progress["/api/person"].State.Should().Be(ApiSignInStepState.Failed);
        assistant.Progress["/api/person"].Text.Should().Contain("after 60 s").And.Contain("press Refresh status");
    }

    [Fact]
    public async Task A_failed_open_says_why_and_still_checks_so_doing_it_by_hand_is_noticed()
    {
        var h = new Harness { Answer = new(false, "The Browser Companion in the dedicated browser is not connected.") };
        h.Reads.Enqueue([Person with { State = ApiSignInState.SignedIn }]);
        var assistant = h.Assistant();
        await assistant.OpenAsync([Person]);
        h.Checks.Should().Be(1);
        assistant.Progress["/api/person"].State.Should().Be(ApiSignInStepState.SignedIn);
    }

    [Fact]
    public async Task Nothing_is_sent_or_read_without_the_dedicated_browsers_proxy_session()
    {
        var h = new Harness { Session = null };
        var assistant = h.Assistant();
        await assistant.OpenAsync([Person]);
        await assistant.WatchAsync(["/api/person"]);
        h.Opened.Should().BeEmpty();
        h.Checks.Should().Be(0);
        assistant.Progress.Should().BeEmpty();
    }

    [Fact]
    public async Task Stop_ends_the_check_when_the_tester_leaves()
    {
        var h = new Harness();
        h.Reads.Enqueue([Person]);
        ApiSignInAssistant? assistant = null;
        var reads = 0;
        assistant = new ApiSignInAssistant(() => h.Session, () => App, _ => Task.FromResult(h.Answer),
            () => { if (++reads == 3) assistant!.Stop(); return Task.FromResult<IReadOnlyList<ApiSignInArea>?>([Person]); },
            () => Task.CompletedTask, (wait, ct) => { ct.ThrowIfCancellationRequested(); h.Now += wait; return Task.CompletedTask; }, () => h.Now);

        await assistant.WatchAsync(["/api/person"]);

        reads.Should().Be(3, "the check after Stop is the last");
        assistant.Watching.Should().BeFalse();
    }
}
