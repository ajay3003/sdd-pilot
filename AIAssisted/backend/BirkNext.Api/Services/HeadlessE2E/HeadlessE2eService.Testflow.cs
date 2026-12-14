using System.Globalization;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>
/// 2026-12-14 Testflyt (decisions D1 «Testflyt er eneste input til testautomatisering» and D2 «en testflyt er ikke en testplan»): steps that
/// REFER to Technical Testing cases. The cases are read per request from the selected project's testplans (<see cref="UseCases"/>, filled by the
/// controller through <see cref="ITestflowCaseSource"/>). A flow whose case changed (content hash), moved to another testplan or to Manuell testing,
/// was removed («Fjernet») or deleted is «Utdatert» with the reason; when the cases could not be read the flow is never «Godkjent» (never greener).
/// «Oppdater fra testtilfellet» shows the difference first and makes the flow an «Utkast»; nothing is approved silently. After a TRX import every
/// referenced case gets the step's result «fra testflyt» (a new event; a manual result is kept, both shown newest first).
/// </summary>
public sealed partial class HeadlessE2eService
{
    private TestflowCaseContext? _cases;

    /// <summary>The selected project's testplans for this request (null = not read: case-referenced flows cannot be approved or generated).</summary>
    public void UseCases(TestflowCaseContext? cases) => _cases = cases;

    /// <summary>The project the testflyter read cases from: <paramref name="project"/> when given (and remembered), else the remembered one.</summary>
    public string? TestflowProject(string? project)
    {
        if (string.IsNullOrWhiteSpace(project)) return store.Read().TestflowProject;
        var key = project.Trim();
        if (store.Read().TestflowProject != key) store.Update(s => s with { TestflowProject = key });
        return key;
    }

    public const string CasesNotRead = "Testtilfellene kunne ikke leses: velg et prosjekt (Prosjektkilder) og åpne Testflyter på nytt.";

    /// <summary>Why the flow is «Utdatert»: a newer saved call with another operation, or a case a step refers to that changed, moved or is gone.</summary>
    private string? OutdatedOf(HeadlessE2eFlowRecord record)
    {
        var reasons = new[] { HeadlessE2eFlowRules.Outdated(record, CallsOf(record.ProfileId)), CaseOutdated(record) }.OfType<string>().ToList();
        return reasons.Count == 0 ? null : string.Join(" ", reasons);
    }

    private HeadlessE2eFlowState StateOf(HeadlessE2eFlowRecord record) => HeadlessE2eFlowRules.State(record, OutdatedOf(record));

    /// <summary>Where a referenced case is now: its plan and entry, or why it cannot be found.</summary>
    private (TestflowPlanCases? Plan, TestflowCaseEntry? Entry) Locate(HeadlessE2eDraftCase c)
    {
        if (_cases is null) return (null, null);
        var plans = _cases.Plans;
        bool Same(TestflowCaseEntry e) => e.Input.CaseId == c.CaseId || c.StableId is { Length: > 0 } id && e.Input.StableId == id;
        if (plans.FirstOrDefault(p => p.PlanId == c.PlanId) is { } own && own.Cases.FirstOrDefault(Same) is { } here) return (own, here);
        foreach (var plan in plans)
            if (plan.Cases.FirstOrDefault(e => Same(e) && !e.Removed) is { } moved) return (plan, moved);
        return (null, null);
    }

    /// <summary>The «Utdatert» reason from the cases the steps refer to, or null.</summary>
    private string? CaseOutdated(HeadlessE2eFlowRecord record)
    {
        var steps = record.Draft.Steps.Select((s, i) => (s, n: i + 1)).Where(x => x.s.Case is not null).ToList();
        if (steps.Count == 0) return null;
        if (_cases is null) return CasesNotRead;
        var reasons = new List<string>();
        foreach (var (step, n) in steps)
        {
            var c = step.Case!;
            var (plan, entry) = Locate(c);
            var head = $"Steg {n}: testtilfellet {c.Display}";
            if (entry is null) reasons.Add($"{head} er slettet.");
            else if (plan!.PlanId != c.PlanId) reasons.Add($"{head} er flyttet til testplanen «{plan.PlanName}».");
            else if (entry.Removed) reasons.Add($"{head} er fjernet fra testplanen «{plan.PlanName}».");
            else if (entry.Input.Kind == ScenarioTestKind.Manual) reasons.Add($"{head} er flyttet til Manuell testing.");
            else if (TestflowCases.ContentHash(entry.Input) != c.ContentHash) reasons.Add($"{head} er endret i testplanen «{plan.PlanName}».");
        }
        return reasons.Count == 0 ? null : string.Join(" ", reasons);
    }

