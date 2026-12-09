using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.Api.Tests.Services.Integrations;
using BirkNext.TestEvidence;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestEvidence;

/// <summary>
/// Developer Test Coverage Review (2026-12-02): the library catalog reads how a developer test verifies — from syntax only, gated by the test
/// project's package references — and the engine turns it into review groups with rule-generated questions. Synthetic fixtures; the real M2LB
/// oracle is <see cref="DeveloperTestReviewM2lbOracleTests"/>.
/// </summary>
public sealed class DeveloperTestEvidenceTests
{
    private static string Project(params string[] packages) => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            <PackageReference Include="xunit.v3" Version="1.0.0" />
            {string.Join("\n    ", packages.Select(p => $"<PackageReference Include=\"{p}\" Version=\"1.0.0\" />"))}
          </ItemGroup>
        </Project>
        """;

    private static SourceTestInventory Discover(string csproj, params (string Path, string Content)[] files)
    {
        var (workspace, error) = IqrSourceArchiveReader.Read("s.zip", IqrSourceEvidenceTests.Zip([("Shop/tests/Shop.Tests/Shop.Tests.csproj", csproj), .. files]));
        error.Should().BeNull();
        return DotNetXunitTestDiscoveryProvider.Discover(Guid.NewGuid(), "fp", "Shop", workspace!);
    }

    private static SourceTestVerification V(SourceTestInventory inventory, string method) => inventory.Definitions.Single(d => d.MethodName == method).Verification!;

    private const string Api = """
        using System.Net;
        using Shouldly;
        using Xunit;
        namespace Shop.Tests;
        public class OrderEndToEndTests(ShopWebFactory factory)
        {
            // TEST-E-01: order placed → visible in the order list
            [Fact]
            public async Task Order_IsShownInTheList()
            {
                var client = factory.CreateClient();
                var put = await client.PutAsync("/api/orders/1", null);
                put.StatusCode.ShouldBe(HttpStatusCode.Created);
                Assert.True(true, "list check needs auth mocking");
            }

            [Fact]
            public async Task Order_rows_are_counted()
            {
                var rows = await CountAsync("SELECT COUNT(*) FROM shop.orders WHERE id = 1");
                rows.ShouldBe(1);
                Assert.Equal(1, rows);
            }

            [Theory, InlineData(1), InlineData(2)]
            public void Forbidden_without_role(int id)
            {
                var status = HttpStatusCode.Forbidden;
                status.ShouldBe(HttpStatusCode.Forbidden);
            }

            [Fact]
            public void Uses_a_custom_helper_only() => AssertOrderIsValid(1);

