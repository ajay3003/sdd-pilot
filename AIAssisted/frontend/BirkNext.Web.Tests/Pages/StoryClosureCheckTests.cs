using BirkNext.Readiness;
using BirkNext.StoryClosure;
using BirkNext.Ui;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Change Traceability › Story closure check (2026-12-14): the headline is the shared readiness engine's verdict over exactly the listed facts
/// (never greener than a row), developer claims are «Reported», groups with a problem open, writing actions ask in the kit's dialog first, the
/// comment is copied only, and Feature Visibility hides the check (a deep link says why). Synthetic data; a fake API, no Azure DevOps.
/// </summary>
public sealed class StoryClosureCheckTests : BunitContext
{
    private static readonly DateTimeOffset At = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeApi _api = new();
    private readonly FeatureVisibilityService _features = new();

    public StoryClosureCheckTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IStoryClosureApiService>(_api);
        Services.AddSingleton(_features);
        Services.AddBirkNextUi();
        var projection = new Mock<ICurrentWorkspaceProjection>();
        projection.Setup(p => p.GetAsync()).ReturnsAsync(WorkspaceSnapshots.AllRoles(project: "m2lb"));
        Services.AddSingleton(projection.Object);
    }

    private static ClosureCheck Check(string id, string group, ClosureCheckStatus status, string label, string value, string? fixAction = null) => new()
    {
        Id = id, Group = group, Label = label, Value = value, Status = status, Source = "Synthetic source", CheckedAt = At, Comment = label, FixAction = fixAction,
        FixLabel = fixAction is null ? null : fixAction == "scope-limit" ? "Scope limited to these pipelines…" : "Create the test cases…",
    };

    private static StoryClosureResult Result(params ClosureCheck[] checks) => new()
    {
        WorkItemId = 16843, Title = "Pipelines og sårbare pakker", WorkItemState = "Resolved", CheckedAt = At, AdoConnected = true, Source = "AzureDevOps",
        Checks = [.. checks],
        PullRequests = [new ClosurePullRequest { Id = "101", Status = "completed", Merged = true, Description = "- Proxy: 43/43 tests passed", Claims = [new("Proxy: 43/43 tests passed", 43, 43)] }],
        Proposals =
        [
            new ClosureTestCaseProposal { Key = "story-16843:pipeline:proxy-ci", Number = "TC01", Title = "Proxy CI kjører grønt etter merge", Steps = ["Åpne pipelinen."], Expected = "Grønn.", Basis = "Pipeline run" },
            new ClosureTestCaseProposal { Key = "story-16843:scan:proxy-ci", Number = "TC02", Title = "Sårbarhetsskanning i Proxy CI er ren", Steps = ["Åpne loggen."], Expected = "Ingen.", Basis = "Scan step" },
        ],
        AdoComment = "Lukkesjekk for brukerhistorie 16843: Pipelines og sårbare pakker\nVurdering: Klar for teknisk verifisering.",
    };

    private static StoryClosureResult Limited() => Result(
        Check("impl-files", ClosureGroups.Implementation, ClosureCheckStatus.Verified, "Changed files in the imported source", "All 2 changed file(s) are in the imported source"),
        Check("pr-101", ClosureGroups.PullRequests, ClosureCheckStatus.Verified, "Pull request 101", "Merged; approved"),
        Check("pr-101-claims", ClosureGroups.PullRequests, ClosureCheckStatus.Reported, "Reported in pull request 101", "Proxy: 43/43 tests passed"),
        Check("pipe-proxy-ci", ClosureGroups.Pipelines, ClosureCheckStatus.NotVerified, "Pipeline «Proxy CI»", "Not readable: HTTP 403"),
        Check("deps-m2lb-common-others", ClosureGroups.Dependencies, ClosureCheckStatus.Limited, "Other modules on other versions",
            "PersonService and MeldingsutvekslerReceiver still use M2LB.Common 6.3.0/6.2.0: check separately", "scope-limit"));

    private IRenderedComponent<StoryClosureCheck> Open(StoryClosureResult result)
    {
        _api.Next = result;
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("implementation-traceability/story-closure?workItem=16843");
        return Render<StoryClosureCheck>();
    }

    [Fact]
    public void The_headline_is_computed_from_the_facts_and_names_the_open_points()
    {
        var cut = Open(Limited());

        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-headline]").TextContent.Should().StartWith("Ready with limits: 2 open points"));
        cut.Find("[data-testid=scc-result]").GetAttribute("data-verdict").Should().Be(nameof(ReadinessState.ReadyWithLimits));
        cut.Find("[data-testid=scc-count-not-verified]").TextContent.Should().Contain("1 not verified");
        cut.Find("[data-testid=scc-count-reported]").TextContent.Should().Contain("1 reported");
        _api.Requests.Single().WorkItemId.Should().Be(16843);
        _api.Requests.Single().ProjectKey.Should().Be("m2lb");
    }

    [Fact]
    public void A_failing_fact_makes_the_headline_Not_ready_even_when_everything_else_is_verified()
    {
        var cut = Open(Result(
            Check("impl-files", ClosureGroups.Implementation, ClosureCheckStatus.Verified, "Changed files", "All"),
            Check("pipe-proxy-ci", ClosureGroups.Pipelines, ClosureCheckStatus.Failed, "Pipeline «Proxy CI»", "Failed 2026-12-10 09:40")));

        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-headline]").TextContent.Should().StartWith("Not ready: 1 failing fact"));
        cut.Find("[data-testid=scc-headline]").TextContent.Should().Contain("Pipeline «Proxy CI»");
    }

    [Fact]
    public void Developer_claims_are_Reported_and_groups_with_problems_are_open()
    {
        var cut = Open(Limited());
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-group]").Should().HaveCount(4));

        var claim = cut.Find("[data-check=pr-101-claims]");
        claim.GetAttribute("data-closure-status").Should().Be("Reported");
        claim.TextContent.Should().Contain("Reported").And.NotContain("Verified");
        cut.Find("[data-testid=scc-pr-description]").HasAttribute("open").Should().BeFalse("the description is collapsed");
        cut.Find("[data-testid=scc-pr-claims]").TextContent.Should().Contain("43/43");

        Group(cut, ClosureGroups.Pipelines).HasAttribute("open").Should().BeTrue("a group with a problem opens");
        Group(cut, ClosureGroups.Dependencies).HasAttribute("open").Should().BeTrue();
        Group(cut, ClosureGroups.Implementation).HasAttribute("open").Should().BeFalse("an all-verified group stays closed");
        cut.Find("[data-check=pipe-proxy-ci]").TextContent.Should().Contain("Source: Synthetic source.").And.Contain("Checked 2026-12-14");
    }

    private static AngleSharp.Dom.IElement Group(IRenderedComponent<StoryClosureCheck> cut, string group) =>
        cut.FindAll("[data-testid=scc-group]").Single(g => g.GetAttribute("data-group") == group);

    [Fact]
    public void Creating_the_cases_asks_first_in_the_kit_dialog_and_only_sends_cases_not_yet_created()
    {
        var result = Limited();
        result = result with { Proposals = [result.Proposals[0] with { AlreadyCreated = true }, result.Proposals[1]] };
        var cut = Open(result);
        var host = Render<ConfirmHost>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-create-cases]").HasAttribute("disabled").Should().BeFalse());

        cut.Find("[data-testid=scc-create-cases]").Click();
        host.WaitForAssertion(() => host.Find("[data-testid=ui-confirm-message]").TextContent.Should().Contain("Lukkesjekk US 16843").And.Contain("TC02").And.NotContain("TC01"));
        _api.Created.Should().BeEmpty("nothing is created before the answer");
        host.Find("[data-testid=ui-confirm-ok]").Click();

        cut.WaitForAssertion(() => _api.Created.Should().ContainSingle().Which.Proposals.Select(p => p.Key).Should().Equal("story-16843:scan:proxy-ci"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=scc-case][data-created=true]").Should().HaveCount(2));
        cut.Find("[data-testid=scc-create-cases]").HasAttribute("disabled").Should().BeTrue("every case now exists");
        cut.Find("[data-testid=scc-create-why]").TextContent.Should().Contain("already exists");
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "confirm");
    }

    [Fact]
    public void Limiting_the_scope_asks_first_and_cancel_changes_nothing()
    {
        var cut = Open(Limited());
        var host = Render<ConfirmHost>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-scope-limit]"));

        cut.Find("[data-testid=scc-scope-limit]").Click();
        host.WaitForAssertion(() => host.Find("[data-testid=ui-confirm-message]").TextContent.Should().Contain("outside this story"));
        host.Find("[data-testid=ui-confirm-cancel]").Click();
        _api.Scopes.Should().BeEmpty();

        cut.Find("[data-testid=scc-scope-limit]").Click();
        host.WaitForAssertion(() => host.Find("[data-testid=ui-confirm-ok]"));
        host.Find("[data-testid=ui-confirm-ok]").Click();
        cut.WaitForAssertion(() => _api.Scopes.Should().Equal((16843, true)));
        _api.Requests.Should().HaveCount(2, "the story is checked again after the change");
    }

    [Fact]
    public void The_comment_is_copied_only_and_never_posted()
    {
        var cut = Open(Limited());
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-comment-text]").TextContent.Should().StartWith("Lukkesjekk for brukerhistorie 16843"));

        cut.Find("[data-testid=scc-comment-copy]").Click();

        JSInterop.Invocations.Should().Contain(i => i.Identifier == "navigator.clipboard.writeText" && (string)i.Arguments[0]! == Limited().AdoComment);
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc-comment-status]").GetAttribute("data-copied").Should().Be("true"));
        _api.Created.Should().BeEmpty();
        _api.Scopes.Should().BeEmpty();
    }

    [Fact]
    public void Without_a_work_item_the_check_button_says_why_it_is_disabled()
    {
        var cut = Render<StoryClosureCheck>();

        cut.Find("[data-testid=scc-check]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=scc-check-why]").TextContent.Should().Contain("Enter the user story's work item id");
        cut.FindAll("[data-testid=scc-result]").Should().BeEmpty();
        _api.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Switched_off_in_Feature_Visibility_the_page_shows_nothing_but_why_and_where()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { StoryClosureCheck = false, ImplementationTraceability = true });
        var cut = Open(Limited());

        cut.Find("[data-testid=scc-hidden]").TextContent.Should().Contain("Story closure check is turned off").And.Contain("Feature Visibility");
        cut.Find("[data-testid=scc-hidden-settings]").GetAttribute("href").Should().Be("admin/system-settings?section=feature-visibility");
        cut.FindAll("[data-testid=scc-setup]").Should().BeEmpty();
        cut.FindAll("[data-testid=ct-view-closure]").Should().BeEmpty("no tab for a view that is switched off");
        _api.Requests.Should().BeEmpty("a hidden check reads nothing");
    }

    [Fact]
    public void Both_views_on_show_the_two_Change_Traceability_tabs()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { StoryClosureCheck = true, ImplementationTraceability = true });
        var cut = Render<StoryClosureCheck>();

        cut.Markup.Should().Contain("Work items and changes").And.Contain("Story closure check");
        cut.FindAll("a[href='implementation-traceability']").Should().NotBeEmpty();
    }

    [Fact]
    public void The_page_uses_kit_components_only()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "frontend", "BirkNext.Web", "Pages", "StoryClosureCheck.razor"));

        source.Should().NotContain("<button").And.NotContain("<table").And.NotContain("<input").And.NotContain("<details").And.NotContain("@ontoggle");
        source.Should().NotContainAny("JS.InvokeAsync<bool>(\"confirm\"", "alert(", "prompt(");
        source.Should().Contain("<StatusSummary").And.Contain("<CheckRow").And.Contain("<Details").And.Contain("<CopyText").And.Contain("ConfirmAsync");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "frontend", "BirkNext.Web"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("AIAssisted root not found");
    }

    private sealed class FakeApi : IStoryClosureApiService
    {
        public StoryClosureResult? Next { get; set; }
        public List<StoryClosureRequest> Requests { get; } = [];
        public List<(int, bool)> Scopes { get; } = [];
        public List<StoryClosureCreateCasesRequest> Created { get; } = [];

        public Task<(StoryClosureResult? Result, string? Error)> CheckAsync(StoryClosureRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult<(StoryClosureResult?, string?)>((Next, Next is null ? "No result" : null));
        }

        public Task<string?> SetScopeAsync(int workItemId, bool limited, CancellationToken ct = default)
        {
            Scopes.Add((workItemId, limited));
            return Task.FromResult<string?>(null);
        }

        public Task<(StoryClosureCreateCasesResult? Result, string? Error)> CreateCasesAsync(StoryClosureCreateCasesRequest request, CancellationToken ct = default)
        {
            Created.Add(request);
            var keys = request.Proposals.Select(p => p.Key).ToList();
            return Task.FromResult<(StoryClosureCreateCasesResult?, string?)>((new StoryClosureCreateCasesResult(keys.Count, 0, "plan-1", "Lukkesjekk US 16843", $"{keys.Count} created.", keys), null));
        }
    }
}
