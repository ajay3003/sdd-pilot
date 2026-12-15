using System.IO.Compression;
using System.Text;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// Each browser test establishes its own project through the supported user path — Import Project → Show the package's documents — instead of
/// relying on whatever project happens to be current, on Demo Projects (an optional, separately configured feature) or on another test.
/// The archive is synthetic (a small Spec Kit feature) and uniquely named, so tests never share or overwrite each other's project.
/// </summary>
public static class SyntheticProjects
{
    /// <summary>
    /// Import Project: opens the ZIP form from the header when it is not open and returns its file input. Since the 2026-12-08 redesign the
    /// contents question comes after the file is read: see <see cref="AnswerContentsAsync"/>.
    /// </summary>
    public static async Task<ILocator> OpenZipFormAsync(IPage page)
    {
        var form = page.GetByTestId("pi-choose");
        var header = page.GetByTestId("pi-header-import");
        await form.Or(header).First.WaitForAsync(new() { Timeout = 120000 });
        if (await form.CountAsync() == 0) await header.ClickAsync();
        var chooser = page.GetByTestId("pi-choose-file");
        await chooser.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        return chooser;
    }

    /// <summary>
    /// Import Project (2026-12-08 redesign): «What does this ZIP contain?» is asked after the file is read (step 3, with suggestions from the
    /// content). When no role is ticked — no suggestion was used — the test answers «Not sure — let BirkNext detect it», as before.
    /// </summary>
    public static async Task AnswerContentsAsync(IPage page)
    {
        // Import flow (2026-12-09): the contents are step 3 — confirm step 2 first when it is still the open step.
        await ContinueAsync(page, "2");
        var detect = page.GetByTestId("pi-zip-detect");
        await detect.WaitForAsync(new() { Timeout = 60000 });
        if (!await detect.IsCheckedAsync() && await page.Locator("[data-testid=pi-zip-role]:checked").CountAsync() == 0) await detect.CheckAsync();
    }

    /// <summary>
    /// Import Project (2026-11-23): with applications already imported, the import waits until the tester says whether the ZIP is a new application or a
    /// new version of one. A test's synthetic project is always a new application.
    /// </summary>
    public static async Task ChooseNewApplicationAsync(IPage page)
    {
        var card = page.GetByTestId("pi-app-choice");
        if (await card.CountAsync() == 0) return;
        var options = page.GetByTestId("pi-app-new").Or(page.GetByTestId("pi-app-first"));
        try { await options.First.WaitForAsync(new() { Timeout = 30000 }); } catch (TimeoutException) { return; }
        if (await page.GetByTestId("pi-app-new").CountAsync() > 0)
        {
            await page.GetByTestId("pi-app-new").CheckAsync();
            await page.GetByTestId("pi-app-chosen").WaitForAsync(new() { Timeout = 30000 });
        }
    }

    /// <summary>Import flow (2026-12-09): Continue under step <paramref name="step"/> when that step is the open one.</summary>
    public static async Task ContinueAsync(IPage page, string step)
    {
        var button = page.Locator($"[data-testid=pi-flow-step][aria-current=step][data-step='{step}'] [data-testid=pi-step-continue]");
        if (await button.CountAsync() == 0) return;
        await Assertions.Expect(button).ToBeEnabledAsync(new() { Timeout = 60000 });
        await button.ClickAsync();
    }

