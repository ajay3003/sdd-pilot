using System.Net;
using System.Text;
using System.Text.Json;
using BirkNext.SourceDomains;
using BirkNext.Api.Configuration;
using BirkNext.Api.Services.StoryClosure;
using BirkNext.Dependencies;
using Microsoft.Extensions.Configuration;
using BirkNext.StoryClosure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BirkNext.Api.Tests.Unit.StoryClosure;

/// <summary>
/// Story closure check (Change Traceability › Story closure check): the verdict per combination of facts, the developer's PR claims as
/// «reported», the pipeline-run mapping through a stand-in Azure DevOps, proposals without duplicates and the Norwegian comment. Synthetic data
/// only; no real Azure DevOps.
/// </summary>
public sealed class StoryClosureRulesTests
{
    private static readonly DateTimeOffset Merged = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Checked = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static ClosurePullRequest Pr(string id = "101", bool merged = true, bool approved = true, string? description = null, params string[] files) => new()
    {
        Id = id, Title = "Fiks pipelines og sårbar pakke", Status = merged ? "completed" : "active", Merged = merged, ApprovedBy = approved ? ["Reviewer A"] : [],
        MergedAt = merged ? Merged : null, MergeCommit = merged ? "abc1234def5678" : null, TargetBranch = "main", Description = description,
        Claims = StoryClosureRules.ParseClaims(description), RepositoryId = "repo-1",
        ChangedFiles = files.Length > 0 ? [.. files] : ["Proxy/azure-pipelines.yml", "Proxy/tests/Proxy.Tests/Proxy.Tests.csproj"],
    };

    /// <summary>Everything verified: the change is pipeline + a test project's package (technical verification only).</summary>
    private static StoryClosureEvidence AllVerified() => new()
    {
        WorkItemId = 16843, WorkItem = new ClosureWorkItem(16843, "Pipelines og sårbare pakker i Proxy", "https://dev.azure.com/verifyorg/M2LB/_workitems/edit/16843", "Resolved", "User Story", null),
        AdoSource = "AzureDevOps", AdoConnected = true, CheckedAt = Checked,
        PullRequests = [Pr()],
        Source = new ClosureSourceFacts("m2lb-synthetic.zip", Merged.AddHours(2), "fedcba9876543210", ["repo/Proxy/azure-pipelines.yml", "repo/Proxy/tests/Proxy.Tests/Proxy.Tests.csproj"], true),
        Pipelines = [new ClosurePipelineRun { Pipeline = "Proxy CI", File = "Proxy/azure-pipelines.yml", State = PipelineRunState.Succeeded, BuildNumber = "20261210.3", FinishedAt = Merged.AddMinutes(30), Basis = "Path filter Proxy/*", Environments = ["DEV"], HasVulnerabilityScan = true }],
        TestProjects = [new ClosureTestProject("Proxy CI", "Proxy.Tests", TestProjectRunKind.Runs, true, "Pipeline Review (test steps)")],
        TestResults = [new ClosureTestResult("Proxy.Tests.trx", 43, 0, 0, Merged.AddMinutes(25), "Imported TRX «Proxy.Tests.trx»")],
        Dependencies = new ClosureDependencyFacts
        {
            Available = true, CheckedAt = Merged.AddHours(3), IndirectChecked = true,
            Packages = [new ClosurePackage { Package = "System.Text.Json", Version = "9.0.1", Projects = ["Proxy.Tests"] }],
        },
    };

    // ── Verdict per combination ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void All_facts_verified_gives_Ready()
    {
        var r = StoryClosureRules.Build(AllVerified());

        r.Evaluate().State.ToString().Should().Be("Ready", string.Join("; ", r.Checks.Where(c => c.Kind.ToString() is not ("Ok" or "Info")).Select(c => c.Label + ": " + c.Value)));
        r.Checks.Should().NotContain(c => c.Status == ClosureCheckStatus.Failed || c.Status == ClosureCheckStatus.Limited || c.Status == ClosureCheckStatus.NotVerified);
        r.ChangeType.Should().Be(ClosureChangeType.PipelineBuildDependencyOnly);
        r.Checks.Single(c => c.Id == "manual").Value.Should().Be("Not needed: technical verification only");
        r.Checks.Should().OnlyContain(c => c.Source.Length > 0 && c.CheckedAt != null, "every fact names its source and when it was checked");
    }

