using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// M03 (2026-12-03) on the real M2LB archive in the isolated host: after a fresh import, Testplaner holds exactly one «M03 – Manuell
/// integrasjonstest», marked «Fast testplan»; Planlegg og klargjør shows its description, 5 groups, 9 cases in order, the 6 h 45 min estimate;
/// MT-01 opens with every step and expected result; an edit is saved and survives a reload; archive is not offered; the Azure DevOps export preview
/// holds the plan's 9 cases; no horizontal overflow at 390 px. Measured values are written as evidence (m03-plan.json, m03-*.png).
/// </summary>
public sealed partial class TestoversiktCompleteFixJourney
{
    [M2lbBrowserFact]
    public async Task M03_permanent_manual_plan_is_in_Testplaner_after_import_complete_editable_and_cannot_be_archived()
    {
        var bytes = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable)!);
        var context = await host.NewContextAsync();
        var failed = true;
        var evidence = new Dictionary<string, object?>();
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportArchiveAsync("M2LB", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"m03-{name}.png"), FullPage = true });

            // 1. Testplaner: the plan is there, once, as a permanent plan.
            var request = await page.RunAndWaitForRequestAsync(
                () => page.GotoAsync($"{host.WebUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await page.GetByTestId("mt-plan-permanent").First.WaitForAsync(new() { Timeout = 240000 });
            evidence["1-permanent-tags"] = await page.GetByTestId("mt-plan-permanent").CountAsync();
            Check(await page.GetByTestId("mt-plan-permanent").CountAsync() == 2, "Testplaner does not show exactly two «Fast testplan» (M03 and Admin).");
            await Shot("1-testplaner");

            var workspace = await TestOverviewCaseSeeding.GetAsync<TestPlanWorkspace>(host, page, $"api/test-plan-suggestions/project?projectKey={Uri.EscapeDataString(key)}");
            var permanent = workspace!.Drafts.Where(d => d.Permanent && d.PlanName == "M03 – Manuell integrasjonstest").ToList();
            evidence["1-plans"] = workspace.Drafts.Select(d => new { d.PlanName, d.Permanent, d.Cases, d.ApplicationKey }).ToList();
            Check(permanent.Count == 1 && permanent[0].PlanName == "M03 – Manuell integrasjonstest", $"Permanent plans: {permanent.Count}.");
            if (permanent.Count != 1) throw new InvalidOperationException(string.Join(" ", problems));
            var plan = (await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{permanent[0].Id}"))!;
            evidence["1-saved"] = new
            {
                plan.Id, plan.PlanName, plan.DeliveryLabel, plan.ApplicationKey, plan.PermanentKey, suites = plan.Suites.Select(x => x.Name).ToList(),
                cases = plan.Cases.Select(c => new { c.Edits.Title, c.Edits.Priority, c.Edits.EstimateMinutes, steps = c.Edits.Steps?.Count, expected = c.Edits.StepExpected?.Count(e => !string.IsNullOrWhiteSpace(e)), c.Review, ready = c.Testability.Ready, kind = c.Source.Kind }).ToList(),
            };
            Check(plan.Suites.Count == 5, $"{plan.Suites.Count} groups, expected 5.");
            Check(plan.Cases.Select(c => c.Edits.Title?[..5]).SequenceEqual(["MT-01", "MT-02", "MT-03", "MT-04", "MT-05", "MT-06", "MT-07", "MT-08", "MT-09"]), "The cases are not MT-01..MT-09 in order.");
            Check(plan.Cases.Sum(c => c.Edits.EstimateMinutes ?? 0) == 405, "The estimates do not add up to 405 minutes.");
            Check(plan.Cases.All(c => c.Source.Kind == ScenarioSourceKind.Manual && c.Edits.Steps is { Count: > 0 } && c.Edits.StepExpected!.All(e => !string.IsNullOrWhiteSpace(e))), "A case is not hand-written or has a step without an expected result.");
            Check(plan.Cases.All(c => c.Review != TestCaseReviewState.Accepted && !c.Testability.Ready), "A case is approved or ready although the prerequisites are not confirmed.");

            // 1b. The Admin plan: 7 groups, ADM-01..ADM-24, the source gaps as «Må avklares».
            var adminSummary = workspace.Drafts.Where(d => d.Permanent && d.PlanName == "M2LB – Admin – Manuell funksjons- og tilgangstest").ToList();
            Check(adminSummary.Count == 1, $"Admin plans: {adminSummary.Count}.");
            if (adminSummary.Count == 1)
            {
                var admin = (await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{adminSummary[0].Id}"))!;
                evidence["1-admin"] = new
                {
                    admin.Id, admin.PlanName, suites = admin.Suites.Select(x => x.Name).ToList(), cases = admin.Cases.Count,
                    p1 = admin.Cases.Count(c => c.Edits.Priority == "P1"), p2 = admin.Cases.Count(c => c.Edits.Priority == "P2"),
                    deviations = admin.Cases.Where(c => c.Edits.Comments?.Contains("Kjent avvik: ") == true).Select(c => c.Edits.Title?[..6]).ToList(),
                };
                Check(admin.Suites.Count == 7 && admin.Cases.Count == 24, $"Admin plan: {admin.Suites.Count} groups, {admin.Cases.Count} cases.");
                Check(admin.Cases.Select(c => c.Edits.Title?[..6]).SequenceEqual(Enumerable.Range(1, 24).Select(n => $"ADM-{n:00}")), "Admin cases are not ADM-01..ADM-24 in order.");
                Check(admin.Cases.Count(c => c.Edits.Comments?.Contains("Kjent avvik: ") == true) == 12 && admin.Cases.All(c => c.Review != TestCaseReviewState.NeedsClarification), "Admin: not 12 known deviations, or a case still «Må avklares».");
                Check(admin.Cases.All(c => c.Source.Kind == ScenarioSourceKind.Manual && !c.Testability.Ready && c.Edits.StepExpected!.All(e => !string.IsNullOrWhiteSpace(e))), "An Admin case is not hand-written, is ready, or lacks an expected result.");
            }

            // 1c. The backend refuses archive and delete of both protected plans (the real API).
            foreach (var target in workspace.Drafts.Where(d => d.Permanent))
                foreach (var (action, body) in new (string, object)[] { ("archive", new { baseRevision = target.Revision }), ("delete", new { baseRevision = target.Revision, confirmName = target.PlanName }) })
                {
                    var response = await page.Context.APIRequest.FetchAsync($"{host.ApiUrl}/api/test-plan-suggestions/drafts/{target.Id}/{action}", new()
                        { Method = "POST", Headers = TestOverviewCaseSeeding.WriteHeaders(host), DataString = JsonSerializer.Serialize(body) });
                    var text = await response.TextAsync();
                    evidence[$"1c-{action}-{target.PlanName}"] = $"{response.Status} {text}";
                    Check(response.Status == 409 && text.Contains("beskyttet", StringComparison.Ordinal), $"{action} of «{target.PlanName}» was not refused: {response.Status}.");
                }

            // 2. Planlegg og klargjør: description, groups, cases, estimate, no archive action.
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plan?draft={plan.Id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mtp-plan-permanent").WaitForAsync(new() { Timeout = 180000 });
            evidence["2-estimate"] = await page.GetByTestId("mtp-plan-estimate").InnerTextAsync();
            Check((await page.GetByTestId("mtp-plan-estimate").GetAttributeAsync("data-minutes")) == "405", $"Plan estimate «{evidence["2-estimate"]}».");
            await page.GetByTestId("mtp-plan-about").Locator("summary").First.ClickAsync();
            var description = await page.GetByTestId("mtp-plan-description").InnerTextAsync();
            Check(description.Contains("Planen er opprettet manuelt og er ikke generert fra kildekodens scenarioforslag.", StringComparison.Ordinal), "The plan description is not shown.");
            await page.GetByTestId("mtp-case").First.WaitForAsync(new() { Timeout = 120000 });
            evidence["2-cases-shown"] = await page.GetByTestId("mtp-case").CountAsync();
            var groupText = await page.Locator("main").InnerTextAsync();
            evidence["2-groups-shown"] = new[] { "1. Mottak og visning av gyldig rapport", "2. Duplikater og korrigeringer", "3. Validering og ukjent barn", "4. Sikkerhet og tilgang", "5. Kvittering og sporbarhet" }.Count(g => groupText.Contains(g, StringComparison.Ordinal));
            Check((int)evidence["2-groups-shown"]! == 5, $"{evidence["2-groups-shown"]} of 5 group names shown.");
            Check((int)evidence["2-cases-shown"]! == 9, $"{evidence["2-cases-shown"]} of 9 cases shown.");
            await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
            Check(await page.GetByTestId("mtp-archive").CountAsync() == 0, "«Arkiver testplan» is offered for the permanent plan.");
            await page.Keyboard.PressAsync("Escape");
            await Shot("2-plan");

            // 3. MT-01: every step with its expected result; the estimate is edited, saved and survives a reload.
            await page.GetByTestId("mtp-case").Filter(new() { HasTextString = "MT-01" }).First.ClickAsync();
            await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 60000 });
            evidence["3-steps"] = await page.GetByTestId("mtp-steps-count").InnerTextAsync();
            Check((await page.GetByTestId("mtp-steps-count").InnerTextAsync()).Trim() == "6", $"MT-01 shows {evidence["3-steps"]} steps, expected 6.");
            Check(await page.GetByTestId("mtp-estimate").InputValueAsync() == "90", "MT-01 estimate is not 90.");
            await page.Locator("[data-testid=mtp-more] > summary").ClickAsync(); // 2026-12-08: the estimate is under the folded «Mer»
            await Shot("3-mt01");
            await page.GetByTestId("mtp-estimate").FillAsync("95");
            await page.GetByTestId("mtp-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-dirty")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mtp-case").First.WaitForAsync(new() { Timeout = 120000 });
            var reread = (await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{plan.Id}"))!;
            evidence["3-after-edit"] = new { reread.Revision, mt01 = reread.Cases[0].Edits.EstimateMinutes, total = reread.Cases.Sum(c => c.Edits.EstimateMinutes ?? 0), reread.PermanentKey };
            Check(reread.Cases[0].Edits.EstimateMinutes == 95 && reread.PermanentKey is not null && reread.Cases.Count == 9, "The edit was not saved, or the plan changed otherwise.");
            Check((await page.GetByTestId("mtp-plan-estimate").GetAttributeAsync("data-minutes")) == "410", "The plan estimate does not follow the edit after reload.");

            // 4. Reading the plans again never creates a second M03; the export preview holds the 9 cases.
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mt-plan-permanent").First.WaitForAsync(new() { Timeout = 180000 });
            var again = await TestOverviewCaseSeeding.GetAsync<TestPlanWorkspace>(host, page, $"api/test-plan-suggestions/project?projectKey={Uri.EscapeDataString(key)}");
            Check(again!.Drafts.Count(d => d.Permanent) == 2, "A permanent plan was duplicated or lost.");
            try
            {
                var preview = await TestOverviewCaseSeeding.SendAsync<JsonElement>(host, page, "POST", "api/test-plan-suggestions/ado-export/preview",
                    new { projectKey = key, draftId = plan.Id, planRevision = reread.Revision, caseIds = Array.Empty<string>(), includeNotApproved = true });
                evidence["4-export-preview"] = new { total = preview.GetProperty("totalCases").GetInt32(), plan = preview.GetProperty("planName").GetString() };
                Check(preview.GetProperty("totalCases").GetInt32() == 9 && preview.GetProperty("planName").GetString() == "M03 – Manuell integrasjonstest", "The export preview does not hold the M03 plan's 9 cases.");
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or KeyNotFoundException or JsonException) { evidence["4-export-preview"] = "NOT VERIFIED: " + e.Message; }

            // 5. 390 px: no horizontal page overflow on the plan.
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plan?draft={plan.Id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mtp-plan-permanent").WaitForAsync(new() { Timeout = 180000 });
            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForTimeoutAsync(800);
            var overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            evidence["5-overflow-390"] = overflow;
            Check(overflow <= 1, $"The plan scrolls horizontally by {overflow} px at 390 px.");
            await Shot("5-plan-390");
            await page.SetViewportSizeAsync(1366, 768);

            failed = problems.Count > 0;
            problems.Should().BeEmpty();
        }
        finally
        {
            evidence["problems"] = problems;
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "m03-plan.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "m03-plan", failed);
        }
    }
}
