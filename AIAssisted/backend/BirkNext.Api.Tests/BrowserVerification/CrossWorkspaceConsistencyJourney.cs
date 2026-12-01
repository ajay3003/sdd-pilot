using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 11 (§5) — cross-workspace consistency with two applications in the isolated host. Each application has its own name, module, document
/// path and scenario tokens, so anything of the OTHER application on a page is contamination (stale context, cached data, cross-application data).
/// For the active application, every workspace page is opened (application, sources, Finn og forstå, Planlegg og klargjør, execution, Technical
/// Testing, Test Plan Suggestions, environments, traceability, relationship review, change and impact, Test Data, Performance Review, Release Readiness,
/// Delivery Overview/Reports): the page must settle without a server error and show nothing of the other application. Testoversikt's scenario figure
/// is compared with the fixture's oracle for each application. Then: switch, reload a deep page, open a new browser context. Every page is a row in
/// <c>cross-workspace.json</c> (what it showed of each application, alerts, settle time). Whether a page SHOWS the active application's identity is
/// recorded, not required (some workspaces have no application data for a fixture without, e.g., performance tests).
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed class CrossWorkspaceConsistencyJourney(IsolatedBrowserHost host)
{
    private sealed record Row(string Id, string Application, string Page, string Expected, string Actual, string Result, long Ms = 0);
    private readonly List<Row> _rows = [];

    private static F.Scenario Sc(string token, string then) => new(token, $"state {token}", $"the tester runs check {token}", then, ["FR-001"]);

    private static readonly F.Application A = new("Orla", Wrapped: true, WithSource: true, Specs:
    [
        new("Ordning/specs/001-ordning/spec.md", "Ordning", "001-ordning", "Ordning",
            [new("US1", "Ordning flow", "P1", [Sc("ORL-S1", "the ordning is saved (FR-001)"), Sc("ORL-S2", "the ordning is listed (FR-001)"), Sc("ORL-S3", "the ordning is closed (FR-001)")])], ["FR-001"]),
    ]);

    private static readonly F.Application B = new("Pell", Wrapped: true, WithSource: true, Specs:
    [
        new("Pleie/specs/001-pleie/spec.md", "Pleie", "001-pleie", "Pleie",
            [new("US1", "Pleie flow", "P2", [Sc("PEL-S1", "the pleie is saved (FR-001)"), Sc("PEL-S2", "the pleie is listed (FR-001)"), Sc("PEL-S3", "the pleie is approved (FR-001)"),
                Sc("PEL-S4", "the pleie is archived (FR-001)"), Sc("PEL-S5", "the pleie is exported (FR-001)")])], ["FR-001"]),
    ]);

    /// <summary>What identifies an application on a page: its name, module, specification folder and scenario token prefix.</summary>
    private static string[] Marks(F.Application app) => app == A ? ["Orla", "Ordning", "001-ordning", "ORL-S"] : ["Pell", "Pleie", "001-pleie", "PEL-S"];

    private static readonly (string Name, string Route)[] Pages =
    [
        ("Dashboard", "dashboard"), ("Project Import", "project-import"), ("Sources", "sources"), ("Source Analysis", "source-analysis"),
        ("Testoversikt", "manual-testing"), ("Finn og forstå", "manual-testing/discover"), ("Planlegg og klargjør", "manual-testing/plans"),
        ("Test execution", "manual-testing/run"), ("Technical Testing", "technical-testing"), ("Technical verify", "technical-testing/verify"),
        ("Test Plan Suggestions", "test-plan-suggestions"), ("Target environments", "admin/system-settings?section=target-environments&tab=target"),
        ("Traceability", "traceability"), ("Relationship Review", "traceability/suggestions"), ("Change traceability", "change-traceability"),
        ("Impact analysis", "impact-analysis"), ("Test Data", "test-data"), ("Performance Review", "performance-test-review"),
        ("Release Readiness", "release-readiness"), ("Delivery Overview", "delivery-overview"), ("Delivery Reports", "delivery-reporting"),
    ];

    [IsolatedBrowserFact]
    public async Task XWS_two_applications_every_workspace_shows_only_the_active_application_across_switch_reload_and_new_context()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            await s.ImportAsync(A);
            await s.ImportAsync(B);
            await s.UseAsync(B); // the import made B current (Project Import names it); confirmed through the shared selector

            await SweepAsync(s, active: B, other: A, round: "B-after-import");
            await s.UseAsync(A);
            await SweepAsync(s, active: A, other: B, round: "A-after-switch");

            // Reload a deep page: the application context is kept.
            await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await SettleAsync(s.Page);
            await s.Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var (reloadText, _, _) = await SettleAsync(s.Page);
            Check("XWS-R1", A, "Finn og forstå after reload", reloadText);
            await s.OpenOverviewAsync();
            var afterReload = await s.KpiAsync("metric.scenarios");
            _rows.Add(new("XWS-R2", A.Name, "Testoversikt after reload", $"{F.ScenarioProposals(A, new F.Scope())} scenarios", $"{afterReload}",
                afterReload == F.ScenarioProposals(A, new F.Scope()) ? "PASS" : "FAIL"));

            // A new browser context (a restarted browser): which application is shown, and nothing of the other mixed in.
            var second = await host.NewContextAsync();
            try
            {
                var s2 = await TestOverviewBrowserSession.OpenAsync(host, second);
                await s2.OpenOverviewAsync();
                var text = await s2.Page.EvaluateAsync<string>(ContentScript);
                var showsA = Marks(A).Any(m => text.Contains(m, StringComparison.Ordinal));
                var showsB = Marks(B).Any(m => text.Contains(m, StringComparison.Ordinal));
                _rows.Add(new("XWS-N1", A.Name, "Testoversikt in a new browser context", "the selected application (A), nothing of B", $"A {showsA}, B {showsB}",
                    showsA && !showsB ? "PASS" : "FAIL"));
                await host.FinishContextAsync(second, "cross-workspace-second", failed: !(showsA && !showsB));
            }
            catch { await host.FinishContextAsync(second, "cross-workspace-second", failed: true); throw; }

            await s.UseAsync(B);
            await SweepAsync(s, active: B, other: A, round: "B-after-switch-back");

            host.Violations.Should().BeEmpty();
            _rows.Add(new("XWS-H1", "-", "-", "0 server errors", $"{s.FailedRequests.Count}: {string.Join(" | ", s.FailedRequests.Take(5))}", s.FailedRequests.Count == 0 ? "PASS" : "FAIL"));
            await WriteAsync();
            _rows.Where(r => r.Result == "FAIL").Select(r => $"{r.Id} {r.Application} {r.Page}: expected {r.Expected}; actual {r.Actual}").Should().BeEmpty();
            failed = false;
        }
        finally
        {
            await WriteAsync();
            await host.FinishContextAsync(context, "cross-workspace", failed);
        }
    }

    private async Task SweepAsync(TestOverviewBrowserSession s, F.Application active, F.Application other, string round)
    {
        await s.OpenOverviewAsync();
        var scenarios = await s.KpiAsync("metric.scenarios");
        var want = F.ScenarioProposals(active, new F.Scope());
        _rows.Add(new($"XWS-{round}-K", active.Name, "Testoversikt «Scenarioforslag»", $"{want}", $"{scenarios}", scenarios == want ? "PASS" : "FAIL"));
        foreach (var (name, route) in Pages)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await s.Page.GotoAsync($"{host.WebUrl}/{route}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
                var (text, alerts, settled) = await SettleAsync(s.Page);
                var foreign = Marks(other).Where(m => text.Contains(m, StringComparison.Ordinal)).ToList();
                var own = Marks(active).Where(m => text.Contains(m, StringComparison.Ordinal)).ToList();
                var where = new List<string>();
                foreach (var m in foreign) where.AddRange(await WhereAsync(s.Page, m));
                _rows.Add(new($"XWS-{round}-{route}", active.Name, name, $"nothing of {other.Name}",
                    $"other: [{string.Join(",", foreign)}]{(where.Count > 0 ? " at " + string.Join(" | ", where) : "")}; own: [{string.Join(",", own)}]; settled {settled}; alerts: {string.Join(" | ", alerts.Select(a => a.Length > 100 ? a[..100] : a))}",
                    foreign.Count == 0 ? "PASS" : "FAIL", clock.ElapsedMilliseconds));
            }
            catch (Exception e) when (e is PlaywrightException or TimeoutException)
            {
                _rows.Add(new($"XWS-{round}-{route}", active.Name, name, "page opens", "error: " + e.Message.Split('\n')[0], "FAIL", clock.ElapsedMilliseconds));
            }
        }
    }

    private void Check(string id, F.Application active, string page, string text)
    {
        var other = active == A ? B : A;
        var foreign = Marks(other).Where(m => text.Contains(m, StringComparison.Ordinal)).ToList();
        _rows.Add(new(id, active.Name, page, $"nothing of {other.Name}", $"other: [{string.Join(",", foreign)}]", foreign.Count == 0 ? "PASS" : "FAIL"));
    }

    /// <summary>Waits until the page has no visible loading indicator (or 60 s), then returns its main text, its alerts and whether it settled.</summary>
    private static async Task<(string Text, List<string> Alerts, bool Settled)> SettleAsync(IPage page)
    {
        var settled = false;
        for (var i = 0; i < 120; i++)
        {
            var busy = await page.Locator("[data-testid$=-loading]:visible, [role=progressbar]:visible, .spinner-border:visible, #app .loading-progress").CountAsync();
            if (busy == 0 && await page.Locator("main").CountAsync() > 0) { settled = true; break; }
            await page.WaitForTimeoutAsync(500);
        }
        await page.WaitForTimeoutAsync(750); // a last render after the loading indicator went away
        // The application chooser lists every imported application by design (a <select>, the shared project selector, Project Import's list of
        // earlier imports): those are choices, not content of the active application, so they are left out of the contamination check.
        var text = await page.EvaluateAsync<string>(ContentScript);
        var alerts = await page.Locator("[role=alert]:visible").AllInnerTextsAsync();
        return (text, [.. alerts.Where(a => a.Trim().Length > 0)], settled);
    }

    private const string ContentScript = """
        () => {
          const root = document.querySelector('main') || document.body;
          const copy = root.cloneNode(true);
          copy.querySelectorAll('select, option, datalist, [data-testid^=project-selector], [data-testid^=pi-previous], [data-testid=pi-history], [data-testid^=pi-import-row]').forEach(e => e.remove());
          // Disclosed, by design: the header's «the active environment belongs to <other>» warning, the workspace-wide list of imported packages,
          // and the context strip's environment project when the strip itself says it is not the selected application.
          copy.querySelectorAll('[data-testid=twh-environment-elsewhere], [data-testid=sdd-packages]').forEach(e => e.remove());
          copy.querySelectorAll('[data-testid=project-context]').forEach(c => { if (c.querySelector('[data-testid=project-context-elsewhere]')) c.querySelectorAll('[data-testid=project-context-project]').forEach(e => e.remove()); });
          // Round 11 (res11-xws-d01): Target Environments → Target Application shows the ENVIRONMENT's own application — a unique strong detection
          // becomes it with provenance «Detected automatically» (TargetApplicationInference.Apply, by design) — environment configuration, not
          // workspace content. Only that identity summary and its «Why …?» reasons are left out; every other part of the page is still checked.
          copy.querySelectorAll('[data-testid=tai]').forEach(t => { if (t.querySelector('[data-testid=tai-current] [data-testid=tai-provenance]'))
            t.querySelectorAll('[data-testid=tai-current], [data-testid=tai-why]').forEach(e => e.remove()); });
          return copy.textContent || '';
        }
        """;

    /// <summary>Where a mark appears on the page: the nearest element with a test id (or tag) around each text occurrence (up to three).</summary>
    private static Task<string[]> WhereAsync(IPage page, string mark) => page.EvaluateAsync<string[]>("""
        (mark) => {
          const out = [];
          const walker = document.createTreeWalker(document.querySelector('main') || document.body, NodeFilter.SHOW_TEXT);
          while (walker.nextNode() && out.length < 3) {
            const n = walker.currentNode;
            if (!n.textContent.includes(mark)) continue;
            let e = n.parentElement; const path = [];
            while (e && path.length < 4) { path.push(e.dataset && e.dataset.testid ? '[' + e.dataset.testid + ']' : e.tagName.toLowerCase()); e = e.parentElement; }
            out.push(path.join(' < '));
          }
          return out;
        }
        """, mark);

    private async Task WriteAsync()
    {
        Directory.CreateDirectory(host.EvidenceDirectory);
        await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "cross-workspace.json"), JsonSerializer.Serialize(_rows, new JsonSerializerOptions { WriteIndented = true }));
    }
}
