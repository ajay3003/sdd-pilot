using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// What a tester does before choosing a ZIP on Import Project: open the ZIP form from the header when it is not open. Since the 2026-12-08
/// redesign the ZIP comes first; the project, the component and "What does this ZIP contain?" are confirmed in the preview («let BirkNext
/// detect it» is the default answer there). Returns the form's file input.
/// </summary>
internal static class ImportFormSteps
{
    public static IRenderedComponent<InputFile> Upload(IRenderedComponent<IComponent> cut)
    {
        Answer(cut);
        return cut.FindComponents<InputFile>().Single(i => i.Instance.AdditionalAttributes?["data-testid"]?.ToString() == "pi-choose-file");
    }

    /// <summary>Opens the ZIP form when needed: the file input exists then.</summary>
    public static void Answer(IRenderedComponent<IComponent> cut)
    {
        if (cut.FindAll("[data-testid=pi-choose]").Count == 0) cut.Find("[data-testid=pi-header-import]").Click();
        // Round 10: the form can appear on a later render (seen once under full parallel load); wait for it.
        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-choose-file]"));
    }
}
