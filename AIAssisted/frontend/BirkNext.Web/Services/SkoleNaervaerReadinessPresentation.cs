using BirkNext.Integrations;
using BirkNext.Readiness;

namespace BirkNext.Web.Services;

/// <summary>
/// Groups the backend's Rapportmottak readiness rows for the run page: what was resolved automatically (with its source), what still needs
/// attention (only unresolved inputs, each with the owner that resolves it) and the TT02 readiness decision. Presentation only: every state
/// is the backend's own; nothing is recomputed, upgraded or resolved here.
/// </summary>
public static class SkoleNaervaerReadinessPresentation
{
    /// <summary>The run inputs a Rapportmottak submission needs, in the order a tester reads them.</summary>
    public static readonly IReadOnlyList<string> RunInputs =
    [
        "trusted-environment", "integration:report-intake", "altinn-environment", "altinn-app", "submission-contract", "public-metadata", "process-contract", "contract-impact",
        "idporten-client", "redirect-uri", "client-secret", "unattended-provider", "synthetic-reporter", "reporter-profile", "app-policy", "test-reporter", "synthetic-data",
    ];

    /// <summary>The unattended parts behind "Reporter authentication": when it is not ready, these say exactly what is missing.</summary>
    private static readonly string[] AuthenticationParts = ["unattended-provider", "idporten-client", "redirect-uri", "client-secret", "synthetic-reporter", "reporter-profile"];

    public sealed record Action(string Label, string? Href, string? Group);

    /// <summary>Run inputs the backend resolved (Ready), with their source.</summary>
    public static IReadOnlyList<JourneyPrerequisite> Resolved(IEnumerable<JourneyPrerequisite> rows)
    {
        var byKey = rows.GroupBy(row => row.Key).ToDictionary(group => group.Key, group => group.First());
        return RunInputs.Select(key => byKey.GetValueOrDefault(key)).Where(row => row is { State: JourneyReadinessState.Ready }).Select(row => row!).ToList();
    }

    /// <summary>
    /// Only what is unresolved for a submission: the mandatory rows that are not ready, with "Reporter authentication" replaced by its
    /// unresolved unattended parts (a missing secret is shown as exactly that), plus missing public metadata behind an incomplete contract.
    /// The first TT02 run is unattended, so its unresolved parts are listed even when the interactive TestID fallback satisfies the gate.
    /// </summary>
    public static IReadOnlyList<JourneyPrerequisite> NeedsAttention(IEnumerable<JourneyPrerequisite> rows, string scenarioId = "valid-report")
    {
        var all = rows.ToList();
        bool Open(JourneyPrerequisite row) => row.State != JourneyReadinessState.Ready;
        var result = new List<JourneyPrerequisite>();
        foreach (var row in all.Where(row => row.Mandatory && row.AppliesTo(scenarioId) && Open(row)))
        {
            if (row.Key == "reporter-auth")
            {
                var parts = AuthenticationParts.Select(key => all.FirstOrDefault(item => item.Key == key)).Where(item => item is not null && Open(item)).Select(item => item!).ToList();
                result.AddRange(parts.Count > 0 ? parts : [row]);
            }
            else if (row.Key == "submission-contract" && all.FirstOrDefault(item => item.Key == "public-metadata") is { } metadata && Open(metadata))
                result.AddRange([metadata, row]);
            else result.Add(row);
        }
        if (InteractiveFallbackOnly(all))
            result.InsertRange(0, AuthenticationParts.Select(key => all.FirstOrDefault(item => item.Key == key)).Where(item => item is not null && Open(item)).Select(item => item!));
        return result.DistinctBy(row => row.Key).ToList();
    }

    /// <summary>True when the run gate is met only through the interactive TestID sign-in fallback: unattended parts are still unresolved.</summary>
    public static bool InteractiveFallbackOnly(IEnumerable<JourneyPrerequisite> rows)
    {
        var all = rows.ToList();
        return all.FirstOrDefault(item => item.Key == "reporter-auth") is { State: JourneyReadinessState.Ready }
            && AuthenticationParts.Any(key => all.FirstOrDefault(item => item.Key == key) is { } part && part.State != JourneyReadinessState.Ready);
    }

