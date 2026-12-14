using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.TestPlanning;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// Testrapport (2026-12-07, user: «How will we get full testplan report?», «Testplan report should be in Norwegian», «Also support HTML format and
/// json download», «Make it stylish with graphs etc.. colorful»): one plan's run as a report, built only from recorded results (never inferred).
/// The unit is the test case; a scenario without a case counts as one item. Downloads: HTML (styled, with charts, printable to PDF), Markdown, JSON.
/// </summary>
public static class PlanReportBuilder
{
    /// <param name="Origin">2026-12-12 (final hardening): <see cref="ScenarioResultOrigin"/> of the latest result (null = legacy or no result).</param>
    /// <param name="BoundEnvironment">2026-12-12 (final hardening): the testmiljø bound to the project when a manual result was registered.</param>
    /// <param name="Basis">2026-12-12 (final hardening): what a tool judged when it is not a testmiljø (e.g. «M2LB.zip (kildegjennomgang, …)»).</param>
    public sealed record Item(string Group, string Scenario, string? Case, ScenarioExecutionStatus Status, string? By, DateTimeOffset? At,
        string? Comment, string? Defect, string? Environment, int Steps, string? Origin = null, string? BoundEnvironment = null, string? Basis = null);

    public sealed record Removed(string Case, string? Scenario, string? Reason, ScenarioExecutionStatus Status, string By, DateTimeOffset At, string? Comment, string? Defect);

    public sealed record GroupTotals(string Group, int Total, int Passed, int Failed, int Blocked, int NotRun);

    public sealed record Report(string PlanName, string? Sprint, DateTimeOffset GeneratedAt, string RunStatus, int Scenarios, int Total, int Passed,
        int Failed, int Blocked, int NotRun, int PassRate, DateTimeOffset? FirstResult, DateTimeOffset? LastResult, List<string> Testers,
        List<string> Environments, List<GroupTotals> Groups, List<Item> Items)
    {
        /// <summary>2026-12-07: the test round reported («Testrunde 2»), and how many rounds the plan has.</summary>
        public string RoundName { get; init; } = "Testrunde 1";
        public int Round { get; init; } = 1;
        public int Rounds { get; init; } = 1;
        /// <summary>2026-12-08: cases removed from the plan after they were run (status «Fjernet»): not counted, but their results are reported.</summary>
        public List<Removed> RemovedAfterRun { get; init; } = [];
        public int Run => Passed + Failed + Blocked;
        /// <summary>2026-12-12 (final hardening): the testmiljø(er) the server confirmed bound to the project's source version when results were
        /// registered manually.</summary>
        public List<string> BoundEnvironments { get; init; } = [];
        /// <summary>2026-12-12 (final hardening): the reported results by origin (latest result per testtilfelle): registered by hand, by a tool,
        /// and older results without a recorded origin.</summary>
        public int RegisteredManually { get; init; }
        public int RegisteredByTool { get; init; }
        public int RegisteredUnknown { get; init; }
        /// <summary>2026-12-12 (final hardening): each tool that recorded a reported result, with its basis when that is not a testmiljø.</summary>
        public List<string> ToolSources { get; init; } = [];
    }

    /// <summary>2026-12-12 (final hardening): tools that write results back (results stored before <see cref="ScenarioExecutionEvent.Origin"/>
    /// existed are recognised by their author).</summary>
    private static readonly HashSet<string> ToolAuthors = new(StringComparer.Ordinal)
    {
        ApiReviewCaseChecks.By, ApiTestPlans.By, FrontendQualityCaseChecks.By, IntegrationReviewCaseChecks.By, PipelineReviewCaseChecks.By,
        BrowserToolRunners.PerformanceTestReview,
    };

    private const string LegacyPipelineSource = "Pipeline source (";

    /// <summary>
    /// 2026-12-12 (final hardening): a result as the report reads it. Results stored before Origin existed: a tool's result gets Origin = Tool, and
    /// Pipeline Review's «Pipeline source (M2LB.zip)» (a source archive, never a testmiljø) moves from Environment to Basis. Anything else stays as stored.
    /// </summary>
    public static ScenarioExecutionEvent? Normalize(ScenarioExecutionEvent? e)
    {
        // 2026-12-13: a browser tool's result stored between D4 (By = the tool) and the server fix (Origin = Tool) carries Origin = Manual. Only an
        // allow-listed tool can be By on that path (BrowserToolRunners), so it is the tool's result, never «registrert manuelt».
        if (e is { Origin: ScenarioResultOrigin.Manual } && BrowserToolRunners.Tool(e.By) is not null) return e with { Origin = ScenarioResultOrigin.Tool };
        if (e is null || e.Origin is not null || !ToolAuthors.Contains(e.By)) return e;
        if (e.By == PipelineReviewCaseChecks.By && e.Environment is { } env && env.StartsWith(LegacyPipelineSource, StringComparison.Ordinal) && env.EndsWith(')'))
            return e with { Origin = ScenarioResultOrigin.Tool, Environment = null, Basis = $"{env[LegacyPipelineSource.Length..^1]} (kildegjennomgang, ikke et testmiljø)" };
        return e with { Origin = ScenarioResultOrigin.Tool };
    }

