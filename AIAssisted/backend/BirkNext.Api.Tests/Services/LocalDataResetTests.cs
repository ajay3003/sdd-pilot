using BirkNext.Api.Controllers;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services;
using BirkNext.Api.Services.ActiveCdcTests;
using BirkNext.Api.Services.CriticalE2E;
using BirkNext.Api.Services.HeadlessAuthDiagnostic;
using BirkNext.Api.Services.LocalDataReset;
using BirkNext.Api.Services.SecurityClassification;
using BirkNext.Integrations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace BirkNext.Api.Tests.Services;

/// <summary>
/// Local data reset across the database, the reset epoch (stale-tab protection), the CDC key floor and the backend state outside the
/// database. The database step is faked here: these tests never touch a real database. The transactional table deletion is covered by
/// the live smoke against an isolated database (docs/local-data-reset.md).
/// </summary>
[Collection(BirkNext.Api.Tests.Services.LocalDataReset.LocalDataResetCollection.Name)]
public sealed class LocalDataResetTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-reset-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public LocalDataResetTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class FakeDatabaseReset(bool success = true, string message = "ok", TaskCompletionSource? hold = null) : ILocalDatabaseReset
    {
        public int Calls;
        public async Task<(bool Success, string Message, int DeletedRows, DateTimeOffset? ResetAtUtc)> ResetLocalDatabaseAsync()
        {
            Interlocked.Increment(ref Calls);
            if (hold is not null) await hold.Task;
            return (success, message, success ? 42 : 0, success ? DateTimeOffset.UtcNow : null);
        }

        /// <summary>The tables the coordinator asked to keep (manual test plans, and settings for "keep settings").</summary>
        public IReadOnlyCollection<Type> Kept = [];
        public Task<(bool Success, string Message, int DeletedRows, DateTimeOffset? ResetAtUtc)> ResetLocalDatabaseAsync(IReadOnlyCollection<Type> keepEntityTypes)
        {
            Kept = keepEntityTypes;
            return ResetLocalDatabaseAsync();
        }
    }

    private string StatePath => Path.Combine(_dir, "local-data-reset.json");

    private (LocalDataResetCoordinator Coordinator, ServiceProvider Services, CriticalE2EStore E2E, ClassificationTestContextStore Contexts) Build(ILocalDatabaseReset database, LocalDataResetState? state = null)
    {
        var e2e = new CriticalE2EStore(Path.Combine(_dir, "critical-e2e"), NullLogger<CriticalE2EStore>.Instance);
        var contexts = new ClassificationTestContextStore();
        var services = new ServiceCollection()
            .AddSingleton<ICriticalE2EStore>(e2e)
            .AddSingleton(contexts)
            .AddSingleton(new BrowserAutomationEvidenceStore())
            .BuildServiceProvider();
        var coordinator = new LocalDataResetCoordinator(database, _db, state ?? new LocalDataResetState(StatePath), services, NullLogger<LocalDataResetCoordinator>.Instance);
        return (coordinator, services, e2e, contexts);
    }

    [Fact]
    public void Epoch_StartsAtZero_AdvancesAndSurvivesARestart()
    {
        var state = new LocalDataResetState(StatePath);
        Assert.Equal(0, state.Epoch);
        Assert.True(state.Accepts(null), "before any reset, older clients without an epoch are accepted");

        Assert.Equal(1, state.Advance(DateTimeOffset.UtcNow, new Dictionary<string, int> { ["env-a"] = 900_010 }));
        Assert.Equal(2, state.Advance(DateTimeOffset.UtcNow, new Dictionary<string, int> { ["env-a"] = 900_005, ["env-b"] = 900_100 }));

        var restarted = new LocalDataResetState(StatePath);
        Assert.Equal(2, restarted.Epoch);
        Assert.Equal(900_010, restarted.CdcPersonPkFloor("env-a"));
        Assert.Equal(900_100, restarted.CdcPersonPkFloor("env-b"));
        Assert.NotNull(restarted.LastResetAt);
        Assert.True(restarted.Accepts(2));
        Assert.False(restarted.Accepts(1), "a write from before the last reset is refused");
        Assert.False(restarted.Accepts(null), "after a reset, a write without an epoch is refused");
    }

    [Fact]
    public async Task Reset_ClearsBackendStateOutsideTheDatabase_AndAdvancesTheEpoch()
    {
        var (coordinator, _, e2e, contexts) = Build(new FakeDatabaseReset());
        e2e.Save(new BirkNext.CriticalE2E.CriticalE2EFlowDefinition { Id = "flow-1", EnvironmentId = "m2lb-dev", Name = "Gradert tilgang", Module = "Gradert tilgang" });
        contexts.Set("child", "m2lb-dev", new ClassificationTestContext { Environment = "DEV" });

        var result = await coordinator.ResetAsync();

        Assert.Equal("Completed", result.Status);
        Assert.True(result.Success);
        Assert.True(result.DatabaseCleared);
        Assert.True(result.BackendStateCleared);
        Assert.Equal(1, result.ResetEpoch);
        Assert.Empty(e2e.Flows("m2lb-dev"));
        Assert.Equal("[]", File.ReadAllText(Path.Combine(_dir, "critical-e2e", "flows.json")).Trim());
        Assert.Null(contexts.Get("child", "m2lb-dev"));
        Assert.Contains(result.PreservedDomains, d => d.Contains("installation settings", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.ClearedDomains, d => d.Contains("domain extensions", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class NoGit : BirkNext.Api.Services.HeadlessE2E.IHeadlessE2eGit
    {
        public string? GitPath => null;
        public Task<BirkNext.Api.Services.HeadlessE2E.HeadlessE2eGitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, CancellationToken ct, TimeSpan? timeout = null) =>
            throw new InvalidOperationException("A reset never runs git.");
    }

    private (BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore Store, LocalDataResetCoordinator Coordinator) HeadlessE2e()
    {
        var store = new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore(Path.Combine(_dir, "headless-e2e"));
        BirkNext.Api.Services.HeadlessE2E.HeadlessE2eFlowSeeds.Ensure(store, DateTimeOffset.UtcNow);
        store.Update(s => s with
        {
            TargetBranch = "develop", VariableGroup = "Min gruppe", IntegrationChild = "barn-1",
            Flows = [.. s.Flows, new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eFlowRecord { Draft = s.Flows[0].Draft with { FlowId = "hl-e2e:min", Name = "Min testflyt" } }],
            History = [new("hl-e2e:min", DateTimeOffset.UtcNow, "Laget", "Laget")],
            Runs = [new BirkNext.HeadlessE2E.HeadlessE2eRunView { Id = "run-1", FileName = "a.trx", ImportedAt = DateTimeOffset.UtcNow }],
            TestflowProject = "m2lb",
        });
        Directory.CreateDirectory(Path.Combine(store.WorkingFolder, ".git"));
        File.WriteAllText(Path.Combine(store.WorkingFolder, ".git", "HEAD"), "ref: refs/heads/birknext-work\n");
        File.SetAttributes(Path.Combine(store.WorkingFolder, ".git", "HEAD"), FileAttributes.ReadOnly);
        var services = new ServiceCollection().AddSingleton(store)
            .AddSingleton(new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eRepositoryWriter(new NoGit(), store, TimeProvider.System)).BuildServiceProvider();
        return (store, new LocalDataResetCoordinator(new FakeDatabaseReset(), _db, new LocalDataResetState(StatePath), services, NullLogger<LocalDataResetCoordinator>.Instance));
    }

    /// <summary>2026-12-14 (missing things 3.2): Headless E2E state is in the reset registry; BirkNext's own testflyter come back as missing seeds.</summary>
    [Fact]
    public async Task Reset_removes_Headless_E2E_testflyter_history_results_setup_and_working_folder_and_the_seeded_flows_come_back()
    {
        var (store, coordinator) = HeadlessE2e();

        var result = await coordinator.ResetAsync();

        Assert.Equal("Completed", result.Status);
        var state = store.Read();
        Assert.Empty(state.Flows);
        Assert.Empty(state.AppliedSeeds);
        Assert.Empty(state.History);
        Assert.Empty(state.Runs);
        Assert.Null(state.TestflowProject);
        Assert.Equal(new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eState().TargetBranch, state.TargetBranch);
        Assert.Equal("", state.IntegrationChild);
        Assert.False(Directory.Exists(store.WorkingFolder), "the git working folder goes with the settings (cloned again on the next generation)");
        Assert.Contains(result.Domains, d => d.Domain == "Headless E2E" && d.Status == "Removed");
        Assert.Contains(LocalDataResetCoordinator.HeadlessE2eContentRemovedLine, result.ClearedDomains);
        Assert.Contains(LocalDataResetCoordinator.HeadlessE2eSettingsRemovedLine, result.ClearedDomains);

        BirkNext.Api.Services.HeadlessE2E.HeadlessE2eFlowSeeds.Ensure(store, DateTimeOffset.UtcNow);
        Assert.Equal(BirkNext.Api.Services.HeadlessE2E.HeadlessE2eFlowSeeds.All.Select(s => s.SeedId).Order(), store.Read().Flows.Select(f => f.SeedId!).Order());
        Assert.True(store.Read().Flows.Single(f => f.SeedId == BirkNext.E2E.Generator.HeadlessE2eSeedFlows.BarneprofilId).Protected);
    }

    [Fact]
    public async Task Reset_keeping_settings_keeps_Headless_E2E_setup_and_working_folder_but_removes_the_testflyter_history_and_results()
    {
        var (store, coordinator) = HeadlessE2e();

        var result = await coordinator.ResetAsync(includeProtected: false, keepSettings: true);

        Assert.Equal("Completed", result.Status);
        var state = store.Read();
        Assert.Empty(state.Flows);
        Assert.Empty(state.History);
        Assert.Empty(state.Runs);
        Assert.Equal(("develop", "Min gruppe", "barn-1"), (state.TargetBranch, state.VariableGroup, state.IntegrationChild));
        Assert.True(Directory.Exists(store.WorkingFolder));
        Assert.DoesNotContain(LocalDataResetCoordinator.HeadlessE2eSettingsRemovedLine, result.ClearedDomains);
        Assert.Contains(result.PreservedDomains, p => p.StartsWith("Headless E2E settings (repository and target branch as last read from the Git Sources link", StringComparison.Ordinal));
        File.SetAttributes(Path.Combine(store.WorkingFolder, ".git", "HEAD"), FileAttributes.Normal);
    }

    /// <summary>2026-12-13: Sign-in per API remembers the APIs earlier proxy sessions called; a local data reset forgets them for every environment.</summary>
    [Fact]
    public async Task Reset_ForgetsTheApisRememberedFromEarlierProxySessions()
    {
        var known = new BirkNext.Api.Services.LocalHttpsProxy.ApiSignInKnownApis();
        known.Remember("m2lb-qa", [new BirkNext.LocalHttpsProxy.ObservedCall { Host = "app.example.test", Path = "/api/person/graphql", Method = "POST", BearerSent = true, GraphQlOperationName = "SearchBarn" }]);
        known.Remember("m2lb-dev", [new BirkNext.LocalHttpsProxy.ObservedCall { Host = "dev.example.test", Path = "/api/skole/graphql", Method = "POST", BearerSent = true }]);
        Assert.NotEmpty(known.For("m2lb-qa", null));
        var services = new ServiceCollection().AddSingleton(known).BuildServiceProvider();
        var coordinator = new LocalDataResetCoordinator(new FakeDatabaseReset(), _db, new LocalDataResetState(StatePath), services, NullLogger<LocalDataResetCoordinator>.Instance);

        var result = await coordinator.ResetAsync();

        Assert.Equal("Completed", result.Status);
        Assert.Empty(known.For("m2lb-qa", null));
        Assert.Empty(known.For("m2lb-dev", null));
        Assert.Contains(result.ClearedDomains, d => d.Contains("APIs remembered from earlier proxy sessions", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reset_IsIdempotent_OnAnEmptyApplication()
    {
        var (coordinator, _, _, _) = Build(new FakeDatabaseReset());
        Assert.Equal("Completed", (await coordinator.ResetAsync()).Status);
        var second = await coordinator.ResetAsync();
        Assert.Equal("Completed", second.Status);
        Assert.Equal(2, second.ResetEpoch);
    }

    [Fact]
    public async Task FailedDatabaseReset_ChangesNothingElse()
    {
        var state = new LocalDataResetState(StatePath);
        var (coordinator, _, e2e, _) = Build(new FakeDatabaseReset(success: false, message: "Reset failed. See server logs for details."), state);
        e2e.Save(new BirkNext.CriticalE2E.CriticalE2EFlowDefinition { Id = "flow-1", EnvironmentId = "env", Name = "Flow", Module = "M" });

        var result = await coordinator.ResetAsync();

        Assert.Equal("Failed", result.Status);
        Assert.False(result.Success);
        Assert.Equal(0, state.Epoch);
        Assert.Single(e2e.Flows("env"));
    }

    [Fact]
    public async Task RefusedReset_IsReportedAsRefused()
    {
        var (coordinator, _, _, _) = Build(new FakeDatabaseReset(success: false, message: "Reset is available only for a Local database on this computer (a loopback database host)."));
        var result = await coordinator.ResetAsync();
        Assert.Equal("Refused", result.Status);
    }

    [Fact]
    public async Task ConcurrentReset_IsBlocked_NotRunTwice()
    {
        var hold = new TaskCompletionSource();
        var database = new FakeDatabaseReset(hold: hold);
        var (coordinator, _, _, _) = Build(database);

        var first = coordinator.ResetAsync();
        var second = await coordinator.ResetAsync();
        hold.SetResult();
        var completed = await first;

        Assert.Equal("Blocked", second.Status);
        Assert.Equal("Completed", completed.Status);
        Assert.Equal(1, database.Calls);
    }

    [Fact]
    public async Task CdcKeyFloor_SurvivesTheReset_SoSyntheticKeysAreNeverReused()
    {
        _db.ActiveCdcRuns.Add(new ActiveCdcRunRecord { Id = Guid.NewGuid(), EnvironmentId = "m2lb-dev", IntegrationId = "person", SyntheticPersonPk = 900_007, SyntheticPersonPkControl = 900_008, Status = "Completed", ResultJson = "{}" });
        await _db.SaveChangesAsync();
        var state = new LocalDataResetState(StatePath);
        var (coordinator, _, _, _) = Build(new FakeDatabaseReset(), state);

        await coordinator.ResetAsync();
        _db.ActiveCdcRuns.RemoveRange(_db.ActiveCdcRuns); // what the real database reset does
        await _db.SaveChangesAsync();

        Assert.Equal(900_008, state.CdcPersonPkFloor("m2lb-dev"));
        var dbName = Guid.NewGuid().ToString();
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName))
            .AddSingleton(state)
            .BuildServiceProvider();
        var store = new ActiveCdcRunStore(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ActiveCdcRunStore>.Instance);
        Assert.Equal(900_008, await store.MaxPersonPkAsync("m2lb-dev", 900_000, 999_999, default));
        Assert.Null(await store.MaxPersonPkAsync("other-env", 900_000, 999_999, default));
    }

    private static WorkspacePersistenceController Controller(LocalDataResetState state, Mock<IWorkspacePersistenceService> service)
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(state).BuildServiceProvider() };
        return new WorkspacePersistenceController(service.Object, NullLogger<WorkspacePersistenceController>.Instance) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Fact]
    public async Task AutoSave_FromBeforeTheLastReset_IsRefused_AndCreatesNothing()
    {
        var state = new LocalDataResetState(StatePath);
        state.Advance(DateTimeOffset.UtcNow, new Dictionary<string, int>());
        var service = new Mock<IWorkspacePersistenceService>(MockBehavior.Strict);
        var controller = Controller(state, service);

        var stale = await controller.AutoSave(new WorkspacePersistenceController.AutoSaveRequest { ProjectName = "m2lb", ResetEpoch = 0 });
        var missing = await controller.AutoSave(new WorkspacePersistenceController.AutoSaveRequest { ProjectName = "m2lb" });
        var saveCurrent = await controller.SaveCurrent(new WorkspacePersistenceController.SaveRequest { Name = "old", ResetEpoch = 0 });

        Assert.Equal(409, Assert.IsType<ConflictObjectResult>(stale.Result).StatusCode);
        Assert.IsType<ConflictObjectResult>(missing.Result);
        Assert.IsType<ConflictObjectResult>(saveCurrent.Result);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AutoSave_WithTheCurrentEpoch_IsAccepted()
    {
        var state = new LocalDataResetState(StatePath);
        state.Advance(DateTimeOffset.UtcNow, new Dictionary<string, int>());
        var service = new Mock<IWorkspacePersistenceService>();
        service.Setup(s => s.AutoSaveAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<List<WorkspaceArtifactDto>>(), It.IsAny<string?>()))
            .ReturnsAsync(new SavedWorkspace { Id = Guid.NewGuid(), Name = "Auto" });
        var controller = Controller(state, service);

        var result = await controller.AutoSave(new WorkspacePersistenceController.AutoSaveRequest { ProjectName = "paymenthub", ResetEpoch = 1 });

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [Fact]
    public async Task AutoSave_WithNothingToSave_AfterAReset_CreatesNoWorkspace()
    {
        var state = new LocalDataResetState(StatePath);
        state.Advance(DateTimeOffset.UtcNow, new Dictionary<string, int>());
        var service = new Mock<IWorkspacePersistenceService>(MockBehavior.Strict);
        service.Setup(s => s.GetCurrentWorkspaceIdAsync()).ReturnsAsync((Guid?)null);
        var controller = Controller(state, service);

        var result = await controller.AutoSave(new WorkspacePersistenceController.AutoSaveRequest { ProjectName = "", ResetEpoch = 1, SddLifecycleJson = "{}" });

        Assert.IsType<NoContentResult>(result.Result);
        service.Verify(s => s.AutoSaveAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<List<WorkspaceArtifactDto>>(), It.IsAny<string?>()), Times.Never);
    }
}
