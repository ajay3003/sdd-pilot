using System.Diagnostics;
using System.Globalization;
using System.Net;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// What one integration run uses besides the flow: the M2LB target (production block), the Altinn target (TT02 only, approved apps), the test
/// data, the synthetic child's identifier (from its environment variable; never written), the run's period and the run reference.
/// </summary>
public sealed record E2eIntegrationContext(
    E2eTarget Target,
    E2eAltinnTarget Altinn,
    IReadOnlyDictionary<string, E2eInputValue> Inputs,
    string ChildIdentifier,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    string RunReference);

/// <summary>
/// Runs an integration flow stage by stage (design «integration flows», section 4). Start submits in Altinn TT02 as the synthetic reporter and is
/// never retried; «Wait until» polls a readable place until its condition holds or the limit passes and never resends; «Follow» carries the
/// reference on. Each stage writes its own <c>BIRKNEXT-STEP</c> line with the followed reference and the time used. A stage with no readable API
/// is «Ikke observerbar» (never green) and does not stop the chain. The first stage that fails or is blocked stops it: later stages are
/// «Ikke nådd». A stage that runs out of time blocks the flow as <c>BLOKKERT[timeout: stage, limit]</c> with the last state seen. The flow is
/// Bestått only when every observable stage is.
/// </summary>
public sealed class E2eIntegrationRunner(
    IE2eAltinnApi altinn,
    IE2eAltinnTokenSource altinnTokens,
    E2eRunner? m2lb,
    string? m2lbBlocked,
    E2eIntegrationContext context,
    TimeProvider clock,
    Func<TimeSpan, CancellationToken, Task> delay,
    Action<string>? output = null)
{
    private sealed class RunState
    {
        public Uri? AppBase;
        public E2eAltinnInstance? Instance;
        public string? Reference;
        /// <summary>The form data type the app's data model named before Start (the flow's own when none was read).</summary>
        public string? FormDataType;
    }

    private sealed record StageOutcome(E2eStepResult Result, E2eBlockCause Cause, string? SkipReason = null);

    public async Task<E2eFlowResult> RunAsync(E2eFlow flow, CancellationToken ct = default)
    {
        if (flow.Integration is not { } integration)
            return Finish(flow, [], E2eOutcome.Failed, E2eBlockCause.None, "Testflyten er ikke en integrasjonsflyt.");
        var stages = integration.Stages.OrderBy(s => s.Number).ToList();

        // Before anything is sent: the production block (M2LB and Altinn), the flow's own rules and the test data guard.
        var safety = E2eProductionGuard.Evaluate(context.Target);
        if (!safety.Allowed) return Blocked(flow, stages, E2eBlockCause.Environment, safety.Reason);
        if (E2eAltinnGuard.TargetProblem(context.Altinn) is { } altinnProblem) return Blocked(flow, stages, E2eBlockCause.Environment, altinnProblem);
        if (E2eIntegrationRules.Violations(flow) is { Count: > 0 } violations)
            return Finish(flow, [], E2eOutcome.Failed, E2eBlockCause.None, "Testflyten ble ikke sendt: " + string.Join(" ", violations));
        if (E2eIntegrationTestData.InputProblem("barnet", integration.Altinn.ChildInput, context.Inputs) is { } childProblem)
            return Blocked(flow, stages, E2eBlockCause.TestData, childProblem);
        if (E2eAltinnGuard.ApprovedApp(integration.Altinn.AppId, context.Altinn, out var appReason) is not { } app)
            return Blocked(flow, stages, E2eBlockCause.Environment, appReason);

        var state = new RunState { AppBase = E2eAltinnGuard.AppBase(app.Org, app.App) };
        var results = new List<E2eStepResult>();
        E2eStage? stopper = null;
        StageOutcome? stop = null;
        foreach (var stage in stages)
        {
            StageOutcome outcome;
            if (stopper is not null && !stage.Implemented)
                outcome = new(new(stage.Number, stage.Name, stage.UnreadOutcome, stage.UnreadText), E2eBlockCause.None);
            else if (stopper is not null)
                outcome = new(new(stage.Number, stage.Name, E2eOutcome.NotReached, $"Ikke nådd: stadium {stopper.Number} stoppet kjeden."), E2eBlockCause.None);
            else if (!stage.Observable)
                outcome = new(new(stage.Number, stage.Name, stage.UnreadOutcome, stage.UnreadText), E2eBlockCause.None);
            else
            {
                var watch = Stopwatch.StartNew();
                outcome = await RunStageAsync(flow, integration, stage, state, ct);
                outcome = outcome with { Result = outcome.Result with { Detail = E2eMarkers.StageDetail(outcome.Result.Detail, state.Reference, watch.Elapsed) } };
            }
            outcome = outcome with { Result = outcome.Result with { Detail = E2eMasking.Mask(outcome.Result.Detail, context.Target.TestAccount) } };
            results.Add(outcome.Result);
            output?.Invoke(E2eMarkers.StepLine(flow.FlowId, outcome.Result));
            if (stopper is null && outcome.Result.Outcome is E2eOutcome.Failed or E2eOutcome.Blocked) { stopper = stage; stop = outcome; }
        }

        // A stage confirmed indirectly (the receiver between MU and SkoleService): «bekreftet indirekte» when the later stage it points to passed,
        // still never green on its own; «ikke bekreftet» when that stage did not pass.
        for (var i = 0; i < results.Count; i++)
        {
            var stage = stages[i];
            if (stage.ConfirmedBy is not { } by || results.FirstOrDefault(r => r.Number == by) is not { } later || results[i].Outcome != E2eOutcome.NotObservable) continue;
            var text = later.Outcome == E2eOutcome.Passed
                ? $"Bekreftet indirekte av stadium {by} (Ikke vurdert alene): {stage.NotObservableReason}"
                : $"Ikke bekreftet: stadium {by} ble ikke bestått, så stadiet kan ikke bekreftes indirekte. {stage.NotObservableReason}";
            results[i] = results[i] with { Detail = E2eMasking.Mask(text, context.Target.TestAccount) };
            output?.Invoke(E2eMarkers.StepLine(flow.FlowId, results[i]));
        }

        if (stopper is not null && stop is not null)
        {
            var message = $"Stadium {stopper.Number} «{stopper.Name}»: {E2eMarkers.ParseStageDetail(stop.Result.Detail).Text}";
            return Finish(flow, results, stop.Result.Outcome, stop.Cause, message, stop.SkipReason);
        }
        var observed = results.Count(r => r.Outcome == E2eOutcome.Passed);
        var notObservable = results.Count(r => r.Outcome == E2eOutcome.NotObservable);
        var notImplemented = results.Count(r => r.Outcome == E2eOutcome.NotImplemented);
        return Finish(flow, results, E2eOutcome.Passed, E2eBlockCause.None,
            $"Alle {observed} observerbare stadier bestått" + (notObservable > 0 ? $"; {notObservable} stadier er ikke observerbare (Ikke vurdert)" : "")
            + (notImplemented > 0 ? $"; {notImplemented} stadier er ikke implementert ennå, og dommen gjelder bare de implementerte stadiene" : "") + $". Kjøring {context.RunReference}.");
    }

    // ── Stages ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<StageOutcome> RunStageAsync(E2eFlow flow, E2eIntegration integration, E2eStage stage, RunState state, CancellationToken ct)
    {
        try
        {
            return stage.Observer switch
            {
                E2eStageObserver.AltinnSubmit => await SubmitAsync(integration, stage, state, ct),
                E2eStageObserver.AltinnInstanceEnded => await WaitForInstanceEndAsync(integration, stage, state, ct),
                E2eStageObserver.AltinnInstanceReference => Follow(stage, state),
                E2eStageObserver.AltinnDownloadConfirmed => await WaitForDownloadConfirmationAsync(integration, stage, state, ct),
                E2eStageObserver.M2lbApi => await ReadM2lbAsync(flow, stage, ct),
                _ => Done(stage, stage.UnreadOutcome, stage.UnreadText),
            };
        }
        catch (E2eAltinnRefusedException e) { return Done(stage, E2eOutcome.Blocked, $"Stoppet før kallet: {e.Message}", E2eBlockCause.Environment); }
        catch (HttpRequestException) { return Done(stage, E2eOutcome.Blocked, $"{stage.System} kunne ikke nås.", E2eBlockCause.QaUnreachable); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Done(stage, E2eOutcome.Blocked, $"{stage.System} svarte ikke i tide.", E2eBlockCause.QaUnreachable); }
        catch (System.Text.Json.JsonException) { return Done(stage, E2eOutcome.Failed, $"{stage.System} svarte med et dokument som ikke kan leses."); }
    }

    /// <summary>
    /// Start: the app's data model (read-only; a field it does not have → Blokkert, nothing sent), the reporter's Altinn token, the party, a new instance, the form, validation and ONE process/next. Nothing is retried: a refused
    /// or unanswered call stops the chain where it is. 401 → Blokkert (innlogging), 403 → Blokkert (rolle), 5xx → Blokkert (ikke tilgjengelig).
    /// </summary>
    private async Task<StageOutcome> SubmitAsync(E2eIntegration integration, E2eStage stage, RunState state, CancellationToken ct)
    {
        var start = integration.Altinn;
        // Before anything is sent (missing things 3.12): the app's data model, and every field of the flow placed in it. A field the model does
        // not have is Blokkert with its name and the model's version, never sent and never Feilet.
        var (modelCall, model) = await altinn.ReadFormModelAsync(state.AppBase!, ct);
        if (model is null)
            return Done(stage, E2eOutcome.Blocked, $"Datamodellen til {start.AppId} ble ikke lest, så skjemaet kan ikke sjekkes før innsending: {modelCall.Detail} Ingenting ble sendt.",
                (int)modelCall.Status >= 500 ? E2eBlockCause.QaUnreachable : E2eBlockCause.Environment);
        var (form, problems) = FormXml(start, model);
        if (form is null)
            return Done(stage, E2eOutcome.Blocked, $"Skjemaet passer ikke datamodellen til {start.AppId} (skjemaversjon {model.Version}): {string.Join(" ", problems)} Ingenting ble sendt.",
                E2eBlockCause.Environment);
        var dataType = state.FormDataType = model.DataType ?? start.FormDataType;

        var token = await altinnTokens.GetAsync(ct);
        if (token.Value is not { } value) return Done(stage, E2eOutcome.Blocked, token.Problem ?? "Ingen Altinn-token for innsenderen.", token.Cause == E2eBlockCause.None ? E2eBlockCause.SignIn : token.Cause);
        var (partyCall, party) = await altinn.CurrentPartyAsync(state.AppBase!, value, ct);
        if (party is not { } partyId) return FromCall(stage, partyCall);
        var (created, instance) = await altinn.CreateInstanceAsync(state.AppBase!, value, partyId, dataType, ct);
        if (instance is null) return FromCall(stage, created);
        state.Instance = instance;
        state.Reference = instance.Reference;
        var (stored, dataGuid) = await altinn.PutFormDataAsync(state.AppBase!, value, instance, dataType, form, start.ContentType, ct);
        if (!stored.Success) return FromCall(stage, stored, "Instansen er opprettet, men skjemaet ble ikke lagret: ");
        state.Instance = instance = instance with { FormDataGuid = dataGuid ?? instance.FormDataGuid };
        var (validated, errors, codes) = await altinn.ValidateAsync(state.AppBase!, value, instance, ct);
        if (!validated.Success) return FromCall(stage, validated);
        if (errors > 0)
            return Done(stage, E2eOutcome.Failed, $"Altinn-appen fant {errors} valideringsfeil ({(codes.Count > 0 ? string.Join(", ", codes) : "uten kode")}); prosessen ble ikke ført videre.");
        var next = await altinn.ProcessNextAsync(state.AppBase!, value, instance, ct);
        if (!next.Success) return FromCall(stage, next);
        var version = model.Namespace == start.Namespace && dataType == start.FormDataType ? ""
            : $" Appens skjemaversjon er {model.Version} (flyten ble laget mot {start.Namespace}); skjemaet er skrevet etter appens datamodell.";
        return Done(stage, E2eOutcome.Passed, $"Rapporten er sendt inn i Altinn TT02 ({start.AppId}) for testperioden {Date(context.PeriodFrom)}–{Date(context.PeriodTo)}; kjøring {context.RunReference}.{version}");
    }

    /// <summary>Wait until: reads the instance until its process has ended, or the limit passes. A read only — nothing is ever resent.</summary>
    private async Task<StageOutcome> WaitForInstanceEndAsync(E2eIntegration integration, E2eStage stage, RunState state, CancellationToken ct)
    {
        if (state.Instance is not { } instance) return Done(stage, E2eOutcome.Failed, "Ingen Altinn-instans å vente på: Start-stadiet ga ingen referanse.");
        var wait = stage.Wait ?? E2eWaitLimit.Default("standard");
        var token = await altinnTokens.GetAsync(ct);
        if (token.Value is not { } value) return Done(stage, E2eOutcome.Blocked, token.Problem ?? "Ingen Altinn-token for innsenderen.", token.Cause == E2eBlockCause.None ? E2eBlockCause.SignIn : token.Cause);
        var deadline = clock.GetUtcNow() + wait.Limit;
        var last = "ikke lest ennå";
        while (true)
        {
            var (call, read) = await altinn.GetInstanceAsync(state.AppBase!, value, instance, state.FormDataType ?? integration.Altinn.FormDataType, ct);
            if (call.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return FromCall(stage, call);
            if (read is { } now)
            {
                state.Instance = now;
                if (now.Ended is { } ended)
                    return Done(stage, E2eOutcome.Passed, $"Altinn-instansen er avsluttet {ended.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC (sluttsteg {now.EndEvent ?? "ikke oppgitt"}). Avsluttet i Altinn er ikke mottatt i MU.");
                last = $"prosessen står på {now.CurrentTask ?? "ingen oppgave"}";
            }
            else last = call.Detail;
            if (clock.GetUtcNow() + wait.Poll > deadline) return TimedOut(stage, wait, last);
            await delay(wait.Poll, ct);
        }
    }

    /// <summary>
    /// Wait until: reads the instance until the app owner org (e.g. «buf», from the app id) has confirmed the download. Meldingsutveksler confirms
    /// only after Service Bus accepted every message of the instance, so the confirmation proves MU picked the report up and queued it. A read only.
    /// </summary>
    private async Task<StageOutcome> WaitForDownloadConfirmationAsync(E2eIntegration integration, E2eStage stage, RunState state, CancellationToken ct)
    {
        if (state.Instance is not { } instance) return Done(stage, E2eOutcome.Failed, "Ingen Altinn-instans å vente på: Start-stadiet ga ingen referanse.");
        var org = integration.Altinn.AppId.Split('/')[0];
        var wait = stage.Wait ?? E2eWaitLimit.Default("standard");
        var token = await altinnTokens.GetAsync(ct);
        if (token.Value is not { } value) return Done(stage, E2eOutcome.Blocked, token.Problem ?? "Ingen Altinn-token for innsenderen.", token.Cause == E2eBlockCause.None ? E2eBlockCause.SignIn : token.Cause);
        var deadline = clock.GetUtcNow() + wait.Limit;
        var last = "ikke lest ennå";
        while (true)
        {
            var (call, read) = await altinn.GetInstanceAsync(state.AppBase!, value, instance, state.FormDataType ?? integration.Altinn.FormDataType, ct);
            if (call.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return FromCall(stage, call);
            if (read is { } now)
            {
                state.Instance = now;
                if (now.ConfirmedBy(org) is { } confirmation)
                    return Done(stage, E2eOutcome.Passed, $"«{org}» har bekreftet nedlastingen av instansen"
                        + (confirmation.ConfirmedOn is { } on ? $" {on.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC" : "") + ": MU har hentet rapporten og lagt den på Service Bus.");
                last = now.Confirmations is { Count: > 0 } others ? $"bekreftet av {string.Join(", ", others.Select(c => c.StakeholderId))}, ikke av «{org}»" : "ingen nedlastingsbekreftelse ennå";
            }
            else last = call.Detail;
            if (clock.GetUtcNow() + wait.Poll > deadline) return TimedOut(stage, wait, last);
            await delay(wait.Poll, ct);
        }
    }

    /// <summary>Follow: carries the Altinn instance reference on (no call: the reference this run already holds).</summary>
    private StageOutcome Follow(E2eStage stage, RunState state) =>
        state.Instance is { } instance
            ? Done(stage, E2eOutcome.Passed, $"Følger {stage.Follows ?? "referansen"}: {instance.Reference}.")
            : Done(stage, E2eOutcome.Failed, "Ingen referanse å følge: Start-stadiet ga ingen instans.");

    /// <summary>An M2LB read as the test account: once (Read), or until its checks hold within the limit (Wait until). A read only.</summary>
    private async Task<StageOutcome> ReadM2lbAsync(E2eFlow flow, E2eStage stage, CancellationToken ct)
    {
        if (m2lb is null) return Done(stage, E2eOutcome.Blocked, m2lbBlocked ?? "Testkontoen kan ikke logge inn.", E2eBlockCause.SignIn);
        var read = stage.Read!;
        var values = new E2eValues(context.Inputs);
        values.Set("runReference", context.RunReference);
        values.Set("periodFrom", Date(context.PeriodFrom));
        values.Set("periodTo", Date(context.PeriodTo));
        values.Set("period", context.PeriodFrom.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        var wait = stage.Kind == E2eStageKind.WaitUntil ? stage.Wait ?? E2eWaitLimit.Default("standard") : null;
        var deadline = wait is null ? (DateTimeOffset?)null : clock.GetUtcNow() + wait.Limit;
        while (true)
        {
            var (result, cause) = await m2lb.RunStepAsync(flow, read, values, ct);
            if (result.Outcome == E2eOutcome.Passed) return Done(stage, E2eOutcome.Passed, $"M2LB viser det som ventes: {stage.Expectation} ({result.Detail}).");
            if (result.Outcome == E2eOutcome.Blocked || wait is null) return Done(stage, result.Outcome, result.Detail, cause);
            if (clock.GetUtcNow() + wait.Poll > deadline) return TimedOut(stage, wait, result.Detail);
            await delay(wait.Poll, ct);
        }
    }

    // ── Results ────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static StageOutcome Done(E2eStage stage, E2eOutcome outcome, string detail, E2eBlockCause cause = E2eBlockCause.None) =>
        new(new(stage.Number, stage.Name, outcome, detail), outcome == E2eOutcome.Blocked && cause == E2eBlockCause.None ? E2eBlockCause.QaUnreachable : cause);

    private static StageOutcome TimedOut(E2eStage stage, E2eWaitLimit wait, string last) =>
        new(new(stage.Number, stage.Name, E2eOutcome.Blocked, $"Tidsavbrudd etter {wait.Describe()}{(wait.Assumed ? " (antatt grense)" : "")}. Siste tilstand: {last.TrimEnd('.')}."),
            E2eBlockCause.Timeout, E2eMarkers.TimeoutReason(stage.Name, wait.Describe(), last.TrimEnd('.') + "."));

    private static StageOutcome FromCall(E2eStage stage, E2eAltinnCall call, string prefix = "") => call.Status switch
    {
        HttpStatusCode.Unauthorized => Done(stage, E2eOutcome.Blocked, prefix + call.Detail, E2eBlockCause.SignIn),
        HttpStatusCode.Forbidden => Done(stage, E2eOutcome.Blocked, prefix + call.Detail, E2eBlockCause.Role),
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => Done(stage, E2eOutcome.Blocked, prefix + call.Detail, E2eBlockCause.QaUnreachable),
        _ => Done(stage, E2eOutcome.Failed, prefix + call.Detail),
    };

    private E2eFlowResult Blocked(E2eFlow flow, IReadOnlyList<E2eStage> stages, E2eBlockCause cause, string sentence)
    {
        var steps = stages.Select(s => new E2eStepResult(s.Number, s.Name, s.Observable ? E2eOutcome.NotReached : s.UnreadOutcome,
            s.Observable ? "Ikke nådd: testflyten ble blokkert før første stadium." : s.UnreadText)).ToList();
        foreach (var step in steps) output?.Invoke(E2eMarkers.StepLine(flow.FlowId, step));
        return Finish(flow, steps, E2eOutcome.Blocked, cause, sentence);
    }

    private E2eFlowResult Finish(E2eFlow flow, List<E2eStepResult> steps, E2eOutcome outcome, E2eBlockCause cause, string message, string? timeoutReason = null)
    {
        var result = new E2eFlowResult(flow.FlowId, outcome, cause, E2eMasking.Mask(message, context.Target.TestAccount), steps)
        {
            TimeoutReason = timeoutReason is null ? null : E2eMasking.Mask(timeoutReason, context.Target.TestAccount),
        };
        if (result.Blocked) output?.Invoke(result.SkipReason!);
        return result;
    }

    // ── The form ───────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The form as XML for the app's data model, written by <see cref="E2eAltinnFormXml"/>, the same writer BirkNext's Skolenærvær pack uses.
    /// Each field of the flow is placed in the model by its element name (<see cref="E2eAltinnFormSchema.Find"/>); root element, namespace,
    /// qualification, nesting and order come from the model, dates take the model's format and numbers its type. Null with the problems (in
    /// plain Norwegian, naming the field) when a field is missing or ambiguous in the model or its value does not fit: then nothing is sent.
    /// </summary>
    public (string? Xml, IReadOnlyList<string> Problems) FormXml(E2eAltinnStart start, E2eFormModel model)
    {
        var problems = new List<string>();
        if (model.RootElement is not { Length: > 0 } || model.Namespace is not { Length: > 0 }) problems.Add("Datamodellen oppgir ikke XML-rotelement og navnerom.");
        var values = new List<(string Path, string Value)>();
        foreach (var field in start.Fields)
        {
            var place = E2eAltinnFormSchema.Find(model, field.Path);
            if (place.Match == E2eFormElementMatch.Missing) { problems.Add($"Feltet «{field.Path}» finnes ikke i datamodellen."); continue; }
            if (place.Match == E2eFormElementMatch.Ambiguous)
            {
                problems.Add($"Feltet «{field.Path}» finnes flere steder i datamodellen ({string.Join(", ", place.Candidates)}).");
                continue;
            }
            var target = place.Field!;
            (string? Text, string? Problem) value = field.Value switch
            {
                E2eFormValue.ChildIdentifier => (context.ChildIdentifier, null),
                E2eFormValue.PeriodFrom => FormDate(context.PeriodFrom, field, target),
                E2eFormValue.PeriodTo => FormDate(context.PeriodTo, field, target),
                _ when target.Type is "number" or "integer" => E2eAltinnFormSchema.NumberText(field.Literal ?? "", target) is { } number
                    ? (number, null)
                    : (null, $"Feltet «{field.Path}» er {(target.Type == "integer" ? "et heltall" : "et tall")} i datamodellen ({target.Path}); verdien «{field.Literal}» passer ikke."),
                _ => (field.Literal ?? "", null),
            };
            if (value.Text is null) problems.Add(value.Problem!);
            else values.Add((target.Path, value.Text));
        }
        return problems.Count > 0 ? (null, problems) : (E2eAltinnFormXml.ToXml(model, values), []);
    }

    /// <summary>The date in the model's format; the flow's <see cref="E2eAltinnFormField.DateFormat"/> only when the model gives none. Never guessed.</summary>
    private static (string? Text, string? Problem) FormDate(DateOnly date, E2eAltinnFormField field, E2eFormModelField target) =>
        E2eAltinnFormSchema.DateText(date, target) is { } text ? (text, null)
        : field.DateFormat is "date" ? (Date(date), null)
        : field.DateFormat is "date-time" ? ($"{Date(date)}T00:00:00", null)
        : (null, $"Datofeltet «{field.Path}» har verken date- eller date-time-format i datamodellen ({target.Path}); formatet gjettes ikke.");

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
