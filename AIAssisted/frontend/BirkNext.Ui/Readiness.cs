namespace BirkNext.Ui;

/// <summary>2026-12-13: the four readiness states every tool page shows the same way (ReadinessCard above Run, ReadinessPill in the title row).</summary>
public enum ToolReadinessState { Checking, Ready, ReadyWithLimits, NotReady }

/// <summary>One line of «what's missing»: a blocker (Blocking) or a limit the run can live with, with the place that fixes it.</summary>
public sealed record ReadinessNeed(string Text, bool Blocking = true, string? FixHref = null, string? FixLabel = null);

/// <summary>
/// A tool's readiness: the state, one plain line, what is missing or limited, and when it was checked. The state is always derived from the
/// items (a blocker → Not ready; only limits → Ready with limits; nothing → Ready), so the pill, the card and the Run button can never say
/// different things. Build it with <see cref="From"/> or <see cref="Checking"/>.
/// </summary>
public sealed record ReadinessReport
{
    private ReadinessReport(ToolReadinessState state, string line, IReadOnlyList<ReadinessNeed> items, DateTimeOffset? checkedAt)
    {
        State = state;
        Line = line;
        Items = items;
        CheckedAt = checkedAt;
    }

    public ToolReadinessState State { get; }
    /// <summary>One plain line: what the state means for the run. Also the pill's tooltip and the disabled Run button's reason.</summary>
    public string Line { get; }
    /// <summary>Blockers first, then limits.</summary>
    public IReadOnlyList<ReadinessNeed> Items { get; }
    public DateTimeOffset? CheckedAt { get; }

    public IReadOnlyList<ReadinessNeed> Missing => Items.Where(i => i.Blocking).ToList();
    public IReadOnlyList<ReadinessNeed> Limits => Items.Where(i => !i.Blocking).ToList();
    public bool CanRun => State is ToolReadinessState.Ready or ToolReadinessState.ReadyWithLimits;

    /// <summary>The read-only check is running (or has not answered yet).</summary>
    public static ReadinessReport Checking(string? line = null) =>
        new(ToolReadinessState.Checking, string.IsNullOrWhiteSpace(line) ? "Checking readiness (read-only, nothing is sent to the target)." : line, [], null);

    /// <summary>
    /// The state follows the items. <paramref name="readyLine"/> is said when nothing is missing; <paramref name="limitsLine"/> when only limits
    /// are left (default: the ready line and the first limit); <paramref name="notReadyLine"/> when something blocks (default: the first blocker).
    /// </summary>
    public static ReadinessReport From(IEnumerable<ReadinessNeed> items, string readyLine, DateTimeOffset? checkedAt,
        string? limitsLine = null, string? notReadyLine = null)
    {
        var all = (items ?? []).Where(i => !string.IsNullOrWhiteSpace(i.Text)).DistinctBy(i => (i.Text, i.Blocking)).ToList();
        var ordered = all.Where(i => i.Blocking).Concat(all.Where(i => !i.Blocking)).ToList();
        var blockers = ordered.Count(i => i.Blocking);
        if (blockers > 0)
            return new(ToolReadinessState.NotReady, Sentence(notReadyLine) ?? Sentence(ordered[0].Text)!, ordered, checkedAt);
        if (ordered.Count > 0)
            return new(ToolReadinessState.ReadyWithLimits, Sentence(limitsLine) ?? $"{Sentence(readyLine)} Limit: {Sentence(ordered[0].Text)}", ordered, checkedAt);
        return new(ToolReadinessState.Ready, Sentence(readyLine) ?? "Ready to run.", ordered, checkedAt);
    }

    /// <summary>«Ready», «Ready with limits», «Not ready», «Checking…».</summary>
    public string Label => Labels(State, Missing.Count);

    /// <summary>The title-row pill's text, e.g. «Readiness: Not ready · 2 missing».</summary>
    public string PillText => $"Readiness: {Labels(State, Missing.Count, withCount: true)}";

    public UiColor Color => ColorOf(State);
    public IconName Icon => IconOf(State);

    /// <summary>The kit check status a readiness state reads as (Ready = Passed, Ready with limits = Warning, Not ready = Failed), so readiness
    /// uses the same tones and icons as CheckList and StatusSummary. Checking is in progress: Info.</summary>
    public static CheckState CheckStateOf(ToolReadinessState state) => state switch
    {
        ToolReadinessState.Ready => CheckState.Passed,
        ToolReadinessState.ReadyWithLimits => CheckState.Warning,
        ToolReadinessState.NotReady => CheckState.Failed,
        _ => CheckState.Info,
    };

    /// <summary>CheckStateStyle's colour; Checking is work in progress, so it is the kit's neutral blue (Info), as progress bars are.</summary>
    public static UiColor ColorOf(ToolReadinessState state) => state == ToolReadinessState.Checking ? UiColor.Info : CheckStateStyle.Color(CheckStateOf(state));

    public static IconName IconOf(ToolReadinessState state) => state == ToolReadinessState.Checking ? IconName.Hourglass : CheckStateStyle.Icon(CheckStateOf(state));

    private static string Labels(ToolReadinessState state, int missing, bool withCount = false) => state switch
    {
        ToolReadinessState.Ready => "Ready",
        ToolReadinessState.ReadyWithLimits => "Ready with limits",
        ToolReadinessState.NotReady => withCount && missing > 0 ? $"Not ready · {missing} missing" : "Not ready",
        _ => "Checking…",
    };

    private static string? Sentence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        return t.EndsWith('.') || t.EndsWith('?') || t.EndsWith('!') || t.EndsWith('…') ? t : t + ".";
    }
}

/// <summary>
/// Links a page's <see cref="ReadinessPill"/> to its <see cref="ReadinessCard"/>: a pill click scrolls to the card, opens its list and focuses
/// it. When the card is not on screen yet (another tab), the reveal waits until the card renders.
/// </summary>
public sealed class ReadinessAnchor
{
    private Func<Task>? _reveal;
    private bool _pending;

    public async Task RevealAsync()
    {
        if (_reveal is { } reveal) await reveal();
        else _pending = true;
    }

    internal void Attach(Func<Task> reveal) => _reveal = reveal;

    internal void Detach(Func<Task> reveal)
    {
        if (_reveal == reveal) _reveal = null;
    }

    internal bool TakePending()
    {
        var pending = _pending;
        _pending = false;
        return pending;
    }
}
