using BirkNext.Ui;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>2026-12-14 (Messaging Review: «Evidence file:line for every fact»): the kit's SourceRef — a short «File.cs:42» with the full path and line
/// as hover text and accessible name, the whole path on request, a link with Href, and a gallery entry.</summary>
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
