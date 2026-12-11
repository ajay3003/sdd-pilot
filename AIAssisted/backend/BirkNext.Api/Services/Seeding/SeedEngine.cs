using BirkNext.Api.Services.IntegrationJourneys;
using BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;
using BirkNext.Api.Services.Integrations;
using BirkNext.Api.Services.ProjectSources;
using BirkNext.Api.Services.TestData;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Integrations;
using BirkNext.Seeding;

namespace BirkNext.Api.Services.Seeding;

/// <summary>
/// 2026-12-09 (user: «We should have shared seed engine»): one source per kind of seeded content. Every source answers the same three questions —
/// which sets it seeded (with when, how many items, missing, edited), «Restore missing» and «Reset to default» — so the rule is the same everywhere:
/// everything seeded is editable, a delete stays deleted until «Restore missing», and «Reset to default» rolls back only what BirkNext seeded.
/// A new kind of seeded content registers a source here; <c>SeedEngineTests</c> fails for a seeded record kind that has none.
/// </summary>
public interface ISeedSource
{
    string Id { get; }
    Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct);
    /// <summary>Null when this source has no set with <paramref name="key"/> in this scope.</summary>
    Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct);
    /// <summary>2026-12-09 (one seeding rule: an application's seed applies when its import is recognised): adds the seed of this scope when the
    /// open project's import is recognised as its application and the seed was never applied (a delete stays deleted). Returns the items added.</summary>
    Task<int> EnsureAsync(SeedScope scope, CancellationToken ct) => Task.FromResult(0);
}

/// <summary>Every <see cref="ISeedSource"/> behind one API (<c>api/seeds</c>) and one System Settings overview.</summary>
public sealed class SeedEngine(IEnumerable<ISeedSource> sources, ILogger<SeedEngine> logger)
{
    public IReadOnlyList<ISeedSource> Sources { get; } = [.. sources];

    public async Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        var all = new List<SeedSet>();
        foreach (var source in Sources)
        {
            try { all.AddRange(await source.SetsAsync(scope, ct)); }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning(e, "Seed source {Source} could not list its sets.", source.Id); }
        }
        return all;
    }

    public async Task<SeedActionResult?> RunAsync(string source, string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (Sources.FirstOrDefault(s => s.Id == source) is not { } seedSource) return null;
        var result = await seedSource.RunAsync(key, action, scope, actor, ct);
        if (result is not null)
            logger.LogInformation("Seed {Source}/{Key}: {Action} by {Actor} ({Count}).", source, key, action, actor, result.Count);
        return result;
    }

    /// <summary>Every source's <see cref="ISeedSource.EnsureAsync"/> for this scope (the browser calls it when the open project or the active
    /// Target Environment changes). A failing source is logged and does not stop the others.</summary>
    public async Task<IReadOnlyDictionary<string, int>> EnsureAsync(SeedScope scope, CancellationToken ct)
    {
        var added = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var source in Sources)
        {
            try { var n = await source.EnsureAsync(scope, ct); if (n > 0) added[source.Id] = n; }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning(e, "Seed source {Source} could not apply its seed.", source.Id); }
        }
        if (added.Count > 0) logger.LogInformation("Seeds applied for the recognised import: {Added}.", string.Join(", ", added.Select(a => $"{a.Key} {a.Value}")));
        return added;
    }

    internal static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";
}

/// <summary>Testplans: BirkNext's seeded and protected testplans of the project's application.</summary>
public sealed class TestplanSeedSource(TestPlanSuggestionService service) : ISeedSource
{
    public string Id => SeedSources.Testplans;

