using BirkNext.ProjectImport;
using BirkNext.Web.Models;
using BirkNext.Web.Services.ProjectImport;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-08 Import Project redesign (ZIP first, then confirm suggestions): a known component is suggested only on the server's exact identity
/// with exactly one component (R1/R2), its project and roles come from its last import (R3/R8), roles from the content are offered, and the
/// archive name is at most a hint (R4).
/// </summary>
public sealed class ImportSuggestionsTests
{
    private static KnownApplication App(string key, string name) => new() { Key = key, Name = name, LatestArchive = $"{name}.zip", LatestImportedAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), Imports = 1 };

    private static SddLifecycleState Lifecycle()
    {
        var lifecycle = new SddLifecycleState { Applications = [new SddApplicationContext { Id = "app-m2lb", Name = "M2LB" }] };
        lifecycle.ProjectImports.Add(new SddProjectImportRecord
        {
            ImportId = "old", ProjectName = "M2LB.Common", SourceLineKey = "m2lb.common", ApplicationId = "app-m2lb", ImportedAt = new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero),
            ConfirmedRoles = [nameof(PackageEvidenceRole.Documentation)],
        });
        lifecycle.ProjectImports.Add(new SddProjectImportRecord
        {
            ImportId = "last", ProjectName = "M2LB.Common", SourceLineKey = "m2lb.common", ApplicationId = "app-m2lb", ImportedAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
            ConfirmedRoles = [nameof(PackageEvidenceRole.SupportingSource), nameof(PackageEvidenceRole.Contracts), "SomethingRetired"],
        });
        return lifecycle;
    }

    [Fact]
    public void An_exact_identity_with_one_component_suggests_it_with_its_project_and_the_roles_of_its_last_import()
    {
        var options = new ProjectImportApplicationOptions
        {
            ArchiveKey = "m2lb.common", ArchiveName = "M2LB.Common", ArchiveBasis = "Root solution file M2LB.Common.slnx", SameIdentityAs = "m2lb.common",
            Applications = [App("m2lb", "M2LB"), App("m2lb.common", "M2LB.Common")],
        };

        var known = ImportSuggestions.Known(options, Lifecycle())!;

        known.Name.Should().Be("M2LB.Common");
        known.Reason.Should().Be("samme løsningsfil (solution) i roten: M2LB.Common.slnx");
        (known.ProjectId, known.ProjectName).Should().Be(("app-m2lb", "M2LB"), "R8: the project of that component's last import");
        known.Roles.Should().Equal([PackageEvidenceRole.SupportingSource, PackageEvidenceRole.Contracts], "the LAST import's confirmed roles; a retired value is skipped");
        known.LastImportedAt.Should().Be(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void A_shared_prefix_or_two_components_with_the_identity_suggest_nothing()
    {
        // R1: «M2LB.Common.zip» is not «M2LB.zip» — only the server's exact identity counts (it says SameIdentityAs = null here).
        var prefix = new ProjectImportApplicationOptions { ArchiveKey = "m2lb.common", ArchiveName = "M2LB.Common", ArchiveBasis = "Archive file name", Applications = [App("m2lb", "M2LB")] };
        ImportSuggestions.Known(prefix, Lifecycle()).Should().BeNull();
        // R2: two components with that identity — the tester chooses.
        var two = prefix with { SameIdentityAs = "m2lb.common", Applications = [App("m2lb.common", "M2LB.Common"), App("m2lb.common", "M2LB.Common (2)")] };
        ImportSuggestions.Known(two, Lifecycle()).Should().BeNull();
        ImportSuggestions.Known(null, Lifecycle()).Should().BeNull();
    }

    [Fact]
    public void A_component_without_a_recorded_import_here_is_suggested_without_project_or_roles()
    {
        var options = new ProjectImportApplicationOptions { ArchiveKey = "tiltak2", ArchiveName = "Tiltak 2", ArchiveBasis = "Archive file name", SameIdentityAs = "tiltak2", Applications = [App("tiltak2", "Tiltak 2")] };

        var known = ImportSuggestions.Known(options, Lifecycle())!;

        known.Reason.Should().Be("samme arkivnavn «Tiltak 2»");
        known.ProjectId.Should().BeNull("nothing is guessed: no import of that component is recorded in this workspace");
        known.Roles.Should().BeEmpty();
    }

    [Fact]
    public void The_content_offers_roles_and_the_name_is_only_a_hint()
    {
        var preview = new ProjectImportPreview
        {
            Source = new ProjectImportSourceDetection
            {
                Detected = true, SourceFiles = 9,
                Technologies =
                [
                    new("lang.csharp", "C#", "Language", true, 5), new("iac.terraform", "Terraform", "Cloud", true, 6),
                    new("contract.openapi", "OpenAPI", "Contract", true, 1), new("testdata.candidates.shared", "Shared Test Data", "Contract", false, 1),
                ],
            },
        };
        ImportSuggestions.FromContent(preview).Select(s => (s.Role, s.Why)).Should().Equal(
            (PackageEvidenceRole.Infrastructure, "Terraform-filer funnet"), (PackageEvidenceRole.Contracts, "OpenAPI found"));

        // An application with helper scripts and Azure SDK use is not offered «Infrastructure evidence»; Terraform outnumbered by code neither.
        var app = preview with { Source = preview.Source with { Technologies =
        [
            new("lang.csharp", "C#", "Language", true, 1746), new("iac.scripts.powershell", "PowerShell infrastructure scripts", "Cloud", false, 26),
            new("cloud.azure", "Microsoft Azure", "Cloud", true, 40), new("iac.terraform", "Terraform", "Cloud", true, 2),
        ] } };
        ImportSuggestions.FromContent(app).Should().BeEmpty();

        var documents = new ProjectImportPreview { Documents = [new ProjectImportDocument("docs/a.md", "a.md", 10, "# A")] };
        ImportSuggestions.FromContent(documents).Should().ContainSingle().Which.Role.Should().Be(PackageEvidenceRole.Documentation);

        ImportSuggestions.NameHint("Terraform-iac-m2lb").Should().Contain("tyder på infrastruktur").And.Contain("Innholdet avgjør");
        ImportSuggestions.NameHint("Tiltak 2 – Sikkert digitalt økosystem").Should().BeNull();
        ImportSuggestions.NameHint("M2LB.Common").Should().BeNull();
    }
}
