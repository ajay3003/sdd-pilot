using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BirkNext.Dependencies;

// 2026-12-08 «files only» (the user: «Dont call Azure DevOps.. Use files»): what Renovate reported in one run, read from its log file — the pipeline's
// renovate-output.log or a downloaded run log. It gives REN cases facts the rules file cannot (did the run finish, which branches and PRs, which
// updates, did the post-upgrade tasks run). Never a result: the tester still checks the PR and records it. Nothing is fetched or sent.

public enum RenovateLogFormat { Json, Text, NotRenovate }

public sealed record RenovateLogUpgrade(string DepName, string? CurrentVersion, string? NewVersion, string? UpdateType, string? PackageFile);

public sealed record RenovateLogBranch(string BranchName, int? PrNo, string? PrTitle, string? Result, List<RenovateLogUpgrade> Upgrades)
{
    public List<string> UpdateTypes => [.. Upgrades.Select(u => u.UpdateType).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
}

public sealed record RenovateLogReport
{
    public RenovateLogFormat Format { get; init; }
    public List<string> Repositories { get; init; } = [];
    public string? RenovateVersion { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    /// <summary>«Repository finished» was logged: the run reached its end.</summary>
    public bool Finished { get; init; }
    public int ErrorCount { get; init; }
    public int WarningCount { get; init; }
    /// <summary>The first error messages (redacted, shortened).</summary>
    public List<string> Errors { get; init; } = [];
    public List<RenovateLogBranch> Branches { get; init; } = [];
    /// <summary>Lines about post-upgrade tasks (redacted, shortened): the version bump in Directory.Build.props runs as one.</summary>
    public List<string> PostUpgrade { get; init; } = [];
    public int Lines { get; init; }
}

/// <summary>What the log says for one linked case.</summary>
public sealed record RenovateLogFact(RuleCheckTopic Topic, RuleCheckTone Tone, string Answer, List<string> Details);

/// <summary>2026-12-08: attach the log's facts for one linked case. The backend reads the log again itself; the browser's reading is not trusted.</summary>
public sealed record RenovateLogAttachRequest(string Repository, Guid PlanId, string CaseId, string? ProjectKey, string FileName, string Log);

public static class RenovateLogReader
{
    public const long MaxBytes = 20 * 1024 * 1024;
    public const string EvidenceLabel = "Bevis fra Renovate-logg";
    public const string EvidenceOnly = "From the Renovate log file you chose: it shows what Renovate reported in that run, not what the pull request contains. You still check the PR and record the result.";
    private const int MaxListed = 10;
    private const int MaxMessage = 300;

    private static readonly Regex Header = new(@"^\s*(TRACE|DEBUG|INFO|WARN|ERROR|FATAL):\s?(.*)$", RegexOptions.Compiled);
    private static readonly Regex Stamp = new(@"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?Z) ", RegexOptions.Compiled);
    private static readonly Regex Context = new(@"\(([^()]*=[^()]*)\)\s*$", RegexOptions.Compiled);
    private static readonly Regex Secret = new(@"(?i)\b(token|password|passwd|secret|apikey|api_key|authorization|bearer)(\s*[=:]\s*|\s+)(""?)[^\s""',;)]+", RegexOptions.Compiled);
    private static readonly Regex UrlCredentials = new(@"://[^/\s:@]+:[^/\s@]+@", RegexOptions.Compiled);

    /// <summary>Hides credentials a log line may carry (Renovate redacts its own secrets; a pipeline wrapper may not).</summary>
    public static string Redact(string text)
    {
        var redacted = UrlCredentials.Replace(text, "://***@");
        redacted = Secret.Replace(redacted, m => $"{m.Groups[1].Value}{m.Groups[2].Value}{m.Groups[3].Value}***");
        return redacted.Length > MaxMessage ? redacted[..MaxMessage] + " …" : redacted;
    }

    public static RenovateLogReport Read(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var json = lines.Select(l => Stamp.Replace(l.Trim(), "")).Where(l => l.StartsWith('{')).Take(20).Any(l => l.Contains("\"msg\"", StringComparison.Ordinal));
        var acc = new Accumulator();
        if (json) ReadJson(lines, acc); else ReadText(lines, acc);
        var renovate = acc.Messages > 0 && (acc.Seen || acc.Repositories.Count > 0 || acc.Branches.Count > 0);
        return new RenovateLogReport
        {
            Format = !renovate ? RenovateLogFormat.NotRenovate : json ? RenovateLogFormat.Json : RenovateLogFormat.Text,
            Repositories = [.. acc.Repositories],
            RenovateVersion = acc.Version,
            StartedAt = acc.Started,
            FinishedAt = acc.Finished,
            Finished = acc.RepositoryFinished,
            ErrorCount = acc.Errors,
            WarningCount = acc.Warnings,
            Errors = acc.ErrorMessages,
            Branches = [.. acc.Branches.Values.OrderBy(b => b.BranchName, StringComparer.OrdinalIgnoreCase)],
            PostUpgrade = acc.PostUpgrade,
            Lines = lines.Length,
        };
    }