    public async Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.ProjectKey)) return [];
        return [.. (await service.SeedPlansAsync(scope.ProjectKey, ct)).Select(s => new SeedSet(Id, s.Definition.Key, s.Definition.PlanName, "Testplaner",
            $"Seeded when {s.Definition.ApplicationName} is imported", SeedScopeKind.Project,
            s.Plan is { } plan ? $"/manual-testing/plan?draft={plan.Id}" : "/manual-testing?tab=testplaner",
            "Cases the testers added are kept, and so are the plan's name, tags, runs and results.")
        {
            Applied = s.Plan is not null, Items = s.Definition.Cases.Count, Missing = s.MissingCases,
            TriggerNorwegian = $"Lagt inn når {s.Definition.ApplicationName} importeres",
            KeptOnResetNorwegian = "Testtilfeller testerne har lagt til beholdes, og det samme gjør planens navn, tagger, kjøringer og resultater.",
            Note = s.Definition.Protected ? "Protected: shared with everybody, it cannot be deleted." : null,
        })];
    }

    public async Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.ProjectKey)) return null;
        if (action == SeedAction.RestoreMissing)
        {
            var added = await service.RestoreMissingSeedPlanAsync(scope.ProjectKey, key, actor, ct);
            return new(Id, key, action, added, added == 0 ? "Nothing was missing." : $"{SeedEngine.Plural(added, "case", "cases")} from BirkNext added back.");
        }
        var reset = await service.ResetSeedPlanToDefaultAsync(scope.ProjectKey, key, actor, ct);
        return new(Id, key, action, reset.Reset + reset.Restored,
            $"{SeedEngine.Plural(reset.Reset, "case", "cases")} from BirkNext reset, {reset.Restored} added back, {SeedEngine.Plural(reset.Kept, "own case", "own cases")} kept.");
    }

    public async Task<int> EnsureAsync(SeedScope scope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.ProjectKey)) return 0;
        var before = (await service.SeedPlansAsync(scope.ProjectKey, ct)).Count(s => s.Plan is not null);
        await service.EnsurePermanentPlansAsync(scope.ProjectKey, ct);
        return Math.Max(0, (await service.SeedPlansAsync(scope.ProjectKey, ct)).Count(s => s.Plan is not null) - before);
    }
}

/// <summary>Test Data: every built-in set (authored seed files and the built-in identities).</summary>
public sealed class TestDataSeedSource(TestDataLifecycleService lifecycle) : ISeedSource
{
    public string Id => SeedSources.TestData;

    public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct) => Task.FromResult<IReadOnlyList<SeedSet>>(
        [.. lifecycle.BuiltInSets().Select(set => new SeedSet(Id, set.Key, set.Label, "Test Data", set.Trigger ?? "Seeded when BirkNext starts", SeedScopeKind.Global,
            "/test-data", "Rows and Test Data you added are kept; the earlier values stay in the version history.")
        { Items = set.Items.Count, Missing = set.Missing, Edited = set.Items.Count(i => i.Edited) })]);

    public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        var done = action == SeedAction.RestoreMissing ? lifecycle.RestoreBuiltInSet(key) : lifecycle.ResetBuiltInSet(key);
        return Task.FromResult<SeedActionResult?>(done is null ? null : new(Id, key, action, done.Count, done.Count == 0 ? "Nothing was missing."
            : action == SeedAction.RestoreMissing ? $"{SeedEngine.Plural(done.Count, "item", "items")} added back." : $"{SeedEngine.Plural(done.Count, "item", "items")} reset to BirkNext's values."));
    }
}

/// <summary>Project Sources: the seeded projects with their folder and ZIP sources.</summary>
public sealed class ProjectSourcesSeedSource(ProjectSourcesStore store) : ISeedSource
{
    public string Id => SeedSources.ProjectSources;

    public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct) => Task.FromResult<IReadOnlyList<SeedSet>>(
        [.. store.SeedSets().Select(x => new SeedSet(Id, x.Seed.Key, x.Seed.ProjectName, "Project Sources", "Seeded when BirkNext starts", SeedScopeKind.Global,
            "/admin/system-settings?section=target-environments&tab=project", "Sources you added yourself are kept.")
        { Items = x.Seed.Sources.Count, Missing = x.Missing, Edited = x.Edited })]);

    public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (action == SeedAction.RestoreMissing)
            return Task.FromResult<SeedActionResult?>(store.RestoreSeed(key) is { } added
                ? new(Id, key, action, added.Count, added.Count == 0 ? "Nothing was missing." : $"Added back: {string.Join(", ", added)}.") : null);
        return Task.FromResult<SeedActionResult?>(store.ResetSeed(key) ? new(Id, key, action, store.Find(key)?.Sources.Count ?? 0, "The folder and BirkNext's sources have their default values again.") : null);
    }
}

/// <summary>Manual vs technical rules: the classification seed of the project's application.</summary>
public sealed class ClassificationSeedSource(TestPlanSuggestionService service) : ISeedSource
{
    public string Id => SeedSources.Classification;

