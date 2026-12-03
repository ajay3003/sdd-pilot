using System.IO.Compression;
using System.Text;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.TestEvidence;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestEvidence;

/// <summary>
/// Independent oracle on the real M2LB archive (sha256 bbc3ec2b…, 2026-11-27) for the Developer Test Coverage Review. Every expectation below was
/// written by reading the source file by hand (paths and lines cited), never by running the analyzer first:
/// <list type="bullet">
/// <item>HendelseService/tests/M2LB.HendelseService.Integration/EndToEndTests.cs — InngrepIntake_IsShownViaGraphQL: «// TEST-E-01» (l. 9),
///   new HendelseWebFactory (l. 13), StatusCode.ShouldBe(HttpStatusCode.Created) (l. 30), Assert.True(true, …) (l. 34). The GraphQL read is NOT done.</item>
/// <item>RevisjonService/tests/M2LB.RevisjonService.Integration/FullCycleTests.cs — Publish100Events_Exactly100FilesInAzurite: fixtures
///   AzuriteContainerFixture + ServiceBusEmulatorFixture (constructor, l. 21), WebApplicationFactory field (l. 19), BlobContainerClient (l. 89),
///   GetBlobsAsync (l. 93), ShouldBeSubsetOf (l. 96), ShouldBeGreaterThanOrEqualTo (l. 98). Publishing goes through the helper PublishAsync.</item>
/// <item>Frontend/tests/M2LB.Frontend.Tests/Modules/Skole/ReceivedReportsPageTests.cs — class ReceivedReportsPageTests : BunitContext (l. 18),
///   12 [Fact]s, helper RegisterDemo registers MockPersonService / MockSchoolReportService / MockAccessRightsCache (l. 67–74).</item>
/// <item>SkoleService/tests/M2LB.SkoleService.Integration/ReportIntake/ReportIntakeIdempotencyTests.cs — primary constructor
///   (SkoleWebApplicationFactory factory) (l. 10), 3 [Fact]s, first.Status.ShouldBe(HttpStatusCode.OK) (l. 36), SQL counts in the body (l. 75).</item>
/// </list>
/// Known misses recorded as such (not fixed by guessing): a messaging step inside a helper (PublishAsync) is not seen in the test body; hand-written
/// nested fakes (ManyChildrenServices) are not named Mock*/Fake*/Stub* and are not recognised.
/// </summary>
public sealed class DeveloperTestReviewM2lbOracleTests
{
    private static SourceTestInventory Inventory(params string[] modules)
    {
        using var zip = ZipFile.OpenRead(M2lbArchive.Path()!);
        var files = zip.Entries.Where(e => e.Length > 0 && modules.Any(m => e.FullName.StartsWith(m + "/", StringComparison.Ordinal))
                && (e.FullName.EndsWith(".cs", StringComparison.Ordinal) || e.FullName.EndsWith(".csproj", StringComparison.Ordinal) || e.FullName.EndsWith("Directory.Build.props", StringComparison.Ordinal)))
            .Select(e => { using var r = new StreamReader(e.Open(), Encoding.UTF8); return (e.FullName, r.ReadToEnd()); }).ToArray();
        var (workspace, error) = IqrSourceArchiveReader.Read("m2lb.zip", BirkNext.Api.Tests.Services.Integrations.IqrSourceEvidenceTests.Zip(files));
        error.Should().BeNull();
        return DotNetXunitTestDiscoveryProvider.Discover(Guid.NewGuid(), "m2lb", "M2LB", workspace!);
    }

    private static SourceTestDefinition Test(SourceTestInventory inventory, string method) => inventory.Definitions.Single(d => d.MethodName == method);

