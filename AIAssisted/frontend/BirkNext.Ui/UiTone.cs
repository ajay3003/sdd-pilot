namespace BirkNext.Ui;

/// <summary>Maps a status tone word (ok, ready, attention, warn, fail, info, muted …) to a kit colour, so a page that already computes a tone
/// can show it with &lt;Tag Color="@UiTone.Color(tone)"&gt; instead of a page-local pill class. Unknown words are Neutral.</summary>
public static class UiTone
{
    public static UiColor Color(string? tone) => (tone ?? "").Trim().ToLowerInvariant() switch
    {
        "ok" or "ready" or "good" or "success" or "done" or "pass" or "passed" or "strong" or "verified" or "configured" or "green" => UiColor.Success,
        "attention" or "warn" or "warning" or "partial" or "pending" or "possible" or "review" or "stale" or "yellow" => UiColor.Warning,
        "bad" or "fail" or "failed" or "error" or "danger" or "blocked" or "critical" or "missing" or "red" => UiColor.Danger,
        "info" or "accent" or "active" or "selected" or "running" or "blue" => UiColor.Info,
        _ => UiColor.Neutral,
    };
}