    public async Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.ProjectKey) || await service.ClassificationSeedStateAsync(scope.ProjectKey, ct) is not { } state) return [];
        var rules = state.Settings.Rules;
        return [new SeedSet(Id, state.Seed.Key, $"Manual vs technical rules ({state.Seed.ApplicationName})", "System Settings",
            $"Seeded when {state.Seed.ApplicationName} is imported", SeedScopeKind.Project, "/admin/system-settings?section=manual-testing&tab=classification", "Your own rules are kept.")
        {
            Items = state.Seed.Rules.Count, Missing = state.Seed.Rules.Count(r => rules.All(x => x.Id != r.Id)),
            Edited = state.Seed.Rules.Count(r => rules.FirstOrDefault(x => x.Id == r.Id) is { } own && (own.Pattern != r.Pattern || own.Kind != r.Kind || own.Story != r.Story)),
        }];
    }

    public async Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.ProjectKey) || await service.ClassificationSeedStateAsync(scope.ProjectKey, ct) is not { } state || state.Seed.Key != key) return null;
        if (action == SeedAction.RestoreMissing)
        {
            var added = await service.RestoreMissingClassificationRulesAsync(scope.ProjectKey, actor, ct);
            return new(Id, key, action, added, added == 0 ? "Nothing was missing." : $"{SeedEngine.Plural(added, "rule", "rules")} from BirkNext added back.");
        }
        var count = await service.ResetClassificationRulesAsync(scope.ProjectKey, actor, ct);
        return new(Id, key, action, count, "BirkNext's rules have their default values again; your own rules were kept.");
    }
}

/// <summary>Target Environment → Integration Catalog: the M2LB DEV template (platforms and integrations) of one Target Environment.</summary>
public sealed class IntegrationCatalogSeedSource(IIntegrationCatalogService catalog, TimeProvider? clock = null) : ISeedSource
{
    public string Id => SeedSources.IntegrationCatalog;

    public async Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.EnvironmentId)) return [];
        var current = await catalog.GetAsync(scope.EnvironmentId, null, null, ct);
        if (current.AppliedTemplateId != M2lbDevIntegrationSeed.Name) return [];
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        string[] platformIds = [M2lbDevIntegrationSeed.PlatformId, M2lbDevIntegrationSeed.ServiceBusPlatformId, M2lbDevIntegrationSeed.ScimPlatformId];
        var integrationIds = M2lbDevIntegrationSeed.Integrations(scope.EnvironmentId, now).Select(d => d.Id).ToList();
        var platforms = current.Platforms.Where(p => platformIds.Contains(p.Id)).ToList();
        var integrations = current.Integrations.Where(d => integrationIds.Contains(d.Id)).ToList();
        return [new SeedSet(Id, M2lbDevIntegrationSeed.Name, M2lbDevIntegrationSeed.TemplateName, "Integration Catalog",
            "Seeded when you apply the M2LB DEV template to a Development environment", SeedScopeKind.Environment, "/admin/system-settings?section=target-environments&tab=integrations",
            "Platforms and integrations you added are kept.")
        {
            Items = platformIds.Length + integrationIds.Count, Missing = platformIds.Length - platforms.Count + integrationIds.Count - integrations.Count,
            Edited = platforms.Count(p => p.UserModified) + integrations.Count(d => d.UserModified),
        }];
    }

    public async Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (key != M2lbDevIntegrationSeed.Name || string.IsNullOrWhiteSpace(scope.EnvironmentId)) return null;
        var count = action == SeedAction.RestoreMissing ? await catalog.RestoreSeedAsync(scope.EnvironmentId, ct) : await catalog.ResetSeedAsync(scope.EnvironmentId, ct);
        if (count is not { } n) return null;
        return new(Id, key, action, n, action == SeedAction.RestoreMissing
            ? n == 0 ? "Nothing was missing." : $"{SeedEngine.Plural(n, "record", "records")} from the template added back."
            : $"{SeedEngine.Plural(n, "record", "records")} have the template's values again; records you added were kept.");
    }
}