    [M2lbArchiveFact]
    public void HendelseService_TEST_E_01_is_declared_end_to_end_checks_only_the_intake_status_and_is_flagged_for_review()
    {
        var inventory = Inventory("HendelseService");
        var t = Test(inventory, "InngrepIntake_IsShownViaGraphQL");
        t.FilePath.Should().Be("HendelseService/tests/M2LB.HendelseService.Integration/EndToEndTests.cs");
        var v = t.Verification!;
        v.Checks.Where(c => c.Kind == DevCheckKind.HttpStatus).Select(c => c.Line).Should().Equal(30);
        v.Checks.Where(c => c.Kind == DevCheckKind.Trivial).Select(c => c.Line).Should().Equal(34);
        v.Checks.Should().NotContain(c => c.Kind == DevCheckKind.GraphQl, "the GraphQL read is not performed");
        v.DeclaredEndToEnd.Should().Contain("TEST-E-01");
        v.Doubles.Should().Contain(d => d.Kind == DevDoubleKind.TestHost && d.Target == "HendelseWebFactory" && d.Scope == DevEvidenceScope.Method && d.Line == 13);

        var group = DeveloperTestReviewEngine.Build(inventory).Groups.Single(g => g.ClassName.EndsWith("EndToEndTests") && g.Module == "HendelseService");
        group.Questions.Select(q => q.Rule).Should().Contain(["DEV-008", "DEV-015", "DEV-006"]);
        group.Priority.Should().Be(DevReviewPriority.High);
        group.Facts.Should().Contain(f => f.Contains("ende-til-ende"));
        group.Unknowns.Should().Contain(u => u.Contains("ende-til-ende-merkelapp"));
    }

    [M2lbArchiveFact]
    public void RevisjonService_full_cycle_runs_against_emulators_and_checks_stored_blobs()
    {
        var inventory = Inventory("RevisjonService");
        var v = Test(inventory, "Publish100Events_Exactly100FilesInAzurite").Verification!;
        v.Checks.Should().Contain(c => c.Kind == DevCheckKind.Membership && c.Line == 96 && c.Detail.Contains("ShouldBeSubsetOf"));
        v.Checks.Should().Contain(c => c.Line == 98 && c.Detail.Contains("ShouldBeGreaterThanOrEqualTo"));
        v.Checks.Where(c => c.Kind == DevCheckKind.Storage).Select(c => c.Detail).Should().Contain(["BlobContainerClient", "GetBlobsAsync"]);
        v.Checks.Should().NotContain(c => c.Kind == DevCheckKind.Messaging, "known miss: publishing happens in the helper PublishAsync");
        v.Doubles.Where(d => d.Kind == DevDoubleKind.Emulator).Select(d => d.Target).Should().Contain(["AzuriteContainerFixture", "ServiceBusEmulatorFixture"]);
        v.Doubles.Should().Contain(d => d.Kind == DevDoubleKind.TestHost && d.Scope == DevEvidenceScope.Class);

        var group = DeveloperTestReviewEngine.Build(inventory).Groups.Single(g => g.ClassName.EndsWith("FullCycleTests"));
        group.DisplayName.Should().Be("Full cycle");
        group.Questions.Select(q => q.Rule).Should().Contain(["DEV-007", "DEV-014"]).And.NotContain("DEV-008");
    }

    [M2lbArchiveFact]
    public void Frontend_received_reports_page_is_a_component_test_with_simulated_services()
    {
        var inventory = Inventory("Frontend");
        var tests = inventory.Definitions.Where(d => d.ClassName.EndsWith("ReceivedReportsPageTests")).ToList();
        tests.Should().HaveCount(12);
        var v = tests.Single(t => t.MethodName == "Rows_AreOnlyDeliveredReportsWithExpectedHours_NewestMonthFirst").Verification!;
        v.Doubles.Should().Contain(d => d.Kind == DevDoubleKind.ComponentHost && d.Scope == DevEvidenceScope.Class && d.Line == 18);
        v.Doubles.Where(d => d.Kind == DevDoubleKind.Fake && d.Scope == DevEvidenceScope.Class).Select(d => d.Target).Should().Contain(["MockPersonService", "MockSchoolReportService", "MockAccessRightsCache"]);

        var group = DeveloperTestReviewEngine.Build(inventory).Groups.Single(g => g.ClassName.EndsWith("ReceivedReportsPageTests"));
        group.DisplayName.Should().Be("Skole › Received reports page");
        group.Tests.Should().Be(12, "one group, not twelve items");
        group.Questions.Select(q => q.Rule).Should().Contain(["DEV-004", "DEV-005"]).And.NotContain(["DEV-014", "DEV-015"]);
        group.Unknowns.Should().Contain(u => u.Contains("hver enkelt test"), "doubles set up in the class: per-test use is not confirmed");
    }

