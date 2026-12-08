using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// OpenSpec pilot verification (2026-12-01, on 54ecdc4d and the verification fixes). Two journeys in the isolated host, each check a row
/// (PASS / FAIL / NOT VERIFIED) in its evidence file. Expected values come from the fixtures below, never from page code.
/// <list type="bullet">
/// <item><b>Orca</b> (root <c>openspec/</c>): A fresh OpenSpec import, D Finn og forstå without a chosen specification, E Testoversikt/Finn og forstå
/// counts, F a suggested plan by capability with the «Spesifikasjon → Scenariotype» structure, G prepare and execute a case, H requirement → scenario →
/// case, I the Azure DevOps suite name (preview-only for OpenSpec: noted, not sent), J the notice on the ten Spec Kit-parsed pages and a Spec Kit project
/// without it.</item>
/// <item><b>Narwhal</b> (<c>M/openspec/</c> below a wrapper with a top-level README): B an existing OpenSpec import with a plan and an executed case,
/// then C a new version that changes one scenario and adds a second root <c>openspec/</c>. Keys, plan cases, identities and history must hold.</item>
/// </list>
/// Both execute a case, so both need <c>BIRKNEXT_ISOLATED_MANUAL_EXECUTION=1</c>; otherwise SKIPPED (not verified).
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class OpenSpecPilotJourneys(IsolatedBrowserHost host)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Row(string Id, string Action, string Expected, string Actual, string Result);
    private readonly List<Row> _rows = [];

    private void Record(string id, string action, string expected, string actual, bool pass) => _rows.Add(new(id, action, expected, actual, pass ? "PASS" : "FAIL"));
    private void NotVerified(string id, string action, string why) => _rows.Add(new(id, action, "-", why, "NOT VERIFIED"));

    /// <summary>The ten pages that read documents with the Spec Kit parser and carry <c>OpenSpecFormatNotice</c> (G14).</summary>
    private static readonly string[] NoticePages =
    [
        "specification-explorer", "task-explorer", "plan-explorer", "task-alignment", "implementation-review",
        "artifact-traceability", "traceability", "test-coverage-review", "quality-review", "dashboard",
    ];

    // ── Fixtures ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static string Spec(string title, params (string Requirement, string Statement, (string Name, string When, string Then)[] Scenarios)[] requirements)
    {
        var sb = new StringBuilder($"# {title}\n\n## Requirements\n");
        foreach (var (requirement, statement, scenarios) in requirements)
        {
            sb.Append($"\n### Requirement: {requirement}\n{statement}\n");
            foreach (var (name, when, then) in scenarios) sb.Append($"\n#### Scenario: {name}\n- **WHEN** {when}\n- **THEN** {then}\n");
        }
        return sb.ToString();
    }

    private static byte[] Zip(string wrapper, IEnumerable<(string Path, string Text)> files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{wrapper}/{path}").Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        return buffer.ToArray();
    }

    private static IEnumerable<(string, string)> Source(string name) =>
    [
        ("README.md", $"# {name}\nDemo application (not OpenSpec source)."),
        ($"src/{name}.Api/{name}.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"),
        ($"src/{name}.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build();\napp.MapGet(\"/health\", () => \"ok\");\napp.Run();\n"),
    ];

    /// <summary>Orca: root openspec/ — 4 requirements (one without scenario), 4 scenarios, one active change with 1 of 3 tasks done.</summary>
    private static byte[] Orca() => Zip("Orca", [.. Source("Orca"),
        ("openspec/project.md", "# Orca project context"),
        ("openspec/config.yaml", "schema: spec-driven\n"),
        ("openspec/specs/auth/spec.md", Spec("Auth Specification",
            ("User Authentication", "The system SHALL issue a session token when a user submits valid credentials.",
                [("ORC-A1 valid credentials", "a user submits a valid username and password", "a session token is returned"),
                 ("ORC-A2 invalid credentials", "a user submits an invalid password", "an error message is shown")]),
            ("Session Timeout", "The system SHALL end a session after 30 minutes without activity.", []))),
        ("openspec/specs/billing/spec.md", Spec("Billing Specification",
            ("Invoice Export", "The system SHALL export an invoice as PDF.",
                [("ORC-B1 export one invoice", "the user exports an invoice", "a PDF file is downloaded")]),
            ("Anonymous Access", "The billing portal SHALL send anonymous visitors to the sign-in page.",
                [("ORC-B2 anonymous visitor", "an anonymous visitor opens the invoice page", "the visitor is sent to the sign-in page")]))),
        ("openspec/changes/add-2fa/proposal.md", "# Change: Add two-factor authentication"),
        ("openspec/changes/add-2fa/tasks.md", "## Tasks\n- [x] Design the challenge\n- [ ] Build the challenge\n- [ ] Test the challenge\n"),
        ("openspec/changes/add-2fa/specs/auth/spec.md",
            "## ADDED Requirements\n\n### Requirement: Two-Factor Authentication\nThe system SHALL require a one-time code.\n\n#### Scenario: OTP required\n- **WHEN** a user submits valid credentials\n- **THEN** an OTP challenge is shown\n"),
    ]);

    /// <summary>Narwhal: OpenSpec in module M (M/openspec/). V2 changes NAR-O2's expected result and adds a second root openspec/ (capability extra).</summary>
    private static byte[] Narwhal(int version) => Zip("Narwhal", [.. Source("Narwhal"),
        ("M/openspec/project.md", "# Module M context"),
        ("M/openspec/specs/orders/spec.md", Spec("Orders Specification",
            ("Place Order", "The system SHALL store a valid order.",
                [("NAR-O1 place a valid order", "the customer places an order with one item", "the order is stored"),
                 ("NAR-O2 reject an empty order", "the customer places an order without items",
                    version == 1 ? "the order is rejected" : "the order is rejected with the message «Handlekurven er tom»")]),
            ("Cancel Order", "The system SHALL let the customer cancel an open order.",
                [("NAR-O3 cancel an open order", "the customer cancels an open order", "the order is cancelled")]))),
        .. version == 1 ? Array.Empty<(string, string)>() : new[]
        {
            ("openspec/project.md", "# Narwhal project context"),
            ("openspec/specs/extra/spec.md", Spec("Extra Specification",
                ("Audit Log", "The system SHALL record every cancelled order.",
                    [("NAR-X1 audit a cancellation", "an order is cancelled", "an audit entry is written")]))),
        },
    ]);

    // ── Journey 1: Orca ───────────────────────────────────────────────────────────────────────────────────────────────────

    [IsolatedBrowserExecutionFact]
    public async Task OPENSPEC_PILOT_fresh_import_discover_counts_capability_plan_execution_navigation_and_notices()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        const string Name = "Orca";
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportEnvironmentAnchorAsync();
            var archive = Orca();

            // ── A: fresh import — the import page detects OpenSpec; one import, no switch in System Settings first (2026-12-01) ──────────
            string? importText = null, recordedText = null;
            (string? Kind, string? Proposed, string Detected, int Required) card = default;
            await s.ImportArchiveAsync(Name, archive, withSource: true,
                beforeImport: async () =>
                {
                    var f = page.GetByTestId("pi-format");
                    await page.GetByTestId("pi-format-detected").WaitForAsync(new() { Timeout = 60000 });
                    card = (await f.GetAttributeAsync("data-kind"), await f.GetAttributeAsync("data-proposed"), await page.GetByTestId("pi-format-detected").InnerTextAsync(),
                        await page.GetByTestId("pi-format-required").CountAsync());
                },
                onResult: async r =>
                {
                    importText = await page.Locator("[data-testid=pi-openspec-read], [data-testid=pi-openspec-problem]").First.InnerTextAsync(new() { Timeout = 30000 });
                    recordedText = await page.GetByTestId("pi-format-recorded").CountAsync() > 0 ? await page.GetByTestId("pi-format-recorded").InnerTextAsync() : null;
                });
            Record("A-01", "Import page detects OpenSpec with its basis; no choice needed for a new application", "OpenSpec / OpenSpec, «openspec (2 capabilities)», no wait",
                $"{card.Kind} / {card.Proposed}, «{card.Detected}», wait {card.Required}",
                card is { Kind: "OpenSpec", Proposed: "OpenSpec", Required: 0 } && card.Detected.Contains("2 capabilities", StringComparison.Ordinal));
            Record("A-02", "The format is stored as the application's format on commit", "«OpenSpec is stored»", recordedText ?? "(not recorded)", recordedText?.Contains("OpenSpec", StringComparison.Ordinal) == true);
            Record("A-03", "The import says how the specification was read (I1)", "«4 requirements read from openspec/specs»", importText ?? "(no OpenSpec outcome)",
                importText?.Contains("4 requirements", StringComparison.Ordinal) == true);
            var settings = await SettingsFormatAsync(page, Name);
            Record("A-04", "System Settings → Specification format shows the stored format and its history (English)", "Active format: OpenSpec; history «Prosjektimport»",
                settings, settings.Contains("Active format: OpenSpec", StringComparison.Ordinal) && settings.Contains("Prosjektimport", StringComparison.Ordinal));
            var key = await ProjectKeyAsync(page);

            // ── E: Testoversikt — OpenSpec panel and the dashboard's scenario count ──────────────────────────────────────────────────
            await s.OpenOverviewAsync();
            var panel = page.GetByTestId("osp");
            await panel.WaitForAsync(new() { Timeout = 240000 });
            var (req, sc, prop) = (await TextAsync(page, "osp-requirements"), await TextAsync(page, "osp-scenarios"), await TextAsync(page, "osp-proposals"));
            Record("E-01", "OpenSpec panel: current requirements, scenarios, proposals", "4 / 4 / 1", $"{req} / {sc} / {prop}", (req, sc, prop) == ("4", "4", "1"));
            await page.GetByTestId("osp-changes").Locator("summary").ClickAsync();
            var tasks = await page.GetByTestId("osp-change-tasks").CountAsync() > 0 ? await page.GetByTestId("osp-change-tasks").First.InnerTextAsync() : "(no task progress shown)";
            Record("E-02", "A change's tasks.md progress is shown as stated progress (N2)", "1 of 3", tasks, Regex.IsMatch(tasks, @"\b1\b.*\b3\b"));
            var modules = (await s.OptionsAsync("ssp-module")).Select(o => o.Text).ToList();
            Record("E-03", "No module named after OpenSpec folders (G1/G7/G8): the root is the project level", "no «openspec», «auth», «billing», «add-2fa» module",
                modules.Count == 0 ? "(no module picker)" : string.Join(", ", modules),
                !modules.Any(m => Regex.IsMatch(m, @"^(openspec|specs|auth|billing|add-2fa|changes)\b", RegexOptions.IgnoreCase)));
            var kpiScenarios = await s.KpiAsync("metric.scenarios");

            // ── D: Finn og forstå without a chosen specification ─────────────────────────────────────────────────────────────────
            await OpenDiscoverAsync(page);
            var visible = await page.GetByTestId("mtd-visible").InnerTextAsync();
            var population = Regex.Match(visible, @"av\s+([\d\s ]+)\s+forslag") is { Success: true } m ? int.Parse(Regex.Replace(m.Groups[1].Value, @"\s", "")) : -1;
            Record("E-04", "Testoversikt's scenario count equals Finn og forstå's population for the same scope", $"{kpiScenarios?.ToString() ?? "(no KPI)"}",
                $"{population} («{visible.Trim()}»)", kpiScenarios is { } k && k == population);
            var tokens = await TokensShownAsync(page);
            Record("D-01", "Finn og forstå (nothing chosen) shows every current OpenSpec scenario, no proposal (OTP)", "ORC-A1, ORC-A2, ORC-B1, ORC-B2; no OTP",
                string.Join(", ", tokens.Order()) + (await page.Locator("[data-testid=mtd-scenario]", new() { HasTextString = "OTP" }).CountAsync() > 0 ? "; OTP SHOWN" : ""),
                tokens.SetEquals(["ORC-A1", "ORC-A2", "ORC-B1", "ORC-B2"]) && await page.Locator("[data-testid=mtd-scenario]", new() { HasTextString = "OTP" }).CountAsync() == 0);
            var grouping = await page.GetByTestId("mtd-list-group").CountAsync() > 0 ? await page.GetByTestId("mtd-list-group").InputValueAsync() : "(no grouping control)";
            var groups = await page.Locator("[data-testid=mtd-sgroup][data-depth='0'] > * [data-testid=mtd-sgroup-label], [data-testid=mtd-sgroup][data-depth='0'] [data-testid=mtd-sgroup-label]")
                .EvaluateAllAsync<string[]>("els => [...new Set(els.filter(e => e.closest('[data-testid=mtd-sgroup]')?.dataset.depth === '0').map(e => e.textContent.trim()))]");
            Record("D-02", "Default grouping is by specification (capability) when no scenario has a story (G3)", "Specification; one group per capability (auth, billing)",
                $"{grouping}; groups: {string.Join(" | ", groups)}",
                grouping == "Specification" && groups.Length == 2 && groups.Any(g => g.Contains("auth", StringComparison.OrdinalIgnoreCase)) && groups.Any(g => g.Contains("billing", StringComparison.OrdinalIgnoreCase)));

            // ── H (part 1): requirement → scenarios, readable keys ──────────────────────────────────────────────────────────────
            const string AuthKey = "os:auth/user-authentication";
            await page.GetByTestId("mtd-req-toggle").ClickAsync();
            var reqButton = page.Locator($"[data-testid=mtd-requirement][data-requirement='{AuthKey}'] button");
            var reqText = await reqButton.CountAsync() > 0 ? (await reqButton.First.InnerTextAsync()).Trim() : "(requirement not listed)";
            var allReqTexts = await page.Locator("[data-testid=mtd-requirement] button").AllInnerTextsAsync();
            Record("H-01", "Requirement list shows readable keys, no «os:» (G5)", "«auth › user-authentication»; no row starts with os:", $"{reqText}; {allReqTexts.Count(t => t.TrimStart().StartsWith("os:", StringComparison.Ordinal))} raw",
                reqText == "auth › user-authentication" && allReqTexts.All(t => !t.TrimStart().StartsWith("os:", StringComparison.Ordinal)));
            if (await reqButton.CountAsync() > 0)
            {
                await reqButton.First.ClickAsync();
                var filtered = await PollAsync(async () => await TokensShownAsync(page), t => t.SetEquals(["ORC-A1", "ORC-A2"]));
                Record("H-02", "Requirement → its scenarios", "ORC-A1, ORC-A2", string.Join(", ", filtered.Order()), filtered.SetEquals(["ORC-A1", "ORC-A2"]));
            }
            else NotVerified("H-02", "Requirement → its scenarios", "the requirement row was not listed (H-01)");
            await ExpandGroupsAsync(page);
            await page.Locator("[data-testid=mtd-scenario]:visible", new() { HasTextString = "ORC-A1" }).First.ClickAsync();
            // The chip is read from the rendered detail (attached, visible or not): the pane's folded block is a layout matter, not the label rule.
        var chip = page.Locator("[data-testid=mtd-detail-requirements] [data-testid=mtd-req-chip]").First;
        await chip.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        var (chipText, chipTitle) = ((await chip.TextContentAsync() ?? "").Trim(), await chip.GetAttributeAsync("title"));
            Record("H-03", "Scenario detail: the requirement chip is readable and keeps the raw key for traceability (tooltip)", $"«auth › user-authentication», title {AuthKey}",
                $"«{chipText}», title {chipTitle}", chipText.StartsWith("auth › user-authentication", StringComparison.Ordinal) && chipTitle == AuthKey);

            // ── F: suggested plan by capability with the «Spesifikasjon → Scenariotype» structure ───────────────────────────────────
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plans?create=suggested", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            var caps = page.GetByTestId("sgp-capabilities");
            try { await caps.WaitForAsync(new() { Timeout = 180000 }); } catch (TimeoutException) { }
            var presetIds = await page.Locator("[data-testid=sgp-capabilities] [data-testid=sgp-preset]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.preset)");
            Record("F-01", "Suggested plan offers one preset per capability under «OpenSpec-capabilities» (G6)", "2 presets (auth, billing)", string.Join(", ", presetIds),
                presetIds.Length == 2 && presetIds.Any(p => p.Contains("auth", StringComparison.OrdinalIgnoreCase)) && presetIds.Any(p => p.Contains("billing", StringComparison.OrdinalIgnoreCase)));
            var authPreset = presetIds.FirstOrDefault(p => p.Contains("auth", StringComparison.OrdinalIgnoreCase));
            Guid? capabilityPlan = null;
            if (authPreset is not null)
            {
                await page.Locator($"[data-testid=sgp-preset][data-preset='{authPreset}'] [data-testid=sgp-preset-check]").CheckAsync();
                // Observation (2026-12-01): in an API-only source the auth scenarios are proposed «Teknisk» (PD-3: no UI page), and the suggestion leaves
                // technical scenarios out by default. Recorded, then included explicitly.
                await PollAsync(() => page.GetByTestId("sgp-excluded-reason").CountAsync(), n => n > 0, 30000);
                var reasons = await page.GetByTestId("sgp-excluded-reason").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.reason + ': ' + (e.textContent || '').trim())");
                _rows.Add(new("F-00", "Capability preset with default options: what is held out and why (observation)", "-", string.Join(" | ", reasons), "OBSERVATION"));
                // 2026-12-02 (Testplaner restructure): the «ta også med» choices are folded under «Flere valg» — opened as a person would.
                if (await page.GetByTestId("sgp-opt-technical").CountAsync() > 0 && !await page.GetByTestId("sgp-opt-technical").IsVisibleAsync())
                    await page.GetByTestId("sgp-advanced").Locator("summary").ClickAsync();
                if (await page.GetByTestId("sgp-opt-technical").CountAsync() > 0 && !await page.GetByTestId("sgp-opt-technical").IsCheckedAsync())
                    await page.GetByTestId("sgp-opt-technical").CheckAsync();
                await Assertions.Expect(page.GetByTestId("sgp-included-count")).Not.ToHaveTextAsync(new Regex(@"^\s*0\s*$"), new() { Timeout = 60000 });
                await page.GetByTestId("mt-new-plan-structure").SelectOptionAsync(PlanStructureTemplates.SpecificationType);
                await page.GetByTestId("mt-new-plan-name").FillAsync("Orca – auth");
                await page.GetByTestId("mt-new-plan-create").ClickAsync();
                var open = page.GetByTestId("mt-new-plan-open");
                await open.WaitForAsync(new() { Timeout = 120000 });
                capabilityPlan = Guid.Parse(Regex.Match(await open.GetAttributeAsync("href") ?? "", @"draft=([0-9a-f-]{36})").Groups[1].Value);
                var plan = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{capabilityPlan}");
                var planTokens = plan!.Cases.SelectMany(c => Tokens(c.Generated.Title)).ToHashSet();
                var suiteNames = plan.Suites.Select(x => x.Name).ToList();
                Record("F-02", "The capability plan holds the auth scenarios only, in suites by specification (capability)", "ORC-A1, ORC-A2; a suite for auth's spec.md",
                    $"{string.Join(", ", planTokens.Order())}; suites: {string.Join(" | ", suiteNames)}",
                    planTokens.SetEquals(["ORC-A1", "ORC-A2"]) && suiteNames.Any(n => n.Contains("specs/auth/spec.md", StringComparison.OrdinalIgnoreCase) || n.Contains("auth", StringComparison.OrdinalIgnoreCase))
                    && !suiteNames.Any(n => n.Contains("billing", StringComparison.OrdinalIgnoreCase)));
                var specSuite = suiteNames.FirstOrDefault(n => n.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
                // I: the Azure DevOps suite name this suite would get (OpenSpec transfer is preview-only: nothing is sent).
                if (specSuite is not null)
                    Record("I-01", "Azure DevOps suite name for the capability suite (G10; transfer itself is preview-only for OpenSpec)", "readable «<owner> · auth», no file path",
                        $"«{PlanStructure.SuiteDisplayName(specSuite)}» from «{specSuite}»", PlanStructure.SuiteDisplayName(specSuite).EndsWith("· auth", StringComparison.Ordinal));
                else NotVerified("I-01", "Azure DevOps suite name for the capability suite", "the plan has no suite named after a specification file");
            }
            else { NotVerified("F-02", "Capability plan", "no auth preset (F-01)"); NotVerified("I-01", "Azure DevOps suite name", "no capability plan (F-01)"); }

            // ── G: prepare and execute a case ───────────────────────────────────────────────────────────────────────────────────
            var seeded = await SeedPlanAsync(page, key, ["ORC-A1", "ORC-A2", "ORC-B1", "ORC-B2"], "Orca – manuell plan");
            var bound = await s.BindEnvironmentAsync(Name);
            Record("G-01", "Bind the active environment explicitly to the OpenSpec version", "bound", bound ? "bound" : "not bound", bound);
            if (bound)
            {
                var run = await ExecuteAsync(page, seeded.Id, seeded.Cases["ORC-A1"]);
                var r = await RunAsync(page, key, run);
                Record("G-02", "Prepare and execute ORC-A1: every step Passed, completed", "Completed/Passed, steps from WHEN/THEN",
                    $"{r.State}/{r.Outcome}, {r.Steps.Count} steps", r.State == ManualRunState.Completed && r.Outcome == ManualRunOutcome.Passed && r.Steps.Count > 0);
            }
            else NotVerified("G-02", "Execute ORC-A1", "the environment could not be bound (G-01)");

            // ── H (part 2): scenario → case ──────────────────────────────────────────────────────────────────────────────────
            await OpenDiscoverAsync(page);
            var row = page.Locator("[data-testid=mtd-scenario]", new() { HasTextString = "ORC-A1" }).First;
            var planLink = row.Locator("[data-testid=mtd-scenario-plan]");
            var href = await planLink.CountAsync() > 0 ? await planLink.First.GetAttributeAsync("href") : null;
            Record("H-04", "Scenario → its prepared case (the scenario row links the plan and the case)", $"draft={seeded.Id}&case=…", href ?? "(no plan link)",
                href is not null && href.Contains($"case={Uri.EscapeDataString(seeded.Cases["ORC-A1"])}", StringComparison.Ordinal) && href.Contains("draft=", StringComparison.Ordinal));
            if (href is not null)
            {
                await page.GotoAsync($"{host.WebUrl}/{href.TrimStart('/')}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
                await page.GetByTestId("mtp-planbar").WaitForAsync(new() { Timeout = 120000 });
                Record("H-05", "Following the link opens Planlegg og klargjør on that plan", "plan bar shown", "plan bar shown", true);
            }

            // ── J: notices on the ten Spec Kit-parsed pages; Spec Kit project without them ─────────────────────────────────────
            foreach (var route in NoticePages)
            {
                var (shown, statusCalls) = await NoticeAsync(page, route);
                Record($"J-OS-{route}", $"/{route} with the OpenSpec project: one notice, at most one OpenSpec status request", "1 notice, ≤1 request",
                    $"{shown} notice(s), {statusCalls} request(s)", shown == 1 && statusCalls <= 1);
            }
            await s.UseAsync("Pyxis");
            foreach (var route in NoticePages)
            {
                var (shown, statusCalls) = await NoticeAsync(page, route);
                Record($"J-SK-{route}", $"/{route} with a Spec Kit project: no notice (Spec Kit unchanged)", "0 notices", $"{shown} notice(s), {statusCalls} request(s)", shown == 0);
            }
            await OpenDiscoverAsync(page);
            var leaked = (await TokensShownAsync(page)).Where(t => t.StartsWith("ORC-", StringComparison.Ordinal)).ToList();
            Record("J-02", "No cross-application leakage: the Spec Kit project's Finn og forstå shows no OpenSpec scenario", "0 ORC scenarios", $"{leaked.Count}", leaked.Count == 0);

            await FinishAsync(s, "openspec-pilot-orca");
            failed = false;
        }
        finally
        {
            await WriteAsync("openspec-pilot-orca");
            await host.FinishContextAsync(context, "openspec-pilot-orca", failed);
        }
    }

    // ── Journey 2: Narwhal ────────────────────────────────────────────────────────────────────────────────────────────────

    [IsolatedBrowserExecutionFact]
    public async Task OPENSPEC_PILOT_existing_import_with_plan_and_history_then_new_version_with_a_second_root()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        const string Name = "Narwhal";
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportEnvironmentAnchorAsync();
            var v1 = Narwhal(1);

            // ── B: an existing OpenSpec import (M/openspec/) with a plan and an executed case ───────────────────────────────────
            await s.ImportArchiveAsync(Name, v1, withSource: true); // detected OpenSpec: one import (2026-12-01)
            var key1 = await ProjectKeyAsync(page);
            var keysV1 = await RequirementKeysAsync(page, key1);
            Record("B-01", "Module OpenSpec root M/openspec/ is scoped by its own path", "os:m.openspec~orders/place-order, os:m.openspec~orders/cancel-order",
                string.Join(", ", keysV1), keysV1.SetEquals(["os:m.openspec~orders/place-order", "os:m.openspec~orders/cancel-order"]));
            var plan = await SeedPlanAsync(page, key1, ["NAR-O1", "NAR-O2", "NAR-O3"], "Narwhal – manuell plan");
            var identitiesV1 = await IdentitiesAsync(page, key1);
            var bound = await s.BindEnvironmentAsync(Name);
            Record("B-02", "Bind the environment to the OpenSpec version", "bound", bound ? "bound" : "not bound", bound);
            Guid? run = bound ? await ExecuteAsync(page, plan.Id, plan.Cases["NAR-O1"]) : null;
            var before = run is { } id ? Fingerprint(await RunAsync(page, key1, id)) : null;
            var runsBefore = (await RunsAsync(page, key1)).Count;
            var draftBefore = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{plan.Id}");

            // ── C: new version — NAR-O2 changed, second root openspec/ added ─────────────────────────────────────────────────
            // FMT: the import never reads a version in a guessed format (through the import API the page uses; nothing is committed here).
            var staged = await StageAsync(page, Name, Narwhal(2));
            var apps = await ApiAsync(page, "GET", $"api/project-import/{staged}/application", null);
            var appKey = JsonDocument.Parse(apps.Body).RootElement.GetProperty("applications").EnumerateArray()
                .First(a => a.GetProperty("name").GetString() == Name).GetProperty("key").GetString();
            await ApiAsync(page, "POST", $"api/project-import/{staged}/application", new { mode = "NewVersion", applicationKey = appKey, useAsCurrent = true });
            var flip = await ApiAsync(page, "POST", $"api/project-import/{staged}/specification-format", new { format = "SpecKit" });
            var flipBody = JsonDocument.Parse(flip.Body).RootElement;
            var refused = await ApiAsync(page, "POST", $"api/project-import/{staged}/commit", null);
            Record("FMT-01", "A new version read as Spec Kit while the application is stored as OpenSpec waits for a confirmation; the commit is refused",
                "choice required (new identities named); commit 409 SPECIFICATION_FORMAT_CHOICE_REQUIRED",
                $"required {flipBody.GetProperty("choiceRequired").GetBoolean()}; commit {refused.Status} {Code(refused.Body)}",
                flipBody.GetProperty("choiceRequired").GetBoolean() && flipBody.GetProperty("reason").GetString()!.Contains("nye identiteter", StringComparison.Ordinal)
                && refused.Status == 409 && Code(refused.Body) == "SPECIFICATION_FORMAT_CHOICE_REQUIRED");
            var both = await StageAsync(page, "Beluga", Zip("Beluga", [.. Source("Beluga"), ("specs/001-login/spec.md", "# Feature\n\n- **FR-001**: The system MUST log in."),
                ("openspec/specs/auth/spec.md", Spec("Auth", ("Login", "The system SHALL log in.", [("BEL-1 log in", "the user logs in", "the start page is shown")])))]));
            var bothOptions = JsonDocument.Parse((await ApiAsync(page, "GET", $"api/project-import/{both}/specification-format", null)).Body).RootElement;
            var bothCommit = await ApiAsync(page, "POST", $"api/project-import/{both}/commit", null);
            Record("FMT-02", "An archive with both formats is read per module (each module in its own format; nothing dropped, nothing guessed)", "Both → Mixed, no choice, commit 200",
                $"{bothOptions.GetProperty("detection").GetProperty("kind").GetString()} → {bothOptions.GetProperty("proposed").GetString()}, required {bothOptions.GetProperty("choiceRequired").GetBoolean()}, commit {bothCommit.Status}",
                bothOptions.GetProperty("detection").GetProperty("kind").GetString() == "Both" && bothOptions.GetProperty("proposed").GetString() == "Mixed"
                && !bothOptions.GetProperty("choiceRequired").GetBoolean() && bothCommit.Status == 200);

            await s.ImportArchiveAsync(Name, Narwhal(2), asNewVersion: true, withSource: true);
            var key2 = await ProjectKeyAsync(page);
            var keysV2 = await RequirementKeysAsync(page, key2);
            Record("C-01", "Adding a second OpenSpec root keeps the first root's keys (G16)", string.Join(", ", keysV1.Order()),
                string.Join(", ", keysV2.Where(k => k.Contains("orders", StringComparison.Ordinal)).Order()), keysV1.IsSubsetOf(keysV2));
            Record("C-02", "The new root openspec/ is the project level (unscoped)", "os:extra/audit-log", string.Join(", ", keysV2.Except(keysV1)),
                keysV2.Except(keysV1).SequenceEqual(["os:extra/audit-log"]));
            var identitiesV2 = await IdentitiesAsync(page, key2);
            var lost = identitiesV1.Where(e => !identitiesV2.TryGetValue(e.Key, out var now) || now != e.Value).Select(e => e.Key).ToList();
            Record("C-03", "Every scenario keeps its source identity across the new version (plans, method choices and drills key by it)", "0 changed",
                $"{lost.Count} changed {string.Join(", ", lost)}", lost.Count == 0 && identitiesV1.Count == 3);

            var workspace = await TestOverviewCaseSeeding.GetAsync<JsonElement>(host, page, $"api/test-plan-suggestions/project?projectKey={Uri.EscapeDataString(key2)}");
            var status = workspace.TryGetProperty("planStatus", out var ps) && ps.ValueKind == JsonValueKind.Object && ps.TryGetProperty(plan.Id.ToString(), out var st) ? st : (JsonElement?)null;
            int N(string p) => status is { } x && x.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : -1;
            Record("C-04", "The plan made on V1 sees V2 explicitly: one changed case, none removed, the new scenario offered (nothing reassigned silently)",
                "changed 1, removed 0, new 0 (new scenarios count only from the plan's own specification files)", status is null ? "(no status for the plan)" : $"{status.Value.GetProperty("state").GetString()}: changed {N("changed")}, removed {N("removed")}, new {N("newScenarios")} — {status.Value.GetProperty("message").GetString()}",
                N("changed") == 1 && N("removed") == 0 && N("newScenarios") == 0);
            var draftAfter = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{plan.Id}");
            Record("C-05", "Importing never rewrites the plan: same revision, same cases", $"revision {draftBefore!.Revision}, {draftBefore.Cases.Count} cases",
                $"revision {draftAfter!.Revision}, {draftAfter.Cases.Count} cases", draftAfter.Revision == draftBefore.Revision
                && draftAfter.Cases.Select(c => c.Source.ScenarioId).SequenceEqual(draftBefore.Cases.Select(c => c.Source.ScenarioId)));
            if (run is { } executed)
            {
                var after = Fingerprint(await RunAsync(page, key1, executed));
                Record("C-06", "The executed run is kept exactly as recorded", "unchanged", after == before ? "unchanged" : "CHANGED", after == before);
                var runsV2 = await RunsAsync(page, key2);
                Record("C-07", "The old execution is not counted as a result of the new version", "0 runs of the new version", $"{runsV2.Count(r => r.Id == executed)}",
                    runsV2.All(r => r.Id != executed));
                Record("C-08", "Run history of V1 unchanged", $"{runsBefore}", $"{(await RunsAsync(page, key1)).Count}", (await RunsAsync(page, key1)).Count == runsBefore);
            }
            else NotVerified("C-06", "Executed run kept", "no run (B-02)");
            await OpenDiscoverAsync(page);
            var foreign = (await TokensShownAsync(page)).Where(t => !t.StartsWith("NAR-", StringComparison.Ordinal)).ToList();
            Record("C-09", "No cross-application leakage in Finn og forstå", "only NAR scenarios", foreign.Count == 0 ? "only NAR" : string.Join(", ", foreign), foreign.Count == 0);
            NotVerified("C-10", "Method choices (Manuell/Teknisk/Begge) follow the new version", "not set in this journey; they follow the source identity checked in C-03");

            await FinishAsync(s, "openspec-pilot-narwhal");
            failed = false;
        }
        finally
        {
            await WriteAsync("openspec-pilot-narwhal");
            await host.FinishContextAsync(context, "openspec-pilot-narwhal", failed);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    private async Task FinishAsync(TestOverviewBrowserSession s, string name)
    {
        Record("H-HOST", "Only the isolated host was reached; no server error", "0 violations, 0 5xx",
            $"{host.Violations.Count} violations, {s.FailedRequests.Count} 5xx {string.Join(" | ", s.FailedRequests.Take(3))}", host.Violations.Count == 0 && s.FailedRequests.Count == 0);
        List<string> console; lock (s.ConsoleErrors) console = [.. s.ConsoleErrors];
        Record("H-CONSOLE", "No browser console errors", "0", $"{console.Count}: {string.Join(" | ", console.Take(3))}", console.Count == 0);
        await WriteAsync(name);
        _rows.Where(r => r.Result == "FAIL").Select(r => $"{r.Id} {r.Action}: expected {r.Expected}; actual {r.Actual}").Should().BeEmpty();
    }

    private async Task WriteAsync(string name)
    {
        Directory.CreateDirectory(host.EvidenceDirectory);
        await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, $"{name}.json"), JsonSerializer.Serialize(_rows, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static async Task<string> TextAsync(IPage page, string testId) =>
        await page.GetByTestId(testId).CountAsync() > 0 ? (await page.GetByTestId(testId).First.InnerTextAsync()).Trim() : "(missing)";

    /// <summary>System Settings → Specification format for one application: the active-format pill and the history rows, as text.</summary>
    private async Task<string> SettingsFormatAsync(IPage page, string application)
    {
        await page.GotoAsync($"{host.WebUrl}/admin/system-settings?section=specification-format", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        var select = page.GetByTestId("sfx-application");
        await select.WaitForAsync(new() { Timeout = 120000 });
        var option = select.Locator("option", new() { HasTextString = application });
        try { await option.First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 }); } catch (TimeoutException) { return "application not listed"; }
        await select.SelectOptionAsync((await option.First.GetAttributeAsync("value"))!);
        var active = (await page.GetByTestId("sfx-active").InnerTextAsync()).Trim();
        var history = await page.GetByTestId("sfx-history-item").AllTextContentsAsync();
        return $"{active}; history: {string.Join(" | ", history.Select(h => h.Trim()))}";
    }

    private Dictionary<string, string> Unsafe => new()
    {
        ["Origin"] = host.WebUrl, [BirkNext.Api.Services.LocalSecurity.LocalSessionService.ClientHeader] = "isolated-browser-fixture",
    };

    /// <summary>Stages an archive through the import API (preview only; nothing is committed). Returns the staging id.</summary>
    private async Task<string> StageAsync(IPage page, string name, byte[] archive)
    {
        var preview = await page.Context.APIRequest.PostAsync($"{host.ApiUrl}/api/project-import/preview", new()
        {
            Headers = Unsafe, Multipart = page.Context.APIRequest.CreateFormData().Set("file", new FilePayload { Name = $"{name}.zip", MimeType = "application/zip", Buffer = archive }),
            Timeout = 120000,
        });
        preview.Ok.Should().BeTrue($"preview answered {preview.Status}: {await preview.TextAsync()}");
        return JsonDocument.Parse(await preview.TextAsync()).RootElement.GetProperty("stagingId").GetString()!;
    }

    /// <summary>A raw API call with the browser context's session (status and body, never thrown).</summary>
    private async Task<(int Status, string Body)> ApiAsync(IPage page, string method, string path, object? body)
    {
        var headers = new Dictionary<string, string>(Unsafe) { ["Content-Type"] = "application/json" };
        var options = new APIRequestContextOptions { Method = method, Headers = headers, Timeout = 120000 };
        if (body is not null) options.DataString = JsonSerializer.Serialize(body, Json);
        var response = await page.Context.APIRequest.FetchAsync($"{host.ApiUrl}/{path}", options);
        return (response.Status, await response.TextAsync());
    }

    private static string Code(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.TryGetProperty("code", out var c) ? c.GetString() ?? "" : ""; } catch (JsonException) { return ""; }
    }

    /// <summary>The project key the pages use for the current import (Testoversikt asks its overview with it).</summary>
    private async Task<string> ProjectKeyAsync(IPage page)
    {
        var request = await page.RunAndWaitForRequestAsync(
            () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
            r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
        return Uri.UnescapeDataString(KeyRe().Match(request.Url).Groups[1].Value);
    }

    /// <summary>The OpenSpec requirement keys the current discovery's specification scenarios name.</summary>
    private async Task<HashSet<string>> RequirementKeysAsync(IPage page, string key)
    {
        await OpenDiscoverAsync(page);
        var discovery = await PollAsync(() => TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}"),
            d => d is not null && d.Candidates.Any(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification), 120000);
        return discovery!.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification)
            .SelectMany(c => c.RequirementIds).Where(r => r.StartsWith("os:", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
    }

    private async Task OpenDiscoverAsync(IPage page)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
        // «Alle scenarioer»: the default queue «Anbefalt å forberede» is empty once every scenario has a test case.
        var allQueue = page.Locator("[data-testid=mtd-queue][data-queue=All]");
        if (await allQueue.CountAsync() > 0) await allQueue.First.ClickAsync();
        // Grouped lists (OpenSpec: by capability) start collapsed: «Vis alle grupper» shows every row.
        await page.GetByTestId("mtd-scenario").Or(page.GetByTestId("mtd-groups-expand")).First.WaitForAsync(new() { Timeout = 120000 });
        if (await page.GetByTestId("mtd-groups-expand").CountAsync() > 0) await page.GetByTestId("mtd-groups-expand").First.ClickAsync();
        await page.GetByTestId("mtd-scenario").First.WaitForAsync(new() { Timeout = 120000 });
    }

    /// <summary>The tokens of the listed scenario rows (textContent: rows inside collapsed groups have no innerText).</summary>
    private static async Task<HashSet<string>> TokensShownAsync(IPage page) =>
        (await page.GetByTestId("mtd-scenario").EvaluateAllAsync<string[]>("els => els.map(e => e.textContent || '')")).SelectMany(Tokens).ToHashSet(StringComparer.Ordinal);

    private static async Task ExpandGroupsAsync(IPage page)
    {
        var expand = page.GetByTestId("mtd-groups-expand");
        if (await expand.CountAsync() > 0 && await expand.First.IsVisibleAsync()) await expand.First.ClickAsync();
    }

    private static async Task<T> PollAsync<T>(Func<Task<T>> read, Func<T, bool> done, int timeoutMs = 30000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var value = await read();
        while (!done(value) && clock.ElapsedMilliseconds < timeoutMs) { await Task.Delay(500); value = await read(); }
        return value;
    }

    /// <summary>The stored discovery's source identity per scenario token (what plans and method choices follow).</summary>
    private async Task<Dictionary<string, string>> IdentitiesAsync(IPage page, string key)
    {
        await OpenDiscoverAsync(page);
        var discovery = await PollAsync(() => TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}"),
            d => d is not null && d.Candidates.Any(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification), 120000);
        return discovery!.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification && c.SourceIdentity.Length > 0)
            .SelectMany(c => Tokens(c.Title).Where(t => t.StartsWith("NAR-O", StringComparison.Ordinal)).Select(t => (t, c.SourceIdentity)))
            .GroupBy(x => x.t).ToDictionary(g => g.Key, g => g.First().Item2, StringComparer.Ordinal);
    }

    private sealed record Plan(Guid Id, IReadOnlyDictionary<string, string> Cases);

    /// <summary>A plan of the given scenarios from Finn og forstå's stored discovery, every case accepted (through the pages' own API calls).</summary>
    private async Task<Plan> SeedPlanAsync(IPage page, string key, string[] tokens, string name)
    {
        await OpenDiscoverAsync(page);
        var discovery = await PollAsync(() => TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}"),
            d => d is not null && tokens.All(t => d.Candidates.Any(c => c.Title.Contains(t, StringComparison.Ordinal))), 120000);
        discovery.Should().NotBeNull($"a stored discovery of {key}");
        var chosen = tokens.ToDictionary(t => t, t => discovery!.Candidates.Single(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification && c.Title.Contains(t, StringComparison.Ordinal)));
        var draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", "api/test-plan-suggestions/project-drafts", new CreateProjectTestPlanRequest
        {
            ProjectKey = key, DiscoveryId = discovery!.DiscoveryId, CandidateIds = [.. chosen.Values.Select(c => c.CandidateId)], PlanName = name, CreationRequestId = "openspec-" + name.GetHashCode().ToString("x"),
        });
        foreach (var c in chosen.Values)
            draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", $"api/test-plan-suggestions/drafts/{draft.Id}/review",
                new ReviewTestCaseRequest(draft.Revision, c.CandidateId, TestCaseReviewState.Accepted, "OpenSpec pilot"));
        return new(draft.Id, tokens.ToDictionary(t => t, t => draft.Cases.Single(c => c.Source.ScenarioId == chosen[t].CandidateId).Source.ScenarioId));
    }

    /// <summary>Starts the case from its run page, passes every step and completes the run. Returns the run id.</summary>
    private async Task<Guid> ExecuteAsync(IPage page, Guid plan, string caseId)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing/run?draft={plan}&case={Uri.EscapeDataString(caseId)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        var start = page.GetByTestId("mte-start-run");
        await start.WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(start).ToBeEnabledAsync(new() { Timeout = 60000 });
        await start.ClickAsync();
        await page.WaitForURLAsync(u => u.Contains("run=", StringComparison.Ordinal), new() { Timeout = 60000 });
        await page.GetByTestId("mte-runner").WaitForAsync(new() { Timeout = 120000 });
        var id = Guid.Parse(new Uri(page.Url).Query.TrimStart('?').Split('&').Single(p => p.StartsWith("run=", StringComparison.Ordinal))["run=".Length..]);
        var steps = await page.GetByTestId("mte-step").CountAsync();
        for (var n = 1; n <= steps; n++) await page.GetByTestId($"mte-outcome-{n}-Pass").CheckAsync();
        await page.GetByTestId("mte-actual-1").FillAsync("Som forventet.");
        await Assertions.Expect(page.GetByTestId("mte-complete")).ToBeEnabledAsync(new() { Timeout = 30000 });
        await page.GetByTestId("mte-complete").ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=mte-runner][data-state=Completed]")).ToHaveCountAsync(1, new() { Timeout = 60000 });
        return id;
    }

    private async Task<ManualTestRun> RunAsync(IPage page, string key, Guid id) =>
        (await TestOverviewCaseSeeding.GetAsync<ManualTestRun>(host, page, $"api/manual-test-runs/{id}?projectKey={Uri.EscapeDataString(key)}"))!;

    private async Task<List<ManualRunSummary>> RunsAsync(IPage page, string key) =>
        await TestOverviewCaseSeeding.GetAsync<List<ManualRunSummary>>(host, page, $"api/manual-test-runs?projectKey={Uri.EscapeDataString(key)}") ?? [];

    private static string Fingerprint(ManualTestRun r) => JsonSerializer.Serialize(new
    {
        r.ExecutionImportId, r.ExecutionEnvironmentId, r.State, r.Outcome, r.Notes, r.CompletedAt, r.Title, r.ExpectedResult, r.CaseFingerprint, r.PlanRevision,
        Steps = r.Steps.Select(x => new { x.Number, x.Action, x.Expected, x.Outcome, x.Actual }),
    });

    /// <summary>Opens a page, waits until its OpenSpec status request (if any) has answered, and counts the notices and those requests.</summary>
    private async Task<(int Notices, int StatusRequests)> NoticeAsync(IPage page, string route)
    {
        // GETs only: across the isolated host's two origins every GET with the client header is preceded by a CORS preflight (OPTIONS), which is
        // the browser's, not a second request of the page (verification 2026-12-01: 2 «requests» per page, also for Spec Kit projects).
        var calls = 0;
        void Count(object? _, IRequest r) { if (r.Method == "GET" && StatusRe().IsMatch(r.Url)) Interlocked.Increment(ref calls); }
        page.Request += Count;
        try
        {
            await page.GotoAsync($"{host.WebUrl}/{route}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 60000 });
            var notice = page.GetByTestId("openspec-format-notice");
            await PollAsync(() => notice.CountAsync(), n => n > 0, 10000);
            return (await notice.CountAsync(), calls);
        }
        finally { page.Request -= Count; }
    }

    [GeneratedRegex(@"projectKey=([^&]+)")]
    private static partial Regex KeyRe();

    /// <summary>The scenario tokens of these fixtures («ORC-A1», «NAR-O2», «NAR-X1», «BEL-1»).</summary>
    [GeneratedRegex(@"\b(?:ORC|NAR|BEL)-[A-Z]*\d+\b")]
    private static partial Regex OwnTokenRe();

    private static IEnumerable<string> Tokens(string text) => OwnTokenRe().Matches(text).Select(m => m.Value);

    [GeneratedRegex(@"/api/specification-format/projects/[^/]+/openspec(\?|$)")]
    private static partial Regex StatusRe();
}