    [Fact]
    public void A_pipeline_that_is_not_readable_is_a_named_limit_never_green()
    {
        var e = AllVerified() with { Pipelines = [AllVerified().Pipelines[0] with { State = PipelineRunState.NotReadable, Detail = "HTTP 403" }] };
        var r = StoryClosureRules.Build(e);

        r.Evaluate().State.ToString().Should().Be("ReadyWithLimits");
        var row = r.Checks.Single(c => c.Group == ClosureGroups.Pipelines && c.Label == "Pipeline «Proxy CI»");
        row.Status.Should().Be(ClosureCheckStatus.NotVerified);
        row.Value.Should().StartWith("Not readable").And.Contain("HTTP 403");
        r.Evaluate().Limits.Select(l => l.Label).Should().Contain("Pipeline «Proxy CI»", "the limit is named");
    }

    [Theory]
    [InlineData(PipelineRunState.NotRunSinceMerge, ClosureCheckStatus.Limited)]
    [InlineData(PipelineRunState.InProgress, ClosureCheckStatus.Limited)]
    [InlineData(PipelineRunState.PartiallySucceeded, ClosureCheckStatus.Limited)]
    [InlineData(PipelineRunState.Failed, ClosureCheckStatus.Failed)]
    [InlineData(PipelineRunState.Canceled, ClosureCheckStatus.Failed)]
    [InlineData(PipelineRunState.Succeeded, ClosureCheckStatus.Verified)]
    public void Each_pipeline_state_maps_to_one_honest_status(PipelineRunState state, ClosureCheckStatus expected)
    {
        var e = AllVerified() with { Pipelines = [AllVerified().Pipelines[0] with { State = state }] };
        StoryClosureRules.Build(e).Checks.Single(c => c.Label == "Pipeline «Proxy CI»").Status.Should().Be(expected);
    }

    [Fact]
    public void A_failed_pipeline_gives_Not_ready()
    {
        var e = AllVerified() with { Pipelines = [AllVerified().Pipelines[0] with { State = PipelineRunState.Failed }] };
        var r = StoryClosureRules.Build(e);

        r.Evaluate().State.ToString().Should().Be("NotReady");
        r.Verdict.Should().Be(r.Evaluate().Label);
    }

    [Fact]
    public void An_open_advisory_gives_Not_ready()
    {
        var e = AllVerified() with { Dependencies = AllVerified().Dependencies with { Packages = [new ClosurePackage { Package = "System.Text.Json", Version = "8.0.4", OpenAdvisories = ["GHSA-8g4q-xg66-9fp4"] }] } };
        var r = StoryClosureRules.Build(e);

        r.Evaluate().State.ToString().Should().Be("NotReady");
        r.Checks.Single(c => c.Id == "deps-system-text-json").Value.Should().Contain("GHSA-8g4q-xg66-9fp4");
    }

    [Fact]
    public void Without_Azure_DevOps_every_ADO_fact_is_Not_verified_with_a_link_to_the_settings()
    {
        var e = AllVerified() with { AdoConnected = false, AdoSource = "NotConfigured", PullRequests = [], Pipelines = [] };
        var r = StoryClosureRules.Build(e);

        r.Evaluate().State.ToString().Should().NotBe("Ready");
        var ado = r.Checks.Where(c => c.Group is ClosureGroups.Implementation or ClosureGroups.PullRequests or ClosureGroups.Pipelines).ToList();
        ado.Should().NotBeEmpty().And.OnlyContain(c => c.Status == ClosureCheckStatus.NotVerified && c.Value.Contains("Azure DevOps not connected") && c.FixHref == ClosureLinks.AdoSettings && c.CheckedAt == Checked);
    }

