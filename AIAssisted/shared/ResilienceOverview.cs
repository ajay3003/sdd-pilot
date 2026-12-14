using System.Globalization;
using BirkNext.Readiness;

namespace BirkNext.Resilience;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-14 (Resilience overview): the three layers' facts → per-service rows with a plain sentence per dependency, the chains a user request
// passes through with the worst-case wait, honest findings and the readiness facts. Sentences are built only from facts: what nobody configured
// says «not configured here», what BirkNext cannot see says why (the standard handler's defaults are never shown — BirkNext has no source for
// them), a layer that was not reviewed says «not reviewed». A worst case is given only when every hop of the chain is known; otherwise it says
// «can't compute» and names the first unknown. Pure: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

public sealed record ResilienceDependencyRow(string Key, ResilienceFact Fact, string Timeout, string Retries, string CircuitBreaker, string Fallback, string Summary,
    ResilienceBound Bound);

public sealed record ResilienceServiceRow(string Service, IReadOnlyList<ResilienceDependencyRow> Dependencies);

/// <summary>How long one caller can wait for one dependency (retries and backoff included), or why it can't be said.</summary>
/// <param name="Calls">How many calls reach the far end of the chain for one call here (retries multiplied), when known.</param>
public sealed record ResilienceBound(TimeSpan? Value, bool Approximate, string? Unknown, int? Calls, bool NoTimeout = false)
{
    public bool Known => Value is not null;
}

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ResilienceHopState { Start, Known, Unknown, NoTimeout, NotReviewed }

/// <summary>One stop of a chain. <see cref="Text"/> says what the hop INTO this stop does.</summary>
public sealed record ResilienceChainStep(string Key, string Name, ResilienceHopState State, string Text, ResilienceLayer? Layer = null);

/// <remarks><see cref="ServicePart"/>: the wait from the first service on (the hops after the gateway), computed even when the gateway is not
/// reviewed; <see cref="WorstCase"/> is the whole path and stays unknown until every layer is known (never greener than the details).</remarks>
public sealed record ResilienceChain(string Key, string Title, IReadOnlyList<ResilienceChainStep> Steps, ResilienceBound WorstCase, string Summary, bool Assumed,
    ResilienceBound? ServicePart = null);

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ResilienceFindingKind { RetryAmplification, TimeoutOrder, NoTimeout, RetryOnPost, CircuitBreakerFanOut }

/// <summary>An honest observation. <see cref="Warning"/> false = «consider» (a heuristic or a safe case).</summary>
public sealed record ResilienceFinding(string Key, ResilienceFindingKind Kind, bool Warning, string Title, string Detail, string Service, string Dependency,
    IReadOnlyList<ResilienceEvidence> Evidence);

public sealed record ResilienceOverview(string Environment, IReadOnlyList<string> Environments, IReadOnlyList<ResilienceFactSet> Layers,
    IReadOnlyList<ResilienceServiceRow> Services, IReadOnlyList<ResilienceChain> Chains, IReadOnlyList<ResilienceFinding> Findings, int ProductionHidden)
{
    public ResilienceFactSet? Layer(ResilienceLayer layer) => Layers.FirstOrDefault(l => l.Layer == layer);
    public int DependencyCount => Services.Sum(s => s.Dependencies.Count);
    public int Computed => Chains.Count(c => c.WorstCase.Known);
}

public static class ResilienceText
{
    public const string NotConfigured = "not configured here";
    public const string NotReviewed = "not reviewed";
    public const string StandardDefaults = "standard handler, defaults not shown";
    public const string Default = "Default";
    /// <summary>The Messaging layer is missing from a result (Messaging Review did not read the snapshot).</summary>
    public const string MessagingNotRead = "Messaging Review did not read this snapshot.";
    /// <summary>Known gaps 2026-12-14: a column that is not a platform setting (an Infrastructure fact has no retries or circuit breaker).</summary>
    public const string NotPlatformSetting = "—";

    /// <summary>The layers that carry calls someone waits for (HTTP and the gateway); Messaging and Infrastructure never are part of a wait.</summary>
    public static bool Waits(ResilienceFact f) => f.Layer is ResilienceLayer.Http or ResilienceLayer.Gateway;

