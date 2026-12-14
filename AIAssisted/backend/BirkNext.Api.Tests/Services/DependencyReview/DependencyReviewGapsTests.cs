using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Services.DependencyReview;
using BirkNext.Dependencies;
using BirkNext.JourneyData;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace BirkNext.Api.Tests.Services.DependencyReview;

/// <summary>
/// 2026-12-14 (test-lead audit of an M2LB story): the four Dependency Review gaps on a SYNTHETIC multi-module source
/// (<see cref="DependencyReviewGapsSource"/>, journey-data/dependency-review-gaps): version differences inside one source, indirect packages
/// (lock file or an honest «not checked»), override references, build settings that hide problems and vulnerability ignore files — with the
/// readiness facts the summary and the Story closure check are built from. Stand-ins only: no registry or advisory source is contacted.
/// </summary>
public sealed class DependencyReviewGapsTests
{
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task<(DependencyReviewResult Run, AppDbContext Db)> ReviewAsync(bool lockFile = true, bool ignoreEntries = true, AppDbContext? db = null)
    {
        db ??= Db();
        var (run, error) = await new DependencyReviewService(db, NullLogger<DependencyReviewService>.Instance)
            .RunAsync("", [("M2LB.zip", DependencyReviewGapsSource.Zip("M2LB", lockFile, ignoreEntries))], []);
        error.Should().BeNull();
        return (run!, db);
    }

    private static IReadOnlyList<RepositoryFile> Files(bool lockFile = true, bool ignoreEntries = true) =>
        [.. DependencyReviewGapsSource.Files("M2LB", lockFile, ignoreEntries).Select(f => new RepositoryFile(f.Path, f.Content))];

    // ── Gap 1: version differences inside one source ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Three_versions_of_one_package_inside_one_source_are_said_by_module_with_the_projects_as_evidence()
    {
        var (run, _) = await ReviewAsync();
        var repo = run.Repositories.Single();

        var diff = repo.InSourceVersionDifferences.Should().ContainSingle().Subject;
        diff.Text.Should().Be("M2LB.Common: 6.6.0 in 4 projects · 6.3.0 in PersonService (2) · 6.2.0 in MeldingsutvekslerReceiver (2)");
        diff.Versions.Select(v => v.Version).Should().Equal("6.6.0", "6.3.0", "6.2.0");
        diff.Versions[1].Modules.Single().Projects.Should().Equal(
            "PersonService/src/M2LB.PersonService.Api/M2LB.PersonService.Api.csproj", "PersonService/src/M2LB.PersonService.Domain/M2LB.PersonService.Domain.csproj");
        run.CrossSource.Should().BeEmpty("the cross-source comparison still only compares separate sources");

        var fact = DependencySupplyChainFacts.InSourceVersions(repo).Single();
        fact.Kind.ToString().Should().Be("Limit", "an observation to look at, never a blocker or a failure");
        fact.Text.Should().Contain("Older modules may still carry what the newer version fixed");
    }

    [Fact]
    public void Ranges_variables_and_one_version_are_not_differences_and_versions_sort_numerically()
    {
        DeclaredDependency Dep(string version, string project, bool range = false) =>
            new() { Manager = "nuget", PackageName = "Foo", CurrentValue = version, IsRange = range, OwnerFile = project, ReferencedBy = [project] };

        SupplyChainEvidence.InSourceVersions("R", [Dep("1.0.0", "A/A.csproj"), Dep("[1.0,2.0)", "B/B.csproj", true), Dep("$(FooVersion)", "C/C.csproj")]).Should().BeEmpty();
        SupplyChainEvidence.InSourceVersions("R", [Dep("6.9.0", "A/src/A.csproj"), Dep("6.10.0", "B/src/B.csproj")]).Single().Versions.Select(v => v.Version).Should().Equal("6.10.0", "6.9.0");
        SupplyChainEvidence.Module("PersonService/src/X/X.csproj").Should().Be("PersonService");
        SupplyChainEvidence.Module("src/Api/Api.csproj").Should().Be("Api", "generic containers (src, tests) are skipped");
        SupplyChainEvidence.Module("Root.csproj").Should().Be("(root)");
    }

