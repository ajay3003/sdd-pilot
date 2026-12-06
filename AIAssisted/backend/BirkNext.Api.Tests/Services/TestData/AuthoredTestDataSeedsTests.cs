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

    // ── 2026-12-06 Test Data redesign: sets listed by the backend, Restore per set ──────────────────────────────────────────────────

    /// <summary>The embedded seeds plus a second, small set, so per-set restore can be told apart from restoring everything.</summary>
    private (AuthoredTestDataStore Store, AuthoredTestDataSeeds Seeds) CreateTwoSets()
    {
        var store = new AuthoredTestDataStore(_dir);
        var kode67 = AuthoredTestDataSeeds.Load().Single(s => s.Key == "kode67");
        var other = new AuthoredTestDataSeed("other", "Other built-in set", [kode67.Resources[0] with { Alias = "other-barn", Label = "Andre barn" }]);
        return (store, new AuthoredTestDataSeeds(store, _dir, [kode67, other]));
    }

    [Fact]
    public void Sets_list_every_seed_set_with_its_items_present_missing_and_edited()
    {
        var (store, seeds) = CreateTwoSets();
        seeds.EnsureSeeded();

        var sets = seeds.Sets();
        sets.Select(s => (s.Key, s.Label)).Should().Equal(("kode67", "Kode 6/7 (M01 – Gradert tilgang)"), ("other", "Other built-in set"));
        var kode67 = sets[0];
        kode67.SourceId.Should().Be(AuthoredTestDataProvider.ProviderId);
        kode67.Aliases.Should().Contain(["kode67-barn", "kode67-saksbehandlere", "kode67-sok-testbarn"]);
        (kode67.Present, kode67.Missing).Should().Be((kode67.Items.Count, 0));
        kode67.Items.Should().OnlyContain(i => i.Present && !i.Edited, "nothing was changed after seeding");
        kode67.Items.Single(i => i.Alias == "kode67-barn").Label.Should().Be("Kode 6/7 – syntetiske barn");

        var current = store.Find("kode67-saksbehandlere")!;
        store.AddVersion("kode67-saksbehandlere", new TestDataResourceDraft { Alias = "kode67-saksbehandlere", Label = "Mine saksbehandlere", Content = current.Current.Content, ExpectedVersion = current.Current.Version });
        store.Remove("kode67-sok-testbarn");

        kode67 = seeds.Sets()[0];
        (kode67.Present, kode67.Missing).Should().Be((kode67.Items.Count - 1, 1));
        kode67.Items.Single(i => i.Alias == "kode67-sok-testbarn").Should().Be(new TestDataBuiltInItem("kode67-sok-testbarn", "Kode 6/7 – searchBarn på B999-96", false, false));
        kode67.Items.Single(i => i.Alias == "kode67-saksbehandlere").Should().Be(new TestDataBuiltInItem("kode67-saksbehandlere", "Mine saksbehandlere", true, true));
        seeds.Sets()[1].Missing.Should().Be(0, "the other set is unaffected");
    }

    [Fact]
    public void Restore_of_one_set_brings_back_only_its_missing_items_and_never_overwrites_an_edited_one()
    {
        var (store, seeds) = CreateTwoSets();
        seeds.EnsureSeeded();
        var current = store.Find("kode67-barn")!;
        store.AddVersion("kode67-barn", new TestDataResourceDraft { Alias = "kode67-barn", Label = "Mine barn", Content = current.Current.Content, ExpectedVersion = current.Current.Version });
        store.Remove("kode67-sok-testbarn");
        store.Remove("other-barn");

        seeds.Restore("kode67").Should().Equal("kode67-sok-testbarn");

        store.Find("kode67-sok-testbarn")!.Current.ChangeNote.Should().Be(AuthoredTestDataSeeds.SeedNote, "restored with the product values");
        store.Find("kode67-barn")!.Current.Label.Should().Be("Mine barn", "an existing, edited item is kept");
        store.Find("kode67-barn")!.Versions.Should().HaveCount(2);
        store.Find("other-barn").Should().BeNull("another set is not restored");
        seeds.Sets().Single(s => s.Key == "other").Missing.Should().Be(1);
        seeds.Missing().Should().Equal("other-barn");

        seeds.Restore("kode67").Should().BeEmpty("nothing is missing any more");
        seeds.Restore("no-such-set").Should().BeEmpty();
        seeds.Restore().Should().Equal(new[] { "other-barn" }, "without a key every set is restored (the old behaviour)");
    }

    [Fact]
    public void The_lifecycle_lists_sets_of_every_editor_and_restores_one_set_by_key()
    {
        var (store, seeds) = CreateTwoSets();
        seeds.EnsureSeeded();
        var registry = new TestDataRegistryStore(Path.Combine(_dir, "registry"), Microsoft.Extensions.Logging.Abstractions.NullLogger<TestDataRegistryStore>.Instance);
        var lifecycle = new TestDataLifecycleService(new TestDataCatalog([], TimeProvider.System, registry), registry, [new AuthoredTestDataEditor(store, seeds)], [], TimeProvider.System);

        lifecycle.BuiltInSets().Select(s => s.Key).Should().Equal("kode67", "other");
        lifecycle.BuiltInDefaultsRemoved.Should().BeFalse();
        store.Remove("kode67-hent-kode6-barn");
        lifecycle.BuiltInDefaultsRemoved.Should().BeTrue("a tester's delete counts as missing");

        lifecycle.RestoreBuiltInSet("unknown").Should().BeNull("an unknown set is not found, not an empty restore");
        lifecycle.RestoreBuiltInSet("other").Should().BeEmpty();
        lifecycle.RestoreBuiltInSet("kode67").Should().Equal("kode67-hent-kode6-barn");
        lifecycle.BuiltInDefaultsRemoved.Should().BeFalse();
    }

    [Fact]
    public void The_Skolenaervaer_default_identities_are_one_built_in_set_restored_by_its_key()
    {
        var dir = Path.Combine(_dir, "altinn");
        var defaults = new BirkNext.Api.Services.AltinnTesting.ProtectedTestDataDefaultsStore(dir, Microsoft.Extensions.Logging.Abstractions.NullLogger<BirkNext.Api.Services.AltinnTesting.ProtectedTestDataDefaultsStore>.Instance);
        var options = defaults.Overlay(BirkNext.Api.Services.AltinnTesting.SkoleNaervaerTestIdentityDefaults.Apply(new BirkNext.Api.Services.AltinnTesting.AltinnTestingOptions()));
        var editor = new BirkNext.Api.Services.AltinnTesting.AltinnTestDataEditor(new BirkNext.Api.Services.AltinnTesting.AltinnSessionStore(options, TimeProvider.System), defaults, options);

        var set = editor.BuiltInSets().Should().ContainSingle().Subject;
        (set.Key, set.SourceId, set.Present, set.Missing).Should().Be(("skolenaervaer", "altinn-local", 2, 0));
        set.Aliases.Should().Equal("skolenaervaer-reporter-default", "skolenaervaer-child-default");

        editor.RemoveBuiltInDefaults(DateTimeOffset.UtcNow);
        editor.BuiltInSets().Single().Missing.Should().Be(2);
        editor.RestoreBuiltInSet("kode67").Should().BeEmpty("another set's key restores nothing here");
        editor.RestoreBuiltInSet("skolenaervaer").Should().Equal("skolenaervaer-child-default", "skolenaervaer-reporter-default");
        editor.BuiltInSets().Single().Missing.Should().Be(0);

        options.BuiltInSkolenaervaerIdentities = false;
        editor.BuiltInSets().Should().BeEmpty("switched off: no built-in set is offered");
    }
}
