using System.Text.Json;
using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-12 (final hardening): Testrapport «Miljø» said «Ikke oppgitt» although QA was bound to the project, and a Pipeline Review result put
/// «Pipeline source (M2LB.zip)» there. The report now names the testmiljø bound to the project, tells manual registrations («registrert manuelt»,
/// never «kjørt i QA») from a tool's results («kjørt av …» with its basis), reads legacy results neutrally, and says «Ikke registrert» only when
/// nothing is known.
/// </summary>
public sealed class PlanReportEnvironmentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static ScenarioExecutionEvent Manual(string caseId, string? freeText = null) =>
        new(Guid.NewGuid(), ScenarioExecutionStatus.Failed, "Feil", null, "anna", Now.AddMinutes(-5), caseId, freeText,
            Origin: ScenarioResultOrigin.Manual, EnvironmentId: "env-qa", EnvironmentName: "QA", BoundToProject: true);

    private static ScenarioExecutionEvent Tool(string caseId) =>
        new(Guid.NewGuid(), ScenarioExecutionStatus.Failed, "Ikke konfigurert", null, PipelineReviewCaseChecks.By, Now.AddMinutes(-3), caseId,
            Origin: ScenarioResultOrigin.Tool, Basis: "M2LB.zip (kildegjennomgang, ikke et testmiljø)");

    private static ScenarioExecutionEvent LegacyPipeline(string caseId) =>
        new(Guid.NewGuid(), ScenarioExecutionStatus.Passed, "ok", null, PipelineReviewCaseChecks.By, Now.AddMinutes(-2), caseId, "Pipeline source (M2LB.zip)");

    private static ScenarioExecutionEvent LegacyManual(string caseId) =>
        new(Guid.NewGuid(), ScenarioExecutionStatus.Passed, null, null, "bjørn", Now.AddMinutes(-1), caseId, "QA");

    private static PlanExecutionView View(params (string Id, ScenarioExecutionEvent? Latest)[] cases) => new()
    {
        PlanId = Guid.NewGuid(), PlanName = "M2LB – Renovate",
        Occurrences =
        [
            new ScenarioOccurrence
            {
                Key = "scenario:s1", ScenarioId = "s1", Title = "Avhengigheter oppdateres",
                CaseIds = [.. cases.Select(c => c.Id)],
                Cases = [.. cases.Select(c => new CaseRun { CaseId = c.Id, Title = c.Id, Status = c.Latest?.Status ?? ScenarioExecutionStatus.NotRun, Latest = c.Latest })],
                History = [.. cases.Select(c => c.Latest).OfType<ScenarioExecutionEvent>().OrderByDescending(e => e.At)],
            },
        ],
    };

    [Fact]
    public void Miljo_names_the_bound_testmiljo_and_tells_manual_from_tool_results()
    {
        var r = PlanReportBuilder.Build(View(("c1", Manual("c1")), ("c2", Tool("c2")), ("c3", null)), Now);

        r.BoundEnvironments.Should().Equal("QA");
        (r.RegisteredManually, r.RegisteredByTool, r.RegisteredUnknown).Should().Be((1, 1, 0));
        r.Environments.Should().BeEmpty("a source archive is never a stated environment");
        var lines = PlanReportBuilder.EnvironmentLines(r);
        lines.Should().Contain("Testmiljø knyttet til prosjektet: QA")
            .And.Contain("Registrert av Pipeline Review — grunnlag: M2LB.zip (kildegjennomgang, ikke et testmiljø)")
            .And.Contain("1 registrert manuelt · 1 registrert av verktøy")
            .And.Contain("Manuelt registrerte resultater er testerens egne registreringer; BirkNext har ikke kjørt dem i testmiljøet.");

        PlanReportBuilder.Registration(r.Items.Single(i => i.Case == "c1")).Should().Be("registrert manuelt · testmiljø knyttet til prosjektet: QA");
        PlanReportBuilder.Registration(r.Items.Single(i => i.Case == "c2")).Should().Be("kjørt av Pipeline Review · grunnlag: M2LB.zip (kildegjennomgang, ikke et testmiljø)");
        PlanReportBuilder.Registration(r.Items.Single(i => i.Case == "c3")).Should().Be("Ikke registrert");

        var html = System.Net.WebUtility.HtmlDecode(PlanReportBuilder.Html(r)); // the report encodes æøå as entities
        html.Should().Contain("Testmiljø knyttet til prosjektet: QA").And.Contain("registrert manuelt").And.Contain("kjørt av Pipeline Review")
            .And.NotContain("Ikke oppgitt").And.NotContain("Pipeline source");
        html.Should().NotContain("kjørt i QA", "a manual entry is never presented as a test BirkNext ran in QA");
        PlanReportBuilder.Markdown(r).Should().Contain("**Miljø:** Testmiljø knyttet til prosjektet: QA;").And.Contain("| Registrering |");

        using var json = JsonDocument.Parse(PlanReportBuilder.Json(r));
        var miljo = json.RootElement.GetProperty("miljo");
        miljo.GetProperty("knyttetTilProsjektet")[0].GetString().Should().Be("QA");
        (miljo.GetProperty("registrertManuelt").GetInt32(), miljo.GetProperty("registrertAvVerktoy").GetInt32()).Should().Be((1, 1));
        var results = json.RootElement.GetProperty("resultater");
        results[0].GetProperty("opprinnelse").GetString().Should().Be("Manual");
        results[1].GetProperty("grunnlag").GetString().Should().Be("M2LB.zip (kildegjennomgang, ikke et testmiljø)");
    }

    [Fact]
    public void The_testers_free_text_is_kept_next_to_the_bound_testmiljo()
    {
        var r = PlanReportBuilder.Build(View(("c1", Manual("c1", "QA (Edge)"))), Now);
        PlanReportBuilder.Registration(r.Items.Single()).Should().Be("registrert manuelt · testmiljø knyttet til prosjektet: QA · oppgitt miljø: QA (Edge)");
        PlanReportBuilder.EnvironmentLines(r).Should().Contain("Oppgitt miljø: QA (Edge)");
    }

    [Fact]
    public void Legacy_results_are_read_neutrally_and_a_legacy_pipeline_source_becomes_a_basis()
    {
        var r = PlanReportBuilder.Build(View(("c1", LegacyManual("c1")), ("c2", LegacyPipeline("c2"))), Now);

        PlanReportBuilder.Registration(r.Items.Single(i => i.Case == "c1")).Should().Be("oppgitt miljø: QA", "no origin recorded: the text as stored, labelled neutrally");
        PlanReportBuilder.Registration(r.Items.Single(i => i.Case == "c2")).Should().Be("kjørt av Pipeline Review · grunnlag: M2LB.zip (kildegjennomgang, ikke et testmiljø)");
        r.Environments.Should().Equal("QA");
        (r.RegisteredManually, r.RegisteredByTool, r.RegisteredUnknown).Should().Be((0, 1, 1));
        PlanReportBuilder.EnvironmentLines(r).Should().Contain("Oppgitt miljø: QA").And.NotContain(l => l.Contains("registrert manuelt"));
    }

    /// <summary>2026-12-13 (TEST-REPORT open observation): a Performance Test Review result recorded through the record-result endpoint showed as
    /// «registrert manuelt». The server now stores it as Origin = Tool; results stored before that (By = the tool, Origin = Manual) read the same.</summary>
    [Fact]
    public void A_Performance_Test_Review_result_reads_as_run_by_the_tool_also_when_stored_as_manual_before_the_fix()
    {
        ScenarioExecutionEvent Ptr(string caseId, string origin) =>
            new(Guid.NewGuid(), ScenarioExecutionStatus.Passed, "k6: 0 feil", null, BrowserToolRunners.PerformanceTestReview, Now.AddMinutes(-4), caseId, "QA",
                Origin: origin, EnvironmentId: "env-qa", EnvironmentName: "QA", BoundToProject: true);
        var r = PlanReportBuilder.Build(View(("c1", Ptr("c1", ScenarioResultOrigin.Tool)), ("c2", Ptr("c2", ScenarioResultOrigin.Manual))), Now);

        foreach (var c in new[] { "c1", "c2" })
            PlanReportBuilder.Registration(r.Items.Single(i => i.Case == c)).Should().Be("kjørt av Performance Test Review · miljø: QA");
        (r.RegisteredManually, r.RegisteredByTool).Should().Be((0, 2));
        PlanReportBuilder.EnvironmentLines(r).Should().Contain("Registrert av Performance Test Review i QA").And.NotContain(l => l.Contains("registrert manuelt"));
        PlanReportBuilder.Registration(Ptr("c3", ScenarioResultOrigin.Manual)).Should().StartWith("kjørt av Performance Test Review", "Testgjennomføring's history line");
        // A person's manual result is still manual.
        PlanReportBuilder.Registration(Manual("c4")).Should().StartWith("registrert manuelt");
    }

    [Fact]
    public void Nothing_known_is_Ikke_registrert()
    {
        var r = PlanReportBuilder.Build(View(("c1", null)), Now);
        PlanReportBuilder.EnvironmentLines(r).Should().Equal("Ikke registrert");
        PlanReportBuilder.Html(r).Should().Contain("<dd data-testid=\"btr-environment\"><div>Ikke registrert</div></dd>");
    }

    [Fact]
    public void A_history_line_reads_the_same_as_the_report()
    {
        PlanReportBuilder.Registration(Manual("c1")).Should().Be("registrert manuelt · testmiljø knyttet til prosjektet: QA");
        PlanReportBuilder.Registration(LegacyPipeline("c2")).Should().Contain("grunnlag: M2LB.zip");
    }
}
