using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-08 (user: «why scrollbar in left column.. Its hiding menu ??»): the ⋯ menus of the left column (it scrolls on its own) are placed against
/// the window by js/floatingMenus.js, so they are never cut off and never make the column scroll. bUnit runs no JavaScript: this pins the wiring;
/// the placement itself was checked in headless Chromium (below the button, and above it when there is no room below).
/// </summary>
public sealed class ManualTestingPlanFloatingMenuTests
{
    private static string Web([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "BirkNext.Web", "wwwroot"))) return Path.Combine(dir.FullName, "BirkNext.Web", "wwwroot");
        throw new DirectoryNotFoundException();
    }

    [Fact]
    public void The_left_columns_menus_are_placed_against_the_window_and_the_script_is_loaded()
    {
        File.ReadAllText(Path.Combine(Web(), "index.html")).Should().Contain("<script src=\"js/floatingMenus.js\"></script>");
        File.ReadAllText(Path.Combine(Web(), "js", "floatingMenus.js")).Should()
            .Contain(".mtp-menu").And.Contain("menu.style.position = \"fixed\"").And.Contain("b.top - GAP - h", "it opens above the button when there is no room below")
            .And.Contain("MutationObserver").And.Contain("addEventListener(\"scroll\", schedule, true)");
    }
}
