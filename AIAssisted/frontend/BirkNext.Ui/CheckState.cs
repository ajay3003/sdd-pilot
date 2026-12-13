namespace BirkNext.Ui;

/// <summary>
/// 2026-12-13 (Diagnostics overhaul): the state of one check in a <see cref="CheckRow"/> or a <see cref="StatusSummary"/>. Passed / Warning /
/// Failed are results; Unavailable means the check could not read what it needs; NotRun and Info are facts, not results (an empty list, nothing
/// selected, not run in this session) and never count as a problem. The kit adds no words: the caller writes the label in the page's language.
/// </summary>
public enum CheckState { Passed, Warning, Failed, Unavailable, NotRun, Info }

/// <summary>A count shown in a <see cref="StatusSummary"/>: the whole text («3 passed»), its status (colour), a one-line tooltip and a test id.</summary>
public sealed record StatusCount(string Text, CheckState Status, string? Tooltip = null, string? TestId = null);

public static class CheckStateStyle
{
    /// <summary>The kit colour of a status. Only Warning and Failed are coloured as problems; Unavailable, NotRun and Info stay neutral.</summary>
    public static UiColor Color(CheckState s) => s switch
    {
        CheckState.Passed => UiColor.Success, CheckState.Warning => UiColor.Warning, CheckState.Failed => UiColor.Danger, _ => UiColor.Neutral,
    };

    /// <summary>The icon of a status (decorative; the text carries the meaning).</summary>
    public static IconName Icon(CheckState s) => s switch
    {
        CheckState.Passed => IconName.CheckmarkCircleFill, CheckState.Warning => IconName.ExclamationmarkTriangleFill,
        CheckState.Failed => IconName.XMarkOctagonFill, _ => IconName.InformationSquareFill,
    };

    /// <summary>True for a state that needs attention (Failed, Warning, Unavailable): a group holding one opens by default.</summary>
    public static bool IsProblem(CheckState s) => s is CheckState.Failed or CheckState.Warning or CheckState.Unavailable;

    /// <summary>The worst of several states (Failed, Warning, Unavailable, Passed, NotRun, Info); Info when there are none.</summary>
    public static CheckState Worst(IEnumerable<CheckState> statuses)
    {
        var list = statuses.ToList();
        foreach (var s in new[] { CheckState.Failed, CheckState.Warning, CheckState.Unavailable, CheckState.Passed, CheckState.NotRun })
            if (list.Contains(s)) return s;
        return CheckState.Info;
    }
}
