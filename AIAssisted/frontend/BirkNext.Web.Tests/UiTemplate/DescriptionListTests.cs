using BirkNext.Ui;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>2026-12-14 (Content Integrity overhaul): the kit's DescriptionList — terms and values as a &lt;dl&gt;, one entry per term with a
/// data-term test id, Mono values for hashes and ids, the value's tooltip, Dense for technical details, and nothing at all when empty.</summary>
[Trait("Category", "UiTemplate")]
public sealed class DescriptionListTests : BunitContext
{
    private static readonly IReadOnlyList<DescriptionList.Entry> Entries =
    [
        new("Path", "specs/001/tasks.md", Mono: true),
        new("SHA-256", new string('A', 64), Mono: true, Tooltip: "The hash of the stored bytes"),
        new("Lines", "418 in the ZIP · 418 imported"),
    ];

    [Fact]
    public void Each_entry_is_a_term_and_its_value()
    {
        var cut = Render<DescriptionList>(p => p.Add(x => x.Entries, Entries));

        cut.Find("dl").ClassList.Should().Contain("ui-description-list");
        var rows = cut.FindAll(".ui-description-list-entry");
        rows.Select(r => r.GetAttribute("data-term")).Should().Equal("Path", "SHA-256", "Lines");
        rows.Select(r => r.QuerySelector("dt")!.TextContent).Should().Equal("Path", "SHA-256", "Lines");
        rows[2].QuerySelector("dd")!.TextContent.Should().Be("418 in the ZIP · 418 imported");
    }

    [Fact]
    public void Mono_values_are_monospace_and_the_tooltip_is_the_values_hover_text()
    {
        var cut = Render<DescriptionList>(p => p.Add(x => x.Entries, Entries));
        var values = cut.FindAll("dd");

        values[0].ClassList.Should().Contain("ui-description-list-mono");
        values[2].ClassList.Should().NotContain("ui-description-list-mono");
        values[1].GetAttribute("title").Should().Be("The hash of the stored bytes");
        values[0].HasAttribute("title").Should().BeFalse();
    }

    [Fact]
    public void Dense_adds_its_class_and_extra_attributes_reach_the_list()
    {
        var cut = Render<DescriptionList>(p => p.Add(x => x.Entries, Entries).Add(x => x.Dense, true).Add(x => x.Class, "x")
            .AddUnmatched("data-testid", "tech"));

        var list = cut.Find("dl");
        list.ClassList.Should().Contain("ui-description-list-dense").And.Contain("x");
        list.GetAttribute("data-testid").Should().Be("tech");
    }

    [Fact]
    public void An_empty_list_renders_nothing()
    {
        var cut = Render<DescriptionList>(p => p.Add(x => x.Entries, []));

        cut.Markup.Trim().Should().BeEmpty();
    }

    /// <summary>2026-12-15: a monospace key breaks only after a dot (never «…barnRegistreringI / d»), and its meaning is a quiet note.</summary>
    [Fact]
    public void A_monospace_key_breaks_only_after_a_dot_and_keeps_its_note()
    {
        var cut = Render<DescriptionList>(p => p
            .Add(x => x.Entries, [new DescriptionList.Entry("integration.child.barnRegistreringId", "testbruker01@bufdir.no", TermNote: "Barnets id", TermMono: true)])
            .Add(x => x.WideTerms, true));

        var term = cut.Find("dt .ui-description-list-term-text");
        term.TextContent.Should().Be("integration.child.barnRegistreringId");
        term.QuerySelectorAll("wbr").Should().HaveCount(2, "one break opportunity after each dot, none inside a name");
        term.InnerHtml.Should().StartWith("integration.<wbr>child.<wbr>barnRegistreringId");
        cut.Find("dt .ui-description-list-note").TextContent.Should().Be("Barnets id");
        cut.Find("dd").ClassList.Should().NotContain("ui-description-list-mono", "an e-mail is plain text that wraps between words");
    }
}
