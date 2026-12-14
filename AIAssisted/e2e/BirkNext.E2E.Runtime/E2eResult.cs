using System.Text.Json.Serialization;

namespace BirkNext.E2E.Runtime;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eOutcome
{
    Passed, Failed, Blocked, NotRun,
    /// <summary>Integration flows: an earlier stage stopped the chain, so this stage was never reached («Ikke nådd»).</summary>
    NotReached,
    /// <summary>Integration flows: no readable API shows this stage («Ikke observerbar», Ikke vurdert). Never green.</summary>
    NotObservable,
    /// <summary>
    /// Integration flows: the stage is not implemented in the system yet (confirmed by the product owner) — «Ikke implementert». Never green,
    /// never a failure, and never part of the chain's verdict, which covers only the implemented stages.
    /// </summary>
    NotImplemented,
}

/// <summary>Why a flow was blocked. The marker text is fixed: BirkNext's TRX import maps it back (design section 7, «Blokkert in TRX»).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eBlockCause
{
    None, SignIn, Role, QaUnreachable, Environment,
    /// <summary>Integration flows: a «Wait until» stage did not see its condition within the limit (<c>BLOKKERT[timeout: stage, limit]</c>).</summary>
    Timeout,
    /// <summary>Integration flows: the test data may not be used (an ordinary QA child, a child not marked for integration flows, a missing identifier).</summary>
    TestData,
}

public sealed record E2eStepResult(int Number, string Name, E2eOutcome Outcome, string Detail);

public sealed record E2eFlowResult(string FlowId, E2eOutcome Outcome, E2eBlockCause Cause, string Message, IReadOnlyList<E2eStepResult> Steps)
{
    public bool Passed => Outcome == E2eOutcome.Passed;
    public bool Blocked => Outcome == E2eOutcome.Blocked;
    /// <summary>The dynamic skip reason of a blocked flow: «BLOKKERT[role] …», or for a timed-out stage <see cref="TimeoutReason"/>. Null unless blocked.</summary>
    public string? SkipReason => Blocked ? TimeoutReason ?? E2eMarkers.SkipReason(Cause, Message) : null;
    /// <summary>Integration flows: «BLOKKERT[timeout: stage, limit] Siste tilstand: …» when a «Wait until» stage ran out of time.</summary>
    public string? TimeoutReason { get; init; }
    /// <summary>The assertion message of a failed flow (the step and the check, never a payload).</summary>
    public string? FailureMessage => Outcome == E2eOutcome.Failed ? Message : null;
}

/// <summary>
/// The fixed texts that carry a result through TRX. A blocked test is skipped with a reason starting with <c>BLOKKERT[cause]</c>; every step
/// writes one <c>BIRKNEXT-STEP|flowId|number|outcome|detail</c> line to the test output. No slashes in these lines: TRX import shortens paths.
/// </summary>
public static class E2eMarkers
{
    public const string StepPrefix = "BIRKNEXT-STEP|";
    public const string BlockedPrefix = "BLOKKERT[";

    public static string CauseKey(E2eBlockCause cause) => cause switch
    {
        E2eBlockCause.SignIn => "sign-in",
        E2eBlockCause.Role => "role",
        E2eBlockCause.QaUnreachable => "qa-unreachable",
        E2eBlockCause.Environment => "environment",
        E2eBlockCause.Timeout => "timeout",
        E2eBlockCause.TestData => "test-data",
        _ => "unknown",
    };

    public static E2eBlockCause? Cause(string key) => key switch
    {
        "sign-in" => E2eBlockCause.SignIn,
        "role" => E2eBlockCause.Role,
        "qa-unreachable" => E2eBlockCause.QaUnreachable,
        "environment" => E2eBlockCause.Environment,
        "timeout" => E2eBlockCause.Timeout,
        "test-data" => E2eBlockCause.TestData,
        _ => null,
    };

    public static string SkipReason(E2eBlockCause cause, string sentence) => $"{BlockedPrefix}{CauseKey(cause)}] {sentence}";