    [Fact]
    public void Imported_source_older_than_the_merge_is_a_limit_and_TRX_before_the_merge_does_not_count()
    {
        var e = AllVerified() with
        {
            Source = AllVerified().Source! with { AnalyzedAt = Merged.AddDays(-1) },
            TestResults = [new ClosureTestResult("old.trx", 40, 0, 0, Merged.AddDays(-2), "Imported TRX «old.trx»")],
        };
        var r = StoryClosureRules.Build(e);

        r.Checks.Single(c => c.Id == "impl-files").Status.Should().Be(ClosureCheckStatus.Limited);
        r.Checks.Single(c => c.Id == "tests-trx").Should().Match<ClosureCheck>(c => c.Status == ClosureCheckStatus.NotVerified && c.Value.Contains("none run after the merge"));
        r.Evaluate().State.ToString().Should().Be("ReadyWithLimits");
    }

    [Fact]
    public void A_changed_file_missing_from_the_imported_source_fails()
    {
        var e = AllVerified() with { Source = AllVerified().Source! with { Files = ["repo/Proxy/azure-pipelines.yml"] } };
        StoryClosureRules.Build(e).Checks.Single(c => c.Id == "impl-files").Should().Match<ClosureCheck>(c => c.Status == ClosureCheckStatus.Failed && c.Detail!.Contains("missing Proxy/tests/Proxy.Tests/Proxy.Tests.csproj"));
    }

    [Fact]
    public void A_merged_pull_request_without_approval_is_a_limit_and_an_open_one_fails()
    {
        StoryClosureRules.Build(AllVerified() with { PullRequests = [Pr(approved: false)] }).Checks.Single(c => c.Id == "pr-101").Status.Should().Be(ClosureCheckStatus.Limited);
        StoryClosureRules.Build(AllVerified() with { PullRequests = [Pr(merged: false)] }).Evaluate().State.ToString().Should().Be("NotReady");
        StoryClosureRules.Build(AllVerified() with { PullRequests = [] }).Checks.Single(c => c.Id == "pr").Status.Should().Be(ClosureCheckStatus.Failed);
    }

    // ── PR description: «reported», never verified ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void PR_description_claims_are_reported_and_never_verified()
    {
        const string description = "## Endringer\n- Oppdatert System.Text.Json\n- Proxy: 43/43 tests passed\n- Pipeline green in CI\n- Refaktorert yaml";
        var claims = StoryClosureRules.ParseClaims(description);

        claims.Select(c => c.Text).Should().Equal("Proxy: 43/43 tests passed", "Pipeline green in CI");
        claims[0].Should().Match<PrClaim>(c => c.Passed == 43 && c.Total == 43);

        var r = StoryClosureRules.Build(AllVerified() with { PullRequests = [Pr(description: description)] });
        var row = r.Checks.Single(c => c.Id == "pr-101-claims");
        row.Status.Should().Be(ClosureCheckStatus.Reported);
        row.Label.Should().Be("Reported in pull request 101");
        StoryClosureStatus.Text(row.Status).Should().Be("Reported");
        row.Kind.ToString().Should().Be("Info", "a developer's claim never counts as a verified fact");
        r.Checks.Where(c => c.Group == ClosureGroups.PullRequests && c.Status == ClosureCheckStatus.Verified).Should().NotContain(c => c.Value.Contains("43/43"), "the claim is never a verified pull request fact");
    }

    [Fact]
    public void Plain_lines_and_html_are_not_claims()
    {
        StoryClosureRules.ParseClaims("<p>Oppdaterer pakker</p><p>Version 1/2 of the plan</p>").Select(c => c.Text).Should().Equal("Version 1/2 of the plan");
        StoryClosureRules.ParseClaims(null).Should().BeEmpty();
        StoryClosureRules.ParseClaims("Bumped from 6.2.0 to 6.4.1").Should().BeEmpty("version numbers are not test counts");
    }

    // ── Other modules on older versions; scope ─────────────────────────────────────────────────────────────────────────────────────────

    private static readonly DeclaredDependency[] Declared =
    [
        new() { PackageName = "M2LB.Common", CurrentValue = "6.4.1", OwnerFile = "M2LB/Proxy/Proxy.csproj" },
        new() { PackageName = "M2LB.Common", CurrentValue = "6.3.0", OwnerFile = "M2LB/PersonService/PersonService.csproj" },
        new() { PackageName = "M2LB.Common", CurrentValue = "6.2.0", OwnerFile = "M2LB/MeldingsutvekslerReceiver/MeldingsutvekslerReceiver.csproj" },
        new() { PackageName = "Serilog", CurrentValue = "4.0.0", OwnerFile = "M2LB/PersonService/PersonService.csproj" },
    ];