    private sealed class Accumulator
    {
        public readonly SortedSet<string> Repositories = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, RenovateLogBranch> Branches = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> ErrorMessages = [];
        public readonly List<string> PostUpgrade = [];
        public string? Version;
        public DateTimeOffset? Started, Finished;
        public bool RepositoryFinished, Seen;
        public int Errors, Warnings, Messages;

        public void Add(string level, string message, JsonObject? meta, DateTimeOffset? time)
        {
            Messages++;
            if (time is { } t) { Started ??= t; Finished = t; }
            if (meta?["repository"]?.GetValueKind() == JsonValueKind.String) Repositories.Add(meta["repository"]!.GetValue<string>());
            if (Str(meta, "renovateVersion") is { } version) Version ??= version;
            if (message.StartsWith("Repository started", StringComparison.Ordinal) || message.StartsWith("Renovate started", StringComparison.Ordinal)
                || message.Contains("Branch summary", StringComparison.Ordinal) || message.StartsWith("Repository finished", StringComparison.Ordinal)) Seen = true;
            if (message.StartsWith("Repository finished", StringComparison.Ordinal)) RepositoryFinished = true;
            if (level is "ERROR" or "FATAL")
            {
                Errors++;
                if (ErrorMessages.Count < MaxListed) ErrorMessages.Add(Redact(message + (Str(meta, "err") is { } err ? $" — {err}" : "")));
            }
            else if (level == "WARN") Warnings++;
            if ((message.Contains("post-upgrade", StringComparison.OrdinalIgnoreCase) || message.Contains("postUpgradeTasks", StringComparison.OrdinalIgnoreCase))
                && PostUpgrade.Count < MaxListed)
                PostUpgrade.Add(Redact(message + (Str(meta, "cmd") is { } cmd ? $": {cmd}" : "")));
            if (meta?["branchesInformation"] is JsonArray branches) ReadBranches(branches);
            if (message.StartsWith("PR created", StringComparison.Ordinal) && Str(meta, "branch") is { } branch)
            {
                var pr = Int(meta, "pr");
                var title = Str(meta, "prTitle");
                Branches[branch] = Branches.TryGetValue(branch, out var known)
                    ? known with { PrNo = known.PrNo ?? pr, PrTitle = known.PrTitle ?? title }
                    : new RenovateLogBranch(branch, pr, title, "pr-created", []);
            }
        }

        private void ReadBranches(JsonArray branches)
        {
            foreach (var b in branches.OfType<JsonObject>())
            {
                if (Str(b, "branchName") is not { } name) continue;
                var upgrades = (b["upgrades"] as JsonArray ?? []).OfType<JsonObject>().Select(u => new RenovateLogUpgrade(
                    Str(u, "depName") ?? Str(u, "packageName") ?? "?",
                    Str(u, "currentVersion") ?? Str(u, "currentValue"),
                    Str(u, "newVersion") ?? Str(u, "newValue"),
                    Str(u, "updateType"), Str(u, "packageFile"))).ToList();
                Branches[name] = new RenovateLogBranch(name, Int(b, "prNo"), Str(b, "prTitle"), Str(b, "result"), upgrades);
            }
        }
    }

    private static string? Str(JsonObject? o, string key) =>
        o?[key] is JsonValue v && v.GetValueKind() is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;

