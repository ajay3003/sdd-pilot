using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// «UI Template»: the kit is one library in one place, and its catalogue (/ui-kit) shows every component — a new component cannot be added
/// without showing it. Run: dotnet test --filter Category=UiTemplate.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class UiKitInventoryTests : BunitContext
{
    private static readonly HashSet<string> NotShown = ["UiGallery", "DynamicElement"];

    public UiKitInventoryTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    public static IEnumerable<Type> KitComponents => typeof(Button).Assembly.GetExportedTypes()
        .Where(t => typeof(IComponent).IsAssignableFrom(t) && !t.IsAbstract && t.Namespace == "BirkNext.Ui" && !NotShown.Contains(t.Name) && !t.Name.StartsWith('_'));

    [Fact]
    public void The_catalogue_shows_every_kit_component()
    {
        var gallery = Render<UiGallery>();
        var shown = gallery.FindAll("[data-ui-component]").Select(e => e.GetAttribute("data-ui-component")).ToHashSet();
        KitComponents.Select(t => t.Name.Split('`')[0]).Where(n => !shown.Contains(n)).Should().BeEmpty("every public component of BirkNext.Ui has a data-ui-component section in UiGallery");
    }

    [Fact]
    public void The_catalogue_shows_every_colour_scale_and_icon()
    {
        var gallery = Render<UiGallery>();
        foreach (var scale in Enum.GetValues<UiColor>())
            gallery.Markup.Should().Contain($"--ui-color-{scale.ToString().ToLowerInvariant()}-base-default");
        gallery.FindAll(".ui-gallery-icon svg").Should().HaveCount(Enum.GetValues<IconName>().Length);
    }

    [Fact]
    public void The_kit_components_are_in_the_kit_and_nowhere_else()
    {
        KitComponents.Should().NotBeEmpty();
        var names = KitComponents.Select(t => t.Name.Split('`')[0]).ToHashSet();
        var copies = Directory.EnumerateFiles(UiTemplatePaths.Web, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => names.Contains(Path.GetFileNameWithoutExtension(f)))
            .Select(f => Path.GetRelativePath(UiTemplatePaths.Web, f))
            .ToList();
        copies.Should().BeEmpty("a component with a kit name in BirkNext.Web would hide the kit's one (shared components live in frontend/BirkNext.Ui)");
    }

    [Fact]
    public void The_app_loads_the_kit_and_has_a_confirm_host()
    {
        var index = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, "wwwroot", "index.html"));
        var tokens = index.IndexOf("_content/BirkNext.Ui/ui-tokens.css", StringComparison.Ordinal);
        var kit = index.IndexOf("_content/BirkNext.Ui/ui-kit.css", StringComparison.Ordinal);
        tokens.Should().BeGreaterThan(0);
        kit.Should().BeGreaterThan(tokens, "the tokens load before the components that use them");
        File.ReadAllText(Path.Combine(UiTemplatePaths.Web, "Layout", "MainLayout.razor")).Should().Contain("ConfirmHost");
        File.ReadAllText(Path.Combine(UiTemplatePaths.Web, "Program.cs")).Should().Contain("AddBirkNextUi()");
    }

    [Fact]
    public void The_icons_carry_their_licence()
    {
        var licence = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "Icons", "AKSEL-ICONS-LICENSE.txt"));
        licence.Should().Contain("MIT License").And.Contain("Nav");
    }
}
