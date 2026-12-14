using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>Runs only when the isolated host is configured AND <c>BIRKNEXT_M2LB_ARCHIVE</c> names the real archive.</summary>
public sealed class M2lbBrowserFactAttribute : FactAttribute
{
    public M2lbBrowserFactAttribute([System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null, [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1) : base(sourceFilePath, sourceLineNumber)
    {
        if (IsolatedBrowserHost.NotConfiguredReason() is { } reason) Skip = reason;
        else if (Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable) is not { Length: > 0 })
            Skip = $"{M2lbTechnicalImportJourney.ArchiveVariable} is not set (path to the real M2LB archive).";
    }
}

/// <summary>
/// Technical Testing V3 (2026-11-28) — the REAL M2LB source archive through the real Project Import page, Finn og forstå (discovery) and Teknisk
/// testoversikt, in the isolated host (own database, temporary App_Data, own ports; nothing from the archive is executed — Project Import only reads
/// it). The archive is identified by size and SHA-256 before anything starts (fail closed). Evidence written to the run's evidence directory:
/// <c>m2lb-discovery.json</c> (every imported candidate with its classification) and <c>m2lb-dashboard.json</c> (every figure as the page shows it,
/// timings). Three layers are checked separately: SOURCE → IMPORT (the import succeeded and produced specification and technical candidates; the
/// independent source inventory is compared offline), IMPORT → CLASSIFICATION (written out per candidate), CLASSIFICATION → DASHBOARD (every
/// discovered figure equals the count of the stored candidates' classification — computed here from the stored discovery, not by the page code).
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class M2lbTechnicalImportJourney(IsolatedBrowserHost host)
{
    public const string ArchiveVariable = "BIRKNEXT_M2LB_ARCHIVE";
    private const long ExpectedSize = 11160063;
    private const string ExpectedSha256 = "bbc3ec2b1fe08251dd7377f24b9d0933c0052d3cbff8d4b9122a367c1f581eea";
    private static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [M2lbBrowserFact]
    public async Task M2LB_real_archive_imports_discovers_and_reconciles_with_the_technical_dashboard()
    {
        var path = Environment.GetEnvironmentVariable(ArchiveVariable)!;
        var bytes = await File.ReadAllBytesAsync(path);
        bytes.LongLength.Should().Be(ExpectedSize, "the named archive must be exactly M2LB (9).zip");
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant().Should().Be(ExpectedSha256, "never another archive");

        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            // Performance (V3): every API call the browser makes, per phase — server time (request sent → first byte) and transfer, so a phase's
            // wall time splits into API/database work and the rest (WASM classification and rendering in the browser).
            var phase = "import";
            var calls = new List<(string Phase, string Method, string Path, double ServerMs, double TotalMs, long Bytes)>();
            s.Page.RequestFinished += async (_, r) =>
            {
                if (!r.Url.Contains("/api/", StringComparison.Ordinal)) return;
                var t = r.Timing;
                long bytes = 0;
                try { bytes = (await r.SizesAsync()).ResponseBodySize; } catch (PlaywrightException) { }
                lock (calls) calls.Add((phase, r.Method, new Uri(r.Url).AbsolutePath, t.ResponseStart - t.RequestStart, t.ResponseEnd, bytes));
            };
            var clock = Stopwatch.StartNew();
            await s.ImportArchiveAsync("M2LB", bytes, timeoutMs: 900000);
            var importMs = clock.ElapsedMilliseconds;
            phase = "discover";

            // The project key the pages use.
            var request = await s.Page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(s.Page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(KeyRe().Match(request.Url).Groups[1].Value);

            // Finn og forstå computes and stores the project's discovery.
            clock.Restart();
            await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await s.Page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 300000 });
            await Assertions.Expect(s.Page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 600000 });
            ScenarioDiscoveryResult? discovery = null;
            for (var attempt = 0; attempt < 120 && discovery is null; attempt++)
            {
                discovery = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=technical");
                if (discovery is { Candidates.Count: 0 }) discovery = null;
                if (discovery is null) await s.Page.WaitForTimeoutAsync(2000);
            }
            var discoverMs = clock.ElapsedMilliseconds;
            phase = "dashboard";
            discovery.Should().NotBeNull("Finn og forstå stores the project's discovery");
            discovery!.Basis.Should().NotBeNull();
            // DEF-V3-01: the technical pages read the COMPLETE technical population (a server filter, never a cut): nothing is beyond a window, the
            // filter accounts for every stored candidate (stored = sent + manual-by-source), and the stored total equals the sources' own counts.
            discovery.NotKept.Should().BeNull("Technical Testing must never receive a cut population");
            discovery.NotKeptByCapability.Should().BeNull();
            discovery.Population.Should().NotBeNull();
            discovery.Population!.Included.Should().Be(discovery.Candidates.Count);
            discovery.Population.Stored.Should().Be(discovery.Population.Included + discovery.Population.ExcludedManual);
            discovery.Population.Stored.Should().Be(discovery.Capabilities.Sum(c => c.Candidates), "the filter saw every stored candidate");
            var notTechnical = discovery.Candidates.Where(c => !TestWorkClassifier.Classify(c).TechnicalDefault).Select(c => c.CandidateId).ToList();
            notTechnical.Should().BeEmpty("nothing is decided in a fresh import, so every sent candidate is technical by source");

