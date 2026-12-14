using BirkNext.Ui;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>2026-12-14 (Messaging Review: «Evidence file:line for every fact»; Gateway Review uses the same one): the kit's SourceRef — a short
/// «File.cs:42» with the full path, line and note as hover text (reachable by keyboard), the path as accessible name, the whole path on request,
/// a link with Href, the data-ui-source-ref marker, and a gallery entry.</summary>
[Trait("Category", "UiTemplate")]
public sealed class SourceRefTests : BunitContext
{
    [Fact]
    public void A_reference_shows_the_file_name_and_line_and_names_the_full_path()
    {
        var cut = Render<SourceRef>(p => p.Add(x => x.File, @"OrderService\src\Orders\OrderHandler.cs").Add(x => x.Line, 42).Add(x => x.Note, "OnException registered here"));

        var code = cut.Find("code.ui-source-ref");
        code.TextContent.Should().Be("OrderHandler.cs:42");
        code.GetAttribute("aria-label").Should().Be("Source: OrderService/src/Orders/OrderHandler.cs, line 42");
        code.GetAttribute("title").Should().Be("OrderService/src/Orders/OrderHandler.cs:42 — OnException registered here");
        code.GetAttribute("data-source-ref").Should().Be("OrderService/src/Orders/OrderHandler.cs:42");
        code.HasAttribute("data-ui-source-ref").Should().BeTrue("the kit marker pages and tests find every reference by");
    }

    [Fact]
    public void Without_a_link_it_is_focusable_so_the_hover_text_reaches_keyboard_users_and_extra_attributes_pass_through()
    {
        // Gateway Review: a fact read from appsettings with the fact itself as the note.
        var cut = Render<SourceRef>(p => p.Add(x => x.File, @"src\Shop.Proxy\appsettings.Qa.json").Add(x => x.Line, 12).Add(x => x.Note, "AuthorizationPolicy orders")
            .Add(x => x.Class, "gwr-ref").AddUnmatched("data-testid", "ref"));
        var el = cut.Find("[data-testid=ref]");
        el.GetAttribute("tabindex").Should().Be("0");
        el.ClassList.Should().Contain(["ui-source-ref", "gwr-ref"]);
        el.TextContent.Should().Be("appsettings.Qa.json:12");
        el.GetAttribute("title").Should().Be("src/Shop.Proxy/appsettings.Qa.json:12 — AuthorizationPolicy orders");
        var link = Render<SourceRef>(p => p.Add(x => x.File, "src/Proxy/Program.cs").Add(x => x.Href, "/source?f=1")).Find("a.ui-source-ref");
        link.HasAttribute("tabindex").Should().BeFalse("a link is focusable already");
        link.HasAttribute("data-ui-source-ref").Should().BeTrue();
    }

    [Fact]
    public void Full_writes_the_path_a_file_without_line_has_none_and_Href_makes_a_link()
    {
        Render<SourceRef>(p => p.Add(x => x.File, "src/App/Program.cs").Add(x => x.Line, 3).Add(x => x.Full, true)).Find("code").TextContent.Should().Be("src/App/Program.cs:3");
        var file = Render<SourceRef>(p => p.Add(x => x.File, "src/App/App.csproj")).Find("code");
        file.TextContent.Should().Be("App.csproj");
        file.GetAttribute("aria-label").Should().Be("Source: src/App/App.csproj");
        Render<SourceRef>(p => p.Add(x => x.File, "a/b.cs").Add(x => x.Line, 1).Add(x => x.Href, "/x")).Find("a.ui-source-ref").GetAttribute("href").Should().Be("/x");
    }

    [Fact]
    public void SourceRef_is_in_the_gallery_and_wraps_instead_of_widening_the_page()
    {
        File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "Components", "UiGallery.razor")).Should().Contain("data-ui-component=\"SourceRef\"");
        File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-kit.css")).Should().MatchRegex(@"\.ui-source-ref\s*\{[^}]*overflow-wrap:\s*anywhere");
    }
}
