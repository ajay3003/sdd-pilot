namespace BirkNext.Ui;

/// <summary>
/// 2026-12-14 (Explorer Text Coverage overhaul): where one stage of a <see cref="StageChain"/> stands. Done and Missing are results; NotChecked
/// means the stage was not looked at (no evidence, not a failure); NotApplicable means the stage does not apply to this item. Blocked
/// (2026-12-14, Headless E2E integration flows) means the stage could not be tried — a time-out, a sign-in or a role — and is not a failure of
/// the item. The kit adds no words: the caller writes the state in the page's language.
/// </summary>
public enum StageState { Done, Missing, NotChecked, NotApplicable, Blocked }

public static class StageStateStyle
{
    /// <summary>Done is green, Missing red and Blocked orange (the kit's one status rule); NotChecked and NotApplicable stay neutral.</summary>
    public static UiColor Color(StageState s) => s switch
    {
        StageState.Done => UiColor.Success, StageState.Missing => UiColor.Danger, StageState.Blocked => UiColor.Warning, _ => UiColor.Neutral,
    };

    /// <summary>A filled tick, a filled cross, a filled warning triangle (blocked), an empty circle (not looked at) or a circle with a dash (does not apply).</summary>
    public static IconName Icon(StageState s) => s switch
    {
        StageState.Done => IconName.CheckmarkCircleFill, StageState.Missing => IconName.XMarkOctagonFill, StageState.Blocked => IconName.ExclamationmarkTriangleFill,
        StageState.NotChecked => IconName.Circle, _ => IconName.MinusCircle,
    };
}
