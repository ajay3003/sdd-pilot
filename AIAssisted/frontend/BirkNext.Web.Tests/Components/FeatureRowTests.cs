using BirkNext.Web.Components;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-13 (user: «Execute manual tests in BirkNext is DISABLED. Why? I cant enable it»): a settings switch with OnRequestEdit flips
/// outside edit mode like the Feature Visibility grid — the flip starts editing and then applies; without it, or when editing is denied, it stays
/// locked and says why.</summary>
public sealed class FeatureRowTests : BunitContext
{
    private int _editRequests;
    private bool? _toggled;

    private IRenderedComponent<FeatureRow> Row(bool withEdit, string? denied = null, bool editMode = false) =>
        Render<FeatureRow>(p =>
        {
            p.Add(r => r.Label, "Execute manual tests in BirkNext")
             .Add(r => r.Enabled, false)
             .Add(r => r.IsEditMode, editMode)
             .Add(r => r.EditDeniedReason, denied)
             .Add(r => r.OnToggle, EventCallback.Factory.Create<bool>(this, v => _toggled = v));
            if (withEdit) p.Add(r => r.OnRequestEdit, EventCallback.Factory.Create(this, () => _editRequests++));
        });

    [Fact]
    public void A_switch_that_can_start_editing_flips_outside_edit_mode_and_starts_editing_first()
    {
        var row = Row(withEdit: true);
        var input = row.Find("input[role=switch]");

        input.HasAttribute("disabled").Should().BeFalse("flipping it starts editing, like the Feature Visibility grid");
        row.Find("label").GetAttribute("title").Should().Contain("Save Settings");

        input.Change(true);

        _editRequests.Should().Be(1);
        _toggled.Should().BeTrue();
    }

    [Fact]
    public void Without_a_way_to_start_editing_the_switch_stays_locked_and_says_to_choose_Edit()
    {
        var row = Row(withEdit: false);

        row.Find("input[role=switch]").HasAttribute("disabled").Should().BeTrue();
        row.Find("label").GetAttribute("title").Should().Be("Choose Edit to change this setting");
    }

    [Fact]
    public void When_editing_is_denied_the_switch_stays_locked_and_names_the_reason()
    {
        var row = Row(withEdit: true, denied: "Only administrators can change settings.");

        row.Find("input[role=switch]").HasAttribute("disabled").Should().BeTrue();
        row.Find("label").GetAttribute("title").Should().Be("Editing is not available: Only administrators can change settings.");
    }

    [Fact]
    public void In_edit_mode_a_flip_does_not_start_editing_again()
    {
        var row = Row(withEdit: true, editMode: true);

        row.Find("input[role=switch]").Change(true);

        _editRequests.Should().Be(0);
        _toggled.Should().BeTrue();
    }
}
