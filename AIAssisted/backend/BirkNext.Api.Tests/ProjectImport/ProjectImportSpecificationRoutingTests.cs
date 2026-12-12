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
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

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
        catalog.Should().BeNull("2026-12-01: an OpenSpec tree is never read as Spec Kit (its proposals became current Spec Kit specifications before)");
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

    // ── Per module (2026-12-01): two Spec Kit modules (A, B) and two OpenSpec modules (C, D) in one application ─────────────────────────────

    internal static string SpecKit(string feature, string story, params (string Given, string When, string Then, string Fr)[] scenarios) =>
        $"# Feature Specification: {feature}\n\n**Feature Branch**: `001-{feature.ToLowerInvariant()}`\n\n## User Scenarios & Testing *(mandatory)*\n\n" +
        $"### User Story 1 - {story} (Priority: P1)\n\nA user {story.ToLowerInvariant()}.\n\n**Acceptance Scenarios**:\n\n" +
        string.Join("\n", scenarios.Select((s, i) => $"{i + 1}. **Given** {s.Given}, **When** {s.When}, **Then** {s.Then} ({s.Fr})")) +
        "\n\n## Requirements *(mandatory)*\n\n### Functional Requirements\n\n" + string.Join("\n", scenarios.Select(s => s.Fr).Distinct().Select(fr => $"- **{fr}**: The system MUST do {fr}.")) + "\n";

    internal static IEnumerable<(string Path, string Content)> MixedModules(string root, bool withE = false) =>
    [
        ($"{root}/README.md", "# MyProject"),
        ($"{root}/src/My.Api/My.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"),
        ($"{root}/A/specs/001-orders/spec.md", SpecKit("Orders", "Place an order", ("a cart with one item", "the user checks out", "the order is stored", "FR-001"), ("an empty cart", "the user checks out", "the order is rejected", "FR-002"))),
        ($"{root}/B/specs/001-invoices/spec.md", SpecKit("Invoices", "Send an invoice", ("a stored order", "the invoice is sent", "the customer receives a PDF", "FR-001"))),
        ($"{root}/C/openspec/project.md", "# Module C"),
        ($"{root}/C/openspec/specs/auth/spec.md", OpenSpecFixture.Auth),
        ($"{root}/D/openspec/project.md", "# Module D"),
        ($"{root}/D/openspec/specs/auth/spec.md", OpenSpecFixture.Auth),
        .. withE ? new[] { ($"{root}/E/openspec/project.md", "# Module E"), ($"{root}/E/openspec/specs/billing/spec.md", OpenSpecFixture.Billing) } : [],
    ];

    [Fact]
    public async Task MIX_01_an_application_with_Spec_Kit_and_OpenSpec_modules_is_read_per_module_into_one_catalog()
    {
        var service = Service();
        var preview = service.Preview("mix.zip", Zip([.. MixedModules("mix")])).Preview!;
        var options = (await service.FormatOptionsAsync(preview.StagingId, default))!;
        options.Detection.Kind.Should().Be(SpecificationFormatDetectionKind.Both);
        options.Detection.SpecKitModules.Should().Equal("A", "B");
        options.Detection.OpenSpecModules.Should().Equal("C", "D");
        (options.Proposed, options.ChoiceRequired).Should().Be((SpecificationFormat.Mixed, false), "both formats are read, each module in its own; nothing is dropped");
        (await service.FormatBlockAsync(preview.StagingId, default)).Should().BeNull();

        var commit = (await service.CommitAsync(preview.StagingId))!;
        commit.Specification!.Format.Should().Be("Spec Kit + OpenSpec");
        commit.Specification.IsOpenSpec.Should().BeTrue();
        var catalog = (await new SpecificationCatalogService(_db).CurrentAsync(SpecificationCatalogService.ProjectKeyOf(preview.ImportId), default))!;
        SpecificationFormatMarker.FormatOf(catalog.Fingerprint).Should().Be(SpecificationFormat.Mixed);
        catalog.Documents.Select(d => d.Path).Should().BeEquivalentTo(["mix/A/specs/001-orders/spec.md", "mix/B/specs/001-invoices/spec.md",
            "mix/C/openspec/specs/auth/spec.md", "mix/D/openspec/specs/auth/spec.md"], "all four modules, each read once");
        // Problem B: the same capability «auth» in C and D stays two sets of requirements; Spec Kit ids keep their file.
        var c = catalog.Requirements.Where(r => r.Path.StartsWith("mix/C/", StringComparison.Ordinal)).Select(r => r.RequirementId).ToList();
        var d = catalog.Requirements.Where(r => r.Path.StartsWith("mix/D/", StringComparison.Ordinal)).Select(r => r.RequirementId).ToList();
        c.Should().NotBeEmpty().And.OnlyContain(k => k.StartsWith("os:c.openspec~auth/", StringComparison.Ordinal));
        d.Should().NotBeEmpty().And.OnlyContain(k => k.StartsWith("os:d.openspec~auth/", StringComparison.Ordinal));
        c.Select(k => k[(k.IndexOf('~') + 1)..]).Should().BeEquivalentTo(d.Select(k => k[(k.IndexOf('~') + 1)..]), "the same display label, two identities");
        catalog.Requirements.Where(r => r.Path.StartsWith("mix/A/", StringComparison.Ordinal)).Select(r => r.RequirementId).Should().BeEquivalentTo(["FR-001", "FR-002"]);
        catalog.Requirements.Where(r => r.Path.StartsWith("mix/B/", StringComparison.Ordinal)).Select(r => r.RequirementId).Should().BeEquivalentTo(["FR-001"]);
        (await new SpecificationCatalogService(_db).EvidenceOfAsync(catalog.Id, default))!.Select(e => e.Path).Should().HaveCount(4);
        Settings.FormatOf(options.ApplicationKey).Format.Should().Be(SpecificationFormat.Mixed, "the import stores the per-module format");
        Models.Find(catalog.ProjectKey, catalog.Fingerprint).Should().NotBeNull("the OpenSpec part's model is kept for the status and reconciliation");
    }

    [Fact]
    public async Task MIX_02_scenarios_of_all_four_modules_are_discovered_with_distinct_identities_that_survive_a_new_module_in_V2()
    {
        async Task<List<BirkNext.TestPlanning.DiscoveredScenario>> ImportAsync(bool withE)
        {
            var service = Service();
            var preview = service.Preview("mix.zip", Zip([.. MixedModules("mix", withE)])).Preview!;
            await service.CommitAsync(preview.StagingId);
            var key = SpecificationCatalogService.ProjectKeyOf(preview.ImportId);
            var stored = (await new SpecificationCatalogService(_db).EvidenceAsync(null, key, default))!.Value;
            return D.Finalize(key, "s", stored.Evidence.SelectMany(e => D.FromSpecification(key, e.Evidence with { ArtifactScope = e.Path }).Candidates), []);
        }
        var v1 = await ImportAsync(false);
        static string ModuleOf(BirkNext.TestPlanning.DiscoveredScenario s) => BirkNext.TestPlanning.PlanStructure.ModuleOf(s) ?? "?";
        v1.Where(s => s.CapabilityId == D.Specification).GroupBy(ModuleOf).Select(g => g.Key).Should().BeEquivalentTo(["mix/A", "mix/B", "mix/C", "mix/D"], "one module per folder; the wrapper stays in the label (D3)");
        v1.GroupBy(s => s.SourceIdentity).Should().OnlyContain(g => g.Count() == 1, "no two scenarios of different modules share an identity");
        var identitiesV1 = v1.Where(s => s.SourceIdentity.Length > 0).Select(s => (ModuleOf(s), s.Title, s.SourceIdentity)).ToHashSet();

        var v2 = await ImportAsync(true); // V2 adds OpenSpec module E
        v2.Select(ModuleOf).Distinct().Should().Contain("mix/E");
        var identitiesV2 = v2.Where(s => s.SourceIdentity.Length > 0).Select(s => (ModuleOf(s), s.Title, s.SourceIdentity)).ToHashSet();
        identitiesV1.Should().BeSubsetOf(identitiesV2, "adding a module never reassigns another module's identities");
    }

    [Fact]
    public async Task MIX_03_an_OpenSpec_application_whose_archive_gains_Spec_Kit_modules_is_read_per_module_without_a_choice()
    {
        var service = Service();
        var preview = service.Preview("mix.zip", Zip([.. MixedModules("mix")])).Preview!;
        var key = (await service.ApplicationOptionsAsync(preview.StagingId, default))!.ArchiveKey;
        Settings.Save(key, SpecificationFormat.OpenSpec, "admin", DateTimeOffset.UtcNow);
        var options = (await service.FormatOptionsAsync(preview.StagingId, default))!;
        (options.Stored, options.Proposed, options.ChoiceRequired).Should().Be((SpecificationFormat.OpenSpec, SpecificationFormat.Mixed, false),
            "the OpenSpec part is read exactly as before; the Spec Kit modules are no longer dropped");
        await service.CommitAsync(preview.StagingId);
        Settings.FormatOf(key).Format.Should().Be(SpecificationFormat.Mixed);
    }

    [Fact]
    public async Task MIX_04_reading_a_per_module_application_as_one_format_drops_modules_and_needs_a_confirmation()
    {
        var service = Service();
        var preview = service.Preview("mix.zip", Zip([.. MixedModules("mix")])).Preview!;
        var key = (await service.ApplicationOptionsAsync(preview.StagingId, default))!.ArchiveKey;
        Settings.Save(key, SpecificationFormat.Mixed, "admin", DateTimeOffset.UtcNow);
        var unconfirmed = (await service.ChooseFormatAsync(preview.StagingId, new(SpecificationFormat.SpecKit), "tester", default))!;
        unconfirmed.ChoiceRequired.Should().BeTrue();
        unconfirmed.Reason.Should().Contain("leses ikke modulene i det andre formatet"); // 2026-12-09: Prosjektkilder texts in Norwegian (5abf0959)
        ProjectImportService.NeedsConfirmation(SpecificationFormat.OpenSpec, SpecificationFormat.Mixed).Should().BeFalse();
        ProjectImportService.NeedsConfirmation(SpecificationFormat.SpecKit, SpecificationFormat.Mixed).Should().BeTrue("OpenSpec folders read as Spec Kit before get new identities");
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
        unconfirmed.Reason.Should().Contain("ny identitet"); // 2026-12-09: Prosjektkilder texts in Norwegian (5abf0959)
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