            private static Task<int> CountAsync(string sql) => Task.FromResult(1);
            private static void AssertOrderIsValid(int id) { }
        }
        """;

    [Fact]
    public void Checks_are_read_per_library_a_status_comparison_is_an_http_status_check_and_an_always_true_assertion_is_trivial()
    {
        var inventory = Discover(Project("Shouldly", "Microsoft.AspNetCore.Mvc.Testing"), ("Shop/tests/Shop.Tests/Orders/OrderEndToEndTests.cs", Api));
        var shown = V(inventory, "Order_IsShownInTheList");
        shown.Checks.Select(c => c.Kind).Should().BeEquivalentTo([DevCheckKind.HttpStatus, DevCheckKind.Trivial], "a status comparison is not a check of the result");
        shown.Checks.Single(c => c.Kind == DevCheckKind.Trivial).Should().Match<DevRecognizedCheck>(c => c.Rule == "A-XUNIT-TRIVIAL" && c.Line == 14);
        shown.DeclaredEndToEnd.Should().Contain("TEST-E-01", "the comment on the test declares it; a label, not proof");
        shown.Doubles.Should().ContainSingle(d => d.Kind == DevDoubleKind.TestHost && d.Target == "ShopWebFactory" && d.Scope == DevEvidenceScope.Class,
            "a primary-constructor fixture is read from the original text");

        var counted = V(inventory, "Order_rows_are_counted");
        counted.Checks.Select(c => c.Kind).Should().Contain([DevCheckKind.Storage, DevCheckKind.Equality]);
        counted.Checks.Single(c => c.Kind == DevCheckKind.Storage).Rule.Should().Be("B-SQL");

        V(inventory, "Forbidden_without_role").Checks.Select(c => c.Kind).Should().Contain([DevCheckKind.HttpStatus, DevCheckKind.Authorization]);
        inventory.Definitions.Single(d => d.MethodName == "Forbidden_without_role").InlineDataRows.Should().Be(2, "a theory stays ONE declaration with its known rows");

        V(inventory, "Uses_a_custom_helper_only").Checks.Should().ContainSingle(c => c.Kind == DevCheckKind.Custom && c.Detail.Contains("AssertOrderIsValid"),
            "a helper is recorded as a call, never as proof");
    }

    [Fact]
    public void A_library_counts_only_where_the_project_references_it()
    {
        var withoutShouldly = Discover(Project(), ("Shop/tests/Shop.Tests/OrderEndToEndTests.cs", Api));
        V(withoutShouldly, "Order_rows_are_counted").Checks.Should().NotContain(c => c.Library == "Shouldly", "ShouldBe without the Shouldly package is not Shouldly");
        V(withoutShouldly, "Order_rows_are_counted").Checks.Should().Contain(c => c.Rule == "A-XUNIT-EQ", "xUnit's Assert counts in every xUnit project");
    }

    private const string Component = """
        using Bunit;
        using NSubstitute;
        using Xunit;
        namespace Shop.Tests;
        public class CartPageTests : BunitContext
        {
            private void Register() { Services.AddSingleton<ICart>(new MockCartService()); }

            [Fact]
            public void Shows_the_items()
            {
                Register();
                var prices = Substitute.For<IPriceService>();
                var cut = Render<CartPage>();
                cut.Find("li").TextContent.ShouldBe("Apple");
                cut.WaitForAssertion(() => Assert.Single(cut.FindAll("li")));
            }

