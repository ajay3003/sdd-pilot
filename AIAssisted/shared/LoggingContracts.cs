namespace BirkNext.Logging;

/// <summary>
/// 2026-12-11 (user: «Add new menu for logging in BirkNext where I can set info, warning, debug etc» · «This new menu item page should be used to
/// watch unattended problem and other issues in birknext»): System Settings → Logging. The backend's log levels change while it runs (no restart):
/// one default level and one level per area. An area is a set of logger category prefixes («BirkNext.Api.Services.BrowserAuthentication»); the
/// longest matching prefix decides, so «Microsoft.EntityFrameworkCore» (Database) wins over «Microsoft» (Framework).
/// </summary>
public static class LogLevelNames
{
    public const string Trace = "Trace";
    public const string Debug = "Debug";
    public const string Information = "Information";
    public const string Warning = "Warning";
    public const string Error = "Error";
    public const string Critical = "Critical";
    public const string None = "None";

    /// <summary>Most detailed first.</summary>
    public static IReadOnlyList<string> All { get; } = [Trace, Debug, Information, Warning, Error, Critical, None];

    /// <summary>0 = Trace … 6 = None; -1 for an unknown name.</summary>
    public static int Rank(string? level) => level is null ? -1 : All.ToList().FindIndex(l => l.Equals(level, StringComparison.OrdinalIgnoreCase));

    public static bool IsKnown(string? level) => Rank(level) >= 0;

    /// <summary>The canonical spelling of a known level name, or null.</summary>
    public static string? Normalize(string? level) => Rank(level) is var r and >= 0 ? All[r] : null;

    /// <summary>What a level shows, in plain words.</summary>
    public static string Describe(string level) => Normalize(level) switch
    {
        Trace => "Everything, step by step (very much text)",
        Debug => "Details for finding a problem",
        Information => "What happens (normal)",
        Warning => "Only what may be wrong",
        Error => "Only errors",
        Critical => "Only failures that stop BirkNext",
        None => "Nothing",
        _ => level,
    };
}

/// <summary>One area of BirkNext whose level can be set on its own.</summary>
public sealed record LogArea(string Id, string Name, string Description, IReadOnlyList<string> Prefixes);

public static class LogAreas
{
    public const string UnattendedLogin = "unattended-login";
    public const string AttendedSignIn = "attended-sign-in";
    public const string Discovery = "discovery";
    public const string ApiTesting = "api-testing";
    public const string GitImports = "git-imports";
    public const string Database = "database";
    public const string Framework = "framework";

    public static IReadOnlyList<LogArea> All { get; } =
    [
        new(UnattendedLogin, "Unattended login", "The hidden browser sign-in: each screen, action and why it stopped.",
            ["BirkNext.Api.Services.BrowserAuthentication", "BirkNext.Api.Controllers.BrowserAuthenticationController"]),
        new(AttendedSignIn, "Attended sign-in & proxy", "The dedicated Edge browser, the local HTTPS proxy and the captured calls.",
            ["BirkNext.Api.Services.AuthenticatedReview", "BirkNext.Api.Services.LocalHttpsProxy", "BirkNext.Api.Services.ManagedEdge",
             "BirkNext.Api.Services.RuntimeAuthentication", "BirkNext.Api.Controllers.LocalHttpsProxyController", "BirkNext.Api.Controllers.AuthenticatedReviewController"]),
        new(Discovery, "Discovery", "Target Environment detection and the browser companion (Browser Discovery).",
            ["BirkNext.Api.Services.TargetEnvironmentDetection", "BirkNext.Api.Services.BrowserCompanion", "BirkNext.Api.Controllers.BrowserCompanionController",
             "BirkNext.Api.Controllers.EndpointDiscoveryHistoryController"]),
        new(ApiTesting, "API Quality Review & testplan runs", "API cases, contract tests, performance tests and their results.",
            ["BirkNext.Api.Services.ApiQuality", "BirkNext.Api.Services.ContractTesting", "BirkNext.Api.Services.ExecutionEvidence",
             "BirkNext.Api.Services.TestPlanning", "BirkNext.Api.Services.PerformanceTests"]),
        new(GitImports, "Git sources & imports", "Git Sources, project imports and Project Sources.",
            ["BirkNext.Api.Services.GitSources", "BirkNext.Api.Services.ProjectImport", "BirkNext.Api.Services.ProjectSources"]),
        new(Database, "Database", "BirkNext's own database (PostgreSQL / Entity Framework).",
            ["BirkNext.Api.Services.Persistence", "Microsoft.EntityFrameworkCore", "Npgsql"]),
        new(Framework, "ASP.NET Core / framework", "The web server and .NET itself (requests, hosting, HTTP clients).",
            ["Microsoft", "System"]),
    ];

    public static LogArea? Find(string? id) => All.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The area a logger category belongs to (longest matching prefix), or null for «Other».</summary>
    public static LogArea? Of(string? category)
    {
        if (string.IsNullOrEmpty(category)) return null;
        LogArea? best = null;
        var bestLength = -1;
        foreach (var area in All)
            foreach (var prefix in area.Prefixes)
                if (prefix.Length > bestLength && (category.Equals(prefix, StringComparison.Ordinal) || category.StartsWith(prefix + ".", StringComparison.Ordinal)))
                {
                    best = area;
                    bestLength = prefix.Length;
                }
        return best;
    }
}

