using System.Text.RegularExpressions;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// User Guide: task-oriented structure (grouped navigation, search, task cards), anchors that really exist, and the evidence semantics the
/// guide must state — logical Project, per-hop authentication, manual vs automated readiness, Test Data ownership, performance runtime
/// values, Results vs Compare, Documentation Drift lineage, Observed vs Verified and Unavailable vs Not configured.
/// </summary>
public sealed class UserGuidePageTests : BunitContext
{
    private static readonly string Source = string.Join("\n", DocumentationCatalog.ReadGuideSource(typeof(UserGuide).Assembly)!);
    private static readonly HashSet<string> Anchors = Regex.Matches(Source, "\\bid=\"([^\"@]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    private static readonly IReadOnlySet<string> Routes = DocumentationCatalog.DiscoverRoutes(typeof(UserGuide).Assembly);

    private static string Normalize(string text) => Regex.Replace(text, "\\s+", " ");

    [Fact]
    public void Guide_sources_include_every_section_component()
    {
        DocumentationCatalog.ReadGuideSource(typeof(UserGuide).Assembly).Should().HaveCountGreaterThan(1, "the section components are embedded beside the page");
        Anchors.Should().Contain(["overview", "project-model", "connected-systems", "test-data", "performance-test-review", "documentation-drift", "status-reference"]);
    }

    [Fact]
    public void Every_topic_and_anchor_named_by_the_guide_content_exists_exactly_once()
    {
        var all = Regex.Matches(Source, "\\bid=\"([^\"@]+)\"").Select(m => m.Groups[1].Value).ToArray();
        all.Should().OnlyHaveUniqueItems();
        foreach (var topic in UserGuideContent.Topics)
        {
            Anchors.Should().Contain(topic.Id, $"topic {topic.Title} needs its section");
            foreach (var anchor in topic.Anchors) Anchors.Should().Contain(anchor, $"anchors owned by {topic.Title} must exist");
        }
        Anchors.Should().Contain(UserGuideContent.TaskCards.Select(c => c.GuideId));
        Anchors.Should().Contain(DocumentationCatalog.Features.Select(f => f.UserGuideAnchor), "every feature's guide link resolves");
        foreach (Match link in Regex.Matches(Source, "UserGuideContent\\.Href\\(\"([^\"]+)\"\\)"))
            Anchors.Should().Contain(link.Groups[1].Value);
    }

    [Fact]
    public void Feature_learn_more_links_and_existing_deep_links_target_real_sections()
    {
        foreach (var anchor in new[] { "documentation-drift", "performance-test-review", "feature-availability", "connected-systems", "project-model", "test-data" })
            Anchors.Should().Contain(anchor);
    }

    [Fact]
    public void Task_cards_and_troubleshooting_open_real_features()
    {
        foreach (var href in UserGuideContent.TaskCards.Select(c => c.Href).Concat(UserGuideContent.Troubleshooting.Select(t => t.Href)))
            Routes.Should().Contain(DocumentationCatalog.NormalizeRoute(href), $"{href} must be a current route");
    }

    [Fact]
    public void Landing_shows_task_cards_with_purpose_when_and_open_action()
    {
        var cut = Render<UserGuide>();

        cut.Find("h1").TextContent.Should().Be("Help Center");
        var cards = cut.FindAll("[data-testid=ug-task-card]");
        cards.Select(c => c.QuerySelector(".ug-task-title")!.TextContent).Should().Contain(["Import a project", "Configure Project", "Set up Target Environment",
            "Review Connected Systems", "Prepare Test Data", "Build a performance scenario", "Review Documentation Drift"]);
        cards.Should().OnlyContain(c => c.QuerySelector(".ug-task-purpose") != null && c.QuerySelector(".ug-task-when") != null && c.QuerySelector(".ug-open-link") != null);
        cut.Find("[data-testid=ug-task-card] .ug-open-link[href='/admin/system-settings?section=target-environments&tab=project']").TextContent.Should().Contain("Open Project");
    }

    [Fact]
    public void Navigation_is_grouped_compact_and_links_every_topic()
    {
        // The full guide navigation belongs to the article view (the home shows category cards, never the whole directory).
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("/user-guide#start-here");
        var cut = Render<UserGuide>();

        cut.FindAll("[data-testid=ug-nav-group] summary").Select(s => s.TextContent).Should().Equal(UserGuideContent.Groups);
        cut.FindAll("[data-testid=ug-nav-link]").Should().HaveCount(UserGuideContent.Topics.Count);
        UserGuideContent.Groups.Should().OnlyContain(g => UserGuideContent.Topics.Count(t => t.Group == g) <= 10, "no group becomes a long ungrouped list");
        // 2026-12-06: Testing was full; the static reviews of code, data files and pipelines have their own group, so both have room.
        UserGuideContent.Groups.Should().ContainInOrder(UserGuideContent.Testing, UserGuideContent.Reviews, UserGuideContent.IntegrationE2E);
        UserGuideContent.Topics.Where(t => t.Group == UserGuideContent.Reviews).Select(t => t.Id)
            .Should().BeEquivalentTo(["test-coverage-review", "code-risk-review", "parquet-viewer", "pipeline", "infrastructure-review", "gateway-review", "robusthet", "messaging"]); // infrastructure-review: Infrastructure Review; gateway-review: Gateway Review; robusthet: Verktøy → Resilience; messaging: Messaging Review (2026-12-14)
        UserGuideContent.Topics.Count(t => t.Group == UserGuideContent.Testing).Should().BeLessThan(10, "Testing keeps room for a new topic");
        cut.FindAll("[data-testid=ug-nav-link]").Should().OnlyContain(a => a.GetAttribute("href")!.StartsWith("/user-guide#"));
    }

    [Fact]
    public void Narrow_navigation_toggle_reports_its_state()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("/user-guide#glossary");
        var cut = Render<UserGuide>();
        var toggle = cut.Find("[data-testid=ug-nav-toggle]");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        toggle.GetAttribute("aria-controls").Should().Be("ug-nav-panel");

        toggle.Click();

        cut.Find("[data-testid=ug-nav-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        cut.Find("#ug-nav-panel").ClassList.Should().Contain("is-open");
    }

    [Fact]
    public void Search_matches_titles_and_keywords_and_announces_the_result()
    {
        UserGuideContent.Search("").Should().BeEmpty();
        UserGuideContent.Search("baseline").Select(t => t.Id).Should().Contain("performance-test-review");
        UserGuideContent.Search("reporter child").Select(t => t.Id).Should().Contain("test-data");
        UserGuideContent.Search("drift").First().Id.Should().Be("documentation-drift", "title matches rank first");

        var cut = Render<UserGuide>();
        cut.Find("[data-testid=ug-search]").Input("unavailable");
        cut.FindAll("[data-testid=ug-search-result]").Select(a => a.GetAttribute("data-topic")).Should().Contain("feature-availability");
        cut.Find("[data-testid=ug-search-status]").TextContent.Should().MatchRegex("^\\d+ guide sections? match\\.$");
        cut.Find("label[for=ug-search-input]").TextContent.Should().Be("Search guide");

        cut.Find("[data-testid=ug-search]").Input("zzzz-nothing");
        cut.FindAll("[data-testid=ug-search-result]").Should().BeEmpty();
        cut.Find("[data-testid=ug-search-status]").TextContent.Should().StartWith("No guide sections match.").And.Contain("browse the categories", "an empty result offers a next step");
    }

    [Fact]
    public void Project_is_documented_as_evidence_for_the_Target_Application()
    {
        var text = Normalize(Render<UserGuide>().Find("#project-model").TextContent);

        text.Should().Contain("Target Application is the system under test; Project is its evidence.");
        text.Should().Contain("Target Application required").And.Contain("archives the previous application's evidence (never deletes it)");
        text.Should().ContainAll("Source only", "Docs only", "Contracts/schema only", "Infrastructure only", "Supporting/shared source", "multi-package project");
        text.Should().Contain("Missing code never makes a package invalid");
        text.Should().Contain("Bound is not Ready").And.Contain("Optional evidence never blocks");
        text.Should().Contain("never deletes an imported package or a Source Analysis snapshot");
    }

    [Fact]
    public void Connected_systems_document_per_hop_authentication_and_two_readiness_answers()
    {
        var text = Normalize(Render<UserGuide>().Find("#connected-systems").TextContent);

        text.Should().ContainAll("Reporter → Altinn app", "Altinn app → integration consumer (MU)", "BirkNext → Altinn");
        text.Should().Contain("There is no single “authentication”");
        text.Should().ContainAll("Blocked", "Review required", "does not block manual preparation");
        text.Should().ContainAll("Manual test readiness", "Automated BirkNext execution", "Manual readiness is not automated readiness");
        text.Should().Contain("Detection does not save").And.Contain("never applied silently");
        text.Should().Contain("Observed sign-in is evidence, not verification");
    }

    [Fact]
    public void Test_data_separates_reporter_child_assets_and_payload_from_field_values()
    {
        var text = Normalize(Render<UserGuide>().Find("#test-data").TextContent);

        text.Should().Contain("Reporter is not child").And.Contain("Not part of the XML payload");
        text.Should().Contain("Klient → Identifikator → Fodselsnummer");
        text.Should().Contain("Skolenærvær default child").And.Contain("skolenaervaer-child-default");
        text.Should().Contain("A whole XML or JSON payload asset is a payload, never a field value");
        text.Should().ContainAll("Test Data asset", "Fixed value", "Generated value", "Schema default");
        text.Should().Contain("never silently changes an approved fixture");
        text.Should().NotMatchRegex("\\b\\d{11}\\b", "no raw identifiers in examples");
    }

    [Fact]
    public void Manual_testing_guide_explains_plan_status_per_case_runs_test_rounds_and_the_report()
    {
        var cut = Render<UserGuide>();
        Normalize(cut.Find("[data-testid=guide-mt-status-placement]").TextContent)
            .Should().ContainAll("on each case in the left-hand list", "in the bar at the bottom", "filter it by status", "test group", "scenario");
        Normalize(cut.Find("[data-testid=guide-mt-plan-status]").TextContent)
            .Should().ContainAll("no status you set by hand", "worked out from its cases");
        Normalize(cut.Find("#manual-testing").TextContent)
            .Should().ContainAll("Under arbeid · 1 av 2 godkjent", "Venter på svar · N testtilfeller", "Kan ikke kjøres ennå", "Klar for kjøring · N testtilfeller",
                "Gjennomført · alle bestått", "Gjennomført med feil · N feilet");
        Normalize(cut.Find("[data-testid=guide-mt-case-execution]").TextContent)
            .Should().ContainAll("on each test case", "Bestått", "Feilet", "Blokkert", "need a comment", "only when every case passed");
        Normalize(cut.Find("[data-testid=guide-mt-test-rounds]").TextContent)
            .Should().ContainAll("Start ny testrunde", "earlier round's results are kept", "read-only", "Gå til testrunde N");
        Normalize(cut.Find("[data-testid=guide-mt-test-report]").TextContent)
            .Should().ContainAll("in Norwegian", "HTML", "JSON", "Markdown", "Feil og hindringer", "never changes them");
        foreach (var id in new[] { "plan-status", "case-execution", "test-rounds", "test-report" })
            cut.FindAll($"#{id}").Should().ContainSingle(id);
    }

    [Fact]
    public void Manual_testing_guide_states_when_a_case_is_removed_or_deleted_and_what_the_greyed_out_items_say()
    {
        var cut = Render<UserGuide>();
        cut.FindAll("#remove-or-delete").Should().ContainSingle();
        Normalize(cut.Find("[data-testid=guide-mt-remove-delete]").TextContent)
            .Should().ContainAll("Fjern fra testplanen", "Fjernet", "Ta med igjen", "Slett testtilfellet", "wrote by hand");
        Normalize(cut.Find("[data-testid=guide-mt-remove-delete-rules]").TextContent).Should().Contain("never run, reviewed or sent to Azure DevOps");
        Normalize(cut.Find("[data-testid=guide-mt-remove-delete-tooltips]").TextContent)
            .Should().ContainAll("greyed out", "grey background", "Fjernet etter kjøring", "not counted as missing");
    }

    [Fact]
    public void Manual_testing_guide_explains_the_plan_menu_and_where_a_new_case_goes()
    {
        var cut = Render<UserGuide>();
        cut.FindAll("#plan-menu").Should().ContainSingle();
        Normalize(cut.Find("[data-testid=guide-mt-plan-menu]").TextContent).Should().ContainAll("only actions on that plan", "Ny testgruppe", "← Alle testplaner", "tooltip says why");
        Normalize(cut.Find("[data-testid=guide-mt-new-case]").TextContent).Should().ContainAll("never under another test case", "same name", "where you can change it", "unsaved changes");
    }

    [Fact]
    public void Performance_guide_keeps_runtime_values_ordering_and_results_vs_compare_apart()
    {
        var text = Normalize(Render<UserGuide>().Find("#performance-test-review").TextContent);

        text.Should().ContainAll("Scenario · Workload · Thresholds · Resources", "Readiness · Run", "Results · Compare · History");
        text.Should().ContainAll("Recommended", "OpenAPI / Swagger", "GraphQL", "Live Discovery", "Manual");
        text.Should().Contain("{id}").And.Contain("Test Data is optional").And.Contain("Use as Test Data").And.Contain("never promoted automatically");
        text.Should().ContainAll("Auto-filled value", "Previous-step output", "Scenario variable", "Fixed value", "Generated value", "Observed sample");
        text.Should().ContainAll("Move up", "Move down", "cannot run before it");
        text.Should().Contain("an operation name alone is not executable");
        text.Should().Contain("A readiness check never runs a load test");
        text.Should().Contain("Results analyzes a single run").And.Contain("Full baseline comparison");
        text.Should().Contain("Response body not retained");
        text.Should().ContainAll("Request → Response", "Send validation request", "XML/XPath extraction is not supported by the k6 load engine", "never shared between users");
    }

    [Fact]
    public void Documentation_drift_lists_its_four_tabs_lineage_rule_and_neutral_absence()
    {
        var text = Normalize(Render<UserGuide>().Find("#documentation-drift").TextContent);

        text.Should().ContainAll("Overview", "Compare", "Changes", "Drift");
        text.Should().Contain("Authored intent ↔ generated documentation");
        text.Should().Contain("Revisions of the same document lineage across imports of the same project");
        text.Should().Contain("Missing evidence is not a difference");
        text.Should().ContainAll("Consistent", "Difference", "Conflict", "Ready to compare", "Not comparable");
    }

    [Fact]
    public void Unavailable_is_separate_from_not_configured_and_environment_analysis_is_unavailable()
    {
        var cut = Render<UserGuide>();
        var text = Normalize(cut.Find("#feature-availability").TextContent);

        text.Should().Contain("Configuration alone does not enable it");
        text.Should().Contain("Configuring Entra alone will not make the analysis usable");
        cut.Find("#environment-analysis").TextContent.Should().Contain("Unavailable");
        cut.Find("[data-kind=Unavailable] .ug-callout-label").TextContent.Should().Be("○Unavailable");
        Normalize(cut.Find("#feature-matrix").TextContent).Should().Contain("Unavailable");
        Source.Should().NotContain("Azure Environment Analysis", "legacy title, flagged by Documentation Health");
    }

    [Fact]
    public void Status_reference_defines_observed_verified_unavailable_and_not_configured_separately()
    {
        var cut = Render<UserGuide>();
        var terms = cut.FindAll("[data-testid=ug-status-term] th").Select(th => th.TextContent.Trim()).ToArray();

        terms.Should().Contain(["Configured", "Detected", "Bound", "Ready", "Observed", "Verified", "Partial", "Blocked", "Missing", "Unavailable", "Not configured", "Not applicable (N/A)"]);
        Normalize(cut.Find("#observed-vs-verified").ParentElement!.TextContent).Should().Contain("Observed is not verified");
        UserGuideContent.StatusTerms.Should().OnlyContain(t => t.Meaning.Length > 0 && t.NotTheSameAs.Length > 0);
    }

    [Fact]
    public void Callouts_carry_a_visible_label_and_note_semantics()
    {
        var cut = Render<UserGuide>();

        var callouts = cut.FindAll("aside.ug-callout");
        callouts.Should().NotBeEmpty();
        callouts.Should().OnlyContain(c => c.GetAttribute("role") == "note" && !string.IsNullOrWhiteSpace(c.QuerySelector(".ug-callout-label")!.TextContent));
    }

    [Fact]
    public void Sections_have_one_h2_and_focusable_titles_for_anchor_navigation()
    {
        var cut = Render<UserGuide>();

        cut.FindAll("h1").Should().HaveCount(1);
        foreach (var section in cut.FindAll("section.ug-topic"))
        {
            var title = section.QuerySelector("h2.ug-section-title");
            title.Should().NotBeNull($"section {section.Id} needs its heading");
            title!.GetAttribute("tabindex").Should().Be("-1");
            section.GetAttribute("data-topic").Should().Be(section.Id);
        }
    }

    [Fact]
    public void Guide_documentation_health_has_no_failures_and_no_legacy_terms()
    {
        var findings = DocumentationCatalog.Check(DocumentationCatalog.CurrentNavigation, DocumentationCatalog.Features, Routes, [],
            DocumentationCatalog.SettingsSections, DocumentationCatalog.TargetEnvironmentTabs, DocumentationCatalog.SourceAnalysisDomains,
            DocumentationCatalog.ReadGuideSource(typeof(UserGuide).Assembly));

        findings.Should().NotContain(f => f.Severity == "Fail");
        findings.Should().NotContain(f => f.Category == "Legacy terminology");
    }

    [Fact] // Content task 2026-12-06: Local Tester trust, AQR testplans with real calls, Skolenærvær and Kode 6/7 one click, System Settings menu
    public void Guide_content_2026_12_06_trust_real_call_testplans_one_click_and_settings_menu()
    {
        var cut = Render<UserGuide>();

        foreach (var (section, list) in new[] { ("local-tester-trust", "guide-local-tester-trust"), ("aqr-testplans", "guide-aqr-testplans"),
                     ("skolenaervaer", "guide-snt-quickrun"), ("system-settings", "guide-settings-menu") })
            cut.Find($"section#{section} [data-testid={list}]").QuerySelectorAll("li").Should().NotBeEmpty($"{section} lists its points");
        // 2026-12-11: the Kode 6/7 page moved to API Quality Review: its old anchor is a part of the AQR testplans topic, with «Kjør som»,
        // the anti-disclosure check and where results go.
        cut.FindAll("section#kode67").Should().BeEmpty();
        cut.Find("section#aqr-testplans li#kode67").TextContent.Should().Contain("Kode 6/7 – API-kall ende til ende");
        Normalize(cut.Find("section#aqr-testplans [data-testid=guide-aqr-run-as]").TextContent).Should().ContainAll("«Kjør som»", "kode67-saksbehandlere/saksbehandler-b", "never stores");
        Normalize(cut.Find("section#aqr-testplans [data-testid=guide-aqr-anti-disclosure]").TextContent).Should().ContainAll("samme svar som et barn som ikke finnes", "random id");
        cut.Find("section#aqr-testplans [data-testid=guide-aqr-write-back]").TextContent.Should().Contain("recorded in the testplan");
        cut.Find("#project-extension-cards").TextContent.Should().Contain("Prosjektutvidelser – kjør med ett klikk");
        UserGuideContent.TopicFor("kode67")!.Id.Should().Be("aqr-testplans");
        cut.FindAll("[data-testid=guide-settings-group]").Should().HaveCount(DocumentationCatalog.SettingsGroups.Count);

        var trust = Normalize(cut.Find("#local-tester-trust").TextContent);
        trust.Should().Contain("Never Production or RC").And.Contain("TargetEnvironments:Trusted").And.Contain("trust never blocks it");
        var aqr = Normalize(cut.Find("#aqr-testplans").TextContent);
        aqr.Should().ContainAll("«Verktøy»", "«GraphQL searchBarn»", "«GET /api/path/{id}»", "?plan=", "REST GET and HEAD", "«Show real values»", "the request and response of a run are kept separately", "«Hent på nytt fra BirkNext»");
        Normalize(cut.Find("#skolenaervaer").TextContent).Should().ContainAll("«Kjør alle tester»", "«Rydd opp etter kjøring»", "«Lås testperiode lokalt»", "Nothing is sent");

        UserGuideContent.TopicFor("skolenaervaer-one-click")!.Id.Should().Be("skolenaervaer");
        UserGuideContent.TopicFor("project-extension-cards")!.Id.Should().Be("technical-testing");
        UserGuideContent.TopicFor("settings-menu")!.Id.Should().Be("system-settings");
        UserGuideContent.Search("verktøy").Select(t => t.Id).Should().Contain("aqr-testplans");
        UserGuideContent.Search("local tester trust").First().Id.Should().Be("local-tester-trust");
        Regex.IsMatch(Source, "«[Pp]lan»").Should().BeFalse("Norwegian text never says a bare «plan»");
    }

    [Fact] // 2026-12-10: API Quality Review → Review real calls (captured + saved calls) and Automated testplans; Validate in plain words
    public void Guide_content_2026_12_10_review_real_calls_saved_calls_and_plain_validation()
    {
        var cut = Render<UserGuide>();
        cut.Find("section#aqr-real-calls [data-testid=guide-aqr-real-calls]").QuerySelectorAll("li").Should().HaveCountGreaterThanOrEqualTo(6);
        Normalize(cut.Find("#aqr-real-calls").TextContent).Should().ContainAll("Review real calls", "Automated testplans", "Save selected", "Edit and resend",
            "Run again", "Delete all", "saved-calls.json", "never saved", "Optional active checks");
        Normalize(cut.Find("#aqr-testplans").TextContent).Should().ContainAll("Automated testplans", "Changes for this run", "the newest 200");
        Normalize(cut.Find("[data-testid=guide-unattended-plain]").TextContent).Should().ContainAll("plain words", "Entra error 53000", "intern sone", "Technical details");
        UserGuideContent.Search("saved calls").First().Id.Should().Be("aqr-real-calls");
        Normalize(cut.Find("[data-testid=guide-aqr-run-review]").TextContent).Should().ContainAll("does not use your captured calls", "query { __typename }", "Read-only requests executed", "logical issues", "Configure fallback");
        Normalize(cut.Find("[data-testid=guide-aqr-groups]").TextContent).Should().ContainAll("REST APIs", "GraphQL APIs", "Autorisasjon › users", "Show all");
        Normalize(cut.Find("[data-testid=guide-aqr-noise]").TextContent).Should().ContainAll("_framework/*.wasm", "appsettings*.json", "Show every repeat");
        Normalize(cut.Find("[data-testid=guide-siru-counts]").TextContent).Should().ContainAll("count findings, not calls", "you or BirkNext resent");
        UserGuideContent.Search("run api quality review").First().Id.Should().Be("aqr-real-calls");
        Normalize(cut.Find("[data-testid=guide-arc-recorded]").TextContent).Should().ContainAll("records the result in the testplan", "by «API Quality Review»", "Testrapport");
        Normalize(cut.Find("[data-testid=guide-arc-verdicts]").TextContent).Should().ContainAll("Partly checked", "never gets a pass", "401/403");
        Normalize(cut.Find("[data-testid=guide-arc-us52854]").TextContent).Should().ContainAll("US 52854", "Only in Local", "Hent på nytt fra BirkNext");
        Normalize(cut.Find("[data-testid=guide-arc-archived]").TextContent).Should().Contain("greyed out");
        Normalize(cut.Find("[data-testid=guide-aqr-plan-list]").TextContent).Should().Contain("Archived");
        Normalize(cut.Find("[data-testid=guide-testplan-api-review-badge]").TextContent).Should().Contain("Sjekkes av API review");
        UserGuideContent.Search("sjekkes av api review").First().Id.Should().Be("aqr-review-checked");
    }

    [Fact] // Content task 2026-11-13: product-origin credit, tester start-up guidance, MT-7 and Relationship Review are in the existing guide
    public void Guide_content_2026_11_13_story_tester_package_relationship_review_and_reviewed_coverage()
    {
        var text = Normalize(Source);
        // The Story Behind BirkNext: inside the existing About article (no new topic, route or component), credits as requested.
        UserGuideContent.TopicFor("story")!.Id.Should().Be("about");
        text.Should().Contain("The Story Behind BirkNext").And.Contain("Built with curiosity. Tested with suspicion.")
            .And.Contain("Concept, vision &amp; requirements:</strong> Ajay Anand").And.Contain("AI-assisted development:</strong> Claude")
            .And.Contain("If you find a bug, congratulations. You're using the tool correctly.");
        text.Should().NotContainAny(["Claude is the author", "owned by Claude", "copyright"], "a product-origin credit, not an ownership claim");
        // Tester Package start-up: the real launcher name, short extract folder, automatic connection, code and diagnostics.
        UserGuideContent.TopicFor("tester-package")!.Id.Should().Be("start-here");
        text.Should().Contain("Start-BirkNext.exe").And.Contain("Extract All").And.Contain("--diagnostics").And.Contain("connected automatically");
        UserGuideContent.Troubleshooting.Where(t => t.Href == UserGuideContent.Href("tester-package")).Should().HaveCount(6, "five tester-package problems plus the older-package-than-data one (2026-12-07)");
        // Relationship Review and MT-7 reviewed coverage are explained; reviewed coverage is never execution.
        UserGuideContent.TopicFor("relationship-review")!.Id.Should().Be("traceability");
        UserGuideContent.TopicFor("reviewed-coverage")!.Id.Should().Be("traceability");
        text.Should().Contain("Similar wording never counts, and reviewed coverage is preparation, not execution");
        UserGuideContent.TopicFor("source-management")!.Id.Should().Be("source-analysis");
        text.Should().Contain("The newest import never becomes the baseline by itself");
        // The Manual testing workflow lists "Understand the system" once.
        Regex.Matches(text, "<li><strong>Understand the system</strong>").Count.Should().Be(1);
    }
}
