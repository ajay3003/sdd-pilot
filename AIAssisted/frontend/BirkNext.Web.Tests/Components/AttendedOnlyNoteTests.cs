using BirkNext.BrowserAuthentication;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-10 (user: «We should support both Attended and Unattended»): the panes that observe the tester's own browsing stay, and say so once
/// unattended login is on — and, when empty, where unattended runs show up instead.
/// </summary>
[Collection("UnattendedLoginStateCache")]
public sealed class AttendedOnlyNoteTests : BunitContext
{
    private UnattendedLoginView? _view;

    public AttendedOnlyNoteTests()
    {
        var api = new Mock<IBrowserAuthenticationApiService>();
        api.Setup(a => a.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (_view, null));
        Services.AddSingleton(api.Object);
    }

    private IRenderedComponent<AttendedOnlyNote> Render(UnattendedLoginView? view, bool empty)
    {
        _view = view;
        UnattendedLoginStateCache.Forget();
        var cut = Render<AttendedOnlyNote>(p => p.Add(x => x.What, "Endpoint Discovery").Add(x => x.Observes, "the calls your Edge makes").Add(x => x.Empty, empty));
        UnattendedLoginStateCache.Forget();
        return cut;
    }

    [Fact]
    public void Nothing_is_shown_while_unattended_login_is_off()
    {
        Render(new UnattendedLoginView { Enabled = false, Configured = true }, empty: true).FindAll("[data-testid=attended-only-note]").Should().BeEmpty();
        Render(null, empty: true).FindAll("[data-testid=attended-only-note]").Should().BeEmpty();
    }

    [Fact]
    public void With_unattended_login_on_the_pane_is_labelled_attended_and_an_empty_pane_says_where_unattended_runs_are()
    {
        var cut = Render(new UnattendedLoginView { Enabled = true, Configured = true }, empty: true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=attended-only-note]").TextContent.Should().Contain("Attended").And.Contain("the calls your Edge makes"));
        cut.Find("[data-testid=attended-only-note-unattended]").TextContent.Should().Contain("API Quality Review").And.Contain("Contract Testing");

        var full = Render(new UnattendedLoginView { Enabled = true, Configured = true }, empty: false);
        full.WaitForAssertion(() => full.Find("[data-testid=attended-only-note]"));
        full.FindAll("[data-testid=attended-only-note-unattended]").Should().BeEmpty();
    }
}