    [M2lbArchiveFact]
    public void SkoleService_idempotency_tests_use_the_primary_constructor_test_host_and_check_more_than_the_status()
    {
        var inventory = Inventory("SkoleService");
        var replay = Test(inventory, "A_replayed_200_is_identical_and_adds_no_rows").Verification!;
        replay.Doubles.Should().Contain(d => d.Kind == DevDoubleKind.TestHost && d.Target == "SkoleWebApplicationFactory" && d.Scope == DevEvidenceScope.Class,
            "read from the primary constructor in the original text");
        replay.Checks.Should().Contain(c => c.Kind == DevCheckKind.HttpStatus && c.Line == 36);
        replay.Checks.Should().Contain(c => c.Kind == DevCheckKind.Equality, "second.ShouldBe(first) and the row counts");
        Test(inventory, "Concurrent_duplicates_of_one_meldingId_resolve_to_one_outcome_and_the_losers_get_409_or_the_replay").Verification!
            .Checks.Should().Contain(c => c.Kind == DevCheckKind.Storage && c.Rule == "B-SQL" && c.Line == 75);

        var group = DeveloperTestReviewEngine.Build(inventory).Groups.Single(g => g.ClassName.EndsWith("ReportIntakeIdempotencyTests"));
        group.DisplayName.Should().Be("ReportIntake › Report intake idempotency");
        group.Questions.Should().NotContain(q => q.Rule == "DEV-006", "the tests check more than the HTTP status");
    }

