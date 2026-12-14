using System.Text.Json;
using BirkNext.HeadlessE2E;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>What Headless E2E keeps on this computer. No credential, token or password is ever stored here.</summary>
public sealed record HeadlessE2eState
{
    public string RepositoryUrl { get; init; } = HeadlessE2eNames.DefaultRepositoryUrl;
    public string TargetBranch { get; init; } = HeadlessE2eNames.DefaultTargetBranch;
    public string VariableGroup { get; init; } = HeadlessE2eNames.DefaultVariableGroup;
    public string TestAccount { get; init; } = "";
    public HeadlessE2eTargetInput? Target { get; init; }
    /// <summary>2026-12-14: the user confirmed that testbruker01 can see B022-0059 in QA. A user's word, never a verification.</summary>
    public bool RoleConfirmedByUser { get; init; } = true;
    public HeadlessE2eLastSend? LastSend { get; init; }
    /// <summary>The first successful push to <see cref="FirstPushRepository"/>: «Bekreftet (første push …)» for that address only.</summary>
    public DateTimeOffset? FirstPushAt { get; init; }
    public string? FirstPushRepository { get; init; }
    public List<HeadlessE2eRunView> Runs { get; init; } = [];
}

/// <summary>App_Data/headless-e2e/state.json, plus the working clone of M2lbE2eTests in App_Data/headless-e2e/repository.</summary>
public sealed class HeadlessE2eStore
{
    public const int MaxRuns = 50;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly object _gate = new();

    public HeadlessE2eStore(string directory)
    {
        Directory.CreateDirectory(directory);
        Folder = directory;
        _path = Path.Combine(directory, "state.json");
    }

    public string Folder { get; }
    public string WorkingFolder => Path.Combine(Folder, "repository");
    public string HooksFolder => Path.Combine(Folder, "no-hooks");

    public static string DefaultDirectory(IHostEnvironment environment) => Path.Combine(AppDataLocation.Root(environment), "headless-e2e");

    public HeadlessE2eState Read()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return new HeadlessE2eState();
            try { return JsonSerializer.Deserialize<HeadlessE2eState>(File.ReadAllText(_path), Json) ?? new HeadlessE2eState(); }
            catch (JsonException) { return new HeadlessE2eState(); }
        }
    }

    public HeadlessE2eState Update(Func<HeadlessE2eState, HeadlessE2eState> change)
    {
        lock (_gate)
        {
            var next = change(Read());
            next = next with { Runs = [.. next.Runs.OrderByDescending(r => r.ImportedAt).Take(MaxRuns)] };
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
            File.Move(temp, _path, true);
            return next;
        }
    }
}
