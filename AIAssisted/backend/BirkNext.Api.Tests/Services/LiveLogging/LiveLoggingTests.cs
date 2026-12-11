using BirkNext.Api.Controllers;
using BirkNext.Api.Data.ApplicationLog;
using BirkNext.Api.Services.LiveLogging;
using BirkNext.Api.Services.LocalDataReset;
using BirkNext.Api.Services.Seeding;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.Logging;
using BirkNext.Maintenance;
using BirkNext.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Serilog;
using Serilog.Events;
using Xunit;

namespace BirkNext.Api.Tests.Services.LiveLogging;

/// <summary>
/// 2026-12-11 System Settings → Logging: levels change at runtime per area (no restart), the memory buffer and the database store answer the
/// Live log the same way, the seed is Information / Debug for the unattended login / Warning for the framework / 2 days, retention deletes old
/// entries, the writer never throws when the database is down (and counts what it had to drop), the migration applies, trace screenshots are
/// served by name only, and only «Reset everything» may delete the stored logs.
/// </summary>
public sealed class LiveLoggingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("birknext-logging-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static (ILogger Logger, LogRingBuffer Buffer) Logger(LogLevelControl control)
    {
        var buffer = new LogRingBuffer(100);
        return (control.Configure(new LoggerConfiguration()).WriteTo.Sink(buffer).CreateLogger(), buffer);
    }

    [Fact]
    public void An_area_level_changes_at_runtime_and_the_longest_prefix_wins()
    {
        var control = new LogLevelControl("Information");
        var (logger, buffer) = Logger(control);
        var unattended = logger.ForContext(Serilog.Core.Constants.SourceContextPropertyName, "BirkNext.Api.Services.BrowserAuthentication.UnattendedLogin");
        var aspnet = logger.ForContext(Serilog.Core.Constants.SourceContextPropertyName, "Microsoft.AspNetCore.Routing");

        unattended.Debug("hidden before");
        control.Apply(new LoggingSettings
        {
            DefaultLevel = "Information",
            AreaLevels = new(StringComparer.OrdinalIgnoreCase) { ["unattended-login"] = "Debug", ["framework"] = "Warning" },
        }).Should().BeNull();
        unattended.Debug("shown after");
        aspnet.Information("framework chatter");
        aspnet.Warning("framework warning");

        buffer.Query().Entries.Select(e => e.Message).Should().Equal("framework warning", "shown after");
        buffer.Query().Entries.Last().Area.Should().Be("unattended-login");
        control.LevelOf("unattended-login").Should().Be(LogEventLevel.Debug);

        control.Apply(control.Current with { DefaultLevel = "None", AreaLevels = new(StringComparer.OrdinalIgnoreCase) }).Should().BeNull();
        unattended.Fatal("nothing at None");
        buffer.Query().Entries.Should().HaveCount(2, "None silences everything");
    }

    [Fact]
    public void Unknown_levels_areas_and_retention_outside_1_to_90_are_refused()
    {
        var control = new LogLevelControl();
        control.Apply(new LoggingSettings { DefaultLevel = "Loud" }).Should().NotBeNull();
        control.Apply(new LoggingSettings { AreaLevels = new(StringComparer.OrdinalIgnoreCase) { ["nowhere"] = "Debug" } }).Should().NotBeNull();
        control.Apply(new LoggingSettings { RetentionDays = 0 }).Should().NotBeNull();
        control.Apply(new LoggingSettings { RetentionDays = 91 }).Should().NotBeNull();
        control.Apply(new LoggingSettings { RetentionDays = 90 }).Should().BeNull();
    }

    [Fact]
    public void The_ring_buffer_keeps_the_newest_filters_and_reads_after_an_id()
    {
        var buffer = new LogRingBuffer(3);
        var now = DateTimeOffset.UtcNow;
        buffer.Add(now, "Debug", "BirkNext.Api.Services.GitSources.X", "one");
        buffer.Add(now, "Warning", "BirkNext.Api.Services.GitSources.X", "two");
        buffer.Add(now, "Error", "Some.Other", "three boom");
        var fourth = buffer.Add(now, "Information", "Microsoft.Hosting", "four");

        var all = buffer.Query();
        all.Entries.Select(e => e.Message).Should().Equal("four", "three boom", "two");
        all.LastId.Should().Be(fourth.Id);
        buffer.Query(minLevel: "Warning").Entries.Select(e => e.Message).Should().Equal("three boom", "two");
        buffer.Query(area: "git-imports").Entries.Select(e => e.Message).Should().Equal("two");
        buffer.Query(area: "other").Entries.Select(e => e.Message).Should().Equal("three boom");
        buffer.Query(search: "BOOM").Entries.Should().ContainSingle();
        buffer.Query(after: fourth.Id - 1).Entries.Select(e => e.Message).Should().Equal("four");
        buffer.Clear();
        buffer.Query().Entries.Should().BeEmpty();
    }

    [Fact]
    public void Every_entry_is_also_queued_for_the_database_and_the_queue_drops_the_oldest_when_full()
    {
        var queue = new LogWriteQueue(2);
        var buffer = new LogRingBuffer(10) { Persist = queue };
        for (var i = 0; i < 5; i++) buffer.Add(DateTimeOffset.UtcNow, "Information", "C", $"m{i}");
        queue.Count.Should().Be(2);
        queue.Dropped.Should().Be(3);
        queue.Take(10).Select(e => e.Message).Should().Equal("m3", "m4");

        using (LogWriteQueue.Suppress()) buffer.Add(DateTimeOffset.UtcNow, "Information", "C", "the writer's own");
        queue.Count.Should().Be(0, "the writer never logs its own writes into the store");
    }

    [Fact]
    public async Task The_seed_is_Information_Debug_for_unattended_Warning_for_framework_and_2_days_and_stays_editable()
    {
        var store = new LoggingSettingsStore(_dir);
        var control = new LogLevelControl();
        var source = new LoggingSeedSource(store, control);

        source.Ensure();
        var seeded = store.Load()!;
        seeded.DefaultLevel.Should().Be("Information");
        seeded.AreaLevels.Should().BeEquivalentTo(new Dictionary<string, string> { ["unattended-login"] = "Debug", ["framework"] = "Warning" });
        seeded.RetentionDays.Should().Be(2).And.Be(LoggingRetention.SeededDays);
        control.Current.RetentionDays.Should().Be(2);
        control.LevelOf("unattended-login").Should().Be(LogEventLevel.Debug);

        store.Save(seeded with { DefaultLevel = "Warning", RetentionDays = 14, AreaLevels = new(StringComparer.OrdinalIgnoreCase) });
        new LoggingSeedSource(store, new LogLevelControl()).Ensure();
        store.Load()!.RetentionDays.Should().Be(14, "the seed is applied once: an edit survives the next start");

        var set = (await source.SetsAsync(new SeedScope(), default)).Single();
        set.Source.Should().Be(SeedSources.Logging);
        set.Edited.Should().BeGreaterThan(0);
        set.Missing.Should().Be(2, "both seeded area levels were removed");

        (await source.RunAsync(LoggingSeedSource.Key, SeedAction.RestoreMissing, new SeedScope(), "tester", default))!.Count.Should().Be(2);
        store.Load()!.Should().Match<LoggingSettings>(s => s.RetentionDays == 14 && s.DefaultLevel == "Warning" && s.AreaLevels.Count == 2, "restore adds back only what is missing");

        await source.RunAsync(LoggingSeedSource.Key, SeedAction.ResetToDefault, new SeedScope(), "tester", default);
        store.Load()!.Should().Match<LoggingSettings>(s => s.RetentionDays == 2 && s.DefaultLevel == "Information");
    }

    [Fact]
    public async Task Retention_deletes_only_entries_older_than_the_period()
    {
        await using var db = InMemory();
        var now = DateTimeOffset.UtcNow;
        db.Entries.AddRange(
            LogStore.ToRecord(new LogEntryView(0, now.AddDays(-3), "Information", "C", null, "old", null, null)),
            LogStore.ToRecord(new LogEntryView(0, now.AddDays(-1), "Warning", "C", null, "recent", null, null)),
            LogStore.ToRecord(new LogEntryView(0, now, "Error", "C", "discovery", "now", null, null)));
        await db.SaveChangesAsync();

        (await LogStore.DeleteExpiredAsync(db, 2, now, default)).Should().Be(1);
        db.Entries.Select(e => e.Message).Should().BeEquivalentTo("recent", "now");
        var page = await LogStore.QueryAsync(db, "Warning", null, null, 0, 100, default);
        page.Entries.Select(e => e.Message).Should().Equal("now", "recent");
        page.Source.Should().Be("database");
        (await LogStore.QueryAsync(db, null, "discovery", null, 0, 100, default)).Entries.Should().ContainSingle();
        (await LogStore.StatsAsync(db, default)).Stored.Should().Be(2);
        (await LogStore.DeleteAllAsync(db, default)).Should().Be(2);
    }

    [Fact]
    public async Task The_writer_saves_in_batches_and_never_throws_when_the_database_is_down()
    {
        var name = Guid.NewGuid().ToString("N");
        var working = Services(o => o.UseInMemoryDatabase(name));
        var queue = new LogWriteQueue(100);
        for (var i = 0; i < 5; i++) queue.Enqueue(new LogEntryView(0, DateTimeOffset.UtcNow, "Information", "C", null, $"m{i}", null, null));
        var writer = new LogDatabaseWriter(queue, new LogLevelControl(), working.GetRequiredService<IServiceScopeFactory>());
        (await writer.FlushAsync(default)).Should().Be(5);
        using (var scope = working.CreateScope()) scope.ServiceProvider.GetRequiredService<ApplicationLogDbContext>().Entries.Count().Should().Be(5);

        var down = Services(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1;Pooling=false"));
        var small = new LogWriteQueue(3);
        for (var i = 0; i < 3; i++) small.Enqueue(new LogEntryView(0, DateTimeOffset.UtcNow, "Error", "C", null, $"e{i}", null, null));
        var failing = new LogDatabaseWriter(small, new LogLevelControl(), down.GetRequiredService<IServiceScopeFactory>());

        var act = async () => await failing.FlushAsync(default);
        (await act.Should().NotThrowAsync()).Subject.Should().Be(0);
        failing.LastProblem.Should().Contain("could not be saved");
        for (var i = 0; i < 3; i++) small.Enqueue(new LogEntryView(0, DateTimeOffset.UtcNow, "Error", "C", null, $"f{i}", null, null));
        await failing.FlushAsync(default);
        small.Dropped.Should().BeGreaterThan(0, "beyond the queue's capacity the oldest waiting entries are dropped and counted");
        (await failing.CleanupAsync(default)).Should().Be(0, "cleanup does not throw either");
    }

    [Fact]
    public async Task The_application_log_migration_applies_to_a_fresh_database()
    {
        var database = TestPostgres.TemporaryName("birknext_app_log");
        var admin = TestPostgres.Admin();
        var target = TestPostgres.Temporary(database).ConnectionString;
        await Execute(admin.ConnectionString, $"CREATE DATABASE \"{database}\"");
        try
        {
            var builder = new DbContextOptionsBuilder<ApplicationLogDbContext>();
            ApplicationLogDbContext.Configure(builder, target);
            await using var db = new ApplicationLogDbContext(builder.Options);
            await BirkNext.Api.Data.DatabaseMigrationLock.MigrateAsync(db);
            (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();

            db.Entries.Add(LogStore.ToRecord(new LogEntryView(0, DateTimeOffset.UtcNow.AddDays(-5), "Warning", "C", "database", new string('x', 9_000), null, 7)));
            db.Entries.Add(LogStore.ToRecord(new LogEntryView(0, DateTimeOffset.UtcNow, "Error", "C", null, "kept", null, null)));
            await db.SaveChangesAsync();
            (await LogStore.QueryAsync(db, null, null, "KEPT", 0, 10, default)).Entries.Should().ContainSingle("search ignores case");
            (await LogStore.DeleteExpiredAsync(db, 2, DateTimeOffset.UtcNow, default)).Should().Be(1);
            (await LogStore.StatsAsync(db, default)).Stored.Should().Be(1);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(admin.ConnectionString, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    [Theory]
    [InlineData("step-01.png", true)]
    [InlineData("step-12.png", true)]
    [InlineData("last-failure-3.png", true)]
    [InlineData("../step-01.png", false)]
    [InlineData("..\\secrets.png", false)]
    [InlineData("step-1.png", false)]
    [InlineData("step-01.png\n", false)]
    [InlineData("cookies.json", false)]
    [InlineData("STEP-01.PNG", false)]
    public void Only_trace_screenshot_names_are_served(string name, bool allowed) => UnattendedTraceFiles.IsImageName(name).Should().Be(allowed);

    [Fact]
    public void The_trace_lists_lines_and_screenshots_and_says_when_nothing_ran()
    {
        LoggingController.ReadTrace(System.IO.Path.Combine(_dir, "missing")).Exists.Should().BeFalse();
        File.WriteAllLines(System.IO.Path.Combine(_dir, UnattendedTraceFiles.TraceFile), ["01 email", "02 password"]);
        File.WriteAllBytes(System.IO.Path.Combine(_dir, "step-02.png"), [1]);
        File.WriteAllBytes(System.IO.Path.Combine(_dir, "last-failure-1.png"), [1]);
        File.WriteAllBytes(System.IO.Path.Combine(_dir, "step-01.png"), [1]);
        File.WriteAllBytes(System.IO.Path.Combine(_dir, "other.png"), [1]);

        var trace = LoggingController.ReadTrace(_dir);
        trace.Exists.Should().BeTrue();
        trace.Lines.Should().Equal("01 email", "02 password");
        trace.Images.Should().Equal("step-01.png", "step-02.png", "last-failure-1.png");
    }

    [Theory]
    [InlineData(DataResetMode.FullPreserveProtected)]
    [InlineData(DataResetMode.ProjectDataKeepSettings)]
    [InlineData(DataResetMode.DeliveryManagement)]
    public async Task Only_Reset_everything_may_delete_the_stored_logs(DataResetMode mode)
    {
        var service = new DataResetService(null!, null!, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<DataResetService>.Instance);
        var result = await service.ResetAsync(new DataResetRequest(mode, "CONFIRM") { RemoveLogs = true }, default);
        result.Status.Should().Be("Refused");
        result.Message.Should().Contain("Reset everything").And.Contain("Nothing was deleted");
        DataResetService.LogsKept.Should().Contain("always kept", "the logging settings are never reset");
    }

    private static ApplicationLogDbContext InMemory() =>
        new(new DbContextOptionsBuilder<ApplicationLogDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);

    private static ServiceProvider Services(Action<DbContextOptionsBuilder> configure)
    {
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationLogDbContext>(configure);
        return services.BuildServiceProvider();
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