    /// <summary>One light-mode row: a dimension, its state as text, where it comes from, and (when unresolved) the one owner that fixes it.</summary>
    public sealed record LightRow(string Key, string Label, string State, string Tone, string Source, string? OwnerLabel, string? OwnerHref, string Detail);

    /// <summary>
    /// Rapportmottak light mode: Environment, Integration, Reporter, Child and Contract from the canonical owners' readiness rows, and the MU
    /// receipt as downstream verification (never inferred from a submission). Each unresolved dimension names exactly one owner; the page edits
    /// nothing. Manual vs automated readiness come from Target Environment → Connected Systems (shown beside these rows).
    /// </summary>
    public static IReadOnlyList<LightRow> LightRows(IReadOnlyList<JourneyPrerequisite> rows, string? profileId)
    {
        JourneyPrerequisite? Row(string key) => rows.FirstOrDefault(row => row.Key == key);
        var external = profileId is null ? "/admin/system-settings?section=target-environments" : ExternalIntegrationPresentation.ExternalHref(profileId, "altinn");
        // 2026-12-13 (status honesty): the readiness engine decides each row from the same prerequisite rows the details list. A row the
        // backend did not return is «Not assessed» (never Ready); not configured is Missing; configured but not usable yet is Partial.
        LightRow Make(string key, string label, string source, string owner, string href, params string[] keys)
        {
            var evaluation = ReadinessEngine.Evaluate(DimensionFacts(keys.Select(k => (k, Row(k)))));
            if (evaluation.State == ReadinessState.Ready) return new(key, label, "Ready", "ok", source, null, null, "");
            var present = keys.Select(Row).Where(row => row is not null).Select(row => row!).ToList();
            var state = present.Any(row => row.State == JourneyReadinessState.NotConfigured) ? "Missing"
                : present.Any(row => row.State != JourneyReadinessState.Ready) ? "Partial" : "Not assessed";
            return new(key, label, state, state == "Not assessed" ? "muted" : "warn", source, owner, href, string.Join(" ", evaluation.Missing.Select(f => f.Text)));
        }
        // The contract dimension covers every contract input the «App-kontrakt» details list, not only the submission and process contracts.
        string[] contractKeys = [.. new[] { "submission-contract", "public-metadata", "process-contract", "contract-impact" }
            .Concat(rows.Where(row => row.Category == JourneyPrerequisiteCategory.Contract).Select(row => row.Key)).Distinct(StringComparer.Ordinal)];
        return
        [
            Make("environment", "Environment", "Target Environment → Connected Systems", "Open Connected Systems", external, "altinn-environment", "altinn-app"),
            Make("integration", "Integration", "Target Environment → Integration Catalog", "Open Integration Catalog", profileId is null ? "/integration-quality-review" : IntegrationReviewPresentation.IntegrationsHref(profileId), "integration:report-intake"),
            Make("reporter", "Reporter", "Test Data", "Open Test Data", "/test-data", "synthetic-reporter", "reporter-profile"),
            Make("child", "Child", "Test Data", "Open Test Data", "/test-data", "synthetic-data"),
            Make("contract", "Contract", "IQR / Source Analysis", "Open IQR", "/integration-quality-review?view=evidence", contractKeys),
            new("mu-receipt", "MU receipt", "Not verified", "muted", "Runtime evidence", null, null, "A TT02 submission is not MU receipt; downstream receipt needs runtime evidence."),
        ];
    }

    /// <summary>The facts behind one light row: a missing row is a limit (not assessed), an open mandatory row blocks, an open optional row limits.</summary>
    private static IEnumerable<ReadinessFact> DimensionFacts(IEnumerable<(string Key, JourneyPrerequisite? Row)> rows) =>
        rows.Select(item => item.Row switch
        {
            null => ReadinessFact.Limit(ReadinessAreas.Evidence, $"{item.Key} not assessed", "the readiness check returned no result for it"),
            { State: JourneyReadinessState.Ready } row => ReadinessFact.Ok(ReadinessAreas.Configuration, row.Label),
            { Mandatory: false } row => ReadinessFact.Limit(ReadinessAreas.Configuration, row.Label, row.Detail),
            var row => ReadinessFact.Blocker(ReadinessAreas.Configuration, row.Label, row.Detail),
        });

