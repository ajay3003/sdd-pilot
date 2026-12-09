using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Scenario classification rules (2026-12-04): the engine (precedence, rules off = the earlier suggestion), the seeds written from the real archives
/// (M2LB's 48 specification documents, Tiltak 2, Terraform — alone and as components of one project), and the per-project store (defaults, user
/// changes, removed and restored default rules, reset, validation, change log).
/// </summary>
public sealed class ScenarioClassificationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-classification-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }

    private static DiscoveredScenario Spec(string path, string story, string title, string? expected = "Then the page shows it", string? storyTitle = null, string? description = null) => new()
    {
        CandidateId = "c-" + Guid.NewGuid().ToString("N")[..8], CapabilityId = ScenarioOwnership.Specification, CanonicalKey = $"scenario:{story}-1", Title = title, Purpose = title,
        ExpectedBehaviour = expected, SourceIdentity = "id-" + Guid.NewGuid().ToString("N")[..8],
        Story = new CoverageUserStory { Key = story, StoryId = story, Title = storyTitle ?? "A story", Description = description, SpecificationPath = path },
    };

    private static DiscoveredScenario Requirement(string path, string title) => new()
    {
        CandidateId = "r-" + Guid.NewGuid().ToString("N")[..8], CapabilityId = ScenarioOwnership.Specification, CanonicalKey = "requirement:FR-001", Title = title, Purpose = title,
        SourceIdentity = "rid-" + Guid.NewGuid().ToString("N")[..8], Evidence = [new("specification", path + "#FR-001")],
    };

    private static DiscoveredScenario Source(string capability, ScenarioCandidateType type, string file, string title, string? expected = "Then it is shown") => new()
    {
        CandidateId = "s-" + Guid.NewGuid().ToString("N")[..8], CapabilityId = capability, Type = type, CanonicalKey = "ui:" + title, Title = title, Purpose = title, ExpectedBehaviour = expected,
        SourceIdentity = "sid-" + Guid.NewGuid().ToString("N")[..8], Evidence = [new("source-file", file + ":12")],
    };

    private static ScenarioClassificationSettings On(params ScenarioClassificationRule[] rules) => new() { Enabled = true, Rules = [.. rules] };
    private static ScenarioClassificationRule Rule(string pattern, ScenarioTestKind kind, string? story = null, string? id = null, bool allSources = false) =>
        new() { Id = id ?? "r-" + pattern + story, Pattern = pattern, Story = story, Kind = kind, AllSources = allSources };

    // ── The engine ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Rules_off_give_exactly_the_suggestion_before_the_rules()
    {
        var cases = new[]
        {
            Spec("SkoleService/specs/001-skoleservice/spec.md", "US1", "Caseworker sees the report"),
            Spec("AutorisasjonService/specs/005-translate-adr-029/spec.md", "US2", "Developers rename identifiers to English", storyTitle: "Developers read the code"),
            Source(ScenarioOwnership.ApiContract, ScenarioCandidateType.ApiContract, "Svc/openapi.yaml", "GET /items"),
            Source(ScenarioOwnership.UiSource, ScenarioCandidateType.UiSmoke, "Web/Pages/Home.razor", "Home opens"),
            Source(ScenarioOwnership.IntegrationJourneys, ScenarioCandidateType.Integration, "packs/p.json", "Message flows"),
        };
        foreach (var c in cases)
        {
            var off = ScenarioClassification.Classify(c, ScenarioClassificationSettings.Off());
            off.Should().Be(ScenarioClassification.Default(c));
            ScenarioClassification.Classify(c, null).Should().Be(off, "no settings = rules off");
        }
        ScenarioClassification.Classify(cases[0], ScenarioClassificationSettings.Off()).Kind.Should().Be(ScenarioTestKind.Manual);
        ScenarioClassification.Classify(cases[1], ScenarioClassificationSettings.Off()).Kind.Should().Be(ScenarioTestKind.Technical, "the built-in word rule («rename», «identifiers»)");
        ScenarioClassification.Classify(cases[2], ScenarioClassificationSettings.Off()).Kind.Should().Be(ScenarioTestKind.Technical);
        ScenarioClassification.Classify(cases[3], ScenarioClassificationSettings.Off()).Kind.Should().Be(ScenarioTestKind.Technical);
        ScenarioClassification.Classify(cases[4], ScenarioClassificationSettings.Off()).Kind.Should().Be(ScenarioTestKind.Manual);
    }

    [Fact]
    public void A_story_rule_beats_a_document_rule_which_beats_a_pattern()
    {
        var settings = On(Rule("*translat*", ScenarioTestKind.Technical), Rule("Frontend/specs/007-translate-adr-029", ScenarioTestKind.Both), Rule("Frontend/specs/007-translate-adr-029", ScenarioTestKind.Manual, "US3"));
        ScenarioClassification.Classify(Spec("Frontend/specs/007-translate-adr-029/spec.md", "US3", "The audit log filter works"), settings).Kind.Should().Be(ScenarioTestKind.Manual);
        ScenarioClassification.Classify(Spec("Frontend/specs/007-translate-adr-029/spec.md", "US1", "Users see no change"), settings).Kind.Should().Be(ScenarioTestKind.Both);
        var pattern = ScenarioClassification.Classify(Spec("HendelseService/specs/003-translate-adr-029/spec.md", "US1", "Consumers see no contract change"), settings);
        pattern.Kind.Should().Be(ScenarioTestKind.Technical);
        pattern.Layer.Should().Be(ClassificationLayer.Rule);
        pattern.Reason.Should().Contain("*translat*");
    }

    [Fact]
    public void The_specification_declaration_wins_over_rules_unless_switched_off()
    {
        var declared = Spec("SkoleService/specs/001-skoleservice/spec.md", "US1", "Caseworker sees the report", description: "**Testnivå**: Teknisk");
        var settings = On(Rule("SkoleService/specs/*", ScenarioTestKind.Manual));
        ScenarioClassification.Classify(declared, settings).Should().Match<ClassificationResult>(r => r.Kind == ScenarioTestKind.Technical && r.Layer == ClassificationLayer.Declaration);
        ScenarioClassification.Classify(declared, settings with { ReadDeclarations = false }).Kind.Should().Be(ScenarioTestKind.Manual);
        var tagged = Spec("SkoleService/specs/001-skoleservice/spec.md", "US2", "[Begge] Report arrives");
        ScenarioClassification.Classify(tagged, settings).Kind.Should().Be(ScenarioTestKind.Both);
    }

    [Fact]
    public void Project_words_unclear_text_and_source_types_follow_the_settings()
    {
        var scim = Spec("AutorisasjonService/specs/004-scim-user-sync/spec.md", "US1", "User activated when assigned in Entra", expected: "Then the user is active");
        ScenarioClassification.Classify(scim, On()).Kind.Should().Be(ScenarioTestKind.Manual, "«user» is an observable word");
        var ignoring = On() with { IgnoredWords = ["user"], TechnicalWords = ["Entra"] };
        ScenarioClassification.Classify(scim, ignoring).Should().Match<ClassificationResult>(r => r.Kind == ScenarioTestKind.Technical && r.Reason.Contains("Entra"));

        var unclear = Spec("CdcReplay/specs/001/spec.md", "US1", "The replayed wire does not change", expected: "Then every body equals the baseline");
        ScenarioClassification.Classify(unclear, On()).Kind.Should().Be(ScenarioTestKind.Manual, "unclear text is manual by default");
        ScenarioClassification.Classify(unclear, On() with { UnclearText = ScenarioTestKind.Technical }).Should().Match<ClassificationResult>(r => r.Kind == ScenarioTestKind.Technical && r.Layer == ClassificationLayer.Unclear);

        var api = Source(ScenarioOwnership.ApiContract, ScenarioCandidateType.ApiContract, "Svc/openapi.yaml", "GET /items");
        ScenarioClassification.Classify(api, On() with { SourceTypes = new() { [ClassificationSourceTypes.ApiOperation] = ScenarioTestKind.Manual } }).Kind.Should().Be(ScenarioTestKind.Manual);
    }

    [Fact]
    public void Module_scope_leaves_other_modules_as_before_and_source_folder_rules_cover_code_suggestions()
    {
        var adapter = Spec("HendelseAdapter/specs/001-birk-hendelse-adapter/spec.md", "US1", "Event is delivered to Hendelsestjenesten");
        var settings = On(Rule("*Adapter/specs/*", ScenarioTestKind.Technical)) with { Modules = ["SkoleService"] };
        ScenarioClassification.ModuleOf(adapter).Should().Be("HendelseAdapter");
        ScenarioClassification.Classify(adapter, settings).Should().Be(ScenarioClassification.Default(adapter), "HendelseAdapter is outside the chosen modules");
        ScenarioClassification.Classify(adapter, settings with { Modules = [] }).Kind.Should().Be(ScenarioTestKind.Technical);

        var page = Source(ScenarioOwnership.UiSource, ScenarioCandidateType.UiFunctional, "Buf.Meldingsutveksler.Demo.DebugPanel/Pages/Status.razor", "Status shows queues");
        ScenarioClassification.Classify(page, On(Rule("Buf.Meldingsutveksler.Demo.DebugPanel/**", ScenarioTestKind.Technical))).Kind.Should().Be(ScenarioTestKind.Manual, "a document rule does not cover code");
        ScenarioClassification.Classify(page, On(Rule("Buf.Meldingsutveksler.Demo.DebugPanel/**", ScenarioTestKind.Technical, allSources: true))).Kind.Should().Be(ScenarioTestKind.Technical);
        ScenarioClassification.ModuleOf(page).Should().Be("Buf.Meldingsutveksler.Demo.DebugPanel");
    }

    [Theory]
    [InlineData("*Adapter/specs/*", "HendelseAdapter/specs/001-birk-hendelse-adapter/spec.md", true)]
    [InlineData("*Adapter/specs/*", "M2LB/PersonAdapter/specs/002-batch/spec.md", true)]
    [InlineData("*Adapter/specs/*", "SkoleService/specs/001-skoleservice/spec.md", false)]
    [InlineData("specs/006-aspire-17-modernisation", "specs/006-aspire-17-modernisation/spec.md", true)]
    [InlineData("specs/006-aspire-17-modernisation", "specs/006-aspire-17-modernisation-2/spec.md", false)]
    [InlineData("*translat*", "specs/003-cross-service-contract-translation/spec.md", true)]
    [InlineData("terraform/**", "terraform/layers/04-apps/main.tf", true)]
    [InlineData("*.Tests/**", "Buf.Meldingsutveksler.Service.Tests/Api/SendTests.cs", true)]
    public void Patterns_match_at_folder_boundaries(string pattern, string path, bool expected) =>
        ScenarioClassification.Matches(pattern, path).Should().Be(expected);

    [Fact]
    public void Rule_decisions_for_Testoversikt_and_plans_only_move_what_the_rules_move()
    {
        var skole = Spec("SkoleService/specs/001-skoleservice/spec.md", "US1", "Caseworker sees the report");
        var adapter = Spec("HendelseAdapter/specs/001/spec.md", "US1", "Event delivered");
        var settings = On(Rule("*Adapter/specs/*", ScenarioTestKind.Technical));
        var decisions = ScenarioClassification.RuleDecisions([skole, adapter], settings);
        decisions.Should().ContainKey(adapter.SourceIdentity).WhoseValue.Kind.Should().Be(ScenarioTestKind.Technical);
        decisions.Should().NotContainKey(skole.SourceIdentity, "the rules leave it manual, as the source does");
        ScenarioClassification.RuleDecisions([skole, adapter], settings with { Enabled = false }).Should().BeEmpty("rules off = nothing added");
        ScenarioClassification.RuleDecisions([skole, adapter], settings with { Modules = ["SkoleService"] }).Should().BeEmpty("outside the scope = as before");
    }

    /// <summary>2026-12-07 (Teknisk testoversikt 1485 vs Finn og forstå 1546): with the rules on, Finn og forstå's kind and the boards' placement
    /// (the work classification with the rules' decisions handed over) are the same for every kind of source and every precedence step.</summary>
    [Fact]
    public void Finn_og_forsta_and_the_boards_place_every_scenario_the_same_with_the_rules_on()
    {
        var noUi = Spec("HendelseAdapter/specs/001/spec.md", "US1", "Caseworker sees the event") with { ModuleWithoutUi = true };
        var conflicted = Source(ScenarioOwnership.ApiContract, ScenarioCandidateType.ApiContract, "Svc/openapi.yaml", "GET /conflict") with { Conflicts = [new ScenarioConflict()] };
        var documented = new DiscoveredScenario
        {
            CandidateId = "d-1", CapabilityId = E2ERules.TestSpecification, CanonicalKey = "test:TEST-E-1", Title = "Documented test", Purpose = "Documented test",
            SourceIdentity = "doc-1", Evidence = [new("test-specification", "SkoleService/specs/test-e.md#TEST-E-1")],
        };
        var cases = new[]
        {
            Spec("SkoleService/specs/001-skoleservice/spec.md", "US1", "Caseworker sees the report"),
            Spec("AutorisasjonService/specs/005-translate-adr-029/spec.md", "US2", "Developers rename identifiers to English", storyTitle: "Developers read the code"),
            Spec("CdcReplay/specs/001/spec.md", "US1", "The replayed wire does not change", expected: "Then every body equals the baseline"),
            noUi, conflicted, documented,
            Source(ScenarioOwnership.ApiContract, ScenarioCandidateType.ApiContract, "Svc/openapi.yaml", "GET /items"),
            Source(ScenarioOwnership.ApiContract, ScenarioCandidateType.SecurityAuthorization, "Svc/openapi.yaml", "GET /secured") with { RequirementIds = ["FR-001"] },
            Source(ScenarioOwnership.UiSource, ScenarioCandidateType.UiSmoke, "Web/Pages/Home.razor", "Home opens"),
            Source(ScenarioOwnership.UiSource, ScenarioCandidateType.UiFunctional, "Web/Pages/Search.razor", "Search filters"),
            Source(ScenarioOwnership.IntegrationJourneys, ScenarioCandidateType.Integration, "packs/p.json", "Message flows"),
            Source(ScenarioOwnership.DeveloperTests, ScenarioCandidateType.Integration, "Svc.Tests/SendTests.cs", "Sends"),
        };
        var settingsList = new[]
        {
            On(),
            On(Rule("*Adapter/specs/*", ScenarioTestKind.Manual), Rule("SkoleService/specs/*", ScenarioTestKind.Both)),
            On() with { UnclearText = ScenarioTestKind.Technical, SourceTypes = new() { [ClassificationSourceTypes.ApiOperation] = ScenarioTestKind.Manual, [ClassificationSourceTypes.UiPageCheck] = ScenarioTestKind.Both } },
        };
        foreach (var settings in settingsList)
        {
            var decisions = ScenarioClassification.RuleDecisions(cases, settings);
            foreach (var c in cases)
            {
                var finnOgForsta = ScenarioClassification.Classify(c, settings).Kind;
                var board = TestWorkClassifier.Classify(c, decisions.TryGetValue(c.SourceIdentity, out var d) ? d.Kind : null, byRule: decisions.ContainsKey(c.SourceIdentity));
                ScenarioClassification.WorkKindOf(board).Should().Be(finnOgForsta, $"«{c.Title}» ({c.CapabilityId}) must be placed alike");
            }
        }
        ScenarioClassification.Classify(noUi, On()).Should().Match<ClassificationResult>(r => r.Kind == ScenarioTestKind.Technical && r.Reason.Contains("ingen sider"),
            "a module without pages keeps the boards' technical proposal in Finn og forstå too");
        ScenarioClassification.Classify(noUi, ScenarioClassificationSettings.Off()).Kind.Should().Be(ScenarioTestKind.Manual, "rules off = the suggestion before the rules");
    }

    [Fact]
    public void Requirement_tags_follow_the_rules()
    {
        ScenarioClassification.RequirementReason("FR-001 The adapter forwards rows", "SkoleAdapter/specs/001-skoleadapter/spec.md", On(Rule("*Adapter/specs/*", ScenarioTestKind.Technical)))
            .Should().Contain("*Adapter/specs/*");
        ScenarioClassification.RequirementReason("FR-001 The adapter forwards rows", "SkoleAdapter/specs/001-skoleadapter/spec.md", null).Should().BeNull();
        ScenarioClassification.RequirementReason("FR-003 Rename identifiers", "x/specs/1/spec.md", On(Rule("x/specs/*", ScenarioTestKind.Manual))).Should().BeNull("a manual rule wins");
    }

    // ── Seeds (from the real archives) ────────────────────────────────────────────────────────────────────

    /// <summary>The 48 specification documents of M2LB.zip (import 2026-12-03), plus the analysis and operations documents with requirements, and what the M2LB seed makes of each whole document (story rules aside).</summary>
    public static readonly TheoryData<string, ScenarioTestKind?> M2lbDocuments = new()
    {
        { "AutorisasjonService/specs/001-translate-source-english/spec.md", ScenarioTestKind.Technical },
        { "AutorisasjonService/specs/004-scim-user-sync/spec.md", ScenarioTestKind.Technical },
        { "AutorisasjonService/specs/005-translate-adr-029/spec.md", ScenarioTestKind.Technical },
        { "CdcReplay/specs/001-translate-adr-029/spec.md", ScenarioTestKind.Technical },
        { "Frontend/specs/001-initial-dashboard/spec.md", null },
        { "Frontend/specs/002-child-search-profile/spec.md", null },
        { "Frontend/specs/003-designer-polish/spec.md", null },
        { "Frontend/specs/004-settings-devmode/spec.md", ScenarioTestKind.Technical },
        { "Frontend/specs/005-access-admin-panel/spec.md", null },
        { "Frontend/specs/006-admin-module-alignment/spec.md", null },
        { "Frontend/specs/007-translate-adr-029/spec.md", ScenarioTestKind.Technical },
        { "Frontend/specs/008-school-child-reports-page/spec.md", null },
        { "Frontend/specs/009-school-overview-page/spec.md", null },
        { "Frontend/specs/010-school-month-report-page/spec.md", null },
        { "Frontend/specs/011-school-received-reports-page/spec.md", null },
        { "HendelseAdapter/specs/001-birk-hendelse-adapter/spec.md", ScenarioTestKind.Technical },
        { "HendelseAdapter/specs/002-testcontainers-wolverine/spec.md", ScenarioTestKind.Technical },
        { "HendelseAdapter/specs/003-multi-entity-debezium/spec.md", ScenarioTestKind.Technical },
        { "HendelseAdapter/specs/004-translate-adr-029/spec.md", ScenarioTestKind.Technical },
        { "HendelseService/specs/001-hendelsestjenesten/spec.md", null },
        { "HendelseService/specs/002-fix-romning-refdata/spec.md", null },
        { "HendelseService/specs/003-translate-adr-029/spec.md", ScenarioTestKind.Technical },
        { "MeldingsutvekslerReceiver/specs/001-meldingsutveksler-receiver/spec.md", null },
        { "PersonAdapter/specs/001-birk-person-adapter/spec.md", ScenarioTestKind.Technical },
        { "PersonAdapter/specs/002-batch-cdc-self-heal/spec.md", ScenarioTestKind.Technical },
        { "PersonService/specs/001-person-module/spec.md", null },
        { "PersonService/specs/002-barn-parent-feilkode/spec.md", ScenarioTestKind.Technical },
        { "PersonService/specs/003-translate-adr-029/spec.md", ScenarioTestKind.Technical },
        { "Proxy/specs/001-proxy-initial-setup/spec.md", ScenarioTestKind.Technical },
        { "Proxy/specs/002-adr026-health-checks/spec.md", ScenarioTestKind.Technical },
        { "RevisjonService/specs/001-revisjonstjenesten-m01/spec.md", ScenarioTestKind.Technical },
        { "RevisjonService/specs/002-translate-adr-029/spec.md", ScenarioTestKind.Technical },
        { "SkoleAdapter/specs/001-skoleadapter/spec.md", ScenarioTestKind.Technical },
        { "SkoleService/specs/001-skoleservice/spec.md", null },
        { "specs/001-platform-contract-rename/spec.md", ScenarioTestKind.Technical },
        { "specs/002-operation-display-name/spec.md", ScenarioTestKind.Technical },
        { "specs/003-birkid-partial-search/spec.md", null },
        { "specs/003-cross-service-contract-translation/spec.md", ScenarioTestKind.Technical },
        { "specs/004-search-barn-tiered-detail/spec.md", null },
        { "specs/005-school-report-read-api/spec.md", null },
        { "specs/006-aspire-17-modernisation/spec.md", ScenarioTestKind.Technical },
        { "specs/006-birk-hard-delete-propagation/spec.md", ScenarioTestKind.Technical },
        { "TjenesteService/specs/001-tjenestemodul-m01/spec.md", null },
        { "TjenesteService/specs/002-birk-cdc-alignment/spec.md", ScenarioTestKind.Technical },
        { "TjenesteService/specs/003-domain-sync-self-heal/spec.md", ScenarioTestKind.Technical },
        { "TjenesteService/specs/004-child-placements-period/spec.md", ScenarioTestKind.Technical },
        { "TjenesteService/specs/005-translate-source-english/spec.md", ScenarioTestKind.Technical },
        { "TjenesteService/specs/006-remove-ingest-duplicate/spec.md", ScenarioTestKind.Technical },
        // 2026-12-04: the analysis and operations documents BirkNext also reads requirements from (SK-FR repeats of SkoleService's specification).
        { "docs/analysis/skolenaervaer.md", ScenarioTestKind.Technical },
        { "docs/analysis/skolenaervaer-code-review-dpia.md", ScenarioTestKind.Technical },
        { "docs/analysis/skolenaervaer-reference.md", ScenarioTestKind.Technical },
        { "docs/operations/skolenaervaer-pr.md", ScenarioTestKind.Technical },
    };

    private static ClassificationSeedDefinition Seed(string key) => ClassificationSeeds.All.Single(s => s.Key == key);
    private static ScenarioClassificationSettings Seeded(ClassificationSeedDefinition? seed) => ScenarioClassificationStore.Merge(null, "p", seed);

    [Fact]
    public void Every_seed_loads_validates_and_has_unique_rule_ids_across_seeds()
    {
        ClassificationSeeds.All.Select(s => s.Key).Should().BeEquivalentTo(["m2lb", "terraform", "tiltak2"]);
        ClassificationSeeds.All.SelectMany(s => s.Rules).Select(r => r.Id).Should().OnlyHaveUniqueItems();
        ClassificationSeeds.All.SelectMany(s => s.Rules).Should().OnlyContain(r => r.Origin == ClassificationRuleOrigin.Seeded && r.Enabled);
        foreach (var s in ClassificationSeeds.All) ScenarioClassificationValidation.Problem(new ScenarioClassificationSettings { Rules = s.Rules }).Should().BeNull(s.Key);
    }

    [Theory]
    [MemberData(nameof(M2lbDocuments))]
    public void M2lb_seed_classifies_every_real_specification_document(string path, ScenarioTestKind? expected)
    {
        var settings = Seeded(Seed("m2lb"));
        ScenarioClassification.RuleFor(path, null, settings)?.Kind.Should().Be(expected, path);
        if (expected is null) ScenarioClassification.RuleFor(path, null, settings).Should().BeNull(path);
    }

    [Theory]
    [InlineData("Frontend/specs/007-translate-adr-029/spec.md", "US3", ScenarioTestKind.Manual)]
    [InlineData("Frontend/specs/007-translate-adr-029/spec.md", "US1", ScenarioTestKind.Technical)]
    [InlineData("specs/003-cross-service-contract-translation/spec.md", "US5", ScenarioTestKind.Manual)]
    [InlineData("specs/002-operation-display-name/spec.md", "US3", ScenarioTestKind.Manual)]
    [InlineData("specs/006-birk-hard-delete-propagation/spec.md", "US2", ScenarioTestKind.Manual)]
    [InlineData("SkoleService/specs/001-skoleservice/spec.md", "US7", ScenarioTestKind.Technical)]
    [InlineData("SkoleService/specs/001-skoleservice/spec.md", "US1", null)]
    [InlineData("MeldingsutvekslerReceiver/specs/001-meldingsutveksler-receiver/spec.md", "US3", ScenarioTestKind.Technical)]
    [InlineData("MeldingsutvekslerReceiver/specs/001-meldingsutveksler-receiver/spec.md", "US1", null)]
    [InlineData("PersonService/specs/001-person-module/spec.md", "US5", ScenarioTestKind.Technical)]
    [InlineData("PersonService/specs/001-person-module/spec.md", "US1", null)]
    [InlineData("TjenesteService/specs/001-tjenestemodul-m01/spec.md", "US4", ScenarioTestKind.Technical)]
    [InlineData("TjenesteService/specs/001-tjenestemodul-m01/spec.md", "US1", null)]
    public void M2lb_seed_story_exceptions(string path, string story, ScenarioTestKind? expected) =>
        ScenarioClassification.RuleFor(path, story, Seeded(Seed("m2lb")))?.Kind.Should().Be(expected);

    [Fact]
    public void M2lb_is_recognised_by_its_application_key_or_its_folders_whatever_the_archive_is_called()
    {
        ClassificationSeeds.For("m2lb", [])!.Key.Should().Be("m2lb");
        ClassificationSeeds.For("m2lb-language", M2lbDocuments.Select(d => "M2LB-language/" + (string)d[0]))!.Key.Should().Be("m2lb", "the module folders identify the application");
        ClassificationSeeds.For("pyxis", ["Pyxis/specs/001/spec.md"]).Should().BeNull("a project without a seed starts without rules");
    }

    [Fact]
    public void Tiltak2_as_its_own_project_gets_folder_rules_for_its_tooling_and_keeps_the_service()
    {
        var paths = new[] { "Buf.Meldingsutveksler.Service/Api/SendController.cs", "Buf.Meldingsutveksler.SkjemaVerktoy/Validator.cs", "Buf.Meldingsutveksler.BusIntegration/Client.cs",
            "Buf.Meldingsutveksler.Demo.DebugPanel/Pages/Status.razor" };
        var seed = ClassificationSeeds.For("tiltak-2-sikkert-digitalt-okosystem", paths)!;
        seed.Key.Should().Be("tiltak2");
        var settings = Seeded(seed);
        Classify("Buf.Meldingsutveksler.Demo.DebugPanel/Pages/Status.razor").Should().Be(ScenarioTestKind.Technical);
        Classify("Buf.Meldingsutveksler.Demo.KommuneKlient/Pages/Send.razor").Should().Be(ScenarioTestKind.Technical);
        Classify("Buf.Meldingsutveksler.Service.Tests/SendTests.cs").Should().Be(ScenarioTestKind.Technical);
        Classify("Buf.Meldingsutveksler.Service/Pages/Inbox.razor").Should().Be(ScenarioTestKind.Manual, "the service keeps the built-in source types");
        ScenarioTestKind Classify(string file) =>
            ScenarioClassification.Classify(Source(ScenarioOwnership.UiSource, ScenarioCandidateType.UiFunctional, file, "Shows the inbox"), settings).Kind;
    }

    [Fact]
    public void M2lb_with_Tiltak2_and_Terraform_components_gets_all_three_seeds_each_on_its_own_folders()
    {
        var paths = M2lbDocuments.Select(d => (string)d[0])
            .Concat(["Buf.Meldingsutveksler.Service/Api/SendController.cs", "Buf.Meldingsutveksler.SkjemaVerktoy/Validator.cs", "Buf.Meldingsutveksler.BusIntegration/Client.cs"])
            .Concat(["terraform/layers/04-apps/main.tf", "docs/superpowers/specs/2026-09-03-avm-versjonsstyring-design.md"]);
        var seed = ClassificationSeeds.For(["m2lb"], paths)!;
        seed.Key.Should().Be("m2lb+terraform+tiltak2");
        var settings = Seeded(seed);
        settings.Rules.Select(r => r.Id).Should().Contain(["m2lb-adapters", "tiltak2-debug-panel", "terraform-code"]);
        settings.KnownModules.Should().Contain(["SkoleService", "Buf.Meldingsutveksler.Service"]);
        // Each seed stays on its own folders.
        ScenarioClassification.RuleFor("SkoleService/specs/001-skoleservice/spec.md", "US1", settings).Should().BeNull();
        ScenarioClassification.RuleFor("HendelseAdapter/specs/001-birk-hendelse-adapter/spec.md", null, settings)!.Id.Should().Be("m2lb-adapters");
        ScenarioClassification.RuleFor("docs/superpowers/specs/2026-09-03-avm-versjonsstyring-design.md", null, settings)!.Id.Should().Be("terraform-design-docs");
        ScenarioClassification.RuleFor("Buf.Meldingsutveksler.Demo.DebugPanel/Pages/Status.razor", null, settings, sourcesOnly: true)!.Id.Should().Be("tiltak2-debug-panel");
        ScenarioClassification.RuleFor("Frontend/src/Pages/Home.razor", null, settings, sourcesOnly: true).Should().BeNull("no seed claims the M2LB frontend code");
    }

    // ── The store ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_project_starts_with_the_rules_on_and_its_seed_and_a_host_can_start_them_off()
    {
        var seed = Seed("m2lb");
        var fresh = new ScenarioClassificationStore(_dir).Effective("m2lb", seed);
        fresh.Enabled.Should().BeTrue();
        fresh.Rules.Should().HaveCount(seed.Rules.Count);
        fresh.SeedRules.Should().HaveCount(seed.Rules.Count);
        fresh.KnownModules.Should().Contain("SkoleService");
        new ScenarioClassificationStore(_dir, defaultEnabled: false).Effective("m2lb", seed).Enabled.Should().BeFalse();
        new ScenarioClassificationStore(_dir).Effective("pyxis", null).Should().Match<ScenarioClassificationSettings>(s => s.Enabled && s.Rules.Count == 0 && s.Seed == null);
    }

    [Fact]
    public void Saving_keeps_changes_remembers_removed_defaults_adds_new_defaults_and_logs_every_change()
    {
        var seed = Seed("m2lb");
        var store = new ScenarioClassificationStore(_dir);
        var start = store.Effective("m2lb", seed);
        var changed = start.Rules.Where(r => r.Id != "m2lb-proxy").Select(r => r.Id == "m2lb-scim" ? r with { Kind = ScenarioTestKind.Manual } : r)
            .Append(new ScenarioClassificationRule { Id = "user-1", Pattern = "SkoleService2/specs/*", Kind = ScenarioTestKind.Technical }).ToList();
        var saved = store.Save("m2lb", start with { Rules = changed, TechnicalWords = ["Entra"] }, false, seed, "tester", DateTimeOffset.UtcNow);

        saved.Rules.Single(r => r.Id == "m2lb-scim").Kind.Should().Be(ScenarioTestKind.Manual);
        saved.Rules.Should().NotContain(r => r.Id == "m2lb-proxy");
        saved.RemovedSeedRules.Should().Contain("m2lb-proxy");
        saved.Rules.Single(r => r.Id == "user-1").Origin.Should().Be(ClassificationRuleOrigin.User);
        saved.History.Should().ContainSingle().Which.Summary.Should().Contain("1 regel lagt til").And.Contain("1 regel fjernet").And.Contain("1 regel endret").And.Contain("ord endret");

        // A later release ships a new default rule: it appears; the removed one stays removed; the person's change stays.
        var newer = seed with { Rules = [.. seed.Rules, new ScenarioClassificationRule { Id = "m2lb-new", Pattern = "NewModule/specs/*", Kind = ScenarioTestKind.Technical, Origin = ClassificationRuleOrigin.Seeded }] };
        var read = store.Effective("m2lb", newer);
        read.Rules.Should().Contain(r => r.Id == "m2lb-new").And.NotContain(r => r.Id == "m2lb-proxy");
        read.Rules.Single(r => r.Id == "m2lb-scim").Kind.Should().Be(ScenarioTestKind.Manual);
    }

    [Fact]
    public void Restore_default_rules_brings_back_the_seed_and_keeps_the_change_log()
    {
        var seed = Seed("m2lb");
        var store = new ScenarioClassificationStore(_dir);
        var own = new ScenarioClassificationRule { Id = "user-own", Pattern = "Own/specs/*", Kind = ScenarioTestKind.Technical };
        store.Save("m2lb", store.Effective("m2lb", seed) with { Enabled = false, Rules = [own] }, false, seed, "tester", DateTimeOffset.UtcNow);
        store.Effective("m2lb", seed).Rules.Select(r => r.Id).Should().Equal("user-own");
        var reset = store.Save("m2lb", new(), resetToSeed: true, seed, "lead", DateTimeOffset.UtcNow);
        reset.Enabled.Should().BeTrue();
        // 2026-12-09: only BirkNext's rules are rolled back; the person's own rule is kept.
        reset.Rules.Select(r => r.Id).Should().BeEquivalentTo([.. seed.Rules.Select(r => r.Id), "user-own"]);
        reset.History.Select(h => h.Summary).Should().Equal("regler slått av · 1 regel lagt til · 31 regler fjernet", "Tilbake til standardreglene (egne regler beholdt)");
    }

    [Fact]
    public void Invalid_settings_are_refused_and_nothing_is_written()
    {
        var store = new ScenarioClassificationStore(_dir);
        var bad = new ScenarioClassificationSettings { Rules = [new() { Id = "x", Pattern = "a?b", Kind = ScenarioTestKind.Technical }] };
        FluentActions.Invoking(() => store.Save("p", bad, false, null, "t", DateTimeOffset.UtcNow)).Should().Throw<ArgumentException>().WithMessage("*kan bare bruke*");
        FluentActions.Invoking(() => store.Save("p", new() { UnclearText = ScenarioTestKind.Both }, false, null, "t", DateTimeOffset.UtcNow)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => store.Save("p", new() { SourceTypes = new() { ["nope"] = ScenarioTestKind.Manual } }, false, null, "t", DateTimeOffset.UtcNow)).Should().Throw<ArgumentException>();
        store.ReadSaved("p").Should().BeNull();
    }
}
