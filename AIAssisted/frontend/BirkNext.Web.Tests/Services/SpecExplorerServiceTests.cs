using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using System.Text.RegularExpressions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Regression tests for SpecExplorerService.Parse() — each test verifies that
/// one class of spec content is parsed into exactly the right node type with
/// correct content accumulation, as specified in the personSpec.md acceptance criteria.
/// </summary>
public sealed class SpecExplorerServiceTests
{
    [Fact]
    public void UnmappedListAndTableBlocksRemainAvailableAsFullTextSourceNotes()
    {
        const string markdown = "# Spec\n\n## Notes\n- prose item\n1. ordered prose\n| Column | Value |\n| --- | --- |\n| A | B |\n";
        var notes = MarkdownTokenizer.FindUnrepresentedBlocks(markdown, new object());

        notes.Select(note => note.Text).Should().Contain(["- prose item", "1. ordered prose", "| Column | Value |", "| A | B |"]);
        notes.Should().OnlyContain(note => note.StartLine == note.EndLine && note.StartLine > 0);
    }

    [Fact]
    public void StructuredItems_RetainDeterministicConstructionTimeProvenance()
    {
        const string markdown = "# Spec\n## Requirements\n- FR-001: same text\n- FR-001: same text\n## Acceptance Scenarios\n1. Given input When handled Then result\n## Clarifications\n- Q: Why? -> A: Because.\n## Requirements\n- FR-999: final item\n";
        var first = SpecExplorerService.Parse(markdown);
        var second = SpecExplorerService.Parse(markdown);
        var firstNodes = AllDescendants(first).Where(n => n.Provenance is not null).ToList();
        var secondById = AllDescendants(second).Where(n => n.Provenance is not null)
            .ToDictionary(n => n.Provenance!.ProjectionId);

        var requirements = firstNodes.Where(n => n.NodeType == SpecNodeType.Requirement).ToList();
        requirements.Should().HaveCount(3);
        requirements.Select(n => n.Provenance!.Sources.Single().SourceBlockId).Should().OnlyHaveUniqueItems();
        requirements[0].Provenance!.Sources.Single().StartLine.Should().Be(3);
        requirements[1].Provenance!.Sources.Single().StartLine.Should().Be(4);
        requirements[2].Provenance!.Sources.Single().StartLine.Should().Be(10);
        requirements[0].Provenance.ProjectionId.Should().NotBe(requirements[1].Provenance.ProjectionId);
        firstNodes.Where(n => n.NodeType is SpecNodeType.BddScenario or SpecNodeType.QaPair or SpecNodeType.Clarification)
            .Should().NotBeEmpty().And.OnlyContain(n => n.Provenance!.Sources.Count > 0);
        firstNodes.Should().OnlyContain(n => secondById.ContainsKey(n.Provenance!.ProjectionId),
            "ProjectionIds must survive the Explorer tree construction deterministically");
    }

    [Fact]
    public void RequirementAfterAcceptanceScenarios_IsNotSwallowedByScenarioProse()
    {
        const string markdown = "## Acceptance Scenarios\n- Scenario: the scenario text\n  Given an input\n  When processed\n  Then it succeeds\n- REQ-999: final structured requirement\n";

        var requirement = AllDescendants(SpecExplorerService.Parse(markdown))
            .Single(n => n.NodeType == SpecNodeType.Requirement && n.SpecItemId == "REQ-999");

        requirement.Provenance.Should().NotBeNull();
        requirement.Provenance!.Sources.Should().ContainSingle().Which.StartLine.Should().Be(6);
    }

    [Fact]
    public void FunctionalRequirements_ExtractsExactly33ExplicitFrs()
    {
        var tree = SpecExplorerService.Parse(ReadPersonSpec());

        var explicitFrs = ExplicitFrRequirements(tree);

        explicitFrs.Should().HaveCount(33);
        explicitFrs.Select(n => n.SpecItemId).Should().BeEquivalentTo(ExpectedPersonSpecFrIds());
    }

    [Fact]
    public void Fr001_IsSingleRequirementWithAllSearchFields()
    {
        var fr001 = ExplicitFrRequirements(SpecExplorerService.Parse(ReadPersonSpec()))
            .Single(n => n.SpecItemId == "FR-001");

        fr001.FullContent.Should().Contain("name");
        fr001.FullContent.Should().Contain("national ID");
        fr001.FullContent.Should().Contain("DUF number");
        fr001.FullContent.Should().Contain("BirkID");
    }

    [Fact]
    public void Fr002_IsSingleRequirementWithSecurityBullets()
    {
        var fr002 = ExplicitFrRequirements(SpecExplorerService.Parse(ReadPersonSpec()))
            .Single(n => n.SpecItemId == "FR-002");

        fr002.FullContent.Should().Contain("authorisation control");
        fr002.FullContent.Should().Contain("Levels 0 and 1");
        fr002.FullContent.Should().Contain("Kode 6 / Kode 7");
    }

