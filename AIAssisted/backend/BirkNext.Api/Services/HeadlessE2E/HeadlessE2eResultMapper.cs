using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using System.Xml.Linq;
using BirkNext.TestEvidence;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E «Resultater»: maps a TRX file (read by the existing <c>TestExecutionImportService</c> / TRX provider) to flows and steps.
/// A result belongs to a flow by its test name (from the generator: «M2lbE2eTests.Flows.BarneprofilTests.Barneprofil») or by the flow id on its
/// step lines. Passed → Bestått; Failed → Feilet; skipped with a <c>BLOKKERT[cause]</c> reason → Blokkert with that cause (never Feilet, never
/// hidden); skipped without the marker → Ikke kjørt; a run that did not finish (error, timeout, aborted) → Feilet, since it proves nothing.
/// Steps come from the <c>BIRKNEXT-STEP</c> lines in the test output; a step without a line is «Ikke kjørt», never Bestått on its own,
/// except for a passed flow (every step ran and passed by construction). Steps of the business flow with no API are «Ikke dekket».
/// Integration flows: one row per stage. A stage with no readable API is «Ikke observerbar» (never Bestått, even in a passed flow); a stage after
/// the one that stopped the chain is «Ikke nådd»; a time-out is Blokkert with the cause «Tidsavbrudd». Each row keeps the reference the run
/// followed and the time the stage used.
/// </summary>
public static class HeadlessE2eResultMapper
{
    /// <summary>The message of a known flow that the imported file does not have (a draft, or a flow added after the run).</summary>
    public const string NotInFile = "Flyten er ikke med i filen.";

    public static string CauseText(E2eBlockCause cause) => cause switch
    {
        E2eBlockCause.SignIn => "Innlogging",
        E2eBlockCause.Role => "Rolle",
        E2eBlockCause.QaUnreachable => "QA ikke tilgjengelig",
        E2eBlockCause.Environment => "Miljø",
        E2eBlockCause.Timeout => "Tidsavbrudd",
        E2eBlockCause.TestData => "Testdata",
        _ => "Ukjent",
    };

    public static string StageKindText(E2eStageKind kind) => kind switch
    {
        E2eStageKind.Start => "Start",
        E2eStageKind.WaitUntil => "Vent til",
        E2eStageKind.Follow => "Følg",
        _ => "Les",
    };

    /// <summary>«2 av 7 stadier kan observeres» — the others are «Ikke observerbar» and not part of Bestått.</summary>
    public static string CoverageText(E2eIntegration integration) =>
        $"{integration.Stages.Count(s => s.Observable)} av {integration.Stages.Count} stadier kan observeres"
        + (integration.Stages.Count(s => !s.Implemented) is var missing and > 0 ? $"; {missing} er ikke implementert ennå og er utenfor dommen" : "");

    /// <param name="messages">Extra output per TRX test name (<see cref="TrxTextMessages"/>): the lines a runner wrote as <c>TextMessages</c>
    /// instead of <c>StdOut</c> (xUnit v3's own TRX writer does so for the test output helper). Read only for the step lines.</param>
    public static HeadlessE2eRunView Map(TestResultArtifactPreview preview, IReadOnlyList<E2eFlow> flows, string repository, DateTimeOffset importedAt,
        IReadOnlyDictionary<string, string>? messages = null)
    {
        var byTest = flows.ToDictionary(f => TestName(repository, f), StringComparer.Ordinal);
        var byId = flows.ToDictionary(f => f.FlowId, StringComparer.Ordinal);
        var results = new List<HeadlessE2eFlowResultView>();
        var other = 0;
        foreach (var execution in preview.Executions)
        {
            var extra = messages is not null && messages.TryGetValue(execution.TestName, out var m) ? m : "";
            var lines = ((execution.Output ?? "") + "\n" + extra).Split('\n').Select(E2eMarkers.ParseStepLine).OfType<(string FlowId, int Number, E2eOutcome Outcome, string Detail)>().ToList();
            var flow = execution.FullyQualifiedName is { } fqn && byTest.TryGetValue(fqn, out var f) ? f
                : lines.Select(l => byId.GetValueOrDefault(l.FlowId)).FirstOrDefault(x => x is not null);
            if (flow is null) { other++; continue; }
            results.Add(MapOne(flow, execution, lines));
        }
        foreach (var missing in flows.Where(f => results.All(r => r.FlowId != f.FlowId)))
            results.Add(new(missing.FlowId, missing.Name, HeadlessE2eStatus.IkkeKjort, null, NotInFile,
                [.. Steps(missing, [], HeadlessE2eStatus.IkkeKjort)])
            { IsIntegration = missing.Integration is not null, Coverage = missing.Integration is { } i ? CoverageText(i) : null });
        var warnings = preview.Warnings.ToList();
        if (other > 0) warnings.Add($"{other} resultat(er) i filen hører ikke til en kjent testflyt og er ikke vist.");
        return new HeadlessE2eRunView
        {
            Id = Guid.NewGuid().ToString("N"), ImportedAt = importedAt, FileName = preview.FileName, RunStartedAt = preview.Run?.StartedAt,
            Flows = [.. results.OrderBy(r => r.FlowId, StringComparer.Ordinal)], OtherResults = other, Warnings = warnings,
        };
    }

