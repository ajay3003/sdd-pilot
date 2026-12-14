namespace BirkNext.Ui;

/// <summary>
/// 2026-12-14 (Explorer Text Coverage overhaul): where one stage of a <see cref="StageChain"/> stands. Done and Missing are results; NotChecked
/// means the stage was not looked at (no evidence, not a failure); NotApplicable means the stage does not apply to this item. The kit adds no
/// words: the caller writes the state in the page's language.
/// </summary>
public enum StageState { Done, Missing, NotChecked, NotApplicable }

public static class StageStateStyle
{
    /// <summary>Only Done (green) and Missing (red) are coloured; NotChecked and NotApplicable stay neutral.</summary>
    public static UiColor Color(StageState s) => s switch { StageState.Done => UiColor.Success, StageState.Missing => UiColor.Danger, _ => UiColor.Neutral };

    /// <summary>A filled tick, a filled cross, an empty circle (not looked at) or a circle with a dash (does not apply).</summary>
    public static IconName Icon(StageState s) => s switch
    {
        StageState.Done => IconName.CheckmarkCircleFill, StageState.Missing => IconName.XMarkOctagonFill,
        StageState.NotChecked => IconName.Circle, _ => IconName.MinusCircle,
    };
}