    /// <summary>Import flow (2026-12-09): confirms each open step with Continue, as a tester does, until the Import step's button is shown.</summary>
    public static async Task ContinueToImportAsync(IPage page)
    {
        var import = page.GetByTestId("pi-import");
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (!await import.IsVisibleAsync())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The import flow did not reach its Import step.");
            var open = page.Locator("[data-testid=pi-flow-step][aria-current=step] [data-testid=pi-step-continue]");
            if (await open.CountAsync() > 0 && await open.First.IsEnabledAsync()) await open.First.ClickAsync();
            else await page.WaitForTimeoutAsync(300);
        }
    }

    /// <summary>A unique project name for one test (letters and digits only, as a folder name).</summary>
    public static string NewName(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];

    /// <summary>A Spec Kit project: one feature with a specification (two requirements), a plan, tasks and optionally a data model — no source code, no secrets.</summary>
    public static byte[] SpecificationArchive(string name, bool withDataModel = false)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{name}/{path}").Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            Add("specs/001-library-loans/spec.md", $"""
                # Feature Specification: Library loans ({name})

                ## User Scenarios & Testing

                ### User Story 1 - Register a loan (Priority: P1)

                A librarian registers a loan for a valid book number and member card.

                ## Requirements

                ### Functional Requirements

                - **FR-001**: The system MUST register a loan for a valid book number and member card.
                - **FR-002**: The system MUST list overdue loans for a member.
                """);
            Add("specs/001-library-loans/plan.md", """
                # Implementation Plan: Library loans

                **Language/Version**: C# / .NET 8 · **Primary Dependencies**: ASP.NET Core, Blazor WebAssembly · **Storage**: PostgreSQL
                """);
            Add("specs/001-library-loans/tasks.md", """
                # Tasks: Library loans

                - [x] T001 [US1] Register loan endpoint (FR-001)
                - [ ] T002 [US1] Overdue loan list (FR-002)
                """);
            // A data model whose Data Model Quality findings are known from its rules (pinned by DataModelSyntheticFindingsTests): five columns
            // have no type, "email", "phone" and "card_number" are sensitive without a classification and "member_id" looks like a foreign key
            // with no relationship — nine warnings.
            if (withDataModel) Add("specs/001-library-loans/data-model.md", """
                # Data Model: Library loans

                ## Table: member

                | Column | Type | Nullable | Description |
                |--------|------|----------|-------------|
                | id | uuid | no | Primary key |
                | name |  | no | Display name |
                | email | string | no | Contact address |
                | phone |  | yes | Contact phone |
                | card_number |  | no | Library card |

                ## Table: loan

                | Column | Type | Nullable | Description |
                |--------|------|----------|-------------|
                | id | uuid | no | Primary key |
                | member_id | uuid | no | Borrowing member |
                | book_number |  | no | Catalogue number |
                | due_date |  | no | Return date |
                """);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// The header context bar (2026-12-15: one «Prosjekt: X ▾» for every page) has <paramref name="name"/> chosen — the trigger's text, not
    /// merely an item in the menu (every project's name is in the menu).
    /// </summary>
    public static Task ExpectSelectedProjectAsync(IPage page, string name, float timeoutMs = 120000) =>
        Assertions.Expect(page.GetByTestId("context-bar-project-trigger")).ToHaveTextAsync(
            new System.Text.RegularExpressions.Regex(@":\s*" + System.Text.RegularExpressions.Regex.Escape(name) + @"\s*$"), new() { Timeout = timeoutMs });

    /// <summary>
    /// Imports <paramref name="archive"/> as <paramref name="name"/>, makes it the current project and confirms it after a reload (the selection is
    /// persisted by the server, not only held by this tab). Returns when <c>Current import</c> names exactly this project.
    /// </summary>
    /// <summary>
    /// Chooses the project's specification in the page's «Velg modul og spesifikasjon» picker, as a tester does: V8 (2026-11-26, user decision) a
    /// specification is never chosen by itself, not even the only one, and requirements, grouping and story requirements wait for the choice.
    /// Does nothing when one is already chosen.
    /// </summary>
    public static async Task ChooseSpecificationAsync(IPage page)
    {
        var current = page.GetByTestId("ssp-current");
        await current.WaitForAsync(new() { Timeout = 120000 });
        // A Spec Kit project offers its feature folders first («ssp-feature», labelled «Spesifikasjon»), then the documents inside a chosen
        // feature; a project without feature folders offers the documents directly («ssp-specification»).
        // 2026-12-13: a feature folder can have no spec.md of its own (M2LB AutorisasjonService «001-autorisasjon-initial»: plan, research and
        // contracts only); the picker then says «… har ingen egen spesifikasjon. Velg en annen spesifikasjon» and the next feature is chosen, as a
        // tester would. Before, the first feature stayed chosen and the helper waited for nothing.
        var deadline = DateTime.UtcNow.AddMinutes(2);
        var tried = new HashSet<string>(StringComparer.Ordinal);
        while (await current.GetAttributeAsync("data-state") != "chosen")
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"No specification could be chosen (picker state «{await current.GetAttributeAsync("data-state")}», tried {string.Join(", ", tried)}): {await current.InnerTextAsync()}");
            var noOwnSpecification = (await current.InnerTextAsync()).Contains("har ingen egen spesifikasjon", StringComparison.Ordinal);
            foreach (var testId in new[] { "ssp-feature", "ssp-specification" })
            {
                var select = page.GetByTestId(testId);
                if (await select.CountAsync() == 0 || !await select.IsEnabledAsync()) continue;
                var value = await select.InputValueAsync();
                if (value != "" && !(testId == "ssp-feature" && noOwnSpecification)) continue;
                if (value != "") tried.Add(value);
                var next = (await page.Locator($"[data-testid={testId}] option").EvaluateAllAsync<string[]>("os => os.map(o => o.value).filter(Boolean)"))
                    .FirstOrDefault(o => !tried.Contains(o));
                if (next is not null) { tried.Add(next); await select.SelectOptionAsync(next); break; }
            }
            await page.WaitForTimeoutAsync(500);
        }
    }

    public static async Task ImportAndUseAsync(IPage page, string name, byte[] archive)
    {
        var frontend = BrowserTestServers.FrontendUrl;
        await page.GotoAsync($"{frontend}/project-import?import=source", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
        var chooser = await OpenZipFormAsync(page);
        await chooser.SetInputFilesAsync(new FilePayload { Name = $"{name}.zip", MimeType = "application/zip", Buffer = archive });
        await page.GetByTestId("pi-preview").WaitForAsync(new() { Timeout = 120000 });
        var importAgain = page.GetByTestId("pi-duplicate-import-again");
        if (await importAgain.CountAsync() > 0) await importAgain.ClickAsync();
        // Step 2 (Import flow, 2026-12-09): with a project already imported, the page asks which project this ZIP belongs to: the test's project is
        // a new project, never a component of someone else's.
        await page.GetByTestId("pi-step-project").WaitForAsync(new() { Timeout = 60000 });
        var project = page.GetByTestId("pi-target-project");
        if (await project.CountAsync() > 0)
        {
            await project.SelectOptionAsync("new");
            await Assertions.Expect(page.GetByTestId("pi-choose-target")).ToHaveAttributeAsync("data-target", "NewApplication");
        }
        await ChooseNewApplicationAsync(page);
        await ContinueAsync(page, "2");
        await AnswerContentsAsync(page);
        await ContinueToImportAsync(page);
        await page.GetByTestId("pi-import").ClickAsync();
        var result = page.GetByTestId("pi-result");
        // A real 10 MB archive (M2LB) takes about 3 minutes alone and more on a busy machine: 10 minutes before it counts as hung.
        await result.WaitForAsync(new() { Timeout = 600000 });
        var outcome = await result.GetAttributeAsync("data-outcome");
        if (outcome is "failed" or "rejected")
            throw new InvalidOperationException($"Synthetic project {name} was not imported: {await result.InnerTextAsync()}");

        await page.GotoAsync($"{frontend}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
        // A package imported as another application becomes its current import at once (so it is not in "previously imported"); a package
        // added to the current application is shown from history. Either way the project must end up current and survive a reload.
        var use = page.Locator($"[data-testid=pi-previous-use][aria-label=\"Vis dokumentene i {name}\"]");
        var current = page.Locator("[data-testid=pi-current-name]", new() { HasTextString = name });
        await use.Or(current).First.WaitForAsync(new() { Timeout = 120000 });
        if (await current.CountAsync() == 0) await use.ClickAsync();
        await Assertions.Expect(page.GetByTestId("pi-current-name")).ToHaveTextAsync(name, new() { Timeout = 60000 });

        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("pi-current-name")).ToHaveTextAsync(name, new() { Timeout = 120000 });
        // The application the workspaces work on is this project (not only the current import of another application).
        var application = page.GetByTestId("pi-application-name");
        if (await application.CountAsync() > 0) await Assertions.Expect(application).ToHaveTextAsync(name);
    }
}