/// <summary>Skolenærvær: the default setup of one Target Environment — Altinn values in Connected Systems → Altinn and the report-intake record
/// (with its webhook) in the Integration Catalog. Applied by this seed engine only (2026-12-11: never on opening a page).</summary>
public sealed class SkoleNaervaerSetupSeedSource(SkoleNaervaerDefaultSetup setup, IIntegrationJourneyPackRegistry registry, IIntegrationCatalogService catalog,
    TestPlanSuggestionService? plans = null) : ISeedSource
{
    public string Id => SeedSources.SkoleNaervaerSetup;
    public const string Key = "skolenaervaer-default-setup";
    public const string Trigger = "Seeded when a Skolenærvær source (M2LB, Meldingsutveksleren or the Altinn app) is imported and a Local, DEV or QA environment is active";
    public const string TriggerNorwegianText = "Lagt inn når en Skolenærvær-kilde (M2LB, Meldingsutveksleren eller Altinn-appen) er importert og et lokalt miljø, DEV eller QA er aktivt";

    /// <summary>The project's import is recognised as Skolenærvær (an application source role of the pack, never infrastructure alone): the
    /// default setup is applied to the active non-Production environment, once per item (a value a tester clears stays cleared).</summary>
    public async Task<int> EnsureAsync(SeedScope scope, CancellationToken ct)
    {
        if (plans is null || string.IsNullOrWhiteSpace(scope.ProjectKey) || string.IsNullOrWhiteSpace(scope.EnvironmentId) || IntegrationTemplates.IsProduction(scope.EnvironmentType)
            || registry.Find(SkoleNaervaerJourneyPack.Id) is not { } pack) return 0;
        var snapshots = await plans.ProjectImportSnapshotsAsync(scope.ProjectKey, ct);
        if (!pack.SourceRoles.Any(role => !role.RequiresInfrastructureAsCode && snapshots.Any(s => TestPackSources.Recognizes(role, s)))) return 0;
        return (await setup.EnsureAsync(scope.EnvironmentId, scope.EnvironmentType, pack, catalog, ct)).Applied.Count;
    }


    public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.EnvironmentId)) return Task.FromResult<IReadOnlyList<SeedSet>>([]);
        var production = IntegrationTemplates.IsProduction(scope.EnvironmentType);
        var applied = setup.AppliedItems(scope.EnvironmentId);
        var items = SkoleNaervaerDefaultSetup.Values(scope.EnvironmentType).Count + 1;
        return Task.FromResult<IReadOnlyList<SeedSet>>([new SeedSet(Id, Key, "Skolenærvær default setup", "Skolenærvær",
            Trigger, SeedScopeKind.Environment, "/integration-quality-review?view=skolenaervaer",
            "Altinn settings it does not fill, and integrations you added, are kept. Trust, secrets and identities are never touched.")
        {
            Applied = applied is not null, Items = items,
            TriggerNorwegian = TriggerNorwegianText,
            KeptOnResetNorwegian = "Altinn-innstillinger den ikke fyller ut, og integrasjoner du har lagt til, beholdes. Tillit, hemmeligheter og identiteter røres aldri.",
            CanRestoreMissing = !production, CanResetToDefault = !production,
            Note = production ? "Production never receives the default setup." : null,
        }]);
    }

    public async Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (key != Key || string.IsNullOrWhiteSpace(scope.EnvironmentId) || registry.Find(SkoleNaervaerJourneyPack.Id) is not { } pack) return null;
        SkoleNaervaerDefaultSetupResult result;
        if (action == SeedAction.RestoreMissing)
        {
            setup.Forget(scope.EnvironmentId);
            result = await setup.EnsureAsync(scope.EnvironmentId, scope.EnvironmentType, pack, catalog, ct);
        }
        else result = await setup.ResetToDefaultAsync(scope.EnvironmentId, scope.EnvironmentType, pack, catalog, ct);
        if (result.Refused is { } refused) return new(Id, key, action, 0, refused);
        return new(Id, key, action, result.Applied.Count, result.Applied.Count == 0 ? "Nothing was missing."
            : action == SeedAction.RestoreMissing ? $"{SeedEngine.Plural(result.Applied.Count, "value", "values")} added back." : $"{SeedEngine.Plural(result.Applied.Count, "value", "values")} reset to the default setup.");
    }
}

/// <summary>System Settings → Test Planning → empty testplan templates: BirkNext's built-in templates.</summary>
public sealed class TestplanTemplateSeedSource(TestPlanTemplateStore store, TimeProvider? clock = null) : ISeedSource
{
    public string Id => SeedSources.TestplanTemplates;
    public const string Key = "built-in-templates";