    /// <summary>
    /// 2026-12-13 (status honesty): the TT02 decision as the header shows it. The root cause (B–F) still comes from <see cref="Decision"/>;
    /// when nothing blocks, the readiness engine adds the open optional contract inputs (and contract inputs the backend did not return) as
    /// limits, so the header never says a plain «Ready» while the App-kontrakt details list inputs that are not ready.
    /// </summary>
    public static (string Code, string Label, IReadOnlyList<string> Limits) HeaderDecision(IReadOnlyList<JourneyPrerequisite> rows, string scenarioId = "valid-report")
    {
        var decision = Decision(NeedsAttention(rows, scenarioId));
        if (decision.Code != "A") return (decision.Code, decision.Label, []);
        string[] contractKeys = [.. new[] { "submission-contract", "public-metadata", "process-contract", "contract-impact" }
            .Concat(rows.Where(row => row.Category == JourneyPrerequisiteCategory.Contract).Select(row => row.Key)).Distinct(StringComparer.Ordinal)];
        var evaluation = ReadinessEngine.Evaluate(DimensionFacts(contractKeys.Select(key => (key, rows.FirstOrDefault(row => row.Key == key)))));
        return evaluation.State == ReadinessState.Ready
            ? (decision.Code, decision.Label, [])
            : (decision.Code, "Ready with limits for first supervised TT02 submission", evaluation.Missing.Select(f => f.Text).ToList());
    }

    /// <summary>Where an unresolved input is resolved: its owner, never the run page (which stores no copy).</summary>
    public static Action ActionFor(JourneyPrerequisite row, string? profileId) => row.Key switch
    {
        "trusted-environment" => new("Open Target Environment", "/admin/system-settings?section=target-environments", null),
        _ when row.Key.StartsWith("integration:", StringComparison.Ordinal) => new("Open Target Environment → Integration Catalog", IntegrationReviewPresentation.IntegrationsHref(profileId), null),
        "idporten-client" or "altinn-auth" or "altinn-app" or "altinn-environment" or "redirect-uri" or "client-secret" or "unattended-provider" or "reporter-auth"
            => new("View Altinn setup", profileId is null ? "/admin/system-settings?section=target-environments" : AltinnEnvironmentPresentation.AltinnHref(profileId), null),
        "test-reporter" => new("Open Test Data", "/test-data", null),
        "app-policy" => new("View details", null, "local"),
        "synthetic-reporter" or "reporter-profile" or "synthetic-data" => new("Open Test Data", "/test-data", null),
        // Contract evidence is refreshed and reviewed on the Altinn system (External Integrations), not on this page.
        "public-metadata" or "submission-contract" or "process-contract" or "contract-impact"
            => new("Review contract", profileId is null ? "/admin/system-settings?section=target-environments" : AltinnEnvironmentPresentation.ContractHref(profileId), null),
        _ => new("View details", null, "advanced"),
    };

    /// <summary>
    /// The TT02 readiness decision from what is still unresolved, root cause first: ID-porten configuration, then reporter/test identity, then
    /// trusted target/integration, then payload/contract. Ready means ready for a first SUPERVISED submission — never that one is started.
    /// </summary>
    public static (string Code, string Label) Decision(IReadOnlyList<JourneyPrerequisite> needsAttention)
    {
        var keys = needsAttention.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        bool Any(params string[] candidates) => candidates.Any(keys.Contains);
        if (keys.Count == 0) return ("A", "Ready for first supervised TT02 submission");
        if (Any("idporten-client", "redirect-uri", "client-secret", "unattended-provider", "reporter-auth")) return ("B", "ID-porten configuration incomplete");
        if (Any("synthetic-reporter", "reporter-profile", "reporter-role", "test-reporter", "synthetic-data")) return ("C", "Reporter / test identity incomplete");
        if (Any("trusted-environment") || keys.Any(key => key.StartsWith("integration:", StringComparison.Ordinal))) return ("D", "Trusted target / integration incomplete");
        if (Any("altinn-app", "altinn-environment", "submission-contract", "public-metadata", "process-contract", "app-policy", "contract-impact")) return ("E", "Payload / contract blocker");
        return ("F", "Other blocker (see technical details)");
    }
}