    // ── Gap 2: indirect packages, private packages, overrides ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_lock_file_gives_the_indirect_packages_and_says_how_much_of_the_source_it_covers()
    {
        var (run, _) = await ReviewAsync();
        var repo = run.Repositories.Single();

        repo.IndirectCoverage!.State.Should().Be(IndirectCheckState.Partial, "only the Api project commits a lock file");
        repo.IndirectCoverage.Text.Should().Be("Indirect packages read for 1 of 8 projects: the other projects have no lock file");
        repo.IndirectPackages!.Select(p => $"{p.PackageId} {p.Version} {(p.Private ? "private" : "public")}").Should().Equal(
            "M2LB.Common.Logging 6.6.0 private", $"{DependencyReviewGapsSource.VulnerableTransitive} {DependencyReviewGapsSource.VulnerableVersion} public");
        repo.PrivatePackages.Should().ContainSingle().Which.Text.Should().Be("M2LB.Common's own dependencies are not checked");

        var facts = DependencySupplyChainFacts.IndirectPackages(repo).ToList();
        facts.Should().Contain(f => f.Kind.ToString() == "Limit" && f.Label.Contains("1 of 8 projects"));
        facts.Should().Contain(f => f.Kind.ToString() == "Limit" && f.Label == "M2LB.Common's own dependencies are not checked");
    }

    [Fact]
    public async Task Without_a_lock_file_indirect_packages_are_honestly_not_checked_never_no_advisories()
    {
        var (run, _) = await ReviewAsync(lockFile: false);
        var repo = run.Repositories.Single();

        repo.IndirectCoverage!.State.Should().Be(IndirectCheckState.NotChecked);
        repo.IndirectCoverage.Text.Should().Be("Indirect packages not checked: no lock file in source");
        repo.IndirectPackages.Should().BeEmpty();
        var fact = DependencySupplyChainFacts.IndirectPackages(repo).First();
        fact.Kind.ToString().Should().Be("Limit");
        fact.Text.Should().StartWith("M2LB: Indirect packages not checked: no lock file in source").And.Contain("no lock file does not mean no advisories");

        var evaluation = DependencySupplyChainFacts.Evaluate(run);
        evaluation.State.ToString().Should().Be("ReadyWithLimits", "never greener than the facts");
        evaluation.Summary.Should().Contain("Indirect packages not checked: no lock file in source");
        InventorySources.FromSourceReview(run).Single().Limitations.Should().Contain("Indirect packages not checked: no lock file in source.");
    }

    [Fact]
    public void Coverage_is_Checked_only_when_every_project_has_a_lock_file_and_NotKnown_for_old_snapshots()
    {
        var files = new List<RepositoryFile>
        {
            new("Api/Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Foo\" Version=\"1.0.0\" /></ItemGroup></Project>"),
            new("Api/packages.lock.json", """{ "version": 1, "dependencies": { "net10.0": { "Foo": { "type": "Direct", "resolved": "1.0.0" }, "Bar": { "type": "Transitive", "resolved": "2.0.0" } } } }"""),
        };
        var evidence = SourceDependencyEvidenceExtractor.FromFiles("Repo", files);
        SupplyChainEvidence.Coverage(evidence).Should().Match<IndirectPackageCoverage>(c => c.State == IndirectCheckState.Checked && c.IndirectPackages == 1);
        SupplyChainEvidence.Coverage(new SourceDependencyEvidence()).State.Should().Be(IndirectCheckState.NotKnown, "a snapshot analysed before lock files were read is «not known», never «none»");
    }

