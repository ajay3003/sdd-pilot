using BirkNext.TestData;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using H = BirkNext.Web.Services.TestDataHistoryPresentation;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-10 (user: «yes add history with restore»): Edit data shows every version; an earlier one can be shown and restored as a new version.</summary>
public sealed class TestDataResourceHistoryTests : BunitContext
{
    private static TestDataResourceContent Children(string birkId) => new()
    {
        Kind = TestDataResourceKind.Dataset,
        Rows = [new("kode6", [new("birkId", TestDataPrimitive.BirkId, birkId)])],
    };

    private sealed class Api : ITestDataApiService
    {
        public List<(string Alias, int Version, int Expected)> Restored { get; } = [];
        public Task<(TestDataCatalogView? Catalog, string? Error)> CatalogAsync(CancellationToken ct = default) => Task.FromResult<(TestDataCatalogView?, string?)>((new([], [], []), null));
        public Task<(TestDataAssetDetail? Detail, string? Error)> AssetAsync(string id, CancellationToken ct = default) => Task.FromResult<(TestDataAssetDetail?, string?)>((null, null));
        public Task<(TestDataResourceView? Resource, string? Error)> ResourceVersionAsync(string alias, int version, CancellationToken ct = default) =>
            Task.FromResult<(TestDataResourceView?, string?)>((new TestDataResourceView { Alias = alias, Version = version, Content = Children("B022-0059") }, null));
        public Task<(TestDataResourceSaveResult? Result, string? Error)> RestoreResourceVersionAsync(string alias, int version, int expectedVersion, CancellationToken ct = default)
        {
            Restored.Add((alias, version, expectedVersion));
            return Task.FromResult<(TestDataResourceSaveResult?, string?)>((new(true, new TestDataResourceView { Alias = alias, Version = expectedVersion + 1 }, new([]), $"Version {version} restored as version {expectedVersion + 1}."), null));
        }
    }

    private readonly Api _api = new();
    private (string Alias, string Message)? _restored;

    public TestDataResourceHistoryTests() => Services.AddSingleton<ITestDataApiService>(_api);

    private static readonly TestDataResourceView Resource = new()
    {
        Alias = "kode67-barn", Version = 2, Content = Children("B022-0098"),
        Versions = [new(1, DateTimeOffset.Parse("2026-12-09T10:00:00Z"), "aaaaaaaaaaaa", "Seeded by BirkNext (editable)"), new(2, DateTimeOffset.Parse("2026-12-10T10:00:00Z"), "bbbbbbbbbbbb", null)],
    };

    private IRenderedComponent<TestDataResourceHistory> History() => Render<TestDataResourceHistory>(p => p
        .Add(x => x.Resource, Resource).Add(x => x.Open, true)
        .Add(x => x.OnRestored, EventCallback.Factory.Create<(string, string)>(this, r => _restored = r)));

    [Fact]
    public void Versions_are_listed_newest_first_and_only_earlier_ones_can_be_restored()
    {
        var c = History();
        c.FindAll("[data-testid=tdh-version]").Select(v => v.GetAttribute("data-version")).Should().Equal("2", "1");
        c.Find("[data-testid=tdh-version][data-version='2'] [data-testid=tdh-current]").TextContent.Should().Be("Current");
        c.FindAll("[data-testid=tdh-version][data-version='2'] [data-testid=tdh-restore]").Should().BeEmpty();
        c.Find("[data-testid=tdh-version][data-version='1']").TextContent.Should().Contain("Seeded by BirkNext");
    }

    [Fact]
    public void Show_values_marks_what_differs_and_restore_asks_first_then_saves_a_new_version()
    {
        var c = History();
        c.Find("[data-testid=tdh-version][data-version='1'] [data-testid=tdh-show]").Click();
        var changed = c.Find("[data-testid=tdh-values] li[data-changed=true]");
        changed.TextContent.Should().Contain("kode6: birkId = B022-0059");

        c.Find("[data-testid=tdh-version][data-version='1'] [data-testid=tdh-restore]").Click();
        c.Find("[data-testid=tdh-confirm]").TextContent.Should().Contain("saved as a new version 3");
        _api.Restored.Should().BeEmpty("nothing is sent before the tester confirms");
        c.Find("[data-testid=tdh-restore-confirm]").Click();
        _api.Restored.Should().Equal([("kode67-barn", 1, 2)]);
        _restored.Should().Be(("kode67-barn", "Version 1 restored as version 3."));
    }

    [Fact]
    public void Lines_read_every_kind_of_value()
    {
        H.Lines(new TestDataResourceContent { Kind = TestDataResourceKind.KeyValue, Entries = [new("navn", TestDataPrimitive.String, "Ajay Barn Anand"), new("tom", TestDataPrimitive.String, null)] })
            .Should().Equal("navn = Ajay Barn Anand", "tom = (empty)");
        H.Lines(new TestDataResourceContent { Kind = TestDataResourceKind.Dataset }).Should().Equal("(no values)");
        H.Note(new(3, DateTimeOffset.UnixEpoch, "x", null)).Should().Be("Saved");
        H.Note(new(1, DateTimeOffset.UnixEpoch, "x", null)).Should().Be("Created");
    }
}
