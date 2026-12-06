using BirkNext.Api.Services.TestData;
using BirkNext.TestData;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestData;

/// <summary>2026-12-06: built-in Test Data seeds (Kode 6/7 children, case handlers, GraphQL variables) — added once, editable, deletable, restorable.</summary>
public sealed class AuthoredTestDataSeedsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-seeds-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private (AuthoredTestDataStore Store, AuthoredTestDataSeeds Seeds) Create()
    {
        var store = new AuthoredTestDataStore(_dir);
        return (store, new AuthoredTestDataSeeds(store, _dir, AuthoredTestDataSeeds.Load()));
    }

    [Fact]
    public void Every_embedded_seed_passes_the_Add_data_rules_and_aliases_are_unique()
    {
        var seeds = AuthoredTestDataSeeds.Load();
        seeds.Select(s => s.Key).Should().Contain("kode67");
        var all = seeds.SelectMany(s => s.Resources).ToList();
        all.Select(r => r.Alias).Should().OnlyHaveUniqueItems();
        all.SelectMany(AuthoredTestDataSeeds.Problems).Should().BeEmpty();
    }

    [Fact]
    public void Kode67_children_cover_every_security_level_without_a_national_identity_number()
    {
        var children = AuthoredTestDataSeeds.Load().Single(s => s.Key == "kode67").Resources.Single(r => r.Alias == "kode67-barn");
        children.Content.Rows.Select(r => r.Values.Single(v => v.Name == "sikkerhetsnivaa").Value).Should().BeEquivalentTo(["Kode6", "Kode7", "SkjultAdresse", "Ingen"]);
        children.Content.Rows.SelectMany(r => r.Values).Should().NotContain(v => v.Name.Contains("foedselsnummer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Seeds_are_added_once_and_a_tester_edit_is_never_overwritten()
    {
        var (store, seeds) = Create();
        seeds.EnsureSeeded().Should().Contain("kode67-barn");
        store.Find("kode67-barn")!.Current.ChangeNote.Should().Be(AuthoredTestDataSeeds.SeedNote);

        var current = store.Find("kode67-barn")!;
        store.AddVersion("kode67-barn", new TestDataResourceDraft { Alias = "kode67-barn", Label = "Mine barn", Content = current.Current.Content, ExpectedVersion = current.Current.Version })
            .Outcome.Should().Be(AuthoredTestDataStore.Outcome.Saved);

        seeds.EnsureSeeded().Should().BeEmpty();
        new AuthoredTestDataSeeds(store, _dir, AuthoredTestDataSeeds.Load()).EnsureSeeded().Should().BeEmpty("a restart adds nothing that was added before");
        store.Find("kode67-barn")!.Current.Label.Should().Be("Mine barn");
    }

    [Fact]
    public void A_deleted_seed_stays_deleted_until_Restore_built_in_defaults()
    {
        var (store, seeds) = Create();
        seeds.EnsureSeeded();
        store.Remove("kode67-saksbehandlere").Should().BeTrue();

        seeds.EnsureSeeded().Should().BeEmpty();
        store.Find("kode67-saksbehandlere").Should().BeNull();
        seeds.Missing().Should().Equal("kode67-saksbehandlere");

        var editor = new AuthoredTestDataEditor(store, seeds);
        editor.BuiltInDefaultsRemoved.Should().BeTrue();
        editor.RestoreBuiltInDefaults().Should().Equal("kode67-saksbehandlere");
        store.Find("kode67-saksbehandlere").Should().NotBeNull();
        editor.BuiltInDefaultsRemoved.Should().BeFalse();
    }
}
