namespace BirkNext.Readiness;

// 2026-12-13 (user: «we should have a common engine to evaluate readiness»): ONE engine decides every readiness state. Pages and services feed it
// facts — never a state — and render its evaluation (kit ReadinessCard / ReadinessPill through BirkNext.Ui.ReadinessReport). Pure: no I/O, no
// dependencies, so the backend (BirkNext.Api) and the frontend (BirkNext.Ui → BirkNext.Web) compile the same file.
// Rules and how a page plugs in: AIAssisted/docs/testing/tool-readiness-audit-2026-12-13.md («Readiness engine»).

/// <summary>What one fact means for the run.</summary>
public enum ReadinessFactKind
{
    /// <summary>Stops the run.</summary>
    Blocker,
    /// <summary>The run can start, but the result covers less than the full review.</summary>
    Limit,
    /// <summary>Context worth saying; changes nothing.</summary>
    Info,
    /// <summary>Checked and fine.</summary>
    Ok,
}

/// <summary>The readiness states. Derived only from facts: any Blocker → NotReady; else any Limit → ReadyWithLimits; else Ready.</summary>
public enum ReadinessState { Checking, Ready, ReadyWithLimits, NotReady }

/// <summary>Where a fact is fixed: a link, or an action id the page handles (e.g. «add-source:M2LB.Common»).</summary>
public sealed record ReadinessFix(string Label, string? Href = null, string? ActionId = null);

/// <summary>Common fact areas. Free text is allowed; these keep tools comparable.</summary>
public static class ReadinessAreas
{
    public const string Target = "target", SignIn = "sign-in", Scope = "scope", Engines = "engines", Sources = "sources", Evidence = "evidence",
        Freshness = "freshness", Components = "components", Infrastructure = "infrastructure", Definition = "definition", Configuration = "configuration";
}

/// <summary>One thing a tool knows about its next run.</summary>
public sealed record ReadinessFact(ReadinessFactKind Kind, string Area, string Label, string? Detail = null, ReadinessFix? Fix = null)
{
    /// <summary>2026-12-15 (Headless E2E «too much text»): the longer explanation, shown only on demand (a fold-out under the item), never in
    /// <see cref="Text"/>. Null = nothing more to say.</summary>
    public string? Tip { get; init; }
    /// <summary>Technical names the fix needs (variables, settings, paths), shown as copyable code in the item's fold-out.</summary>
    public IReadOnlyList<string>? Codes { get; init; }

    /// <summary>The text the card lists: the label, and the detail after a colon when there is one.</summary>
    public string Text => string.IsNullOrWhiteSpace(Detail) ? Label.Trim() : $"{Label.Trim().TrimEnd('.', ':')}: {Detail.Trim()}";

    public static ReadinessFact Blocker(string area, string label, string? detail = null, ReadinessFix? fix = null) => new(ReadinessFactKind.Blocker, area, label, detail, fix);
    public static ReadinessFact Limit(string area, string label, string? detail = null, ReadinessFix? fix = null) => new(ReadinessFactKind.Limit, area, label, detail, fix);
    public static ReadinessFact Info(string area, string label, string? detail = null) => new(ReadinessFactKind.Info, area, label, detail);
    public static ReadinessFact Ok(string area, string label, string? detail = null) => new(ReadinessFactKind.Ok, area, label, detail);
}

/// <summary>Optional wording for the summary. The engine still decides the state; limit facts are named unless IncludeLimitFacts is false.</summary>
public sealed record ReadinessLines(string? Ready = null, string? Limits = null, string? NotReady = null, string? Checking = null, bool IncludeLimitFacts = true);

/// <summary>The engine's answer: the state, one never-contradictory summary, what is missing (blockers first, then limits), the tooltip, the Run
/// disabled reason and when it was checked.</summary>
public sealed record ReadinessEvaluation(
    ReadinessState State,
    string Summary,
    IReadOnlyList<ReadinessFact> Facts,
    DateTimeOffset? CheckedAt)
{
    /// <summary>Blockers first, then limits (Info and Ok are not «missing»).</summary>
    public IReadOnlyList<ReadinessFact> Missing => [.. Facts.Where(f => f.Kind == ReadinessFactKind.Blocker), .. Facts.Where(f => f.Kind == ReadinessFactKind.Limit)];
    public IReadOnlyList<ReadinessFact> Blockers => Facts.Where(f => f.Kind == ReadinessFactKind.Blocker).ToList();
    public IReadOnlyList<ReadinessFact> Limits => Facts.Where(f => f.Kind == ReadinessFactKind.Limit).ToList();
    public bool CanRun => State is ReadinessState.Ready or ReadinessState.ReadyWithLimits;
    /// <summary>The pill's tooltip: the summary, which names every limit (and the first blocker).</summary>
    public string Tooltip => Summary;
    /// <summary>Why Run is disabled: the first blocker; null when the run can start (or while checking).</summary>
    public string? RunDisabledReason => State == ReadinessState.NotReady ? Blockers[0].Text : null;
    /// <summary>«Ready», «Ready with limits», «Not ready», «Checking…».</summary>
    public string Label => ReadinessEngine.Label(State);
}