    /// <summary>
    /// 2026-12-03 (manual-tester review): who each group is for, on the real source. Expectations from the files: PersonService
    /// Auth/ApiKeyAuthHandlerTests is an authentication handler (no class description); Frontend ReceivedReportsPageTests renders a page; SkoleService
    /// ReportIntakeIdempotencyTests' summary reads «FR-018, SC-007: a replay of a message id answers the stored outcome and changes nothing»;
    /// HendelseService EndToEndTests is declared TEST-E-01 and stops at an always-true assertion. The track split is written, never asserted as counts.
    /// </summary>
    [M2lbArchiveFact]
    public void Groups_are_routed_to_the_right_reviewer_and_explained_without_technical_names()
    {
        var inventory = Inventory("Frontend", "SkoleService", "HendelseService", "PersonService");
        var model = DeveloperTestReviewEngine.Build(inventory);
        DevReviewGroup G(string cls, string module) => model.Groups.Single(g => g.ClassName.EndsWith("." + cls) && g.Module == module);

        var auth = G("ApiKeyAuthHandlerTests", "PersonService");
        auth.Track.Should().Be(DevReviewTrack.Technical);
        auth.Title.Should().Be("Autentisering: Api key auth handler — PersonService");
        auth.About.Should().Contain(a => a.Contains("hvordan brukere eller systemer identifiserer seg"));
        auth.SuggestedStatus.Should().Be(DevReviewStatus.TechnicalTestProposed);

        var page = G("ReceivedReportsPageTests", "Frontend");
        page.Track.Should().Be(DevReviewTrack.Manual);
        page.Title.Should().StartWith("Skjermbilde: Received reports page");
        page.Known.Should().Contain(k => k.Contains("simulerte versjoner"));

        var replay = G("ReportIntakeIdempotencyTests", "SkoleService");
        replay.Track.Should().Be(DevReviewTrack.Manual);
        replay.About.Should().Contain(a => a.Contains("a replay of a message id answers the stored outcome"), "the developers' own description, quoted");
        replay.Title.Should().StartWith("Duplikatbehandling:");

        var e2e = G("EndToEndTests", "HendelseService");
        e2e.Track.Should().Be(DevReviewTrack.Technical);
        e2e.PlainQuestions.Should().ContainSingle(q => q.Contains("stopper før slutten"));
        e2e.Meaning.Should().Contain("gjør det ikke");

        foreach (var g in model.Groups)
            string.Join(" ", g.Known.Concat([g.Meaning, g.NextStep, g.Title]).Concat(g.PlainQuestions)).Should().NotContainAny(["NSubstitute", "IOptionsMonitor", "DEV-0", "Shouldly"], g.ClassName);

        var outDir = Environment.GetEnvironmentVariable("BIRKNEXT_E2E_AUDIT_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        var sb = new StringBuilder("# Review tracks per module (M2LB)\n\n| Module | Groups | Til manuell vurdering | Teknisk vurdering | Trenger klassifisering | Kun støttebevis |\n|---|---|---|---|---|---|\n");
        foreach (var m in model.Modules)
            sb.Append($"| {m.Module} | {m.Groups} | {m.Tracks.GetValueOrDefault("Manual")} | {m.Tracks.GetValueOrDefault("Technical")} | {m.Tracks.GetValueOrDefault("NeedsClassification")} | {m.Tracks.GetValueOrDefault("SupportingEvidence")} |\n");
        foreach (var g in model.Groups.Where(g => g.Track == DevReviewTrack.Manual).Take(12).Concat(model.Groups.Where(g => g.Track != DevReviewTrack.Manual).Take(6)))
            sb.Append($"\n## {g.Title}\n\n_{DeveloperTestReviewPlainLanguage.TrackLabel(g.Track)}: {g.TrackReason}_\n\n**Hva handler dette om?** {string.Join(" ", g.About)} _(Kilde: {g.AboutBasis})_\n\n**Hva vet vi fra utviklertestene?** {string.Join(" ", g.Known)}\n\n**Hva betyr dette for deg?** {g.Meaning} {string.Join(" ", g.PlainQuestions)}\n\n**Hva bør skje videre?** {g.NextStep} _(Foreslått: {DeveloperTestReviewEngine.StatusLabel(g.SuggestedStatus)})_\n");
        File.WriteAllText(Path.Combine(outDir, "m2lb-developer-review-tracks.md"), sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>Round-2 acceptance material: every generated group of the four modules as a reviewer sees it (set BIRKNEXT_E2E_AUDIT_OUT to write it).</summary>
    [M2lbArchiveFact]
    public void Writes_the_generated_review_groups_of_the_four_modules_for_the_acceptance_review()
    {
        var inventory = Inventory("Frontend", "SkoleService", "HendelseService", "RevisjonService");
        var model = DeveloperTestReviewEngine.Build(inventory);
        model.Groups.Should().NotBeEmpty();
        var outDir = Environment.GetEnvironmentVariable("BIRKNEXT_E2E_AUDIT_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        var sb = new StringBuilder($"# Generated developer-test review groups — M2LB (Frontend, SkoleService, HendelseService, RevisjonService)\n\n{model.Declarations} tests · {model.Groups.Count} groups · rule hits: {string.Join(", ", model.RuleHits.Select(r => $"{r.Key} {r.Value}"))}\n");
        foreach (var m in model.Modules) sb.Append($"\n- {m.Module}: {m.Groups} groups, {m.Tests} tests, {m.High} high, {m.Medium} medium");
        foreach (var g in model.Groups)
        {
            sb.Append($"\n\n## {g.Module} · {g.DisplayName}  [{DeveloperTestReviewEngine.PriorityLabel(g.Priority)}]\n\n`{g.ClassName}` · {g.Tests} tests · {g.Category}\n\n**Hva er testet av utviklerne?**\n");
            foreach (var f in g.Facts) sb.Append($"- {f}\n");
            sb.Append("\n**Hva er ukjent?**\n");
            foreach (var u in g.Unknowns) sb.Append($"- {u}\n");
            sb.Append("\n**Hva bør du vurdere?**\n");
            foreach (var q in g.Questions) sb.Append($"- {(q.IsQuestion ? "" : "(merknad) ")}**{q.Rule}** {q.Text} — {q.Reason} _Bevis:_ {string.Join("; ", q.Evidence.Take(3))} _Begrensning:_ {q.Limitation}\n");
        }
        File.WriteAllText(Path.Combine(outDir, "m2lb-developer-review-groups.md"), sb.ToString(), new UTF8Encoding(false));
    }

    [M2lbArchiveFact]
    public void The_whole_archive_is_grouped_by_class_with_stable_ids_and_no_test_in_two_groups()
    {
        var inventory = Inventory("Frontend", "SkoleService", "HendelseService", "RevisjonService");
        var model = DeveloperTestReviewEngine.Build(inventory);
        model.Groups.Sum(g => g.Tests).Should().Be(inventory.Definitions.Count, "one canonical group per test");
        model.Groups.Select(g => g.GroupId).Should().OnlyHaveUniqueItems();
        model.Groups.Should().OnlyContain(g => g.Questions.All(q => q.Evidence.Count > 0 || q.Rule == "DEV-012"));
        DeveloperTestReviewEngine.Build(inventory).Groups.Select(g => g.GroupId).Should().Equal(model.Groups.Select(g => g.GroupId), "stable across builds");
        model.Groups.Count.Should().BeLessThan(inventory.Definitions.Count / 3, "review groups, not one item per test");
    }
}
