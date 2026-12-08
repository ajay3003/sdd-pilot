using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace BirkNext.Ui;

/// <summary>Renders an element whose tag is chosen at run time (section/article/div, h2–h6), with the kit's attributes. Internal plumbing.</summary>
public sealed class DynamicElement : ComponentBase
{
    [Parameter, EditorRequired] public string Tag { get; set; } = "div";
    [Parameter] public RenderFragment? ChildContent { get; set; }
    [Parameter] public IReadOnlyDictionary<string, object>? Attributes { get; set; }
    [Parameter(CaptureUnmatchedValues = true)] public Dictionary<string, object>? Extra { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, Tag);
        builder.AddMultipleAttributes(1, Extra);
        builder.AddMultipleAttributes(2, Attributes);
        builder.AddContent(3, ChildContent);
        builder.CloseElement();
    }
}
