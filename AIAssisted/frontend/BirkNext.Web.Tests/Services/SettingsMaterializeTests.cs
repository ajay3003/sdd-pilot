using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.JSInterop;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-09: storing the built-in example environments (MaterializeAsync) never overwrites environments another tab saved meanwhile.</summary>
public sealed class SettingsMaterializeTests
{
    private sealed class FakeStorage : IJSRuntime
    {
        public readonly Dictionary<string, string?> Items = new(StringComparer.Ordinal);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            var key = args is { Length: > 0 } ? args[0]?.ToString() ?? "" : "";
            if (identifier.EndsWith(".setItem", StringComparison.Ordinal)) { Items[key] = args![1]?.ToString(); return ValueTask.FromResult(default(TValue)!); }
            if (identifier.EndsWith(".getItem", StringComparison.Ordinal)) return ValueTask.FromResult((TValue)(object?)Items.GetValueOrDefault(key)!);
            return ValueTask.FromResult(default(TValue)!);
        }
    }

    private const string Key = "birknext:frontend-analysis-settings";

    [Fact]
    public async Task Environments_saved_by_another_tab_are_kept_not_replaced_by_the_examples()
    {
        var js = new FakeStorage();
        var service = new FrontendAnalysisSettingsService();
        await service.LoadAsync(js);
        var example = service.Settings.Profiles.First().Id;

        const string theirs = """{"activeProfileId":"mine","profiles":[{"id":"mine","name":"Mitt DEV","environmentType":"Development","targetUrl":"https://dev.example.test/"}]}""";
        js.Items[Key] = theirs;
        await service.MaterializeAsync(js, example);

        js.Items[Key].Should().Be(theirs, "the other tab's environments stay");
        service.Settings.ActiveProfileId.Should().Be("mine", "this tab adopts them");
    }

    [Fact]
    public async Task Without_anything_saved_the_examples_are_stored()
    {
        var js = new FakeStorage();
        var service = new FrontendAnalysisSettingsService();
        await service.LoadAsync(js);
        await service.MaterializeAsync(js, service.Settings.Profiles.First().Id);
        js.Items[Key].Should().NotBeNullOrEmpty();
        service.IsMaterialized.Should().BeTrue();
    }
}