    /// <summary>«500 ms», «30 s», «1.5 s», «2 min», «1 min 30 s».</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.FromSeconds(1)) return $"{(int)Math.Round(t.TotalMilliseconds)} ms";
        if (t < TimeSpan.FromMinutes(1)) return $"{Number(t.TotalSeconds)} s";
        if (t < TimeSpan.FromHours(1))
        {
            var minutes = (int)t.TotalMinutes;
            var seconds = t - TimeSpan.FromMinutes(minutes);
            return seconds < TimeSpan.FromSeconds(1) ? $"{minutes} min" : $"{minutes} min {Number(Math.Round(seconds.TotalSeconds, 1))} s";
        }
        return $"{Number(Math.Round(t.TotalHours, 1))} h";
    }

    private static string Number(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

    public static string Percent(double ratio) => $"{Number(ratio * 100)} %";

    /// <summary>«HttpClient «PersonApi»» / «the route person» as the subject of a sentence: «TjenesteService's HttpClient «PersonApi»».</summary>
    public static string Who(ResilienceFact f) => f.Layer switch
    {
        ResilienceLayer.Gateway => $"the {f.Service}",
        _ => string.IsNullOrEmpty(f.Mechanism) ? f.Service : $"{f.Service}'s {f.Mechanism}",
    };

    public static string LayerName(ResilienceLayer layer) => layer switch
    {
        ResilienceLayer.Gateway => "Gateway",
        ResilienceLayer.Http => "HTTP",
        ResilienceLayer.Infrastructure => "Infrastructure",
        _ => "Messaging",
    };

    public static string Backoff(ResilienceBackoff? b)
    {
        if (b is null) return "";
        if (b.Delays is { Count: > 0 } list) return "waits " + string.Join(", ", list.Select(Duration));
        var kind = b.Kind switch
        {
            ResilienceBackoffKind.Exponential => "exponential backoff",
            ResilienceBackoffKind.Linear => "linear backoff",
            ResilienceBackoffKind.Constant => b.Delay == TimeSpan.Zero ? "immediately" : "a fixed wait",
            _ => "backoff (kind not set)",
        };
        var text = b.Delay is { } d && !(b.Kind == ResilienceBackoffKind.Constant && d == TimeSpan.Zero)
            ? (b.Kind == ResilienceBackoffKind.Constant ? $"{kind} of {Duration(d)}" : $"{kind} from {Duration(d)}")
            : kind;
        if (b.MaxDelay is { } max) text += $", at most {Duration(max)}";
        if (b.Jitter == true) text += ", with jitter";
        return text;
    }

    public static string Timeout(ResilienceFact f)
    {
        var parts = new List<string>();
        if (f.AttemptTimeout is { } a) parts.Add($"per try {Duration(a)}");
        if (f.TotalTimeout is { } t) parts.Add($"total {Duration(t)}");
        if (f.ClientTimeout is { } c) parts.Add($"HttpClient {Duration(c)}");
        foreach (var gap in f.Gaps.Where(g => g.Aspect is ResilienceAspect.AttemptTimeout or ResilienceAspect.TotalTimeout))
        {
            var what = gap.Aspect == ResilienceAspect.AttemptTimeout ? "per try" : "total";
            if (gap.Reason == StandardDefaults && parts.Count == 0 && f.Gaps.Count(x => x.Aspect is ResilienceAspect.AttemptTimeout or ResilienceAspect.TotalTimeout) == 2) { parts.Add(StandardDefaults); break; }
            parts.Add($"{what}: {gap.Reason}");
        }
        if (f.TimeoutStatus is { } status && parts.Count > 0) parts.Add($"then {status}");
        return parts.Count == 0 ? NotConfigured : string.Join(" · ", parts);
    }

    public static string Retries(ResilienceFact f)
    {
        if (f.Layer == ResilienceLayer.Infrastructure) return NotPlatformSetting;
        string text;
        if (f.Retries is { } r) text = r == 0 ? "none" : $"{r}×" + (Backoff(f.Backoff) is { Length: > 0 } b ? $" · {b}" : f.Has(ResilienceAspect.Backoff) ? $" · wait: {f.GapReason(ResilienceAspect.Backoff)}" : "");
        else text = f.GapReason(ResilienceAspect.Retries) ?? NotConfigured;
        if (f.Hedging is { } h) text += $" · hedging{(h.MaxHedgedAttempts is { } n ? $": up to {n} extra tries" : "")}{(h.Delay is { } d ? $" after {Duration(d)}" : "")}";
        else if (f.GapReason(ResilienceAspect.Hedging) is { } hg) text += $" · hedging: {hg}";
        return text;
    }

    public static string CircuitBreaker(ResilienceFact f)
    {
        if (f.Layer == ResilienceLayer.Infrastructure) return NotPlatformSetting;
        if (f.CircuitBreaker is { } cb)
        {
            var opens = cb.ConsecutiveFailures is { } n ? $"opens after {n} failures in a row"
                : cb.FailureRatio is { } ratio ? $"opens at {Percent(ratio)} failures" + (cb.MinimumThroughput is { } m || cb.SamplingDuration is not null
                    ? $" ({string.Join(" ", new[] { cb.MinimumThroughput is { } mt ? $"min {mt} calls" : null, cb.SamplingDuration is { } s ? $"in {Duration(s)}" : null }.Where(x => x is not null))})" : "")
                : "configured";
            return cb.BreakDuration is { } b ? $"{opens} · stays open {Duration(b)}" : opens;
        }
        return f.GapReason(ResilienceAspect.CircuitBreaker) ?? NotConfigured;
    }

    public static string Fallback(ResilienceFact f) => f.Layer == ResilienceLayer.Infrastructure ? NotPlatformSetting
        : f.Fallback ?? f.DeadLetter ?? f.GapReason(ResilienceAspect.Fallback) ?? NotConfigured;

    /// <summary>Known gaps 2026-12-14: an Infrastructure fact's Timeout column: the health probe or the platform's request timeout, or the gap.</summary>
    public static string InfrastructureValue(ResilienceFact f) =>
        f.Dependency == "health probe"
            ? f.GapReason(ResilienceAspect.HealthProbe) is { } probeGap ? $"health probe: {probeGap}" : string.Join(" ", f.Notes)
            : f.TotalTimeout is { } t ? $"request timeout {Duration(t)}" : $"request timeout: {f.GapReason(ResilienceAspect.TotalTimeout) ?? NotConfigured}";

    /// <summary>The plain sentence for one dependency, built from the fact and its bound only.</summary>
    public static string Summary(ResilienceFact f, ResilienceBound bound)
    {
        if (f.Layer == ResilienceLayer.Infrastructure)
            return f.Dependency == "health probe"
                ? f.GapReason(ResilienceAspect.HealthProbe) is { } probeGap
                    ? $"{f.Service}'s {f.Mechanism}: {probeGap}. Without a probe the platform cannot take an unhealthy instance out of rotation."
                    : $"{string.Join(" ", f.Notes)} Nobody waits on a probe, so there is no wait to compute."
                : f.TotalTimeout is { } platform
                    ? $"{f.Service} ({f.Mechanism}) stops waiting for its backends after {Duration(platform)}. It is not mapped to a route, so it is not part of a path's worst case."
                    : $"{f.Service} ({f.Mechanism}): {f.GapReason(ResilienceAspect.TotalTimeout) ?? NotConfigured}; the platform default applies and is not shown.";
        var who = Who(f);
        var parts = new List<string>();
        if (f.Retries is { } r) parts.Add(r == 0 ? $"{who} does not retry" : $"{who} retries {r}×{(Backoff(f.Backoff) is { Length: > 0 } b ? $" ({b})" : "")}");
        else parts.Add($"{who}'s retries: {f.GapReason(ResilienceAspect.Retries) ?? NotConfigured}");
        var timeouts = new List<string>();
        if (f.AttemptTimeout is { } a) timeouts.Add($"each try stops after {Duration(a)}");
        if (f.TotalTimeout is { } t) timeouts.Add($"the whole call stops after {Duration(t)}");
        if (f.ClientTimeout is { } c) timeouts.Add($"HttpClient.Timeout ends the call after {Duration(c)}");
        if (timeouts.Count == 0)
            timeouts.Add(f.Gaps.FirstOrDefault(g => g.Aspect is ResilienceAspect.AttemptTimeout or ResilienceAspect.TotalTimeout) is { } gap ? $"timeout: {gap.Reason}" : $"timeout: {NotConfigured}");
        parts.Add(string.Join(", ", timeouts));
        parts.Add(f.CircuitBreaker is not null ? $"the circuit breaker {CircuitBreaker(f)}" : $"circuit breaker: {CircuitBreaker(f)}");
        if (f.Fallback is { } fb) parts.Add($"fallback: {fb}");
        if (f.DeadLetter is { } dl) parts.Add($"then the message goes to {dl}");
        var sentence = $"If {f.Dependency} is down or slow: {string.Join("; ", parts)}";
        if (f.Layer == ResilienceLayer.Messaging) return sentence + ". Nobody waits for a message, so there is no wait to compute.";
        if (bound.Value is { } wait)
        {
            var after = $"{(bound.Approximate ? "about " : "")}{Duration(wait)}";
            return sentence + (f.TimeoutStatus is { } status ? $" → the caller sees {status} after at most {after}." : $" → {f.Service} gets an error after at most {after}.");
        }
        return sentence + $" → how long {f.Service} waits can't be computed: {bound.Unknown}.";
    }
}

