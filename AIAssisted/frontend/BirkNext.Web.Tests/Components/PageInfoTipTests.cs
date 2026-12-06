using BirkNext.Web.Components;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace BirkNext.Web.Tests.Components;

/// <summary>The "About this page" info icon: a native button with an accessible name and aria-expanded; click (or tap, Enter, Space) pins the
/// panel, hover and keyboard focus show it, Escape closes it and returns focus to the button; never hover-only.</summary>
public sealed class PageInfoTipTests : BunitContext
{
    public PageInfoTipTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<PageInfoTip> Tip(string? topic = "contract-testing") => Render<PageInfoTip>(p => p
        .Add(x => x.Label, "About Contract Testing").Add(x => x.TestId, "ct-info").Add(x => x.PanelTestId, "ct-info-panel").Add(x => x.GuideTopic, topic)
        .AddChildContent("Contract Testing starts from the API contract."));

    [Fact]
    public void The_button_has_an_accessible_name_and_starts_collapsed()
    {
        var cut = Tip();
        var button = cut.Find("[data-testid=ct-info]");
        button.TagName.Should().Be("BUTTON");
        button.GetAttribute("type").Should().Be("button");
        button.GetAttribute("aria-label").Should().Be("About Contract Testing");
        button.GetAttribute("aria-expanded").Should().Be("false");
        button.QuerySelector("[aria-hidden=true]").Should().NotBeNull("the visible glyph is decorative");
        cut.FindAll("[data-testid=ct-info-panel]").Should().BeEmpty();
    }

    [Fact]
    public void Click_opens_and_pins_the_panel_with_its_text_and_guide_link_and_a_second_click_closes_it()
    {
        var cut = Tip();
        cut.Find("[data-testid=ct-info]").Click();
        var panel = cut.Find("[data-testid=ct-info-panel]");
        panel.TextContent.Should().Contain("Contract Testing starts from the API contract.");
        panel.GetAttribute("aria-label").Should().Be("About Contract Testing");
        cut.Find("[data-testid=ct-info]").GetAttribute("aria-controls").Should().Be(panel.Id);
        cut.Find("[data-testid=ct-info-guide]").GetAttribute("href").Should().Be("/user-guide#contract-testing");
        cut.Find("[data-testid=ct-info-guide]").TextContent.Should().Be("More in the User Guide");

        cut.Find("[data-testid=ct-info]").Blur();
        cut.Find(".pit").TriggerEvent("onmouseleave", new MouseEventArgs());
        cut.FindAll("[data-testid=ct-info-panel]").Should().ContainSingle("a pinned panel survives blur and pointer leave (touch, moving to the link)");
        cut.Find("[data-testid=ct-info]").Click();
        cut.FindAll("[data-testid=ct-info-panel]").Should().BeEmpty();
    }

    [Fact]
    public void Keyboard_focus_and_hover_show_the_panel_and_leaving_hides_it_unless_pinned()
    {
        var cut = Tip();
        cut.Find("[data-testid=ct-info]").Focus();
        cut.Find("[data-testid=ct-info]").GetAttribute("aria-expanded").Should().Be("true");
        cut.Find("[data-testid=ct-info]").Blur();
        cut.FindAll("[data-testid=ct-info-panel]").Should().BeEmpty();

        cut.Find(".pit").TriggerEvent("onmouseenter", new MouseEventArgs());
        cut.FindAll("[data-testid=ct-info-panel]").Should().ContainSingle();
        cut.Find(".pit").TriggerEvent("onmouseleave", new MouseEventArgs());
        cut.FindAll("[data-testid=ct-info-panel]").Should().BeEmpty();

        cut.Find("[data-testid=ct-info]").Focus();
        cut.Find("[data-testid=ct-info]").Click(); // Enter or Space on a focused native button is a click
        cut.Find("[data-testid=ct-info]").Blur();
        cut.FindAll("[data-testid=ct-info-panel]").Should().ContainSingle("Enter/Space after focus pins it, so Tab can reach the guide link");
    }

    [Fact]
    public void Escape_closes_and_returns_focus_to_the_button()
    {
        var cut = Tip();
        cut.Find("[data-testid=ct-info]").Click();
        cut.Find("[data-testid=ct-info-guide]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.FindAll("[data-testid=ct-info-panel]").Should().BeEmpty();
        cut.Find("[data-testid=ct-info]").GetAttribute("aria-expanded").Should().Be("false");
        JSInterop.VerifyFocusAsyncInvoke().Arguments[0].Should().BeOfType<ElementReference>();
    }

    [Fact]
    public void Other_keys_do_nothing_and_no_topic_means_no_guide_link()
    {
        var cut = Tip(topic: null);
        cut.Find("[data-testid=ct-info]").Click();
        cut.Find("[data-testid=ct-info]").KeyDown(new KeyboardEventArgs { Key = "a" });
        cut.FindAll("[data-testid=ct-info-panel]").Should().ContainSingle();
        cut.FindAll("[data-testid=ct-info-guide]").Should().BeEmpty();
    }
}