    [Fact]
    public void Other_modules_on_older_versions_are_a_limit_until_the_scope_is_limited()
    {
        var facts = DependencyReviewClosureFacts.Build(Declared, ["Proxy/Proxy.csproj"], []);
        facts.Packages.Should().ContainSingle().Which.Should().Match<ClosurePackage>(p => p.Package == "M2LB.Common" && p.Version == "6.4.1");
        facts.Packages[0].OtherModules.Should().Equal(new ModuleVersion("MeldingsutvekslerReceiver", "6.2.0", 1), new ModuleVersion("PersonService", "6.3.0", 1));
        facts.AdvisoriesNotChecked.Should().Equal("M2LB.Common 6.4.1");

        var e = AllVerified() with { Dependencies = facts with { IndirectChecked = true, AdvisoriesNotChecked = [] } };
        var row = StoryClosureRules.Build(e).Checks.Single(c => c.Id == "deps-m2lb-common-others");
        row.Status.Should().Be(ClosureCheckStatus.Limited);
        row.Value.Should().Be("MeldingsutvekslerReceiver and PersonService still use M2LB.Common 6.2.0/6.3.0: check separately");
        row.FixAction.Should().Be("scope-limit");

        var limited = StoryClosureRules.Build(e with { ScopeLimitedByUser = true, ScopeLimitedAt = Checked });
        limited.Checks.Single(c => c.Id == "deps-m2lb-common-others").Status.Should().Be(ClosureCheckStatus.Info);
        limited.ScopeLimitedBy.Should().Be("user");
        limited.Proposals.Should().NotContain(p => p.Key.Contains(":modules:"), "no case for modules outside the scope");
    }

    [Fact]
    public void Acceptance_criteria_that_limit_the_scope_to_the_pipelines_are_read()
    {
        StoryClosureRules.AcceptanceCriteriaLimitScope("<p>Gjelder kun Proxy CI og Proxy Release.</p>", ["Proxy CI"]).Should().BeTrue();
        StoryClosureRules.AcceptanceCriteriaLimitScope("Alle moduler skal oppgraderes.", ["Proxy CI"]).Should().BeFalse();
        StoryClosureRules.AcceptanceCriteriaLimitScope("Only the pipelines.", ["Proxy CI"]).Should().BeFalse("it must name a pipeline");
    }

    [Fact]
    public void Advisories_come_from_the_newest_health_run_and_transitive_items_mark_indirect_as_checked()
    {
        var run = new DependencyHealthRun
        {
            CompletedAt = Merged.AddHours(4),
            Items =
            [
                new DependencyHealthItem { Dependency = new InventoryDependency { PackageName = "M2LB.Common", Version = "6.4.1", Relationship = DependencyRelationship.Direct },
                    Security = new SecurityEvidence { State = AdvisoryState.NoMatchedAdvisoryObserved } },
                new DependencyHealthItem { Dependency = new InventoryDependency { PackageName = "System.Text.Json", Version = "8.0.5", Relationship = DependencyRelationship.Transitive } },
            ],
        };
        var facts = DependencyReviewClosureFacts.Build(Declared, ["M2LB/Proxy/Proxy.csproj"], [run]);

        facts.AdvisoriesNotChecked.Should().BeEmpty();
        facts.IndirectChecked.Should().BeTrue();
        facts.CheckedAt.Should().Be(run.CompletedAt);
    }