    private static IReadOnlyList<TestflowCoverView> Covers(HeadlessE2eDraftFlow draft) =>
        [.. draft.Steps.Select((s, i) => (s, n: i + 1)).Where(x => x.s.Case is not null)
            .Select(x => new TestflowCoverView(x.n, x.s.Case!.Display, x.s.Case.Title, x.s.Case.PlanId, x.s.Case.PlanName, x.s.Case.CaseId))];

    // ── Klar for generering + Brukt i testflyt ────────────────────────────────────────────────────────────────────────────────

    /// <summary>The project's testplans with each Technical Testing case's readiness and the testflyter that use it.</summary>
    public TestflowCasesView CaseOverview()
    {
        if (_cases is null) return new(CasesNotRead, []);
        var uses = Records().SelectMany(r => r.Draft.Steps.Select((s, i) => (r, s, n: i + 1))).Where(x => x.s.Case is not null).ToList();
        var plans = _cases.Plans.Select(p => new TestflowPlanView(p.PlanId, p.PlanName, [.. p.Cases.Select(e =>
        {
            var readiness = BirkNext.HeadlessE2E.TestflowCases.Readiness(e.Input);
            var used = uses.Where(u => u.s.Case!.PlanId == p.PlanId && u.s.Case.CaseId == e.Input.CaseId)
                .Select(u => new TestflowCaseUse(u.r.Draft.FlowId, u.r.Draft.Name, u.n)).ToList();
            return new TestflowCaseView(e.Input.CaseId, e.Input.StableId, e.Input.Title, e.Input.Display, readiness.State, readiness.Text, readiness.Detail,
                readiness.Missing, readiness.Limits, e.Removed, e.Input.Kind is ScenarioTestKind.Technical or ScenarioTestKind.Both, used);
        })])).ToList();
        return new(plans.Count == 0 ? "Prosjektet har ingen testplaner ennå." : null, plans);
    }

    // ── Ny testflyt › Fra testplan ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A testflyt from the chosen cases of one testplan, in the plan's order. A case that is not «Klar for generering» is refused with the reason.
    /// Where an earlier step's answer has a field a later step reads from Test Data, the value is proposed as a variable instead (noted; editable).
    /// </summary>
    public HeadlessE2eProposeResult ProposeFromCases(TestflowFromCasesRequest request)
    {
        var name = (request.Name ?? "").Trim();
        if (_cases is null) return new(false, CasesNotRead, null, [], []);
        if (name.Length is 0 or > 80) return new(false, "Gi testflyten et navn (høyst 80 tegn).", null, [], []);
        if (_cases.Plans.FirstOrDefault(p => p.PlanId == request.PlanId) is not { } plan) return new(false, "Testplanen finnes ikke i prosjektet. Last siden på nytt.", null, [], []);
        var ids = (request.CaseIds ?? []).ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0) return new(false, "Velg minst ett testtilfelle.", null, [], []);
        if (ids.Count > MaxCallsPerFlow) return new(false, $"En testflyt kan ha høyst {MaxCallsPerFlow} steg.", null, [], []);
        var chosen = plan.Cases.Where(e => ids.Contains(e.Input.CaseId) && !e.Removed).ToList();
        if (chosen.Count != ids.Count) return new(false, "Et av testtilfellene finnes ikke lenger i testplanen. Last siden på nytt.", null, [], []);
        var records = Records();
        if (records.Any(r => HeadlessE2eGenerator.ClassName(r.Draft.Name) == HeadlessE2eGenerator.ClassName(name)))
            return new(false, $"En testflyt med navnet «{name}» (eller et som gir samme testnavn) finnes allerede. Velg et annet navn.", null, [], []);

