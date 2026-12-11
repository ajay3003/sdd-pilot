using System.Globalization;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// Planlegg og klargjør (2026-12-07, user: «Suggest the technical fields from the case's own text, for the tester to accept»): values a case already
/// states elsewhere — the system («SkoleService»), the environment («QA»), the tool («k6»), the expected response («95 % innen 5 sekunder»), the test
/// type from the plan («Ytelsestest») — offered for its EMPTY fields, each with where it was found. Deterministic text reading, never a guess from a
/// title word alone; nothing is filled in until the tester accepts. Also reads a load test's figures for «Kjør i Performance Test Review».
/// </summary>
public static partial class CaseFillSuggestions
{
    /// <param name="Key">The technical field key («system», «environment» …), <see cref="TestTypeKey"/> for the case's Testtype, «perf.*» for a
    /// performance field (<see cref="CaseTypeSections.PerformanceFields"/>), or <see cref="EnvironmentPrerequisitesKey"/>.</param>
    public sealed record Suggestion(string Key, string Label, string Value, string Basis);

    /// <summary>A load test's figures as the case states them. <see cref="PerHour"/> is the rate converted to per hour.</summary>
    public sealed record LoadFigures(long? Total, string? TotalUnit, double? PerHour, string? RateText, double? Percentile, double? WithinMs, string? TargetText)
    {
        public bool Any => Total is not null || PerHour is not null || WithinMs is not null;