    // ── Manual testing ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Change_type_decides_whether_manual_testing_is_needed()
    {
        StoryClosureRules.Classify(["azure-pipelines.yml", "Proxy/tests/Proxy.Tests/Proxy.Tests.csproj", "README.md"]).Type.Should().Be(ClosureChangeType.PipelineBuildDependencyOnly);
        var shared = StoryClosureRules.Classify(["Proxy/Proxy.csproj", "azure-pipelines.yml"]);
        shared.Type.Should().Be(ClosureChangeType.SharedLibraryUpgrade);
        shared.RuntimeProjects.Should().Equal("Proxy");
        StoryClosureRules.Classify(["Proxy/Controllers/HomeController.cs"]).Type.Should().Be(ClosureChangeType.Functional);
        StoryClosureRules.Classify([]).Type.Should().Be(ClosureChangeType.Unknown);

        var r = StoryClosureRules.Build(AllVerified() with { PullRequests = [Pr(files: ["Proxy/Proxy.csproj"])], Source = AllVerified().Source! with { Files = ["repo/Proxy/Proxy.csproj"] } });
        r.Checks.Single(c => c.Id == "manual").Should().Match<ClosureCheck>(c => c.Status == ClosureCheckStatus.Limited && c.Label == "Smoke test of the affected flows" && c.FixAction == "create-test-cases");
        r.Proposals.Should().Contain(p => p.Title.StartsWith("Røyktest av Proxy"));
    }

    // ── Proposals: numbered, stable keys, no duplicates ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Proposals_are_numbered_with_stable_keys_and_already_created_cases_are_marked()
    {
        var first = StoryClosureRules.Build(AllVerified());
        first.Proposals.Select(p => p.Number).Should().Equal(Enumerable.Range(1, first.Proposals.Count).Select(i => $"TC{i:00}"));
        first.Proposals.Select(p => p.Key).Should().OnlyHaveUniqueItems().And.OnlyContain(k => StoryClosureRules.IsProposalKey(k, 16843));
        first.Proposals.Select(p => p.Key.Split(':')[1]).Should().Contain(["pipeline", "trx", "scan"]);
        first.Proposals[0].Title.Should().Be("Proxy CI kjører grønt etter merge, inkludert deploy til DEV");
        var pipelineKey = first.Proposals[0].Key;

        var again = StoryClosureRules.Build(AllVerified() with { CreatedCases = new Dictionary<string, string> { [pipelineKey] = "case-1" } });
        again.Proposals.Select(p => p.Key).Should().Equal(first.Proposals.Select(p => p.Key), "the same facts give the same keys, so nothing is created twice");
        again.Proposals.Single(p => p.Key == pipelineKey).Should().Match<ClosureTestCaseProposal>(p => p.AlreadyCreated && p.CreatedCaseId == "case-1");
        again.Proposals.Where(p => p.Key != pipelineKey).Should().OnlyContain(p => !p.AlreadyCreated);
    }

    [Fact]
    public void A_production_word_in_a_name_never_changes_a_key_so_a_recheck_never_creates_a_case_twice()
    {
        // Names with production words: the response filter ([ProductionNotShown]) rewrites them. The keys must survive that untouched.
        var evidence = AllVerified() with
        {
            Pipelines = [AllVerified().Pipelines[0] with { Pipeline = "proxy-prod-deploy", DefinitionId = "42", File = "deploy/prod-pipeline.yml" }],
            TestProjects = [new ClosureTestProject("proxy-prod-deploy", "Proxy.Prod.Tests", TestProjectRunKind.BuiltOnly, false, "Pipeline Review (test steps)")],
            Dependencies = AllVerified().Dependencies with
            {
                Packages = [new ClosurePackage { Package = "Birk.Live.Client", Version = "2.0.0", Projects = ["Proxy"], OtherModules = [new ModuleVersion("prd-gateway.birk.no", "1.0.0", 1)] }],
            },
        };
        var check = StoryClosureRules.Build(evidence);
        check.Proposals.Should().Contain(p => p.Key.Contains(":builtonly:")).And.Contain(p => p.Key.Contains(":modules:"));

        // What the page receives: the check response after the production scrub.
        var shown = (StoryClosureResult)ProductionScrub.ScrubObject(check);
        shown.Proposals.Select(p => p.Title).Should().Contain(t => t.Contains("[production, not shown"), "the names were scrubbed: this is the case the key must survive");
        shown.Proposals.Select(p => p.Key).Should().Equal(check.Proposals.Select(p => p.Key), "keys carry no names, so the scrub leaves them alone");

        // «Create in Teknisk testing» with the scrubbed proposals: the server keeps only its own key shape and stores the keys as case origins.
        var stored = shown.Proposals.Where(p => StoryClosureRules.IsProposalKey(p.Key, 16843)).ToDictionary(p => p.Key, p => "case-" + p.Number);
        stored.Should().HaveCount(check.Proposals.Count);

        // Re-check: the same facts (raw names server-side) find every case; nothing is left to create, even after another scrub.
        var recheck = (StoryClosureResult)ProductionScrub.ScrubObject(StoryClosureRules.Build(evidence with { CreatedCases = stored }));
        recheck.Proposals.Should().OnlyContain(p => p.AlreadyCreated && stored.ContainsKey(p.Key));
        recheck.Proposals.Where(p => !stored.ContainsKey(p.Key)).Should().BeEmpty("a second «Create» would create nothing");

        // The key follows the pipeline's file (then its definition id), not its name: a renamed pipeline keeps its case.
        var renamed = StoryClosureRules.Build(evidence with { Pipelines = [evidence.Pipelines[0] with { Pipeline = "proxy-live-deploy" }], CreatedCases = stored });
        renamed.Proposals.Single(p => p.Key.Contains(":pipeline:")).AlreadyCreated.Should().BeTrue();
        StoryClosureRules.IsProposalKey("story-16843:pipeline:proxy-[production, not shown]", 16843).Should().BeFalse();
        StoryClosureRules.IsProposalKey(check.Proposals[0].Key, 99999).Should().BeFalse("a key of another story is ignored");
    }