        var refused = new List<HeadlessE2eRefusedCallView>();
        var steps = new List<HeadlessE2eDraftStep>();
        var inputs = new List<E2eInput>();
        var notes = new List<string>();
        foreach (var entry in chosen)
        {
            var (spec, readiness) = BirkNext.HeadlessE2E.TestflowCases.Map(entry.Input);
            if (spec is null) { refused.Add(new(entry.Input.CaseId, entry.Input.Display, $"{readiness.Text}: {readiness.Detail}")); continue; }
            if (readiness.State == TestflowReadinessState.ReadyWithLimits) notes.Add($"{entry.Input.Display}: {readiness.Detail}");
            var draftCase = new HeadlessE2eDraftCase(plan.PlanId, plan.PlanName, entry.Input.CaseId, entry.Input.StableId, entry.Input.Title, BirkNext.HeadlessE2E.TestflowCases.ContentHash(entry.Input));
            var (step, stepInputs) = CaseStep($"s{steps.Count + 1}", entry.Input, spec, draftCase);
            steps.Add(step);
            foreach (var i in stepInputs) if (inputs.All(x => x.Key != i.Key)) inputs.Add(i);
        }
        if (steps.Count == 0) return new(false, "Ingen av testtilfellene er klare for generering. Se årsakene under.", null, refused, notes);
        steps = ProposeVariables(steps, notes);

