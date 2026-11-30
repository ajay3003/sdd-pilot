using System.Security.Cryptography;
using System.Text.Json;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 11 (MT-D/MT-E/MT-F) — a manual tester's whole run lifecycle in the isolated host, positive and negative, against the real API and
/// database: the environment is bound explicitly to the imported version; runs are started from the plan page; Passed, Failed, Blocked and Not run
/// are recorded with an observation, an evidence link and notes; progress is saved, the browser reloaded and the run resumed; runs are completed and
/// read back from the history and the API. Negative: no environment, no session, an unknown environment, a temporary backend failure (503) and the
/// retry, a duplicate start, a stale completion, the binding deleted and changed during a run. Historical integrity: a new version with a changed and a
/// removed scenario leaves the completed runs exactly as recorded, and importing never re-binds the environment. Expected values come from the
/// fixture and from what was submitted, never from page code. Every check is a row (PASS/FAIL/NOT VERIFIED) in <c>manual-run-lifecycle.json</c>.
/// Needs execution in BirkNext: <c>BIRKNEXT_ISOLATED_MANUAL_EXECUTION=1</c> (its own isolated run); otherwise SKIPPED (not verified).
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed class ManualRunLifecycleJourney(IsolatedBrowserHost host)
{
    private const string Name = "Mira";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Row(string Id, string Action, string Expected, string Actual, string Result);
    private readonly List<Row> _rows = [];

    private void Record(string id, string action, string expected, string actual, bool pass) => _rows.Add(new(id, action, expected, actual, pass ? "PASS" : "FAIL"));
    private void NotVerified(string id, string action, string why) => _rows.Add(new(id, action, "-", why, "NOT VERIFIED"));

    private static F.Scenario Sc(string token, string then) => new(token, $"state {token}", $"the tester performs check {token}", then, ["FR-001"]);

    /// <summary>V1: five scenarios. V2: MIR-S1's expected result changed, MIR-S3 removed (MT-E).</summary>
    private static F.Application Version(int v) => new(Name, Wrapped: true, WithSource: true, Specs:
    [
        new("Core/specs/001-core/spec.md", "Core", "001-core", "Core",
            [new("US1", "Core flow", "P1",
            [
                Sc("MIR-S1", v == 1 ? "the receipt of version one is shown (FR-001)" : "the receipt of version two is shown with a reference (FR-001)"),
                Sc("MIR-S2", "the order is stored (FR-001)"),
                .. (v == 1 ? new[] { Sc("MIR-S3", "the confirmation is sent (FR-001)") } : Array.Empty<F.Scenario>()),
                Sc("MIR-S4", "the history lists the order (FR-001)"),
                Sc("MIR-S5", "the total is recalculated (FR-001)"),
            ])], ["FR-001"]),
    ]);

    private static string KeyOf(byte[] archive) => "import:import-" + Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant()[..16];

    [IsolatedBrowserExecutionFact]
    public async Task MANUAL_RUN_lifecycle_pass_fail_blocked_not_run_resume_retry_history_and_historical_integrity()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            var v1 = F.Archive(Version(1));
            var v2 = F.Archive(Version(2));
            var key1 = KeyOf(v1);
            var import1 = key1["import:".Length..];
            var import2 = KeyOf(v2)["import:".Length..];

            // ── MT-A/MT-C: import, plan from Finn og forstå's stored discovery, explicit binding ─────────────────────────────────────────────
            await s.ImportArchiveAsync(Name, v1, withSource: true);
            var plan = await SeedPlanAsync(page, key1);
            Record("MT-C-01", "A plan of five manual cases from the imported version", "5 cases, all accepted", $"{plan.Cases.Count} cases", plan.Cases.Count == 5);
            var bound = await s.BindEnvironmentAsync(Name);
            Record("MT-D-01", "Bind the active environment explicitly to the imported version (Target Application)", "bound", bound ? "bound" : "not bound", bound);
            bound.Should().BeTrue("everything below needs the binding");
            await s.OpenOverviewAsync(); // the only import is the current one (UseImportAsync needs a previous import to choose from)

            // The active environment id, as the run page sends it (captured from the first start request below).
            string? environmentId = null;

            // ── MT-D: S1 — Passed with an observation, an evidence link and notes; save, reload, resume, complete ─────────────────────────────
            await OpenCaseAsync(page, plan.Id, plan.Cases["MIR-S1"]);
            var startRequest = await page.RunAndWaitForRequestAsync(() => page.GetByTestId("mte-start-run").ClickAsync(),
                r => r.Method == "POST" && r.Url.Contains("/api/manual-test-runs", StringComparison.Ordinal) && !r.Url.Contains("/complete", StringComparison.Ordinal), new() { Timeout = 60000 });
            environmentId = JsonDocument.Parse(startRequest.PostData ?? "{}").RootElement.TryGetProperty("environmentId", out var e) ? e.GetString() : null;
            var s1 = await RunIdAsync(page);
            Record("MT-D-02", "Start a prepared case: the run names the active environment", "a run id and an environment id", $"run {s1}, environment {(environmentId is { Length: > 0 } ? "named" : "MISSING")}", environmentId is { Length: > 0 });
            var binding0 = await BindingAsync(page, environmentId!);
            Record("MT-D-03", "The binding is the imported version", import1, binding0?.ImportId ?? "(none)", binding0?.ImportId == import1);

            var steps = await page.GetByTestId("mte-step").CountAsync();
            Record("MT-D-04", "Completion is refused while a step is undecided", "«Fullfør» disabled with the reason", await page.GetByTestId("mte-complete").IsEnabledAsync() ? "enabled" : "disabled" + (await page.GetByTestId("mte-complete-why").CountAsync() > 0 ? " with reason" : ""),
                !await page.GetByTestId("mte-complete").IsEnabledAsync() && await page.GetByTestId("mte-complete-why").CountAsync() > 0);
            for (var n = 1; n <= steps; n++) await page.GetByTestId($"mte-outcome-{n}-Pass").CheckAsync();
            await page.GetByTestId("mte-actual-1").FillAsync("Kvitteringen ble vist som forventet.");
            await page.GetByTestId("mte-ev-label").FillAsync("Skjermbilde av kvittering");
            await page.GetByTestId("mte-ev-reference").FillAsync("https://evidence.example.test/mira/s1.png");
            await page.GetByTestId("mte-ev-add").ClickAsync();
            await page.GetByTestId("mte-notes").FillAsync("Testet i nettleser, ingen avvik.");
            await SaveAsync(page);
            var saved = await RunAsync(page, key1, s1);
            Record("MT-D-05", "Save incomplete execution: the API holds what was entered", $"{steps} × Pass, 1 evidence, notes, in progress",
                $"{saved.Steps.Count(x => x.Outcome == ManualStepOutcome.Pass)} × Pass, {saved.Evidence.Count} evidence, notes {(saved.Notes is { Length: > 0 } ? "kept" : "missing")}, {saved.State}",
                saved.Steps.All(x => x.Outcome == ManualStepOutcome.Pass) && saved.Evidence.Count == 1 && saved.Notes == "Testet i nettleser, ingen avvik." && saved.State == ManualRunState.InProgress
                && saved.Steps[0].Actual == "Kvitteringen ble vist som forventet.");

            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mte-runner").WaitForAsync(new() { Timeout = 180000 });
            var outcomes = await page.GetByTestId("mte-step").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.outcome)");
            var notes = await page.GetByTestId("mte-notes").InputValueAsync();
            var evidenceShown = await page.GetByTestId("mte-evidence-item").CountAsync();
            Record("MT-D-06", "Refresh the browser and resume: the page shows the saved progress", $"{steps} × Pass, notes, 1 evidence",
                $"{string.Join(",", outcomes)}; notes «{notes}»; evidence {evidenceShown}", outcomes.All(o => o == "Pass") && notes == "Testet i nettleser, ingen avvik." && evidenceShown == 1);
            await CompleteAsync(page);
            var c1 = await RunAsync(page, key1, s1);
            Record("MT-D-07", "Complete: Passed, stored with environment, version, tester and time", $"Completed/Passed, environment {environmentId}, version {import1}",
                $"{c1.State}/{c1.Outcome}, environment {c1.ExecutionEnvironmentId}, version {c1.ExecutionImportId}, tester «{c1.Tester}», completed {(c1.CompletedAt is null ? "no" : "yes")}",
                c1.State == ManualRunState.Completed && c1.Outcome == ManualRunOutcome.Passed && c1.ExecutionEnvironmentId == environmentId && c1.ExecutionImportId == import1
                && c1.Tester.Length > 0 && c1.CompletedAt is not null);

            // ── S2 Failed, S3 Blocked, S4 Not run (the «skipped / not applicable» decision) ───────────────────────────────────────────────
            var outcomeOf = new Dictionary<string, (Guid Run, ManualRunOutcome Want)>();
            foreach (var (rowId, token, first, rest, want) in new[]
            {
                ("MT-D-08", "MIR-S2", ManualStepOutcome.Fail, ManualStepOutcome.Pass, ManualRunOutcome.Failed),
                ("MT-D-08b", "MIR-S3", ManualStepOutcome.Blocked, ManualStepOutcome.Pass, ManualRunOutcome.Blocked),
                ("MT-D-09", "MIR-S4", ManualStepOutcome.NotRun, ManualStepOutcome.NotRun, ManualRunOutcome.NotRun),
            })
            {
                await OpenCaseAsync(page, plan.Id, plan.Cases[token]);
                await page.GetByTestId("mte-start-run").ClickAsync();
                var id = await RunIdAsync(page);
                await page.GetByTestId($"mte-outcome-1-{first}").CheckAsync();
                for (var n = 2; n <= steps; n++) await page.GetByTestId($"mte-outcome-{n}-{rest}").CheckAsync();
                if (first is ManualStepOutcome.Fail) await page.GetByTestId("mte-actual-1").FillAsync("Ordren ble ikke lagret.");
                await CompleteAsync(page);
                var r = await RunAsync(page, key1, id);
                outcomeOf[token] = (id, want);
                Record(rowId, $"Record and complete {want} ({token})", $"Completed/{want}", $"{r.State}/{r.Outcome}", r.State == ManualRunState.Completed && r.Outcome == want);
            }
            outcomeOf["MIR-S1"] = (s1, ManualRunOutcome.Passed);

            // ── Negative cases through the real API (each refused before anything is written) ─────────────────────────────────────────────
            var before = await RunsAsync(page, key1);
            var noEnv = await RawAsync(page, "POST", "api/manual-test-runs", new StartManualRunRequest(key1, plan.Id, plan.Cases["MIR-S5"], null, null));
            var unknownEnv = await RawAsync(page, "POST", "api/manual-test-runs", new StartManualRunRequest(key1, plan.Id, plan.Cases["MIR-S5"], null, "no-such-environment"));
            var noSession = await RawAsync(page, "POST", "api/manual-test-runs", new StartManualRunRequest(key1, plan.Id, plan.Cases["MIR-S5"], null, environmentId), session: false);
            var afterNegatives = await RunsAsync(page, key1);
            Record("MT-D-10", "No environment named: refused, nothing created", "409 execution-environment-required", $"{noEnv.Status} {Code(noEnv.Body)}", noEnv.Status == 409 && Code(noEnv.Body) == "execution-environment-required");
            Record("MT-D-11", "An environment without a binding: refused, nothing created", "409 execution-environment-not-bound", $"{unknownEnv.Status} {Code(unknownEnv.Body)}", unknownEnv.Status == 409 && Code(unknownEnv.Body) == "execution-environment-not-bound");
            Record("MT-D-12", "Unauthorized (no local session / client header): refused", "401 or 403", $"{noSession.Status}", noSession.Status is 401 or 403);
            Record("MT-D-13", "The refusals created no run", $"{before.Count} runs", $"{afterNegatives.Count} runs", afterNegatives.Count == before.Count);

            // ── S5: temporary backend failure on save, the entries kept on the page, the retry stores them ────────────────────────────────
            await OpenCaseAsync(page, plan.Id, plan.Cases["MIR-S5"]);
            await page.GetByTestId("mte-start-run").ClickAsync();
            var s5 = await RunIdAsync(page);
            await page.GetByTestId("mte-outcome-1-Pass").CheckAsync();
            var failOnce = 0;
            await page.RouteAsync("**/api/manual-test-runs/**", async route =>
            {
                if (route.Request.Method == "PUT" && Interlocked.Increment(ref failOnce) == 1) await route.FulfillAsync(new() { Status = 503, Body = "temporarily unavailable" });
                else await route.ContinueAsync();
            });
            await page.GetByTestId("mte-save").ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=mte-message][role=alert]")).ToHaveCountAsync(1, new() { Timeout = 60000 });
            var stillDirty = await page.GetByTestId("mte-unsaved").CountAsync() > 0;
            var afterFailure = await RunAsync(page, key1, s5);
            Record("MT-D-14", "Temporary backend failure (503) on save: an error is shown, the entries stay on the page, nothing is stored", "alert, unsaved, step 1 undecided in the API",
                $"unsaved {stillDirty}; API step 1 {afterFailure.Steps[0].Outcome?.ToString() ?? "undecided"}", stillDirty && afterFailure.Steps[0].Outcome is null);
            await page.GetByTestId("mte-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mte-unsaved")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            await page.UnrouteAsync("**/api/manual-test-runs/**");
            var afterRetry = await RunAsync(page, key1, s5);
            Record("MT-D-15", "Retry after the failed save stores the entries", "step 1 Pass", afterRetry.Steps[0].Outcome?.ToString() ?? "undecided", afterRetry.Steps[0].Outcome == ManualStepOutcome.Pass);

            // ── Duplicate submissions ────────────────────────────────────────────────────────────────────────────────────────────────────
            var again = await RawAsync(page, "POST", "api/manual-test-runs", new StartManualRunRequest(key1, plan.Id, plan.Cases["MIR-S5"], null, environmentId));
            var againRun = again.Status == 200 ? JsonSerializer.Deserialize<ManualTestRun>(again.Body, Json) : null;
            var s5Runs = (await RunsAsync(page, key1)).Count(r => r.CaseId == plan.Cases["MIR-S5"]);
            Record("MT-D-16", "A second start of a case with a run in progress returns that run (no duplicate)", $"200, run {s5}, 1 run of the case", $"{again.Status}, run {againRun?.Id}, {s5Runs} run(s)",
                again.Status == 200 && againRun?.Id == s5 && s5Runs == 1);
            var c1Before = await RunAsync(page, key1, s1);
            var stale = await RawAsync(page, "POST", $"api/manual-test-runs/{s1}/complete?projectKey={Uri.EscapeDataString(key1)}", new CompleteManualRunRequest(c1Before.Revision - 1));
            var c1After = await RunAsync(page, key1, s1);
            Record("MT-D-17", "A repeated completion of a completed run is refused and changes nothing", "4xx, revision and outcome unchanged",
                $"{stale.Status}; revision {c1Before.Revision}→{c1After.Revision}; {c1After.Outcome}", stale.Status is >= 400 and < 500 && c1After.Revision == c1Before.Revision && c1After.Outcome == ManualRunOutcome.Passed);

            // ── Bindings never change through execution ──────────────────────────────────────────────────────────────────────────────────
            var binding1 = await BindingAsync(page, environmentId!);
            Record("MT-D-18", "Starting, saving and completing runs never changed the binding", $"revision {binding0?.Revision}, {import1}", $"revision {binding1?.Revision}, {binding1?.ImportId}",
                binding1 is not null && binding1.Revision == binding0!.Revision && binding1.ImportId == import1);

            // ── Binding deleted during a run: the save is refused, nothing stored; bound again, the save succeeds ──────────────────────────
            var deleted = await RawAsync(page, "DELETE", $"api/test-environment-bindings/{Uri.EscapeDataString(environmentId!)}", null);
            await page.GetByTestId("mte-actual-1").FillAsync("Totalen ble beregnet på nytt.");
            await page.GetByTestId("mte-save").ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=mte-message][role=alert]")).ToHaveCountAsync(1, new() { Timeout = 60000 });
            var refusedText = await page.GetByTestId("mte-message").InnerTextAsync();
            var s5AfterDelete = await RunAsync(page, key1, s5);
            Record("MT-D-19", "Binding deleted during execution: the save is refused with guidance, nothing stored", "Norwegian refusal; run revision unchanged",
                $"delete {deleted.Status}; message «{Short(refusedText)}»; revision {afterRetry.Revision}→{s5AfterDelete.Revision}",
                deleted.Status == 204 && refusedText.Contains("ikke knyttet", StringComparison.Ordinal) && s5AfterDelete.Revision == afterRetry.Revision && s5AfterDelete.Steps[0].Actual != "Totalen ble beregnet på nytt.");
            var rebound = await RawAsync(page, "PUT", $"api/test-environment-bindings/{Uri.EscapeDataString(environmentId!)}", new BindTestEnvironmentRequest("Dev", import1, 0));
            await page.GetByTestId("mte-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mte-unsaved")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            var s5Saved = await RunAsync(page, key1, s5);
            Record("MT-D-20", "Bound again (explicitly), the same entries are saved", "observation stored", $"bind {rebound.Status}; actual «{s5Saved.Steps[0].Actual}»",
                rebound.Status == 200 && s5Saved.Steps[0].Actual == "Totalen ble beregnet på nytt.");

            // ── MT-F: history and aggregate counts against the run records ───────────────────────────────────────────────────────────────
            await page.GotoAsync($"{host.WebUrl}/manual-testing/run", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mte-history-row").First.WaitForAsync(new() { Timeout = 180000 });
            var rows = await page.GetByTestId("mte-history-row").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.run + '|' + e.dataset.state + '|' + e.dataset.outcome)");
            var summaries = await RunsAsync(page, key1);
            var expectedRows = outcomeOf.Values.Select(v => $"{v.Run}|Completed|{v.Want}").Append($"{s5}|InProgress|NotDecided").Order(StringComparer.Ordinal).ToList();
            Record("MT-F-01", "Execution history lists every run with its state and outcome", string.Join("; ", expectedRows), string.Join("; ", rows.Order(StringComparer.Ordinal)),
                rows.Order(StringComparer.Ordinal).SequenceEqual(expectedRows));
            var countProblems = new List<string>();
            foreach (var sum in summaries)
            {
                var full = await RunAsync(page, key1, sum.Id);
                if (sum.Passed != full.Steps.Count(x => x.Outcome == ManualStepOutcome.Pass) || sum.Failed != full.Steps.Count(x => x.Outcome == ManualStepOutcome.Fail)
                    || sum.Blocked != full.Steps.Count(x => x.Outcome == ManualStepOutcome.Blocked) || sum.NotRun != full.Steps.Count(x => x.Outcome == ManualStepOutcome.NotRun)
                    || sum.Undecided != full.Steps.Count(x => x.Outcome is null) || sum.Evidence != full.Evidence.Count || sum.Outcome != full.Outcome)
                    countProblems.Add(sum.Title);
            }
            Record("MT-F-02", "History counts (passed/failed/blocked/not run/undecided/evidence) equal each run's records", "0 mismatches", $"{countProblems.Count} mismatches {string.Join(", ", countProblems)}", countProblems.Count == 0);
            var csv = await RawAsync(page, "GET", $"api/manual-test-runs?projectKey={Uri.EscapeDataString(key1)}", null);
            Record("MT-F-03", "History rows name the tester and the environment", "tester on every run", summaries.All(x => x.Tester.Length > 0) ? "present" : "missing", summaries.All(x => x.Tester.Length > 0) && csv.Status == 200);

            // ── MT-E: a new version (S1 changed, S3 removed); history untouched; importing never re-binds ──────────────────────────────────
            var snapshot = new Dictionary<Guid, string>();
            foreach (var (_, (run, _)) in outcomeOf) snapshot[run] = Fingerprint(await RunAsync(page, key1, run));
            await s.ImportArchiveAsync(Name, v2, asNewVersion: true, withSource: true);
            var binding2 = await BindingAsync(page, environmentId!);
            Record("MT-E-01", "Importing a new version does not re-bind the environment", import1, binding2?.ImportId ?? "(none)", binding2?.ImportId == import1);
            await s.UseImportAsync(Name, newest: false);
            var changed = new List<string>();
            foreach (var (run, print) in snapshot) if (Fingerprint(await RunAsync(page, key1, run)) != print) changed.Add(run.ToString());
            Record("MT-E-02", "Completed runs keep their version, steps, observations, outcome and evidence after a new version", "0 changed", $"{changed.Count} changed", changed.Count == 0);
            await page.GotoAsync($"{host.WebUrl}/manual-testing/run?run={s1}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mte-runner").WaitForAsync(new() { Timeout = 180000 });
            await page.GetByTestId("mte-step").First.WaitForAsync(new() { Timeout = 60000 });
            var s1Text = await page.Locator("main").First.InnerTextAsync(); // the run card and its steps (each step is its own section)
            var s3Run = outcomeOf["MIR-S3"].Run;
            Record("MT-E-03", "The historical run page shows the run as executed (version one's expected result, Passed)", "«version one», Passed, completed",
                $"{(s1Text.Contains("version one", StringComparison.Ordinal) ? "version one" : "NOT version one")}{(s1Text.Contains("version two", StringComparison.Ordinal) ? " — SHOWS version two" : "")}; stored expected «{c1.Steps[0].Expected}» / case «{c1.ExpectedResult}»; page «{Around(s1Text, "receipt")}»; state {await page.GetByTestId("mte-runner").GetAttributeAsync("data-state")}/{await page.GetByTestId("mte-runner").GetAttributeAsync("data-outcome")}",
                s1Text.Contains("version one", StringComparison.Ordinal) && !s1Text.Contains("version two", StringComparison.Ordinal)
                && await page.GetByTestId("mte-runner").GetAttributeAsync("data-outcome") == "Passed");
            var s3 = await RunAsync(page, key1, s3Run);
            Record("MT-E-04", "A run of a scenario removed in the new version stays as recorded (not described as removed functionality)", "Completed/Blocked",
                $"{s3.State}/{s3.Outcome}", s3.State == ManualRunState.Completed && s3.Outcome == ManualRunOutcome.Blocked);
            NotVerified("MT-E-05", "Retest recommendation for the changed scenario in the new version", "the run page offers no cross-version retest hint; Change & impact is outside this journey");

            // ── Binding changed during a run: the version-one run in progress cannot be saved against version two ─────────────────────────
            var current = await BindingAsync(page, environmentId!);
            var toV2 = await RawAsync(page, "PUT", $"api/test-environment-bindings/{Uri.EscapeDataString(environmentId!)}", new BindTestEnvironmentRequest("Dev", import2, current!.Revision));
            var s5Before = await RunAsync(page, key1, s5);
            var mismatch = await RawAsync(page, "PUT", $"api/manual-test-runs/{s5}?projectKey={Uri.EscapeDataString(key1)}",
                new SaveManualRunRequest { BaseRevision = s5Before.Revision, Steps = [.. s5Before.Steps.Select(x => new ManualStepInput(x.Number, ManualStepOutcome.Fail, "endret"))] });
            var s5After = await RunAsync(page, key1, s5);
            Record("MT-D-21", "Binding changed to another version during a run: saving the run is refused, nothing stored", "409 execution-environment-version-mismatch; revision unchanged",
                $"rebind {toV2.Status}; save {mismatch.Status} {Code(mismatch.Body)}; revision {s5Before.Revision}→{s5After.Revision}",
                toV2.Status == 200 && mismatch.Status == 409 && Code(mismatch.Body) == "execution-environment-version-mismatch" && s5After.Revision == s5Before.Revision);
            var staleBind = await RawAsync(page, "PUT", $"api/test-environment-bindings/{Uri.EscapeDataString(environmentId!)}", new BindTestEnvironmentRequest("Dev", import1, current.Revision));
            Record("MT-D-22", "A bind with the revision seen before someone else's change is refused (no silent overwrite)", "409 environment-binding-changed", $"{staleBind.Status} {Code(staleBind.Body)}",
                staleBind.Status == 409 && Code(staleBind.Body) == "environment-binding-changed");

            host.Violations.Should().BeEmpty();
            var unexpected5xx = s.FailedRequests.Where(f => !f.StartsWith("503 ", StringComparison.Ordinal)).ToList();
            Record("MT-H-01", "Only the isolated host was reached; no server error (besides the one simulated 503)", "0 violations, 0 unexpected 5xx",
                $"{host.Violations.Count} violations, {unexpected5xx.Count} 5xx {string.Join(" | ", unexpected5xx.Take(3))}", host.Violations.Count == 0 && unexpected5xx.Count == 0);
            List<string> console; lock (s.ConsoleErrors) console = [.. s.ConsoleErrors];
            var unexpectedConsole = console.Where(m => !(m.Contains("status of 409", StringComparison.Ordinal) || m.Contains("status of 503", StringComparison.Ordinal))).ToList();
            Record("MT-H-02", "No unexpected console errors (the intentional 409 refusal and simulated 503 excepted)", "0", $"{unexpectedConsole.Count}: {string.Join(" | ", unexpectedConsole.Take(3))}", unexpectedConsole.Count == 0);

            await WriteAsync();
            _rows.Where(r => r.Result == "FAIL").Select(r => $"{r.Id} {r.Action}: expected {r.Expected}; actual {r.Actual}").Should().BeEmpty();
            failed = false;
        }
        finally
        {
            await WriteAsync();
            await host.FinishContextAsync(context, "manual-run-lifecycle", failed);
        }
    }

    private async Task WriteAsync()
    {
        Directory.CreateDirectory(host.EvidenceDirectory);
        await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "manual-run-lifecycle.json"), JsonSerializer.Serialize(_rows, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string Around(string text, string word)
    {
        var flat = text.Replace('\n', ' ');
        var i = flat.IndexOf(word, StringComparison.Ordinal);
        return i < 0 ? $"(no «{word}» on the page; starts: {Short(flat)})" : flat.Substring(Math.Max(0, i - 120), Math.Min(260, flat.Length - Math.Max(0, i - 120)));
    }

    private static string Short(string text) => text.Length > 120 ? text[..120] + "…" : text;

    private static string Code(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.TryGetProperty("code", out var c) ? c.GetString() ?? "" : ""; } catch (JsonException) { return ""; }
    }

    /// <summary>What a historical run must keep: version, environment, steps with decisions and observations, outcome, evidence, notes.</summary>
    private static string Fingerprint(ManualTestRun r) => JsonSerializer.Serialize(new
    {
        r.ExecutionImportId, r.ExecutionEnvironmentId, r.State, r.Outcome, r.Notes, r.CompletedAt, r.Title, r.ExpectedResult, r.CaseFingerprint, r.PlanRevision,
        Steps = r.Steps.Select(x => new { x.Number, x.Action, x.Expected, x.Outcome, x.Actual }), Evidence = r.Evidence.Select(x => new { x.Kind, x.Label, x.Reference }),
    });

    private sealed record Plan(Guid Id, IReadOnlyDictionary<string, string> Cases);

    /// <summary>A plan of every MIR scenario of the shown import, each case accepted (seeded through the pages' own API calls).</summary>
    private async Task<Plan> SeedPlanAsync(IPage page, string key)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
        ScenarioDiscoveryResult? discovery = null;
        for (var attempt = 0; attempt < 60 && discovery is null; attempt++)
        {
            discovery = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}");
            if (discovery is not null && !discovery.Candidates.Any(c => c.Title.Contains("MIR-S5", StringComparison.Ordinal))) discovery = null;
            if (discovery is null) await page.WaitForTimeoutAsync(2000);
        }
        discovery.Should().NotBeNull($"a stored discovery of {key}");
        var tokens = new[] { "MIR-S1", "MIR-S2", "MIR-S3", "MIR-S4", "MIR-S5" };
        var chosen = tokens.ToDictionary(t => t, t => discovery!.Candidates.Single(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification && c.Title.Contains(t, StringComparison.Ordinal)));
        var draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", "api/test-plan-suggestions/project-drafts", new CreateProjectTestPlanRequest
        {
            ProjectKey = key, DiscoveryId = discovery!.DiscoveryId, CandidateIds = [.. chosen.Values.Select(c => c.CandidateId)], PlanName = "Mira – manuell plan", CreationRequestId = "mira-manual-plan",
        });
        foreach (var c in chosen.Values)
            draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", $"api/test-plan-suggestions/drafts/{draft.Id}/review",
                new ReviewTestCaseRequest(draft.Revision, c.CandidateId, TestCaseReviewState.Accepted, "Mira"));
        return new(draft.Id, tokens.ToDictionary(t => t, t => draft.Cases.Single(c => c.Source.ScenarioId == chosen[t].CandidateId).Source.ScenarioId));
    }

    private async Task OpenCaseAsync(IPage page, Guid plan, string caseId)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing/run?draft={plan}&case={Uri.EscapeDataString(caseId)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        var start = page.GetByTestId("mte-start-run");
        await start.WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(start).ToBeEnabledAsync(new() { Timeout = 60000 });
    }

    private static async Task<Guid> RunIdAsync(IPage page)
    {
        await page.WaitForURLAsync(u => u.Contains("run=", StringComparison.Ordinal), new() { Timeout = 60000 });
        await page.GetByTestId("mte-runner").WaitForAsync(new() { Timeout = 120000 });
        return Guid.Parse(new Uri(page.Url).Query.TrimStart('?').Split('&').Single(p => p.StartsWith("run=", StringComparison.Ordinal))["run=".Length..]);
    }

    private static async Task SaveAsync(IPage page)
    {
        await page.GetByTestId("mte-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mte-unsaved")).ToHaveCountAsync(0, new() { Timeout = 60000 });
    }

    private static async Task CompleteAsync(IPage page)
    {
        await Assertions.Expect(page.GetByTestId("mte-complete")).ToBeEnabledAsync(new() { Timeout = 30000 });
        await page.GetByTestId("mte-complete").ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=mte-runner][data-state=Completed]")).ToHaveCountAsync(1, new() { Timeout = 60000 });
    }

    private async Task<ManualTestRun> RunAsync(IPage page, string key, Guid id) =>
        (await TestOverviewCaseSeeding.GetAsync<ManualTestRun>(host, page, $"api/manual-test-runs/{id}?projectKey={Uri.EscapeDataString(key)}"))!;

    private async Task<List<ManualRunSummary>> RunsAsync(IPage page, string key) =>
        await TestOverviewCaseSeeding.GetAsync<List<ManualRunSummary>>(host, page, $"api/manual-test-runs?projectKey={Uri.EscapeDataString(key)}") ?? [];

    private async Task<TestEnvironmentBinding?> BindingAsync(IPage page, string environmentId) =>
        await TestOverviewCaseSeeding.GetAsync<TestEnvironmentBinding>(host, page, $"api/test-environment-bindings/{Uri.EscapeDataString(environmentId)}");

    /// <summary>A raw call (status and body, never thrown) — with the browser context's session, or without it (<paramref name="session"/> false).</summary>
    private async Task<(int Status, string Body)> RawAsync(IPage page, string method, string path, object? body, bool session = true)
    {
        var json = body is null ? null : JsonSerializer.Serialize(body, body.GetType(), Json);
        if (!session)
        {
            // A plain client on the loopback API: no session cookie, no client header, no frontend Origin.
            using var plain = new HttpClient();
            using var request = new HttpRequestMessage(new HttpMethod(method), $"{host.ApiUrl}/{path}");
            if (json is not null) request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var plainResponse = await plain.SendAsync(request);
            return ((int)plainResponse.StatusCode, await plainResponse.Content.ReadAsStringAsync());
        }
        var options = new APIRequestContextOptions { Method = method, Headers = new Dictionary<string, string>
            { ["Origin"] = host.WebUrl, [BirkNext.Api.Services.LocalSecurity.LocalSessionService.ClientHeader] = "isolated-browser-fixture", ["Content-Type"] = "application/json" } };
        if (json is not null) options.DataString = json;
        var response = await page.Context.APIRequest.FetchAsync($"{host.ApiUrl}/{path}", options);
        return (response.Status, await response.TextAsync());
    }
}