        /// <summary>«10 000 rapporter · 2 000 per time · 95 % innen 5 sekunder».</summary>
        public string Summary => string.Join(" · ", new[]
        {
            Total is { } t ? $"{t.ToString("N0", Nb)} {TotalUnit}".Trim() : null, RateText, TargetText,
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    /// <summary>The «Før du starter → Tilgang og miljø» field (not a technical field).</summary>
    public const string EnvironmentPrerequisitesKey = "before.environment";
    /// <summary>2026-12-07: the case's one «Testtype» (<see cref="TestCaseType"/>), suggested next to the Testtype choice, not in a detail section.</summary>
    public const string TestTypeKey = "testtype";
    /// <summary>A performance field's suggestion key: «perf.» + <see cref="CaseTypeSections.PerformanceField.Key"/>.</summary>
    public const string PerformancePrefix = "perf.";

    /// <summary>The current value of a suggestion's field in the form.</summary>
    public static string? Current(PlanPreparePresentation.CaseForm form, string key) =>
        key == EnvironmentPrerequisitesKey ? form.EnvironmentPrerequisites
        : key == TestTypeKey ? form.TestType?.ToString()
        : key.StartsWith(PerformancePrefix, StringComparison.Ordinal)
            ? CaseTypeSections.PerformanceFields.FirstOrDefault(f => f.Key == key[PerformancePrefix.Length..]) is { } pf && form.Performance is { } p ? pf.Get(p) : null
        : form.Technical.GetValueOrDefault(key);

    /// <summary>Puts a suggestion into the form (saved only with «Lagre»).</summary>
    public static void Apply(PlanPreparePresentation.CaseForm form, Suggestion s)
    {
        if (s.Key == EnvironmentPrerequisitesKey) form.EnvironmentPrerequisites = s.Value;
        else if (s.Key == TestTypeKey) { if (Enum.TryParse<TestCaseType>(s.Value, out var t)) form.TestType = t; }
        else if (s.Key.StartsWith(PerformancePrefix, StringComparison.Ordinal))
        {
            if (CaseTypeSections.PerformanceFields.FirstOrDefault(f => f.Key == s.Key[PerformancePrefix.Length..]) is { } pf)
                form.Performance = pf.Set(form.Performance ?? new PerformanceCaseDetails(), s.Value);
        }
        else form.Technical[s.Key] = s.Value;
    }

    /// <summary>Whether the case shows a detail section with technical fields (Verktøy, System …): a technical case, or a type that has one.</summary>
    public static bool HasSection(PlanPreparePresentation.CaseForm form) => Technical(form)
        || form.SectionType is TestCaseType.Performance or TestCaseType.Security or TestCaseType.ApiContract or TestCaseType.Integration or TestCaseType.Accessibility or TestCaseType.Privacy;

    /// <summary>Testform Teknisk, or carried out with a tool or automated.</summary>
    public static bool Technical(PlanPreparePresentation.CaseForm form) =>
        form.TestKind == ScenarioTestKind.Technical || form.ExecutionMethod is TestExecutionMethod.ToolAssisted or TestExecutionMethod.Automated;

    private static readonly CultureInfo Nb = CultureInfo.GetCultureInfo("nb-NO");

    /// <summary>The short name a tester uses for an environment kind («QA», «DEV» …); null for a custom one.</summary>
    public static string? KindLabel(BirkNext.Web.Models.FrontendEnvironmentType type) => type switch
    {
        BirkNext.Web.Models.FrontendEnvironmentType.Local => "Lokalt",
        BirkNext.Web.Models.FrontendEnvironmentType.Development => "DEV",
        BirkNext.Web.Models.FrontendEnvironmentType.QA => "QA",
        BirkNext.Web.Models.FrontendEnvironmentType.Test => "TEST",
        BirkNext.Web.Models.FrontendEnvironmentType.RC => "RC",
        BirkNext.Web.Models.FrontendEnvironmentType.Production => "Produksjon",
        _ => null,
    };

    /// <summary>Every text of the case, labelled by where it is (original and Norwegian).</summary>
    public static IReadOnlyList<(string Where, string Text)> Texts(PlanPreparePresentation.CaseForm form)
    {
        var list = new List<(string, string)>
        {
            ("Tittel", form.Title), ("Tittel", form.TranslatedTitle ?? ""), ("Formål", form.Purpose), ("Formål", form.TranslatedPurpose),
            ("Forutsetninger", form.Preconditions), ("Forutsetninger", form.TranslatedPreconditions), ("Tilgang og miljø", form.EnvironmentPrerequisites),
            ("Testdata", form.TestDataDescription), ("Samlet forventet resultat", form.ExpectedResult), ("Samlet forventet resultat", form.TranslatedExpected),
        };
        for (var i = 0; i < form.Steps.Count; i++)
        {
            var s = form.Steps[i];
            list.Add(($"Steg {i + 1}", $"{s.Action}\n{s.Expected}"));
            list.Add(($"Steg {i + 1}", $"{s.TranslatedAction}\n{s.TranslatedExpected}"));
        }
        return [.. list.Where(x => !string.IsNullOrWhiteSpace(x.Item2))];
    }

    /// <summary>Suggestions for the case's empty fields. A technical field is suggested only for a technical case.</summary>
    /// <param name="modules">The project's modules («System eller komponent» is chosen from them).</param>
    /// <param name="caseModule">The module the case's scenario belongs to.</param>
    /// <param name="activeEnvironment">The active Target Environment of System Settings: its name and kind («QA», «DEV» …; null for Custom).</param>
    public static IReadOnlyList<Suggestion> For(PlanPreparePresentation.CaseForm form, string? planName, IReadOnlyList<string>? modules = null, string? caseModule = null,
        (string Name, string? Kind)? activeEnvironment = null)
    {
        var texts = Texts(form);
        var result = new List<Suggestion>();
        void Offer(string key, string label, (string Value, string Where)? found, string? basis = null)
        {
            if (found is not { } f || string.IsNullOrWhiteSpace(f.Value)) return;
            if (!string.IsNullOrWhiteSpace(Current(form, key))) return;
            result.Add(new(key, label, f.Value, basis ?? $"fra {f.Where}"));
        }

        // 2026-12-07 (user: «Tilgang og miljø suggests Dev-miljø, but we have QA miljø activated in system settings»): the active Target Environment
        // is the suggestion; a different environment the text names (often an old «dev» in a step) is only pointed out, never suggested over it.
        var environment = First(texts, Environment);
        if (activeEnvironment is { Name.Length: > 0 } active)
        {
            var value = active.Kind is { } k && !active.Name.Contains(k, StringComparison.OrdinalIgnoreCase) ? $"{k}-miljøet ({active.Name})"
                : active.Kind is { } k2 ? $"{k2}-miljøet" : active.Name;
            var other = environment is { } te && !string.Equals(te.Value, active.Kind, StringComparison.OrdinalIgnoreCase)
                && !active.Name.Contains(te.Value, StringComparison.OrdinalIgnoreCase) ? $"; {te.Where} nevner {te.Value} – sjekk at teksten stemmer" : "";
            Offer(EnvironmentPrerequisitesKey, "Tilgang og miljø", (value, ""), $"aktivt miljø i System Settings{other}");
        }
        else Offer(EnvironmentPrerequisitesKey, "Tilgang og miljø", environment is { } env ? ($"{env.Value}-miljøet", env.Where) : null);
        // 2026-12-07: a load test is suggested the type Ytelse (from its plan's name, or a rate and a response-time target in its text).
        if (form.TestType is null && form.DerivedType != TestCaseType.Performance)
        {
            if (PerformancePlan(planName) is not null) result.Add(new(TestTypeKey, "Testtype", nameof(TestCaseType.Performance), $"fra testplanen «{planName}»"));
            else if (IsPerformance(form, null)) result.Add(new(TestTypeKey, "Testtype", nameof(TestCaseType.Performance), "lastmål og svartidskrav i teksten"));
        }
        if (form.EffectiveType == TestCaseType.Performance)
        {
            // The performance fields from the figures the text states (the fields themselves are read first wherever figures are used).
            var load = LoadFromText(form);
            Offer(PerformancePrefix + "workload", "Arbeidsmengde", load.Total is { } total ? ($"{total.ToString("N0", Nb)} {load.TotalUnit}".Trim(), "teksten") : null);
            Offer(PerformancePrefix + "arrivalRate", "Ankomstrate", load.RateText is { } rate ? (rate, "teksten") : null);
            Offer(PerformancePrefix + "acceptanceCriteria", "Akseptansekriterier", load.TargetText is { } target ? (target, "teksten") : null);
        }
        if (!HasSection(form)) return result;
        // A system the text names is used in the module list's spelling when it is a module; else the scenario's own module; else the name as written.
        var named = First(texts, System);
        var asModule = named is { } n && modules?.FirstOrDefault(m => string.Equals(m, n.Value, StringComparison.OrdinalIgnoreCase)) is { } match ? (match, n.Where) : ((string, string)?)null;
        Offer("system", "System eller komponent", asModule ?? (caseModule is { Length: > 0 } cm ? (cm, "modulen scenarioet hører til") : named),
            asModule is null && caseModule is { Length: > 0 } ? "modulen scenarioet hører til" : null);
        // «Miljø» is not suggested: empty means the active Target Environment (2026-12-07, user), chosen in the field's own list.
        Offer("tools", "Verktøy", First(texts, Tool));
        Offer("response", "Forventet respons", First(texts, ResponseTarget));
        Offer("objective", "Testmål", FirstSentence(form.TranslatedPurpose) is { } np ? (np, "Formål") : FirstSentence(form.Purpose) is { } op ? (op, "Formål") : null);
        return result;
    }

    /// <summary>A plan named for performance or load («Ytelsestest», «Lasttest», «Performance») is technical work of the «Annen teknisk» type.</summary>
    public static TestWorkCategory? PerformancePlan(string? planName) =>
        planName is { Length: > 0 } && PerformanceWords().IsMatch(planName) ? TestWorkCategory.TechnicalOther : null;

    /// <summary>A load or performance test: named so in its plan or text, or stating a rate together with a response-time target.</summary>
    public static bool IsPerformance(PlanPreparePresentation.CaseForm form, string? planName)
    {
        if (form.EffectiveType == TestCaseType.Performance) return true;
        var all = string.Join("\n", Texts(form).Select(t => t.Text));
        if (PerformancePlan(planName) is not null || PerformanceWords().IsMatch(all)) return Load(all).Any;
        var load = Load(all);
        return load.PerHour is not null && load.WithinMs is not null;
    }

    /// <summary>2026-12-07: a load test's figures from its performance fields first (Arbeidsmengde, Ankomstrate, Samtidige brukere,
    /// Akseptansekriterier), each missing figure from the case's text.</summary>
    public static LoadFigures Load(PlanPreparePresentation.CaseForm form)
    {
        var text = LoadFromText(form);
        if (form.Performance is not { } p) return text;
        var fields = Load(string.Join("\n", new[] { p.Workload, p.ArrivalRate, p.Concurrency, p.AcceptanceCriteria }.Where(v => !string.IsNullOrWhiteSpace(v))));
        // A total stated only in the workload field («10 000 rapporter») still counts: the field is the total by its meaning.
        var only = fields.Total is null && p.Workload is { Length: > 0 } w ? TotalOnly(w) : null;
        return new(fields.Total ?? only?.N ?? text.Total, fields.Total is not null ? fields.TotalUnit : only is { } o ? o.Unit : text.TotalUnit,
            fields.PerHour ?? text.PerHour, fields.RateText ?? text.RateText,
            fields.WithinMs is not null ? fields.Percentile : text.Percentile, fields.WithinMs ?? text.WithinMs, fields.TargetText ?? text.TargetText);
    }

    private static (long N, string? Unit)? TotalOnly(string workload) =>
        Regex.Match(workload, @"(?<n>\d[\d\s .]*\d|\d)\s*(?<u>\p{L}+)?") is { Success: true } m && Number(m.Groups["n"].Value) is { } n ? ((long)n, m.Groups["u"].Success ? m.Groups["u"].Value.ToLowerInvariant() : null) : null;

    private static LoadFigures LoadFromText(PlanPreparePresentation.CaseForm form) => Load(string.Join("\n", Texts(form).Select(t => t.Text)));

    public static LoadFigures Load(string text)
    {
        long? total = null; string? unit = null;
        foreach (Match m in TotalPattern().Matches(text))
        {
            if (RateTail().IsMatch(text[(m.Index + m.Length)..])) continue;
            total = Number(m.Groups["n"].Value) is { } n ? (long)n : null; unit = m.Groups["u"].Value.ToLowerInvariant();
            if (total is not null) break;
        }
        double? perHour = null; string? rateText = null;
        if (RatePattern().Match(text) is { Success: true } r && Number(r.Groups["n"].Value) is { } rate)
        {
            var per = r.Groups["per"].Value.ToLowerInvariant();
            perHour = per.StartsWith("t") || per.StartsWith("h") ? rate : per.StartsWith("m") ? rate * 60 : rate * 3600;
            rateText = Clean(r.Value);
        }
        double? percentile = null, withinMs = null; string? target = null;
        if (TargetPattern().Match(text) is { Success: true } t && Number(t.Groups["p"].Value) is { } p && Number(t.Groups["v"].Value) is { } v)
        {
            percentile = p;
            withinMs = t.Groups["u"].Value.StartsWith("ms", StringComparison.OrdinalIgnoreCase) || t.Groups["u"].Value.StartsWith("milli", StringComparison.OrdinalIgnoreCase) ? v : v * 1000;
            target = Clean(t.Value);
        }
        return new(total, unit, perHour, rateText, percentile, withinMs, target);
    }

    /// <summary>The Performance Test Review link for a load test: a new, unsaved definition with the case's figures (nothing runs by itself).</summary>
    public static string PerformanceReviewHref(string caseTitle, LoadFigures load)
    {
        var query = new List<string> { $"fromCase={Uri.EscapeDataString(caseTitle)}" };
        if (load.PerHour is { } ph) query.Add($"ratePerHour={ph.ToString(CultureInfo.InvariantCulture)}");
        if (load.Total is { } t) query.Add($"total={t.ToString(CultureInfo.InvariantCulture)}");
        if (load.WithinMs is { } ms) query.Add($"targetMs={ms.ToString(CultureInfo.InvariantCulture)}");
        if (load.Percentile is { } pc) query.Add($"percentile={pc.ToString(CultureInfo.InvariantCulture)}");
        return "performance-test-review?" + string.Join("&", query);
    }

    /// <summary>The steps are already checks of a Performance Test Review report (so the conversion is not offered again).</summary>
    public static bool AreReportChecks(PlanPreparePresentation.CaseForm form) =>
        form.Steps.Count > 0 && form.Steps.All(s => (s.Action + s.TranslatedAction).Contains("rapporten", StringComparison.OrdinalIgnoreCase)
            || (s.Action + s.TranslatedAction).Contains("Performance Test Review", StringComparison.OrdinalIgnoreCase));

    /// <summary>The steps of a load test as checks of the Performance Test Review report, from the case's own figures (replaces the form's steps;
    /// saved only with «Lagre», «Forkast endringer» restores them).</summary>
    public static IReadOnlyList<(string Action, string Expected)> ReportChecks(LoadFigures load)
    {
        var list = new List<(string, string)> { ("Åpne kjøringen i Performance Test Review (lasten fra dette testtilfellet).", "Kjøringen er fullført, og rapporten vises.") };
        if (load.RateText is not null || load.Total is not null)
            list.Add(("Kontroller arbeidsmengden i rapporten.", string.Join("; ", new[] { load.RateText, load.Total is { } t ? $"totalt {t.ToString("N0", Nb)} {load.TotalUnit}".Trim() : null }.OfType<string>()) + "."));
        if (load.TargetText is not null) list.Add(("Kontroller responstiden i rapporten.", $"{load.TargetText}."));
        list.Add(("Kontroller feilraten i rapporten.", "Ingen feilede forespørsler, eller under grensen som er avtalt."));
        return list;
    }

    public static void ToReportChecks(PlanPreparePresentation.CaseForm form, LoadFigures load)
    {
        form.Steps.Clear();
        foreach (var (action, expected) in ReportChecks(load))
        {
            var row = new PlanPreparePresentation.StepRow { Action = action, Expected = expected };
            if (form.HasTranslation) { row.TranslatedAction = action; row.TranslatedExpected = expected; }
            form.Steps.Add(row);
        }
    }

    // ── Readers ──────────────────────────────────────────────────────────────────────────────────────────────────

    public static string? Environment(string text) => EnvironmentPattern().Match(text) is { Success: true } m ? m.Groups["e"].Value.ToUpperInvariant() : null;

    public static string? System(string text) => SystemPattern().Match(text) is { Success: true } m ? m.Value : null;

    public static string? Tool(string text)
    {
        var found = ToolPattern().Matches(text).Select(m => KnownTools.First(t => string.Equals(t, m.Value, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
        return found.Count == 0 ? null : string.Join("; ", found);
    }

    public static string? ResponseTarget(string text) => TargetPattern().Match(text) is { Success: true } m ? Clean(m.Value) : null;

    private static readonly string[] KnownTools = ["k6", "JMeter", "Gatling", "Locust", "NBomber", "Artillery", "Azure Load Testing", "Postman", "Newman", "Playwright", "SoapUI", "Bruno"];

    private static (string Value, string Where)? First(IReadOnlyList<(string Where, string Text)> texts, Func<string, string?> read)
    {
        foreach (var (where, text) in texts) if (read(text) is { Length: > 0 } v) return (v, where);
        return null;
    }

    private static string? FirstSentence(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return null;
        var end = t.IndexOfAny(['.', '\n']);
        var s = (end > 0 ? t[..end] : t).Trim();
        return s.Length is > 0 and <= 200 ? s : null;
    }

    private static double? Number(string raw)
    {
        var s = raw.Replace(" ", "").Replace(" ", "");
        // «10.000»/«10,000» as thousands (three digits after the separator); «2,5»/«2.5» as decimals.
        if (ThousandsPattern().IsMatch(s)) s = s.Replace(".", "").Replace(",", "");
        s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static string Clean(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    [GeneratedRegex(@"\b(ytelse\w*|lasttest\w*|belastning\w*|performance|load\s*test\w*|stresstest\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PerformanceWords();

    [GeneratedRegex(@"\b(?<e>QA|TT\d{2}|AT\d{2}|DEV|TEST|STAGING|PREPROD)\b(?=[\s\-.,;:)]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentPattern();

    [GeneratedRegex(@"\b[A-ZÆØÅ][A-Za-zÆØÅæøå0-9]*(Service|Api|API|Gateway|Backend|Portal)\b", RegexOptions.CultureInvariant)]
    private static partial Regex SystemPattern();

    [GeneratedRegex(@"\b(k6|JMeter|Gatling|Locust|NBomber|Artillery|Azure Load Testing|Postman|Newman|Playwright|SoapUI|Bruno)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ToolPattern();

    [GeneratedRegex(@"(?:(?<p>\d{1,2}(?:[.,]\d+)?)\s*%|\bp(?<p>\d{2}(?:[.,]\d+)?)\b)[^.\n]{0,40}?\b(?:innen|under|på under|within|in under|below)\s+(?<v>\d+(?:[.,]\d+)?)\s*(?<u>ms\b|millisek\w*|sek\w*|s\b|seconds?\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TargetPattern();

    [GeneratedRegex(@"(?<n>\d{1,3}(?:[  .,]\d{3})+|\d+)\s*(?:\p{L}+\s+)?(?:per|pr\.?|i|/)\s*(?<per>timen?|hour|minutt\w*|minute|min|sekund\w*|second|s)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RatePattern();

    [GeneratedRegex(@"(?<n>\d{1,3}(?:[  .,]\d{3})+|\d{3,})\s+(?<u>rapporter|forespørsler|kall|requests|brukere|users|meldinger|messages|innsendinger)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TotalPattern();

    [GeneratedRegex(@"^\s*(per|pr\.?|i|/)\s*(timen?|hour|minutt|minute|min|sekund|second|s)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RateTail();

    [GeneratedRegex(@"^\d{1,3}([.,]\d{3})+$")]
    private static partial Regex ThousandsPattern();
}