/// <summary>The saved log levels: a default and, per area id, its own level (an area without one follows the default).</summary>
public sealed record LoggingSettings
{
    public string DefaultLevel { get; init; } = LogLevelNames.Information;
    public Dictionary<string, string> AreaLevels { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>2026-12-11 (user: «retention period--in seeding it should be 2 days»): stored log entries older than this are deleted.</summary>
    public int RetentionDays { get; init; } = LoggingRetention.SeededDays;
    public DateTimeOffset? SeededAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }

    /// <summary>The level in force for an area: its own, or the default.</summary>
    public string LevelOf(string areaId) => AreaLevels.TryGetValue(areaId, out var level) && LogLevelNames.IsKnown(level) ? LogLevelNames.Normalize(level)! : DefaultLevel;

    /// <summary>Null when valid; otherwise what is wrong, in a sentence.</summary>
    public string? Problem()
    {
        if (RetentionDays is < LoggingRetention.MinDays or > LoggingRetention.MaxDays)
            return $"Keep logs for {LoggingRetention.MinDays}–{LoggingRetention.MaxDays} days (not {RetentionDays}).";
        if (!LogLevelNames.IsKnown(DefaultLevel)) return $"«{DefaultLevel}» is not a log level. Use one of {string.Join(", ", LogLevelNames.All)}.";
        foreach (var (area, level) in AreaLevels)
        {
            if (LogAreas.Find(area) is null) return $"«{area}» is not a logging area.";
            if (!LogLevelNames.IsKnown(level)) return $"«{level}» is not a log level for {LogAreas.Find(area)!.Name}.";
        }
        return null;
    }
}

public static class LoggingRetention
{
    public const int SeededDays = 2;
    public const int MinDays = 1;
    public const int MaxDays = 90;
}

/// <summary>What the database holds: stored entries, the oldest one, the retention, and entries not stored (database unreachable or queue full).</summary>
public sealed record LogStoreStats(long Stored, DateTimeOffset? Oldest, int RetentionDays, long Dropped, int Waiting, bool DatabaseAvailable, string? Problem);

/// <summary>One line of the live log. <see cref="Id"/> grows by one per entry, so a reader asks only for what came after its last id.</summary>
public sealed record LogEntryView(long Id, DateTimeOffset Time, string Level, string Category, string? Area, string Message, string? Exception, int? EventId);

/// <summary>A page of the live log, newest first. <see cref="LastId"/> is the newest id BirkNext holds (the next poll's «after»).</summary>
public sealed record LogEntriesPage(IReadOnlyList<LogEntryView> Entries, long LastId, int Held, int Capacity)
{
    /// <summary>«database» (stored entries) or «memory» (the database could not be read; the last entries in memory).</summary>
    public string Source { get; init; } = "memory";
}

/// <summary>The last unattended login run's trace (System Settings → Logging → Unattended login trace): its lines and screenshots.</summary>
public sealed record UnattendedLoginTraceView(bool Exists, DateTimeOffset? WrittenAt, IReadOnlyList<string> Lines, IReadOnlyList<string> Images,
    IReadOnlyList<string> FailureLines)
{
    /// <summary>2026-12-14: how BirkNext signed in, persisted with the trace as structured fields; null for a trace written before they were
    /// recorded («not recorded in this run»).</summary>
    public BirkNext.BrowserAuthentication.UnattendedRunFacts? Run { get; init; }
    /// <summary>2026-12-14: the run's outcome (an <see cref="BirkNext.BrowserAuthentication.UnattendedLoginOutcome"/> name), with the facts;
    /// null for an older trace.</summary>
    public string? Outcome { get; init; }
    /// <summary>2026-12-14: the run was «Validate with a visible window» (a comparison: the saved validation is unchanged).</summary>
    public bool Comparison { get; init; }
    /// <summary>2026-12-14 (BirkNext run from a read-only shared folder): «The trace could not be saved: reason (folder: path)» when this BirkNext's
    /// last run could not write its trace here; null when it could. Lines shown with it belong to an earlier run.</summary>
    public string? SaveProblem { get; init; }
    /// <summary>2026-12-14: the folder «Last run» reads.</summary>
    public string? Folder { get; init; }

    /// <summary>The run did not sign in (or its outcome is not known while it left a failure screen): «Last run» opens by itself.</summary>
    public bool Failed => Outcome is { Length: > 0 } o ? o != nameof(BirkNext.BrowserAuthentication.UnattendedLoginOutcome.Succeeded) : FailureLines.Count > 0;
}

/// <summary>2026-12-14: what the facts file next to the trace holds (written by the run, read by «Last run»).</summary>
public sealed record UnattendedTraceFacts(string Outcome, BirkNext.BrowserAuthentication.UnattendedRunFacts Run, bool Comparison = false);

public static class UnattendedTraceFiles
{
    public const string TraceFile = "last-run-trace.txt";
    public const string FailureFile = "last-failure-windows.txt";
    /// <summary>2026-12-14: the run's structured facts (JSON), written with <see cref="TraceFile"/>.</summary>
    public const string FactsFile = "last-run-facts.json";

    /// <summary>Only BirkNext's own screenshot names: step-NN.png and last-failure-N.png (nothing else, no path).</summary>
    public static bool IsImageName(string? name) =>
        name is not null && System.Text.RegularExpressions.Regex.IsMatch(name, @"\A(step-[0-9]{2}|last-failure-[0-9]{1,3})\.png\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
