using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BirkNext.Api.Data.ApplicationLog;

/// <summary>One stored log entry (System Settings → Logging → Live log). Messages are stored as Serilog wrote them; nothing is added.</summary>
public sealed class LogEntryRecord
{
    public long Id { get; set; }
    public DateTimeOffset Time { get; set; }
    public string Level { get; set; } = "";
    /// <summary>0 = Trace … 5 = Critical: «at this level or above» is one comparison.</summary>
    public short LevelRank { get; set; }
    public string Category { get; set; } = "";
    public string? Area { get; set; }
    public string Message { get; set; } = "";
    public string? Exception { get; set; }
    public int? EventId { get; set; }
}

/// <summary>
/// 2026-12-11 (user: «Logging should be saved in database and in system settings we should have retention period»): BirkNext's own log entries
/// (schema app_log), written in batches by <see cref="BirkNext.Api.Services.LiveLogging.LogDatabaseWriter"/> and deleted after the retention
/// period. Its own EF Core logging is switched off (the writer must never log its own writes).
/// </summary>
public sealed class ApplicationLogDbContext(DbContextOptions<ApplicationLogDbContext> options) : DbContext(options)
{
    public const string Schema = "app_log";
    public const string HistoryTable = "__ef_migrations_history";
    public const int MessageMaxLength = 8_000;
    public const int ExceptionMaxLength = 2_000;

    public DbSet<LogEntryRecord> Entries => Set<LogEntryRecord>();

    public static void Configure(DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(HistoryTable, Schema))
            .UseLoggerFactory(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<LogEntryRecord>(e =>
        {
            e.ToTable("log_entry");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.Time).HasColumnName("time");
            e.Property(x => x.Level).HasColumnName("level").HasMaxLength(12).IsRequired();
            e.Property(x => x.LevelRank).HasColumnName("level_rank");
            e.Property(x => x.Category).HasColumnName("category").HasMaxLength(300).IsRequired();
            e.Property(x => x.Area).HasColumnName("area").HasMaxLength(40);
            e.Property(x => x.Message).HasColumnName("message").HasMaxLength(MessageMaxLength).IsRequired();
            e.Property(x => x.Exception).HasColumnName("exception").HasMaxLength(ExceptionMaxLength);
            e.Property(x => x.EventId).HasColumnName("event_id");
            e.HasIndex(x => x.Time).HasDatabaseName("ix_log_entry_time");
            e.HasIndex(x => new { x.Area, x.Id }).HasDatabaseName("ix_log_entry_area_id");
        });
    }
}

public sealed class ApplicationLogDbContextFactory : IDesignTimeDbContextFactory<ApplicationLogDbContext>
{
    public ApplicationLogDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ApplicationLogDbContext>();
        ApplicationLogDbContext.Configure(options, Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=birknext;Username=birknext;Password=changeme");
        return new ApplicationLogDbContext(options.Options);
    }
}
