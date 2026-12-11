using System.Reflection;
using AngleSharp.Dom;
using BirkNext.Web.Components;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Tests.Components;

/// <summary>Selects an environment chip in Target Environments. Local and Production chips are disabled in the UI (enabled only in code), and the
/// kit's Button ignores clicks on a disabled button, as a browser does; a profile stored before that rule can still be the selected one, so tests that
/// check the guards for such a profile select it the way loading it would, through the page's own SelectProfile.</summary>
internal static class ProfileChipSelection
{
    public static void SelectProfileChip<T>(this IRenderedComponent<T> cut, Func<IElement, bool> pick) where T : class, IComponent
    {
        var chip = cut.FindAll(".fa-profile-chip").Single(pick);
        if (!chip.HasAttribute("disabled")) { chip.Click(); return; }
        var id = chip.GetAttribute("data-profile-id")!;
        object page = cut.Instance as FrontendAnalysisSettings ?? ((IRenderedComponent<IComponent>)cut).FindComponent<FrontendAnalysisSettings>().Instance;
        var select = typeof(FrontendAnalysisSettings).GetMethod("SelectProfile", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cut.InvokeAsync(() => select.Invoke(page, [id])).GetAwaiter().GetResult();
    }
}