    /// <summary>
    /// TRX <c>Output/TextMessages/Message</c> per test name. VSTest's TRX logger (the pipeline's <c>dotnet test --logger trx</c>) puts the test
    /// output in <c>StdOut</c>; xUnit v3's own TRX writer (<c>-result-trx</c>, verified with xunit.v3 4.0.4) puts it in <c>TextMessages</c> and only
    /// the skip reason in <c>StdOut</c>. Reading both keeps the step lines whichever runner wrote the file. Empty when the file cannot be read.
    /// </summary>
    public static IReadOnlyDictionary<string, string> TrxTextMessages(byte[] trx)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var reader = System.Xml.XmlReader.Create(new MemoryStream(trx), new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 0, IgnoreComments = true, IgnoreProcessingInstructions = true,
            });
            var doc = System.Xml.Linq.XDocument.Load(reader);
            foreach (var result in doc.Descendants().Where(e => e.Name.LocalName == "UnitTestResult"))
            {
                var name = result.Attribute("testName")?.Value;
                var lines = result.Elements().Where(e => e.Name.LocalName == "Output").Elements().Where(e => e.Name.LocalName == "TextMessages")
                    .Elements().Where(e => e.Name.LocalName == "Message").Select(e => e.Value).ToList();
                if (name is { Length: > 0 } && lines.Count > 0) map[name] = string.Join('\n', lines);
            }
        }
        catch (Exception e) when (e is System.Xml.XmlException or InvalidOperationException) { map.Clear(); }
        return map;
    }

    public static string TestName(string repository, E2eFlow flow)
    {
        var cls = HeadlessE2eGenerator.ClassName(flow.Name);
        return $"{repository}.Flows.{cls}Tests.{cls}";
    }

    private static HeadlessE2eFlowResultView MapOne(E2eFlow flow, NormalizedTestExecution execution, List<(string FlowId, int Number, E2eOutcome Outcome, string Detail)> lines)
    {
        var blocked = E2eMarkers.ParseBlocked(execution.ErrorMessage) ?? E2eMarkers.ParseBlocked(execution.Output);
        HeadlessE2eStatus status;
        string? cause = null;
        string message;
        if (execution.ExecutionState == "Completed" && execution.Result == "Passed")
        {
            status = HeadlessE2eStatus.Bestatt;
            message = flow.Integration is { } passed && passed.Stages.Count(s => !s.Observable) is var unobserved and > 0
                ? $"Bestått for de {passed.Stages.Count(s => s.Observable)} stadiene som kan observeres. {passed.Stages.Count(s => !s.Observable && s.Implemented)} stadier er ikke observerbare (Ikke vurdert)."
                  + (passed.Stages.Count(s => !s.Implemented) is var notImplemented and > 0
                      ? (notImplemented == 1 ? " 1 stadium er" : $" {notImplemented} stadier er") + " ikke implementert ennå; dommen gjelder bare de implementerte stadiene." : "")
                : "Bestått.";
        }
        else if (execution.ExecutionState == "Completed" && execution.Result == "Failed") { status = HeadlessE2eStatus.Feilet; message = FirstLine(execution.ErrorMessage) ?? "Feilet."; }
        else if (execution.ExecutionState == "NotExecuted" && blocked is { } b) { status = HeadlessE2eStatus.Blokkert; cause = CauseText(b.Cause); message = b.Sentence; }
        else if (execution.ExecutionState == "NotExecuted") { status = HeadlessE2eStatus.IkkeKjort; message = FirstLine(execution.ErrorMessage) is { } why ? $"Hoppet over: {why}" : "Ikke kjørt."; }
        else { status = HeadlessE2eStatus.Feilet; message = $"Kjøringen ble ikke fullført ({execution.ExecutionState}); det beviser ingenting."; }
        return new(flow.FlowId, flow.Name, status, cause, message, [.. Steps(flow, lines.Where(l => l.FlowId == flow.FlowId).ToList(), status)])
        { IsIntegration = flow.Integration is not null, Coverage = flow.Integration is { } i ? CoverageText(i) : null };
    }

    private static IEnumerable<HeadlessE2eStepResultView> Steps(E2eFlow flow, List<(string FlowId, int Number, E2eOutcome Outcome, string Detail)> lines, HeadlessE2eStatus flowStatus)
    {
        if (flow.Integration is { } integration)
        {
            foreach (var stage in integration.Stages.OrderBy(s => s.Number)) yield return Stage(stage, lines, flowStatus);
            yield break;
        }
        foreach (var step in flow.Steps.OrderBy(s => s.Number))
        {
            if (lines.LastOrDefault(l => l.Number == step.Number) is { FlowId: not null } line)
                yield return new(step.Number, step.Name, Status(line.Outcome), line.Detail.Replace('∕', '/').Replace('¦', '|'));
            else if (flowStatus == HeadlessE2eStatus.Bestatt)
                yield return new(step.Number, step.Name, HeadlessE2eStatus.Bestatt, "Bestått (testen bestod; ingen steglinje i filen).");
            else
                yield return new(step.Number, step.Name, HeadlessE2eStatus.IkkeKjort, "Ingen steglinje i filen.");
        }
        foreach (var n in flow.NotCovered ?? [])
            yield return new(n.Number, n.Name, HeadlessE2eStatus.IkkeDekket, n.Reason);
    }

    private static HeadlessE2eStepResultView Stage(E2eStage stage, List<(string FlowId, int Number, E2eOutcome Outcome, string Detail)> lines, HeadlessE2eStatus flowStatus)
    {
        if (lines.LastOrDefault(l => l.Number == stage.Number) is { FlowId: not null } line)
        {
            var status = Status(line.Outcome);
            // A stage BirkNext cannot read is never green, whatever the line says; a stage not implemented yet is never green and never a failure.
            if (!stage.Implemented) status = HeadlessE2eStatus.IkkeImplementert;
            else if (!stage.Observable && status == HeadlessE2eStatus.Bestatt) status = HeadlessE2eStatus.IkkeObserverbar;
            var (text, reference, elapsed) = E2eMarkers.ParseStageDetail(line.Detail.Replace('∕', '/').Replace('¦', '|'));
            return new(stage.Number, stage.Name, status, text) { Reference = reference, Elapsed = elapsed };
        }
        if (!stage.Implemented) return new(stage.Number, stage.Name, HeadlessE2eStatus.IkkeImplementert, $"Ikke implementert (utenfor dommen): {stage.NotObservableReason}");
        if (!stage.Observable) return new(stage.Number, stage.Name, HeadlessE2eStatus.IkkeObserverbar, $"Ikke observerbar (Ikke vurdert): {stage.NotObservableReason}");
        return flowStatus == HeadlessE2eStatus.Bestatt
            ? new(stage.Number, stage.Name, HeadlessE2eStatus.Bestatt, "Bestått (testen bestod; ingen stadielinje i filen).")
            : new(stage.Number, stage.Name, HeadlessE2eStatus.IkkeKjort, "Ingen stadielinje i filen.");
    }

    private static HeadlessE2eStatus Status(E2eOutcome outcome) => outcome switch
    {
        E2eOutcome.Passed => HeadlessE2eStatus.Bestatt,
        E2eOutcome.Failed => HeadlessE2eStatus.Feilet,
        E2eOutcome.Blocked => HeadlessE2eStatus.Blokkert,
        E2eOutcome.NotReached => HeadlessE2eStatus.IkkeNadd,
        E2eOutcome.NotObservable => HeadlessE2eStatus.IkkeObserverbar,
        E2eOutcome.NotImplemented => HeadlessE2eStatus.IkkeImplementert,
        _ => HeadlessE2eStatus.IkkeKjort,
    };

    private static string? FirstLine(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().Split('\n')[0].Trim();
}