            [Fact]
            public void Fluent_style_is_recognised() => 3.Should().Be(3);
        }
        """;

    [Fact]
    public void Test_doubles_are_scoped_to_the_method_or_the_class_and_bunit_is_a_component_host()
    {
        var inventory = Discover(Project("bunit", "NSubstitute", "Shouldly", "FluentAssertions"), ("Shop/tests/Shop.Tests/Modules/Cart/CartPageTests.cs", Component));
        var v = V(inventory, "Shows_the_items");
        v.Doubles.Should().Contain(d => d.Kind == DevDoubleKind.Substitute && d.Target == "IPriceService" && d.Scope == DevEvidenceScope.Method);
        v.Doubles.Should().Contain(d => d.Kind == DevDoubleKind.Fake && d.Target == "MockCartService" && d.Scope == DevEvidenceScope.Class, "registered in a helper of the class");
        v.Doubles.Should().Contain(d => d.Kind == DevDoubleKind.ComponentHost && d.Scope == DevEvidenceScope.Class, "the base type BunitContext");
        v.Checks.Select(c => c.Kind).Should().Contain([DevCheckKind.Ui, DevCheckKind.Collection]);
        V(inventory, "Fluent_style_is_recognised").Checks.Should().ContainSingle(c => c.Rule == "A-FLUENT-EQ");
    }

    [Fact]
    public void The_engine_groups_by_class_names_groups_from_the_source_and_asks_only_what_the_evidence_triggers()
    {
        var inventory = Discover(Project("Shouldly", "bunit", "NSubstitute", "Microsoft.AspNetCore.Mvc.Testing"),
            ("Shop/tests/Shop.Tests/Orders/OrderEndToEndTests.cs", Api), ("Shop/tests/Shop.Tests/Modules/Cart/CartPageTests.cs", Component));
        var model = DeveloperTestReviewEngine.Build(inventory);
        model.Declarations.Should().Be(6);
        model.Groups.Should().HaveCount(2, "one group per test class, never one per test");
        var orders = model.Groups.Single(g => g.ClassName.EndsWith("OrderEndToEndTests"));
        orders.Module.Should().Be("Shop");
        orders.DisplayName.Should().Be("Orders › Order end to end");
        orders.Questions.Select(q => q.Rule).Should().Contain(["DEV-006", "DEV-007", "DEV-008", "DEV-009", "DEV-012", "DEV-013", "DEV-015"]);
        orders.Priority.Should().Be(DevReviewPriority.High, "DEV-015: declared end-to-end with an always-true assertion");
        orders.Questions.Should().OnlyContain(q => q.Limitation.Length > 0 && q.Evidence.Count > 0 || q.Rule == "DEV-012");

        var cart = model.Groups.Single(g => g.ClassName.EndsWith("CartPageTests"));
        cart.DisplayName.Should().Be("Cart › Cart page");
        cart.Questions.Select(q => q.Rule).Should().Contain(["DEV-004", "DEV-005"]).And.NotContain(["DEV-008", "DEV-014", "DEV-015"]);
        cart.Priority.Should().Be(DevReviewPriority.Medium);

        DeveloperTestReviewEngine.Build(inventory).Groups.Select(g => (g.GroupId, g.EvidenceFingerprint)).Should().Equal(model.Groups.Select(g => (g.GroupId, g.EvidenceFingerprint)), "deterministic");
    }

    [Fact]
    public void A_bare_requirement_id_is_confirmed_only_inside_the_tests_own_module_and_never_chosen_when_ambiguous()
    {
        var mention = new SourceTestReference("FR-001", TestReferenceKind.Requirement, TestEvidenceConfidence.Confirmed, "Trait Requirement", 3);
        (string, string, string)[] catalog =
        [
            ("FR-001", "Shop/specs/001-orders/spec.md", "Orders"), ("FR-001", "Billing/specs/001-invoices/spec.md", "Invoices"),
            ("FR-002", "Shop/specs/001-orders/spec.md", "A"), ("FR-002", "Shop/specs/002-cart/spec.md", "B"),
        ];
        var confirmed = DeveloperTestReviewEngine.Resolve(mention, "Shop", catalog);
        confirmed.State.Should().Be(DevLinkState.Confirmed);
        confirmed.Specifications.Should().Equal(["Shop/specs/001-orders/spec.md"], "FR-001 of Billing is another requirement");
        DeveloperTestReviewEngine.Resolve(mention with { Id = "FR-002" }, "Shop", catalog).State.Should().Be(DevLinkState.Ambiguous);
        DeveloperTestReviewEngine.Resolve(mention with { Id = "FR-009" }, "Shop", catalog).State.Should().Be(DevLinkState.NotInModule);
        DeveloperTestReviewEngine.Resolve(mention with { Confidence = TestEvidenceConfidence.Inferred }, "Shop", catalog).State.Should().Be(DevLinkState.Mentioned, "a comment is a mention, not a link");
        DeveloperTestReviewEngine.Resolve(mention, "Shop", null).State.Should().Be(DevLinkState.Mentioned);
    }

    [Fact]
    public void Display_names_come_from_the_source_structure_and_an_unknown_library_is_reported()
    {
        DeveloperTestReviewEngine.DisplayNameOf("Frontend/tests/M2LB.Frontend.Tests/Modules/Skole/ReceivedReportsPageTests.cs", "M2LB.Frontend.Tests", "ReceivedReportsPageTests")
            .Should().Be("Skole › Received reports page");
        DeveloperTestReviewEngine.DisplayNameOf("RevisjonService/tests/M2LB.RevisjonService.Integration/FullCycleTests.cs", "M2LB.RevisjonService.Integration", "FullCycleTests")
            .Should().Be("Full cycle");
        DeveloperTestReviewEngine.ModuleOf("tests/Shop.Tests/A.cs", "Shop.Tests").Should().Be("Shop.Tests", "a generic top folder is never a module");

        var inventory = Discover(Project("NFluent"), ("Shop/tests/Shop.Tests/A.cs", "using Xunit; namespace S; public class ATests { [Fact] public void X() { Check.That(1).IsEqualTo(1); } }"));
        var model = DeveloperTestReviewEngine.Build(inventory);
        model.UnsupportedLibraries.Should().Equal("NFluent");
        model.Groups.Single().Questions.Should().Contain(q => q.Rule == "DEV-009", "no recognised check: analysis incomplete, not a finding");
    }

    private const string Mixed = """
        using Microsoft.Extensions.Options;
        using NSubstitute;
        using Shouldly;
        using Xunit;
        namespace Shop.Tests;
        public class ApiKeyAuthHandlerTests
        {
            [Fact] public void Rejects_a_missing_key() { var o = Substitute.For<IOptionsMonitor<AuthenticationSchemeOptions>>(); true.ShouldBeFalse(); }
        }
        /// <summary>FR-018: a replayed order id answers the stored outcome and changes nothing.</summary>
        public class OrderIdempotencyTests
        {
            [Fact] public void A_replay_adds_no_rows() { var rows = 1; rows.ShouldBe(1); }
        }
        public class OrderBuilderHelper { [Fact] public void Builds() { 1.ShouldBe(1); } }
        public class WidgetTests { [Fact] public void Works() { 1.ShouldBe(1); } }
        """;

    /// <summary>2026-12-03 (manual-tester review): who a group is for, and plain words from verified sources only — no type or library names.</summary>
    [Fact]
    public void Groups_are_routed_by_manual_relevance_and_explained_in_plain_words_from_verified_sources()
    {
        var inventory = Discover(Project("Shouldly", "NSubstitute", "bunit"), ("Shop/tests/Shop.Tests/Auth/Mixed.cs", Mixed), ("Shop/tests/Shop.Tests/Modules/Cart/CartPageTests.cs", Component));
        var model = DeveloperTestReviewEngine.Build(inventory, [("FR-018", "Shop/specs/001-orders/spec.md", "Duplicate orders are answered with the stored outcome")]);
        DevReviewGroup G(string cls) => model.Groups.Single(g => g.ClassName.EndsWith(cls));

        var auth = G("ApiKeyAuthHandlerTests");
        auth.Track.Should().Be(DevReviewTrack.Technical, "an authentication handler is a technical part");
        auth.Title.Should().StartWith("Autentisering:");
        auth.About.Should().Contain(a => a.Contains("identifiserer seg"));
        auth.SuggestedStatus.Should().Be(DevReviewStatus.TechnicalTestProposed);
        auth.NextStep.Should().Contain("teknisk tester");
        auth.PlainQuestions.Should().NotContain(q => q.Contains("samspillet"), "a technical double is the technical tester's question");

        var cart = G("CartPageTests");
        cart.Track.Should().Be(DevReviewTrack.Manual, "a screen users see");
        cart.Title.Should().StartWith("Skjermbilde:");
        cart.Meaning.Should().Contain("simulerte tjenester");
        cart.SuggestedStatus.Should().Be(DevReviewStatus.ManualTestProposed);
        cart.PlainQuestions.Should().Contain(q => q.Contains("ekte tjenestene"));

        var replay = G("OrderIdempotencyTests");
        replay.Track.Should().Be(DevReviewTrack.Manual, "a business rule the developers' description ties to a requirement");
        replay.About.Should().Contain(a => a.Contains("FR-018") && a.Contains("Duplicate orders are answered with the stored outcome") && a.Contains("001-orders"),
            "the requirement's own title from the catalog");
        replay.About.Should().Contain(a => a.StartsWith("Utviklernes beskrivelse (engelsk): «FR-018: a replayed order id"), "the developers' description, quoted");
        replay.Title.Should().StartWith("Duplikatbehandling:");

        G("OrderBuilderHelper").Track.Should().Be(DevReviewTrack.SupportingEvidence);
        var widget = G("WidgetTests");
        widget.Track.Should().Be(DevReviewTrack.NeedsClassification, "the source says too little");
        widget.About.Should().ContainSingle(a => a.Contains("Kilden sier lite"), "nothing is invented");
        widget.SuggestedStatus.Should().Be(DevReviewStatus.NeedsClarification);

        // The tester's texts never carry type, library or rule names (those stay in the evidence).
        foreach (var g in model.Groups)
            string.Join(" ", g.Known.Concat([g.Meaning, g.NextStep]).Concat(g.PlainQuestions)).Should().NotContainAny("NSubstitute", "IOptionsMonitor", "Substitute", "DEV-0", "bUnit", "Shouldly");
        model.Modules.Single().Tracks.Should().ContainKeys("Manual", "Technical", "SupportingEvidence", "NeedsClassification");
    }

    private const string Exposure = """
        using Shouldly;
        using Xunit;
        namespace Shop.Tests;
        /// <summary>GraphQL introspection is refused outside the Local environment. Program.cs passes allowIntrospection: IsLocal().</summary>
        public class IntrospectionTests
        {
            [Fact] public void Introspection_gives_an_error_outside_Local() { var errors = new[] { "x" }; errors.ShouldNotBeEmpty(); }
            [Fact] public void Introspection_works_in_Local() { object? data = 1; data.ShouldNotBeNull(); }
        }
        public class NitroHostTests(ShopWebFactory factory)
        {
            [Fact] public void Nitro_is_off_in_Qa() { var status = 404; status.ShouldBe(404); }
        }
        """;

    /// <summary>2026-12-09 (US 52854): GraphQL exposure tests are a technical part of their own, and DEV-016 asks whether the environment link is tested
    /// when the tests build the GraphQL setup directly instead of the service host.</summary>
    [Fact]
    public void GraphQl_exposure_tests_are_technical_and_ask_whether_the_environment_link_is_tested()
    {
        var inventory = Discover(Project("Shouldly", "Microsoft.AspNetCore.Mvc.Testing"), ("Shop/tests/Shop.Tests/GraphQL/Exposure.cs", Exposure));
        var model = DeveloperTestReviewEngine.Build(inventory);
        DevReviewGroup G(string cls) => model.Groups.Single(g => g.ClassName.EndsWith(cls));

        var introspection = G("IntrospectionTests");
        introspection.Track.Should().Be(DevReviewTrack.Technical);
        introspection.Title.Should().StartWith("GraphQL-eksponering:");
        introspection.TrackReason.Should().Contain("graphql-eksponering").And.NotContain("Kontrakttester");
        introspection.Questions.Should().ContainSingle(q => q.Rule == "DEV-016").Which.Evidence.Should().HaveCount(2);
        introspection.PlainQuestions.Should().Contain(q => q.Contains("kjørende tjeneste"));
        introspection.Priority.Should().Be(DevReviewPriority.Medium);
        introspection.PriorityReasons.Should().Contain(r => r.StartsWith("DEV-016"));

        var host = G("NitroHostTests");
        host.Title.Should().StartWith("GraphQL-eksponering:", "the class name says Nitro");
        host.Questions.Should().NotContain(q => q.Rule == "DEV-016", "the test runs the service host, so the environment link can be tested");

        DeveloperTestReviewPlainLanguage.IsGraphQlExposure("SchemaSnapshotTests", "Shop › Schema snapshot", "Pins the schema.").Should().BeFalse("a schema snapshot is a contract");
        DeveloperTestReviewPlainLanguage.IsGraphQlExposure("SecurityTests", "Shop › Security", "Schema download (SDL) is refused.").Should().BeTrue("the developers' description says so");
    }

    [Fact]
    public void Evidence_read_before_the_rules_existed_is_said_and_never_guessed()
    {
        var inventory = Discover(Project("Shouldly"), ("Shop/tests/Shop.Tests/OrderEndToEndTests.cs", Api));
        var old = inventory with { Definitions = [.. inventory.Definitions.Select(d => d with { Verification = null })] };
        var model = DeveloperTestReviewEngine.Build(old);
        model.EvidenceMissing.Should().BeTrue();
        model.Limitations[0].Should().Contain("Analyser kilden på nytt");
        model.Groups.Single().Priority.Should().Be(DevReviewPriority.NeedsClassification);
    }
}