    public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        var (items, missing, edited) = store.SeedState();
        return Task.FromResult<IReadOnlyList<SeedSet>>([new SeedSet(Id, Key, "Built-in testplan templates", "System Settings", "Seeded when BirkNext starts",
            SeedScopeKind.Global, "/admin/system-settings?section=manual-testing&tab=plans", "Templates you made yourself are kept; existing testplans never change.")
        { Items = items, Missing = missing, Edited = edited }]);
    }

    public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (key != Key) return Task.FromResult<SeedActionResult?>(null);
        if (action == SeedAction.RestoreMissing)
        {
            var n = store.RestoreMissingBuiltIns(actor, (clock ?? TimeProvider.System).GetUtcNow());
            return Task.FromResult<SeedActionResult?>(new(Id, key, action, n, n == 0 ? "Nothing was missing." : $"{SeedEngine.Plural(n, "template", "templates")} shown again."));
        }
        var count = store.ResetBuiltIns();
        return Task.FromResult<SeedActionResult?>(new(Id, key, action, count, "The built-in templates have BirkNext's content again; your own templates were kept."));
    }
}

/// <summary>System understanding: the curated system guides BirkNext ships (one set per guide).</summary>
public sealed class SystemGuideSeedSource(BirkNext.Api.Services.SystemUnderstanding.SystemGuideService guides, TestPlanSuggestionService? plans = null) : ISeedSource
{
    public string Id => SeedSources.SystemGuide;
    public const string Trigger = "Seeded when a source the guide describes is imported; opening the system guides applies it too";

    /// <summary>The project's import is recognised as a source a curated guide describes: that guide is seeded (once; never over a person's revision).</summary>
    public async Task<int> EnsureAsync(SeedScope scope, CancellationToken ct) =>
        plans is null || string.IsNullOrWhiteSpace(scope.ProjectKey) ? 0 : await guides.EnsureCuratedSeedsForAsync(await plans.ProjectImportSnapshotsAsync(scope.ProjectKey, ct), ct);

    public async Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct) =>
        [.. (await guides.CuratedSeedStatesAsync(ct)).Select(g => new SeedSet(Id, g.GuideKey, g.Title, "System understanding", Trigger,
            SeedScopeKind.Global, $"/system-understanding?guide={Uri.EscapeDataString(g.GuideKey)}", "Every earlier revision is kept; the reset becomes a new draft that needs review again.")
        {
            Applied = g.Present, Items = 1, Missing = g.Present ? 0 : 1, Edited = g.Edited ? 1 : 0,
            CanRestoreMissing = false, Note = "Guide revisions are never deleted, so nothing can go missing.",
        })];

    public async Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (action == SeedAction.RestoreMissing) return new(Id, key, action, 0, "Guide revisions are never deleted, so nothing was missing.");
        try
        {
            var changed = await guides.ResetCuratedSeedAsync(key, actor, ct);
            return new(Id, key, action, changed ? 1 : 0, changed ? "BirkNext's curated content is a new draft; it needs review again." : "The guide already has BirkNext's curated content.");
        }
        catch (BirkNext.Api.Services.SystemUnderstanding.SystemGuideException e) when (e.Status == 404) { return null; }
        catch (BirkNext.Api.Services.SystemUnderstanding.SystemGuideException e) { return new(Id, key, action, 0, e.Message); }
    }
}

/// <summary>
/// 2026-12-10 (user: «Is it possible to seed Unattended login setup?»; «We have shared seeding logic»): Target Environments → Authentication (Unattended authentication).
/// BirkNext seeds the non-secret part of unattended login — Microsoft Entra ID, the M2LB QA application and the shared test identity — once, off,
/// without a password (a secret is never seeded). Removing the configuration stays removed until «Restore missing»; «Reset to default» puts
/// BirkNext's values back and keeps a password a person entered (with the identity it belongs to).
/// </summary>
public sealed class UnattendedLoginSeedSource(BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginStore store, TimeProvider? clock = null) : ISeedSource
{
    public string Id => SeedSources.UnattendedLogin;
    public const string Key = "m2lb-qa-test-identity";
    public const string ApplicationUrl = "https://m2lbqa.bufetat.no";
    public static string TestIdentity => BirkNext.BrowserAuthentication.BrowserAuthenticationText.EntraTestIdentities[0];
    /// <summary>2026-12-11 (user: «seed everything possible»): from M2LB's source — <c>/person</c> (Barnesøk) is <c>[Authorize]</c> without a
    /// role, and <c>.header-user</c> (the user button in MainLayout) renders only inside <c>&lt;Authorized&gt;</c>.</summary>
    public const string ProtectedResource = "/person";
    public const string SignedInMarker = ".header-user";

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    public static BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginSettings Seed(DateTimeOffset now) => new()
    {
        Enabled = false,
        Provider = BirkNext.BrowserAuthentication.UnattendedLoginProvider.MicrosoftEntraId,
        LoginUrl = ApplicationUrl,
        TestIdentity = TestIdentity,
        IdentityAlias = TestIdentity,
        ProtectedResourceUrl = ProtectedResource,
        SuccessSelector = SignedInMarker,
        AutomationBrowser = BirkNext.BrowserAuthentication.UnattendedLoginBrowsers.DefaultAutomation,
        FallbackBrowser = BirkNext.BrowserAuthentication.UnattendedLoginBrowsers.DefaultFallback,
        CreatedAt = now,
        UpdatedAt = now,
        SeededAt = now,
        Audit = [new(now, "Seeded by BirkNext (no password)")],
    };