    private static int? Int(JsonObject? o, string key) =>
        o?[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<int>(out var n) ? n
        : Str(o, key) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : null;

    private static string LevelName(JsonNode? level) => level?.GetValueKind() == JsonValueKind.Number
        ? level.GetValue<int>() switch { >= 60 => "FATAL", >= 50 => "ERROR", >= 40 => "WARN", >= 30 => "INFO", >= 20 => "DEBUG", _ => "TRACE" }
        : level?.ToString().ToUpperInvariant() ?? "INFO";

    /// <summary>LOG_FORMAT=json: one bunyan object per line ({ name, level, msg, time, repository, … }).</summary>
    private static void ReadJson(string[] lines, Accumulator acc)
    {
        foreach (var raw in lines)
        {
            var line = Stamp.Replace(raw.Trim(), "");
            if (!line.StartsWith('{')) continue;
            JsonObject? o;
            try { o = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { continue; }
            if (o?["msg"] is null) continue;
            DateTimeOffset? time = Str(o, "time") is { } t && DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
            acc.Add(LevelName(o["level"]), Str(o, "msg") ?? "", o, time);
        }
    }

    /// <summary>The default text format: « INFO: message (repository=…, branch=…)» followed by indented JSON-like meta lines. A pipeline log may
    /// prefix every line with an ISO timestamp (Azure Pipelines does); that is used as the time.</summary>
    private static void ReadText(string[] lines, Accumulator acc)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var stamp = Stamp.Match(lines[i]);
            var line = stamp.Success ? lines[i][stamp.Length..] : lines[i];
            var header = Header.Match(line);
            if (!header.Success) continue;
            DateTimeOffset? time = stamp.Success && DateTimeOffset.TryParse(stamp.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
            var message = header.Groups[2].Value.Trim();
            var meta = new JsonObject();
            if (Context.Match(message) is { Success: true } context)
            {
                foreach (var pair in context.Groups[1].Value.Split(','))
                    if (pair.Split('=', 2) is [var k, var v] && k.Trim().Length > 0) meta[k.Trim()] = v.Trim();
                message = message[..context.Index].TrimEnd();
            }
            var body = new List<string>();
            while (i + 1 < lines.Length)
            {
                var next = Stamp.Replace(lines[i + 1], "");
                if (next.Length == 0 || Header.IsMatch(next) || !char.IsWhiteSpace(next[0])) break;
                body.Add(next); i++;
            }
            if (body.Count > 0)
            {
                try
                {
                    if (JsonNode.Parse("{" + string.Join("\n", body) + "}") is JsonObject parsed)
                        foreach (var (k, v) in parsed.ToList()) { parsed.Remove(k); meta[k] = v; }
                }
                catch (JsonException) { /* meta that is not JSON (a stack trace): the message alone counts */ }
            }
            acc.Add(header.Groups[1].Value, message, meta, time);
        }
    }

    private static readonly TimeZoneInfo Oslo = FindOslo();
    private static TimeZoneInfo FindOslo()
    {
        foreach (var id in new[] { "Europe/Oslo", "W. Europe Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        return TimeZoneInfo.Utc;
    }

    private static string When(DateTimeOffset t)
    {
        var local = TimeZoneInfo.ConvertTime(t, Oslo);
        return local.ToString("dddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + (Oslo == TimeZoneInfo.Utc ? " UTC" : " (Oslo time)");
    }

    private static string Describe(RenovateLogBranch b) =>
        $"{b.BranchName}{(b.PrNo is { } pr ? $" · PR #{pr}" : "")}{(b.PrTitle is { Length: > 0 } title ? $" «{title}»" : "")}"
        + (b.UpdateTypes.Count > 0 ? $" · {string.Join(" + ", b.UpdateTypes)}" : "")
        + (b.Upgrades.Count > 0 ? $" · {string.Join(", ", b.Upgrades.Take(5).Select(u => $"{u.DepName} {u.CurrentVersion ?? "?"} → {u.NewVersion ?? "?"}"))}{(b.Upgrades.Count > 5 ? $" (+{b.Upgrades.Count - 5})" : "")}" : "");

    /// <summary>What the log answers for a topic; null when the log says nothing about it.</summary>
    public static RenovateLogFact? FactFor(RenovateLogReport log, RuleCheckTopic topic)
    {
        if (log.Format == RenovateLogFormat.NotRenovate) return null;
        var repos = log.Repositories.Count > 0 ? string.Join(", ", log.Repositories) : "the repository";
        switch (topic)
        {
            case RuleCheckTopic.Schedule:
            {
                var details = new List<string>();
                if (log.StartedAt is { } s) details.Add($"Started {When(s)}");
                else details.Add("The log has no times: check the run's start time in the pipeline.");
                if (log.RenovateVersion is { } v) details.Add($"Renovate {v}");
                if (log.WarningCount > 0) details.Add($"{log.WarningCount} warning(s)");
                details.AddRange(log.Errors.Select(e => $"Error: {e}"));
                var (tone, answer) = (log.Finished, log.ErrorCount) switch
                {
                    (true, 0) => (RuleCheckTone.Ok, $"Renovate finished the run for {repos} without errors."),
                    (true, var n) => (RuleCheckTone.Attention, $"Renovate finished the run for {repos}, but logged {n} error(s)."),
                    (false, var n) => (RuleCheckTone.Attention, $"The log does not show «Repository finished»: the run may have stopped early{(n > 0 ? $" ({n} error(s))" : "")}."),
                };
                return new RenovateLogFact(topic, tone, answer, details);
            }
            case RuleCheckTopic.UpdateTypeSplit:
            {
                if (log.Branches.Count == 0)
                    return new RenovateLogFact(topic, RuleCheckTone.Info, "The log names no Renovate branch (no «Branch summary» or «PR created»). It may be logged at DEBUG level only.", []);
                var mixed = log.Branches.Where(b => b.UpdateTypes.Count(t => !t.Equals("lockFileMaintenance", StringComparison.OrdinalIgnoreCase)) > 1).ToList();
                return new RenovateLogFact(topic, mixed.Count > 0 ? RuleCheckTone.Attention : RuleCheckTone.Ok,
                    mixed.Count > 0
                        ? $"{log.Branches.Count} branch(es); {mixed.Count} mix update types: {string.Join(", ", mixed.Select(b => b.BranchName))}."
                        : $"{log.Branches.Count} branch(es), each with one update type.",
                    [.. log.Branches.Select(Describe)]);
            }
            case RuleCheckTopic.MajorUpdates:
            {
                var majors = log.Branches.Where(b => b.UpdateTypes.Contains("major", StringComparer.OrdinalIgnoreCase)).ToList();
                return majors.Count == 0
                    ? new RenovateLogFact(topic, RuleCheckTone.Info, log.Branches.Count == 0 ? "The log names no Renovate branch, so no major update either." : "No major update in this run.", [])
                    : new RenovateLogFact(topic, RuleCheckTone.Info, $"{majors.Count} major update branch(es) in this run.", [.. majors.Select(Describe)]);
            }
            case RuleCheckTopic.AfterUpdate:
            {
                var details = new List<string>(log.PostUpgrade);
                details.AddRange(log.Branches.Where(b => b.Upgrades.Count > 0).Select(Describe));
                return log.PostUpgrade.Count > 0
                    ? new RenovateLogFact(topic, log.ErrorCount > 0 ? RuleCheckTone.Attention : RuleCheckTone.Ok,
                        $"The log mentions post-upgrade tasks {log.PostUpgrade.Count} time(s){(log.ErrorCount > 0 ? $"; {log.ErrorCount} error(s) in the run" : "")}. The new <Version> itself is in the PR's change.", details)
                    : new RenovateLogFact(topic, RuleCheckTone.Info, "The log does not mention post-upgrade tasks. They are logged at DEBUG level: a log with LOG_LEVEL=debug shows them.", details);
            }
            default:
                return null;
        }
    }

    public static string Sha256(string log) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(log))).ToLowerInvariant();

    public static string EvidenceLabelFor(string log) => $"{EvidenceLabel} · {Sha256(log)[..12]}";

    /// <summary>The evidence file for one case (Norwegian frame, the page's English facts quoted). Plain text; never a result.</summary>
    public static string EvidenceText(RenovateLogReport log, RenovateLogFact fact, RuleCheckCase c, string fileName, string sha256, DateTimeOffset now)
    {
        var lines = new List<string>
        {
            "Bevis fra Renovate-logg",
            "",
            $"Testtilfelle: {c.CaseId} {c.Title}",
            $"Testplan: {c.PlanName}",
            $"Hva loggen viser: {fact.Answer}",
        };
        lines.AddRange(fact.Details.Select(d => $"  - {d}"));
        lines.AddRange(
        [
            "",
            $"Loggfil: {Redact(fileName)} · SHA-256 {sha256} · {log.Lines} linjer · {(log.Format == RenovateLogFormat.Json ? "JSON" : "tekst")}",
            $"Repository: {(log.Repositories.Count > 0 ? string.Join(", ", log.Repositories) : "ikke oppgitt i loggen")}",
            $"Lagt ved: {now.ToLocalTime():yyyy-MM-dd HH:mm}",
            "",
            "Dette viser hva Renovate rapporterte i den kjøringen, ikke hva pull requesten inneholder.",
            "Testeren sjekker PR-en og registrerer resultatet selv. Ingen data er hentet fra Azure DevOps.",
        ]);
        return string.Join("\n", lines) + "\n";
    }
}
