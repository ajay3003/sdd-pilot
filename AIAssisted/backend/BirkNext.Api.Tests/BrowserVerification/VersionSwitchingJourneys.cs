using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 2 (2026-11-28) — DEF-V4-02 version switching, in the isolated host. The oracle for «which import is shown» is independent of the page:
/// the project key the browser sends to the API must be <c>import:import-</c> + the first 16 hex of the SHA-256 of the archive bytes this test
/// built (ProjectImportService.ImportIdFor). A dropdown or a page title is never accepted as proof. Evidence: <c>vsw-journeys.json</c>.
/// Run after the M2LB journey in the same host, this is also VSW-03 (the order DEF-V4-02 was found in).
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class VersionSwitchingJourneys(IsolatedBrowserHost host)
{
    private const string Name = "Vela";
    private readonly List<object> _evidence = [];

    private static F.Scenario Sc(string token, string then) => new(token, $"state {token}", $"the tester runs check {token}", then, ["FR-001"]);

    /// <summary>One version of «Vela»: the same scenarios; the expected result of the first one names the version (same identity, new content).</summary>
    private static F.Application Version(string label) => new(Name, Wrapped: true, WithSource: true, Specs:
    [
        new("Core/specs/001-core/spec.md", "Core", "001-core", "Core",
            [new("US1", "Core flow", "P1", [Sc("VEL-CORE-S1", $"the result of version {label} is recorded (FR-001)"), Sc("VEL-CORE-S2", "the second result is recorded (FR-001)")])], ["FR-001"]),
    ]);

    private static string KeyOf(byte[] archive) => "import:import-" + Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant()[..16];

    [IsolatedBrowserFact]
    public async Task VSW_version_switching_shows_exactly_the_chosen_import_everywhere()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            var v1 = F.Archive(Version("1"));
            var v2 = F.Archive(Version("2"));
            var other = F.Archive(new F.Application("Lyra", Wrapped: true, Specs:
                [new("Desk/specs/001-desk/spec.md", "Desk", "001-desk", "Desk", [new("US1", "Desk", "P1", [Sc("LYR-S1", "booked (FR-001)")])], ["FR-001"])]));
            KeyOf(v1).Should().NotBe(KeyOf(v2), "fixture premise: two versions are two imports");

            // VSW-01: V1, then V2 as a new version of the same application, in a fresh context (after the environment anchor: order-independent).
            await s.ImportEnvironmentAnchorAsync();
            await s.ImportArchiveAsync(Name, v1, withSource: true);
            (await ShownKeyAsync(page)).Should().Be(KeyOf(v1));
            await s.ImportArchiveAsync(Name, v2, asNewVersion: true, withSource: true);
            await ExpectShownAsync(page, KeyOf(v2), "VSW-01 V1 → V2");

            // VSW-07: a full browser reload keeps V2.
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await ExpectShownAsync(page, KeyOf(v2), "VSW-07 reload");

            // VSW-02/05/06: another application, Technical Testing and Manual Testing in between, then back to Vela: still V2.
            await s.ImportArchiveAsync("Lyra", other);
            await ExpectShownAsync(page, KeyOf(other), "VSW-02 other application");
            await page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await s.UseAsync(Name);
            await ExpectShownAsync(page, KeyOf(v2), "VSW-02/05/06 back to Vela after other pages");

            // VSW-12: the Technical dashboard asks for V2's population, never V1's.
            var technical = await page.RunAndWaitForRequestAsync(
                () => page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded }),
                r => r.Url.Contains("discover/last", StringComparison.Ordinal) && r.Url.Contains("focus=technical", StringComparison.Ordinal), new() { Timeout = 180000 });
            Uri.UnescapeDataString(KeyRe().Match(technical.Url).Groups[1].Value).Should().Be(KeyOf(v2), "VSW-12: no stale V1 population");
            Step("VSW-12 technical dashboard", new { url = technical.Url });

            // VSW-08: V2 → V1 (show the older import) → V2 (the newest again).
            await s.UseImportAsync(Name, newest: false);
            await ExpectShownAsync(page, KeyOf(v1), "VSW-08 back to V1");
            await s.UseImportAsync(Name, newest: true);
            await ExpectShownAsync(page, KeyOf(v2), "VSW-08 forward to V2");

            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "vsw-journeys.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            host.Violations.Should().BeEmpty();
            s.FailedRequests.Should().BeEmpty();
            failed = false;
        }
        finally
        {
            if (failed)
            {
                Directory.CreateDirectory(host.EvidenceDirectory);
                await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "vsw-journeys-partial.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            }
            await host.FinishContextAsync(context, "vsw-journeys", failed);
        }
    }

    private void Step(string name, object observed) => _evidence.Add(new { step = name, observed });

    /// <summary>The project key the browser actually sends from Testoversikt (the workspace's current import), read from the request itself.</summary>
    private async Task<string> ShownKeyAsync(IPage page)
    {
        var request = await page.RunAndWaitForRequestAsync(
            () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
            r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
        return Uri.UnescapeDataString(KeyRe().Match(request.Url).Groups[1].Value);
    }

    /// <summary>The shown import must be the expected one — and must STAY it (read twice, 5 s apart: the defect switched back after the import).</summary>
    private async Task ExpectShownAsync(IPage page, string expected, string step)
    {
        var first = await ShownKeyAsync(page);
        await page.WaitForTimeoutAsync(5000);
        var second = await ShownKeyAsync(page);
        Step(step, new { expected, first, second });
        first.Should().Be(expected, step);
        second.Should().Be(expected, step + " (still, after the source setup settled)");
    }

    [GeneratedRegex(@"projectKey=([^&]+)")]
    private static partial Regex KeyRe();
}