    [Fact]
    public async Task A_direct_reference_that_only_raises_an_indirect_version_is_labelled_an_override_neutrally()
    {
        var (run, _) = await ReviewAsync();
        var overrides = run.Repositories.Single().Overrides!;

        var bcl = overrides.Single(o => o.PackageName == "Microsoft.Bcl.Cryptography");
        bcl.Role.Should().Be(DirectReferenceRole.OverrideOfIndirect);
        bcl.Label.Should().Be("Override of an indirect version");
        bcl.Reason.Should().Contain("comment").And.Contain("Aspire.Hosting.SqlServer");
        var analysis = overrides.Single(o => o.PackageName == "Microsoft.CodeAnalysis.Common");
        analysis.Role.Should().Be(DirectReferenceRole.OverrideOfIndirect, "WireMock.Net brings it in and the code does not use it directly");
        overrides.Should().NotContain(o => o.PackageName == "Serilog" || o.PackageName == "M2LB.Common");
        DependencySupplyChainFacts.IndirectPackages(run.Repositories.Single()).Where(f => f.Label.StartsWith("Override", StringComparison.Ordinal))
            .Should().OnlyContain(f => f.Kind.ToString() == "Info", "an override is a normal fix, not a finding");
    }

    [Fact]
    public void Without_code_use_an_override_is_only_said_as_likely()
    {
        var files = Files();
        var evidence = SourceDependencyEvidenceExtractor.FromFiles("M2LB", files);
        var unsure = SupplyChainEvidence.Overrides(files, evidence.Dependencies, codeUse: null).Single(o => o.PackageName == "Microsoft.CodeAnalysis.Common");
        unsure.Role.Should().Be(DirectReferenceRole.MayOverrideIndirect);
        unsure.Label.Should().Be("Direct reference (may override an indirect version)");
        unsure.Reason.Should().Contain("not known");
    }

    // ── Gap 3: build settings that hide problems ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task NoWarn_NU1608_in_a_test_project_is_context_and_NU1903_in_a_production_project_needs_attention()
    {
        var (run, _) = await ReviewAsync();
        var repo = run.Repositories.Single();

        var proxy = repo.BuildSettings!.Single(s => s.Name == "M2LB.Proxy.Integration");
        proxy.TestProject.Should().BeTrue();
        proxy.Text.Should().Be("NU1608 suppressed in M2LB.Proxy.Integration (test project) · TreatWarningsAsErrors on");
        var person = repo.BuildSettings!.Single(s => s.Name == "M2LB.PersonService.Api");
        person.TestProject.Should().BeFalse();
        person.NoWarn.Should().Equal("NU1903", "CS1591");

        var findings = repo.BuildSettingFindings!;
        findings.Should().HaveCount(2, "compiler codes such as CS1591 are listed with the project, not as findings");
        var nu1608 = findings.Single(f => f.Code == "NU1608");
        nu1608.Concern.Should().Be(BuildSettingConcern.Info);
        nu1608.Meaning.Should().StartWith("Dependency version outside the declared range");
        var nu1903 = findings.Single(f => f.Code == "NU1903");
        nu1903.Concern.Should().Be(BuildSettingConcern.Attention);
        nu1903.Text.Should().Be("NU1903 suppressed in M2LB.PersonService.Api");

        var facts = DependencySupplyChainFacts.BuildSettings(repo).ToList();
        facts.Single(f => f.Label.StartsWith("NU1903", StringComparison.Ordinal)).Kind.ToString().Should().Be("Limit");
        facts.Single(f => f.Label.StartsWith("NU1608", StringComparison.Ordinal)).Kind.ToString().Should().Be("Info");
    }