    /// <summary>Whether a seeded configuration differs from BirkNext's values (the password is never compared).</summary>
    public static bool Edited(BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginSettings s) =>
        s.Provider != BirkNext.BrowserAuthentication.UnattendedLoginProvider.MicrosoftEntraId
        || !string.Equals(s.LoginUrl?.TrimEnd('/'), ApplicationUrl, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(s.TestIdentity, TestIdentity, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(s.ProtectedResourceUrl, ProtectedResource, StringComparison.Ordinal)
        || !string.Equals(s.SuccessSelector, SignedInMarker, StringComparison.Ordinal)
        || s.SuccessUrlContains is not null
        || (s.AutomationBrowser ?? BirkNext.BrowserAuthentication.UnattendedLoginBrowsers.DefaultAutomation) != BirkNext.BrowserAuthentication.UnattendedLoginBrowsers.DefaultAutomation
        || (s.FallbackBrowser ?? BirkNext.BrowserAuthentication.UnattendedLoginBrowsers.DefaultFallback) != BirkNext.BrowserAuthentication.UnattendedLoginBrowsers.DefaultFallback;

    /// <summary>Applies the seed once: only when it was never applied and nothing is configured. Returns the items added.</summary>
    public int Ensure()
    {
        if (store.SeedApplied()) return 0;
        var now = Now;
        var add = store.Load() is null && !store.HasCredential();
        if (add) store.Save(Seed(now));
        store.MarkSeedApplied(now);
        return add ? 1 : 0;
    }

    public Task<int> EnsureAsync(SeedScope scope, CancellationToken ct) => Task.FromResult(Ensure());

    public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        Ensure();
        var settings = store.Load();
        return Task.FromResult<IReadOnlyList<SeedSet>>([new SeedSet(Id, Key, "Unattended login: M2LB QA test identity", "System Settings", "Seeded when BirkNext starts",
            SeedScopeKind.Global, "/admin/system-settings?section=target-environments&tab=auth", "A password you entered is kept, with the test identity it belongs to.")
        {
            Items = 1,
            Missing = settings is null ? 1 : 0,
            Edited = settings is { SeededAt: not null } && Edited(settings) ? 1 : 0,
            Note = settings is { SeededAt: null } ? "Set up by a person; Reset to default puts BirkNext's values in and keeps the password." : null,
        }]);
    }

    public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (key != Key) return Task.FromResult<SeedActionResult?>(null);
        var now = Now;
        var existing = store.Load();
        if (action == SeedAction.RestoreMissing)
        {
            if (existing is not null) return Task.FromResult<SeedActionResult?>(new(Id, key, action, 0, "Nothing was missing."));
            store.Save(Seed(now));
            store.MarkSeedApplied(now);
            return Task.FromResult<SeedActionResult?>(new(Id, key, action, 1, $"Added back: {TestIdentity} on {ApplicationUrl}, switched off. Enter its password to use it."));
        }
        var keepPassword = store.HasCredential() && existing?.TestIdentity is not null;
        var seed = Seed(now);
        var reset = (existing ?? seed) with
        {
            Provider = seed.Provider,
            LoginUrl = seed.LoginUrl,
            ProtectedResourceUrl = seed.ProtectedResourceUrl,
            SuccessSelector = seed.SuccessSelector,
            SuccessUrlContains = null,
            AutomationBrowser = seed.AutomationBrowser,
            FallbackBrowser = seed.FallbackBrowser,
            UsernameSelector = null,
            PasswordSelector = null,
            SubmitSelector = null,
            TestIdentity = keepPassword ? existing!.TestIdentity : seed.TestIdentity,
            IdentityAlias = keepPassword ? existing!.IdentityAlias : seed.IdentityAlias,
            SeededAt = existing?.SeededAt ?? now,
            UpdatedAt = now,
        };
        store.Save(reset with { Audit = [.. existing?.Audit ?? [], new(now, "Reset to BirkNext's default")] });
        store.MarkSeedApplied(now);
        return Task.FromResult<SeedActionResult?>(new(Id, key, action, 1, keepPassword
            ? $"Application and sign-in have BirkNext's values again ({ApplicationUrl}); your test identity and its password were kept."
            : $"BirkNext's values again: {TestIdentity} on {ApplicationUrl}. Enter its password to use it."));
    }
}