public static class ReadinessEngine
{
    public const string ReadyWithLimitsLabel = "Ready with limits";

    /// <summary>The facts are still loading.</summary>
    public static ReadinessEvaluation Checking(string? line = null) =>
        new(ReadinessState.Checking, string.IsNullOrWhiteSpace(line) ? "Checking readiness (read-only, nothing is sent to the target)." : Sentence(line)!, [], null);

    /// <summary>
    /// The one rule: any Blocker → Not ready; otherwise any Limit → Ready with limits; otherwise Ready. <paramref name="loading"/> → Checking.
    /// Duplicate facts (same kind and text) are said once. The summary is generated: Not ready leads with the first blocker (or
    /// <see cref="ReadinessLines.NotReady"/>); Ready with limits always starts «Ready with limits» and names every limit; Ready never appears
    /// while a limit exists.
    /// </summary>
    public static ReadinessEvaluation Evaluate(IEnumerable<ReadinessFact>? facts, ReadinessLines? lines = null, DateTimeOffset? checkedAt = null, bool loading = false)
    {
        if (loading) return Checking(lines?.Checking);
        var all = (facts ?? []).Where(f => !string.IsNullOrWhiteSpace(f.Label)).DistinctBy(f => (f.Kind, f.Text)).ToList();
        var ordered = all.Where(f => f.Kind == ReadinessFactKind.Blocker)
            .Concat(all.Where(f => f.Kind == ReadinessFactKind.Limit))
            .Concat(all.Where(f => f.Kind is ReadinessFactKind.Info or ReadinessFactKind.Ok)).ToList();
        var blockers = ordered.Where(f => f.Kind == ReadinessFactKind.Blocker).ToList();
        var limits = ordered.Where(f => f.Kind == ReadinessFactKind.Limit).ToList();
        if (blockers.Count > 0)
            return new(ReadinessState.NotReady, Sentence(lines?.NotReady) ?? Sentence(blockers[0].Text)!, ordered, checkedAt);
        if (limits.Count > 0)
            return new(ReadinessState.ReadyWithLimits, LimitsSummary(lines?.Limits ?? lines?.Ready, limits, lines?.IncludeLimitFacts ?? true), ordered, checkedAt);
        var ready = Sentence(lines?.Ready) ?? "Ready to run.";
        return new(ReadinessState.Ready, ready, ordered, checkedAt);
    }

    public static string Label(ReadinessState state) => state switch
    {
        ReadinessState.Ready => "Ready",
        ReadinessState.ReadyWithLimits => ReadyWithLimitsLabel,
        ReadinessState.NotReady => "Not ready",
        _ => "Checking…",
    };

    private static string LimitsSummary(string? line, IReadOnlyList<ReadinessFact> limits, bool includeLimitFacts)
    {
        var text = Sentence(line) ?? "Ready to run.";
        if (!text.StartsWith(ReadyWithLimitsLabel, StringComparison.Ordinal))
            text = text.StartsWith("Ready: ", StringComparison.Ordinal) ? $"{ReadyWithLimitsLabel}: {text[7..]}"
                : text == "Ready." ? $"{ReadyWithLimitsLabel}."
                : text.StartsWith("Ready ", StringComparison.Ordinal) ? $"{ReadyWithLimitsLabel}: r{text[1..]}"
                : $"{ReadyWithLimitsLabel}: {text}";
        if (!includeLimitFacts) return text;
        var names = limits.Select(l => l.Text.Trim().TrimEnd('.')).ToList();
        if (names.All(n => text.Contains(n, StringComparison.Ordinal))) return text;
        return $"{text} {(names.Count == 1 ? "Limit" : $"{names.Count} limits")}: {string.Join("; ", names)}.";
    }