    [Fact]
    public void Audit_off_audit_of_direct_packages_not_as_errors_and_suppress_items_are_read_in_MSBuild_order()
    {
        var files = new List<RepositoryFile>
        {
            new("Directory.Build.props", "<Project><PropertyGroup><NoWarn>NU1701</NoWarn><NuGetAudit>true</NuGetAudit></PropertyGroup></Project>"),
            new("Directory.Packages.props", "<Project><ItemGroup><NuGetAuditSuppress Include=\"https://github.com/advisories/GHSA-1111-2222-3333\" /></ItemGroup></Project>"),
            new("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><NoWarn>$(NoWarn);NU1902</NoWarn><TreatWarningsAsErrors>true</TreatWarningsAsErrors><WarningsNotAsErrors>NU1904</WarningsNotAsErrors><NuGetAuditMode>direct</NuGetAuditMode><NuGetAuditLevel>high</NuGetAuditLevel></PropertyGroup></Project>"),
            new("App/Directory.Build.targets", "<Project><PropertyGroup><NuGetAudit>false</NuGetAudit></PropertyGroup></Project>"),
        };

        var evidence = SupplyChainEvidence.From(files, []);
        var app = evidence.BuildSettings.Single();
        app.NoWarn.Should().Equal("NU1701", "NU1902");
        app.NuGetAudit.Should().BeFalse("Directory.Build.targets is read after the project and wins");
        app.Files.Should().StartWith("App/App.csproj");
        evidence.BuildSettingFindings.Select(f => $"{f.Concern}: {f.Text}").Should().BeEquivalentTo(
            "Info: NU1701 suppressed in App", "Attention: NU1902 suppressed in App", "Attention: NU1904 not treated as an error in App",
            "Attention: NuGet audit off in App", "Attention: NuGet audit of direct packages only in App", "Info: NuGet audit reports «high» and above only in App");
        evidence.IgnoreFiles.Entries.Should().ContainSingle().Which.Should().Match<VulnerabilityIgnoreEntry>(e => e.Id == "GHSA-1111-2222-3333" && e.Kind == "NuGetAuditSuppress");
        DependencySupplyChainText.CodeMeaning("NU1903").Should().Contain("high");
    }

    // ── Gap 4: vulnerability ignore files ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_ignore_file_with_an_entry_lists_the_advisory_and_one_without_says_no_active_exceptions()
    {
        var with = (await ReviewAsync()).Run.Repositories.Single().IgnoreFiles!;
        with.Files.Select(f => $"{f.Path}:{f.ActiveEntries}").Should().Equal(".trivyignore:0", ".vulnerable-packages-ignore:1");
        var entry = with.Entries.Single();
        entry.Should().Match<VulnerabilityIgnoreEntry>(e => e.Id == DependencyReviewGapsSource.AdvisoryId && e.PackageId == DependencyReviewGapsSource.VulnerableTransitive
            && e.Until == "2027-01-15" && e.Reason!.StartsWith("Not reachable"));
        with.Text.Should().Be($"1 active exception: {DependencyReviewGapsSource.AdvisoryId}");

        var (without, _) = await ReviewAsync(ignoreEntries: false);
        var report = without.Repositories.Single().IgnoreFiles!;
        report.Text.Should().Be("No active exceptions");
        DependencySupplyChainFacts.IgnoreFiles(without.Repositories.Single()).Single().Kind.ToString().Should().Be("Ok");
        DependencySupplyChainFacts.IgnoreFiles((await ReviewAsync()).Run.Repositories.Single()).Single().Kind.ToString().Should().Be("Limit");
    }

    [Fact]
    public void Snyk_OSV_and_Renovate_exceptions_are_read_and_no_file_is_said_as_such()
    {
        var report = SupplyChainEvidence.IgnoreFiles(
        [
            new(".snyk", "version: v1.25.0\nignore:\n  SNYK-DOTNET-FOO-123:\n    - '*':\n        reason: accepted\n        expires: 2027-02-01T00:00:00.000Z\npatch: {}\n"),
            new("osv-scanner.toml", "[[IgnoredVulns]]\nid = \"GHSA-aaaa-bbbb-cccc\"\nignoreUntil = 2027-03-01\nreason = \"no fix\"\n"),
        ]);
        report.Entries.Select(e => $"{e.Kind}|{e.Id}|{e.Until}").Should().Equal("Snyk policy|SNYK-DOTNET-FOO-123|2027-02-01T00:00:00.000Z", "OSV-Scanner configuration|GHSA-aaaa-bbbb-cccc|2027-03-01");

        var renovate = SupplyChainEvidence.WithRenovate(new VulnerabilityIgnoreReport([], []), new RepositoryDependencyReview
        {
            IgnoreDeps = ["Legacy.Package"], RepositorySettings = new() { ["vulnerabilityAlerts"] = "{\"enabled\":false}" },
            ConfigFiles = [new RenovateConfigFile { Path = "renovate.json", Used = true }],
        });
        renovate.Entries.Select(e => e.Kind).Should().Equal("Renovate ignoreDeps", "Renovate vulnerabilityAlerts");

        SupplyChainEvidence.IgnoreFiles([]).Text.Should().Be("No vulnerability ignore file in source");
        DependencySupplyChainFacts.IgnoreFiles(new RepositoryDependencyReview { Repository = "R", IgnoreFiles = new([], []) }).Single().Kind.ToString().Should().Be("Info");
    }

