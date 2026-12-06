using BirkNext.Web.Components;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-06 (user: «recommend a shared SpecificationCombobox … fix»): one specification combobox for the testing pages' scope picker and the
/// explorers — the same words everywhere in the page's language, a native select (so the browser's own combobox, keyboard and type-ahead), and a
/// search box that narrows a long list without ever dropping the specification in use.
/// </summary>
public sealed class SpecificationComboboxTests : BunitContext
{
    private static readonly IReadOnlyList<SpecificationCombobox.Choice> Few =
        [new("001-adapter", "BiRK Hendelsesadapter (001-adapter)"), new("004-translate", "Translate HendelseAdapter (004-translate)")];

    private static IReadOnlyList<SpecificationCombobox.Choice> Many(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new SpecificationCombobox.Choice($"{i:000}-spec", $"Spesifikasjon {i:000}"))];

    private static IEnumerable<string> Texts(IRenderedComponent<SpecificationCombobox> cut) => cut.FindAll("option").Select(o => o.TextContent);

    [Fact]
    public void Norwegian_reads_as_the_testing_pages()
    {
        var cut = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Few).Add(x => x.Language, "nb").Add(x => x.AllowAll, true).Add(x => x.TestId, "ssp-feature"));
        Texts(cut).Should().Equal("Alle spesifikasjoner", "BiRK Hendelsesadapter (001-adapter)", "Translate HendelseAdapter (004-translate)");
        cut.Find("[data-testid=ssp-feature]").GetAttribute("aria-label").Should().Be("Spesifikasjon");
        cut.Markup.Should().NotContain("plan", "Manual Testing never says a bare «plan»");

        var docs = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Few).Add(x => x.Language, "nb").Add(x => x.AllowAll, true).Add(x => x.Kind, SpecificationCombobox.Kinds.Document));
        docs.FindAll("option")[0].TextContent.Should().Be("Alle dokumenter");
        docs.Find("select").GetAttribute("aria-label").Should().Be("Dokument");
    }

    [Fact]
    public void English_reads_as_the_explorers()
    {
        var cut = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Few).Add(x => x.AllowAll, true).Add(x => x.ChooseFirst, true).Add(x => x.ChooseTestId, "choose"));
        Texts(cut).Should().Equal("Choose a specification", "All specifications", "BiRK Hendelsesadapter (001-adapter)", "Translate HendelseAdapter (004-translate)");
        cut.Find("select").GetAttribute("aria-label").Should().Be("Specification");
        cut.Find("[data-testid=choose]").GetAttribute("value").Should().Be("");

        var docs = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Few).Add(x => x.Kind, SpecificationCombobox.Kinds.Document).Add(x => x.AriaLabel, "2 Task artifacts"));
        docs.Find("select").GetAttribute("aria-label").Should().Be("2 Task artifacts", "the page's visible label keeps its words");
        Texts(docs).Should().HaveCount(2, "no «All documents» unless the page offers it");
    }

    [Fact]
    public void Selection_shows_the_value_reports_the_choice_and_keeps_document_ids_and_the_label_target()
    {
        string? chosen = null;
        var cut = Render<SpecificationCombobox>(p => p
            .Add(x => x.Items, [new("a", "A", "doc-a"), new("b", "B", "doc-b")]).Add(x => x.Value, "a").Add(x => x.Id, "axh-select").Add(x => x.TestId, "artifact-explorer-selector")
            .Add(x => x.ValueChanged, v => chosen = v));
        var select = cut.Find("[data-testid=artifact-explorer-selector]");
        select.Id.Should().Be("axh-select");
        select.GetAttribute("value").Should().Be("a");
        cut.FindAll("option").Select(o => o.GetAttribute("data-birknext-document-id")).Should().Equal("doc-a", "doc-b");

        select.Change("b");
        chosen.Should().Be("b");
    }

    [Fact]
    public void A_short_list_has_no_search_box()
    {
        var cut = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Few).Add(x => x.TestId, "s"));
        cut.FindAll("[data-testid=s-search]").Should().BeEmpty();
    }

    [Fact]
    public void Search_narrows_a_long_list_but_keeps_the_chosen_specification()
    {
        var cut = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Many(12)).Add(x => x.Value, "002-spec").Add(x => x.Language, "nb").Add(x => x.TestId, "s"));
        var search = cut.Find("[data-testid=s-search]");
        search.GetAttribute("aria-label").Should().Be("Søk i spesifikasjonene");
        search.GetAttribute("aria-controls").Should().Be(cut.Find("[data-testid=s]").Id);

        search.Input("011");
        Texts(cut).Should().Equal("Spesifikasjon 002", "Spesifikasjon 011");
        cut.FindAll("[data-testid=s-nomatch]").Should().BeEmpty();
    }

    [Fact]
    public void Search_with_no_match_says_so_plainly()
    {
        var cut = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Many(12)).Add(x => x.TestId, "s"));
        cut.Find("[data-testid=s-search]").Input("zzz");
        cut.Find("[data-testid=s-nomatch]").TextContent.Should().Be("Nothing matches “zzz”.");
        cut.FindAll("option").Should().BeEmpty();
    }

    [Fact]
    public void Keyboard_enter_takes_the_only_match_and_escape_clears_the_search()
    {
        string? chosen = null;
        var cut = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Many(12)).Add(x => x.TestId, "s").Add(x => x.ValueChanged, v => chosen = v));
        cut.Find("[data-testid=s-search]").Input("007");
        cut.Find("[data-testid=s-search]").KeyDown("Enter");
        chosen.Should().Be("007-spec");

        cut.Find("[data-testid=s-search]").Input("01");
        cut.Find("[data-testid=s-search]").KeyDown("Enter");
        chosen.Should().Be("007-spec", "Enter chooses nothing while several specifications match");
        cut.Find("[data-testid=s-search]").KeyDown("Escape");
        cut.FindAll("option").Should().HaveCount(12);
    }

    [Fact]
    public void Nothing_to_choose_is_a_plain_note_in_the_page_language()
    {
        var nb = Render<SpecificationCombobox>(p => p.Add(x => x.Language, "nb").Add(x => x.TestId, "s"));
        nb.FindAll("select").Should().BeEmpty();
        nb.Find("[data-testid=s-empty]").TextContent.Should().Be("Ingen spesifikasjoner å velge her.");

        var en = Render<SpecificationCombobox>(p => p.Add(x => x.Kind, SpecificationCombobox.Kinds.Document).Add(x => x.TestId, "s"));
        en.Find("[data-testid=s-empty]").TextContent.Should().Be("No documents to choose here.");
    }

    [Fact]
    public void Disabled_while_the_page_applies_a_choice()
    {
        var cut = Render<SpecificationCombobox>(p => p.Add(x => x.Items, Many(12)).Add(x => x.Disabled, true));
        cut.Find("select").HasAttribute("disabled").Should().BeTrue();
        cut.Find("input[type=search]").HasAttribute("disabled").Should().BeTrue();
    }
}