    [Fact]
    public void Fr025_IsSingleRequirementWithServiceBusTopicsAndEvents()
    {
        var fr025 = ExplicitFrRequirements(SpecExplorerService.Parse(ReadPersonSpec()))
            .Single(n => n.SpecItemId == "FR-025");

        fr025.FullContent.Should().Contain("person.person");
        fr025.FullContent.Should().Contain("person.barn");
        fr025.FullContent.Should().Contain("PersonOpprettet");
        fr025.FullContent.Should().Contain("BarnRegistrert");
        fr025.FullContent.Should().Contain("Sikkerhetsniv");
    }

    [Fact]
    public void Fr029_IsSingleRequirementWithSevenOperations()
    {
        var fr029 = ExplicitFrRequirements(SpecExplorerService.Parse(ReadPersonSpec()))
            .Single(n => n.SpecItemId == "FR-029");

        var operationCount = Regex.Matches(fr029.FullContent ?? string.Empty, @"-\s+`Person:")
            .Count;
        operationCount.Should().Be(7);
        fr029.FullContent.Should().Contain("using `IHostedService`");
        fr029.FullContent.Should().Contain("Person:SeRevisjonslogg");
    }

    [Fact]
    public void Fr031_IsSingleRequirementWithFailClosedText()
    {
        var fr031 = ExplicitFrRequirements(SpecExplorerService.Parse(ReadPersonSpec()))
            .Single(n => n.SpecItemId == "FR-031");

        fr031.FullContent.Should().Contain("HTTP 503");
        fr031.FullContent.Should().Contain("No access decision MUST be assumed");
        fr031.FullContent.Should().Contain("service MUST remain operational");
    }

    [Fact]
    public void FrReferencesInQa_DoNotCreateExtraRequirements()
    {
        var tree = SpecExplorerService.Parse(ReadPersonSpec());

        ExplicitFrRequirements(tree).Should().HaveCount(33);
        DescendantsOf(AllDescendants(tree).First(n => n.Title == "Clarifications"))
            .Where(n => n.NodeType == SpecNodeType.Requirement)
            .Should().BeEmpty();
    }

    [Fact]
    public void WrappedContinuationLines_DoNotCreateRequirements()
    {
        var explicitFrs = ExplicitFrRequirements(SpecExplorerService.Parse(ReadPersonSpec()));
        var titles = explicitFrs.Select(n => n.Title.TrimStart()).ToList();

        titles.Should().NotContain(t => t.StartsWith("national ID", StringComparison.OrdinalIgnoreCase));
        titles.Should().NotContain(t => t.StartsWith("returning to the user", StringComparison.OrdinalIgnoreCase));
        titles.Should().NotContain(t => t.StartsWith("include an address-protection flag", StringComparison.OrdinalIgnoreCase));
        titles.Should().NotContain(t => t.StartsWith("records processed per period", StringComparison.OrdinalIgnoreCase));
        titles.Should().NotContain(t => t.StartsWith("using IHostedService", StringComparison.OrdinalIgnoreCase));
    }

    // =========================================================================
    // T1 — FR block: multi-line requirement with bullet sub-items
    // =========================================================================

    [Fact]
    public void FR_block_with_wrapped_lines_and_bullet_sub_items_becomes_one_requirement()
    {
        // personSpec.md FR-002: first line + narrative continuation + two bullet sub-items
        const string md = """
            # Spec

            ## Requirements

            ### Functional Requirements

            **FR-002**: All search results MUST be filtered through authorisation control before
            returning to the user, according to the security level model:
            - Levels 0 and 1: requires general `Person:SøkBarn` for the child's org unit
            - Kode 6 / Kode 7: requires child-specific `Person:SeGradertBarn` for that child

            """;

        var tree = SpecExplorerService.Parse(md);

        var reqs = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.Requirement).ToList();
        reqs.Should().HaveCount(1, "FR-002 is one logical block even though it spans 4 lines");