    // ── The Norwegian Azure DevOps comment ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_comment_is_Norwegian_and_separates_verified_reported_and_open_points()
    {
        var e = AllVerified() with
        {
            PullRequests = [Pr(description: "- Proxy: 43/43 tests passed")],
            Pipelines = [AllVerified().Pipelines[0], new ClosurePipelineRun { Pipeline = "Proxy Release", State = PipelineRunState.NotRunSinceMerge, Basis = "Trigger on main" }],
        };
        var r = StoryClosureRules.Build(e);
        var c = r.AdoComment;

        c.Should().StartWith("Lukkesjekk for brukerhistorie 16843: Pipelines og sårbare pakker i Proxy");
        c.Should().Contain("Sjekket i BirkNext 14.12.2026");
        c.Should().Contain("Vurdering: Klar for teknisk verifisering. Lukk når de åpne punktene er sjekket.");
        c.Should().Contain("Bekreftet:\n- ").And.Contain("- PR 101 er merget til main").And.Contain("- Proxy CI: grønn etter merge (bygg 20261210.3).");
        c.Should().Contain("Rapportert av utvikler (ikke verifisert av BirkNext):\n- PR 101: Proxy: 43/43 tests passed");
        c.Should().Contain("Åpne punkter:").And.Contain("- Proxy Release: ikke kjørt etter merge.");
        c.Should().Contain("Manuell testing: Kun teknisk verifisering");
        c.Should().Contain("Foreslåtte tekniske testtilfeller:\n- TC01 Proxy CI kjører grønt etter merge");
        c.Should().NotContain("Klar for lukking.", "never greener than the facts");
    }

    [Fact]
    public void A_ready_story_says_so_in_the_comment_and_a_failing_one_names_the_first_failure()
    {
        StoryClosureRules.Build(AllVerified()).AdoComment.Should().Contain("Vurdering: Klar for lukking. Alle fakta er verifisert.");
        StoryClosureRules.Build(AllVerified() with { Pipelines = [AllVerified().Pipelines[0] with { State = PipelineRunState.Failed }] }).AdoComment
            .Should().Contain("Vurdering: Ikke klar for lukking. Proxy CI: feilet etter merge (bygg 20261210.3).");
    }

    // ── Pipeline-run mapping through a stand-in Azure DevOps ──────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("completed", "succeeded", PipelineRunState.Succeeded)]
    [InlineData("completed", "partiallySucceeded", PipelineRunState.PartiallySucceeded)]
    [InlineData("completed", "failed", PipelineRunState.Failed)]
    [InlineData("completed", "canceled", PipelineRunState.Canceled)]
    [InlineData("inProgress", null, PipelineRunState.InProgress)]
    [InlineData("completed", "none", PipelineRunState.NotReadable)]
    [InlineData(null, null, PipelineRunState.NotReadable)]
    public void Build_status_and_result_map_to_a_run_state_and_unknown_is_never_green(string? status, string? result, PipelineRunState expected) =>
        AzureDevOpsStoryClosureSource.RunState(status, result).Should().Be(expected);

