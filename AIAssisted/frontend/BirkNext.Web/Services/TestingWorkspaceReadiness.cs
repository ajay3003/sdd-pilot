using BirkNext.Readiness;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (ReadinessPage migration — remaining pages): the prerequisites of the Manual and Technical Testing action pages (Testplaner,
/// Planlegg og klargjør, Finn og forstå, Gjennomfør, Testgjennomføring, Utviklertestgjennomgang) as facts for the shared ReadinessEngine, in
/// Norwegian. The page renders them through the kit ReadinessPage (one pill + one card), so no page builds its own «forutsetninger» list or
/// «neste steg» box. Blocker = the action cannot start; Limit = it runs with less; Ok = in order.
/// </summary>
public static class TestingWorkspaceReadiness
{
    public const string ProjectHref = "/project-import";
    public const string AzureDevOpsHref = "/admin/system-settings?section=azure-devops";
    public const string TargetEnvironmentsHref = "/admin/system-settings?section=target-environments";
    public const string TestDataHref = "/test-data";
    /// <summary>The card's fix that opens the header context bar's environment menu (Target Environments where no bar listens).</summary>
    public const string ChooseEnvironmentAction = HeadlessE2ePresentation.ChooseEnvironmentAction;
    public const string Area = "Testarbeid";
    public const string CardGuideHref = "/user-guide#klarhet";

    /// <summary>The project is chosen in the header's context bar (everything on the page belongs to it).</summary>
    public static ReadinessFact Project(string? projectKey, string? projectName) => projectKey is null
        ? ReadinessFact.Blocker(ReadinessAreas.Scope, "Prosjekt valgt", null, new("Velg prosjekt", ProjectHref))
            with { Tip = "Velg prosjektet i toppen av siden, eller importer det under Prosjektkilder." }
        : ReadinessFact.Ok(ReadinessAreas.Scope, "Prosjekt valgt", projectName ?? projectKey);

    /// <summary>The project's testplans could be read (and the tester may change them).</summary>
    public static ReadinessFact Plans(bool read, bool canWrite) =>
        !read ? ReadinessFact.Blocker(Area, "Testplanene er lest", "kunne ikke hentes") with { Tip = "Prøv igjen. Feilen står over listen." }
        : !canWrite ? ReadinessFact.Limit(Area, "Tilgang til å endre testplaner", "bare lesetilgang") with { Tip = "Du kan se testplanene, men ikke opprette, endre eller overføre dem." }
        : ReadinessFact.Ok(Area, "Tilgang til å endre testplaner");

    /// <summary>A testplan is chosen (Planlegg og klargjør, Gjennomfør, Testgjennomføring).</summary>
    public static ReadinessFact PlanChosen(string? planName, string plansHref) => planName is null
        ? ReadinessFact.Blocker(Area, "Testplan valgt", null, new("Velg testplan", plansHref))
        : ReadinessFact.Ok(Area, "Testplan valgt", planName);

    /// <summary>The testplan has test cases (Blocker: nothing to prepare or run).</summary>
    public static ReadinessFact Cases(int count, string? newCaseHref = null) => count == 0
        ? ReadinessFact.Blocker(Area, "Testplanen har testtilfeller", "ingen ennå", newCaseHref is null ? null : new("Nytt testtilfelle", newCaseHref))
        : ReadinessFact.Ok(Area, "Testplanen har testtilfeller", $"{count}");

    /// <summary>Every case has steps and an expected result (Limit: the cases without run with less).</summary>
    public static ReadinessFact CasesComplete(int incomplete) => incomplete > 0
        ? ReadinessFact.Limit(Area, "Steg og forventet resultat", $"{incomplete} testtilfeller mangler") with { Tip = "Åpne testtilfellet og fyll inn stegene og forventet resultat." }
        : ReadinessFact.Ok(Area, "Steg og forventet resultat");

    /// <summary>Test data is linked (Limit: the tester finds the data by hand).</summary>
    public static ReadinessFact TestData(int withoutData) => withoutData > 0
        ? ReadinessFact.Limit(Area, "Testdata knyttet til", $"{withoutData} testtilfeller uten", new("Åpne Test Data", TestDataHref))
        : ReadinessFact.Ok(Area, "Testdata knyttet til");

    /// <summary>The testplan is approved for running (Blocker for Start kjøring).</summary>
    public static ReadinessFact Approved(bool approved, string? planHref) => approved
        ? ReadinessFact.Ok(Area, "Godkjent for kjøring")
        : ReadinessFact.Blocker(Area, "Godkjent for kjøring", "ikke godkjent ennå", planHref is null ? null : new("Åpne Planlegg og klargjør", planHref))
            with { Tip = "Godkjenn testplanen i Planlegg og klargjør før du starter en kjøring." };

    /// <summary>The project's sources are imported (Finn og forstå reads the analysed specifications).</summary>
    public static ReadinessFact SourcesImported(bool imported) => imported
        ? ReadinessFact.Ok(ReadinessAreas.Sources, "Kilder importert")
        : ReadinessFact.Blocker(ReadinessAreas.Sources, "Kilder importert", "ingen analyserte kilder", new("Åpne Prosjektkilder", ProjectHref));

    /// <summary>Azure DevOps is connected (Blocker only for the transfer; a file export needs nothing).</summary>
    public static ReadinessFact AzureDevOps(bool? connected) => connected switch
    {
        true => ReadinessFact.Ok("Azure DevOps", "Azure DevOps tilkoblet"),
        false => ReadinessFact.Limit("Azure DevOps", "Azure DevOps tilkoblet", "bare eksport til fil", new("Åpne Azure DevOps", AzureDevOpsHref))
            with { Tip = "Overføring til Azure DevOps trenger tilkoblingen i Systeminnstillinger. Eksport til fil virker uten." },
        null => ReadinessFact.Info("Azure DevOps", "Azure DevOps", "sjekkes når du overfører"),
    };

    /// <summary>Technical Testing: a QA test environment is active in the header (runs are only against QA; never production). A Limit on pages
    /// that prepare (nothing runs there); the run pages make it a Blocker.</summary>
    public static ReadinessFact Environment(FrontendAnalysisProfile? active, bool blocks = false)
    {
        const string title = "QA-miljø valgt";
        var fix = new ReadinessFix("Velg i toppen", ActionId: ChooseEnvironmentAction);
        if (active is null)
            return (blocks ? ReadinessFact.Blocker(ReadinessAreas.Target, title, "ingen valgt", fix) : ReadinessFact.Limit(ReadinessAreas.Target, title, "ingen valgt", fix))
                with { Tip = "Velg et QA-miljø i «Testmiljø»-menyen øverst på siden. Produksjon kan aldri velges." };
        if (active.EnvironmentType != FrontendEnvironmentType.QA)
            return (blocks ? ReadinessFact.Blocker(ReadinessAreas.Target, title, $"aktivt er {active.Name}", fix) : ReadinessFact.Limit(ReadinessAreas.Target, title, $"aktivt er {active.Name}", fix))
                with { Tip = "Tekniske tester kjøres bare mot QA. Velg et QA-miljø i «Testmiljø»-menyen øverst på siden." };
        return ReadinessFact.Ok(ReadinessAreas.Target, title, active.Name);
    }

    /// <summary>The active Target Environment of this browser (read only; chosen in the header's context bar).</summary>
    public static async Task<FrontendAnalysisProfile?> ActiveProfileAsync(IServiceProvider services, Microsoft.JSInterop.IJSRuntime js)
    {
        if (services.GetService(typeof(IFrontendAnalysisSettingsService)) is not IFrontendAnalysisSettingsService settings) return null;
        try { if (!settings.IsLoaded) await settings.LoadAsync(js); }
        catch (Exception e) when (e is InvalidOperationException or Microsoft.JSInterop.JSException) { return null; }
        return settings.ActiveProfile;
    }

    /// <summary>The card's «Velg i toppen»: opens the header context bar's environment menu (Target Environments where no bar listens).</summary>
    public static async Task FixAsync(ReadinessNeed need, IServiceProvider services, Microsoft.AspNetCore.Components.NavigationManager nav)
    {
        if (need.FixAction != ChooseEnvironmentAction) return;
        if (services.GetService(typeof(ContextBarRequests)) is ContextBarRequests { HasListener: true } bar) await bar.OpenEnvironmentMenuAsync();
        else nav.NavigateTo(TargetEnvironmentsHref);
    }

    /// <summary>The evaluation with the page's Norwegian lines (the card lists every limit).</summary>
    public static ReadinessReport Report(IEnumerable<ReadinessFact> facts, string readyNb, bool loading = false)
    {
        var list = facts.ToList();
        var limits = list.Count(f => f.Kind == ReadinessFactKind.Limit);
        return ReadinessReport.Evaluate(list, loading: loading)
            .WithNorwegianLines(readyNb, limits == 1 ? "1 punkt å se på" : $"{limits} punkter å se på");
    }

    /// <summary>While the page reads its data.</summary>
    public static ReadinessReport Checking(string line = "Sjekker …") => ReadinessReport.Checking(line);
}
