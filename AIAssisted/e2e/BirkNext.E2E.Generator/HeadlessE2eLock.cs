using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BirkNext.E2E.Generator;

/// <summary>
/// <c>birknext.lock.json</c> (design section 6): the generator and library versions, flow id → file and test, and a SHA-256 per generated file —
/// the copied library under <c>lib/</c> included. BirkNext compares the repository with it before generating: a file whose hash differs was
/// changed outside BirkNext.
/// </summary>
public sealed record HeadlessE2eLock
{
    public const string FileName = "birknext.lock.json";

    public string GeneratedBy { get; init; } = HeadlessE2eGenerator.Header;
    public string Repository { get; init; } = "";
    public string GeneratorVersion { get; init; } = "";
    public string BirkNextVersion { get; init; } = "";
    public HeadlessE2eLockLibrary Library { get; init; } = new();
    /// <summary>The test packages the generated project references (package → version): xunit.v3, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk.</summary>
    public SortedDictionary<string, string> TestPackages { get; init; } = new(StringComparer.Ordinal);
    public List<HeadlessE2eLockFlow> Flows { get; init; } = [];
    /// <summary>Every generated file outside <c>lib/</c> except this lock file: path → SHA-256 (lowercase hex of the UTF-8 bytes).</summary>
    public SortedDictionary<string, string> Files { get; init; } = new(StringComparer.Ordinal);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string Serialize() => HeadlessE2eGenerator.Lf(JsonSerializer.Serialize(this, Json)) + "\n";

