using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// System Settings → Spesifikasjonsformat and Testoversikt with an OpenSpec project, in a real browser (2026-11-27). A synthetic OpenSpec package is
/// imported through Project Import (a new application: processed as Spec Kit, the default), the application is switched to OpenSpec in System
/// Settings (impact shown, confirmation required, persisted across a reload), the same package is imported again as a new version of that
/// application, and Testoversikt shows the OpenSpec source status: current figures, proposals and archive apart. The reconciliation runs on request.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class SpecificationFormatWorkflowTests : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    private const string Auth = """
        # Auth Specification

        ## Requirements

        ### Requirement: User Authentication
        The system SHALL issue a session token when a user submits valid credentials.

        #### Scenario: Valid credentials
        - **WHEN** a user submits a valid username and password
        - **THEN** a session token is returned

        #### Scenario: Invalid credentials
        - **WHEN** a user submits an invalid password
        - **THEN** an error message is shown

        ### Requirement: Session Timeout
        The system SHALL end a session after 30 minutes without activity.
        """;

    private const string Billing = """
        # Billing Specification

        ## Requirements

        ### Requirement: User Authentication
        The billing portal SHALL require the user to be signed in before invoices are shown.

        #### Scenario: Anonymous visitor
        - **WHEN** an anonymous visitor opens the invoice page
        - **THEN** the visitor is sent to the sign-in page

        ### Requirement: Invoice Export
        The system SHALL export an invoice as PDF.

        #### Scenario: Export one invoice
        - **WHEN** the user exports an invoice
        - **THEN** a PDF file is downloaded
        """;

    private static byte[] OpenSpecArchive(string name)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{name}/{path}").Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            Add("README.md", "# Demo\nNot OpenSpec source.");
            // A little source, so the import has a source snapshot and the application appears in System Settings.
            Add("src/Demo.Api/Demo.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>");
            Add("src/Demo.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build();\napp.MapGet(\"/health\", () => \"ok\");\napp.Run();\n");
            Add("openspec/config.yaml", "schema: spec-driven\n");
            Add("openspec/project.md", "# Project context");
            Add("openspec/specs/auth/spec.md", Auth);
            Add("openspec/specs/billing/spec.md", Billing);
            Add("openspec/changes/add-2fa/proposal.md", "# Change: Add two-factor authentication");
            Add("openspec/changes/add-2fa/specs/auth/spec.md",
                "## ADDED Requirements\n\n### Requirement: Two-Factor Authentication\nThe system SHALL require a one-time code.\n\n#### Scenario: OTP required\n- **WHEN** a user submits valid credentials\n- **THEN** an OTP challenge is shown\n\n## MODIFIED Requirements\n\n### Requirement: Session Timeout\nThe system SHALL end a session after 15 minutes without activity.\n");
            Add("openspec/changes/shorter-sessions/proposal.md", "# Change: Shorter sessions");
            Add("openspec/changes/shorter-sessions/specs/auth/spec.md", "## MODIFIED Requirements\n\n### Requirement: Session Timeout\nThe system SHALL end a session after 5 minutes without activity.\n");
            Add("openspec/changes/archive/2026-01-10-add-billing/specs/billing/spec.md",
                "## ADDED Requirements\n\n### Requirement: Invoice Export\nThe system SHALL export an invoice as PDF.\n");
        }
        return buffer.ToArray();
    }

    private static Dictionary<string, string> Unsafe => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    /// <summary>Imports the same package again as a NEW VERSION of <paramref name="applicationKey"/> (Project Import API: preview → choice → commit).
    /// 2026-12-01: first without a format choice — refused, because the stored format differs from the detected one — then with the confirmed
    /// choice <paramref name="format"/>.</summary>
    private async Task ImportAsNewVersionAsync(string name, byte[] archive, string applicationKey, string format)
    {
        var api = _fixture.Context.APIRequest;
        var backend = BrowserTestServers.BackendUrl;
        var preview = await api.PostAsync($"{backend}/api/project-import/preview", new()
        {
            Headers = Unsafe, Multipart = _fixture.Context.APIRequest.CreateFormData().Set("file", new FilePayload { Name = $"{name}.zip", MimeType = "application/zip", Buffer = archive }),
            Timeout = 120000,
        });
        preview.Ok.Should().BeTrue($"preview answered {preview.Status}: {await preview.TextAsync()}");
        var staging = JsonDocument.Parse(await preview.TextAsync()).RootElement.GetProperty("stagingId").GetString();
        var choice = await api.PostAsync($"{backend}/api/project-import/{staging}/application", new()
        {
            Headers = Unsafe, DataObject = new { mode = "NewVersion", applicationKey, useAsCurrent = true },
        });
        choice.Ok.Should().BeTrue($"choice answered {choice.Status}: {await choice.TextAsync()}");
        var refused = await api.PostAsync($"{backend}/api/project-import/{staging}/commit", new() { Headers = Unsafe, Timeout = 600000 });
        refused.Status.Should().Be(409, "the stored format differs from the detected one: the import waits for an explicit choice");
        (await refused.TextAsync()).Should().Contain("SPECIFICATION_FORMAT_CHOICE_REQUIRED");
        var chosen = await api.PostAsync($"{backend}/api/project-import/{staging}/specification-format", new()
        {
            Headers = Unsafe, DataObject = new { format, confirmChange = true },
        });
        chosen.Ok.Should().BeTrue($"format choice answered {chosen.Status}: {await chosen.TextAsync()}");
        var commit = await api.PostAsync($"{backend}/api/project-import/{staging}/commit", new() { Headers = Unsafe, Timeout = 600000 });
        commit.Ok.Should().BeTrue($"commit answered {commit.Status}: {await commit.TextAsync()}");
    }

    [BrowserFact]
    public async Task An_OpenSpec_import_is_detected_stored_corrected_in_System_Settings_and_Testoversikt_shows_current_proposed_and_archived_apart()
    {
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var serverErrors = new List<string>();
        page.Response += (_, r) => { if (r.Status >= 500) serverErrors.Add($"{r.Status} {r.Url}"); };
        var project = SyntheticProjects.NewName("PwOpenSpec");
        var archive = OpenSpecArchive(project);
        var frontend = BrowserTestServers.FrontendUrl;

        // 1. A new application: Project Import detects OpenSpec and reads it as OpenSpec on the first import (2026-12-01; no switch first).
        await SyntheticProjects.ImportAndUseAsync(page, project, archive);
        await page.GotoAsync($"{frontend}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("osp").WaitForAsync(new() { Timeout = 240000 });

        // 2. System Settings → Specification format: the import stored OpenSpec (with its history); a correction to Spec Kit shows the impact and needs a
        //    confirmation, and is persisted across a reload.
        await page.GotoAsync($"{frontend}/admin/system-settings?section=specification-format", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var select = page.GetByTestId("sfx-application");
        await select.WaitForAsync(new() { Timeout = 120000 });
        var option = select.Locator("option", new() { HasTextString = project });
        var applicationKey = await option.GetAttributeAsync("value");
        applicationKey.Should().NotBeNullOrEmpty();
        await select.SelectOptionAsync(applicationKey!);
        await Assertions.Expect(page.GetByTestId("sfx-active")).ToContainTextAsync("Active format: OpenSpec");
        await Assertions.Expect(page.GetByTestId("sfx-history")).ToContainTextAsync("Prosjektimport");
        await page.Locator("[data-testid=sfx-format-option][data-value=SpecKit] input").CheckAsync();
        await Assertions.Expect(page.GetByTestId("sfx-impact")).ToContainTextAsync("future imports", new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("sfx-save")).ToBeDisabledAsync();
        await page.GetByTestId("sfx-confirm").CheckAsync();
        await page.GetByTestId("sfx-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("sfx-message")).ToContainTextAsync("now uses Spec Kit", new() { Timeout = 30000 });
        await page.ScreenshotAsync(new() { Path = Shot("specification-format-saved"), FullPage = true });
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await select.WaitForAsync(new() { Timeout = 120000 });
        await select.SelectOptionAsync(applicationKey!);
        await Assertions.Expect(page.GetByTestId("sfx-active")).ToContainTextAsync("Active format: Spec Kit", new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("sfx-consumers")).ToContainTextAsync("Not supported");

        // 3-4. The same package as a new version: refused without a choice (stored Spec Kit, detected OpenSpec), read as OpenSpec once confirmed.
        await ImportAsNewVersionAsync(project, archive, applicationKey!, "OpenSpec");

        // 5. Testoversikt: the OpenSpec source status — current figures, proposals and archive apart.
        await page.GotoAsync($"{frontend}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var panel = page.GetByTestId("osp");
        await panel.WaitForAsync(new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId("osp-format")).ToContainTextAsync("OpenSpec");
        await Assertions.Expect(page.GetByTestId("osp-requirements")).ToHaveTextAsync("4");
        await Assertions.Expect(page.GetByTestId("osp-scenarios")).ToHaveTextAsync("4");
        await Assertions.Expect(page.GetByTestId("osp-proposals")).ToHaveTextAsync("2");
        await Assertions.Expect(page.GetByTestId("osp-archived")).ToHaveTextAsync("1");
        await Assertions.Expect(page.GetByTestId("osp-diagnostics-summary")).ToContainTextAsync("feil");
        await page.GetByTestId("osp-changes").Locator("summary").ClickAsync();
        await Assertions.Expect(page.GetByTestId("osp-changes")).ToContainTextAsync("påvirker ikke gjeldende scenarioer");
        await Assertions.Expect(page.GetByTestId("osp-resolution").First).ToContainTextAsync("Konflikt");
        await page.GetByTestId("osp-source-changes").Locator("summary").ClickAsync();
        await Assertions.Expect(page.GetByTestId("osp-source-changes")).ToContainTextAsync("Mulig påvirkning av aktive forslag", new() { Timeout = 30000 });
        await page.ScreenshotAsync(new() { Path = Shot("testoversikt-openspec"), FullPage = true });

        // 6. Data quality: the OpenSpec reconciliation runs only on request and reports every check.
        await page.GotoAsync($"{frontend}/admin/system-settings?section=specification-format", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await select.WaitForAsync(new() { Timeout = 120000 });
        await select.SelectOptionAsync(applicationKey!);
        await page.GetByTestId("sfx-quality").Locator("summary").ClickAsync();
        await page.GetByTestId("sfx-reconcile").ClickAsync();
        await Assertions.Expect(page.GetByTestId("sfx-report-overall")).ToContainTextAsync(new Regex("PASSED"), new() { Timeout = 60000 });
        (await page.Locator("[data-testid=sfx-report] tbody tr[data-status=Fail]").CountAsync()).Should().Be(0);
        await Assertions.Expect(page.GetByTestId("sfx-export")).ToHaveAttributeAsync("href", new Regex("^data:text/markdown"));
        await page.ScreenshotAsync(new() { Path = Shot("datakvalitet-openspec"), FullPage = true });

        pageErrors.Should().BeEmpty("no unhandled error in the page");
        serverErrors.Should().BeEmpty("no 5xx from the API");
    }

    private static string Shot(string name)
    {
        var dir = Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SCREENSHOT_DIR") ?? Path.Combine(Path.GetTempPath(), "birknext-openspec-screens");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{name}.png");
    }
}
