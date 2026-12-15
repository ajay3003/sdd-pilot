using BirkNext.Readiness;

namespace BirkNext.Ui;

/// <summary>2026-12-13: the four readiness states every tool page shows the same way (ReadinessCard above Run, ReadinessPill in the title row).
/// The same values as the engine's <see cref="ReadinessState"/>.</summary>
public enum ToolReadinessState { Checking, Ready, ReadyWithLimits, NotReady }

/// <summary>One line of «what's missing»: a blocker (Blocking) or a limit the run can live with, with the place that fixes it.</summary>
public sealed record ReadinessNeed(string Text, bool Blocking = true, string? FixHref = null, string? FixLabel = null, string? FixAction = null)
{
    /// <summary>The longer explanation, shown in the item's fold-out only (2026-12-15).</summary>
    public string? Tip { get; init; }
    /// <summary>Technical names shown as copyable code in the item's fold-out.</summary>
    public IReadOnlyList<string>? Codes { get; init; }
}

/// <summary>
/// A tool's readiness as the kit renders it: the evaluation of the shared readiness engine (<see cref="ReadinessEngine"/>, AIAssisted/shared).
/// The state is never chosen here or by a page — the engine derives it from the facts (a blocker → Not ready; only limits → Ready with limits;
/// nothing → Ready), so the pill, the card and the Run button can never say different things. Build it with <see cref="Evaluate"/> (facts),
/// <see cref="Of"/> (an evaluation), <see cref="From"/> (needs, kept for simple callers: each need becomes a Blocker or Limit fact) or
/// <see cref="Checking"/>.
/// </summary>
public sealed record ReadinessReport
{
    private ReadinessReport(ReadinessEvaluation evaluation)
    {
        Evaluation = evaluation;
        Items = evaluation.Missing.Select(f => new ReadinessNeed(f.Text, f.Kind == ReadinessFactKind.Blocker, f.Fix?.Href, f.Fix?.Label, f.Fix?.ActionId) { Tip = f.Tip, Codes = f.Codes }).ToList();
    }

    /// <summary>The engine's evaluation this report renders (facts, summary, tooltip, Run disabled reason).</summary>
    public ReadinessEvaluation Evaluation { get; }
    public ToolReadinessState State => (ToolReadinessState)(int)Evaluation.State;
    /// <summary>One plain line: what the state means for the run. Also the pill's tooltip and the disabled Run button's reason.</summary>
    public string Line => Evaluation.Summary;
    /// <summary>Blockers first, then limits.</summary>
    public IReadOnlyList<ReadinessNeed> Items { get; }
    public DateTimeOffset? CheckedAt => Evaluation.CheckedAt;

    public IReadOnlyList<ReadinessNeed> Missing => Items.Where(i => i.Blocking).ToList();
    public IReadOnlyList<ReadinessNeed> Limits => Items.Where(i => !i.Blocking).ToList();
    public bool CanRun => Evaluation.CanRun;
    /// <summary>The pill's tooltip (names every limit).</summary>
    public string Tooltip => Evaluation.Tooltip;
    /// <summary>The first blocker; null when Run can start.</summary>
    public string? RunDisabledReason => Evaluation.RunDisabledReason;

    /// <summary>The read-only check is running (or has not answered yet).</summary>
    public static ReadinessReport Checking(string? line = null) => new(ReadinessEngine.Checking(line));

    /// <summary>Renders an evaluation of the engine.</summary>
    public static ReadinessReport Of(ReadinessEvaluation evaluation) => new(evaluation);

    /// <summary>Evaluates facts with the engine.</summary>
    public static ReadinessReport Evaluate(IEnumerable<ReadinessFact> facts, ReadinessLines? lines = null, DateTimeOffset? checkedAt = null, bool loading = false) =>
        new(ReadinessEngine.Evaluate(facts, lines, checkedAt, loading));

    /// <summary>
    /// Needs as facts (Blocking → Blocker, otherwise Limit), evaluated by the engine. <paramref name="readyLine"/> is said when nothing is missing;
    /// <paramref name="limitsLine"/> when only limits are left (always led by «Ready with limits» and followed by every limit);
    /// <paramref name="notReadyLine"/> when something blocks (default: the first blocker).
    /// </summary>
    public static ReadinessReport From(IEnumerable<ReadinessNeed> items, string readyLine, DateTimeOffset? checkedAt,
        string? limitsLine = null, string? notReadyLine = null) =>
        Evaluate((items ?? []).Select(i => new ReadinessFact(i.Blocking ? ReadinessFactKind.Blocker : ReadinessFactKind.Limit, "general", i.Text, null,
                i.FixHref is null && i.FixLabel is null && i.FixAction is null ? null : new ReadinessFix(i.FixLabel ?? "Fix", i.FixHref, i.FixAction))),
            new ReadinessLines(readyLine, limitsLine, notReadyLine), checkedAt);

    /// <summary>
    /// 2026-12-15: the summary line in the page's language. «nb»: the engine's own wording is English for the generated parts («Ready with limits»,
    /// «Limit:»), so the Norwegian line is built here from the same facts — Not ready: the first blocker; Ready with limits: «Klar med
    /// begrensninger:» and every limit; Ready: <paramref name="readyNb"/> or «Klar.»; Checking: «Sjekker …». Never greener than <see cref="State"/>.
    /// </summary>
    public string LineFor(string language, string? readyNb = null) => language != "nb" ? Line : State switch
    {
        ToolReadinessState.NotReady => Sentence(Missing[0].Text),
        ToolReadinessState.ReadyWithLimits => NorwegianLimits is { Length: > 0 } limits ? Sentence($"Klar med begrensninger: {limits}")
            : $"Klar med begrensninger: {string.Join("; ", Limits.Select(l => l.Text.Trim().TrimEnd('.')))}.",
        ToolReadinessState.Ready => Sentence(readyNb ?? NorwegianReady ?? (Line == "Ready to run." ? "Klar" : Line)),
        _ => "Sjekker …",
    };

    /// <summary>The page's own Norwegian wording for Ready, and for Ready with limits after «Klar med begrensninger:» (the limits are still listed in
    /// the card). Never changes the state.</summary>
    public string? NorwegianReady { get; private init; }
    public string? NorwegianLimits { get; private init; }

    /// <summary>The same report with Norwegian lines for Ready and Ready with limits (<see cref="LineFor"/> «nb»).</summary>
    public ReadinessReport WithNorwegianLines(string? ready, string? limits) => this with { NorwegianReady = ready, NorwegianLimits = limits };

    private static string Sentence(string text)
    {
        var t = text.Trim();
        return t.EndsWith('.') || t.EndsWith('?') || t.EndsWith('!') || t.EndsWith('…') ? t : t + ".";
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
}

/// <summary>
/// 2026-12-15: what a <see cref="ReadinessPage"/> hands its Action slot. <see cref="DisabledReason"/> is the report's first blocker (so the button
/// says the same as the card), else the page's own reason; null when the action can start.
/// </summary>
public sealed record ReadinessActionContext(string? DisabledReason, bool CanRun, ReadinessReport? Report);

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
