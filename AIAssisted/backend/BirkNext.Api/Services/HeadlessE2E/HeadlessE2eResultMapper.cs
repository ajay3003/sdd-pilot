using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.TestEvidence;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E «Resultater»: maps a TRX file (read by the existing <c>TestExecutionImportService</c> / TRX provider) to flows and steps.
/// A result belongs to a flow by its test name (from the generator: «M2lbE2eTests.Flows.BarneprofilTests.Barneprofil») or by the flow id on its
/// step lines. Passed → Bestått; Failed → Feilet; skipped with a <c>BLOKKERT[cause]</c> reason → Blokkert with that cause (never Feilet, never
/// hidden); skipped without the marker → Ikke kjørt; a run that did not finish (error, timeout, aborted) → Feilet, since it proves nothing.
/// Steps come from the <c>BIRKNEXT-STEP</c> lines in the test output; a step without a line is «Ikke kjørt», never Bestått on its own,
/// except for a passed flow (every step ran and passed by construction). Steps of the business flow with no API are «Ikke dekket».
/// </summary>
public static class HeadlessE2eResultMapper
{
    public static string CauseText(E2eBlockCause cause) => cause switch
    {
        E2eBlockCause.SignIn => "Innlogging",
        E2eBlockCause.Role => "Rolle",
        E2eBlockCause.QaUnreachable => "QA ikke tilgjengelig",
        E2eBlockCause.Environment => "Miljø",
        _ => "Ukjent",
    };

    public static HeadlessE2eRunView Map(TestResultArtifactPreview preview, IReadOnlyList<E2eFlow> flows, string repository, DateTimeOffset importedAt)
    {
        var byTest = flows.ToDictionary(f => TestName(repository, f), StringComparer.Ordinal);
        var byId = flows.ToDictionary(f => f.FlowId, StringComparer.Ordinal);
        var results = new List<HeadlessE2eFlowResultView>();
        var other = 0;
        foreach (var execution in preview.Executions)
        {
            var lines = (execution.Output ?? "").Split('\n').Select(E2eMarkers.ParseStepLine).OfType<(string FlowId, int Number, E2eOutcome Outcome, string Detail)>().ToList();
            var flow = execution.FullyQualifiedName is { } fqn && byTest.TryGetValue(fqn, out var f) ? f
                : lines.Select(l => byId.GetValueOrDefault(l.FlowId)).FirstOrDefault(x => x is not null);
            if (flow is null) { other++; continue; }
            results.Add(MapOne(flow, execution, lines));
        }
        foreach (var missing in flows.Where(f => results.All(r => r.FlowId != f.FlowId)))
            results.Add(new(missing.FlowId, missing.Name, HeadlessE2eStatus.IkkeKjort, null, "Flyten er ikke med i filen.",
                [.. Steps(missing, [], HeadlessE2eStatus.IkkeKjort)]));
        var warnings = preview.Warnings.ToList();
        if (other > 0) warnings.Add($"{other} resultat(er) i filen hører ikke til en kjent flyt og er ikke vist.");
        return new HeadlessE2eRunView
        {
            Id = Guid.NewGuid().ToString("N"), ImportedAt = importedAt, FileName = preview.FileName, RunStartedAt = preview.Run?.StartedAt,
            Flows = [.. results.OrderBy(r => r.FlowId, StringComparer.Ordinal)], OtherResults = other, Warnings = warnings,
        };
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
        if (execution.ExecutionState == "Completed" && execution.Result == "Passed") { status = HeadlessE2eStatus.Bestatt; message = "Bestått."; }
        else if (execution.ExecutionState == "Completed" && execution.Result == "Failed") { status = HeadlessE2eStatus.Feilet; message = FirstLine(execution.ErrorMessage) ?? "Feilet."; }
        else if (execution.ExecutionState == "NotExecuted" && blocked is { } b) { status = HeadlessE2eStatus.Blokkert; cause = CauseText(b.Cause); message = b.Sentence; }
        else if (execution.ExecutionState == "NotExecuted") { status = HeadlessE2eStatus.IkkeKjort; message = FirstLine(execution.ErrorMessage) is { } why ? $"Hoppet over: {why}" : "Ikke kjørt."; }
        else { status = HeadlessE2eStatus.Feilet; message = $"Kjøringen ble ikke fullført ({execution.ExecutionState}); det beviser ingenting."; }
        return new(flow.FlowId, flow.Name, status, cause, message, [.. Steps(flow, lines.Where(l => l.FlowId == flow.FlowId).ToList(), status)]);
    }

    private static IEnumerable<HeadlessE2eStepResultView> Steps(E2eFlow flow, List<(string FlowId, int Number, E2eOutcome Outcome, string Detail)> lines, HeadlessE2eStatus flowStatus)
    {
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

    private static HeadlessE2eStatus Status(E2eOutcome outcome) => outcome switch
    {
        E2eOutcome.Passed => HeadlessE2eStatus.Bestatt,
        E2eOutcome.Failed => HeadlessE2eStatus.Feilet,
        E2eOutcome.Blocked => HeadlessE2eStatus.Blokkert,
        _ => HeadlessE2eStatus.IkkeKjort,
    };

    private static string? FirstLine(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().Split('\n')[0].Trim();
}
