using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// Project Sources → Import from folder (2026-12-09), end to end: a project's sources (project, component, infrastructure) point at a folder of
/// synthetic ZIPs → the pop-up suggests the folder's ZIP files per tab, the project's own ZIP preselected → one click per optional tab → Import
/// runs the project first, then the component, then the infrastructure, each through the ordinary import → the project is the current project
/// with its component → importing the same component again says «Already imported» and imports nothing. Nothing leaves the machine.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ProjectSourcesWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-project-sources-" + Guid.NewGuid().ToString("N")[..8]);

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static byte[] Zip(string root, params (string Path, string Text)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{root}/{path}").Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        return buffer.ToArray();
    }

    private static byte[] WithCode(byte[] archive, string name)
    {
        using var buffer = new MemoryStream();
        buffer.Write(archive);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var root = zip.Entries.First().FullName.Split('/')[0];
            foreach (var (path, text) in new[] { ($"{root}/{name}.slnx", "<Solution />"), ($"{root}/src/{name}.App/Program.cs", "namespace App; public static class Program { public static void Main() { } }"),
                ($"{root}/src/{name}.App/{name}.App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>") })
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }
        return buffer.ToArray();
    }

    private static async Task ChooseAsync(IPage page, string tab, string file)
    {
        await page.Locator($"[data-testid=psi-tabs] [data-key={tab}]").ClickAsync();
        var chip = page.Locator($"[data-testid=psi-chip][data-file='{file}']");
        await Assertions.Expect(chip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
        await chip.ClickAsync();
        await Assertions.Expect(page.Locator($"[data-testid=psi-chosen-item][data-file='{file}']")).ToHaveCountAsync(1);
    }

    [BrowserFact]
    public async Task Project_component_and_infrastructure_import_in_one_go_from_the_folder_with_the_project_first()
    {
        var name = SyntheticProjects.NewName("PS");
        var key = name.ToLowerInvariant();
        Directory.CreateDirectory(_folder);
        var projectZip = $"{name}.zip";
        var componentZip = $"{name}.Common.zip";
        var infraZip = $"Terraform-{name}.zip";
        // The project ZIP carries code as a real project does: an import without source code has no source line, and only imports with
        // their own source lines tell a component from the project (2026-12-09: «Modul» listed nothing without it).
        await File.WriteAllBytesAsync(Path.Combine(_folder, projectZip), WithCode(SyntheticProjects.SpecificationArchive(name), name));
        await File.WriteAllBytesAsync(Path.Combine(_folder, componentZip), Zip($"{name}.Common",
            ("README.md", $"# {name}.Common\n\nShared library.\n"), ($"{name}.Common.slnx", "<Solution />"),
            ("src/Clock.cs", "namespace Common; public static class Clock { public static System.DateTime Now() => System.DateTime.UtcNow; }"),
            // 2026-12-09: the component has its own specification, so it is a module of the project («Modul» lists it).
            ("specs/001-shared-clock/spec.md", $"""
                # Feature Specification: Shared clock ({name}.Common)

                ## User Scenarios & Testing

                ### User Story 1 - Read the time (Priority: P1)

                A service reads the current time from the shared clock.

                **Acceptance Scenarios**:

                1. **Given** the shared clock, **When** a service asks for the time, **Then** it gets the current UTC time.

                ## Requirements

                - **FR-001**: The shared clock MUST return the current UTC time.
                """)));
        await File.WriteAllBytesAsync(Path.Combine(_folder, infraZip), Zip($"Terraform-{name}",
            ("README.md", "# Infrastructure\n\nTerraform for the test environment.\n"), ("main.tf", "resource \"null_resource\" \"x\" {}\n"),
            ("variables.tf", "variable \"env\" { type = string }\n")));

        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            // 0. The project's sources (System Settings → Target Environments → Project → Project sources), pointing at the test folder.
            var definition = new
            {
                project = new
                {
                    key, projectName = name, folder = _folder,
                    sources = new object[]
                    {
                        new { name, kind = "Project", zipFile = projectZip, roles = new[] { "PrimaryApplicationSource" }, specFormat = "SpecKit" },
                        new { name = $"{name}.Common", kind = "Component", zipFile = componentZip, roles = new[] { "SupportingSource" }, specFormat = "SpecKit" },
                        new { name = $"Terraform {name}", kind = "Infrastructure", zipFile = infraZip, roles = new[] { "Infrastructure" }, specFormat = "None" },
                    },
                },
            };
            var saved = await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/project-sources/{key}", new()
            {
                DataString = JsonSerializer.Serialize(definition), Headers = new Dictionary<string, string> { ["Content-Type"] = "application/json", ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" },
            });
            saved.Ok.Should().BeTrue(await saved.TextAsync());

            // 1. Project Sources → Import from folder: the pop-up with three tabs; the project's own ZIP is suggested and preselected.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Prosjektkilder", new() { Timeout = 120000 });
            await page.GetByTestId("pi-header-folder").ClickAsync();
            var dialog = page.GetByTestId("psi");
            await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
            if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync(key);
            await Assertions.Expect(page.GetByTestId("psi-folder")).ToHaveTextAsync(_folder);
            var projectChip = page.Locator($"[data-testid=psi-chip][data-file='{projectZip}']");
            await Assertions.Expect(projectChip).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 30000 });
            await Assertions.Expect(projectChip).ToHaveAttributeAsync("data-seeded", "true");

            // 2. One click per optional tab; the import order is the project first.
            await ChooseAsync(page, "Component", componentZip);
            await ChooseAsync(page, "Infrastructure", infraZip);
            await Assertions.Expect(page.GetByTestId("psi-order")).ToContainTextAsync("prosjektet først");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "project-sources-dialog.png"), FullPage = true });
            await page.GetByTestId("psi-import").ClickAsync();

            // 3. The queue: every source imported, in order, each through the ordinary import.
            await Assertions.Expect(page.GetByTestId("psi-done")).ToBeVisibleAsync(new() { Timeout = 600000 });
            var states = await page.GetByTestId("psi-queue-item").EvaluateAllAsync<string[]>("is => is.map(i => i.dataset.file + '=' + i.dataset.state)");
            output.WriteLine(string.Join(" | ", states));
            output.WriteLine(await page.GetByTestId("psi-queue").InnerTextAsync());
            // 2026-12-14 (status honesty, 230afddb): the component (a .cs file without a project file) and the Terraform ZIP have no production
            // project Source Analysis supports, so their queue rows are «Importert med merknader» and say exactly that; the project stays «Importert».
            states.Should().Equal($"{projectZip}=Imported", $"{componentZip}=ImportedWithNotes", $"{infraZip}=ImportedWithNotes");
            foreach (var file in new[] { componentZip, infraZip })
                await Assertions.Expect(page.Locator($"[data-testid=psi-queue-item][data-file='{file}']").GetByTestId("psi-queue-detail"))
                    .ToContainTextAsync("Source Analysis fant ikke noe produksjonsprosjekt den støtter");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "project-sources-done.png"), FullPage = true });
            await page.GetByTestId("psi-close").ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            // The project is the workspace's current project (the last import, the infrastructure, belongs to it) and survives a reload.
            await Assertions.Expect(page.GetByTestId("pi-current-application")).ToContainTextAsync(name, new() { Timeout = 120000 });
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("pi-current-application")).ToContainTextAsync(name, new() { Timeout = 120000 });
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "project-sources-after.png"), FullPage = true });

            // 3b. 2026-12-09 bug: the LAST import (the infrastructure) stayed the current one, and «Modul» in Manual Testing listed no components.
            //     After the queue the project's own import is current, and its component is one of the modules.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var modules = page.Locator("[data-testid=ssp-module] option");
            try { await Assertions.Expect(page.Locator($"[data-testid=ssp-module] option", new() { HasTextString = $"{name}.Common" })).ToHaveCountAsync(1, new() { Timeout = 180000 }); }
            catch (PlaywrightException)
            {
                output.WriteLine("Modul (without the component): " + string.Join(" | ", await modules.AllInnerTextsAsync()));
                output.WriteLine("Scope picker: " + (await page.Locator("[data-testid=ssp]").CountAsync() > 0 ? await page.Locator("[data-testid=ssp]").First.InnerTextAsync() : "(none)"));
                await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "project-sources-modules-missing.png"), FullPage = true });
                throw;
            }
            output.WriteLine("Modul: " + string.Join(" | ", await modules.AllInnerTextsAsync()));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "project-sources-modules.png"), FullPage = true });
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Prosjektkilder", new() { Timeout = 120000 });

            // 4. The same component again: «Already imported», nothing imported twice; the project is not required once it is imported.
            await page.GetByTestId("pi-header-folder").ClickAsync();
            await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
            if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync(key);
            await Assertions.Expect(projectChip).ToHaveAttributeAsync("aria-pressed", "false", new() { Timeout = 30000 });
            await ChooseAsync(page, "Component", componentZip);
            await page.GetByTestId("psi-import").ClickAsync();
            await Assertions.Expect(page.GetByTestId("psi-done")).ToBeVisibleAsync(new() { Timeout = 300000 });
            await Assertions.Expect(page.Locator($"[data-testid=psi-queue-item][data-file='{componentZip}']")).ToHaveAttributeAsync("data-state", "AlreadyImported");
            await page.GetByTestId("psi-close").ClickAsync();
            pageErrors.Should().BeEmpty();
        }
        finally { await page.CloseAsync(); }
    }
}
