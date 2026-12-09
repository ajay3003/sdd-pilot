using BirkNext.Integrations;
using BirkNext.ProjectImport;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Services.ProjectImport;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ProjectImportPage = BirkNext.Web.Pages.ProjectImport;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Import Project page: one archive chosen once; preview of documents and source; the import result keeps the two domains separate; one side
/// empty is neutral, never a red failure; a rejected archive activates nothing. Generic fixtures only.
/// </summary>
public sealed class ProjectImportPageTests : BunitContext
{
    private readonly Mock<IProjectImportApiService> _api = new();
    private readonly WorkspaceArtifactRepository _repository = new();
    private readonly Mock<IWorkspaceAutoSaveService> _autoSave = new();
    private ProjectImportPreview? _preview;
    private SourceUploadFailure? _previewFailure;
    private ProjectImportCommitResult? _commit;
    private int _previews;
    private FrontendAnalysisProfile? _profile = new() { Id = "dev", Name = "Dev" };

    public ProjectImportPageTests()
    {
        _api.Setup(a => a.PreviewAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => { _previews++; return (_preview, _previewFailure); });
        _api.Setup(a => a.CommitAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (_commit, (SourceUploadFailure?)null));
        _api.Setup(a => a.CommitWithProgressAsync(It.IsAny<Guid>(), It.IsAny<IProgress<ProjectImportCommitEvent>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (_commit, (SourceUploadFailure?)null));
        _autoSave.Setup(a => a.SaveNowAsync()).ReturnsAsync(true);
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(() => _profile is null ? new FrontendAnalysisContext() : new FrontendAnalysisContext { ActiveProfile = _profile });
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(_repository);
        Services.AddSingleton(new ProjectImportActivation(_repository));
        Services.AddSingleton(context.Object);
        Services.AddSingleton(_autoSave.Object);
        Services.AddSingleton(Mock.Of<ITechnologyCoverageApiService>());
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        Services.AddSingleton(Mock.Of<IFrontendAnalysisSettingsService>());
        Services.AddScoped<ProjectApplicabilityState>();
        Services.AddScoped<BirkNext.Web.Services.Operations.BackgroundOperationService>(_ => new BirkNext.Web.Services.Operations.BackgroundOperationService());
        Services.AddScoped<ProjectImportSession>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static readonly (string, string)[] Docs =
    [
        ("shop/.specify/memory/constitution.md", ProjectImportActivationTests.Constitution),
        ("shop/specs/001-cart/spec.md", ProjectImportActivationTests.Spec),
        ("shop/specs/001-cart/plan.md", ProjectImportActivationTests.Plan),
        ("shop/specs/001-cart/tasks.md", ProjectImportActivationTests.Tasks),
    ];

    private static ProjectImportPreview WithSource(ProjectImportPreview preview, params ProjectImportTechnology[] technologies) => preview with
    {
        Source = new ProjectImportSourceDetection { Detected = true, SourceFiles = 12, Technologies = [.. technologies] },
    };

    private IRenderedComponent<ProjectImportPage> ChooseArchive()
    {
        var cut = Render<ProjectImportPage>();
        ImportFormSteps.Upload(cut).UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "shop.zip"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=pi-preview], [data-testid=pi-failure]").Should().NotBeEmpty());
        return cut;
    }

    [Fact]
    public void InitialState_OffersOneArchiveForDocumentsSourceOrBoth()
    {
        var cut = Render<ProjectImportPage>();
        cut.Find("[data-testid=pi-start]").TextContent.Should().Contain("Ingen prosjekter er importert ennå").And.Contain("kildekode, prosjektdokumenter eller begge deler");
        cut.FindAll("[data-testid=pi-current]").Should().BeEmpty();

        cut.Find("[data-testid=pi-header-import]").Click();
        cut.Find("[data-testid=pi-choose]").TextContent.Should().Contain("Importer en ZIP");
        cut.FindAll("[data-testid=pi-contains]").Should().BeEmpty("2026-12-08: the ZIP first, its contents are confirmed after it is read");
        cut.Find("[data-testid=pi-choose] [data-testid=pi-source-only-note]");
        cut.Find("[data-testid=pi-choose-file]").GetAttribute("accept").Should().Be(".zip");
        cut.Find("[data-testid=pi-choose-file]").GetAttribute("aria-label").Should().Contain("Velg ZIP-filen");
    }

    [Fact]
    public void What_the_ZIP_contains_is_asked_after_it_is_read_and_offered_from_its_content_never_ticked()
    {
        // 2026-12-08 redesign: the content question comes after the ZIP (step 3), so the content can suggest roles — offered with «Use», never ticked.
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('a', 64), source: true, Docs),
            new ProjectImportTechnology("iac.terraform", "Terraform", "Cloud", true, 2), new ProjectImportTechnology("contract.openapi", "OpenAPI", "Contract", true, 1));
        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-flow]").GetAttribute("data-active").Should().Be("2", "2026-12-09: the flow opens at the first step to confirm");
        ImportFormSteps.ContinueToImport(cut);
        cut.Find("[data-testid=pi-flow]").GetAttribute("data-active").Should().Be("5", "nothing blocks: detect is the default answer");
        cut.Find("[data-testid=pi-zip-detect]").HasAttribute("checked").Should().BeTrue();
        cut.FindAll("[data-testid=pi-role-suggestion]").Select(s => s.GetAttribute("data-role")).Should().Equal(nameof(PackageEvidenceRole.Infrastructure), nameof(PackageEvidenceRole.Contracts));
        cut.Find($"[data-testid=pi-role-suggestion][data-role={PackageEvidenceRole.Infrastructure}]").GetAttribute("title").Should().Contain("Terraform");
        cut.FindAll("[data-testid=pi-zip-role]").Should().OnlyContain(r => !r.HasAttribute("checked"), "a suggestion is never ticked for the tester");

        cut.Find($"[data-testid=pi-role-suggestion][data-role={PackageEvidenceRole.Infrastructure}] [data-testid=pi-role-suggestion-use]").Click();
        cut.Find($"[data-testid=pi-zip-role][data-role={PackageEvidenceRole.Infrastructure}]").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=pi-zip-detect]").HasAttribute("checked").Should().BeFalse("a role and «detect» exclude each other");
        cut.FindAll("[data-testid=pi-role-suggestion]").Select(s => s.GetAttribute("data-role")).Should().Equal(nameof(PackageEvidenceRole.Contracts));

        // "Not sure" and a role exclude each other; no answer = the import waits.
        cut.Find("[data-testid=pi-zip-detect]").Change(true);
        cut.Find($"[data-testid=pi-zip-role][data-role={PackageEvidenceRole.Infrastructure}]").HasAttribute("checked").Should().BeFalse();
        cut.Find("[data-testid=pi-zip-detect]").Change(false);
        cut.Find("[data-testid=pi-import]").HasAttribute("disabled").Should().BeTrue("unticking the last answer makes the import wait");
        cut.Find("[data-testid=pi-flow]").GetAttribute("data-active").Should().Be("3");
        ImportRoleChoice.Answered([], detect: false).Should().BeFalse();
        ImportRoleChoice.Answered([], detect: true).Should().BeTrue();
        ImportRoleChoice.Answered([PackageEvidenceRole.Documentation], detect: false).Should().BeTrue();
    }

    [Fact]
    public void MixedArchive_PreviewShowsDocumentsAndSource_BeforeAnythingIsImported()
    {
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('a', 64), source: true, Docs),
            new ProjectImportTechnology("lang.csharp", "C#", "Language", true, 8), new ProjectImportTechnology("iac.terraform", "Terraform", "Cloud", true, 2));

        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-project-name]").TextContent.Should().Contain("shop").And.Contain("rotmappen");
        cut.FindAll("[data-testid=pi-role][data-state=Funnet]").Select(r => r.GetAttribute("data-role"))
            .Should().BeEquivalentTo(["Constitution", "Specification", "Plan", "Tasks"]);
        cut.Find("[data-testid=pi-role][data-role=DataModel]").TextContent.Should().Contain("Ikke funnet").And.Contain("Valgfri");
        cut.Find("[data-testid=pi-source-status]").TextContent.Should().Contain("Kildekode funnet");
        cut.FindAll("[data-testid=pi-technology]").Select(t => t.TextContent).Should().Contain(["C#", "Terraform"]);
        _repository.SddLifecycle.ProjectImports.Should().BeEmpty("the preview activates nothing");
        _api.Verify(a => a.CommitWithProgressAsync(It.IsAny<Guid>(), It.IsAny<IProgress<ProjectImportCommitEvent>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void MixedImport_ResultShowsBothDomains_WithOneProvenance_AndLinksToEach()
    {
        var snapshot = Guid.NewGuid();
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('a', 64), source: true, Docs));
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, snapshot);
        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-result]"));
        cut.Find("[data-testid=pi-result]").GetAttribute("data-outcome").Should().Be(nameof(ProjectImportOutcome.Imported));
        cut.Find("[data-testid=pi-artifacts]").GetAttribute("data-has-artifacts").Should().Be("true");
        cut.Find("[data-testid=pi-source]").GetAttribute("data-state").Should().Be("Created");
        cut.Find("[data-testid=pi-snapshot-id]").TextContent.Should().Be(snapshot.ToString()[..8]);
        cut.Find("[data-testid=pi-import-id]").TextContent.Should().Be(_preview.ImportId);
        cut.Find("[data-testid=pi-result]").TextContent.Should().Contain("ingenting er gjennomgått eller testet ennå");
        cut.Find("[data-testid=pi-open-source]").GetAttribute("href").Should().Be($"source-analysis?snapshot={snapshot:D}", "the exact snapshot is linked by id");
        cut.Find("[data-testid=pi-open-documents]").GetAttribute("href").Should().Be("constitution-explorer");
        cut.Find("[data-testid=pi-target]").TextContent.Should().Contain("Valgt").And.Contain("Det eier eller endrer ikke kildeanalysen");
        cut.Find("[data-testid=pi-open-documents]").TextContent.Should().Be("Gå gjennom dokumentene i Constitution Explorer");
        _previews.Should().Be(1, "the archive is uploaded once");
        _repository.SddLifecycle.ProjectImports.Single().SourceSnapshotId.Should().Be(snapshot);
        _autoSave.Verify(a => a.SaveNowAsync(), Times.Once);
    }

    [Fact]
    public void CommitShowsLiveStageAndIndeterminateProgressUntilTheServerCompletes()
    {
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('a', 64), source: true, Docs));
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid());
        var response = new TaskCompletionSource<(ProjectImportCommitResult? Result, SourceUploadFailure? Error)>();
        _api.Setup(a => a.CommitWithProgressAsync(It.IsAny<Guid>(), It.IsAny<IProgress<ProjectImportCommitEvent>?>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IProgress<ProjectImportCommitEvent>?, CancellationToken>((_, progress, _) => progress?.Report(new ProjectImportCommitEvent
            {
                Kind = ProjectImportCommitEventKind.Progress, Sequence = 3, StageNumber = 3, StageCount = 17, Stage = "Analyzing source architecture",
                Detail = "Building component and dependency evidence.",
            }))
            .Returns(response.Task);
        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-progress]").Should().NotBeNull());
        cut.Find("[data-testid=pi-progress] progress").HasAttribute("value").Should().BeFalse("an active analysis has no truthful percentage");
        cut.Find("[data-testid=pi-status]").TextContent.Should().Contain("Analyzing source architecture");
        cut.Find("[data-testid=pi-stage-detail]").TextContent.Should().Contain("component and dependency evidence");
        cut.Find("[data-testid=pi-stage-count]").TextContent.Should().Contain("trinn 3 av 17");
        cut.Find("[data-testid=pi-elapsed]").TextContent.Should().Contain("Tid brukt:");
        cut.FindAll("[data-testid=pi-result]").Should().BeEmpty("backend completion has not arrived");

        response.SetResult((_commit, null));

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-result]").Should().NotBeNull());
    }

    [Fact]
    public void CommitFailureLeavesTheStagedPreviewRetryableAndShowsCorrelation()
    {
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('b', 64), source: true, Docs));
        _api.SetupSequence(a => a.CommitWithProgressAsync(It.IsAny<Guid>(), It.IsAny<IProgress<ProjectImportCommitEvent>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null, new SourceUploadFailure("PROJECT_IMPORT_FAILED", "Analyzing source architecture", "The import could not be completed.", CorrelationId: "trace-safe-123")))
            .ReturnsAsync((ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid()), (SourceUploadFailure?)null));
        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-commit-failure]").Should().NotBeNull());
        cut.Find("[data-testid=pi-commit-failure]").TextContent.Should().Contain("trace-safe-123").And.Contain("brukes et ferdig øyeblikksbilde om igjen");
        cut.Find("[data-testid=pi-import]").TextContent.Should().Contain("Prøv importen på nytt");
        _repository.SddLifecycle.ProjectImports.Should().BeEmpty("a failed commit result does not activate a partial workspace");

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-result]").Should().NotBeNull());
        _previews.Should().Be(1, "retry reuses the staged archive");
    }

    [Fact]
    public void DocumentsOnly_SourceIsNeutral_NotAFailure()
    {
        _preview = ProjectImportActivationTests.Preview(new string('b', 64), source: false, Docs);
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.NotDetected);
        var cut = ChooseArchive();
        cut.Find("[data-testid=pi-source-status]").TextContent.Should().Contain("Ingen kildekode funnet");

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-result]"));
        cut.Find("[data-testid=pi-result]").GetAttribute("data-outcome").Should().Be(nameof(ProjectImportOutcome.Imported));
        cut.Find("[data-testid=pi-source] .pi-badge").ClassList.Should().Contain("pi-badge-neutral");
        cut.FindAll(".pi-tone-rejected, [role=alert]").Should().BeEmpty("one empty side is never a red failure");
    }

    [Fact]
    public void SourceOnly_ArtifactsAreNeutral_AndSourceAnalysisIsTheNextStep()
    {
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('c', 64), source: true));
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid());
        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-result]"));
        cut.Find("[data-testid=pi-artifacts-none]").TextContent.Should().Contain("Fant ingen støttede prosjektdokumenter");
        cut.Find("[data-testid=pi-artifacts-none] .ui-tag").ClassList.Should().Contain("ui-color-neutral");
        cut.Find("[data-testid=pi-open-source]").ClassList.Should().Contain("ui-btn-primary");
        cut.FindAll(".pi-tone-rejected").Should().BeEmpty();
    }

    [Fact]
    public void AmbiguousRole_IsImportedWithNotes_AndTheSourceStillSucceeds()
    {
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('d', 64), source: true,
            ("a/spec.md", ProjectImportActivationTests.Spec), ("b/spec.md", ProjectImportActivationTests.Spec.Replace("Cart", "Checkout"))));
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid());
        var cut = ChooseArchive();
        cut.Find("[data-testid=pi-role][data-role=Specification]").GetAttribute("data-state").Should().Be("2 kandidater");

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-result]"));
        cut.Find("[data-testid=pi-result]").GetAttribute("data-outcome").Should().Be(nameof(ProjectImportOutcome.ImportedWithNotes));
        cut.Find("[data-testid=pi-notes]").TextContent.Should().Contain("Spesifikasjon").And.Contain("alle tas vare på");
        cut.Find("[data-testid=pi-source]").GetAttribute("data-state").Should().Be("Created");
    }

    [Fact]
    public void SelectedTargetEnvironment_IsRead_EvenWhenTheReviewContextFails()
    {
        // The review context also checks the authenticated session and the profile; its failure must not make a selected environment
        // read as none. The canonical environment settings decide.
        var failing = new Mock<IFrontendAnalysisContextFactory>();
        failing.Setup(c => c.GetActiveContextAsync()).ThrowsAsync(new HttpRequestException("session status unavailable"));
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(s => s.ActiveProfile).Returns(new FrontendAnalysisProfile { Id = "dev", Name = "Development" });
        settings.SetupGet(s => s.Settings).Returns(new FrontendAnalysisSettings { ActiveProfileId = "dev" });
        Services.AddSingleton(failing.Object);
        Services.AddSingleton(settings.Object);
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('f', 64), source: true, Docs));
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid());

        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-target]").GetAttribute("data-state").Should().Be("selected");
        cut.Find("[data-testid=pi-target]").TextContent.Should().Contain("Valgt: Development").And.NotContain("Ikke valgt");
    }

    [Fact]
    public void StoredButUnresolvableTargetEnvironment_IsUnavailable_NotNone()
    {
        _profile = null;
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(s => s.Settings).Returns(new FrontendAnalysisSettings { ActiveProfileId = "deleted-env" });
        Services.AddSingleton(settings.Object);
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('9', 64), source: true, Docs));

        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-target]").GetAttribute("data-state").Should().Be("unavailable");
        cut.Find("[data-testid=pi-target]").TextContent.Should().Contain("Ikke tilgjengelig").And.Contain("kunne ikke lastes");
    }

    [Fact]
    public void NoTargetEnvironment_MixedImport_CreatesTheSourceSnapshot_AndTheTargetIsOnlyRuntimeContext()
    {
        _profile = null;
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('e', 64), source: true, Docs));
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid());
        var cut = ChooseArchive();
        cut.Find("[data-testid=pi-source-status]").TextContent.Should().Contain("Kildekode funnet").And.Contain("en ny kildeanalyse lages").And.NotContain("Target");
        cut.Find("[data-testid=pi-target]").TextContent.Should().Contain("Ikke valgt").And.Contain("Trengs bare for kjøringer");
        cut.FindAll("[data-testid=pi-select-target]").Should().BeEmpty("a Target Environment is not a prerequisite of the import");

        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-source]").GetAttribute("data-state").Should().Be("Created"));
        cut.FindAll("[data-testid=pi-retry-source]").Should().BeEmpty("no retry is needed because a target is absent");
        cut.FindAll("[data-testid=pi-notes] li").Select(n => n.TextContent).Should().NotContain(n => n.Contains("Target Environment"));
        cut.Find("[data-testid=pi-target]").TextContent.Should().Contain("Ikke valgt");
        _repository.SddLifecycle.ProjectImports.Single().SourceState.Should().Be("Created");
        _api.Verify(a => a.CommitWithProgressAsync(_preview.StagingId, It.IsAny<IProgress<ProjectImportCommitEvent>?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void GenuineSourceFailure_OffersARetryFromTheStagedArchive_WithoutReupload()
    {
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('9', 64), source: true, Docs));
        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Failed) with
        {
            Source = new ProjectImportSourceResult { State = ProjectImportSourceState.Failed, Code = "SOURCE_SNAPSHOT_SAVE_FAILED", Message = "The source snapshot could not be saved.", CanRetry = true },
            StagedUntil = DateTimeOffset.UtcNow.AddMinutes(30),
        };
        var cut = ChooseArchive();
        cut.Find("[data-testid=pi-import]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-retry-source]"));
        cut.Find("[data-testid=pi-result]").GetAttribute("data-outcome").Should().Be(nameof(ProjectImportOutcome.ImportedWithNotes));
        _repository.SddLifecycle.ProjectImports.Single().SourceState.Should().Be("Failed");

        _commit = ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid());
        cut.Find("[data-testid=pi-retry-source]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=pi-source]").GetAttribute("data-state").Should().Be("Created"));
        _previews.Should().Be(1, "the retry uses the staged archive");
        _repository.SddLifecycle.ProjectImports.Single().SourceState.Should().Be("Created");
    }

    [Fact]
    public void RejectedArchive_ShowsTheStructuredReason_AndActivatesNothing()
    {
        _previewFailure = new SourceUploadFailure("ARCHIVE_PATH_TRAVERSAL", "validation", "Archive entry escapes the project root: ../x.cs.", "../x.cs");

        var cut = ChooseArchive();

        var failure = cut.Find("[data-testid=pi-failure]");
        failure.GetAttribute("data-code").Should().Be("ARCHIVE_PATH_TRAVERSAL");
        failure.GetAttribute("role").Should().Be("alert");
        failure.TextContent.Should().Contain("Arkivet ble avvist").And.Contain("Ingenting ble importert");
        _repository.SddLifecycle.ProjectImports.Should().BeEmpty();
        _api.Verify(a => a.CommitWithProgressAsync(It.IsAny<Guid>(), It.IsAny<IProgress<ProjectImportCommitEvent>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void ArchiveWithNothingSupported_IsNeutral_AndCannotBeImported()
    {
        _preview = ProjectImportActivationTests.Preview(new string('f', 64), source: false, ("README.md", "# Readme\n\nNotes."));

        var cut = ChooseArchive();

        cut.Find("[data-testid=pi-nothing]").TextContent.Should().Contain("Ingenting å importere");
        cut.Find("[data-testid=pi-import]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void CurrentImport_IsShownWithProvenance_AndCanBeClosed()
    {
        _preview = WithSource(ProjectImportActivationTests.Preview(new string('9', 64), source: true, Docs));
        new ProjectImportActivation(_repository).Activate(_preview, ProjectImportArtifactDiscovery.From(_preview),
            ProjectImportActivationTests.Commit(_preview, ProjectImportSourceState.Created, Guid.NewGuid()));

        var cut = Render<ProjectImportPage>();

        cut.Find("[data-testid=pi-current-name]").TextContent.Should().Be("shop");
        cut.Find("[data-testid=pi-current-fingerprint]").TextContent.Should().Be(new string('9', 12));
        cut.Find("[data-testid=pi-current-source-status]").TextContent.Should().Be("Tilgjengelig", "the snapshot id is technical detail");
        cut.Find("[data-testid=pi-current-source]").TextContent.Should().NotContain("Øyeblikksbilde ");
        cut.Find("[data-testid=pi-current-snapshot]").TextContent.Should().StartWith("Kildeanalyse ");
        cut.Find("[data-testid=pi-close]").TextContent.Should().Be("Fjern gjeldende import");
        cut.Find("[data-testid=pi-close-help]").TextContent.Should().Contain("Importerte data finnes fortsatt i historikken").And.Contain("ingenting slettes");
        var importId = _repository.SddLifecycle.CurrentProjectImportId;
        cut.Find("[data-testid=pi-close]").Click();
        _repository.SddLifecycle.CurrentProjectImportId.Should().BeNull();
        _repository.SddLifecycle.ProjectImports.Should().ContainSingle(i => i.ImportId == importId, "clearing deletes nothing: the import stays in history");
        _repository.SddLifecycle.Revisions.Should().Contain(r => r.ProjectImportId == importId);
        cut.FindAll("[data-testid=pi-current]").Should().BeEmpty();
        cut.Find("[data-testid=pi-start]");
        cut.Find("[data-testid=pi-header-import]").Click();
        _repository.SddLifecycle.Applications.Should().Contain(a => a.Name == "shop", "the application itself was not cleared");
    }
}