    /// <summary>
    /// The skip reason of a «Wait until» stage that ran out of time: <c>BLOKKERT[timeout: Altinn-instansen er avsluttet, 10 min] Siste tilstand: …</c>.
    /// The stage and the limit sit inside the marker, the last state seen after it.
    /// </summary>
    public static string TimeoutReason(string stage, string limit, string lastSeen) =>
        $"{BlockedPrefix}{CauseKey(E2eBlockCause.Timeout)}: {Clean(stage).Replace("]", ")")}, {limit}] Siste tilstand: {lastSeen}";

    public static string OutcomeKey(E2eOutcome outcome) => outcome switch
    {
        E2eOutcome.Passed => "Bestatt",
        E2eOutcome.Failed => "Feilet",
        E2eOutcome.Blocked => "Blokkert",
        E2eOutcome.NotReached => "IkkeNadd",
        E2eOutcome.NotObservable => "IkkeObserverbar",
        E2eOutcome.NotImplemented => "IkkeImplementert",
        _ => "IkkeKjort",
    };

    public static E2eOutcome? Outcome(string key) => key switch
    {
        "Bestatt" => E2eOutcome.Passed,
        "Feilet" => E2eOutcome.Failed,
        "Blokkert" => E2eOutcome.Blocked,
        "IkkeKjort" => E2eOutcome.NotRun,
        "IkkeNadd" => E2eOutcome.NotReached,
        "IkkeObserverbar" => E2eOutcome.NotObservable,
        "IkkeImplementert" => E2eOutcome.NotImplemented,
        _ => null,
    };

    public static string StepLine(string flowId, E2eStepResult step) =>
        $"{StepPrefix}{flowId}|{step.Number}|{OutcomeKey(step.Outcome)}|{Clean(step.Detail)}";

    /// <summary>Parses a step line written by <see cref="StepLine"/>; null for any other text.</summary>
    public static (string FlowId, int Number, E2eOutcome Outcome, string Detail)? ParseStepLine(string line)
    {
        var start = line.IndexOf(StepPrefix, StringComparison.Ordinal);
        if (start < 0) return null;
        var parts = line[(start + StepPrefix.Length)..].Trim().Split('|', 4);
        if (parts.Length < 3 || !int.TryParse(parts[1], out var number) || Outcome(parts[2]) is not { } outcome) return null;
        return (parts[0], number, outcome, parts.Length == 4 ? parts[3].Trim() : "");
    }

    /// <summary>The cause and sentence of a «BLOKKERT[cause] sentence» text anywhere in <paramref name="text"/>; null when there is none.</summary>
    public static (E2eBlockCause Cause, string Sentence)? ParseBlocked(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var start = text.IndexOf(BlockedPrefix, StringComparison.Ordinal);
        if (start < 0) return null;
        var end = text.IndexOf(']', start);
        if (end < 0) return null;
        var key = text[(start + BlockedPrefix.Length)..end];
        var rest = text[(end + 1)..];
        var newline = rest.IndexOfAny(['\r', '\n']);
        var sentence = (newline >= 0 ? rest[..newline] : rest).Trim();
        // «BLOKKERT[timeout: stage, limit] Siste tilstand: …»: the stage and the limit lead the sentence.
        var colon = key.IndexOf(':');
        if (colon > 0 && Cause(key[..colon]) == E2eBlockCause.Timeout)
            return (E2eBlockCause.Timeout, $"Tidsavbrudd i «{key[(colon + 1)..].Trim()}». {sentence}".Trim());
        if (Cause(key) is not { } cause) return null;
        return (cause, sentence);
    }

    /// <summary>
    /// A stage line's detail with the followed reference and the time used: «Instansen er sendt inn · referanse inst-1a2b3c4d · tid 12 s».
    /// <see cref="ParseStageDetail"/> reads them back (BirkNext's chain view on «Resultater»).
    /// </summary>
    public static string StageDetail(string text, string? reference, TimeSpan? elapsed) =>
        text + (reference is { Length: > 0 } r ? $" · referanse {r}" : "") + (elapsed is { } e ? $" · tid {Seconds(e)} s" : "");

    public static (string Text, string? Reference, string? Elapsed) ParseStageDetail(string detail)
    {
        var text = detail;
        string? elapsed = null, reference = null;
        var t = text.LastIndexOf(" · tid ", StringComparison.Ordinal);
        if (t >= 0 && text.EndsWith(" s", StringComparison.Ordinal)) { elapsed = text[(t + 7)..].Trim(); text = text[..t]; }
        var r = text.LastIndexOf(" · referanse ", StringComparison.Ordinal);
        if (r >= 0) { reference = text[(r + 13)..].Trim(); text = text[..r]; }
        return (text, reference, elapsed);
    }

    private static string Seconds(TimeSpan elapsed) => Math.Max(0, (long)Math.Round(elapsed.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Clean(string text) => text.Replace('|', '¦').Replace('\r', ' ').Replace('\n', ' ').Replace('/', '∕').Trim();
}