public static class ResilienceOverviewBuilder
{
    public const string Frontend = "Frontend";
    private const int MaxChains = 60, MaxDepth = 6;

    /// <summary>The environment the page opens on: QA when there is one, else the first visible one, else Default.</summary>
    public static string DefaultEnvironment(IReadOnlyList<string> environments) =>
        environments.FirstOrDefault(e => e.Equals("QA", StringComparison.OrdinalIgnoreCase)) ?? environments.FirstOrDefault() ?? ResilienceText.Default;

    public static IReadOnlyList<string> Environments(IEnumerable<ResilienceFactSet> sets)
    {
        var all = sets.SelectMany(s => (s.Environments ?? []).Concat(s.Facts.Select(f => f.Environment))).Where(e => e != "*").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return ResilienceProduction.Visible(all.OrderBy(Order).ThenBy(e => e, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>QA first, then test environments, development, local, others; the base configuration («Default») last.</summary>
    public static int Order(string environment) => environment.ToLowerInvariant() switch
    {
        "qa" => 0,
        "tt02" or "test" or "tt" => 1,
        "development" or "dev" => 2,
        "local" => 3,
        "default" => 9,
        _ => 5,
    };

    public static ResilienceOverview Build(IReadOnlyList<ResilienceFactSet> sets, string? environment = null, IReadOnlyList<string>? services = null)
    {
        var environments = Environments(sets);
        var env = environment is { Length: > 0 } e && environments.Contains(e, StringComparer.OrdinalIgnoreCase) && !ResilienceProduction.Hidden(e) ? e : DefaultEnvironment(environments);
        var facts = sets.Where(s => s.Read).SelectMany(s => s.Facts).Where(f => ResilienceProduction.Shown(f) && f.AppliesTo(env)).ToList();

        // Bounds per fact: what the caller waits when the dependency hangs (it is down or slow).
        var bounds = new Dictionary<ResilienceFact, ResilienceBound>(ReferenceEqualityComparer.Instance);
        foreach (var f in facts) bounds[f] = Bound(f, null);

        var serviceNames = (services ?? []).Concat(facts.Select(f => f.Service)).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        var rows = serviceNames.Select(s => new ResilienceServiceRow(s, facts.Where(f => f.Service.Equals(s, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Layer).ThenBy(f => f.Dependency, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Mechanism, StringComparer.Ordinal)
            .Select((f, i) => new ResilienceDependencyRow($"{s}|{f.Layer}|{f.Dependency}|{f.Mechanism}|{i}", f,
                f.Layer == ResilienceLayer.Infrastructure ? ResilienceText.InfrastructureValue(f) : ResilienceText.Timeout(f), ResilienceText.Retries(f),
                ResilienceText.CircuitBreaker(f), ResilienceText.Fallback(f), ResilienceText.Summary(f, bounds[f]), bounds[f])).ToList())).ToList();

        var chains = Chains(sets, facts);
        var findings = Findings(facts, chains.Paths, bounds);
        return new(env, environments, sets, rows, chains.Chains, findings, sets.Sum(s => s.ProductionHidden));
    }

    // ── Worst case ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The longest one call through <paramref name="f"/> can take before the caller gets an answer or an error: (retries + 1) × the time one try
    /// can take (its attempt timeout, or the callee's own bound when shorter or when there is none) + the backoff waits, cut by the total timeout
    /// and HttpClient.Timeout. <paramref name="inner"/> is the callee's own bound (null = the callee hangs: it is down or slow).
    /// </summary>
    public static ResilienceBound Bound(ResilienceFact f, ResilienceBound? inner)
    {
        var who = ResilienceText.Who(f);
        string? unknown = null;
        var noTimeout = false;
        TimeSpan? attempt;
        if (f.AttemptTimeout is { } at) attempt = inner?.Value is { } iv && iv < at ? iv : at;
        else if (f.GapReason(ResilienceAspect.AttemptTimeout) is { } gap) { attempt = null; unknown = $"{who}'s timeout per try ({gap})"; }
        else if (inner?.Value is { } iv2) attempt = iv2;
        else if (inner is { Known: false }) { attempt = null; unknown = inner.Unknown; }
        else { attempt = null; unknown = $"{who} has no timeout for {f.Dependency}"; noTimeout = true; }

        int? retries = f.Retries ?? (f.Has(ResilienceAspect.Retries) ? null : 0);
        if (retries is null) unknown ??= $"{who}'s retries ({f.GapReason(ResilienceAspect.Retries)})";
        if (f.Hedging is not null) { retries = null; unknown ??= $"{who} uses hedging (parallel tries)"; }

        TimeSpan? waits = retries switch { 0 => TimeSpan.Zero, { } n => Delays(f.Backoff, n), _ => null };
        if (retries is > 0 && waits is null) unknown ??= $"{who}'s wait between retries ({f.GapReason(ResilienceAspect.Backoff) ?? "not set"})";

        TimeSpan? raw = attempt is { } one && retries is { } r && waits is { } w ? one * (r + 1) + w : null;
        var total = Min(f.TotalTimeout, f.ClientTimeout);
        var value = Min(raw, total);
        var approximate = value is not null && raw is not null && value == raw && ((f.Backoff?.Jitter == true && retries > 0) || inner?.Approximate == true);
        int? calls = retries is { } rr ? (rr + 1) * (inner?.Calls ?? 1) : null;
        if (value is not null) return new(value, approximate, null, calls);
        return new(null, false, unknown ?? $"{who}'s timeout", calls, noTimeout && total is null);
    }

    private static TimeSpan? Min(TimeSpan? a, TimeSpan? b) => a is null ? b : b is null ? a : a < b ? a : b;

    /// <summary>The waits between <paramref name="retries"/> retries; null when the backoff is not known.</summary>
    public static TimeSpan? Delays(ResilienceBackoff? b, int retries)
    {
        if (retries <= 0) return TimeSpan.Zero;
        if (b is null) return null;
        TimeSpan Cap(TimeSpan d) => b.MaxDelay is { } max && d > max ? max : d;
        if (b.Delays is { Count: > 0 } list) return Enumerable.Range(0, retries).Select(i => Cap(list[Math.Min(i, list.Count - 1)])).Aggregate(TimeSpan.Zero, (x, y) => x + y);
        if (b.Delay is not { } d || b.Kind is null) return null;
        return b.Kind switch
        {
            ResilienceBackoffKind.Constant => Enumerable.Range(1, retries).Select(_ => Cap(d)).Aggregate(TimeSpan.Zero, (x, y) => x + y),
            ResilienceBackoffKind.Linear => Enumerable.Range(1, retries).Select(i => Cap(d * i)).Aggregate(TimeSpan.Zero, (x, y) => x + y),
            ResilienceBackoffKind.Exponential => Enumerable.Range(0, retries).Select(i => Cap(d * Math.Pow(2, i))).Aggregate(TimeSpan.Zero, (x, y) => x + y),
            _ => null,
        };
    }

    // ── Chains ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record ChainResult(IReadOnlyList<ResilienceChain> Chains, IReadOnlyList<IReadOnlyList<ResilienceFact>> Paths);

    private static ChainResult Chains(IReadOnlyList<ResilienceFactSet> sets, IReadOnlyList<ResilienceFact> facts)
    {
        var gatewaySet = sets.FirstOrDefault(s => s.Layer == ResilienceLayer.Gateway);
        var gatewayRead = gatewaySet?.Read == true;
        var http = facts.Where(f => f.Layer == ResilienceLayer.Http).ToList();
        var gateway = facts.Where(f => f.Layer == ResilienceLayer.Gateway).ToList();

        // With Gateway Review: where the gateway sends users. Without it: every service with HTTP calls (assumed to be behind the gateway).
        var roots = gatewayRead
            ? gateway.Select(g => (Gateway: (ResilienceFact?)g, Root: g.DependencyService ?? g.Dependency)).ToList()
            : http.Select(f => f.Service).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).Select(s => ((ResilienceFact?)null, s)).ToList();

        var paths = new List<(ResilienceFact? Gateway, string Root, List<ResilienceFact> Hops)>();
        foreach (var (g, root) in roots)
        {
            var found = new List<List<ResilienceFact>>();
            Walk(root, [], new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root }, http, found);
            if (found.Count == 0) found.Add([]);
            foreach (var hops in found) { if (paths.Count < MaxChains) paths.Add((g, root, hops)); }
        }

        var chains = new List<ResilienceChain>();
        var proxyName = gateway.FirstOrDefault()?.Service ?? "Proxy";
        foreach (var (g, root, hops) in paths)
        {
            var steps = new List<ResilienceChainStep> { new("frontend", Frontend, ResilienceHopState.Start, "The user waits here for the answer.") };
            // Bounds from the far end inwards: the last service hangs (it is down or slow).
            var hopBounds = new ResilienceBound[hops.Count];
            ResilienceBound? inner = null;
            for (var i = hops.Count - 1; i >= 0; i--) { hopBounds[i] = Bound(hops[i], inner); inner = hopBounds[i]; }
            ResilienceBound worst;
            if (g is not null)
            {
                var gb = Bound(g, inner);
                steps.Add(new("gateway", g.Service, ResilienceHopState.Start, $"{g.Service} receives the user's request.", ResilienceLayer.Gateway));
                steps.Add(Step(root, g, gb));
                worst = gb;
            }
            else
            {
                var why = gatewaySet?.Note ?? GatewayResilienceFactSourceStub.Note;
                steps.Add(new("gateway", proxyName, ResilienceHopState.NotReviewed, $"{proxyName}: {ResilienceText.NotReviewed} ({why})", ResilienceLayer.Gateway));
                steps.Add(new($"svc-{root}", root, ResilienceHopState.NotReviewed, $"How {proxyName} calls {root}: {ResilienceText.NotReviewed}.", ResilienceLayer.Gateway));
                worst = new(null, false, $"{proxyName}'s timeout and retries are {ResilienceText.NotReviewed} ({why.TrimEnd('.')})", null);
            }
            for (var i = 0; i < hops.Count; i++) steps.Add(Step(hops[i].DependencyService ?? hops[i].Dependency, hops[i], hopBounds[i]));

            var title = string.Join(" → ", steps.Select(s => s.Name));
            var servicePart = hops.Count > 0 ? hopBounds[0] : null;
            string summary;
            if (worst.Value is { } w)
                summary = $"Worst case the user waits {(worst.Approximate ? "about " : "")}{ResilienceText.Duration(w)}{(worst.Calls is > 1 ? $"; up to {worst.Calls} calls reach {steps[^1].Name} for one request" : "")}.";
            else if (g is null && servicePart is { Value: { } sp })
                summary = $"Can't compute the whole wait: {worst.Unknown}. From {root} on, the wait is at most {(servicePart.Approximate ? "about " : "")}{ResilienceText.Duration(sp)}"
                    + (servicePart.Calls is > 1 ? $"; up to {servicePart.Calls} calls reach {steps[^1].Name} for one request." : ".");
            else if (g is null && servicePart is { } unknownPart)
                summary = $"Can't compute: {worst.Unknown}; from {root} on, {unknownPart.Unknown}.";
            else
                summary = $"Can't compute: {worst.Unknown}." + (hops.Count > 0 && hopBounds[0].Value is { } part
                    ? $" Known part: {hops[0].Service} waits at most {(hopBounds[0].Approximate ? "about " : "")}{ResilienceText.Duration(part)} for {hops[0].Dependency}." : "");
            chains.Add(new($"chain-{chains.Count}", title, steps, worst, summary, !gatewayRead, servicePart));
        }
        return new(chains, [.. paths.Select(p => (IReadOnlyList<ResilienceFact>)[.. (p.Gateway is null ? Array.Empty<ResilienceFact>() : [p.Gateway]), .. p.Hops])]);
    }

    private static ResilienceChainStep Step(string name, ResilienceFact hop, ResilienceBound bound)
    {
        var state = bound.Known ? ResilienceHopState.Known : bound.NoTimeout ? ResilienceHopState.NoTimeout : ResilienceHopState.Unknown;
        var text = $"{ResilienceText.Who(hop)} → {hop.Dependency}: retries {ResilienceText.Retries(hop)}; timeout {ResilienceText.Timeout(hop)}; "
            + (bound.Value is { } v ? $"waits at most {(bound.Approximate ? "about " : "")}{ResilienceText.Duration(v)}." : $"wait can't be computed: {bound.Unknown}.");
        return new($"svc-{name}", name, state, text, hop.Layer);
    }

    private static void Walk(string service, List<ResilienceFact> path, HashSet<string> seen, IReadOnlyList<ResilienceFact> http, List<List<ResilienceFact>> found)
    {
        if (found.Count >= MaxChains) return;
        var next = http.Where(f => f.Service.Equals(service, StringComparison.OrdinalIgnoreCase)).ToList();
        if (next.Count == 0 || path.Count >= MaxDepth) { if (path.Count > 0) found.Add([.. path]); return; }
        foreach (var f in next)
        {
            var target = f.DependencyService;
            path.Add(f);
            if (target is not null && seen.Add(target)) { Walk(target, path, seen, http, found); seen.Remove(target); }
            else found.Add([.. path]);
            path.RemoveAt(path.Count - 1);
        }
    }

    // ── Findings ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public const int FanOutCallers = 3;

    private static List<ResilienceFinding> Findings(IReadOnlyList<ResilienceFact> facts, IReadOnlyList<IReadOnlyList<ResilienceFact>> paths,
        IReadOnlyDictionary<ResilienceFact, ResilienceBound> bounds)
    {
        var list = new List<ResilienceFinding>();
        void Add(ResilienceFinding f) { if (list.All(x => x.Key != f.Key)) list.Add(f); }

        // Retries stacked across layers: two or more hops of one path retry.
        foreach (var path in paths)
        {
            var retrying = path.Where(h => h.Retries is > 0).ToList();
            if (retrying.Count < 2) continue;
            var product = retrying.Aggregate(1, (x, h) => x * (h.Retries!.Value + 1));
            var last = path[^1];
            Add(new($"amp|{string.Join(">", path.Select(h => h.Service + "/" + h.Mechanism))}", ResilienceFindingKind.RetryAmplification, true,
                $"Retries stack up: up to {product} calls to {last.Dependency} for one request",
                string.Join(" · ", retrying.Select(h => $"{ResilienceText.Who(h)} tries {h.Retries + 1}×")) + $" → {string.Join(" × ", retrying.Select(h => h.Retries + 1))} = {product} tries when {last.Dependency} is down. Retrying in one layer is usually enough.",
                path[0].Service, last.Dependency, [.. retrying.SelectMany(h => h.Evidence.Take(1))]));
        }

        foreach (var f in facts.Where(ResilienceText.Waits))
        {
            var who = ResilienceText.Who(f);
            var total = Min(f.TotalTimeout, f.ClientTimeout);
            // A per-try timeout longer than the whole call's: the outer one cancels first.
            if (f.AttemptTimeout is { } a && total is { } t && a > t)
                Add(new($"order|self|{f.Service}|{f.Mechanism}|{f.Dependency}", ResilienceFindingKind.TimeoutOrder, true,
                    $"{f.Service} → {f.Dependency}: the timeout per try is longer than the whole call's",
                    $"{who} lets one try run {ResilienceText.Duration(a)}, but the whole call stops after {ResilienceText.Duration(t)}: the outer timeout cancels first, and no retry happens after a slow try.",
                    f.Service, f.Dependency, f.Evidence));
            // HttpClient.Timeout cancels before the configured retries can finish.
            if (f.ClientTimeout is { } c && f.Retries is > 0 && Bound(f with { ClientTimeout = null, TotalTimeout = null }, null).Value is { } raw && raw > c)
                Add(new($"order|client|{f.Service}|{f.Mechanism}", ResilienceFindingKind.TimeoutOrder, true,
                    $"{f.Service} → {f.Dependency}: HttpClient.Timeout ends the call before the retries finish",
                    $"{who}'s {f.Retries} retries can take up to {ResilienceText.Duration(raw)}, but HttpClient.Timeout cancels the whole call after {ResilienceText.Duration(c)}: the later retries never run.",
                    f.Service, f.Dependency, f.Evidence));

            // No timeout at all.
            if (f.AttemptTimeout is null && f.TotalTimeout is null && f.ClientTimeout is null
                && !f.Has(ResilienceAspect.AttemptTimeout) && !f.Has(ResilienceAspect.TotalTimeout))
                Add(new($"none|{f.Service}|{f.Mechanism}|{f.Dependency}", ResilienceFindingKind.NoTimeout, true,
                    $"No timeout: {f.Service} → {f.Dependency}",
                    $"{who} sets no timeout and no resilience timeout. When {f.Dependency} hangs, {f.Service} waits as long as the platform default allows (HttpClient's built-in default is not shown here).",
                    f.Service, f.Dependency, f.Evidence));

            // A retry on a non-idempotent call.
            var mayRetry = f.Retries is > 0 || (f.Retries is null && f.StandardHandler && f.Has(ResilienceAspect.Retries));
            if (mayRetry && f.Methods.Contains("POST", StringComparer.OrdinalIgnoreCase))
                Add(new($"post|{f.Service}|{f.Mechanism}", ResilienceFindingKind.RetryOnPost, !f.IdempotencyKey,
                    f.IdempotencyKey ? $"{f.Service} → {f.Dependency} retries a POST that carries an Idempotency-Key" : $"{f.Service} → {f.Dependency} {(f.Retries is > 0 ? "retries" : "may retry")} a POST",
                    f.IdempotencyKey
                        ? $"{who} {(f.Retries is > 0 ? $"retries {f.Retries}×" : "may retry (standard handler)")} and sends POST requests with an Idempotency-Key header: a repeat is safe if {f.Dependency} honours the key."
                        : $"{who} {(f.Retries is > 0 ? $"retries {f.Retries}×" : "uses the standard handler, which may retry")} and sends POST requests. A POST is not safe to repeat: when the first try reached {f.Dependency} but the answer was lost, the retry does the work twice. Limit retries to safe methods or send an idempotency key.",
                    f.Service, f.Dependency, f.Evidence));
        }

        // A dependency many services call, without a circuit breaker on some callers (a heuristic: «consider»).
        foreach (var group in facts.Where(f => ResilienceText.Waits(f) && f.DependencyService is not null)
                     .GroupBy(f => f.DependencyService!, StringComparer.OrdinalIgnoreCase))
        {
            var callers = group.Select(f => f.Service).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (callers < FanOutCallers) continue;
            foreach (var f in group.Where(f => f.CircuitBreaker is null && !f.Has(ResilienceAspect.CircuitBreaker)))
                Add(new($"cb|{f.Service}|{f.Mechanism}|{group.Key}", ResilienceFindingKind.CircuitBreakerFanOut, false,
                    $"Consider a circuit breaker on {f.Service} → {group.Key}",
                    $"{callers} services call {group.Key}. Without a circuit breaker, {f.Service} keeps sending calls while {group.Key} is down, which adds load when it tries to recover.",
                    f.Service, group.Key, f.Evidence));
        }

        // The inner call may outlast the outer one: the outer cancels first.
        foreach (var f in facts.Where(f => ResilienceText.Waits(f) && f.DependencyService is not null))
        {
            var outer = f.AttemptTimeout ?? Min(f.TotalTimeout, f.ClientTimeout);
            if (outer is not { } o) continue;
            foreach (var inner in facts.Where(x => x.Layer == ResilienceLayer.Http && x.Service.Equals(f.DependencyService, StringComparison.OrdinalIgnoreCase)))
            {
                var innerLimit = bounds.TryGetValue(inner, out var b) && b.Value is { } v ? v : Min(inner.TotalTimeout, inner.ClientTimeout);
                if (innerLimit is not { } il || il <= o) continue;
                Add(new($"order|{f.Service}|{f.Mechanism}|{inner.Service}|{inner.Mechanism}", ResilienceFindingKind.TimeoutOrder, true,
                    $"{inner.Service} may wait longer for {inner.Dependency} than {f.Service} waits for {inner.Service}",
                    $"{ResilienceText.Who(f)} gives up on {inner.Service} after {ResilienceText.Duration(o)}{(f.AttemptTimeout is not null ? " per try" : "")}, but {ResilienceText.Who(inner)} may wait up to {ResilienceText.Duration(il)} for {inner.Dependency}: the outer call cancels first, and the inner retries are wasted work.",
                    f.Service, inner.Dependency, [.. f.Evidence.Take(1), .. inner.Evidence.Take(1)]));
            }
        }

        return [.. list.OrderByDescending(f => f.Warning).ThenBy(f => f.Kind).ThenBy(f => f.Title, StringComparer.OrdinalIgnoreCase)];
    }

    // ── Readiness ──────────────────────────────────────────────────────────────────────────────────────────────────────

    public const string Area = "resilience";

    /// <summary>
    /// What the overview can be trusted for, as facts for the shared readiness engine: no snapshot or no HTTP evidence blocks; a layer that was not
    /// reviewed, values BirkNext cannot see and paths whose wait can't be computed are limits. Findings are not readiness (they are results).
    /// </summary>
    public static IReadOnlyList<ReadinessFact> Readiness(ResilienceOverview? overview, bool snapshotSelected, string sourceAnalysisHref = "source-analysis")
    {
        var facts = new List<ReadinessFact>();
        if (!snapshotSelected || overview is null)
        {
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, "No source snapshot", "import the project's source in Source Analysis first", new("Open Source Analysis", sourceAnalysisHref)));
            return facts;
        }
        var http = overview.Layer(ResilienceLayer.Http);
        if (http is null || http.State == ResilienceSourceState.NotAnalysed)
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, "HTTP resilience not read", http?.Note ?? HttpResilienceFactSource.NotAnalysed, new("Open Source Analysis", sourceAnalysisHref)));
        else if (http.State == ResilienceSourceState.NothingFound)
            facts.Add(ReadinessFact.Limit(ReadinessAreas.Sources, "No HttpClient registrations found", "the HTTP layer is empty; calls made another way are not read"));
        else
            facts.Add(ReadinessFact.Ok(ReadinessAreas.Sources, "HTTP layer read", $"{http.Facts.Count(f => f.AppliesTo(overview.Environment))} calls in {overview.Environment}"));

        foreach (var layer in new[] { ResilienceLayer.Gateway, ResilienceLayer.Messaging, ResilienceLayer.Infrastructure })
        {
            var set = overview.Layer(layer);
            // Known gaps 2026-12-14: a result without the Infrastructure layer (an older API) adds nothing; one with it is read or a limit.
            if (layer == ResilienceLayer.Infrastructure && set is null) continue;
            if (set is { Read: true }) facts.Add(ReadinessFact.Ok(ReadinessAreas.Sources, $"{ResilienceText.LayerName(layer)} layer read"));
            else facts.Add(ReadinessFact.Limit(ReadinessAreas.Sources, $"{ResilienceText.LayerName(layer)} layer {ResilienceText.NotReviewed}",
                (set?.Note ?? (layer == ResilienceLayer.Gateway ? GatewayResilienceFactSourceStub.Note : ResilienceText.MessagingNotRead)).TrimEnd('.')));
        }

        // «Not stated in Terraform» is a limit, never a pass.
        var notStated = overview.Services.SelectMany(s => s.Dependencies).Count(d => d.Fact.Layer == ResilienceLayer.Infrastructure && d.Fact.Gaps.Count > 0);
        if (notStated > 0) facts.Add(ReadinessFact.Limit(ReadinessAreas.Evidence, "Not stated in Terraform",
            $"{notStated} health {(notStated == 1 ? "probe or platform timeout is" : "probes or platform timeouts are")} not stated (or not read) in Terraform"));
        var gaps = overview.Services.SelectMany(s => s.Dependencies).Count(d => d.Fact.Layer != ResilienceLayer.Infrastructure && d.Fact.Gaps.Count > 0);
        if (gaps > 0) facts.Add(ReadinessFact.Limit(ReadinessAreas.Evidence, "Some values are not shown",
            $"{gaps} {(gaps == 1 ? "call uses" : "calls use")} standard handler defaults or configuration BirkNext cannot resolve"));
        var unknown = overview.Chains.Count(c => !c.WorstCase.Known);
        if (unknown > 0) facts.Add(ReadinessFact.Limit(ReadinessAreas.Evidence, "Worst-case wait not computed for every path", $"{unknown} of {overview.Chains.Count} paths: can't compute"));
        if (overview.ProductionHidden > 0) facts.Add(ReadinessFact.Info(ReadinessAreas.Scope, "Production is not shown", $"{overview.ProductionHidden} production environment files left out"));
        return facts;
    }

    // ── Suggested manual check (text only; never added to a testplan from here) ─────────────────────────────────────────

    /// <summary>A Norwegian manual check for slow or down dependencies, one step per dependency of the chosen environment that maps to a service.</summary>
    public static IReadOnlyList<string> SuggestedCase(ResilienceOverview overview) =>
        [.. overview.Services.SelectMany(s => s.Dependencies).Where(d => d.Fact.Layer == ResilienceLayer.Http && d.Fact.DependencyService is not null)
            .Select(d => $"Stopp eller forsink {d.Fact.Dependency} i {overview.Environment}, og kall {d.Fact.Service}. Forventet: "
                + (d.Bound.Value is { } v ? $"{d.Fact.Service} svarer med en feil innen {(d.Bound.Approximate ? "omtrent " : "")}{ResilienceText.Duration(v)}" : $"{d.Fact.Service} svarer med en feil (ventetiden kan ikke regnes ut: {d.Bound.Unknown})")
                + (d.Fact.Retries is > 0 ? $", etter {d.Fact.Retries + 1} forsøk" : "") + ", og kommer seg når tjenesten er tilbake.")
            .Distinct()];
}