    /// <summary>
    /// 2026-12-12 (final hardening): how one result was registered, in words that never claim more than happened: a manual entry is «registrert
    /// manuelt» (BirkNext did not execute it), a tool's result «kjørt av &lt;verktøy&gt;» with its basis, an older result without origin shows its
    /// environment text neutrally, and no result at all is «Ikke registrert».
    /// </summary>
    public static string Registration(ScenarioExecutionEvent e) => Registration(Of("", "", null, e.Status, e, 0));

    /// <summary>2026-12-14 (missing things 3.3): the label of a result «fra testflyt» with its testflyt, step and run — the one wording the report's
    /// «Registrering», Testoversikt and the story status share.</summary>
    public const string TestflowLabel = "fra testflyt";

    public static string TestflowRegistration(string? basis) => basis is { Length: > 0 } b ? $"{TestflowLabel} · {b}" : TestflowLabel;

    public static string Registration(Item i)
    {
        if (i.At is null) return "Ikke registrert";
        var parts = new List<string>();
        switch (i.Origin)
        {
            case ScenarioResultOrigin.Manual:
                parts.Add("registrert manuelt");
                if (i.BoundEnvironment is { Length: > 0 } bound) parts.Add($"testmiljø knyttet til prosjektet: {bound}");
                if (i.Environment is { Length: > 0 } stated) parts.Add($"oppgitt miljø: {stated}");
                break;
            // 2026-12-14 (Testflyt): a result a generated Headless E2E test gave the case through a testflyt step (imported from a TRX file).
            case ScenarioResultOrigin.Testflow:
                parts.Add(TestflowRegistration(i.Basis));
                break;
            case ScenarioResultOrigin.Tool:
                parts.Add($"kjørt av {i.By ?? "verktøy"}");
                if (i.Environment is { Length: > 0 } env) parts.Add($"miljø: {env}");
                if (i.Basis is { Length: > 0 } basis) parts.Add($"grunnlag: {basis}");
                break;
            default:
                parts.Add(i.Environment is { Length: > 0 } legacy ? $"oppgitt miljø: {legacy}" : "miljø ikke registrert");
                break;
        }
        return string.Join(" · ", parts);
    }

    /// <summary>2026-12-12 (final hardening): the «Miljø» summary: the bound testmiljø, other stated environments, tool bases and the counts by origin;
    /// «Ikke registrert» when nothing at all is known.</summary>
    public static List<string> EnvironmentLines(Report r)
    {
        var lines = new List<string>();
        if (r.BoundEnvironments.Count > 0) lines.Add($"Testmiljø knyttet til prosjektet: {string.Join(", ", r.BoundEnvironments)}");
        var stated = r.Environments.Where(e => !r.BoundEnvironments.Contains(e, StringComparer.OrdinalIgnoreCase)).ToList();
        if (stated.Count > 0) lines.Add($"Oppgitt miljø: {string.Join(", ", stated)}");
        lines.AddRange(r.ToolSources);
        if (lines.Count == 0) lines.Add("Ikke registrert");
        var counts = new List<string>();
        if (r.RegisteredManually > 0) counts.Add($"{r.RegisteredManually} registrert manuelt");
        if (r.RegisteredByTool > 0) counts.Add($"{r.RegisteredByTool} registrert av verktøy");
        if (r.RegisteredUnknown > 0) counts.Add($"{r.RegisteredUnknown} uten registrert opprinnelse");
        if (counts.Count > 0) lines.Add(string.Join(" · ", counts));
        if (r.RegisteredManually > 0)
            lines.Add("Manuelt registrerte resultater er testerens egne registreringer; BirkNext har ikke kjørt dem i testmiljøet.");
        return lines;
    }

    private static readonly CultureInfo Nb = CultureInfo.GetCultureInfo("nb-NO");

