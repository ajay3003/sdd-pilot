namespace BirkNext.Ui;

/// <summary>
/// 2026-12-14 (common sign-in engine): one way to sign in, as <see cref="SignInModeChoice"/> shows it. Domain-free: the host page maps its own
/// modes (Attended / Unattended / Service credential / None) and their live state to this. <see cref="DisabledReason"/> disables the option and
/// says why; <see cref="Help"/> is the one-line tooltip.
/// </summary>
public sealed record SignInModeOption(string Key, string Label, string StateText, UiColor Tone)
{
    /// <summary>One plain sentence about the live state (shown under the option unless compact).</summary>
    public string? Detail { get; init; }
    /// <summary>The one-line tooltip (where technical terms go).</summary>
    public string? Help { get; init; }
    /// <summary>Why this way cannot be chosen; disables it. Empty when it can.</summary>
    public string? DisabledReason { get; init; }
    /// <summary>The way the environment's setup picks when the tester has not chosen (marked «Default»).</summary>
    public bool IsDefault { get; init; }
    /// <summary>The host's own word for whether the way is offered (the data-support hook); default Supported / Unavailable.</summary>
    public string? Support { get; init; }
}

/// <summary>
/// 2026-12-14: one API (or other target) in <see cref="ApiSignInList"/>: its name, where it is, its live sign-in state and at most one compact
/// action. <see cref="NeedsSignIn"/> rows are what the header counts («4 APIs not signed in»), so the count and the rows never disagree.
/// </summary>
public sealed record ApiSignInListRow(string Key, string Name, string StateText, UiColor Tone)
{
    /// <summary>Where the API is («/api/person»), shown muted after the name.</summary>
    public string? Path { get; init; }
    /// <summary>One short line under the name (who signs it in, which page signs it in).</summary>
    public string? Note { get; init; }
    /// <summary>The longer explanation, behind the row's «Details».</summary>
    public string? Details { get; init; }
    public bool NeedsSignIn { get; init; }
    /// <summary>The row's one action (null = none). The tooltip says exactly what it does.</summary>
    public string? ActionLabel { get; init; }
    public string? ActionTooltip { get; init; }
    /// <summary>Why the action cannot run now; disables it.</summary>
    public string? ActionDisabledReason { get; init; }
}
