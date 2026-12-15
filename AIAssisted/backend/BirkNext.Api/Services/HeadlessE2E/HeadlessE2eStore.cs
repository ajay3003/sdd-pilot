using System.Text.Json;
using BirkNext.E2E.Generator;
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
    /// <summary>Phase 2: every flow (seeded, from saved calls, by hand) with its source and approval.</summary>
    public List<HeadlessE2eFlowRecord> Flows { get; init; } = [];
    /// <summary>2026-12-14 (Testflyt): the project whose testplans the testflyter refer to (the last project the page was opened with), so
    /// generation and a TRX import read the same cases.</summary>
    public string? TestflowProject { get; init; }
    /// <summary>The seed flows BirkNext has added once (the seeding rule: a deleted seed is not added again until «Gjenopprett manglende»).</summary>
    public List<string> AppliedSeeds { get; init; } = [];
    /// <summary>Integration flows: the synthetic child (Test Data › Altinn alias; never its identifier), whether the user marked it as reserved for
    /// integration flows (an ordinary QA child is never used), and the synthetic ID-porten TEST reporter.</summary>
    public string IntegrationChild { get; init; } = "";
    public bool IntegrationChildMarked { get; init; }
    public string IntegrationReporter { get; init; } = "";
    /// <summary>The integration child's barnRegistreringId in M2LB QA (the report read needs it); empty until set on Oppsett.</summary>
    public string IntegrationChildRegistrering { get; init; } = "";
    /// <summary>Named identities besides the test account (name + sign-in account; never a password).</summary>
    public List<HeadlessE2eIdentityInput> Identities { get; init; } = [];
    /// <summary>Each flow's history: made, approved, sent, result imported (newest first, at most <see cref="HeadlessE2eStore.MaxHistory"/>).</summary>
    public List<HeadlessE2eHistoryEvent> History { get; init; } = [];
    /// <summary>The user said the pipeline exists in Azure DevOps («Pipelinen er opprettet»).</summary>
    public DateTimeOffset? PipelineCreatedAt { get; init; }
    /// <summary>2026-12-15: the repository address and target branch were moved once to a Git Sources link with the role «Test automation»
    /// (read-time migration). From then on the link is the source and <see cref="RepositoryUrl"/>/<see cref="TargetBranch"/> mirror it.</summary>
    public bool RepositoryMovedToGitSources { get; init; }
}

/// <summary>
/// One flow as BirkNext keeps it. «Godkjent» holds for exactly the content that was approved (<see cref="ApprovedHash"/>); any edit makes it an
/// «Utkast» again. <see cref="SeedId"/> marks a flow BirkNext ships (<see cref="SeedHash"/> = its shipped content, to count «edited»).
/// <see cref="ProfileId"/> is the Target Environment whose saved calls the flow came from (for «Utdatert»).
/// </summary>
public sealed record HeadlessE2eFlowRecord
{
    public HeadlessE2eDraftFlow Draft { get; init; } = new("", "", "", "", BirkNext.E2E.Runtime.E2eClassification.ReadOnly, [], []);
    public HeadlessE2eFlowOrigin Origin { get; init; } = HeadlessE2eFlowOrigin.Manual;
    public string? SeedId { get; init; }
    public string? SeedHash { get; init; }
    public string? ProfileId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public string? ApprovedBy { get; init; }
    public DateTimeOffset? ApprovedAt { get; init; }
    public string? ApprovedHash { get; init; }
    public List<string> Notes { get; init; } = [];
    /// <summary>2026-12-14 (Testflyt): a protected («felles») flow from BirkNext — read-only; «Lag kopi» to change it.</summary>
    public bool Protected { get; init; }
}

/// <summary>App_Data/headless-e2e/state.json, plus the working clone of M2lbE2eTests in App_Data/headless-e2e/repository.</summary>
public sealed class HeadlessE2eStore
{
    public const int MaxRuns = 50;
    public const int MaxHistory = 500;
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

    /// <summary>2026-12-14 (missing things 3.2): the state after a local data reset. Keeping settings keeps Oppsett and the facts about the remote
    /// repository; the project content (testflyter, seeds applied, history, imported results, the project read) always goes. Without settings
    /// the state starts over as on a new installation.</summary>
    public HeadlessE2eState ClearForLocalDataReset(bool keepSettings) =>
        Update(s => keepSettings ? s with { Flows = [], AppliedSeeds = [], History = [], Runs = [], TestflowProject = null } : new HeadlessE2eState());

    public HeadlessE2eState Update(Func<HeadlessE2eState, HeadlessE2eState> change)
    {
        lock (_gate)
        {
            var next = change(Read());
            next = next with { Runs = [.. next.Runs.OrderByDescending(r => r.ImportedAt).Take(MaxRuns)], History = [.. next.History.OrderByDescending(h => h.At).Take(MaxHistory)] };
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
            File.Move(temp, _path, true);
            return next;
        }
    }
}
