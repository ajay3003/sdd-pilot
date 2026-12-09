using BirkNext.Api.Data;
using BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;
using BirkNext.Api.Services.Integrations;
using BirkNext.Api.Services.ProjectSources;
using BirkNext.Api.Services.Seeding;
using BirkNext.Api.Tests.Services.Integrations;
using BirkNext.Integrations;
using BirkNext.ProjectImport;
using BirkNext.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BirkNext.Api.Tests.Services.Seeding;

/// <summary>2026-12-09 (user: «We should have shared seed engine»; «We need same logic and rules for ALL»): the engine and its sources.</summary>
public sealed class SeedEngineTests : IDisposable
{
    private const string Env = "dev-profile";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "birknext-seed-engine-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); } catch (IOException) { }
    }

    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static IntegrationCatalogService Catalog(AppDbContext db) => new(db, NullLogger<IntegrationCatalogService>.Instance);

    [Fact]
    public async Task Integration_catalog_restore_missing_adds_back_deleted_records_and_never_changes_an_edit()
    {
        var catalog = Catalog(Db());
        var applied = await catalog.GetWithM2lbHelperAsync(Env, "Development", null);
        var person = applied.Integrations.Single(i => i.Origin == IntegrationRecordOrigin.Seed);
        var eventHub = applied.Platforms.Single(p => p.Id == M2lbDevIntegrationSeed.PlatformId);
        await catalog.DeleteAsync(Env, person.Id);
        await catalog.UpdatePlatformAsync(Env, eventHub.Id, eventHub with { Name = "Our Event Hub" });

        var source = new IntegrationCatalogSeedSource(catalog);
        var set = (await source.SetsAsync(new SeedScope(EnvironmentId: Env), default)).Single();
        set.Missing.Should().Be(1);
        set.Edited.Should().Be(1);

        var result = await source.RunAsync(M2lbDevIntegrationSeed.Name, SeedAction.RestoreMissing, new SeedScope(EnvironmentId: Env), "tester", default);

        result!.Count.Should().Be(1);
        var after = await catalog.GetAsync(Env, null, null);
        after.Integrations.Should().ContainSingle(i => i.Id == person.Id && i.Origin == IntegrationRecordOrigin.Seed && !i.UserModified);
        after.Platforms.Single(p => p.Id == eventHub.Id).Name.Should().Be("Our Event Hub", "Restore missing never changes an edit");
    }

    [Fact]
    public async Task Integration_catalog_reset_to_default_gives_the_template_values_back_and_keeps_records_a_person_added()
    {
        var catalog = Catalog(Db());
        var applied = await catalog.GetWithM2lbHelperAsync(Env, "Development", null);
        var eventHub = applied.Platforms.Single(p => p.Id == M2lbDevIntegrationSeed.PlatformId);
        await catalog.UpdatePlatformAsync(Env, eventHub.Id, eventHub with { Name = "Our Event Hub" });
        var own = M2lbDevHistoricalFixture.Integrations(Env, DateTimeOffset.UtcNow).First(d => applied.Integrations.All(i => i.Id != d.Id));
        await catalog.CreateAsync(Env, own);

        var result = await new IntegrationCatalogSeedSource(catalog).RunAsync(M2lbDevIntegrationSeed.Name, SeedAction.ResetToDefault, new SeedScope(EnvironmentId: Env), "tester", default);

        result!.Message.Should().Contain("records you added were kept");
        var after = await catalog.GetAsync(Env, null, null);
        after.Platforms.Single(p => p.Id == eventHub.Id).Should().Match<IntegrationPlatform>(p => p.Name == eventHub.Name && !p.UserModified);
        after.Integrations.Should().Contain(i => i.Id == own.Id && i.Origin == IntegrationRecordOrigin.Manual);
    }

    [Fact]
    public async Task Integration_catalog_actions_need_the_template_applied_first()
    {
        var catalog = Catalog(Db());
        (await catalog.RestoreSeedAsync(Env)).Should().BeNull();
        (await catalog.ResetSeedAsync(Env)).Should().BeNull();
        (await new IntegrationCatalogSeedSource(catalog).SetsAsync(new SeedScope(EnvironmentId: Env), default)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_seeded_platform_can_be_deleted_unless_an_integration_uses_it()
    {
        var catalog = Catalog(Db());
        await catalog.GetWithM2lbHelperAsync(Env, "Development", null);

        (await catalog.DeletePlatformAsync(Env, M2lbDevIntegrationSeed.PlatformId)).Should().Contain("is used by");
        (await catalog.DeletePlatformAsync(Env, M2lbDevIntegrationSeed.ScimPlatformId)).Should().BeNull();
        (await catalog.GetAsync(Env, null, null)).Platforms.Should().NotContain(p => p.Id == M2lbDevIntegrationSeed.ScimPlatformId);
        // A delete stays deleted: reading the catalog again does not bring it back; Restore missing does.
        (await catalog.GetAsync(Env, "Development", null)).Platforms.Should().NotContain(p => p.Id == M2lbDevIntegrationSeed.ScimPlatformId);
        await catalog.RestoreSeedAsync(Env);
        (await catalog.GetAsync(Env, null, null)).Platforms.Should().Contain(p => p.Id == M2lbDevIntegrationSeed.ScimPlatformId);
    }

    [Fact]
    public async Task A_record_BirkNext_seeds_keeps_its_seed_origin_while_a_persons_record_is_manual()
    {
        var catalog = Catalog(Db());
        var definition = new IntegrationDefinition { DisplayName = "Skolenærvær report intake", Kind = IntegrationKind.HttpApi, EndpointOrTopic = "https://example.test/hook", Origin = IntegrationRecordOrigin.Seed };

        var seeded = await catalog.CreateSeedAsync(Env, definition);
        var manual = await catalog.CreateAsync(Env, definition with { DisplayName = "Mine", EndpointOrTopic = "https://example.test/mine" });

        seeded.Should().Match<IntegrationDefinition>(d => d.Origin == IntegrationRecordOrigin.Seed && !d.UserModified);
        manual.Origin.Should().Be(IntegrationRecordOrigin.Manual, "a person's record is never a seed, even when the browser sends Seed");
    }

    [Fact]
    public async Task A_reset_forgets_the_Skolenaervaer_default_setup_so_it_is_applied_again()
    {
        var setup = new SkoleNaervaerDefaultSetup(_directory);
        File.WriteAllText(Path.Combine(_directory, "skolenaervaer-default-setup.json"), "{\"dev-1\":[\"altinn-base-url\"]}");
        setup.AppliedItems("dev-1").Should().Equal("altinn-base-url");

        setup.ForgetAll();

        setup.AppliedItems("dev-1").Should().BeNull();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Project_sources_report_missing_and_edited_sources_and_the_two_actions_follow_the_rule()
    {
        var seed = new ProjectSourcesDefinition
        {
            Key = "demo", ProjectName = "Demo", Folder = @"C:\demo",
            Sources = [new ProjectSourceDefinition { Name = "App", ZipFile = "app.zip" }, new ProjectSourceDefinition { Name = "Infra", ZipFile = "infra.zip", Kind = ProjectSourceKind.Infrastructure }],
        };
        var store = new ProjectSourcesStore(_directory, [seed]);
        var project = store.Find("demo")!;
        store.Save(project with { Sources = [project.Sources[0] with { ZipFile = "app-v2.zip" }, new ProjectSourceDefinition { Name = "Mine", ZipFile = "mine.zip", Kind = ProjectSourceKind.Component }] }).Should().BeNull();
        var source = new ProjectSourcesSeedSource(store);

        var set = (await source.SetsAsync(new SeedScope(), default)).Single();
        set.Should().Match<SeedSet>(s => s.Missing == 1 && s.Edited == 1 && s.Trigger == "Seeded when BirkNext starts");

        await source.RunAsync("demo", SeedAction.RestoreMissing, new SeedScope(), "tester", default);
        store.Find("demo")!.Sources.Select(s => (s.Name, s.ZipFile)).Should().Contain([("App", "app-v2.zip"), ("Infra", "infra.zip"), ("Mine", "mine.zip")]);

        await source.RunAsync("demo", SeedAction.ResetToDefault, new SeedScope(), "tester", default);
        store.Find("demo")!.Sources.Select(s => (s.Name, s.ZipFile)).Should().Equal(("App", "app.zip"), ("Infra", "infra.zip"), ("Mine", "mine.zip"));
    }

    [Fact]
    public async Task The_engine_lists_every_source_runs_by_source_id_and_a_failing_source_does_not_hide_the_others()
    {
        var engine = new SeedEngine([new FakeSource("a", fail: false), new FakeSource("b", fail: true)], NullLogger<SeedEngine>.Instance);

        (await engine.SetsAsync(new SeedScope(), default)).Select(s => s.Source).Should().Equal("a");
        (await engine.RunAsync("a", "k", SeedAction.ResetToDefault, new SeedScope(), "tester", default))!.Action.Should().Be(SeedAction.ResetToDefault);
        (await engine.RunAsync("missing", "k", SeedAction.RestoreMissing, new SeedScope(), "tester", default)).Should().BeNull();
    }

    /// <summary>The guard the user asked for («Weird that you were not able to find those areas before»): every kind of seeded content the
    /// backend stores has an engine source, so it gets the mark, Restore missing and Reset to default. Target Environments and Schema Studio
    /// presets live in the browser and are handled there.</summary>
    /// <summary>2026-12-09 (one seeding rule: an application's seed applies when its import is recognised): the engine applies every source's seed
    /// for the browser's scope; a failing source is logged and the others still apply.</summary>
    [Fact]
    public async Task Ensure_applies_every_sources_seed_and_a_failing_source_does_not_stop_the_others()
    {
        var engine = new SeedEngine([new FakeSource("a", fail: true), new FakeSource("b", fail: false)], NullLogger<SeedEngine>.Instance);

        var added = await engine.EnsureAsync(new SeedScope("m2lb", "dev-1", "Development"), CancellationToken.None);

        added.Should().BeEquivalentTo(new Dictionary<string, int> { ["b"] = 2 });
    }

    [Fact]
    public async Task The_Skolenaervaer_setup_is_never_applied_for_Production_or_without_a_recognised_import()
    {
        var setup = new SkoleNaervaerDefaultSetup(_directory);
        var source = new SkoleNaervaerSetupSeedSource(setup, null!, null!);

        (await source.EnsureAsync(new SeedScope("m2lb", "prod-1", "Production"), CancellationToken.None)).Should().Be(0);
        (await source.EnsureAsync(new SeedScope(null, "dev-1", "Development"), CancellationToken.None)).Should().Be(0);
        (await source.EnsureAsync(new SeedScope("m2lb", "dev-1", "Development"), CancellationToken.None)).Should().Be(0, "no import is known, so none is recognised");
        setup.AppliedItems("dev-1").Should().BeNull();
        setup.AppliedItems("prod-1").Should().BeNull();
    }

    [Fact]
    public void Every_backend_seed_kind_has_an_engine_source_and_is_registered()
    {
        var sources = typeof(SeedEngine).Assembly.GetTypes().Where(t => typeof(ISeedSource).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract).ToList();
        var ids = sources.Select(t => ((ISeedSource)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).Id).ToList();
        var expected = typeof(SeedSources).GetFields().Select(f => (string)f.GetValue(null)!).Except([SeedSources.TargetEnvironments, SeedSources.SchemaProfiles]);
        ids.Should().BeEquivalentTo(expected);

        var program = File.ReadAllText(Path.Combine(BirkNext.Api.Tests.Utilities.TestAppDataIsolation.ApiProjectFolder!, "Program.cs"));
        foreach (var source in sources) program.Should().Contain($"ISeedSource, BirkNext.Api.Services.Seeding.{source.Name}>", $"{source.Name} must be registered");
    }

    private sealed class FakeSource(string id, bool fail) : ISeedSource
    {
        public string Id => id;
        public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct) => fail
            ? throw new InvalidOperationException("broken")
            : Task.FromResult<IReadOnlyList<SeedSet>>([new SeedSet(id, "k", "Set", "Area", "Seeded when BirkNext starts", SeedScopeKind.Global, "/", "Nothing")]);
        public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct) =>
            Task.FromResult<SeedActionResult?>(new(id, key, action, 1, "done"));
        public Task<int> EnsureAsync(SeedScope scope, CancellationToken ct) => fail ? throw new InvalidOperationException("broken") : Task.FromResult(2);
    }
}