    // ── Advisories on indirect packages, and the project's ignore file ───────────────────────────────────────────────────────

    private sealed class NoRegistry : IPackageRegistryProvider
    {
        public string Manager => "nuget";
        public string Registry => "nuget.org (stand-in)";
        public Task<RegistryPackageResult> GetPackageAsync(string packageName, CancellationToken ct) =>
            Task.FromResult(new RegistryPackageResult(RegistryState.PackageNotFound, "stand-in", [], DateTimeOffset.UtcNow));
    }

    /// <summary>A recorded advisory for the vulnerable indirect package; every other name has none. Records what was asked.</summary>
    private sealed class RecordedAdvisories : IAdvisoryProvider
    {
        public List<string> Queried { get; } = [];
        public string Name => "OSV (osv.dev)";
        public bool Supports(InventoryDependency dep) => RegistryClassifier.Supported(dep);
        public Task<AdvisoryLookup> LookupAsync(IReadOnlyList<string> packageNames, CancellationToken ct)
        {
            Queried.AddRange(packageNames);
            var advisory = new AdvisoryRecord
            {
                Id = DependencyReviewGapsSource.AdvisoryId, Aliases = ["CVE-2026-0001"], Summary = "Encoder issue", SourceSeverity = "HIGH",
                Affected = [new AdvisoryAffected("NuGet", DependencyReviewGapsSource.VulnerableTransitive,
                    [new AdvisoryRange("ECOSYSTEM", [new("introduced", "0"), new("fixed", DependencyReviewGapsSource.FixedVersion)])], [])],
            };
            return Task.FromResult(new AdvisoryLookup(packageNames.ToDictionary(n => n, n => n.Equals(DependencyReviewGapsSource.VulnerableTransitive, StringComparison.OrdinalIgnoreCase) ? [advisory] : new List<AdvisoryRecord>(), StringComparer.OrdinalIgnoreCase),
                [], DateTimeOffset.UtcNow));
        }
    }

    private sealed class NoAutomation : IDependencyAutomationSource
    {
        public Task<AutomationEvidence> GetAsync(string? repository, int? stale, CancellationToken ct) => Task.FromResult(new AutomationEvidence { State = AutomationState.NotConfigured });
    }

    private sealed class NoDeployed : IDeployedDependencySource
    {
        public Task<DeployedCaptureOutcome> CaptureAsync(DeployedCaptureRequest request, CancellationToken ct) => Task.FromResult(new DeployedCaptureOutcome(null, new DeploymentCaptureReport()));
    }

    private static async Task<(DependencyHealthRun Run, RecordedAdvisories Advisories)> HealthAsync(bool lockFile, bool ignoreEntries)
    {
        var (review, db) = await ReviewAsync(lockFile, ignoreEntries);
        var advisories = new RecordedAdvisories();
        var service = new DependencyHealthService(db, [new NoRegistry()], advisories, new NoAutomation(), new NoDeployed(), new DependencyEvidenceCache(),
            MsOptions.Create(new DependencyHealthOptions { PrivatePackagePatterns = ["M2LB.*"] }), NullLogger<DependencyHealthService>.Instance);
        var (run, error) = await service.RunAsync(new DependencyHealthRequest { InventoryId = InventorySources.SourceReviewInventoryId(review.RunId, "M2LB") });
        error.Should().BeNull();
        return (run!, advisories);
    }