    public static Report Build(PlanExecutionView v, DateTimeOffset now)
    {
        var items = new List<Item>();
        foreach (var o in v.Occurrences)
        {
            var group = string.Join(" › ", (o.SuitePath ?? "Uten testgruppe").Split(" / ", StringSplitOptions.RemoveEmptyEntries).Select(PlanRunPresentation.GroupName));
            var scenario = (o.StoryId is { } sid && o.NumberInStory is { } n ? $"{sid} · AC {n} — " : "") + o.Title;
            if (o.Cases.Count == 0)
                items.Add(Of(group, scenario, null, o.Status, o.Latest, 0));
            else
                items.AddRange(o.Cases.Select(c => Of(group, scenario, c.Title, c.Status, c.Latest, c.Steps.Count)));
        }
        int N(ScenarioExecutionStatus s) => items.Count(i => i.Status == s);
        // 2026-12-12 (final hardening): read through Normalize, so a legacy tool basis (a source archive) is never listed as a «Miljø».
        var events = v.Occurrences.SelectMany(o => o.History).Select(e => Normalize(e)!).ToList();
        var reported = items.Where(i => i.At is not null).ToList();
        var passed = N(ScenarioExecutionStatus.Passed);
        var run = PlanRunPresentation.Of(v);
        return new Report(v.PlanName, v.SprintLabel, now, run.Label, v.Total, items.Count, passed, N(ScenarioExecutionStatus.Failed), N(ScenarioExecutionStatus.Blocked),
            N(ScenarioExecutionStatus.NotRun), items.Count == 0 ? 0 : (int)Math.Round(100.0 * passed / items.Count),
            events.Count == 0 ? null : events.Min(e => e.At), events.Count == 0 ? null : events.Max(e => e.At),
            [.. events.Select(e => e.By).Where(b => !string.IsNullOrWhiteSpace(b)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)],
            [.. events.Select(e => e.Environment).OfType<string>().Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            [.. items.GroupBy(i => i.Group).Select(g => new GroupTotals(g.Key, g.Count(), g.Count(i => i.Status == ScenarioExecutionStatus.Passed),
                g.Count(i => i.Status == ScenarioExecutionStatus.Failed), g.Count(i => i.Status == ScenarioExecutionStatus.Blocked), g.Count(i => i.Status == ScenarioExecutionStatus.NotRun)))],
            items)
        {
            Round = v.Round, Rounds = Math.Max(1, v.CurrentRound),
            RoundName = v.Rounds.FirstOrDefault(x => x.Number == v.Round)?.Name ?? $"Testrunde {v.Round}",
            RemovedAfterRun = [.. v.RemovedAfterRun.Select(x => new Removed(x.Title, x.Scenario, x.Reason, x.Latest.Status, x.Latest.By, x.Latest.At, x.Latest.Comment, x.Latest.DefectReference))],
            // 2026-12-12 (final hardening): «Miljø» tells the bound testmiljø, manual vs tool registrations and a tool's basis apart.
            BoundEnvironments = [.. events.Where(e => e.Origin == ScenarioResultOrigin.Manual && e.BoundToProject == true).Select(e => e.EnvironmentName)
                .OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            RegisteredManually = reported.Count(i => i.Origin == ScenarioResultOrigin.Manual),
            RegisteredByTool = reported.Count(i => i.Origin == ScenarioResultOrigin.Tool),
            RegisteredUnknown = reported.Count(i => i.Origin is null),
            ToolSources = [.. reported.Where(i => i.Origin == ScenarioResultOrigin.Tool)
                .Select(i => $"Registrert av {i.By ?? "verktøy"}{(i.Environment is { Length: > 0 } env ? $" i {env}" : "")}{(i.Basis is { Length: > 0 } basis ? $" — grunnlag: {basis}" : "")}")
                .Distinct(StringComparer.Ordinal)],
        };
    }

    private static Item Of(string group, string scenario, string? caseTitle, ScenarioExecutionStatus status, ScenarioExecutionEvent? latest, int steps)
    {
        var e = Normalize(latest);
        return new(group, scenario, caseTitle, status, e?.By, e?.At, e?.Comment, e?.DefectReference, e?.Environment, steps,
            e?.Origin, e?.BoundToProject == true ? e.EnvironmentName : null, e?.Basis);
    }

    public static string FileName(Report r, string extension)
    {
        var safe = new string(r.PlanName.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        while (safe.Contains("--")) safe = safe.Replace("--", "-");
        return $"testrapport-{(safe.Length > 60 ? safe[..60] : safe)}-{r.GeneratedAt.ToLocalTime():yyyy-MM-dd}.{extension}";
    }

    private static string When(DateTimeOffset? at) => at is { } a ? a.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Nb) : "—";

    // ── JSON ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Json(Report r) => JsonSerializer.Serialize(new
    {
        rapport = "Testrapport",
        testplan = r.PlanName, sprint = r.Sprint, testrunde = new { nummer = r.Round, navn = r.RoundName, antallRunder = r.Rounds }, laget = r.GeneratedAt, status = r.RunStatus,
        oppsummering = new { scenarioer = r.Scenarios, testtilfeller = r.Total, bestatt = r.Passed, feilet = r.Failed, blokkert = r.Blocked, ikkeKjort = r.NotRun, bestattProsent = r.PassRate },
        periode = new { forsteResultat = r.FirstResult, sisteResultat = r.LastResult },
        testere = r.Testers, miljoer = r.Environments,
        // 2026-12-12 (final hardening): the bound testmiljø and registrations by origin, kept apart from the stated environments.
        miljo = new
        {
            knyttetTilProsjektet = r.BoundEnvironments, oppgitt = r.Environments, verktoy = r.ToolSources,
            registrertManuelt = r.RegisteredManually, registrertAvVerktoy = r.RegisteredByTool, utenOpprinnelse = r.RegisteredUnknown,
            sammendrag = EnvironmentLines(r),
        },
        testgrupper = r.Groups.Select(g => new { navn = g.Group, totalt = g.Total, bestatt = g.Passed, feilet = g.Failed, blokkert = g.Blocked, ikkeKjort = g.NotRun }),
        resultater = r.Items.Select(i => new
        {
            testgruppe = i.Group, scenario = i.Scenario, testtilfelle = i.Case, resultat = PlanRunPresentation.Label(i.Status), resultatKode = i.Status,
            registrertAv = i.By, tidspunkt = i.At, kommentar = i.Comment, feil = i.Defect, miljo = i.Environment, steg = i.Steps,
            // 2026-12-12 (final hardening): how the result was registered (Manual / Tool / null = unknown) and against what.
            opprinnelse = i.Origin, testmiljoKnyttetTilProsjektet = i.BoundEnvironment, grunnlag = i.Basis, registrering = Registration(i),
        }),
        fjernetEtterKjoring = r.RemovedAfterRun.Select(x => new
        {
            testtilfelle = x.Case, scenario = x.Scenario, begrunnelse = x.Reason, resultat = PlanRunPresentation.Label(x.Status), resultatKode = x.Status,
            registrertAv = x.By, tidspunkt = x.At, kommentar = x.Comment, feil = x.Defect,
        }),
    }, JsonOptions);

    // ── Markdown ──────────────────────────────────────────────────────────────────────────────────────────────────────

    public static string Markdown(Report r)
    {
        static string Cell(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        var sb = new StringBuilder();
        sb.AppendLine($"# Testrapport – {r.PlanName}").AppendLine();
        if (r.Sprint is { } sp) sb.AppendLine($"**Sprint:** {sp}  ");
        sb.AppendLine($"**Testrunde:** {r.RoundName}{(r.Rounds > 1 ? $" (av {r.Rounds})" : "")}  ");
        sb.AppendLine($"**Status:** {r.RunStatus}  ");
        sb.AppendLine($"**Laget:** {When(r.GeneratedAt)}  ");
        sb.AppendLine($"**Periode:** {When(r.FirstResult)} – {When(r.LastResult)}  ");
        sb.AppendLine($"**Testere:** {(r.Testers.Count == 0 ? "—" : string.Join(", ", r.Testers))}  ");
        // 2026-12-12 (final hardening): bound testmiljø, manual vs tool registrations and tool basis (was «Ikke oppgitt» with QA bound).
        sb.AppendLine($"**Miljø:** {string.Join("; ", EnvironmentLines(r))}").AppendLine();
        sb.AppendLine("## Oppsummering").AppendLine();
        sb.AppendLine("| Testtilfeller | Bestått | Feilet | Blokkert | Ikke kjørt | Bestått-andel |").AppendLine("|---:|---:|---:|---:|---:|---:|");
        sb.AppendLine($"| {r.Total} | {r.Passed} | {r.Failed} | {r.Blocked} | {r.NotRun} | {r.PassRate} % |").AppendLine();
        sb.AppendLine("## Per testgruppe").AppendLine();
        sb.AppendLine("| Testgruppe | Totalt | Bestått | Feilet | Blokkert | Ikke kjørt |").AppendLine("|---|---:|---:|---:|---:|---:|");
        foreach (var g in r.Groups) sb.AppendLine($"| {Cell(g.Group)} | {g.Total} | {g.Passed} | {g.Failed} | {g.Blocked} | {g.NotRun} |");
        sb.AppendLine();
        var problems = r.Items.Where(i => i.Status is ScenarioExecutionStatus.Failed or ScenarioExecutionStatus.Blocked).ToList();
        sb.AppendLine("## Feil og hindringer").AppendLine();
        if (problems.Count == 0) sb.AppendLine(NoProblemsNote(r).Text).AppendLine();
        else foreach (var i in problems) sb.AppendLine($"- **{PlanRunPresentation.Label(i.Status)}:** {i.Case ?? i.Scenario} — {Cell(i.Comment)}{(i.Defect is { } d ? $" (feil: {d})" : "")}");
        sb.AppendLine().AppendLine("## Alle resultater").AppendLine();
        sb.AppendLine("| Testgruppe | Scenario | Testtilfelle | Resultat | Av | Tidspunkt | Registrering | Kommentar | Feil |").AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var i in r.Items)
            sb.AppendLine($"| {Cell(i.Group)} | {Cell(i.Scenario)} | {Cell(i.Case)} | {PlanRunPresentation.Label(i.Status)} | {Cell(i.By)} | {When(i.At)} | {Cell(Registration(i))} | {Cell(i.Comment)} | {Cell(i.Defect)} |");
        if (r.RemovedAfterRun.Count > 0)
        {
            sb.AppendLine().AppendLine("## Fjernet etter kjøring").AppendLine();
            sb.AppendLine("Testtilfellene er fjernet fra testplanen etter at de ble kjørt. De telles ikke med over, men resultatene er beholdt.").AppendLine();
            sb.AppendLine("| Testtilfelle | Begrunnelse | Siste resultat | Av | Tidspunkt | Kommentar |").AppendLine("|---|---|---|---|---|---|");
            foreach (var x in r.RemovedAfterRun)
                sb.AppendLine($"| {Cell(x.Case)} | {Cell(x.Reason)} | {PlanRunPresentation.Label(x.Status)} | {Cell(x.By)} | {When(x.At)} | {Cell(x.Comment)} |");
        }
        return sb.ToString();
    }

    // ── HTML (styled, with charts) ─────────────────────────────────────────────────────────────────────────────────────

    // 2026-12-13 (user rule: one status → colour rule for every bar, owned by BirkNext.Ui): the report's colours are the kit's, light theme (the
    // file is self-contained, so the hex values are written in; TestStatusStyle.Hex is the same as the --ui-status-* tokens the app draws with).
    private static readonly string Green = TestStatusStyle.Hex(TestStatus.Passed), Red = TestStatusStyle.Hex(TestStatus.Failed),
        Amber = TestStatusStyle.Hex(TestStatus.Blocked), Grey = TestStatusStyle.Hex(TestStatus.NotRun);

    /// <summary>
    /// 2026-12-13 (status honesty): the line under «Feil og hindringer» when nothing failed or was blocked. Green («ok-note») only when every test
    /// case has a result; with nothing run it is a neutral «Ingen resultater registrert ennå», and with some not run it says how many.
    /// </summary>
    public static (string Text, string Class) NoProblemsNote(Report r) =>
        r.Total > 0 && r.Run == 0 ? ("Ingen resultater registrert ennå.", "muted")
        : r.NotRun > 0 ? ($"Ingen testtilfeller feilet eller ble blokkert så langt · {r.NotRun} ikke kjørt.", "muted")
        : r.Total == 0 ? ("Ingen testtilfeller i testplanen.", "muted")
        : ("Ingen testtilfeller feilet eller ble blokkert.", "ok-note");

    /// <summary>A result's colour in the report: the kit's TestStatus colour (light theme).</summary>
    public static string Colour(ScenarioExecutionStatus s) => TestStatusStyle.Hex(s switch
    {
        ScenarioExecutionStatus.Passed => TestStatus.Passed, ScenarioExecutionStatus.Failed => TestStatus.Failed,
        ScenarioExecutionStatus.Blocked => TestStatus.Blocked, _ => TestStatus.NotRun,
    });

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string F(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A donut of the results with the pass rate in the middle (SVG, no script).</summary>
    public static string Donut(Report r)
    {
        var parts = new[] { (r.Passed, Green, "bestått"), (r.Failed, Red, "feilet"), (r.Blocked, Amber, "blokkert"), (r.NotRun, Grey, "ikke kjørt") };
        var total = Math.Max(1, r.Total);
        const double radius = 52, circumference = 2 * Math.PI * radius;
        var sb = new StringBuilder();
        sb.Append($"<svg class=\"donut\" viewBox=\"0 0 140 140\" role=\"img\" aria-label=\"{E($"{r.Passed} bestått, {r.Failed} feilet, {r.Blocked} blokkert, {r.NotRun} ikke kjørt av {r.Total}")}\">");
        sb.Append($"<circle cx=\"70\" cy=\"70\" r=\"{F(radius)}\" fill=\"none\" stroke=\"#e2e8f0\" stroke-width=\"18\"/>");
        var offset = 0.0;
        foreach (var (n, colour, _) in parts.Where(p => p.Item1 > 0))
        {
            var length = circumference * n / total;
            sb.Append($"<circle cx=\"70\" cy=\"70\" r=\"{F(radius)}\" fill=\"none\" stroke=\"{colour}\" stroke-width=\"18\" stroke-dasharray=\"{F(length)} {F(circumference - length)}\" stroke-dashoffset=\"{F(-offset)}\" transform=\"rotate(-90 70 70)\"/>");
            offset += length;
        }
        sb.Append($"<text x=\"70\" y=\"68\" text-anchor=\"middle\" class=\"donut-big\">{r.PassRate} %</text><text x=\"70\" y=\"88\" text-anchor=\"middle\" class=\"donut-small\">bestått</text></svg>");
        return sb.ToString();
    }

    /// <summary>One stacked bar per test group.</summary>
    private static string GroupBars(Report r)
    {
        var sb = new StringBuilder("<div class=\"bars\">");
        foreach (var g in r.Groups)
        {
            var total = Math.Max(1, g.Total);
            sb.Append($"<div class=\"bar-row\"><div class=\"bar-label\">{E(g.Group)}</div><div class=\"bar\" role=\"img\" aria-label=\"{E($"{g.Group}: {g.Passed} bestått, {g.Failed} feilet, {g.Blocked} blokkert, {g.NotRun} ikke kjørt")}\">");
            foreach (var (n, colour) in new[] { (g.Passed, Green), (g.Failed, Red), (g.Blocked, Amber), (g.NotRun, Grey) }.Where(x => x.Item1 > 0))
                sb.Append($"<span style=\"width:{F(100.0 * n / total)}%;background:{colour}\"></span>");
            sb.Append($"</div><div class=\"bar-count\">{g.Passed}/{g.Total}</div></div>");
        }
        return sb.Append("</div>").ToString();
    }

    /// <summary>The downloadable file: a whole HTML document around <see cref="Fragment"/>.</summary>
    public static string Html(Report r) =>
        "<!DOCTYPE html><html lang=\"nb\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
        + $"<title>Testrapport – {E(r.PlanName)}</title><style>body{{margin:0;background:#f1f5f9}}</style></head><body>{Fragment(r)}</body></html>";

    /// <summary>The report itself (its styles scoped to <c>.btr</c>): shown in the app and inside the downloaded file.</summary>
    public static string Fragment(Report r)
    {
        var tone = r.Failed > 0 ? Red : r.NotRun > 0 ? "#2563eb" : r.Blocked > 0 ? Amber : Green;
        var sb = new StringBuilder();
        sb.Append($"<style>{Css(tone)}</style><div class=\"btr\"><main>");
        sb.Append($"<header class=\"hero\"><div><p class=\"eyebrow\">Testrapport</p><h1>{E(r.PlanName)}</h1>");
        sb.Append($"<p class=\"meta\">{(r.Sprint is { } sp ? $"{E(sp)} · " : "")}{E(r.RoundName)}{(r.Rounds > 1 ? $" av {r.Rounds}" : "")} · Laget {E(When(r.GeneratedAt))}</p></div>");
        sb.Append($"<div class=\"status\">{E(r.RunStatus)}</div></header>");
        sb.Append("<section class=\"kpis\">");
        foreach (var (label, value, colour) in new[] { ("Testtilfeller", r.Total, "#334155"), ("Bestått", r.Passed, Green), ("Feilet", r.Failed, Red), ("Blokkert", r.Blocked, Amber), ("Ikke kjørt", r.NotRun, Grey) })
            sb.Append($"<div class=\"kpi\" style=\"--c:{colour}\"><span class=\"kpi-value\">{value}</span><span class=\"kpi-label\">{label}</span></div>");
        sb.Append("</section>");
        sb.Append("<section class=\"grid\"><div class=\"card\"><h2>Resultater</h2><div class=\"donut-wrap\">").Append(Donut(r)).Append("<ul class=\"legend\">");
        foreach (var (label, n, colour) in new[] { ("Bestått", r.Passed, Green), ("Feilet", r.Failed, Red), ("Blokkert", r.Blocked, Amber), ("Ikke kjørt", r.NotRun, Grey) })
            sb.Append($"<li><span class=\"dot\" style=\"background:{colour}\"></span>{label} <b>{n}</b></li>");
        sb.Append("</ul></div></div>");
        sb.Append("<div class=\"card\"><h2>Om kjøringen</h2><dl>");
        sb.Append($"<dt>Periode</dt><dd>{E(When(r.FirstResult))} – {E(When(r.LastResult))}</dd>");
        sb.Append($"<dt>Testere</dt><dd>{(r.Testers.Count == 0 ? "—" : E(string.Join(", ", r.Testers)))}</dd>");
        // 2026-12-12 (final hardening): bound testmiljø, manual vs tool registrations and tool basis (was «Ikke oppgitt» with QA bound).
        sb.Append($"<dt>Miljø</dt><dd data-testid=\"btr-environment\">{string.Join("", EnvironmentLines(r).Select(l => $"<div>{E(l)}</div>"))}</dd>");
        sb.Append($"<dt>Scenarioer</dt><dd>{r.Scenarios}</dd><dt>Kjørt</dt><dd>{r.Run} av {r.Total} testtilfeller</dd></dl></div></section>");
        sb.Append("<section class=\"card\"><h2>Per testgruppe</h2>").Append(GroupBars(r)).Append("</section>");
        var problems = r.Items.Where(i => i.Status is ScenarioExecutionStatus.Failed or ScenarioExecutionStatus.Blocked).ToList();
        sb.Append("<section class=\"card\"><h2>Feil og hindringer</h2>");
        if (problems.Count == 0) { var note = NoProblemsNote(r); sb.Append($"<p class=\"{note.Class}\" data-testid=\"btr-no-problems\">{E(note.Text)}</p>"); }
        else
        {
            sb.Append("<ul class=\"problems\">");
            foreach (var i in problems)
                sb.Append($"<li style=\"--c:{Colour(i.Status)}\"><span class=\"chip\" style=\"background:{Colour(i.Status)}\">{PlanRunPresentation.Label(i.Status)}</span> <b>{E(i.Case ?? i.Scenario)}</b>"
                    + $"<div class=\"muted\">{E(i.Scenario)} · {E(i.By)} · {E(When(i.At))}</div><div>{E(i.Comment)}</div>{(i.Defect is { } d ? $"<div class=\"muted\">Feil: {E(d)}</div>" : "")}</li>");
            sb.Append("</ul>");
        }
        sb.Append("</section>");
        sb.Append("<section class=\"card\"><h2>Alle resultater</h2><table><thead><tr><th>Testgruppe</th><th>Scenario</th><th>Testtilfelle</th><th>Resultat</th><th>Av</th><th>Tidspunkt</th><th>Registrering</th><th>Kommentar</th><th>Feil</th></tr></thead><tbody>");
        foreach (var i in r.Items)
            sb.Append($"<tr><td>{E(i.Group)}</td><td>{E(i.Scenario)}</td><td>{E(i.Case ?? "—")}</td><td><span class=\"chip\" style=\"background:{Colour(i.Status)}\">{PlanRunPresentation.Label(i.Status)}</span></td>"
                + $"<td>{E(i.By ?? "—")}</td><td>{E(When(i.At))}</td><td class=\"muted\">{E(Registration(i))}</td><td>{E(i.Comment ?? "")}</td><td>{E(i.Defect ?? "")}</td></tr>");
        sb.Append("</tbody></table></section>");
        if (r.RemovedAfterRun.Count > 0)
        {
            sb.Append("<section class=\"card removed\"><h2>Fjernet etter kjøring</h2><p class=\"muted\">Testtilfellene er fjernet fra testplanen etter at de ble kjørt. De telles ikke med over, men resultatene er beholdt.</p>");
            sb.Append("<table><thead><tr><th>Testtilfelle</th><th>Begrunnelse</th><th>Siste resultat</th><th>Av</th><th>Tidspunkt</th><th>Kommentar</th></tr></thead><tbody>");
            foreach (var x in r.RemovedAfterRun)
                sb.Append($"<tr><td>{E(x.Case)}</td><td>{E(x.Reason ?? "—")}</td><td><span class=\"chip\" style=\"background:{Colour(x.Status)}\">{PlanRunPresentation.Label(x.Status)}</span></td>"
                    + $"<td>{E(x.By)}</td><td>{E(When(x.At))}</td><td>{E(x.Comment ?? "")}</td></tr>");
            sb.Append("</tbody></table></section>");
        }
        sb.Append("<footer>Laget av BirkNext fra registrerte resultater. Bestått-andelen regnes av alle testtilfeller i planen; blokkert er ikke verifisert.</footer>");
        sb.Append("</main></div>");
        return sb.ToString();
    }

    private static string Css(string tone) => """
        .btr{--tone:TONE}.btr *{box-sizing:border-box}.btr{margin:0;font:15px/1.5 "Segoe UI",system-ui,sans-serif;color:#0f172a;background:#f1f5f9}
        .btr main{max-width:1100px;margin:0 auto;padding:24px}
        .btr .hero{display:flex;justify-content:space-between;align-items:flex-end;gap:16px;padding:28px 32px;border-radius:18px;color:#fff;
          background:linear-gradient(135deg,var(--tone),#1e3a8a);box-shadow:0 10px 30px rgba(15,23,42,.18)}
        .btr .hero h1{margin:4px 0;font-size:28px}.btr .eyebrow{margin:0;text-transform:uppercase;letter-spacing:.12em;font-size:12px;opacity:.85}
        .btr .meta{margin:0;opacity:.9}.btr .status{background:rgba(255,255,255,.18);border:1px solid rgba(255,255,255,.4);padding:8px 14px;border-radius:999px;font-weight:600;white-space:nowrap}
        .btr .kpis{display:grid;grid-template-columns:repeat(5,1fr);gap:12px;margin:18px 0}
        .btr .kpi{background:#fff;border-radius:14px;padding:14px 16px;border-top:5px solid var(--c);box-shadow:0 2px 8px rgba(15,23,42,.06)}
        .btr .kpi-value{display:block;font-size:30px;font-weight:700;color:var(--c)}.btr .kpi-label{color:#475569}
        .btr .grid{display:grid;grid-template-columns:1.2fr 1fr;gap:16px}
        .btr .card{background:#fff;border-radius:14px;padding:18px 20px;margin-bottom:16px;box-shadow:0 2px 8px rgba(15,23,42,.06)}
        .btr .card h2{margin:0 0 12px;font-size:17px}
        .btr .donut-wrap{display:flex;align-items:center;gap:20px}.btr .donut{width:170px;height:170px}
        .btr .donut-big{font-size:24px;font-weight:700;fill:#0f172a}.btr .donut-small{font-size:11px;fill:#64748b}
        .btr .legend{list-style:none;margin:0;padding:0;display:grid;gap:6px}.btr .dot{display:inline-block;width:12px;height:12px;border-radius:50%;margin-right:8px;vertical-align:-1px}
        .btr dl{display:grid;grid-template-columns:auto 1fr;gap:6px 14px;margin:0}.btr dt{color:#64748b}.btr dd{margin:0;font-weight:600}
        .btr .bars{display:grid;gap:10px}.btr .bar-row{display:grid;grid-template-columns:minmax(120px,260px) 1fr 50px;gap:12px;align-items:center}
        .btr .bar{display:flex;height:16px;border-radius:999px;overflow:hidden;background:#e2e8f0}.btr .bar span{display:block;height:100%}
        .btr .bar-label{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.btr .bar-count{color:#475569;text-align:right}
        .btr .problems{list-style:none;margin:0;padding:0;display:grid;gap:10px}.btr .problems li{border-left:5px solid var(--c);background:#f8fafc;border-radius:10px;padding:10px 14px}
        .btr .chip{display:inline-block;color:#fff;border-radius:999px;padding:1px 10px;font-size:12px;font-weight:600}
        .btr .muted{color:#64748b;font-size:13px}.btr .ok-note{color:#15803d;font-weight:600;margin:0}
        .btr table{width:100%;border-collapse:collapse;font-size:13px}.btr th{text-align:left;color:#475569;border-bottom:2px solid #e2e8f0;padding:8px}
        .btr td{border-bottom:1px solid #e2e8f0;padding:8px;vertical-align:top}.btr tbody tr:nth-child(even){background:#f8fafc}
        .btr footer{color:#64748b;font-size:12px;text-align:center;margin:20px 0}
        .btr @media (max-width:800px){.kpis{grid-template-columns:repeat(2,1fr)}.btr .grid{grid-template-columns:1fr}.btr }
        @media print{body{background:#fff}.btr main{padding:0}.btr .card,.btr .kpi{box-shadow:none;border:1px solid #e2e8f0}.btr .hero{-webkit-print-color-adjust:exact;print-color-adjust:exact}
          .btr .kpi,.btr .chip,.btr .bar span,.btr .dot{-webkit-print-color-adjust:exact;print-color-adjust:exact}}
        """.Replace("TONE", tone);
}