    [Fact]
    public async Task Runs_after_the_merge_are_read_per_expected_pipeline_from_a_stand_in_Azure_DevOps()
    {
        var standIn = new StandInAdo();
        standIn.Json["_apis/build/definitions"] = """{"value":[{"id":7,"name":"Proxy CI","process":{"yamlFilename":"/Proxy/azure-pipelines.yml"}},{"id":8,"name":"Proxy Release","process":{"yamlFilename":"Proxy/release.yml"}}]}""";
        standIn.Json["definitions=7&"] = """{"value":[{"id":900,"status":"completed","result":"succeeded","buildNumber":"20261210.3","finishTime":"2026-12-10T09:40:00Z","sourceVersion":"abc1234def5678","definition":{"id":7,"name":"Proxy CI"},"_links":{"web":{"href":"https://dev.azure.com/verifyorg/M2LB/_build/results?buildId=900"}}}]}""";
        standIn.Json["definitions=8&"] = """{"value":[]}""";
        standIn.Json["$top=100"] = """{"value":[{"id":901,"status":"completed","result":"failed","sourceVersion":"abc1234def5678","definition":{"id":9,"name":"Nightly scan"}}]}""";
        var source = standIn.Source();
        (await source.ConnectionAsync(null, CancellationToken.None)).Connected.Should().BeTrue();

        var (runs, limit) = await source.ReadRunsAsync([Pr()],
            [new ExpectedPipeline("CI", "Proxy/azure-pipelines.yml", "Path filter", ["DEV"], true), new ExpectedPipeline("Release", "Proxy/release.yml", "Trigger", [], false),
             new ExpectedPipeline("Docs", "docs/pipeline.yml", "Trigger", [], false)], CancellationToken.None);

        runs.Select(r => (r.Pipeline, r.State)).Should().Equal(("Proxy CI", PipelineRunState.Succeeded), ("Proxy Release", PipelineRunState.NotRunSinceMerge),
            ("Docs", PipelineRunState.NotReadable), ("Nightly scan", PipelineRunState.Failed));
        runs[0].Should().Match<ClosurePipelineRun>(r => r.BuildNumber == "20261210.3" && r.Url!.EndsWith("buildId=900") && r.Environments.Single() == "DEV" && r.HasVulnerabilityScan);
        limit.Should().Contain("No Azure DevOps pipeline definition uses docs/pipeline.yml");
        standIn.Requests.Should().OnlyContain(r => r.Method == HttpMethod.Get, "the check only reads");
        standIn.Requests.Should().Contain(r => r.Uri.Contains("branchName=refs%2Fheads%2Fmain") && r.Uri.Contains("minTime=2026-12-10T09%3A00%3A00"));
    }

    [Fact]
    public async Task Definitions_that_cannot_be_read_make_every_expected_pipeline_not_readable()
    {
        var standIn = new StandInAdo { Status = HttpStatusCode.Forbidden };
        var source = standIn.Source();
        await source.ConnectionAsync(null, CancellationToken.None);

        var (runs, limit) = await source.ReadRunsAsync([Pr()], [new ExpectedPipeline("CI", "Proxy/azure-pipelines.yml", "Path filter", [], false)], CancellationToken.None);

        runs.Should().ContainSingle().Which.State.Should().Be(PipelineRunState.NotReadable);
        limit.Should().StartWith("The pipeline definitions could not be read");
    }