    internal static string? Sentence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        return t.EndsWith('.') || t.EndsWith('?') || t.EndsWith('!') || t.EndsWith('…') ? t : t + ".";
    }
}

/// <summary>
/// Shared fact builders: every tool judges sign-in, scope, capabilities, captured evidence, freshness and related sources the same way.
/// </summary>
public static class ReadinessFacts
{
    /// <summary>
    /// Sign-in for a review that may cover only public pages or calls. <paramref name="signInRequired"/> is the EFFECTIVE requirement (as the
    /// header's sign-in pill reads it): false = the environment is really public (Ok); true or null (not determined) with sign-in not
    /// configured → Limit with a fix to Target Environments › Authentication; configured but the review scope is public only → Limit.
    /// </summary>
    /// <param name="what">«pages» or «calls».</param>
    public static ReadinessFact SignIn(bool? signInRequired, bool signInConfigured, bool publicOnly, string? authenticationHref, string what = "pages")
    {
        if (signInRequired == false)
            return ReadinessFact.Ok(ReadinessAreas.SignIn, "No sign-in needed", $"the environment is public, so public {what} are the full review");
        var may = signInRequired == true ? "requires" : "may require";
        if (!signInConfigured)
            return ReadinessFact.Limit(ReadinessAreas.SignIn, $"Signed-in {what} are not covered",
                $"this environment {may} sign-in, and attended or unattended sign-in is not set up, so only public {what} are reviewed",
                new("Set up sign-in", authenticationHref));
        if (publicOnly)
            return ReadinessFact.Limit(ReadinessAreas.SignIn, $"Signed-in {what} are not covered",
                $"the review scope is public only, although this environment {may} sign-in", new("Open Authentication", authenticationHref));
        return ReadinessFact.Ok(ReadinessAreas.SignIn, "Sign-in is set up");
    }

    /// <summary>Only part of the review scope can run.</summary>
    public static ReadinessFact PartialScope(string detail, ReadinessFix? fix = null) =>
        ReadinessFact.Limit(ReadinessAreas.Scope, "Review scope is partial", detail, fix);

    /// <summary>An optional engine or capability that is on but unavailable or not configured: one fact each.</summary>
    public static ReadinessFact OptionalCapabilityUnavailable(string name, string? reason = null, ReadinessFix? fix = null) =>
        ReadinessFact.Limit(ReadinessAreas.Engines, $"{name} is unavailable", reason is { Length: > 0 } ? $"{reason.TrimEnd('.')} — not covered in this run" : "not covered in this run", fix);

    /// <summary>A required engine, capability, definition or source is missing.</summary>
    public static ReadinessFact RequiredMissing(string area, string label, string? detail = null, ReadinessFix? fix = null) =>
        ReadinessFact.Blocker(area, label, detail, fix);

    /// <summary>No captured pages or calls, so only the base URL is used.</summary>
    /// <param name="what">«pages» or «calls».</param>
    public static ReadinessFact NothingCaptured(string what, string baseUsed, ReadinessFix? fix = null) =>
        ReadinessFact.Limit(ReadinessAreas.Evidence, $"No captured {what}", $"only {baseUsed} is reviewed", fix);

    /// <summary>The snapshot or evidence is older than it should be.</summary>
    public static ReadinessFact Stale(string label, string? detail = null, ReadinessFix? fix = null) =>
        ReadinessFact.Limit(ReadinessAreas.Freshness, label, detail, fix);

    /// <summary>The sources changed since the last review: the stored result is older than the sources.</summary>
    public static ReadinessFact SourcesChanged(string? detail = null, ReadinessFix? fix = null) =>
        ReadinessFact.Limit(ReadinessAreas.Freshness, "The sources changed since the last review", detail ?? "the stored result is older than the sources", fix);

    /// <summary>A related component or infrastructure source is imported but not in this review.</summary>
    /// <param name="kind">«component» or «infrastructure source».</param>
    public static ReadinessFact RelatedSourceNotIncluded(string name, string kind, string consequence, ReadinessFix? fix = null) =>
        ReadinessFact.Limit(kind.StartsWith("infra", StringComparison.OrdinalIgnoreCase) ? ReadinessAreas.Infrastructure : ReadinessAreas.Components,
            $"{name} {kind} not included", consequence, fix);
}