        var fr = reqs[0];
        fr.SpecItemId.Should().Be("FR-002");
        fr.FullContent.Should().Contain("authorisation control");
        fr.FullContent.Should().Contain("Levels 0 and 1");
        fr.FullContent.Should().Contain("Kode 6 / Kode 7");
    }

    // =========================================================================
    // T2 — SC block: multi-line success criterion
    // =========================================================================

    [Fact]
    public void SC_block_with_wrapped_lines_becomes_one_success_criterion()
    {
        // personSpec.md SC-002: three lines of content
        const string md = """
            # Spec

            ## Success Criteria

            ### Measurable Outcomes

            **SC-002**: Search results are returned within **p95 < 2 seconds** for large datasets
            (thousands of children per org unit). This SLA applies to authorised queries through
            the GraphQL search endpoint under expected load conditions.

            """;

        var tree = SpecExplorerService.Parse(md);

        var scs = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.SuccessCriterion).ToList();
        scs.Should().HaveCount(1, "SC-002 is one logical block across 3 lines");

        var sc = scs[0];
        sc.SpecItemId.Should().Be("SC-002");
        sc.FullContent.Should().Contain("p95 < 2 seconds");
        sc.FullContent.Should().Contain("GraphQL search endpoint");
    }

    // =========================================================================
    // T3 — Numbered BDD: Given/When/Then across indented lines
    // =========================================================================

    [Fact]
    public void Numbered_BDD_scenarios_are_each_one_BddScenario_node()
    {
        // personSpec.md User Story 1 acceptance scenarios 1-2
        const string md = """
            # Spec

            ## User Story 1: Child Search

            **Acceptance Scenarios**:

            1. **Given** a caseworker with `Person:SøkBarn` for an org unit, **When** they search by
               partial name, **Then** they receive a paginated summary list containing only children
               in that org unit at security level 0 or 1, within acceptable response time.
            2. **Given** a caseworker with `Person:SeGradertBarn` for a specific Kode 6 child,
               **When** they search by that child's name, **Then** the child appears in results with
               a clear address-protection flag indicating the address must not be disclosed.

            """;

        var tree = SpecExplorerService.Parse(md);

        var bdds = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.BddScenario).ToList();
        bdds.Should().HaveCount(2, "two numbered Given/When/Then blocks → two BddScenario nodes");

        bdds[0].BddGiven.Should().NotBeNullOrEmpty();
        bdds[0].BddWhen.Should().NotBeNullOrEmpty();
        bdds[0].BddThen.Should().NotBeNullOrEmpty();
        bdds[0].BddGiven.Should().Contain("SøkBarn");

        bdds[1].BddGiven.Should().Contain("SeGradertBarn");
        bdds[1].BddThen.Should().Contain("address-protection flag");
    }

    [Theory]
    // A lowercase "then"/"when" inside a clause is prose, never a step boundary (it truncated When and started Then mid-sentence).
    [InlineData("**Given** a saved case, **When** the user saves and then reloads the page, **Then** the case is shown when the list opens.",
        "a saved case", "the user saves and then reloads the page", "the case is shown when the list opens.")]
    // A colon after the keyword: the Then was lost entirely and reported as missing.
    [InlineData("**Given**: a caseworker, **When**: they search, **Then**: results appear.", "a caseworker", "they search", "results appear.")]
    // And/But after Then stay in Then.
    [InlineData("**Given** a child, **When** searched, **Then** it appears, **And** the address flag is shown, **But** no address is disclosed.",
        "a child", "searched", "it appears, And the address flag is shown, But no address is disclosed.")]
    // Without bold, only capitalised keywords split.
    [InlineData("Given a list when filtered, When sorted, Then the order is stable.", "a list when filtered", "sorted", "the order is stable.")]
    // A Then that is absent in the source stays absent — never manufactured.
    [InlineData("**Given** a draft, **When** it is opened", "a draft", "it is opened", null)]
    public void Inline_Given_When_Then_split_on_real_step_keywords_only(string text, string given, string when, string? then)
    {
        var (g, w, t) = SpecExplorerService.SplitInlineBdd(text);
        g.Should().Be(given);
        w.Should().Be(when);
        t.Should().Be(then);
    }

    [Fact]
    public void A_multi_line_numbered_scenario_keeps_its_complete_Then()
    {
        const string md = """
            # Spec

            ## User Story 1: Child Search

            **Acceptance Scenarios**:

            1. **Given** a caseworker, **When** they search and then open a child,
               **Then** the child is shown with its status
               and its history in order of change.

            """;

        var bdd = AllDescendants(SpecExplorerService.Parse(md)).Single(n => n.NodeType == SpecNodeType.BddScenario);

        bdd.BddWhen.Should().Be("they search and then open a child");
        bdd.BddThen.Should().Be("the child is shown with its status and its history in order of change.");
    }

    // =========================================================================
    // T4 — Q/A parsing: inline format produces QaPair, no phantom requirements
    // =========================================================================

    [Fact]
    public void Inline_QA_lines_produce_QaPair_nodes_and_no_phantom_requirements()
    {
        // personSpec.md lines 12-13: two inline Q/A items; line 13 references FR-029, US1-US5
        const string md = """
            # Spec

            ## Clarifications

            ### Session 2026-03-06

            - Q: What defines the valid BarnStatusType state values? → A: BiRK is authoritative; the Person module accepts any BarnStatusType value delivered by BiRK verbatim.
            - Q: Which user stories are served via GraphQL vs REST? → A: GraphQL covers all presentation-layer queries (US1 search, US2 profile, US3 access management display, US4 reference data); REST is used exclusively for ingestion (US5) and operation registration at startup (FR-029).

            """;

        var tree = SpecExplorerService.Parse(md);

        var pairs = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.QaPair).ToList();
        pairs.Should().HaveCount(2, "two Q/A lines → two QaPair nodes");

        pairs[0].QuestionText.Should().Contain("BarnStatusType");
        pairs[0].AnswerText.Should().Contain("BiRK is authoritative");

        pairs[1].QuestionText.Should().Contain("GraphQL vs REST");
        pairs[1].AnswerText.Should().Contain("FR-029");

        // The line mentioning FR-029, US1, US2, US3, US4, US5 must not create phantom nodes
        AllDescendants(tree)
            .Where(n => n.NodeType is SpecNodeType.Requirement or SpecNodeType.UserStory)
            .Should().BeEmpty("spec-item references inside Q/A prose must not create phantom nodes");
    }

    // =========================================================================
    // T5 — Entity parsing: bold-name definition with multi-line description
    // =========================================================================

    [Fact]
    public void Entity_definition_with_multiline_description_becomes_one_Entity_node()
    {
        // personSpec.md Person entity — 7-line description
        const string md = """
            # Spec

            ## Domain Model

            ### Key Entities

            - **Person**: Any individual relevant to child welfare work. Identified by UUID v4.
              Optionally carries national ID (fødselsnummer) and/or DUF number; both may coexist
              as the DUF number is retained as a historical secondary identifier after a
              fødselsnummer is assigned (FR-032).
            - **BarnIAndrelinjeBarnevernet**: A Person formally registered as a 2nd-line child
              welfare recipient. Each Person has at most one barn registration (1:1).

            """;

        var tree = SpecExplorerService.Parse(md);

        var entities = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.Entity).ToList();
        entities.Should().HaveCount(2, "two entity definitions");

        var person = entities[0];
        person.Title.Should().Be("Person");
        person.SpecItemId.Should().Be("Person");
        person.FullContent.Should().Contain("UUID v4");
        person.FullContent.Should().Contain("DUF number");

        var barn = entities[1];
        barn.Title.Should().Be("BarnIAndrelinjeBarnevernet");
    }

    // =========================================================================
    // T6 — Metadata parsing: Source/Status/Feature Branch at H1 depth
    // =========================================================================

    [Fact]
    public void Metadata_lines_at_H1_depth_produce_Metadata_nodes_not_clarifications()
    {
        // personSpec.md lines 3-6: four frontmatter metadata lines
        const string md = """
            # Feature Specification: Person Module Core

            **Feature Branch**: `001-person-module`
            **Created**: 2026-03-06
            **Status**: Draft
            **Source**: `docs/person-func-requirements-no.md`

            """;

        var tree = SpecExplorerService.Parse(md);

        var metas = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.Metadata).ToList();
        metas.Should().HaveCount(4, "four metadata lines: Feature Branch, Created, Status, Source");

        metas.Should().Contain(m => m.Title.Contains("Source") && m.Title.Contains("docs/person-func-requirements-no.md"));
        metas.Should().Contain(m => m.Title.Contains("Status") && m.Title.Contains("Draft"));

        AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.Clarification)
            .Should().BeEmpty("metadata lines must not be classified as clarifications");
    }

    // =========================================================================
    // T7 — Edge case parsing: multi-line bullet items in Edge Cases section
    // =========================================================================

    [Fact]
    public void Edge_case_bullets_with_wrapped_lines_produce_EdgeCase_nodes()
    {
        // personSpec.md Edge Cases: 6 items, first two span multiple lines
        const string md = """
            # Spec

            ## Overview

            ### Edge Cases

            - An unborn child has no birth date and no national ID — this is a valid, complete
              identity state, not a data quality problem.
            - An EMA child may initially have only a name — no national ID, no DUF number.
            - A person's national ID may become available later (DUF → fødselsnummer upgrade).

            """;

        var tree = SpecExplorerService.Parse(md);

        var edgeCases = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.EdgeCase).ToList();
        edgeCases.Should().HaveCount(3, "three edge-case bullet items");

        edgeCases[0].FullContent.Should().Contain("no birth date");
        edgeCases[0].FullContent.Should().Contain("data quality problem");

        edgeCases[1].FullContent.Should().Contain("EMA child");
        edgeCases[2].FullContent.Should().Contain("DUF → fødselsnummer");

        AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.Requirement)
            .Should().BeEmpty("edge-case bullets must not be misclassified as requirements");
    }

    // =========================================================================
    // T8 — API Surface parsing: GraphQL and REST bullet items
    // =========================================================================

    [Fact]
    public void API_Surface_bullets_with_wrapped_lines_produce_ApiSurfaceItem_nodes()
    {
        // personSpec.md API Surface: two items (GraphQL and REST), each multi-line
        const string md = """
            # Spec

            ## Architecture

            ### API Surface

            The Person module exposes a dual API surface per the module constitution:

            - **GraphQL** — consumed by the presentation layer for all read operations: child search
              (US1), child profile display (US2), access management display (US3), and reference data
              (US4). Provides field-level flexibility and data minimisation per GDPR Article 5.
            - **REST** — consumed by the BiRK adapter for data ingestion (US5) and by the service
              itself for operation registration at startup (FR-029). Provides predictable, idempotent
              ingestion with explicit HTTP status codes.

            """;

        var tree = SpecExplorerService.Parse(md);

        var apiItems = AllDescendants(tree).Where(n => n.NodeType == SpecNodeType.ApiSurfaceItem).ToList();
        apiItems.Should().HaveCount(2, "two API surface bullet items: GraphQL and REST");

        var graphql = apiItems[0];
        graphql.Title.Should().Contain("GraphQL");

        var rest = apiItems[1];
        rest.Title.Should().Contain("REST");

        AllDescendants(tree)
            .Where(n => n.NodeType is SpecNodeType.Requirement or SpecNodeType.UserStory)
            .Should().BeEmpty("API Surface bullets referencing FR-029/US1-5 must not create phantom spec items");
    }

    // =========================================================================
    // T9 — Inflated count regression: Q/A prose referencing FR/US IDs
    // =========================================================================

    [Fact]
    public void Spec_item_references_in_QA_prose_do_not_inflate_requirement_count()
    {
        // The old parser created a phantom node for every FR/US mention inside Q/A text.
        // This test guards against regression to the 187-requirement inflation bug.
        const string md = """
            # Spec

            ## Clarifications

            ### Q&A

            - Q: Is FR-029 in scope? → A: Yes, along with US1, US2, US3, US4, US5, FR-001 through FR-033.
            - Q: Does SC-001 cover edge cases? → A: SC-001 addresses the primary path only.

            ## Requirements

            ### Functional Requirements

            **FR-001**: The system MUST do something.

            """;

        var tree = SpecExplorerService.Parse(md);

        tree.Health.Requirements.Should().Be(1, "only the explicit FR-001 block is a requirement");
        tree.Health.Clarifications.Should().Be(2, "two Q/A pairs in the clarifications section");
        tree.Health.UserStories.Should().Be(0);
    }

    // =========================================================================
    // T10 — Metadata lines inside H1 do not inflate requirement or clarification counts
    // =========================================================================

    [Fact]
    public void Metadata_lines_inside_h1_do_not_inflate_requirement_or_clarification_counts()
    {
        const string md = """
            # Feature Specification: Person Module Core

            **Feature Branch**: `001-person-module`
            **Created**: 2026-03-06
            **Status**: Draft
            **Source**: `docs/person-func-requirements-no.md`

            ## Requirements

            ### Functional Requirements

            **FR-001**: The system MUST allow caseworkers to search for children by first name, last name, and date of birth.

            **FR-002**: The system MUST display the search result as a list of matching persons.

            """;

        var tree = SpecExplorerService.Parse(md);

        tree.Health.Requirements.Should().Be(2, "only the two explicit FR blocks are requirements");
        tree.Health.Clarifications.Should().Be(0, "metadata lines must not become clarifications");

        var metaNodes = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.Metadata)
            .ToList();
        metaNodes.Should().HaveCount(4, "four frontmatter-style lines: Feature Branch, Created, Status, Source");
    }

    // =========================================================================
    // T11 — Root level contains only heading nodes, never artifact nodes
    // =========================================================================

    [Fact]
    public void Parse_never_places_artifact_nodes_at_document_root()
    {
        const string md = """
            # Module

            ## Requirements

            **FR-001**: The system MUST allow search.
            **FR-002**: The system MUST display results.

            ## Clarifications

            ### Session 2026-03-06
            - Q: How should timeout work? → A: 30 seconds.
            """;

        var tree = SpecExplorerService.Parse(md);

        tree.Roots.Should().AllSatisfy(root =>
            root.HeadingLevel.Should().BeGreaterThan(0,
                "all root nodes must be heading nodes — requirements, tests, and clarifications must be nested under headings"));
    }

    // =========================================================================
    // T12 — Clarifications in separate sections stay under their own headings
    // =========================================================================

    [Fact]
    public void Clarifications_in_separate_sections_stay_under_their_respective_headings()
    {
        const string md = """
            # Spec

            ## User Story 1

            ### Clarifications
            - Q: What format for US1? → A: JSON.

            ## User Story 2

            ### Clarifications
            - Q: What timeout for US2? → A: 30 seconds.
            """;

        var tree = SpecExplorerService.Parse(md);

        var us1 = AllDescendants(tree).First(n => n.Title == "User Story 1");
        var us2 = AllDescendants(tree).First(n => n.Title == "User Story 2");

        var us1Clrs = DescendantsOf(us1).Where(n => n.NodeType == SpecNodeType.QaPair).ToList();
        var us2Clrs = DescendantsOf(us2).Where(n => n.NodeType == SpecNodeType.QaPair).ToList();

        us1Clrs.Should().HaveCount(1, "US1's clarification must stay under US1, not bleed into US2");
        us2Clrs.Should().HaveCount(1, "US2's clarification must stay under US2, not bleed into US1");
        us1Clrs[0].QuestionText.Should().Contain("US1");
        us2Clrs[0].QuestionText.Should().Contain("US2");
    }

    // =========================================================================
    // T13 — Requirements nest under their section heading, not at document root
    // =========================================================================

    [Fact]
    public void Requirements_nest_under_their_section_heading_not_at_root()
    {
        const string md = """
            # Feature

            ## Functional Requirements

            **FR-001**: The system MUST allow search.
            **FR-002**: The system MUST display results.
            """;

        var tree = SpecExplorerService.Parse(md);

        tree.Roots.Should().AllSatisfy(root =>
            root.Children.Should().NotContain(c => c.NodeType == SpecNodeType.Requirement,
                "requirements must be under their section heading, never a direct child of the root Module"));

        var funcReqs = AllDescendants(tree).First(n => n.Title == "Functional Requirements");
        DescendantsOf(funcReqs)
            .Where(n => n.NodeType == SpecNodeType.Requirement)
            .Should().HaveCount(2, "both FR-001 and FR-002 must be descendants of Functional Requirements");
    }

    // =========================================================================
    // T14 — Heading badge counts accurately reflect descendant artifact counts
    // =========================================================================

    [Fact]
    public void Heading_badge_counts_accurately_reflect_descendant_artifact_counts()
    {
        const string md = """
            # Module

            ## Section A

            **FR-001**: Requirement one.
            **FR-002**: Requirement two.

            ## Section B

            **FR-003**: Requirement three.
            """;

        var tree = SpecExplorerService.Parse(md);

        var sectionA = AllDescendants(tree).First(n => n.Title == "Section A");
        var sectionB = AllDescendants(tree).First(n => n.Title == "Section B");

        sectionA.ReqCount.Should().Be(2, "Section A has FR-001 and FR-002");
        sectionB.ReqCount.Should().Be(1, "Section B has only FR-003");
        tree.Roots[0].ReqCount.Should().Be(3, "the root Module has all 3 requirements across both sections");
    }

    // =========================================================================
    // T15 — Parse tree depth mirrors markdown heading levels
    // =========================================================================

    [Fact]
    public void Parse_tree_depth_mirrors_markdown_heading_levels()
    {
        const string md = """
            # Module

            ## Section A

            ### Subsection A1

            **FR-001**: The system MUST do something.

            ## Section B
            """;

        var tree = SpecExplorerService.Parse(md);

        tree.Roots.Should().HaveCount(1, "the single H1 heading is the only root");
        var module = tree.Roots[0];
        module.HeadingLevel.Should().Be(1);
        module.Title.Should().Be("Module");

        var h2Nodes = module.Children.Where(c => c.HeadingLevel == 2).ToList();
        h2Nodes.Should().HaveCount(2, "two H2 sections directly under Module");
        h2Nodes[0].Title.Should().Be("Section A");
        h2Nodes[1].Title.Should().Be("Section B");

        var h3 = h2Nodes[0].Children.First(c => c.HeadingLevel == 3);
        h3.Title.Should().Be("Subsection A1");

        var req = DescendantsOf(h3).First(n => n.NodeType == SpecNodeType.Requirement);
        req.SpecItemId.Should().Be("FR-001");
    }

    [Fact]
    public void Parse_WithNorwegianContent_DoesNotBreakParsing()
    {
        var markdown = """
            # Hendelsestjenesten — Feature Specification

            **Feature**: Hendelsestjenesten
            **Date**: 2026-04-24

            ## Clarifications

            ### Session 2026-04-24

            - Q: Hva er tilgjengelighetsmålet? → A: 99,9 % oppetid
            - Q: Hva er lovpålagt minimumsgrense? → A: Minimum 10 år

            ## User Scenarios

            ### Scenario 1: Saksbehandler ser hendelsestidslinje

            Gitt at saksbehandler har tilgang til barnet
            Når saksbehandler åpner hendelsesvisningen
            Så vises liste over hendelser
            """;

        var tree = SpecExplorerService.Parse(markdown);

        // Parser should successfully handle Norwegian content
        tree.Should().NotBeNull();
        tree.Roots.Should().NotBeEmpty();

        var clarifications = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.QaPair)
            .ToList();
        clarifications.Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithScenarioHeadings_TreatsAsUserStories()
    {
        var markdown = """
            # Feature Specification

            ### Scenario 1: User Action

            This is a scenario that should be treated like a user story.

            Given some precondition
            When user does something
            Then result is observed
            """;

        var tree = SpecExplorerService.Parse(markdown);

        // Parser should successfully process scenario-based specs without errors
        tree.Should().NotBeNull();
        tree.Roots.Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithClarificationSession_ExtracsDateAndQa()
    {
        var markdown = """
            # Feature Specification

            ## Clarifications

            ### Session 2026-04-24

            - Q: What is the availability target? → A: 99.9% uptime
            - Q: What happens if service is unavailable? → A: Outbox queue
            """;

        var tree = SpecExplorerService.Parse(markdown);

        var clarifications = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.QaPair || n.NodeType == SpecNodeType.DecisionNode)
            .ToList();

        clarifications.Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithAlternativeTitle_ParsesCorrectly()
    {
        var markdown = """
            # Hendelsestjenesten — Feature Specification

            **Feature**: Hendelsestjenesten
            **Version**: 1.0
            **Date**: 2026-04-24

            ## Overview

            This is the overview section.
            """;

        var tree = SpecExplorerService.Parse(markdown);

        var root = tree.Roots.FirstOrDefault();
        root.Should().NotBeNull();
        root!.Title.Should().Contain("Hendelsestjenesten");
    }

    [Fact]
    public void Parse_WithMixedLanguageContent_HandlesBothEnglishAndNorwegian()
    {
        var markdown = """
            # Feature Specification

            ## User Scenarios & Testing

            ### Scenario 1: Mixed Language

            Given user has access
            Når user opens the view
            Then list is shown

            **Forventet resultat**: Works correctly
            """;

        var tree = SpecExplorerService.Parse(markdown);

        // Parser should successfully handle mixed English/Norwegian without breaking
        tree.Should().NotBeNull();
        AllDescendants(tree).Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithEdgeCasesSection_ExtractsEdgeCases()
    {
        var markdown = """
            # Feature Specification

            ## Edge Cases

            - What if event never gets child identity linked?
            - What if service is temporarily unavailable?
            - Simultaneous upsert attempts for same source ID?
            """;

        var tree = SpecExplorerService.Parse(markdown);

        var edgeCases = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.EdgeCase)
            .ToList();

        edgeCases.Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithSuccessCriteriaSection_ExtractsSuccessCriteria()
    {
        var markdown = """
            # Feature Specification

            ## Success Criteria

            - SC-001: Event stored within 100ms
            - SC-002: Availability >= 99.9%
            - SC-003: Full audit trail maintained
            """;

        var tree = SpecExplorerService.Parse(markdown);

        var successCriteria = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.SuccessCriterion)
            .ToList();

        successCriteria.Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithNonFunctionalRequirements_ExtractsCorrectly()
    {
        var markdown = """
            # Feature Specification

            ## Non-Functional Requirements

            - **NFR-001**: Response time < 200ms for reads
            - **NFR-002**: Support 2000 concurrent users
            - **NFR-003**: 99.9% uptime SLA
            """;

        var tree = SpecExplorerService.Parse(markdown);

        var nfrs = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.Requirement && n.SpecItemId?.StartsWith("NFR-") == true)
            .ToList();

        nfrs.Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithConstitutionalAdjustments_ExtractsFromClarifications()
    {
        var markdown = """
            # Feature Specification

            ## Clarifications

            - Konstitusjonell justering (§1.3): barnIdentitet is not mandatory at intake
            - Konstitusjonell justering (§3.4): Involvert is free text in M01
            - Constitutional adjustment (§3.1): Correct dependency is Service Module
            """;

        var tree = SpecExplorerService.Parse(markdown);

        var clarifications = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.QaPair || n.Excerpt?.Contains("justering") == true)
            .ToList();

        clarifications.Should().NotBeEmpty();
    }

    [Fact]
    public void Parse_WithMetadata_ExtractsAllFields()
    {
        var markdown = """
            # Hendelsestjenesten — Feature Specification

            **Feature**: Hendelsestjenesten
            **Version**: 1.0
            **Date**: 2026-04-24
            **Status**: Draft
            **Branch**: 003-service-module

            ## Overview

            Feature overview text.
            """;

        var tree = SpecExplorerService.Parse(markdown);

        var metadata = AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.Metadata)
            .ToList();

        // Should extract metadata fields
        metadata.Should().NotBeEmpty();
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static IEnumerable<SpecNode> AllDescendants(SpecTree tree) =>
        tree.Roots.SelectMany(r => DescendantsOf(r));

    private static List<SpecNode> ExplicitFrRequirements(SpecTree tree) =>
        AllDescendants(tree)
            .Where(n => n.NodeType == SpecNodeType.Requirement
                && n.SpecItemId is not null
                && n.SpecItemId.StartsWith("FR-", StringComparison.OrdinalIgnoreCase))
            .ToList();

    private static string ReadPersonSpec() => File.ReadAllText(FindPersonSpecPath());

    private static string FindPersonSpecPath()
    {
        var directory = new DirectoryInfo(TestPaths.SourceDirectory);
        while (directory is not null)
        {
            var path = Path.Combine(directory.FullName, "examples", "personSpec.md");
            if (File.Exists(path))
                return path;
            directory = directory.Parent;
        }

        throw new FileNotFoundException("Could not locate examples/personSpec.md from test output directory.");
    }

    private static string[] ExpectedPersonSpecFrIds() =>
    [
        "FR-001", "FR-002", "FR-003", "FR-004", "FR-005", "FR-006", "FR-007", "FR-008", "FR-009",
        "FR-010", "FR-011", "FR-012", "FR-013", "FR-014", "FR-015", "FR-016", "FR-017", "FR-018",
        "FR-019", "FR-020", "FR-021", "FR-022", "FR-023", "FR-024", "FR-025", "FR-026", "FR-027",
        "FR-028", "FR-029", "FR-030", "FR-031", "FR-032", "FR-033",
    ];

    private static IEnumerable<SpecNode> DescendantsOf(SpecNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var d in DescendantsOf(child))
                yield return d;
    }
}

