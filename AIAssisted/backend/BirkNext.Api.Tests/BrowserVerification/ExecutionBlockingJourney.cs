using System.Security.Cryptography;
using System.Text.Json;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 8 (DEF-V4-R6-02, F) — in the browser: an environment that runs another source version than the one shown can neither START a manual
/// test run («Start testkjøring») nor RECORD a technical result («Registrer resultat»); with the versions agreeing, both are offered. A small fixture
/// («Lumen» V1 → V2 as «Ny versjon»), one plan per version (the run page only opens a plan of the shown import), each with a manual and a technical
/// case, seeded through the pages' own API calls. Needs execution in BirkNext switched on: its own isolated run with
/// <c>BIRKNEXT_ISOLATED_MANUAL_EXECUTION=1</c>; otherwise SKIPPED (not verified). Evidence: <c>execution-blocking.json</c>.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed class ExecutionBlockingJourney(IsolatedBrowserHost host)
{
    private const string Name = "Lumen";
    private readonly List<object> _evidence = [];

    private static F.Scenario Sc(string token, string then) => new(token, $"state {token}", $"the tester runs check {token}", then, ["FR-001"]);

    private static F.Application Version(string label) => new(Name, Wrapped: true, WithSource: true, Specs:
    [
        new("Core/specs/001-core/spec.md", "Core", "001-core", "Core",
            [new("US1", "Core flow", "P1", [Sc("LUM-S1", $"the result of version {label} is shown (FR-001)"), Sc("LUM-S2", "the record is stored (FR-001)")])], ["FR-001"]),
    ]);

    private static string KeyOf(byte[] archive) => "import:import-" + Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant()[..16];

    [IsolatedBrowserExecutionFact]
    public async Task EXEC_BLOCK_an_environment_on_another_version_can_neither_start_a_run_nor_record_a_result()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            var v1 = F.Archive(Version("1"));
            var v2 = F.Archive(Version("2"));

            // V1, its plan; then V2 as a new version, its plan.
            await s.ImportArchiveAsync(Name, v1, withSource: true);
            var planV1 = await SeedPlanAsync(page, KeyOf(v1), "Lumen V1-plan");
            await s.ImportArchiveAsync(Name, v2, asNewVersion: true, withSource: true);
            var planV2 = await SeedPlanAsync(page, KeyOf(v2), "Lumen V2-plan");
            Step("seeded", new { planV1, planV2 });

            // The active environment runs Lumen (its newest version, V2).
            (await s.BindEnvironmentAsync(Name)).Should().BeTrue("the environment must be bound to Lumen for this check");

            // Compatible: V2 shown, the environment on V2 → «Start testkjøring» and «Registrer resultat» are offered.
            await s.UseImportAsync(Name, newest: true);
            (await StartStateAsync(page, planV2.PlanId, planV2.Manual)).Should().Be((true, false), "versions agree: the run can start, no block");
            (await RecordStateAsync(page)).Should().Be((true, false), "versions agree: a result can be recorded");

            // Incompatible: V1 shown explicitly, the environment on V2 → both are refused, and the page says why.
            await s.UseImportAsync(Name, newest: false);
            (await StartStateAsync(page, planV1.PlanId, planV1.Manual)).Should().Be((false, true), "another version than the environment's: the run cannot start");
            (await RecordStateAsync(page)).Should().Be((false, true), "another version than the environment's: no result can be recorded");

            // And back: V2 shown again → offered again (nothing was changed by the refusal).
            await s.UseImportAsync(Name, newest: true);
            (await StartStateAsync(page, planV2.PlanId, planV2.Manual)).Should().Be((true, false));

            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "execution-blocking.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            host.Violations.Should().BeEmpty();
            s.FailedRequests.Should().BeEmpty();
            failed = false;
        }
        finally
        {
            if (failed)
            {
                Directory.CreateDirectory(host.EvidenceDirectory);
                await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "execution-blocking-partial.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            }
            await host.FinishContextAsync(context, "execution-blocking", failed);
        }
    }

    private void Step(string name, object? observed) => _evidence.Add(new { step = name, observed });

    private sealed record SeededPlan(Guid PlanId, string Manual, string Technical);

    /// <summary>A plan of the import <paramref name="key"/> (the one shown now): S1 a manual case (approved), S2 a technical case.</summary>
    private async Task<SeededPlan> SeedPlanAsync(IPage page, string key, string name)
    {
        // Finn og forstå stores the import's discovery (what a plan is created from).
        await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
        ScenarioDiscoveryResult? discovery = null;
        for (var attempt = 0; attempt < 60 && discovery is null; attempt++)
        {
            discovery = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}");
            if (discovery is not null && !discovery.Candidates.Any(c => c.Title.Contains("LUM-S2", StringComparison.Ordinal))) discovery = null;
            if (discovery is null) await page.WaitForTimeoutAsync(2000);
        }
        discovery.Should().NotBeNull($"a stored discovery of {key}");
        var s1 = discovery!.Candidates.Single(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification && c.Title.Contains("LUM-S1", StringComparison.Ordinal));
        var s2 = discovery.Candidates.Single(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification && c.Title.Contains("LUM-S2", StringComparison.Ordinal));
        var draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", "api/test-plan-suggestions/project-drafts", new CreateProjectTestPlanRequest
        {
            ProjectKey = key, DiscoveryId = discovery.DiscoveryId, CandidateIds = [s1.CandidateId, s2.CandidateId], PlanName = name, CreationRequestId = "exec-block-" + name,
        });
        var manual = draft.Cases.Single(c => c.Source.ScenarioId == s1.CandidateId);
        var technical = draft.Cases.Single(c => c.Source.ScenarioId == s2.CandidateId);
        draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", $"api/test-plan-suggestions/drafts/{draft.Id}/review",
            new ReviewTestCaseRequest(draft.Revision, manual.Source.ScenarioId, TestCaseReviewState.Accepted, "Fixture"));
        var current = draft.Cases.Single(c => c.Source.ScenarioId == technical.Source.ScenarioId);
        draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "PUT", $"api/test-plan-suggestions/drafts/{draft.Id}", new SaveTestPlanDraftRequest
        {
            BaseRevision = draft.Revision, PlanName = draft.PlanName, DeliveryLabel = draft.DeliveryLabel, ScenarioIds = [.. draft.Cases.Select(c => c.Source.ScenarioId)], Suites = draft.Suites,
            Cases = [new TestCaseHumanPart { ScenarioId = current.Source.ScenarioId, SuiteId = current.SuiteId, Risk = current.Risk,
                Edits = current.Edits with { TestKind = ScenarioTestKind.Technical, TemplateValues = new() { ["tech.type"] = "TechnicalApi", ["tech.objective"] = "Lagres" } } }],
        });
        draft.Cases.Single(c => c.Source.ScenarioId == technical.Source.ScenarioId).Edits.TestKind.Should().Be(ScenarioTestKind.Technical, "fixture premise");
        return new(draft.Id, manual.Source.ScenarioId, technical.Source.ScenarioId);
    }

    /// <summary>The run page for one case: whether «Start testkjøring» is enabled, and whether the version block is shown.</summary>
    private async Task<(bool StartEnabled, bool Blocked)> StartStateAsync(IPage page, Guid plan, string caseId)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing/run?draft={plan}&case={Uri.EscapeDataString(caseId)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        var start = page.GetByTestId("mte-start-run");
        await start.WaitForAsync(new() { Timeout = 180000 });
        var state = (await start.IsEnabledAsync(), await page.GetByTestId("mte-start-version-block").CountAsync() > 0);
        var header = await page.GetByTestId("twh-version-conflict").CountAsync() > 0;
        Step($"start page plan {plan}", new { state.Item1, state.Item2, headerConflict = header });
        if (state.Item2) header.Should().BeTrue("the header names both versions whenever the run is blocked");
        return state;
    }

    /// <summary>Technical Testing → Testplaner: whether «Registrer resultat» is offered for the technical case, or the version block replaces it.</summary>
    private async Task<(bool RecordOffered, bool Blocked)> RecordStateAsync(IPage page)
    {
        await page.GotoAsync($"{host.WebUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("ttp-list").Or(page.GetByTestId("ttp-empty")).Or(page.GetByTestId("ttp-error")).First.WaitForAsync(new() { Timeout = 180000 });
        // «Resultat per teknisk testtilfelle» is a closed <details>; its rows are in the page already (read, not clicked: ttp-open is a link away).
        await page.GetByTestId("ttp-case").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        var state = (await page.GetByTestId("ttp-record").CountAsync() > 0, await page.GetByTestId("ttp-record-version-block").CountAsync() > 0);
        Step("technical plans", new { state.Item1, state.Item2 });
        return state;
    }
}