    public static HeadlessE2eLock? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<HeadlessE2eLock>(json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Every file the lock vouches for (tests, data, project, pipeline and the library), path → hash.</summary>
    public IReadOnlyDictionary<string, string> AllFiles() =>
        Files.Concat(Library.Files).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    public static string Hash(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
}

public sealed record HeadlessE2eLockLibrary
{
    public string Name { get; init; } = "BirkNext.E2E.Runtime";
    /// <summary>The library's version and the BirkNext version it was copied from («0.1.0 (BirkNext 2026.12.14)»).</summary>
    public string Version { get; init; } = "";
    public string Path { get; init; } = HeadlessE2eGenerator.LibraryFolder;
    public string Delivery { get; init; } = "Kopiert som kildekode (ingen pakkefeed i første versjon)";
    public SortedDictionary<string, string> Files { get; init; } = new(StringComparer.Ordinal);
}

public sealed record HeadlessE2eLockFlow
{
    public string FlowId { get; init; } = "";
    public string Name { get; init; } = "";
    public string File { get; init; } = "";
    /// <summary>The fully qualified test name, as it appears in TRX («M2lbE2eTests.Flows.BarneprofilTests.Barneprofil»).</summary>
    public string Test { get; init; } = "";
    public string ContentHash { get; init; } = "";
    public List<string> Steps { get; init; } = [];
    /// <summary>«Integrasjon» for an integration flow (run nightly only); not written for read flows.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; init; }
    /// <summary>2026-12-14 (Testflyt): the Technical Testing cases the flow's steps refer to, with the content hash each step was made from.
    /// Not written for a flow without references, so such flows keep their lock bytes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<HeadlessE2eCaseReference>? Cases { get; init; }
}

/// <summary>
/// 2026-12-14 (Testflyt): a step that refers to a Technical Testing case («steg 2 = US51990-01»): the step number, the case's stable id (or its
/// id when it has none), the testplan, and the SHA-256 of the case content the step was made from. A later change to the case makes the flow
/// «Utdatert» in BirkNext; the lock shows which case version the generated test holds.
/// </summary>
public sealed record HeadlessE2eCaseReference
{
    public int Step { get; init; }
    public string CaseId { get; init; } = "";
    public string Plan { get; init; } = "";
    public string ContentHash { get; init; } = "";
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eDriftKind { ChangedOutsideBirkNext, RemovedOutsideBirkNext }

/// <summary>A file the lock vouches for that is not what BirkNext wrote: «Endret utenfor BirkNext».</summary>
public sealed record HeadlessE2eDrift(string Path, HeadlessE2eDriftKind Kind, bool InLibrary)
{
    public string Text => Kind == HeadlessE2eDriftKind.ChangedOutsideBirkNext ? "Endret utenfor BirkNext" : "Slettet utenfor BirkNext";
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eChangeKind { Added, Changed, Removed, Unchanged }

public sealed record HeadlessE2eFlowChange(string FlowId, string Name, HeadlessE2eChangeKind Kind)
{
    public string Text => Kind switch
    {
        HeadlessE2eChangeKind.Added => "lagt til",
        HeadlessE2eChangeKind.Changed => "endret",
        // 2026-12-14 (Testflyt): a flow leaves M2lbE2eTests only through a generation, and the review says so in these words.
        HeadlessE2eChangeKind.Removed => "flyt fjernet",
        _ => "uendret",
    };
}

public sealed record HeadlessE2eFileChange(string Path, HeadlessE2eChangeKind Kind, bool InLibrary);

/// <summary>The drift check, the change lists and the pull request texts — all from the lock files, so they are deterministic.</summary>
public static class HeadlessE2eChanges
{
    /// <summary>
    /// Compares the repository's files (path → text, as checked out) with the previous lock. A hand edit is recognised by its content hash —
    /// in <c>tests/</c>, <c>testdata/</c>, the project, the pipeline and <c>lib/</c> alike. Line endings do not count (git may convert them).
    /// Files the lock does not name are the team's own and are left alone.
    /// </summary>
    public static IReadOnlyList<HeadlessE2eDrift> Drift(IReadOnlyDictionary<string, string> repository, HeadlessE2eLock? previous)
    {
        if (previous is null) return [];
        var drift = new List<HeadlessE2eDrift>();
        foreach (var (path, hash) in previous.AllFiles().OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var inLibrary = path.StartsWith(HeadlessE2eGenerator.LibraryFolder + "/", StringComparison.Ordinal);
            if (!repository.TryGetValue(path, out var content)) drift.Add(new(path, HeadlessE2eDriftKind.RemovedOutsideBirkNext, inLibrary));
            else if (HeadlessE2eLock.Hash(HeadlessE2eGenerator.Lf(content)) != hash) drift.Add(new(path, HeadlessE2eDriftKind.ChangedOutsideBirkNext, inLibrary));
        }
        return drift;
    }

    public static IReadOnlyList<HeadlessE2eFlowChange> Flows(HeadlessE2eLock? previous, HeadlessE2eLock next)
    {
        var before = (previous?.Flows ?? []).ToDictionary(f => f.FlowId, StringComparer.Ordinal);
        var changes = new List<HeadlessE2eFlowChange>();
        foreach (var flow in next.Flows)
            changes.Add(new(flow.FlowId, flow.Name, !before.TryGetValue(flow.FlowId, out var old) ? HeadlessE2eChangeKind.Added
                : old.ContentHash == flow.ContentHash ? HeadlessE2eChangeKind.Unchanged : HeadlessE2eChangeKind.Changed));
        foreach (var gone in before.Values.Where(f => next.Flows.All(n => n.FlowId != f.FlowId)))
            changes.Add(new(gone.FlowId, gone.Name, HeadlessE2eChangeKind.Removed));
        return [.. changes.OrderBy(c => c.FlowId, StringComparer.Ordinal)];
    }

    /// <summary>File by file against the repository as it is (path → text); files the previous lock named and the new one does not are removed.</summary>
    public static IReadOnlyList<HeadlessE2eFileChange> Files(IReadOnlyDictionary<string, string> repository, HeadlessE2eLock? previous, IReadOnlyDictionary<string, string> generated)
    {
        var changes = new List<HeadlessE2eFileChange>();
        static bool Lib(string p) => p.StartsWith(HeadlessE2eGenerator.LibraryFolder + "/", StringComparison.Ordinal);
        foreach (var (path, content) in generated.OrderBy(p => p.Key, StringComparer.Ordinal))
            changes.Add(new(path, !repository.TryGetValue(path, out var old) ? HeadlessE2eChangeKind.Added
                : HeadlessE2eGenerator.Lf(old) == content ? HeadlessE2eChangeKind.Unchanged : HeadlessE2eChangeKind.Changed, Lib(path)));
        foreach (var path in (previous?.AllFiles().Keys ?? []).Where(p => !generated.ContainsKey(p) && repository.ContainsKey(p)).Order(StringComparer.Ordinal))
            changes.Add(new(path, HeadlessE2eChangeKind.Removed, Lib(path)));
        return changes;
    }

    public static string PullRequestTitle(int changedFlows, string birkNextVersion) =>
        $"Headless E2E: {changedFlows} {(changedFlows == 1 ? "flyt" : "flyter")} oppdatert (BirkNext {birkNextVersion})";

    public static string PullRequestDescription(IReadOnlyList<HeadlessE2eFlowChange> flows, HeadlessE2eLock next, IReadOnlyList<HeadlessE2eDrift> drift,
        IReadOnlyList<HeadlessE2eFileChange> files, string approvedBy)
    {
        var b = new StringBuilder();
        b.Append("Generert av BirkNext og godkjent i BirkNext av ").Append(approvedBy).Append(".\n\n");
        b.Append("## Flyter\n\n");
        foreach (var f in flows) b.Append("- ").Append(f.Name).Append(" (`").Append(f.FlowId).Append("`): ").Append(f.Text).Append('\n');
        b.Append("\n## Versjoner\n\n");
        b.Append("- Generator: ").Append(next.GeneratorVersion).Append('\n');
        b.Append("- BirkNext: ").Append(next.BirkNextVersion).Append('\n');
        b.Append("- Bibliotek: ").Append(next.Library.Name).Append(' ').Append(next.Library.Version).Append(", kopiert til `").Append(next.Library.Path).Append("/`");
        var libraryChanges = files.Count(c => c.InLibrary && c.Kind != HeadlessE2eChangeKind.Unchanged);
        b.Append(libraryChanges == 0 ? " (uendret)\n" : $" ({libraryChanges} filer endret)\n");
        if (drift.Count > 0)
        {
            b.Append("\n## Endret utenfor BirkNext (overskrevet etter bekreftelse)\n\n");
            foreach (var d in drift) b.Append("- `").Append(d.Path).Append("`: ").Append(d.Text).Append('\n');
        }
        b.Append("\nIkke rediger filene for hånd: endre testflyten i BirkNext (Headless E2E › Testflyter).\n");
        return b.ToString();
    }
}
