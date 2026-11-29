using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 6 (2026-11-29) — import document lifecycle in the browser (C07, C08, C09, C13). Application «Lynx» (unique name among the fixtures):
/// V1 has the specifications 001-a and 002-b; V2, imported with «Ny versjon av eksisterende applikasjon», changes 001-a and REMOVES 002-b.
/// The current version must offer only its own specifications; the earlier version stays readable when opened explicitly; nothing is duplicated;
/// a chosen specification survives a reload. Expectations come from the fixture. Evidence: <c>import-lifecycle.json</c>.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed class ImportLifecycleJourneys(IsolatedBrowserHost host)
{
    private const string Name = "Lynx";

    private static F.Scenario S(string token) =>
        new(token, $"a situation for {token}", $"the tester runs check {token}", $"the result of {token} is recorded (FR-001)", ["FR-001"]);

    private static F.Application V1 { get; } = new(Name, Wrapped: true, WithSource: true, Specs:
    [
        new("Core/specs/001-a/spec.md", "Core", "001-a", "Accounts", [new("US1", "Open an account", "P1", [S("LNX-A-S1")])], ["FR-001"]),
        new("Core/specs/002-b/spec.md", "Core", "002-b", "Statements", [new("US1", "Read a statement", "P2", [S("LNX-B-S1")])], ["FR-001"]),
    ]);

    private static F.Application V2 { get; } = new(Name, Wrapped: true, WithSource: true, Specs:
    [
        new("Core/specs/001-a/spec.md", "Core", "001-a", "Accounts",
            [new("US1", "Open an account", "P1", [S("LNX-A-S1") with { Then = "the account is opened and a welcome letter is sent (FR-001)" }])], ["FR-001"]),
    ]);

    [IsolatedBrowserFact]
    public async Task IMP_LIFE_the_current_version_offers_only_its_documents_and_an_earlier_version_stays_readable()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        var steps = new List<object>();
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            await s.ImportEnvironmentAnchorAsync();
            await s.ImportAsync(V1);
            await s.ImportAsync(V2, asNewVersion: true);

            async Task<List<string>> PacksAsync()
            {
                await s.OpenOverviewAsync();
                if (await s.Page.GetByTestId("ssp-module").CountAsync() > 0) await s.SelectModuleAsync(V1.ModuleKey("Core"));
                return [.. (await s.OptionsAsync("ssp-feature")).Where(o => o.Value.Length > 0).Select(o => o.Value)];
            }

            // C07 + C09: the current version (V2) offers only 001-a — not V1's removed 002-b — and each specification once.
            var current = await PacksAsync();
            steps.Add(new { step = "C07/C09 current version V2", packs = current });
            current.Should().Equal(["001-a"], "C07: a specification removed in the new version is not offered from the earlier version; C09: no duplicates");

            // C13: a chosen specification survives a reload.
            await s.SelectPackAsync("001-a");
            await s.WaitForScopeSavedAsync();
            await s.Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await s.WaitForFiguresAsync();
            var kept = await s.SelectedTextAsync("ssp-feature");
            steps.Add(new { step = "C13 reload keeps the specification", selected = kept });
            kept.Should().Contain("001-a");

            // C08: the earlier version opened explicitly still has both of its specifications (nothing deleted).
            await s.UseImportAsync(Name, newest: false);
            var historical = await PacksAsync();
            steps.Add(new { step = "C08 earlier version V1 opened explicitly", packs = historical });
            historical.Should().BeEquivalentTo(["001-a", "002-b"], "C08: the earlier version keeps its documents");

            // Back to the newest version: again only its own specification.
            await s.UseImportAsync(Name, newest: true);
            var again = await PacksAsync();
            steps.Add(new { step = "back to V2", packs = again });
            again.Should().Equal(["001-a"]);

            host.Violations.Should().BeEmpty();
            s.FailedRequests.Should().BeEmpty();
            failed = false;
        }
        finally
        {
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "import-lifecycle.json"), JsonSerializer.Serialize(steps, new JsonSerializerOptions { WriteIndented = true }));
            await host.FinishContextAsync(context, "import-lifecycle", failed);
        }
    }
}
