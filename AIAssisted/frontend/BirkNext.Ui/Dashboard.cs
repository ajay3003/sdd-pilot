namespace BirkNext.Ui;

/// <summary>
/// 2026-12-15 (user: «dashboards like Testoversikt etc. should have a common template in BirkNext.ui»): one KPI tile of the kit
/// <see cref="DashboardPage"/>: a number, a label of at most three words, a kit tone, a tooltip that says how it is counted, and a click-through
/// to the filtered detail list (<see cref="Href"/>, or the page's <c>OnTileClick</c>). A null <see cref="Value"/> is «not known yet»: the tile keeps
/// its size and shows a skeleton, never a 0 that turns into another number.
/// </summary>
/// <param name="Key">Stable id (test ids, the click-through, the stored tile configuration).</param>
/// <param name="Label">At most <see cref="DashboardPage.TileLabelMaxWords"/> words (a DEBUG check).</param>
/// <param name="Value">The count; null while it is being read.</param>
/// <param name="Tone">The kit colour of the tile's edge (never the only meaning: the label says what it counts).</param>
/// <param name="Help">How the number is counted (the tooltip and the screen-reader description).</param>
/// <param name="Href">The detail list the number counts (filtered).</param>
public sealed record DashboardTile(string Key, string Label, int? Value, UiColor Tone = UiColor.Neutral, string? Help = null, string? Href = null)
{
    /// <summary>Text instead of the number (e.g. «72 %»); the number stays <see cref="Value"/>, which the count guard compares.</summary>
    public string? ValueText { get; init; }

    /// <summary>The tile opens its detail through the page's <c>OnTileClick</c> (a button) instead of <see cref="Href"/>.</summary>
    public bool Clickable { get; init; }
}

/// <summary>One item of the dashboard's «Trenger oppmerksomhet / Needs attention» list: a short title, one badge and one action. The page shows
/// at most <see cref="DashboardPage.AttentionMax"/>; «Vis alle / Show all» leads to the rest.</summary>
public sealed record DashboardAttention(string Key, string Title, string Badge, UiColor BadgeTone, string ActionText, string? ActionHref = null)
{
    /// <summary>What the badge means (tooltip).</summary>
    public string? BadgeHelp { get; init; }

    /// <summary>The item's own test ids (kept when a page moves onto the template); default «&lt;prefix&gt;-attention-item» and «-attention-action».</summary>
    public string? TestId { get; init; }
    public string? TitleTestId { get; init; }
    public string? ActionTestId { get; init; }
}

/// <summary>One bar of the kit <see cref="BarChart"/>: a category, its value, a kit tone and a one-line explanation (the row's tooltip).</summary>
public sealed record BarChartItem(string Key, string Label, int Value, UiColor Tone = UiColor.Accent, string? Info = null)
{
    /// <summary>Text instead of the number (e.g. «3 av 7»).</summary>
    public string? ValueText { get; init; }
}
