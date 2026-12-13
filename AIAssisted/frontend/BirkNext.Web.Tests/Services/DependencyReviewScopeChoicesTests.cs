using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.JSInterop;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-13 (user approved «include the components the project references by default»): Dependency Review's related-source choice
/// per project survives a reload (this browser's local storage), a removal is remembered until included again, and Local Data Reset removes it.</summary>
public sealed class DependencyReviewScopeChoicesTests
{
    private sealed class FakeStorage : IJSRuntime
    {
        public Dictionary<string, string> Items { get; } = new(StringComparer.Ordinal);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            var key = (string)args![0]!;
            switch (identifier)
            {
                case "localStorage.getItem": return ValueTask.FromResult((TValue)(object?)Items.GetValueOrDefault(key)!);
                case "localStorage.setItem": Items[key] = (string)args[1]!; break;
                case "localStorage.removeItem": Items.Remove(key); break;
                default: throw new InvalidOperationException(identifier);
            }
            return ValueTask.FromResult(default(TValue)!);
        }
    }

    [Fact]
    public async Task A_removal_is_remembered_after_a_reload_until_included_again_and_reset_removes_the_choices()
    {
        var storage = new FakeStorage();
        var first = new DependencyReviewScopeChoices(storage);
        await first.EnsureLoadedAsync();
        first.For("m2lb").Should().BeNull("no saved choice: the first setup includes the defaults");
        first.Save("m2lb", new(["m2lb.common", "infra-m2lb"], [], ["m2lb.common", "infra-m2lb"]));
        first.Record("m2lb", ["infra-m2lb"]); // × on M2LB.Common

        var reloaded = new DependencyReviewScopeChoices(storage);
        await reloaded.EnsureLoadedAsync();
        var choice = reloaded.For("m2lb")!;
        choice.Included.Should().Equal("infra-m2lb");
        choice.WasRemoved("m2lb.common").Should().BeTrue();
        choice.IsDefault("infra-m2lb").Should().BeTrue();
        choice.IsDefault("m2lb.common").Should().BeFalse("only what is still included counts as included by default");

        reloaded.Record("m2lb", ["infra-m2lb", "m2lb.common"]); // added back with one click
        reloaded.For("m2lb")!.WasRemoved("m2lb.common").Should().BeFalse();
        reloaded.For("m2lb")!.IsDefault("m2lb.common").Should().BeFalse("added back by a click, not by default");
        reloaded.For("other").Should().BeNull("choices are per project");

        reloaded.ResetForLocalDataReset();
        storage.Items.Should().NotContainKey(DependencyReviewScopeChoices.StorageKey);
    }

    [Fact]
    public async Task Without_a_browser_it_is_memory_only_and_unreadable_storage_is_ignored()
    {
        var memory = new DependencyReviewScopeChoices();
        await memory.EnsureLoadedAsync();
        memory.Record("m2lb", ["m2lb.common"]);
        memory.For("m2lb")!.Included.Should().Equal("m2lb.common");

        var storage = new FakeStorage();
        storage.Items[DependencyReviewScopeChoices.StorageKey] = "{not json";
        var broken = new DependencyReviewScopeChoices(storage);
        await broken.EnsureLoadedAsync();
        broken.For("m2lb").Should().BeNull();
    }
}