/// <summary>
/// 2026-12-11 (user: «We need all areas...connected kind...also add areas that are not supported»): Target Environments → Authentication → API areas.
/// The application's API areas (sign-in kind, app role, supported or not; never a secret) are seeded into the active Target Environment once, when
/// the open project's import is recognised as the application.
/// </summary>
public sealed class ApiAreaSeedSource(BirkNext.Api.Services.ExecutionEvidence.ApiAreaStore store, TestPlanSuggestionService? plans = null) : ISeedSource
{
    public string Id => SeedSources.ApiAreas;

    private async Task<IReadOnlyList<BirkNext.Api.Services.ExecutionEvidence.ApiAreaSeed>> RecognisedAsync(SeedScope scope, CancellationToken ct)
    {
        if (plans is null || string.IsNullOrWhiteSpace(scope.ProjectKey)) return [];
        var (application, paths) = await plans.ImportFactsForAsync(scope.ProjectKey, ct);
        return [.. BirkNext.Api.Services.ExecutionEvidence.ApiAreaCatalog.All.Where(s => s.Matches(application, paths))];
    }

    public async Task<int> EnsureAsync(SeedScope scope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.EnvironmentId)) return 0;
        var added = 0;
        foreach (var seed in await RecognisedAsync(scope, ct)) added += store.Ensure(scope.EnvironmentId, seed);
        return added;
    }

    public async Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.EnvironmentId)) return [];
        var recognised = await RecognisedAsync(scope, ct);
        var env = scope.EnvironmentId;
        return [.. BirkNext.Api.Services.ExecutionEvidence.ApiAreaCatalog.All.Where(s => recognised.Contains(s) || store.Applied(env, s.Key)).Select(seed =>
        {
            var (items, missing, edited) = store.SeedState(env, seed);
            return new SeedSet(Id, seed.Key, $"API areas ({seed.ApplicationName})", "Target Environments",
                $"Seeded when {seed.ApplicationName} is imported and a Target Environment is active", SeedScopeKind.Environment,
                "/admin/system-settings?section=target-environments&tab=auth", "API areas you added and every API credential (with its secret) are kept.")
            {
                Applied = store.Applied(env, seed.Key), Items = items, Missing = missing, Edited = edited,
                TriggerNorwegian = $"Lagt inn når {seed.ApplicationName} importeres og et målmiljø er aktivt",
                KeptOnResetNorwegian = "API-områder du har lagt til, og alle API-legitimasjoner (med hemmeligheten), beholdes.",
                Note = "Never a secret: a credential for an area is entered by a person.",
            };
        })];
    }

    public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope.EnvironmentId) || BirkNext.Api.Services.ExecutionEvidence.ApiAreaCatalog.Find(key) is not { } seed)
            return Task.FromResult<SeedActionResult?>(null);
        if (action == SeedAction.RestoreMissing)
        {
            var n = store.RestoreMissing(scope.EnvironmentId, seed);
            return Task.FromResult<SeedActionResult?>(new(Id, key, action, n, n == 0 ? "Nothing was missing." : $"{SeedEngine.Plural(n, "API area", "API areas")} added back."));
        }
        var count = store.ResetToDefault(scope.EnvironmentId, seed);
        return Task.FromResult<SeedActionResult?>(new(Id, key, action, count, $"{SeedEngine.Plural(count, "API area has", "API areas have")} BirkNext's values again; your own areas and every credential were kept."));
    }
}
