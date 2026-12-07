using BirkNext.ApiReview;
using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.JSInterop;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-07: the stored contract version chosen in Contract Testing survives a reload (kept in this browser's local storage), the
/// service list too (without observed calls), and Local Data Reset removes it.</summary>
public sealed class ApiReviewContractChoicesPersistenceTests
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

    private static ApiReviewTarget Target(string id) => new()
    {
        TargetId = id, ServiceName = "Svc " + id, Host = "svc.local", Operations = [new ApiReviewOperation()],
    };

    [Fact]
    public async Task A_choice_is_read_back_after_a_reload_and_reset_removes_it()
    {
        var storage = new FakeStorage();
        var first = new ApiReviewContractChoices(storage);
        await first.EnsureLoadedAsync();
        first.PublishTargets([Target("t1"), Target("t2")]);
        first.Choose("t1", "orders@v3");

        var reloaded = new ApiReviewContractChoices(storage); // a new app start in the same browser
        reloaded.For("t1").Should().BeNull("nothing is read before the load");
        await reloaded.EnsureLoadedAsync();
        reloaded.For("t1").Should().Be("orders@v3");
        reloaded.Targets.Select(t => t.TargetId).Should().Equal("t1", "t2");
        reloaded.Targets.Should().OnlyContain(t => t.Operations.Count == 0, "only the service list is kept, not its observed calls");
        reloaded.Apply([Target("t1")]).Single().ContractRef.Should().Be("orders@v3");

        reloaded.Choose("t1", null);
        var again = new ApiReviewContractChoices(storage);
        await again.EnsureLoadedAsync();
        again.For("t1").Should().BeNull("clearing the choice is kept too");

        again.ResetForLocalDataReset();
        storage.Items.Should().NotContainKey(ApiReviewContractChoices.StorageKey);
    }

    [Fact]
    public async Task Without_a_browser_it_is_memory_only_and_unreadable_storage_is_ignored()
    {
        var memory = new ApiReviewContractChoices();
        await memory.EnsureLoadedAsync();
        memory.Choose("t1", "orders@v1");
        memory.For("t1").Should().Be("orders@v1");

        var storage = new FakeStorage();
        storage.Items[ApiReviewContractChoices.StorageKey] = "{not json";
        var broken = new ApiReviewContractChoices(storage);
        await broken.EnsureLoadedAsync();
        broken.References.Should().BeEmpty();
    }
}
