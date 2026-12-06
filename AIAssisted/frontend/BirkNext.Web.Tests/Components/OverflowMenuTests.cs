using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// The one shared «…» overflow menu (2026-12-06): Manual Testing's menu, now also used by Test Data. Norwegian label by default (the caller's
/// language otherwise), WAI-ARIA menu button (aria-haspopup="menu", arrow keys and Home/End move focus through pageFocus.js, Escape returns focus
/// to the button, Tab closes without pulling focus back), a click outside closes it, and one menu is open at a time.
/// </summary>
public sealed class OverflowMenuTests : BunitContext
{
    public OverflowMenuTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<OverflowMenuCoordinator>();
    }

    private static RenderFragment Items(string prefix) => b =>
    {
        foreach (var (name, i) in new[] { ("Kopier", 0), ("Arkiver", 1) })
        {
            b.OpenElement(i * 10, "button"); b.AddAttribute(i * 10 + 1, "class", "msb-menu-item"); b.AddAttribute(i * 10 + 2, "role", "menuitem");
            b.AddAttribute(i * 10 + 3, "data-testid", $"{prefix}-{i}"); b.AddContent(i * 10 + 4, name); b.CloseElement();
        }
    };

    private IReadOnlyList<string> Calls(string identifier) =>
        [.. JSInterop.Invocations.Where(i => i.Identifier == identifier).Select(i => string.Join(":", i.Arguments))];

    [Fact]
    public void The_default_label_is_Norwegian_and_a_caller_can_give_its_own()
    {
        var mt = Render<OverflowMenu>(p => p.Add(x => x.TestId, "m").Add(x => x.ChildContent, Items("a")));
        mt.Find("[data-testid=m-toggle]").GetAttribute("aria-label").Should().Be("Flere handlinger", "Manual Testing renders as before");
        mt.Find("[data-testid=m-toggle]").GetAttribute("aria-haspopup").Should().Be("menu");
        mt.Find("[role=menu]").GetAttribute("aria-label").Should().Be("Flere handlinger");

        var td = Render<OverflowMenu>(p => p.Add(x => x.TestId, "t").Add(x => x.Label, "More actions for Order A").Add(x => x.ButtonId, "btn-a")
            .Add(x => x.ToggleTestId, "t-button").Add(x => x.ChildContent, Items("b")));
        td.Find("[data-testid=t-button]").GetAttribute("aria-label").Should().Be("More actions for Order A");
        td.Find("[data-testid=t-button]").Id.Should().Be("btn-a");
        td.Find("[data-testid=t-button]").GetAttribute("aria-controls").Should().Be(td.Find("[role=menu]").Id);
    }

    [Fact]
    public void Keys_open_move_and_close_and_Escape_returns_focus_while_Tab_does_not()
    {
        var cut = Render<OverflowMenu>(p => p.Add(x => x.TestId, "m").Add(x => x.ButtonId, "btn").Add(x => x.ChildContent, Items("a")));
        var menu = cut.Find("[role=menu]").Id;

        cut.Find("[data-testid=m-toggle]").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        cut.Find("[data-testid=m-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        cut.WaitForAssertion(() => Calls("birknextMenuMove").Last().Should().Be($"{menu}:first"));
        foreach (var (key, where) in new[] { ("ArrowDown", "next"), ("ArrowUp", "previous"), ("End", "last"), ("Home", "first") })
        {
            cut.Find("[data-testid=a-0]").KeyDown(new KeyboardEventArgs { Key = key });
            Calls("birknextMenuMove").Last().Should().Be($"{menu}:{where}", key);
        }

        cut.Find("[data-testid=a-0]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeTrue();
        Calls("birknextFocusElement").Should().Equal("btn");

        cut.Find("[data-testid=m-toggle]").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        cut.WaitForAssertion(() => Calls("birknextMenuMove").Last().Should().Be($"{menu}:last"));
        cut.Find("[data-testid=a-1]").KeyDown(new KeyboardEventArgs { Key = "Tab" });
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeTrue("Tab closes the menu");
        Calls("birknextFocusElement").Should().Equal(["btn"], "Tab leaves the menu; focus is not pulled back");

        cut.Find("[data-testid=m-toggle]").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeTrue("Enter reaches the button as its native click, never as a second toggle");
    }

    [Fact]
    public void Only_one_menu_is_open_at_a_time_and_a_click_outside_closes_it()
    {
        var first = Render<OverflowMenu>(p => p.Add(x => x.TestId, "one").Add(x => x.ChildContent, Items("a")));
        var second = Render<OverflowMenu>(p => p.Add(x => x.TestId, "two").Add(x => x.ChildContent, Items("b")));

        first.Find("[data-testid=one-toggle]").Click();
        first.Find("[data-testid=one-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        second.Find("[data-testid=two-toggle]").Click();
        second.Find("[data-testid=two-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        first.WaitForAssertion(() => first.Find("[data-testid=one-toggle]").GetAttribute("aria-expanded").Should().Be("false", "opening another menu closes this one"));

        second.Find("[data-testid=two-backdrop]").Click();
        second.Find("[data-testid=two-toggle]").GetAttribute("aria-expanded").Should().Be("false");
        Calls("birknextFocusElement").Should().BeEmpty("a click outside does not move focus back");
    }
}