            // IMPORT → CLASSIFICATION, per candidate (no decisions exist in a fresh import).
            var classifyClock = Stopwatch.StartNew();
            var rows = discovery.Candidates.Select(c => (Candidate: c, Work: TestWorkClassifier.Classify(c))).ToList();
            var classifyMs = classifyClock.ElapsedMilliseconds; // .NET on the test machine; the browser runs the same code in WASM (slower)
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "m2lb-discovery.json"), JsonSerializer.Serialize(new
            {
                archive = new { name = Path.GetFileName(path), size = bytes.LongLength, sha256 = ExpectedSha256 },
                projectKey = key, discovery.DiscoveryId, notKept = discovery.NotKept, population = discovery.Population, discovery.RuleVersion, basis = discovery.Basis, capabilities = discovery.Capabilities,
                e2eRules = E2ERules.RuleVersion, workRules = TestWorkClassifier.RuleVersion, total = discovery.Candidates.Count,
                candidates = rows.Select(r => new
                {
                    r.Candidate.CandidateId, r.Candidate.SourceIdentity, r.Candidate.CapabilityId, r.Candidate.SourceCategory, r.Candidate.Title, r.Candidate.Area,
                    evidence = r.Candidate.Evidence.Select(e => $"{e.Kind}:{e.Reference}").Take(8),
                    category = r.Work.Category.ToString(), subject = r.Work.Subject.ToString(), technicalDefault = r.Work.TechnicalDefault,
                    e2e = r.Work.E2E.Status.ToString(), missing = r.Work.E2E.Evidence?.Missing(), proposed = r.Work.E2E.Proposed.ToString(),
                }),
            }, Indented));

            // CLASSIFICATION → DASHBOARD (project scope, nothing decided, no plans): the page's figures against the stored classification.
            var technical = rows.Where(r => r.Work.TechnicalDefault).ToList();
            var expected = new Dictionary<string, int>
            {
                // V4: logical flows (E2EFlows: one test-pack journey = one flow), never the number of scenarios.
                ["e2e-flows"] = technical.Where(r => r.Work.E2E.Status is E2EStatus.Confirmed or E2EStatus.Candidate).Select(r => E2EFlows.KeyOf(r.Candidate)).Distinct().Count(),
                ["e2e-confirmed"] = technical.Count(r => r.Work.E2E.Status == E2EStatus.Confirmed),
                ["e2e-candidate"] = technical.Count(r => r.Work.E2E.Status == E2EStatus.Candidate),
                ["api"] = technical.Count(r => r.Work.Category == TestWorkCategory.TechnicalApi),
                ["graphql"] = technical.Count(r => r.Work.Category == TestWorkCategory.TechnicalGraphQl),
                ["integration"] = technical.Count(r => r.Work.Category == TestWorkCategory.TechnicalIntegration),
                ["clarify"] = technical.Count(r => r.Work.Category == TestWorkCategory.NeedsClassification || r.Work.E2E.Status == E2EStatus.NeedsClarification),
                ["deviation"] = 0, ["prepared"] = 0, ["executed"] = 0,
            };
            clock.Restart();
            await s.Page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await TechnicalDashboardDetails.WaitAsync(s.Page, 300000);
            await Assertions.Expect(s.Page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
            var dashboardMs = clock.ElapsedMilliseconds;
            (await s.Page.GetByTestId("ttd-error").CountAsync()).Should().Be(0, "Teknisk testoversikt loads the real import");
            (await s.Page.GetByTestId("ttd-partial").CountAsync()).Should().Be(0, "DEF-V3-01: the technical figures are complete");
            var shown = new Dictionary<string, int>();
            foreach (var kpi in await s.Page.GetByTestId("ttd-kpi").AllAsync())
                shown[(await kpi.GetAttributeAsync("data-key"))!] = int.Parse((await kpi.GetAttributeAsync("data-value"))!);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "m2lb-dashboard.json"), JsonSerializer.Serialize(new
            {
                shown, expected, timingsMs = new { import = importMs, discover = discoverMs, dashboard = dashboardMs, classifyAllInDotNet = classifyMs },
                api = Calls(calls),
                perCapability = discovery.Candidates.GroupBy(c => c.CapabilityId).ToDictionary(g => g.Key, g => g.Count()),
                perCategory = rows.GroupBy(r => r.Work.Category.ToString()).ToDictionary(g => g.Key, g => g.Count()),
                perE2E = rows.GroupBy(r => r.Work.E2E.Status.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            }, Indented));

            // V4: the complete manual E2E population (Testoversikt «Manuell E2E»): a filter over every stored candidate, never a cut.
            var manualE2E = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=manual-e2e");
            manualE2E!.NotKept.Should().BeNull();
            manualE2E.Population!.Stored.Should().Be(discovery.Population!.Stored, "the same stored discovery");
            manualE2E.Candidates.Where(c => !(TestWorkClassifier.Classify(c).ManualDefault && TestWorkClassifier.Classify(c).E2E.IsE2E)).Should().BeEmpty("nothing is chosen in a fresh import");
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "m2lb-e2e-flows.json"), JsonSerializer.Serialize(new
            {
                manualE2EPopulation = manualE2E.Population,
                manual = manualE2E.Candidates.GroupBy(E2EFlows.KeyOf).Select(g => new { flow = g.Key, scenarios = g.Select(c => new { c.CandidateId, c.SourceIdentity, c.Title, e2e = TestWorkClassifier.Classify(c).E2E.Status.ToString() }) }),
                technical = technical.Where(r => r.Work.E2E.IsE2E).GroupBy(r => E2EFlows.KeyOf(r.Candidate)).Select(g => new { flow = g.Key, scenarios = g.Select(r => new { r.Candidate.CandidateId, r.Candidate.Title, e2e = r.Work.E2E.Status.ToString() }) }),
            }, Indented));

            // DEF-V4-01 in the browser: Testoversikt shows «Manuell E2E» on an ordinary visit, with exactly the figures of the complete population.
            var manualRows = manualE2E.Candidates.Select(c => (Candidate: c, Work: TestWorkClassifier.Classify(c))).ToList();
            var manualExpected = new Dictionary<string, int>
            {
                ["m-e2e-flows"] = manualRows.Where(r => r.Work.E2E.Status is E2EStatus.Confirmed or E2EStatus.Candidate).Select(r => E2EFlows.KeyOf(r.Candidate)).Distinct().Count(),
                ["m-e2e-confirmed"] = manualRows.Count(r => r.Work.E2E.Status == E2EStatus.Confirmed),
                ["m-e2e-candidate"] = manualRows.Count(r => r.Work.E2E.Status == E2EStatus.Candidate),
                ["m-e2e-cases"] = 0,
            };
            await s.Page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            if (manualExpected.Values.Any(v => v > 0))
            {
                await s.Page.GetByTestId("mto-e2e-figure").First.WaitForAsync(new() { Timeout = 180000 });
                var manualShown = new Dictionary<string, int>();
                foreach (var f in await s.Page.GetByTestId("mto-e2e-figure").AllAsync())
                    manualShown[(await f.GetAttributeAsync("data-key"))!] = int.Parse((await f.GetAttributeAsync("data-value"))!);
                await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "m2lb-manual-e2e.json"), JsonSerializer.Serialize(new { manualShown, manualExpected }, Indented));
                // 2026-12-01 (approved «too many zero tiles»): the E2E card hides the test-case line while it is 0 — a figure may be absent only
                // when its oracle is 0; every figure that is shown must equal the oracle exactly.
                foreach (var (k, v) in manualExpected)
                    if (manualShown.TryGetValue(k, out var figureValue)) figureValue.Should().Be(v, $"Testoversikt figure {k} equals the complete manual E2E population");
                    else v.Should().Be(0, $"Testoversikt hides figure {k} only when it is 0");
            }

            // V4 round 3: every actionable KPI (technical S01–S04, Testoversikt manual E2E) → click → every destination identity vs the oracle.
            var (_, drillFailures) = await VerifyDrilldownsAsync(s, discovery, manualE2E);
            drillFailures.Should().BeEmpty("every KPI opens exactly its own identities (see m2lb-drilldowns.json)");

            // SOURCE → IMPORT: the archive's specifications became scenarios.
            // Approved PD-3 (797d952e, «Teknisk for modules without UI»): a specification scenario of a module WITHOUT a user interface is proposed
            // Teknisk and is in the technical population; every other specification scenario stays manual. (Before PD-3 this said «the technical
            // population holds no specification scenario» — the journey failed earlier and never reached it until 2026-12-01.)
            var specTotal = discovery.Capabilities.Single(c => c.Id == TestScenarioDiscoveryEngineIds.Specification).Candidates;
            specTotal.Should().BeGreaterThan(0, "M2LB's spec.md files are imported");
            var technicalSpecs = discovery.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification).ToList();
            static string? ModuleOfPath(string reference) => reference.Replace('\\', '/').Split('/') is { Length: > 1 } p && p[0].Length > 0 && !p[0].Contains(':') ? p[0] : null;
            var uiModules = discovery.Candidates.Where(c => c.CapabilityId == "ui-source").SelectMany(c => c.Evidence).Select(e => ModuleOfPath(e.Reference))
                .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            technicalSpecs.Should().NotBeEmpty("PD-3: M2LB has modules without a UI, whose specification scenarios are proposed Teknisk");
            technicalSpecs.Select(c => c.Story?.SpecificationPath is { } sp ? ModuleOfPath(sp) : null).OfType<string>()
                .Should().NotIntersectWith(uiModules, "a module WITH a user interface keeps its specification scenarios manual");
            discovery.Population!.ExcludedManual.Should().BeGreaterThanOrEqualTo(specTotal - technicalSpecs.Count,
                "every specification scenario not proposed Teknisk is excluded from the technical population as manual");
            foreach (var (k, v) in expected) shown.Should().ContainKey(k).WhoseValue.Should().Be(v, $"figure {k} equals the stored classification");
            host.Violations.Should().BeEmpty("the browser may reach only the isolated host");
            s.FailedRequests.Should().BeEmpty("no request may fail with a server error");
            failed = false;
        }
        finally { await host.FinishContextAsync(context, "m2lb-import", failed); }
    }

    private static object Calls(List<(string Phase, string Method, string Path, double ServerMs, double TotalMs, long Bytes)> calls)
    {
        lock (calls)
            return calls.GroupBy(c => c.Phase).ToDictionary(g => g.Key, g => new
            {
                count = g.Count(), serverMsSum = Math.Round(g.Sum(c => Math.Max(0, c.ServerMs))), totalMsSum = Math.Round(g.Sum(c => Math.Max(0, c.TotalMs))),
                slowest = g.OrderByDescending(c => c.TotalMs).Take(8).Select(c => new { c.Method, c.Path, serverMs = Math.Round(c.ServerMs), totalMs = Math.Round(c.TotalMs), c.Bytes }),
                byPath = g.GroupBy(c => $"{c.Method} {c.Path}").Select(p => new { call = p.Key, n = p.Count(), totalMs = Math.Round(p.Sum(c => Math.Max(0, c.TotalMs))), bytes = p.Sum(c => c.Bytes) })
                    .OrderByDescending(p => p.totalMs).Take(12),
            });
    }

    [GeneratedRegex(@"projectKey=([^&]+)")]
    private static partial Regex KeyRe();
}
