using System.Text.Json;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// B26 (2026-12-02, Testplaner restructure): the three creation workflows in the isolated host, one action → one form → one preview → one result.
/// Default page (project, counts, three actions, plans, no form) → «+ Ny testplan» (only its form; template; created) → switching never carries a
/// value → «Foreslå testplan» (a preset; the ids the create request sends equal the last preview's included ids, and the stored plan holds that
/// many scenarios) → Back closes a form, Avbryt replaces its address → «Lag E2E-testplan» (method counts; create or «nothing to create») → 390 px.
/// Evidence: testplaner-workflows.json and tp-*.png.
/// </summary>
public sealed partial class TestOverviewBrowserJourneys
{
    private static readonly string[] PlanForms = ["mt-new-plan-form", "mt-suggest-form", "mt-e2e-panel"];

    private async Task<string[]> OpenPlanFormsAsync()
    {
        var open = new List<string>();
        foreach (var f in PlanForms) if (await _s.Page.GetByTestId(f).CountAsync() > 0) open.Add(f);
        return [.. open];
    }

    private static JsonElement? Prop(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.EnumerateObject().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) is { Value.ValueKind: not JsonValueKind.Undefined } p ? p.Value : null;

    private async Task ShotAsync(string name) =>
        await _s.Page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, name), FullPage = true });

    [IsolatedBrowserFact]
    public async Task B26_Testplaner_three_creation_workflows_one_form_each_with_exact_preview_create_parity()
    {
        _name = "B26";
        var page = _s.Page;
        var plansUrl = $"{host.WebUrl}/manual-testing/plans";
        var evidence = new Dictionary<string, object?>();
        Directory.CreateDirectory(host.EvidenceDirectory);

        // The wire: the last suggestion preview's included ids, and the ids each create request sends.
        var lastPreview = new List<string>();
        var created = new List<List<string>>();
        page.Response += async (_, r) =>
        {
            if (!r.Url.Contains("/project/suggest-plan", StringComparison.Ordinal) || r.Status != 200) return;
            try
            {
                using var doc = JsonDocument.Parse(await r.TextAsync());
                if (Prop(doc.RootElement, "included") is { ValueKind: JsonValueKind.Array } inc)
                    lock (lastPreview) { lastPreview.Clear(); lastPreview.AddRange(inc.EnumerateArray().Select(i => Prop(i, "candidateId")?.GetString() ?? "")); }
            }
            catch (Exception) { /* a body read after navigation: the next preview replaces it */ }
        };
        page.Request += (_, r) =>
        {
            if (r.Method != "POST" || !r.Url.EndsWith("/project-drafts", StringComparison.Ordinal) || r.PostData is not { } body) return;
            using var doc = JsonDocument.Parse(body);
            lock (created) created.Add(Prop(doc.RootElement, "candidateIds") is { ValueKind: JsonValueKind.Array } ids ? [.. ids.EnumerateArray().Select(i => i.GetString() ?? "")] : []);
        };

        // 1. Default page.
        await page.GotoAsync(plansUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mt-plans").WaitForAsync(new() { Timeout = 180000 });
        (await OpenPlanFormsAsync()).Should().BeEmpty("no creation form by default");
        (await page.Locator("[data-testid=mt-create-action] button").CountAsync()).Should().Be(4, "Ny, Foreslå, E2E and Importer testplan (import moved here 2026-12-04)");
        var active = int.Parse(await page.GetByTestId("mt-plans-counts").GetAttributeAsync("data-active") ?? "-1");
        (await page.GetByTestId("mt-plan").CountAsync()).Should().Be(Math.Min(active, 8), "the active plans are listed under the counts (8, then «Vis flere»)");
        evidence["default"] = new { active, archived = await page.GetByTestId("mt-plans-counts").GetAttributeAsync("data-archived") };
        await ShotAsync("tp-1-default.png");

        // 2. Ny testplan: only its form; template; created; the form closes and the plan is listed.
        await page.GetByTestId("mt-new-plan").ClickAsync();
        await AddressAsync(u => u.EndsWith("/manual-testing/plans?create=new", StringComparison.Ordinal));
        await page.GetByTestId("mt-new-plan-form").WaitForAsync();
        (await OpenPlanFormsAsync()).Should().Equal("mt-new-plan-form");
        (await page.GetByTestId("sgp").CountAsync() + await page.GetByTestId("mt-e2e-method").CountAsync()).Should().Be(0, "no scenario source and no E2E choice in Ny testplan");
        await page.GetByTestId("mt-new-plan-name").FillAsync("B26 – fra mal");
        await ShotAsync("tp-2-ny-testplan.png");
        await page.GetByTestId("mt-new-plan-create").ClickAsync();
        await page.GetByTestId("mt-new-plan-done").WaitForAsync(new() { Timeout = 120000 });
        await AddressAsync(u => u.EndsWith("/manual-testing/plans", StringComparison.Ordinal));
        (await OpenPlanFormsAsync()).Should().BeEmpty("the done form closes");
        await Assertions.Expect(page.Locator("[data-testid=mt-plan] .msb-plan-name", new() { HasText = "B26 – fra mal" })).ToHaveCountAsync(1, new() { Timeout = 60000 });
        created.Should().ContainSingle().Which.Should().BeEmpty("a plan from a template takes no scenarios");

        // 3. Switching never carries a value: a typed name in Ny testplan is not in Foreslå testplan.
        await page.GetByTestId("mt-new-plan").ClickAsync();
        await page.GetByTestId("mt-new-plan-name").FillAsync("B26 – skal ikke følge med");
        await page.GetByTestId("mt-suggest-plan").ClickAsync();
        await page.GetByTestId("mt-suggest-form").WaitForAsync();
        (await OpenPlanFormsAsync()).Should().Equal("mt-suggest-form");
        (await page.GetByTestId("mt-new-plan-name").InputValueAsync()).Should().NotBe("B26 – skal ikke følge med");

        // 4. Foreslå testplan: one preset; the create request sends exactly the last preview's included ids; the stored plan holds that many.
        var preset = page.Locator("[data-testid=sgp-preset] [data-testid=sgp-preset-check]").First;
        await preset.WaitForAsync(new() { Timeout = 180000 });
        await preset.CheckAsync();
        await Assertions.Expect(page.GetByTestId("sgp-included-count")).Not.ToHaveTextAsync("0", new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("mt-new-plan-create")).ToBeEnabledAsync(new() { Timeout = 60000 });
        var shown = int.Parse((await page.GetByTestId("sgp-included-count").InnerTextAsync()).Trim());
        (await page.GetByTestId("sgp-limit").GetAttributeAsync("data-limit")).Should().Be("300", "the plan limit is said");
        (await page.GetByTestId("sgp-advanced").GetAttributeAsync("open")).Should().BeNull("«Ta også med» is folded");
        List<string> previewIds;
        lock (lastPreview) previewIds = [.. lastPreview];
        previewIds.Should().HaveCount(shown, "the shown count is the preview's included scenarios");
        await page.GetByTestId("mt-new-plan-name").FillAsync("B26 – forslag");
        await ShotAsync("tp-3-foresla.png");
        await page.GetByTestId("mt-new-plan-create").ClickAsync();
        var open = page.GetByTestId("mt-new-plan-open");
        await open.WaitForAsync(new() { Timeout = 120000 });
        created.Should().HaveCount(2);
        created[1].Should().Equal(previewIds, "create sends exactly the reviewed preview's scenario ids");
        var planId = System.Text.RegularExpressions.Regex.Match(await open.GetAttributeAsync("href") ?? "", @"draft=([0-9a-f-]{36})").Groups[1].Value;
        var plan = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{planId}");
        var stored = plan!.Cases.Count + (plan.PlannedScenarios?.Count ?? 0);
        stored.Should().Be(shown, "the stored plan holds exactly the previewed scenarios (cases plus scenario-only items)");
        evidence["suggested"] = new { shown, sent = created[1].Count, stored };

        // 5. Back closes a form; Avbryt replaces its address.
        await page.GetByTestId("mt-suggest-plan").ClickAsync();
        await AddressAsync(u => u.EndsWith("?create=suggested", StringComparison.Ordinal));
        await HistoryAsync(-1);
        await AddressAsync(u => u.EndsWith("/manual-testing/plans", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("mt-suggest-form")).ToHaveCountAsync(0, new() { Timeout = 30000 });
        await page.GetByTestId("mt-new-plan").ClickAsync();
        await page.GetByTestId("mt-new-plan-cancel").ClickAsync();
        await AddressAsync(u => u.EndsWith("/manual-testing/plans", StringComparison.Ordinal));
        (await OpenPlanFormsAsync()).Should().BeEmpty();

        // 6. Lag E2E-testplan: the method counts; the shown count is what is created (or nothing, said, when the choice takes none).
        await page.GetByTestId("mt-e2e-plan").ClickAsync();
        await page.GetByTestId("mt-e2e-panel").WaitForAsync();
        (await OpenPlanFormsAsync()).Should().Equal("mt-e2e-panel");
        await Assertions.Expect(page.Locator("[data-testid=mt-e2e-count][data-included]")).ToHaveCountAsync(3, new() { Timeout = 180000 });
        await page.Locator("[data-testid=mt-e2e-method][data-method=Both] input").CheckAsync();
        await Assertions.Expect(page.GetByTestId("mt-e2e-create")).Not.ToHaveTextAsync(new System.Text.RegularExpressions.Regex("Teller"), new() { Timeout = 120000 });
        var both = int.Parse(await page.Locator("[data-testid=mt-e2e-count][data-method=Both]").GetAttributeAsync("data-included") ?? "-1");
        (await page.GetByTestId("mt-e2e-scope").InputValueAsync()).Should().Be("", "the whole project by default");
        await ShotAsync("tp-4-e2e.png");
        if (both > 0)
        {
            lock (lastPreview) previewIds = [.. lastPreview];
            previewIds.Should().HaveCount(both);
            await page.GetByTestId("mt-e2e-create").ClickAsync();
            await page.GetByTestId("mt-e2e-result").WaitForAsync(new() { Timeout = 300000 });
            created[^1].Should().Equal(previewIds, "the E2E plan takes exactly the shown preview");
        }
        else
        {
            await Assertions.Expect(page.GetByTestId("mt-e2e-create")).ToBeDisabledAsync();
            (await page.GetByTestId("mt-e2e-none").InnerTextAsync()).Should().Contain("ingenting å opprette");
            await page.GetByTestId("mt-e2e-cancel").ClickAsync();
        }
        evidence["e2e"] = new { both, createdWith = both > 0 ? created[^1].Count : 0 };

        // 7. 390 px: default page and an open form, no horizontal page scroll.
        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync(plansUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("mt-plans").WaitForAsync(new() { Timeout = 180000 });
        var overflowDefault = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
        await ShotAsync("tp-5-narrow-default.png");
        await page.GetByTestId("mt-suggest-plan").ClickAsync();
        await page.GetByTestId("mt-suggest-form").WaitForAsync();
        await page.Locator("[data-testid=sgp-preset]").First.WaitForAsync(new() { Timeout = 180000 });
        var overflowForm = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
        await ShotAsync("tp-6-narrow-foresla.png");
        evidence["narrow"] = new { overflowDefault, overflowForm };
        await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "testplaner-workflows.json"), JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
        overflowDefault.Should().BeLessThanOrEqualTo(1);
        overflowForm.Should().BeLessThanOrEqualTo(1);
        Clean();
    }
}
