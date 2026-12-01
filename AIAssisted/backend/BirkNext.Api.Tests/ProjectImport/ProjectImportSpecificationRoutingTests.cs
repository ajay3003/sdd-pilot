using BirkNext.Api.Data;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.ProjectImport;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.Specifications.OpenSpec;
using BirkNext.Api.Tests.Services.Specifications;
using BirkNext.Specifications;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using static BirkNext.Api.Tests.ProjectImport.ProjectImportServiceTests;

namespace BirkNext.Api.Tests.ProjectImport;

/// <summary>C08 (2026-11-27): the Project Import entry point (Preview → Commit of a real ZIP) asks the router, which follows the application's
/// configured format; the same archive is processed by Spec Kit when the application was not switched.</summary>
public sealed class ProjectImportSpecificationRoutingTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly ProjectImportStagingStore _staging = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pisr-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private SpecificationFormatSettingsStore Settings => new(Path.Combine(_dir, "format"));
    private OpenSpecSourceModelStore Models => new(Path.Combine(_dir, "models"));

    private ProjectImportService Service()
    {
        var sources = new Mock<IReviewSourceEvidenceProvider>();
        sources.SetupGet(s => s.SourceAnalysisEnabled).Returns(true);
        var store = new IqrSourceStore(_db);
        var catalogs = new SpecificationCatalogService(_db);
        var router = new SpecificationProcessingRouter(Settings, catalogs, new OpenSpecProcessingRoute(catalogs, Models));
        return new ProjectImportService(store, _staging, sources.Object, NullLogger<ProjectImportService>.Instance, catalogs: catalogs, baselines: new SourceBaselineService(_db, store),
            specificationRouter: router);
    }

    private static byte[] Archive(string root) => Zip([.. OpenSpecFixture.Documents($"{root}/").Select(d => (d.Path, d.Content)),
        ($"{root}/src/Demo.Api/Demo.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"),
        ($"{root}/src/Demo.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build(); app.Run();")]);

    [Fact]
    public async Task An_application_configured_as_OpenSpec_is_captured_by_the_OpenSpec_route_at_import()
    {
        var service = Service();
        var preview = service.Preview("demo.zip", Archive("demo")).Preview!;
        var options = (await service.ApplicationOptionsAsync(preview.StagingId, default))!;
        Settings.Save(options.ArchiveKey, SpecificationFormat.OpenSpec, "admin", DateTimeOffset.UtcNow);
        var commit = (await service.CommitAsync(preview.StagingId))!;
        commit.Source.SnapshotId.Should().NotBeNull();
        var catalog = await new SpecificationCatalogService(_db).CurrentAsync(SpecificationCatalogService.ProjectKeyOf(preview.ImportId), default);
        catalog.Should().NotBeNull();
        SpecificationFormatMarker.IsOpenSpec(catalog!.Fingerprint).Should().BeTrue();
        catalog.Requirements.Should().HaveCount(5).And.OnlyContain(r => SpecificationFormatMarker.IsGeneratedOpenSpecKey(r.RequirementId));
        var model = Models.Find(catalog.ProjectKey, catalog.Fingerprint)!;
        model.ApplicationKey.Should().Be(options.ArchiveKey);
        model.SchemaName.Should().Be("spec-driven", "openspec/config.yaml is read from the import's configuration files, as text");
        model.ActiveChanges.Should().HaveCount(2);
        // I1 (2026-12-01): the import result says how the specification was read.
        commit.Specification.Should().NotBeNull();
        commit.Specification!.IsOpenSpec.Should().BeTrue();
        commit.Specification.Requirements.Should().Be(5);
        commit.Specification.Problem.Should().BeNull();
    }

    [Fact]
    public async Task I1_an_OpenSpec_import_without_an_openspec_folder_says_why_nothing_was_read()
    {
        var service = Service();
        var bytes = Zip([("demo/README.md", "# Demo\nNo OpenSpec here."), ("demo/specs/001-login/spec.md", "# Feature\n\n- **FR-001**: The system MUST log in."),
            ("demo/src/Demo.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build(); app.Run();")]);
        var preview = service.Preview("demo.zip", bytes).Preview!;
        var options = (await service.ApplicationOptionsAsync(preview.StagingId, default))!;
        Settings.Save(options.ArchiveKey, SpecificationFormat.OpenSpec, "admin", DateTimeOffset.UtcNow);
        var commit = (await service.CommitAsync(preview.StagingId))!;
        commit.Specification.Should().NotBeNull();
        commit.Specification!.IsOpenSpec.Should().BeTrue();
        commit.Specification.ProblemCode.Should().Be("OPENSPEC_ROOT_MISSING");
        commit.Specification.Problem.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>2026-12-01: an application whose stored format is Spec Kit keeps Spec Kit; detection never overrides a stored format silently —
    /// the import page (commit gate) asks first, and a commit without the gate uses the stored format exactly as before.</summary>
    [Fact]
    public async Task An_application_stored_as_SpecKit_is_processed_by_Spec_Kit_and_the_detected_OpenSpec_waits_for_a_choice()
    {
        var service = Service();
        var preview = service.Preview("demo.zip", Archive("demo")).Preview!;
        var key = (await service.ApplicationOptionsAsync(preview.StagingId, default))!.ArchiveKey;
        Settings.Save(key, SpecificationFormat.SpecKit, "admin", DateTimeOffset.UtcNow);
        var options = (await service.FormatOptionsAsync(preview.StagingId, default))!;
        options.Detection.Kind.Should().Be(SpecificationFormatDetectionKind.OpenSpec);
        (options.Stored, options.Proposed, options.ChoiceRequired).Should().Be((SpecificationFormat.SpecKit, SpecificationFormat.SpecKit, true));
        (await service.FormatBlockAsync(preview.StagingId, default))!.Code.Should().Be(ProjectImportService.FormatChoiceRequiredCode);

        await service.CommitAsync(preview.StagingId);
        var catalog = await new SpecificationCatalogService(_db).CurrentAsync(SpecificationCatalogService.ProjectKeyOf(preview.ImportId), default);
        // Spec Kit's classifier decides what (if anything) is a specification here, exactly as before; the catalog is never OpenSpec-marked.
        if (catalog is not null) SpecificationFormatMarker.IsOpenSpec(catalog.Fingerprint).Should().BeFalse();
        var direct = SpecificationCatalogService.Read(OpenSpecFixture.Documents("demo/"));
        (catalog?.Requirements.Count ?? 0).Should().Be(direct.Entries.Count, "the Spec Kit route reads it exactly as SpecificationCatalogService.Read does");
        Directory.Exists(Path.Combine(_dir, "models")).Should().BeFalse("the OpenSpec route was not invoked");
        Settings.FormatOf(key).Format.Should().Be(SpecificationFormat.SpecKit, "nothing was chosen, so the stored format is unchanged");
    }

    [Fact]
    public async Task A_new_OpenSpec_application_is_read_as_OpenSpec_on_its_first_import_and_the_format_is_stored()
    {
        var service = Service();
        var preview = service.Preview("demo.zip", Archive("demo")).Preview!;
        var options = (await service.FormatOptionsAsync(preview.StagingId, default))!;
        options.Detection.Kind.Should().Be(SpecificationFormatDetectionKind.OpenSpec);
        options.Detection.OpenSpecRoots.Should().Equal("demo/openspec");
        options.Detection.Capabilities.Should().Be(2);
        (options.Stored, options.Proposed, options.ChoiceRequired).Should().Be(((SpecificationFormat?)null, SpecificationFormat.OpenSpec, false));
        (await service.FormatBlockAsync(preview.StagingId, default)).Should().BeNull();

        var commit = (await service.CommitAsync(preview.StagingId))!;
        commit.Specification!.IsOpenSpec.Should().BeTrue("one import, no switch in System Settings first");
        commit.Specification.FormatRecorded.Should().Be("OpenSpec");
        var stored = Settings.FormatOf(options.ApplicationKey);
        stored.Explicit.Should().NotBeNull();
        (stored.Format, stored.Explicit!.UpdatedBy).Should().Be((SpecificationFormat.OpenSpec, "Prosjektimport (oppdaget format)"));
    }

    [Fact]
    public async Task An_archive_with_both_formats_waits_for_an_explicit_choice_and_the_choice_is_stored_with_its_actor()
    {
        var service = Service();
        var bytes = Zip([.. OpenSpecFixture.Documents("both/").Select(d => (d.Path, d.Content)),
            ("both/specs/001-login/spec.md", "# Feature\n\n- **FR-001**: The system MUST log in."),
            ("both/src/Demo.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build(); app.Run();")]);
        var preview = service.Preview("both.zip", bytes).Preview!;
        var options = (await service.FormatOptionsAsync(preview.StagingId, default))!;
        (options.Detection.Kind, options.Proposed, options.ChoiceRequired).Should().Be((SpecificationFormatDetectionKind.Both, (SpecificationFormat?)null, true));
        (await service.FormatBlockAsync(preview.StagingId, default)).Should().NotBeNull("nothing is guessed");

        var chosen = (await service.ChooseFormatAsync(preview.StagingId, new(SpecificationFormat.OpenSpec), "tester", default))!;
        chosen.ChoiceRequired.Should().BeFalse();
        (await service.FormatBlockAsync(preview.StagingId, default)).Should().BeNull();
        var commit = (await service.CommitAsync(preview.StagingId))!;
        commit.Specification!.IsOpenSpec.Should().BeTrue();
        Settings.FormatOf(options.ApplicationKey).Explicit!.UpdatedBy.Should().Be("Prosjektimport (tester)");
    }

    [Fact]
    public async Task Reading_a_new_version_in_another_format_than_the_stored_one_needs_a_confirmation_and_is_recorded_in_the_history()
    {
        var service = Service();
        var preview = service.Preview("demo.zip", Archive("demo")).Preview!;
        var key = (await service.ApplicationOptionsAsync(preview.StagingId, default))!.ArchiveKey;
        Settings.Save(key, SpecificationFormat.OpenSpec, "admin", DateTimeOffset.UtcNow);
        var unconfirmed = (await service.ChooseFormatAsync(preview.StagingId, new(SpecificationFormat.SpecKit), "tester", default))!;
        unconfirmed.ChoiceRequired.Should().BeTrue("a flip would give every scenario a new identity");
        unconfirmed.Reason.Should().Contain("nye identiteter");
        (await service.FormatBlockAsync(preview.StagingId, default)).Should().NotBeNull();

        (await service.ChooseFormatAsync(preview.StagingId, new(SpecificationFormat.SpecKit, ConfirmChange: true), "tester", default))!.ChoiceRequired.Should().BeFalse();
        var commit = (await service.CommitAsync(preview.StagingId))!;
        commit.Specification!.IsOpenSpec.Should().BeFalse();
        Settings.FormatOf(key).Format.Should().Be(SpecificationFormat.SpecKit);
        Settings.Read().History.Where(h => h.ApplicationKey == key).Select(h => (h.From, h.To, h.By)).Should().Equal(
            (SpecificationFormat.SpecKit, SpecificationFormat.OpenSpec, "admin"), (SpecificationFormat.OpenSpec, SpecificationFormat.SpecKit, "Prosjektimport (tester)"));
    }

    [Fact]
    public async Task An_archive_without_any_specification_needs_no_choice_and_stores_nothing()
    {
        var service = Service();
        var preview = service.Preview("plain.zip", Zip([("plain/README.md", "# Plain"), ("plain/src/Demo.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build(); app.Run();")])).Preview!;
        var options = (await service.FormatOptionsAsync(preview.StagingId, default))!;
        (options.Detection.Kind, options.ChoiceRequired, options.Proposed).Should().Be((SpecificationFormatDetectionKind.None, false, (SpecificationFormat?)null));
        await service.CommitAsync(preview.StagingId);
        Settings.FormatOf(options.ApplicationKey).Explicit.Should().BeNull();
    }

    [Theory]
    [InlineData("specs/001-login/spec.md", SpecificationFormatDetectionKind.SpecKit)]
    [InlineData("M/specs/001-login/spec.md", SpecificationFormatDetectionKind.SpecKit)]
    [InlineData("openspec/specs/auth/spec.md", SpecificationFormatDetectionKind.OpenSpec)]
    [InlineData("M/openspec/project.md", SpecificationFormatDetectionKind.OpenSpec)]
    [InlineData("openspec/changes/add-2fa/specs/auth/spec.md", SpecificationFormatDetectionKind.OpenSpec)]
    [InlineData("docs/openspec/notes.md", SpecificationFormatDetectionKind.None)]
    [InlineData("docs/specs/readme.md", SpecificationFormatDetectionKind.None)]
    public void The_detector_follows_the_folder_rules(string path, SpecificationFormatDetectionKind kind)
    {
        SpecificationFormatDetector.Detect([path, "README.md"]).Kind.Should().Be(kind);
    }
}
