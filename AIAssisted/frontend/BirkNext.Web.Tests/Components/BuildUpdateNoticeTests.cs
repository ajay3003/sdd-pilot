using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// «BirkNext was updated — reload»: the build this tab booted with against the one the server serves now (js/buildIdentity.js). The same build says
/// nothing; another build is announced once (dismissing it keeps it quiet until yet another build); Reload loads the page again, nothing reloads by itself.
/// </summary>
public sealed class BuildUpdateNoticeTests : BunitContext
{
    private readonly JSRuntimeInvocationHandler<BuildIdentityCheck?> _check;

    public BuildUpdateNoticeTests()
    {
        JSInterop.SetupVoid("birknextBuild.watch", _ => true).SetVoidResult();
        JSInterop.SetupVoid("birknextBuild.unwatch").SetVoidResult();
        _check = JSInterop.Setup<BuildIdentityCheck?>("birknextBuild.check");
    }

    private IRenderedComponent<BuildUpdateNotice> RenderNotice(string running, string served)
    {
        _check.SetResult(new BuildIdentityCheck(running, served));
        return Render<BuildUpdateNotice>(p => p.Add(n => n.Interval, TimeSpan.FromHours(1))); // checks are driven by the test, not the timer
    }

    private static void CheckNow(IRenderedComponent<BuildUpdateNotice> cut) => cut.InvokeAsync(() => cut.Instance.CheckNowAsync()).GetAwaiter().GetResult();

    [Fact]
    public void The_same_build_shows_nothing()
    {
        var cut = RenderNotice("sha256-A", "sha256-A");
        cut.WaitForAssertion(() => _check.Invocations.Should().NotBeEmpty("the first check runs as soon as the page is shown"));
        CheckNow(cut);
        cut.FindAll("[data-testid=build-update-notice]").Should().BeEmpty();
    }

    [Fact]
    public void A_new_build_is_announced_once_with_Reload_and_a_tooltip()
    {
        var cut = RenderNotice("sha256-A", "sha256-B");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=build-update-notice]").Should().ContainSingle());
        var notice = cut.Find("[data-testid=build-update-notice]");
        notice.GetAttribute("data-build").Should().Be("sha256-B");
        notice.GetAttribute("role").Should().Be("status", "announced politely, never interrupting");
        notice.TextContent.Should().Contain("BirkNext was updated").And.Contain("Reload to use the new version");
        cut.Find("[data-testid=build-update-reload]").TextContent.Trim().Should().Be("Reload");
        cut.Find(".ui-tooltip-bubble").TextContent.Should().Contain("Anything not saved on this page is lost");

        CheckNow(cut);
        cut.FindAll("[data-testid=build-update-notice]").Should().ContainSingle("checking again never stacks a second notice");
    }

    [Fact]
    public void Dismissed_stays_quiet_for_that_build_and_a_newer_build_is_announced_again()
    {
        var cut = RenderNotice("sha256-A", "sha256-B");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=build-update-notice]").Should().ContainSingle());

        cut.Find("[data-testid=ui-toast-dismiss]").Click();
        cut.FindAll("[data-testid=build-update-notice]").Should().BeEmpty();
        CheckNow(cut);
        cut.FindAll("[data-testid=build-update-notice]").Should().BeEmpty("once per build: the same new build is not announced again");

        _check.SetResult(new BuildIdentityCheck("sha256-A", "sha256-C"));
        CheckNow(cut);
        cut.Find("[data-testid=build-update-notice]").GetAttribute("data-build").Should().Be("sha256-C");
    }

    [Fact]
    public void Reload_loads_the_page_again_and_nothing_reloads_by_itself()
    {
        var navigation = (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
        var cut = RenderNotice("sha256-A", "sha256-B");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=build-update-notice]").Should().ContainSingle());
        navigation.History.Should().BeEmpty("the notice only offers the reload");

        cut.Find("[data-testid=build-update-reload]").Click();
        navigation.History.Should().ContainSingle().Which.Options.ForceLoad.Should().BeTrue();
    }

    [Theory]
    [InlineData(null, "sha256-B")]
    [InlineData("sha256-A", null)]
    [InlineData("", "")]
    public void An_unreadable_build_is_no_news(string? running, string? served)
    {
        var detector = new BuildChangeDetector();
        detector.Observe(running, served).Should().BeFalse();
        detector.Notice.Should().BeNull();
    }

    [Fact]
    public void Back_on_the_running_build_clears_the_notice()
    {
        var detector = new BuildChangeDetector();
        detector.Observe("A", "B").Should().BeTrue();
        detector.Observe("A", "A").Should().BeTrue();
        detector.Notice.Should().BeNull();
        detector.Observe("A", "B").Should().BeFalse("B was announced already");
    }
}