        var flowId = HeadlessE2eFlowRules.FlowId(name, records.Select(r => r.Draft.FlowId));
        var draft = new HeadlessE2eDraftFlow(flowId, name, $"Testflyt fra testplanen «{plan.PlanName}»: {string.Join(", ", steps.Select(s => s.Case!.Display))}.",
            "", E2eClassification.ReadOnly, inputs, steps);
        var now = clock.GetUtcNow();
        store.Update(s => s with { Flows = [.. s.Flows, new HeadlessE2eFlowRecord { Draft = draft, Origin = HeadlessE2eFlowOrigin.TestplanCases, CreatedAt = now, UpdatedAt = now, Notes = [.. notes] }] });
        AddHistory([new(flowId, now, "Laget", $"Laget fra testplanen «{plan.PlanName}» ({steps.Count} testtilfeller)")]);
        var message = $"Testflyt «{name}» med {steps.Count} steg fra testplanen «{plan.PlanName}»" + (refused.Count > 0 ? $"; {refused.Count} testtilfeller er ikke tatt med." : ".")
            + " Velg rollen testkontoen trenger, se over og godkjenn den.";
        return new(true, message, FlowView(flowId), refused, notes);
    }

    /// <summary>The step a case gives (every check on, «Fra testtilfellet …») and the inputs it reads from Test Data.</summary>
    private static (HeadlessE2eDraftStep Step, List<E2eInput> Inputs) CaseStep(string key, TestflowCaseInput input, TestflowCaseStepSpec spec, HeadlessE2eDraftCase draftCase)
    {
        var title = input.Title.Trim();
        var name = input.StableId is { Length: > 0 } id ? $"{id} {title}" : title;
        if (name.Length > 120) name = name[..120];
        var expect = spec.ExpectKind is { } k ? new E2eExpect(Enum.Parse<E2eExpectKind>(k), spec.ExpectStatus) : null;
        var step = new E2eStep(0, name, spec.ApiArea, spec.Kind == "GraphQl" ? E2eStepKind.GraphQl : E2eStepKind.Rest, spec.Method, spec.Path, spec.OperationName,
            spec.Document, spec.VariablesJson, [], [], BirkNext.HeadlessE2E.TestflowCases.OriginPrefix + input.Display, expect);
        var checks = spec.Checks.Select(c => new HeadlessE2eDraftCheck(new E2eCheck(Enum.Parse<E2eCheckKind>(c.Kind), c.Path, c.Expected, c.Label), true,
            $"Fra testtilfellet {input.Display}")).ToList();
        var inputs = spec.Inputs.Select(i => new E2eInput(i.Key, $"{i.Field} fra testtilfellet {input.Display}", i.TestDataReference)).ToList();
        return (new HeadlessE2eDraftStep(key, step, checks, Case: draftCase), inputs);
    }

    /// <summary>
    /// Proposes variables: a later step reads a field from Test Data («{input:alias.row.barnId}») that an earlier GraphQL step answers (its query
    /// selects «barnId»), so the earlier step captures it and the later step uses «{var:barnId}». Only for a field the earlier step does not itself
    /// read from Test Data (then it is the same Test Data value anyway). Each proposal is noted.
    /// </summary>
    internal static List<HeadlessE2eDraftStep> ProposeVariables(List<HeadlessE2eDraftStep> steps, List<string> notes)
    {
        var result = steps.ToList();
        for (var j = 1; j < result.Count; j++)
        {
            var later = result[j];
            var reads = InputKeys(later.Step).ToList();
            foreach (var inputKey in reads)
            {
                var field = inputKey[(inputKey.LastIndexOf('.') + 1)..];
                for (var i = j - 1; i >= 0; i--)
                {
                    var earlier = result[i];
                    if (earlier.Step.Kind != E2eStepKind.GraphQl || InputKeys(earlier.Step).Any(k => k.EndsWith("." + field, StringComparison.Ordinal))) continue;
                    if (BirkNext.HeadlessE2E.TestflowCases.AnswerPath(earlier.Step.Document, field) is not { } path) continue;
                    var variable = field;
                    if (earlier.Step.Captures.All(c => c.Name != variable))
                        result[i] = earlier with { Step = earlier.Step with { Captures = [.. earlier.Step.Captures, new E2eCapture(variable, path)] } };
                    var bindings = new Dictionary<string, string>(later.Case?.Bindings ?? new Dictionary<string, string>(), StringComparer.Ordinal) { [inputKey] = variable };
                    later = Bind(later, inputKey, variable) with { Case = later.Case! with { Bindings = bindings } };
                    notes.Add($"Steg {j + 1} bruker «{field}» fra svaret i steg {i + 1} (variabelen {{var:{variable}}}) i stedet for Test Data.");
                    break;
                }
            }
            result[j] = later;
        }
        return result;
    }

    private static IEnumerable<string> InputKeys(E2eStep s) =>
        new[] { s.Path, s.Document, s.VariablesJson }.SelectMany(t => E2eValues.Expressions(t)).Where(e => e.Kind == "input").Select(e => e.Name).Distinct(StringComparer.Ordinal);

    private static HeadlessE2eDraftStep Bind(HeadlessE2eDraftStep step, string inputKey, string variable)
    {
        string? R(string? t) => t?.Replace($"{{input:{inputKey}}}", $"{{var:{variable}}}", StringComparison.Ordinal);
        return step with
        {
            Step = step.Step with { Path = R(step.Step.Path)!, VariablesJson = R(step.Step.VariablesJson) },
            Checks = [.. step.Checks.Select(c => c with { Check = c.Check with { Expected = R(c.Check.Expected) } })],
        };
    }

    // ── Oppdater fra testtilfellet ────────────────────────────────────────────────────────────────────────────────────────────

    public HeadlessE2eRefreshPreview CaseRefreshPreview(string flowId)
    {
        var record = Records().FirstOrDefault(r => r.Draft.FlowId == flowId);
        if (record is null) return new(false, "Testflyten finnes ikke.", []);
        if (record.Protected) return new(false, "Testflyten er felles og kan ikke endres. Bruk «Lag kopi».", []);
        if (_cases is null) return new(false, CasesNotRead, []);
        if (CaseOutdated(record) is null) return new(false, "Testflyten er ikke utdatert: testtilfellene er de samme som da stegene ble laget.", []);
        var diffs = new List<HeadlessE2eRefreshStepDiff>();
        var blocked = new List<string>();
        foreach (var (step, n) in record.Draft.Steps.Select((s, i) => (s, i + 1)))
        {
            var old = StepText(step);
            if (step.Case is null) { diffs.Add(new(step.Key, step.Step.Name, old, old, false)); continue; }
            var (plan, entry) = Locate(step.Case);
            if (entry is null || entry.Removed || entry.Input.Kind == ScenarioTestKind.Manual)
            {
                blocked.Add($"Steg {n}: testtilfellet {step.Case.Display} er {(entry is null ? "slettet" : entry.Removed ? "fjernet" : "flyttet til Manuell testing")} – fjern steget under «Endre» eller lag testflyten på nytt.");
                diffs.Add(new(step.Key, step.Step.Name, old, "(finnes ikke lenger som teknisk testtilfelle)", true));
                continue;
            }
            var (spec, readiness) = BirkNext.HeadlessE2E.TestflowCases.Map(entry.Input);
            if (spec is null) { blocked.Add($"Steg {n}: testtilfellet {entry.Input.Display} er ikke klart for generering: {readiness.Detail}"); diffs.Add(new(step.Key, step.Step.Name, old, readiness.Detail, true)); continue; }
            var fresh = Refreshed(step, entry, plan!, spec);
            var text = StepText(fresh);
            diffs.Add(new(step.Key, step.Step.Name, old, text, text != old || plan!.PlanId != step.Case.PlanId));
        }
        if (blocked.Count > 0) return new(false, string.Join(" ", blocked), diffs);
        return new(true, $"{diffs.Count(d => d.Changed)} steg er endret i testplanen. Se forskjellen før du oppdaterer; testflyten blir et Utkast som må godkjennes på nytt.", diffs);
    }

    /// <summary>Takes the cases' current content into the steps (captures, identity, bindings and the tester's own checks are kept) and makes the
    /// flow an «Utkast». Never approves.</summary>
    public HeadlessE2eFlowActionResult CaseRefresh(string flowId)
    {
        var preview = CaseRefreshPreview(flowId);
        if (!preview.CanRefresh) return new(false, preview.Message, FlowView(flowId), [preview.Message]);
        var record = Records().First(r => r.Draft.FlowId == flowId);
        var inputs = record.Draft.Inputs.ToList();
        var steps = record.Draft.Steps.Select(step =>
        {
            if (step.Case is null || Locate(step.Case) is not ({ } plan, { } entry)) return step;
            var (spec, _) = BirkNext.HeadlessE2E.TestflowCases.Map(entry.Input);
            foreach (var i in spec!.Inputs) if (inputs.All(x => x.Key != i.Key)) inputs.Add(new E2eInput(i.Key, $"{i.Field} fra testtilfellet {entry.Input.Display}", i.TestDataReference));
            return Refreshed(step, entry, plan, spec);
        }).ToList();
        var now = clock.GetUtcNow();
        var names = string.Join(", ", preview.Steps.Where(s => s.Changed).Select(s => $"«{s.Name}»"));
        var note = $"Oppdatert fra testtilfellene {Time(now)}: {names}. Se over sjekkene og godkjenn på nytt.";
        var draft = record.Draft with { Steps = steps, Inputs = inputs };
        store.Update(s => s with
        {
            Flows = [.. s.Flows.Select(f => f.Draft.FlowId == flowId ? f with { Draft = draft, ApprovedHash = null, UpdatedAt = now, Notes = [note, .. f.Notes] } : f)],
        });
        AddHistory([new(flowId, now, "Oppdatert", note)]);
        return new(true, "Oppdatert fra testtilfellene. Testflyten er et Utkast til du godkjenner den på nytt.", FlowView(flowId), []);
    }

    private static HeadlessE2eDraftStep Refreshed(HeadlessE2eDraftStep step, TestflowCaseEntry entry, TestflowPlanCases plan, TestflowCaseStepSpec spec)
    {
        var draftCase = step.Case! with
        {
            PlanId = plan.PlanId, PlanName = plan.PlanName, CaseId = entry.Input.CaseId, StableId = entry.Input.StableId, Title = entry.Input.Title,
            ContentHash = BirkNext.HeadlessE2E.TestflowCases.ContentHash(entry.Input),
        };
        var (fresh, _) = CaseStep(step.Key, entry.Input, spec, draftCase);
        fresh = fresh with
        {
            Step = fresh.Step with { Captures = step.Step.Captures, Identity = step.Step.Identity },
            Checks = [.. fresh.Checks, .. step.Checks.Where(c => !c.Reason.StartsWith("Fra testtilfellet", StringComparison.Ordinal))],
        };
        foreach (var (inputKey, variable) in step.Case.Bindings ?? new Dictionary<string, string>()) fresh = Bind(fresh, inputKey, variable);
        return fresh;
    }

    private static string StepText(HeadlessE2eDraftStep s) =>
        $"{s.Step.Method.ToUpperInvariant()} {s.Step.Path}" + (s.Step.Document is { Length: > 0 } d ? "\n" + HeadlessE2eGenerator.Lf(d).Trim() : "")
        + (s.Step.VariablesJson is { Length: > 0 } v ? "\nVariabler: " + v : "")
        + (s.Step.Expect is { } e ? "\n" + e.Describe() : "")
        + string.Concat(s.Checks.Where(c => c.Enabled).Select(c => "\n• " + c.Check.Describe()));

    // ── Felles testflyter: Lag kopi, Tilbakestill til BirkNext-versjonen ──────────────────────────────────────────────────────

    /// <summary>«Lag kopi»: an editable «Utkast» copy of any flow (the way to change a protected one). The case references are kept.</summary>
    public HeadlessE2eFlowActionResult Copy(string flowId)
    {
        var records = Records();
        if (records.FirstOrDefault(r => r.Draft.FlowId == flowId) is not { } record) return new(false, "Testflyten finnes ikke.", null, []);
        var name = $"{record.Draft.Name} (kopi)";
        for (var n = 2; records.Any(r => HeadlessE2eGenerator.ClassName(r.Draft.Name) == HeadlessE2eGenerator.ClassName(name)); n++) name = $"{record.Draft.Name} (kopi {n})";
        if (name.Length > 80) return new(false, "Navnet på kopien blir for langt. Gi testflyten et kortere navn først.", null, []);
        var copyId = HeadlessE2eFlowRules.FlowId(name, records.Select(r => r.Draft.FlowId));
        var now = clock.GetUtcNow();
        var copy = new HeadlessE2eFlowRecord
        {
            Draft = record.Draft with { FlowId = copyId, Name = name }, Origin = record.Origin, ProfileId = record.ProfileId, CreatedAt = now, UpdatedAt = now,
            Notes = [$"Kopi av «{record.Draft.Name}» {Time(now)}."],
        };
        store.Update(s => s with { Flows = [.. s.Flows, copy] });
        AddHistory([new(copyId, now, "Laget", $"Kopi av «{record.Draft.Name}»")]);
        return new(true, $"«{name}» er laget. Kopien er et Utkast du kan endre og godkjenne.", FlowView(copyId), []);
    }

    /// <summary>«Tilbakestill til BirkNext-versjonen» for one shipped flow: BirkNext's content again, as shipped; other flows untouched.</summary>
    public HeadlessE2eFlowActionResult ResetToShipped(string flowId)
    {
        var record = Records().FirstOrDefault(r => r.Draft.FlowId == flowId);
        if (record?.SeedId is null) return new(false, "Bare testflyter fra BirkNext kan tilbakestilles.", FlowView(flowId), []);
        if (!HeadlessE2eFlowSeeds.ResetOne(store, record.SeedId, clock.GetUtcNow())) return new(false, "BirkNext leverer ikke denne testflyten lenger.", FlowView(flowId), []);
        AddHistory([new(flowId, clock.GetUtcNow(), "Tilbakestilt", "Tilbakestilt til BirkNext-versjonen")]);
        return new(true, "Tilbakestilt til BirkNext-versjonen.", FlowView(flowId), []);
    }

    // ── Resultater tilbake til testtilfellene ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The result each referenced case gets from a run: the step's own result (Bestått → Bestått, Feilet → Feilet, Blokkert → Blokkert; anything
    /// else gives no result). Without step results the flow's result counts only when it is Bestått (every step passed) or Blokkert (nothing was
    /// proven); a Feilet flow without step results cannot say which case failed, so none is recorded. Never greener than the run.
    /// </summary>
    internal IReadOnlyList<(HeadlessE2eDraftCase Case, ScenarioExecutionStatus Status, string Basis)> CaseResults(HeadlessE2eRunView run)
    {
        var list = new List<(HeadlessE2eDraftCase, ScenarioExecutionStatus, string)>();
        foreach (var record in Records())
        {
            if (run.Flows.FirstOrDefault(f => f.FlowId == record.Draft.FlowId) is not { } flow || flow.Message == HeadlessE2eResultMapper.NotInFile) continue;
            foreach (var (step, n) in record.Draft.Steps.Select((s, i) => (s, i + 1)).Where(x => x.s.Case is not null))
            {
                var status = flow.Steps.FirstOrDefault(s => s.Number == n)?.Status
                    ?? (flow.Status is HeadlessE2eStatus.Bestatt or HeadlessE2eStatus.Blokkert ? flow.Status : (HeadlessE2eStatus?)null);
                ScenarioExecutionStatus? mapped = status switch
                {
                    HeadlessE2eStatus.Bestatt => ScenarioExecutionStatus.Passed,
                    HeadlessE2eStatus.Feilet => ScenarioExecutionStatus.Failed,
                    HeadlessE2eStatus.Blokkert => ScenarioExecutionStatus.Blocked,
                    _ => null,
                };
                if (mapped is null) continue;
                var detail = flow.Steps.FirstOrDefault(s => s.Number == n)?.Detail;
                var basis = $"Fra testflyt «{record.Draft.Name}», steg {n}, kjøring {run.FileName} ({(run.RunStartedAt ?? run.ImportedAt).ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)})"
                    + (status == HeadlessE2eStatus.Blokkert && flow.Cause is { Length: > 0 } cause ? $": blokkert ({cause})" : "")
                    + (detail is { Length: > 0 } ? $". {detail}" : ".");
                list.Add((step.Case!, mapped.Value, basis));
            }
        }
        return list;
    }

    /// <summary>Records <see cref="CaseResults"/> on the cases (once per run and case). Returns how many cases got a result.</summary>
    internal async Task<int> RecordCaseResultsAsync(HeadlessE2eRunView run, CancellationToken ct)
    {
        if (_cases?.Source is not { } source) return 0;
        var recorded = 0;
        foreach (var (c, status, basis) in CaseResults(run))
        {
            var (plan, entry) = Locate(c);
            if (plan is null || entry is null) continue;
            if (await source.RecordAsync(plan.PlanId, entry.Input.CaseId, status, basis, $"testflyt-run:{run.Id}", ct)) recorded++;
        }
        return recorded;
    }
}