    [Fact]
    public async Task The_work_item_pull_requests_and_changed_files_are_read_and_claims_parsed()
    {
        var standIn = new StandInAdo();
        standIn.Json["_apis/wit/workitems/16843"] = """{"id":16843,"fields":{"System.Title":"Pipelines og sårbare pakker","System.State":"Resolved","System.WorkItemType":"User Story","Microsoft.VSTS.Common.AcceptanceCriteria":"<p>Kun Proxy CI.</p>"},"relations":[{"rel":"ArtifactLink","url":"vstfs:///Git/PullRequestId/proj%2Frepo-1%2F101"}]}""";
        standIn.Json["_apis/git/pullrequests/101"] = """{"pullRequestId":101,"status":"completed","title":"Fiks","description":"- Proxy: 43/43 tests passed","targetRefName":"refs/heads/main","closedDate":"2026-12-10T09:00:00Z","lastMergeCommit":{"commitId":"abc1234def5678"},"repository":{"id":"repo-1"},"reviewers":[{"displayName":"Reviewer A","vote":10},{"displayName":"Reviewer B","vote":0}]}""";
        standIn.Json["pullrequests/101/iterations?"] = """{"value":[{"id":1},{"id":2}]}""";
        standIn.Json["iterations/2/changes"] = """{"changeEntries":[{"changeType":"edit","item":{"path":"/Proxy/azure-pipelines.yml"}},{"changeType":"delete","item":{"path":"/Proxy/old.yml"}},{"changeType":"edit","item":{"path":"/Proxy","isFolder":true}}]}""";
        var source = standIn.Source();
        await source.ConnectionAsync(null, CancellationToken.None);

        var story = await source.ReadStoryAsync(16843, CancellationToken.None);

        story.Error.Should().BeNull();
        story.WorkItem!.AcceptanceCriteria.Should().Contain("Kun Proxy CI");
        var pr = story.PullRequests.Should().ContainSingle().Subject;
        pr.Should().Match<ClosurePullRequest>(p => p.Merged && p.ApprovedBy.Single() == "Reviewer A" && p.MergeCommit == "abc1234def5678" && p.TargetBranch == "main");
        pr.ChangedFiles.Should().Equal("Proxy/azure-pipelines.yml");
        pr.DeletedFiles.Should().Equal("Proxy/old.yml");
        pr.Claims.Single().Should().Match<PrClaim>(c => c.Passed == 43 && c.Total == 43);
    }

    /// <summary>A stand-in Azure DevOps over a stub HTTP handler: the first registered fragment the request URL contains answers.</summary>
    private sealed class StandInAdo
    {
        public Dictionary<string, string> Json { get; } = new(StringComparer.Ordinal);
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public List<(HttpMethod Method, string Uri)> Requests { get; } = [];

        public AzureDevOpsStoryClosureSource Source()
        {
            var options = Options.Create(new AzureDevOpsOptions { Enabled = true, OrganizationUrl = "https://ado.stand-in.invalid/verifyorg", Project = "M2LB", Pat = "synthetic-pat" });
            return new AzureDevOpsStoryClosureSource(new Factory(new Handler(this)), options, new ServiceCollection().BuildServiceProvider(), NullLogger<AzureDevOpsStoryClosureSource>.Instance);
        }

        private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
        }

        private sealed class Handler(StandInAdo ado) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!.ToString();
                ado.Requests.Add((request.Method, uri));
                if (ado.Status != HttpStatusCode.OK) return Task.FromResult(new HttpResponseMessage(ado.Status));
                var body = ado.Json.FirstOrDefault(kv => uri.Contains(kv.Key, StringComparison.Ordinal)).Value;
                return Task.FromResult(body is null
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}

/// <summary>Feature Visibility: the Story Closure Check switch is a Core switch, on by default, in the shipped configuration too.</summary>
public sealed class StoryClosureFeatureVisibilityTests
{
    [Fact]
    public void The_switch_is_on_by_default_and_shipped_on()
    {
        BirkNext.Api.Services.AdminService.CoreDefault("StoryClosureCheck").Should().BeTrue();
        BirkNext.Api.Services.AdminService.IsKnownFeatureKey("StoryClosureCheck").Should().BeTrue("System Settings can save it");
        new BirkNext.Api.Models.Admin.FeatureVisibilityInfo().StoryClosureCheck.Should().BeTrue();
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddJsonFile(path, optional: false).Build()
            .GetSection("FeatureVisibility")["StoryClosureCheck"].Should().Be("True", "the shipped configuration shows it");
    }
}
