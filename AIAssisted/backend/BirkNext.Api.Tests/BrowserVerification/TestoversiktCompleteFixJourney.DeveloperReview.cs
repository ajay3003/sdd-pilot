using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Utviklertestgjennomgang on the real M2LB archive in the isolated host (2026-12-02): import → Testplaner «Gjennomgå utviklertester» → preview by
/// module → create a REVIEW (not a test plan) → compact groups → open the HendelseService end-to-end group (facts, unknowns, at most two questions)
/// → record «Mulig dekningshull» with a rationale → a clarification with an owner → a draft case in an ordinary plan → reload: decision, clarification
/// and follow-up kept → the review never appears among the ordinary test plans → 390 px without horizontal overflow. Evidence: developer-review.json,
/// dtr-*.png.
/// </summary>
public sealed partial class TestoversiktCompleteFixJourney
{
    [M2lbBrowserFact]
    public async Task DTR_developer_test_review_from_import_to_a_recorded_gap_and_a_draft_case_on_real_M2LB()
    {
        var archive = Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable)!;
        var bytes = await File.ReadAllBytesAsync(archive);
        var context = await host.NewContextAsync();
        var failed = true;
        var evidence = new Dictionary<string, object?> { ["archiveSha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportArchiveAsync("M2LB-dtr", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"dtr-{name}.png"), FullPage = false });
            var request = await page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await s.WaitForFiguresAsync();
            var ordinary = await CreateE2EPlanAsync(s, key, "Technical"); // an ordinary plan to receive the follow-up

            // 1. Technical Testing → Testplaner's second tab «Utviklertestgjennomgang» (2026-12-03; moved from Manual Testing 2026-12-06) starts the review; the tab is in the address; the preview counts the
            //    developer tests and groups by module.
            await page.GotoAsync($"{host.WebUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            Check(await page.GetByText("Gjennomgå utviklertester").CountAsync() == 0, "The separate review button is still shown.");
            await page.Locator("[data-testid=mt-plans-tab][data-tab=utviklertester]").ClickAsync();
            await page.WaitForURLAsync(u => u.EndsWith("/technical-testing/plans?tab=utviklertester", StringComparison.Ordinal), new() { Timeout = 30000 });
            await page.GetByTestId("dtr-create").WaitForAsync(new() { Timeout = 300000 });
            evidence["1-tab-lede"] = await page.GetByTestId("mt-devreview-lede").InnerTextAsync();
            evidence["1-preview"] = await page.GetByTestId("dtr-preview-summary").InnerTextAsync();
            var modules = await page.GetByTestId("dtr-module").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.module)");
            evidence["1-modules"] = modules;
            foreach (var m in new[] { "Frontend", "SkoleService", "HendelseService", "RevisjonService" })
            {
                Check(modules.Contains(m), $"Module {m} is not offered.");
                if (modules.Contains(m)) await page.Locator($"[data-testid=dtr-module][data-module='{m}']").CheckAsync();
            }
            evidence["1-preview-count"] = await page.GetByTestId("dtr-preview-count").InnerTextAsync();
            await Shot("1-create");
            await page.GetByTestId("dtr-create-submit").ClickAsync();
            await page.GetByTestId("dtr-groups").WaitForAsync(new() { Timeout = 180000 });
            var reviewUrl = page.Url;
            var groups = await page.GetByTestId("dtr-group").CountAsync();
            evidence["2-groups"] = groups;
            Check(groups > 0 && await page.GetByTestId("dtr-detail").CountAsync() == 0, "The review does not start with compact groups.");
            evidence["2-summary"] = await page.GetByTestId("dtr-summary").InnerTextAsync();
            await Shot("2-review");

            // 2. The HendelseService end-to-end group: facts, unknowns and at most two questions; the source evidence only when asked for.
            await page.GetByTestId("dtr-filter-module").SelectOptionAsync("HendelseService");
            var e2e = page.Locator("[data-testid=dtr-group]").Filter(new() { HasText = "End to end" }).First;
            await e2e.GetByTestId("dtr-group-toggle").ClickAsync();
            await e2e.GetByTestId("dtr-detail").WaitForAsync(new() { Timeout = 60000 });
            var facts = await e2e.GetByTestId("dtr-facts").InnerTextAsync();
            var unknowns = await e2e.GetByTestId("dtr-unknowns").InnerTextAsync();
            var rules = await e2e.Locator("[data-testid=dtr-questions] > [data-testid=dtr-question]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.rule)");
            evidence["3-group"] = new { facts, unknowns, shownQuestions = rules, priority = await e2e.GetByTestId("dtr-group-priority").CountAsync() > 0 ? await e2e.GetByTestId("dtr-group-priority").InnerTextAsync() : null };
            Check(rules.Length is > 0 and <= 2, $"Shown questions: {rules.Length} (expected one or two).");
            Check(rules.Contains("DEV-015") || rules.Contains("DEV-008"), "The always-true assertion of TEST-E-01 is not among the first questions.");
            Check(facts.Contains("ende-til-ende", StringComparison.Ordinal), "The facts do not say the test is declared end-to-end.");
            Check(unknowns.Contains("kildebevis", StringComparison.Ordinal), "The unknowns do not say this is source evidence, not runs.");
            await e2e.GetByTestId("dtr-evidence").Locator("summary").ClickAsync();
            await e2e.GetByTestId("dtr-test").First.WaitForAsync(new() { Timeout = 60000 });
            evidence["3-source-ref"] = await e2e.GetByTestId("dtr-test-ref").First.InnerTextAsync();
            Check((await e2e.GetByTestId("dtr-test-ref").First.InnerTextAsync()).Contains("EndToEndTests.cs:", StringComparison.Ordinal), "The original test source reference is not shown.");
            await Shot("3-group");

            // 3. A possible gap with a rationale; a clarification with an owner.
            await e2e.Locator("[data-testid=dtr-status][data-status=PossibleGap]").CheckAsync();
            Check(await e2e.GetByTestId("dtr-save").IsDisabledAsync(), "A decision can be saved without a rationale.");
            await e2e.GetByTestId("dtr-rationale").FillAsync("GraphQL-lesingen etter inntaket er ikke verifisert; testen stopper ved HTTP 201.");
            await e2e.GetByTestId("dtr-save").ClickAsync();
            await Assertions.Expect(e2e).ToHaveAttributeAsync("data-status", "PossibleGap", new() { Timeout = 60000 });
            await e2e.GetByTestId("dtr-clarification-question").FillAsync("Finnes en test som leser hendelsen via GraphQL med autentisering?");
            await e2e.GetByTestId("dtr-clarification-owner").FillAsync("utvikler HendelseService");
            await e2e.GetByTestId("dtr-clarification-add").ClickAsync();
            await e2e.GetByTestId("dtr-clarification").WaitForAsync(new() { Timeout = 60000 });

            // 4. The finding becomes a draft case in the ordinary plan.
            await e2e.GetByTestId("dtr-followup-plan").SelectOptionAsync(ordinary.Id.ToString());
            await page.WaitForTimeoutAsync(1500);
            await e2e.GetByTestId("dtr-followup-title").FillAsync("Hendelse fra inntak er synlig i tidslinjen (GraphQL)");
            await e2e.GetByTestId("dtr-followup-create").ClickAsync();
            await e2e.GetByTestId("dtr-followup").WaitForAsync(new() { Timeout = 60000 });
            evidence["4-followup"] = await e2e.GetByTestId("dtr-followup").InnerTextAsync();
            await Shot("4-followup");

            // 5. Reload: decision, clarification and follow-up are kept.
            await page.GotoAsync(reviewUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("dtr-groups").WaitForAsync(new() { Timeout = 180000 });
            Check(await page.Locator("[data-testid=dtr-group][data-status=PossibleGap]").CountAsync() == 1, "The decision is not kept after a reload.");
            evidence["5-summary-after-reload"] = await page.GetByTestId("dtr-summary").InnerTextAsync();
            var kept = page.Locator("[data-testid=dtr-group][data-status=PossibleGap]").First;
            await kept.GetByTestId("dtr-group-toggle").ClickAsync();
            Check(await kept.GetByTestId("dtr-clarification").CountAsync() == 1 && await kept.GetByTestId("dtr-followup").CountAsync() == 1, "Clarification or follow-up lost after a reload.");
            Check(await kept.GetByTestId("dtr-history-item").CountAsync() >= 1, "The decision history is not shown.");

            // 6. The review is never an ordinary test plan; the draft case is in the ordinary plan, not approved.
            await page.GotoAsync($"{host.WebUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.Locator($"[data-testid=mt-plan][data-plan='{ordinary.Id}']").WaitForAsync(new() { Timeout = 180000 });
            var planNames = await page.GetByTestId("mt-plan").AllInnerTextsAsync();
            Check(!planNames.Any(n => n.Contains("Utviklertestgjennomgang", StringComparison.Ordinal)), "The review appears among the ordinary test plans.");
            var draft = await TestOverviewCaseSeeding.GetAsync<BirkNext.TestPlanning.TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{ordinary.Id}");
            var created = draft!.Cases.Where(c => c.Origin?.Review == BirkNext.TestPlanning.TestCaseOrigin.DeveloperTestReview).ToList();
            evidence["6-created-case"] = created.Select(c => new { c.EffectiveTitle, review = c.Review.ToString(), expected = c.EffectiveExpected });
            Check(created.Count == 1 && created[0].Review != BirkNext.TestPlanning.TestCaseReviewState.Accepted && string.IsNullOrEmpty(created[0].EffectiveExpected),
                "The follow-up is not exactly one unapproved draft without a generated expected result.");

            // 7. 390 px: no horizontal overflow.
            await page.GotoAsync(reviewUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("dtr-groups").WaitForAsync(new() { Timeout = 180000 });
            await page.SetViewportSizeAsync(390, 900); await page.WaitForTimeoutAsync(800);
            await page.Locator("[data-testid=dtr-group]").First.GetByTestId("dtr-group-toggle").ClickAsync();
            var overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            evidence["7-overflow-390"] = overflow;
            Check(overflow <= 1, $"The review scrolls horizontally by {overflow} px at 390.");
            await Shot("7-narrow");
            await page.SetViewportSizeAsync(1366, 768);

            evidence["problems"] = problems;
            failed = problems.Count > 0;
            problems.Should().BeEmpty();
        }
        finally
        {
            evidence["problems"] = problems;
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "developer-review.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "developer-review", failed);
        }
    }
}