/// <summary>The project's testplans for one request, and where results go back (null in tests that only read).</summary>
public sealed record TestflowCaseContext(string ProjectKey, IReadOnlyList<TestflowPlanCases> Plans, ITestflowCaseSource? Source = null);

/// <summary>2026-12-14 (Testflyt): reads the selected project's testplans and records a testflyt result on a case. The app uses the testplans
/// (<see cref="TestplanTestflowCaseSource"/>); tests use a fake.</summary>
public interface ITestflowCaseSource
{
    Task<IReadOnlyList<TestflowPlanCases>> PlansAsync(string projectKey, CancellationToken ct);
    Task<bool> RecordAsync(Guid planId, string caseId, ScenarioExecutionStatus status, string basis, string runMarker, CancellationToken ct);
}

/// <summary>The testplans of Manual/Technical Testing as the case source (active plans of the project; developer test reviews left out).</summary>
public sealed class TestplanTestflowCaseSource(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService plans) : ITestflowCaseSource
{
    public const string Actor = "Headless E2E (testflyt)";

    public async Task<IReadOnlyList<TestflowPlanCases>> PlansAsync(string projectKey, CancellationToken ct) =>
        [.. (await plans.ProjectDraftsAsync(projectKey, ct))
            .Where(p => p.Purpose != TestPlanDraft.DeveloperTestReviewPurpose)
            .OrderBy(p => p.PlanName, StringComparer.CurrentCulture)
            .Select(p => new TestflowPlanCases(p.Id, p.PlanName, [.. p.Cases.Select(c => new TestflowCaseEntry(
                BirkNext.HeadlessE2E.TestflowCases.Of(c.Source.ScenarioId, c.EffectiveTitle, c.Edits), c.Review == TestCaseReviewState.Excluded))]))];

    public Task<bool> RecordAsync(Guid planId, string caseId, ScenarioExecutionStatus status, string basis, string runMarker, CancellationToken ct) =>
        plans.RecordTestflowResultAsync(planId, caseId, status, basis, runMarker, Actor, ct);
}