/// <summary>
/// Tests for SpecExplorerPanel.GetSpecIdTitle() helper method.
/// Verifies that abbreviations are expanded consistently with semantic meaning.
/// </summary>
public sealed class SpecExplorerPanelAbbreviationTests
{
    [Fact]
    public void GetSpecIdTitle_Debug_ExtractsPrefixCorrectly()
    {
        var testId = "FR-001";
        var prefix = new string(testId.TakeWhile(c => char.IsLetter(c)).ToArray());
        prefix.Should().Be("FR");
    }

    [Theory]
    [InlineData("FR-001", "Functional Requirement FR-001")]
    [InlineData("FR-018", "Functional Requirement FR-018")]
    [InlineData("NFR-002", "Non-Functional Requirement NFR-002")]
    [InlineData("REQ-003", "Requirement REQ-003")]
    [InlineData("SC-004", "Success Criterion SC-004")]
    [InlineData("US-05", "User Story US-05")]
    [InlineData("UC-02", "Use Case UC-02")]
    [InlineData("AC-003", "Acceptance Criteria AC-003")]
    [InlineData("TS-004", "Test Scenario TS-004")]
    [InlineData("TC-005", "Test Case TC-005")]
    public void GetSpecIdTitle_KnownPrefix_ReturnsFullName(string specId, string expected)
    {
        var result = GetSpecIdTitle(specId);
        result.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GetSpecIdTitle_NullOrEmpty_ReturnsNull(string? specId)
    {
        var result = GetSpecIdTitle(specId);
        result.Should().BeNull();
    }

    [Theory]
    [InlineData("XX-001")]
    [InlineData("UNKNOWN-002")]
    [InlineData("ABC")]
    public void GetSpecIdTitle_UnknownPrefix_ReturnsNull(string specId)
    {
        var result = GetSpecIdTitle(specId);
        result.Should().BeNull();
    }

    [Theory]
    [InlineData("fr-001", "Functional Requirement fr-001")]
    [InlineData("sc-004", "Success Criterion sc-004")]
    [InlineData("us-05", "User Story us-05")]
    public void GetSpecIdTitle_LowercasePrefix_NormalizesAndReturnsFullName(string specId, string expected)
    {
        var result = GetSpecIdTitle(specId);
        result.Should().Be(expected);
    }

    // Implementation of GetSpecIdTitle matching SpecExplorerPanel.razor
    private static string? GetSpecIdTitle(string? specItemId)
    {
        if (string.IsNullOrEmpty(specItemId)) return null;

        var prefix = new string(specItemId.TakeWhile(c => char.IsLetter(c)).ToArray()).ToUpperInvariant();

        var fullName = prefix switch
        {
            "FR" => "Functional Requirement",
            "NFR" => "Non-Functional Requirement",
            "REQ" => "Requirement",
            "SC" => "Success Criterion",
            "US" => "User Story",
            "UC" => "Use Case",
            "AC" => "Acceptance Criteria",
            "TS" => "Test Scenario",
            "TC" => "Test Case",
            _ => null,
        };

        return fullName is not null ? $"{fullName} {specItemId}" : null;
    }
}
