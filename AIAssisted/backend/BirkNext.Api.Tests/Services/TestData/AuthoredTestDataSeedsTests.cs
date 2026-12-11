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

    /// <summary>2026-12-11 (user: «update testdata seeding based on data details from QA»): «qa-testbarn» is the QA overview — every child with
    /// its code (K1 = Kode 7, K2 = Kode 6), BirkId and the barnRegistreringId M2LB derives from it; the Kode 6/7 and US 51990 children are those
    /// same QA children, under the same names.</summary>
    private static string Value(TestDataDatasetRow row, string name) => row.Values.Single(v => v.Name == name).Value ?? "";

    [Fact]
    public void The_QA_children_match_the_QA_overview_and_the_other_seeds_use_them()
    {
        var all = AuthoredTestDataSeeds.Load();
        var qa = all.Single(s => s.Key == "qa-testbarn").Resources.Single(r => r.Alias == "qa-testbarn");
        AuthoredTestDataSeeds.Problems(qa).Should().BeEmpty();
        var children = qa.Content.Rows.ToDictionary(r => Value(r, "birkId"));
        children.Should().HaveCount(12);
        children.Values.Should().OnlyContain(r => Value(r, "barnRegistreringId") == M2lbChildIds.BarnRegistreringId(Value(r, "birkId")));
        children.Values.Where(r => Value(r, "elementsKode") == "K1").Should().OnlyContain(r => Value(r, "kode") == "Kode7");
        children.Values.Where(r => Value(r, "elementsKode") == "K2").Should().OnlyContain(r => Value(r, "kode") == "Kode6");
        Value(children["B022-0098"], "kode").Should().Be("SkjultAdresse");
        Value(children["B022-0059"], "kode").Should().Be("Ordinaert");

        var level = new Dictionary<string, string> { ["Kode6"] = "Kode6", ["Kode7"] = "Kode7", ["SkjultAdresse"] = "SkjultAdresse", ["Ingen"] = "Ordinaert" };
        foreach (var row in all.Single(s => s.Key == "kode67").Resources.Single(r => r.Alias == "kode67-barn").Content.Rows)
        {
            var child = children[Value(row, "birkId")];
            Value(child, "kode").Should().Be(level[Value(row, "sikkerhetsnivaa")], $"{Value(row, "birkId")} has that code in QA");
            Value(row, "navn").Should().Be(Value(child, "navn"));
            Value(row, "barnRegistreringId").Should().Be(Value(child, "barnRegistreringId"));
        }
        foreach (var row in all.Single(s => s.Key == "us51990").Resources.Single(r => r.Alias == "us51990-barn").Content.Rows)
            Value(row, "alias").Should().Be(Value(children[Value(row, "birkId")], "navn"));
    }

    [Fact]
    public void Seeds_are_added_once_and_a_tester_edit_is_never_overwritten()
    {
        var (store, seeds) = Create();
        seeds.EnsureFor("m2lb", [], []).Should().Contain("kode67-barn");
        store.Find("kode67-barn")!.Current.ChangeNote.Should().Be(AuthoredTestDataSeeds.SeedNote);

        var current = store.Find("kode67-barn")!;
        store.AddVersion("kode67-barn", new TestDataResourceDraft { Alias = "kode67-barn", Label = "Mine barn", Content = current.Current.Content, ExpectedVersion = current.Current.Version })
            .Outcome.Should().Be(AuthoredTestDataStore.Outcome.Saved);

        seeds.EnsureFor("m2lb", [], []).Should().BeEmpty();
        new AuthoredTestDataSeeds(store, _dir, AuthoredTestDataSeeds.Load()).EnsureFor("m2lb", [], []).Should().BeEmpty("nothing that was added before is added again");
        store.Find("kode67-barn")!.Current.Label.Should().Be("Mine barn");
    }

    [Fact]
    public void A_deleted_seed_stays_deleted_until_Restore_built_in_defaults()
    {
        var (store, seeds) = Create();
        seeds.EnsureFor("m2lb", [], []);
        store.Remove("kode67-saksbehandlere").Should().BeTrue();

        seeds.EnsureFor("m2lb", [], []).Should().BeEmpty();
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
        var other = new AuthoredTestDataSeed("other", "Other built-in set", [kode67.Resources[0] with { Alias = "other-barn", Label = "Andre barn" }], "m2lb");
        return (store, new AuthoredTestDataSeeds(store, _dir, [kode67, other]));
    }

    [Fact]
    public void Sets_list_every_seed_set_with_its_items_present_missing_and_edited()
    {
        var (store, seeds) = CreateTwoSets();
        seeds.EnsureFor("m2lb", [], []);

        var sets = seeds.Sets();
        sets.Select(s => (s.Key, s.Label)).Should().Equal(("kode67", "Kode 6/7 (M01 – Gradert tilgang)"), ("other", "Other built-in set"));
        var kode67 = sets[0];
        kode67.SourceId.Should().Be(AuthoredTestDataProvider.ProviderId);
        kode67.Aliases.Should().Contain(["kode67-barn", "kode67-saksbehandlere", "kode67-sok-testbarn"]);
        (kode67.Present, kode67.Missing).Should().Be((kode67.Items.Count, 0));
        kode67.Items.Should().OnlyContain(i => i.Present && !i.Edited, "nothing was changed after seeding");
        kode67.Items.Single(i => i.Alias == "kode67-barn").Label.Should().Be("Kode 6/7 – testbarn");

        var current = store.Find("kode67-saksbehandlere")!;
        store.AddVersion("kode67-saksbehandlere", new TestDataResourceDraft { Alias = "kode67-saksbehandlere", Label = "Mine saksbehandlere", Content = current.Current.Content, ExpectedVersion = current.Current.Version });
        store.Remove("kode67-sok-testbarn");

        kode67 = seeds.Sets()[0];
        (kode67.Present, kode67.Missing).Should().Be((kode67.Items.Count - 1, 1));
        kode67.Items.Single(i => i.Alias == "kode67-sok-testbarn").Should().Be(new TestDataBuiltInItem("kode67-sok-testbarn", "Kode 6/7 – searchBarn på testbarna", false, false));
        kode67.Items.Single(i => i.Alias == "kode67-saksbehandlere").Should().Be(new TestDataBuiltInItem("kode67-saksbehandlere", "Mine saksbehandlere", true, true));
        seeds.Sets()[1].Missing.Should().Be(0, "the other set is unaffected");
    }

    [Fact]
    public void Restore_of_one_set_brings_back_only_its_missing_items_and_never_overwrites_an_edited_one()
    {
        var (store, seeds) = CreateTwoSets();
        seeds.EnsureFor("m2lb", [], []);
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
        seeds.EnsureFor("m2lb", [], []);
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

    /// <summary>2026-12-09 (one seeding rule): an application's seeds come with its import, not at start-up; a matched plan that names an alias brings its set.</summary>
    [Fact]
    public void Application_seeds_are_added_with_the_import_not_at_start_up()
    {
        var (store, seeds) = Create();
        seeds.EnsureSeeded().Should().BeEmpty("Kode 6/7 and US 52881 belong to M2LB");
        seeds.EnsureFor("tiltak2", ["Tiltak/src/Program.cs"], []).Should().BeEmpty("another application does not get M2LB's data");
        seeds.EnsureFor(null, [], ["{\"changes\": \"barnRegistreringId = {testdata:us52881-barn/ut01/barnRegistreringId}\"}"])
            .Should().BeEquivalentTo(["us52881-barn"], "a matched plan that names the data brings its set");
        seeds.EnsureFor("M2LB", [], []).Should().Contain("kode67-barn").And.NotContain("us52881-barn");
        seeds.Seeds.Single(s => s.Key == "us52881").Trigger.Should().Be("Seeded when M2LB is imported");
        seeds.Sets().Single(s => s.Key == "kode67").Trigger.Should().Be("Seeded when M2LB is imported");
    }

    [Fact]
    public void A_reset_forgets_the_seeds_so_they_come_back_like_a_fresh_installation_but_a_delete_stays()
    {
        var (store, seeds) = Create();
        seeds.EnsureFor("m2lb", [], []);
        store.Remove("kode67-barn");
        seeds.EnsureFor("m2lb", [], []).Should().BeEmpty("a tester's delete stays deleted");

        new AuthoredTestDataEditor(store, seeds).ClearLocal().Should().BeGreaterThan(0);
        seeds.Missing().Should().BeEmpty("a reset is not «missing built-in data»");
        seeds.EnsureFor("m2lb", [], []).Should().Contain(["kode67-barn", "us52881-barn", "us51990-barn"]);
    }

    [Fact]
    public void Refetching_a_seeded_plan_restores_the_Test_Data_it_names()
    {
        var (store, seeds) = Create();
        seeds.EnsureFor("m2lb", [], []);
        store.Remove("us52881-barn");
        seeds.RestoreNamedIn("{testdata:us52881-barn/fr01/barnRegistreringId}").Should().BeEquivalentTo(["us52881-barn"]);
        store.Find("us52881-barn").Should().NotBeNull();
    }

    /// <summary>2026-12-09: «Reset to default» gives BirkNext's rows their seeded values, keeps a row the tester added, and keeps the edit in the history.</summary>
    [Fact]
    public void Reset_to_default_rolls_back_only_seeded_rows_and_keeps_the_testers_own_rows()
    {
        var (store, seeds) = Create();
        seeds.EnsureFor("m2lb", [], []);
        var current = store.Find("kode67-barn")!;
        var first = current.Current.Content.Rows[0];
        var changed = current.Current.Content with
        {
            Rows = [first with { Values = [.. first.Values.Select(v => v.Name == "navn" ? v with { Value = "Endret navn" } : v)] }, .. current.Current.Content.Rows.Skip(1),
                first with { Id = "eget-barn" }],
        };
        store.AddVersion("kode67-barn", new TestDataResourceDraft { Alias = "kode67-barn", Label = current.Current.Label, Content = changed, ExpectedVersion = current.Current.Version })
            .Outcome.Should().Be(AuthoredTestDataStore.Outcome.Saved);
        seeds.Sets().Single(s => s.Key == "kode67").Items.Single(i => i.Alias == "kode67-barn").Edited.Should().BeTrue();
        store.Create(new TestDataResourceDraft { Alias = "mine-data", Label = "Mine", Content = current.Current.Content }).Outcome.Should().Be(AuthoredTestDataStore.Outcome.Saved);

        seeds.ResetToDefault("kode67").Should().Contain("kode67-barn");

        var reset = store.Find("kode67-barn")!;
        reset.Current.Content.Rows.Single(r => r.Id == first.Id).Values.Single(v => v.Name == "navn").Value.Should().Be(first.Values.Single(v => v.Name == "navn").Value);
        reset.Current.Content.Rows.Should().Contain(r => r.Id == "eget-barn", "a row the tester added is kept");
        reset.Versions.Should().HaveCount(3, "the tester's version stays in the history");
        seeds.Sets().Single(s => s.Key == "kode67").Items.Single(i => i.Alias == "kode67-barn").Edited.Should().BeFalse();
        store.Find("mine-data").Should().NotBeNull("the tester's own Test Data is not touched");
    }
}