    [Fact]
    public async Task A_vulnerable_indirect_package_from_the_lock_file_is_checked_and_an_ignored_advisory_is_shown_not_hidden()
    {
        var (run, advisories) = await HealthAsync(lockFile: true, ignoreEntries: true);

        var item = run.Items.Single(i => i.Dependency.PackageName == DependencyReviewGapsSource.VulnerableTransitive);
        item.Dependency.Relationship.Should().Be(DependencyRelationship.Transitive);
        item.Security.State.Should().Be(AdvisoryState.Affected);
        advisories.Queried.Should().NotContain(n => n.StartsWith("M2LB.", StringComparison.OrdinalIgnoreCase), "private packages are never looked up publicly");

        var finding = run.Observations.Single(o => o.Id.StartsWith($"advisory:{DependencyReviewGapsSource.AdvisoryId}:", StringComparison.Ordinal));
        finding.Kind.Should().Be(ObservationKind.Finding, "an ignored advisory is still a finding: shown, never hidden");
        finding.Indirect.Should().BeTrue();
        finding.IgnoredBy.Should().Be("Ignored by the project's ignore file (.vulnerable-packages-ignore:7)");
        finding.Detail.Should().Contain("re-evaluate by 2027-01-15");
        run.IndirectCoverage!.State.Should().Be(IndirectCheckState.Partial);
    }

    [Fact]
    public async Task Without_an_ignore_entry_the_advisory_is_not_marked_and_without_a_lock_file_the_indirect_package_is_not_claimed_safe()
    {
        var (notIgnored, _) = await HealthAsync(lockFile: true, ignoreEntries: false);
        notIgnored.Observations.Single(o => o.Id.StartsWith("advisory:", StringComparison.Ordinal)).IgnoredBy.Should().BeNull();

        var (noLock, advisories) = await HealthAsync(lockFile: false, ignoreEntries: true);
        noLock.Items.Should().NotContain(i => i.Dependency.PackageName == DependencyReviewGapsSource.VulnerableTransitive);
        advisories.Queried.Should().NotContain(DependencyReviewGapsSource.VulnerableTransitive);
        noLock.Inventory.Limitations.Should().Contain("Indirect packages not checked: no lock file in source.");
        noLock.IndirectCoverage!.Text.Should().Be("Indirect packages not checked: no lock file in source");
    }

    // ── Status honesty ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_review_stored_before_the_gaps_were_read_says_not_known_never_OK()
    {
        var old = JsonSerializer.Deserialize<RepositoryDependencyReview>("""{ "repository": "Old" }""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var facts = DependencySupplyChainFacts.For(old);
        facts.Should().OnlyContain(f => f.Kind.ToString() == "Limit");
        facts.Select(f => f.Label).Should().Contain(l => l.Contains("not known"));
        DependencySupplyChainFacts.Evaluate(new DependencyReviewResult { Repositories = [old] }).State.ToString().Should().NotBe("Ready");
    }

    [Fact]
    public async Task The_summary_names_every_limit_and_a_clean_source_is_ready()
    {
        var (run, _) = await ReviewAsync();
        var evaluation = DependencySupplyChainFacts.Evaluate(run);
        evaluation.State.ToString().Should().Be("ReadyWithLimits");
        foreach (var limit in evaluation.Limits) evaluation.Summary.Should().Contain(limit.Text.TrimEnd('.'));
        evaluation.Facts.Should().NotContain(f => f.Kind.ToString() == "Blocker", "supply-chain observations never block");

        var files = new List<(string, byte[])>
        {
            ("Clean.zip", Zip(("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Foo\" Version=\"1.0.0\" /></ItemGroup></Project>"),
                ("App/packages.lock.json", """{ "version": 1, "dependencies": { "net10.0": { "Foo": { "type": "Direct", "resolved": "1.0.0" } } } }"""),
                (".vulnerable-packages-ignore", "# none\n"))),
        };
        var (clean, error) = await new DependencyReviewService(Db(), NullLogger<DependencyReviewService>.Instance).RunAsync("", files, []);
        error.Should().BeNull();
        DependencySupplyChainFacts.Evaluate(clean!).State.ToString().Should().Be("Ready", string.Join("; ", DependencySupplyChainFacts.For(clean!).Select(f => $"{f.Kind}: {f.Text}")));
    }

    private static byte[] Zip(params (string Path, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true))
            foreach (var (path, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(content);
            }
        return stream.ToArray();
    }
}
