using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

// ── Phase 2 (2026-12-14): flows from attended work ────────────────────────────────────────────────────────────────────────────
// A flow as BirkNext keeps and edits it: the same steps as the runtime model, plus what the tester can change without touching the
// calls (checks on or off, the order of the steps) and where each step came from (the saved real call and its operation, so a newer
// capture of a changed operation marks the flow «Utdatert»). Only the checks that are on reach the generated test (ToFlow).

/// <summary>One proposed or chosen check and why BirkNext proposed it («samme barn som variabelen barnId fra steg 1»).</summary>
public sealed record HeadlessE2eDraftCheck(E2eCheck Check, bool Enabled, string Reason);

/// <summary>
/// One step of a draft. <see cref="Key"/> is stable while steps move or are removed (numbers are given again by <see cref="HeadlessE2eDraftFlow.ToFlow"/>).
/// The checks of <see cref="Step"/> are ignored: <see cref="Checks"/> holds them with their on/off state.
/// <see cref="SourceCallId"/>/<see cref="SourceKey"/>/<see cref="SourceFingerprint"/>/<see cref="SourceSavedAt"/> name the saved real call the step
/// was made from and its operation (method, path template, query names, GraphQL document shape); null for steps from source code or by hand.
/// </summary>
/// <remarks>2026-12-14 (Testflyt): <see cref="Case"/> — the step REFERS to a Technical Testing case («steg 2 = US51990-01»): the call, the
/// Test Data and the checks come from the case; the flow adds the order, captures, the identity and extra checks.</remarks>
public sealed record HeadlessE2eDraftStep(
    string Key,
    E2eStep Step,
    IReadOnlyList<HeadlessE2eDraftCheck> Checks,
    string? SourceCallId = null,
    string? SourceKey = null,
    string? SourceFingerprint = null,
    DateTimeOffset? SourceSavedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HeadlessE2eDraftCase? Case = null);

/// <summary>
/// 2026-12-14 (Testflyt): the Technical Testing case a step refers to. <see cref="PlanId"/>/<see cref="CaseId"/> find it in the project's
/// testplans; <see cref="StableId"/> («US51990-01») finds it again when the plan was made again (a seeded plan has a new id per installation).
/// <see cref="ContentHash"/> is the case content the step was made from (TestflowCases.ContentHash): another hash now makes the flow «Utdatert».
/// <see cref="Bindings"/>: an input of the case the flow feeds from an earlier step instead («barnRegistreringId» → variable «barnId»).
/// </summary>
public sealed record HeadlessE2eDraftCase(
    string PlanId,
    string PlanName,
    string CaseId,
    string? StableId,
    string Title,
    string ContentHash,
    IReadOnlyDictionary<string, string>? Bindings = null)
{
    /// <summary>«US51990-01», else the case's title.</summary>
    [JsonIgnore] public string Display => StableId is { Length: > 0 } id ? id : Title;
}

/// <summary>A flow as BirkNext stores and edits it. <see cref="ToFlow"/> is what the generator writes and the runtime runs.</summary>
public sealed record HeadlessE2eDraftFlow(
    string FlowId,
    string Name,
    string Description,
    string RequiredRole,
    E2eClassification Classification,
    IReadOnlyList<E2eInput> Inputs,
    IReadOnlyList<HeadlessE2eDraftStep> Steps,
    IReadOnlyList<E2eNotCoveredStep>? NotCovered = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] E2eIntegration? Integration = null)
{
    private static readonly JsonSerializerOptions HashJson = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    /// <summary>The runtime flow: steps numbered 1..n in their order, only the checks that are on, and only the inputs a step uses.</summary>
    public E2eFlow ToFlow()
    {
        var steps = Steps.Select((s, i) => s.Step with { Number = i + 1, Checks = [.. s.Checks.Where(c => c.Enabled).Select(c => c.Check)] }).ToList();
        var reads = Integration?.Stages.Select(s => s.Read).OfType<E2eStep>() ?? [];
        var used = steps.Concat(reads).SelectMany(s => new[] { s.Path, s.Document, s.VariablesJson }.Concat(s.Checks.Select(c => c.Expected)))
            .SelectMany(t => E2eValues.Expressions(t)).Where(e => e.Kind == "input").Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        // An integration flow's Start reads the child and the reporter by key.
        if (Integration is { } integration) used.UnionWith([integration.Altinn.ChildInput, integration.Altinn.ReporterInput]);
        return new E2eFlow(FlowId, Name, Description, RequiredRole, Classification, [.. Inputs.Where(i => used.Contains(i.Key))], steps, NotCovered, Integration);
    }

    /// <summary>A content hash of <see cref="ToFlow"/>: an approval holds for exactly this content; any edit makes the flow a draft again.</summary>
    public string ContentHash() => HeadlessE2eLock.Hash(JsonSerializer.Serialize(ToFlow(), HashJson));

    /// <summary>A shipped or hand-made runtime flow as a draft: every check on, step keys «s1», «s2» …</summary>
    public static HeadlessE2eDraftFlow From(E2eFlow flow) => new(flow.FlowId, flow.Name, flow.Description, flow.RequiredRole, flow.Classification, flow.Inputs,
        [.. flow.Steps.OrderBy(s => s.Number).Select(s => new HeadlessE2eDraftStep($"s{s.Number}", s with { Checks = [] },
            [.. s.Checks.Select(c => new HeadlessE2eDraftCheck(c, true, "Levert med flyten"))]))],
        flow.NotCovered, flow.Integration);
}

/// <summary>Where a flow came from (the «Kilde» column).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eFlowOrigin { SavedCalls, SourceCode, Manual,
    /// <summary>2026-12-14 (Testflyt): made from a testplan's Technical Testing cases, in order; the steps refer to the cases.</summary>
    TestplanCases }
