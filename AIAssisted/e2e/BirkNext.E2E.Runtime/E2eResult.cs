using System.Text.Json.Serialization;

namespace BirkNext.E2E.Runtime;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eOutcome { Passed, Failed, Blocked, NotRun }

/// <summary>Why a flow was blocked. The marker text is fixed: BirkNext's TRX import maps it back (design section 7, «Blokkert in TRX»).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eBlockCause { None, SignIn, Role, QaUnreachable, Environment }

public sealed record E2eStepResult(int Number, string Name, E2eOutcome Outcome, string Detail);

public sealed record E2eFlowResult(string FlowId, E2eOutcome Outcome, E2eBlockCause Cause, string Message, IReadOnlyList<E2eStepResult> Steps)
{
    public bool Passed => Outcome == E2eOutcome.Passed;
    public bool Blocked => Outcome == E2eOutcome.Blocked;
    /// <summary>The dynamic skip reason of a blocked flow: «BLOKKERT[role] …». Null unless blocked.</summary>
    public string? SkipReason => Blocked ? E2eMarkers.SkipReason(Cause, Message) : null;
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
        _ => "unknown",
    };

    public static E2eBlockCause? Cause(string key) => key switch
    {
        "sign-in" => E2eBlockCause.SignIn,
        "role" => E2eBlockCause.Role,
        "qa-unreachable" => E2eBlockCause.QaUnreachable,
        "environment" => E2eBlockCause.Environment,
        _ => null,
    };

    public static string SkipReason(E2eBlockCause cause, string sentence) => $"{BlockedPrefix}{CauseKey(cause)}] {sentence}";

    public static string OutcomeKey(E2eOutcome outcome) => outcome switch
    {
        E2eOutcome.Passed => "Bestatt",
        E2eOutcome.Failed => "Feilet",
        E2eOutcome.Blocked => "Blokkert",
        _ => "IkkeKjort",
    };

    public static E2eOutcome? Outcome(string key) => key switch
    {
        "Bestatt" => E2eOutcome.Passed,
        "Feilet" => E2eOutcome.Failed,
        "Blokkert" => E2eOutcome.Blocked,
        "IkkeKjort" => E2eOutcome.NotRun,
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
        if (Cause(key) is not { } cause) return null;
        var rest = text[(end + 1)..];
        var newline = rest.IndexOfAny(['\r', '\n']);
        return (cause, (newline >= 0 ? rest[..newline] : rest).Trim());
    }

    private static string Clean(string text) => text.Replace('|', '¦').Replace('\r', ' ').Replace('\n', ' ').Replace('/', '∕').Trim();
}
