using BirkNext.Api.Services.ActiveEventTesting;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace BirkNext.Api.Tests.Services.ActiveEventTesting;

/// <summary>
/// 2026-12-06 Local Tester trust: on a loopback-only BirkNext in Local Tester Mode, a registered Target Environment of an allowed type (default Local,
/// Development, QA) is trusted for active runs with every integration enabled — never Production or RC, never an address with a production marker,
/// and only while the switch is on. Configured TargetEnvironments:Trusted entries always win (<see cref="CompositeTrustedExecutionEnvironmentRegistry"/>).
/// </summary>
public sealed class LocalTesterTrustTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "birknext-local-tester-trust-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); } catch (IOException) { }
    }

    private static LocalTrustedExecution Local(string? mode = "true", params string[] listeners)
    {
        var local = new LocalTrustedExecution(new StubHostEnvironment(), new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [LocalTrustedExecution.ModeSetting] = mode }).Build());
        local.ObserveListeners(listeners.Length == 0 ? ["http://localhost:5000"] : listeners);
        return local;
    }

    private LocalTesterTrust Trust(LocalTrustedExecution? local = null) => new(local ?? Local(), _directory);

    private static LocalTesterTrust.RegisterRequest Register(string id, string? type = "Development", string? url = "https://m2lb.dev.example.no", string? name = "M2LB DEV") =>
        new(id, name, type, url);

    [Fact]
    public void Defaults_trust_Local_Development_and_QA_with_the_switch_on()
    {
        var trust = Trust();
        var settings = trust.Current();
        settings.Enabled.Should().BeTrue();
        settings.EnvironmentTypes.Should().Equal("Local", "Development", "QA");
        settings.ModeActive.Should().BeTrue();
        settings.Environments.Should().BeEmpty();

        foreach (var type in new[] { "Local", "Development", "QA", " qa ", "development" })
            trust.Refusal(type, "https://m2lb.dev.example.no").Should().BeNull(type);
        trust.Refusal("Development", null).Should().BeNull("an environment without an address has no production marker");
    }

    [Fact]
    public void Mode_off_or_a_non_loopback_listener_refuses_everything()
    {
        Trust(Local(mode: "false")).Refusal("Development", null).Should().StartWith("Local Tester trust needs Local Tester Mode");
        Trust(Local(mode: null)).Refusal("Development", null).Should().StartWith("Local Tester trust needs Local Tester Mode");

        var exposed = Trust(Local("true", "http://localhost:5000", "http://0.0.0.0:5000"));
        exposed.Current().ModeActive.Should().BeFalse();
        exposed.Refusal("Development", null).Should().Contain("0.0.0.0");
        exposed.Register(Register("dev-1")).Trusted.Should().BeFalse();
        exposed.Resolve("dev-1").Should().BeNull();
    }

    [Fact]
    public void The_switch_off_refuses_and_turning_it_on_again_needs_no_new_registration()
    {
        var trust = Trust();
        trust.Register(Register("dev-1")).Trusted.Should().BeTrue();

        trust.Update(new(false, null)).Enabled.Should().BeFalse();
        trust.Refusal("Development", null).Should().Contain("Local Tester trust is off");
        trust.Resolve("dev-1").Should().BeNull("turning the switch off ends the trust at once");
        trust.Reason("dev-1").Should().Contain("is off");

        trust.Update(new(true, null)).EnvironmentTypes.Should().Equal(["Local", "Development", "QA"], "types are kept when the request does not name them");
        trust.Resolve("dev-1").Should().NotBeNull("the registration was kept");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("production")]
    [InlineData("Prod")]
    [InlineData("PRD")]
    [InlineData("RC")]
    [InlineData(" rc ")]
    public void Production_and_RC_are_never_trusted(string type)
    {
        var trust = Trust();
        trust.Update(new(true, ["Local", "Development", "Test", "QA", "Production", "RC"]));
        trust.Refusal(type, null).Should().Be("Production and RC environments are never trusted by Local Tester trust.");
    }

    [Theory]
    [InlineData("Test", "of type Test")]
    [InlineData("Staging", "Staging")]
    [InlineData("", "of unknown type")]
    [InlineData(null, "of unknown type")]
    public void A_type_the_switch_does_not_cover_is_refused(string? type, string expected)
    {
        var refusal = Trust().Refusal(type, null);
        refusal.Should().StartWith("Local Tester trust covers Local, Development, QA environments");
        refusal.Should().Contain(expected.Replace("of type ", ""));
    }

    [Theory]
    [InlineData("https://m2lb-prod.example.no")]
    [InlineData("https://prd.m2lb.example.no/app")]
    [InlineData("https://m2lb.production.example.no")]
    [InlineData("https://live.example.no")]
    [InlineData("https://prodm2lb.example.no")]
    public void An_address_with_a_production_marker_is_refused(string url) =>
        Trust().Refusal("Development", url).Should().Be("The environment's address carries a production marker.");

    [Theory]
    [InlineData("https://m2lb.dev.example.no")]
    [InlineData("http://localhost:5173")]
    [InlineData("https://m2lb-qa.example.no")]
    [InlineData("not a url")]
    public void An_address_without_a_production_marker_is_accepted(string url) =>
        Trust().Refusal("QA", url).Should().BeNull();

    [Fact]
    public void Register_persists_and_Resolve_returns_an_environment_with_every_integration_enabled()
    {
        var trust = Trust();

        var result = trust.Register(Register(" dev-1 ", " Development ", " https://m2lb.dev.example.no ", " M2LB DEV "));

        result.Trusted.Should().BeTrue();
        result.Detail.Should().Contain("Development").And.Contain("every integration enabled");
        File.Exists(Path.Combine(_directory, "local-tester-trust.json")).Should().BeTrue();
        var env = trust.Resolve("dev-1")!;
        env.Should().NotBeNull();
        (env.EnvironmentId, env.DisplayName, env.EnvironmentType, env.TargetUrl).Should().Be(("dev-1", "M2LB DEV", "Development", "https://m2lb.dev.example.no"));
        env.ExecutionAllowed.Should().BeTrue();
        env.AllIntegrations.Should().BeTrue();
        env.TrustedBy.Should().Be("Local Tester trust");
        env.IntegrationIds.Should().BeEmpty();
        env.Enrolls("dev:servicebus:anything").Should().BeTrue();
        trust.Reason("dev-1").Should().Be("Trusted by Local Tester trust.");
        trust.Current().Environments.Should().ContainSingle().Which.EnvironmentId.Should().Be("dev-1");
    }

    [Fact]
    public void Register_without_a_name_uses_the_id_and_requires_an_id()
    {
        var trust = Trust();
        trust.Register(new("qa-1", null, "QA", null)).Trusted.Should().BeTrue();
        trust.Resolve("qa-1")!.DisplayName.Should().Be("qa-1");
        trust.Resolve("qa-1")!.TargetUrl.Should().BeNull();

        trust.Register(new("  ", "x", "QA", null)).Should().Be(new LocalTesterTrust.RegisterResult(false, "A Target Environment id is required."));
        trust.Register(new(new string('x', 201), "x", "QA", null)).Trusted.Should().BeFalse();
        trust.Current().Environments.Should().ContainSingle();
    }

    [Fact]
    public void A_refused_registration_is_kept_but_never_resolved()
    {
        var trust = Trust();

        var result = trust.Register(Register("prod-1", "Production", "https://m2lb.example.no"));

        result.Trusted.Should().BeFalse();
        result.Detail.Should().Contain("never trusted");
        trust.Resolve("prod-1").Should().BeNull();
        trust.Reason("prod-1").Should().Contain("never trusted");
        trust.Current().Environments.Should().ContainSingle();
        trust.Resolve("unknown").Should().BeNull();
        trust.Reason("unknown").Should().StartWith("Not registered for Local Tester trust");
    }

    [Fact]
    public void Update_keeps_only_allowed_types_in_their_catalogue_spelling()
    {
        var settings = Trust().Update(new(true, ["qa", "Production", " test ", "RC", "Local", "QA", "Staging"]));
        settings.EnvironmentTypes.Should().Equal("QA", "Test", "Local");
        LocalTesterTrust.AllowedTypes.Should().NotContain(t => t == "Production" || t == "RC");
    }

    [Fact]
    public void Removing_a_type_ends_the_trust_of_its_environments()
    {
        var trust = Trust();
        trust.Register(Register("dev-1")).Trusted.Should().BeTrue();
        trust.Update(new(true, ["QA"]));
        trust.Resolve("dev-1").Should().BeNull();
        trust.Reason("dev-1").Should().Contain("covers QA environments");
        trust.Update(new(true, []));
        trust.Refusal("QA", null).Should().StartWith("Local Tester trust covers");
    }

    [Fact]
    public void Settings_and_registrations_survive_a_new_instance_on_the_same_directory()
    {
        var first = Trust();
        first.Register(Register("dev-1"));
        first.Register(new("test-1", "M2LB Test", "Test", null));
        first.Update(new(false, ["Test", "Development"]));

        var second = Trust();
        var settings = second.Current();
        settings.Enabled.Should().BeFalse();
        settings.EnvironmentTypes.Should().Equal("Test", "Development");
        settings.Environments.Select(e => e.EnvironmentId).Should().BeEquivalentTo(["dev-1", "test-1"]);
        second.Resolve("test-1").Should().BeNull("the switch is off");

        second.Update(new(true, null));
        Trust().Resolve("test-1")!.EnvironmentType.Should().Be("Test");
    }

    [Fact]
    public void A_corrupt_settings_file_falls_back_to_the_defaults()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "local-tester-trust.json"), "{ not json");
        var settings = Trust().Current();
        settings.Enabled.Should().BeTrue();
        settings.EnvironmentTypes.Should().Equal(LocalTesterTrust.DefaultTypes);
    }

    // ── TrustedExecutionEnvironment.Enrolls ────────────────────────────────────────────────────────────────────────────

    private static TrustedExecutionEnvironment Configured(string id = "cfg-1", string type = "QA", params string[] integrations) =>
        new(id, "Configured " + id, type, true, "https://m2lb.qa.example.no", integrations, new Dictionary<string, string>());

    [Fact]
    public void Enrolls_exact_ids_for_a_configured_entry_and_everything_for_all_integrations()
    {
        var configured = Configured(integrations: ["dev:servicebus:orders"]);
        configured.Enrolls("dev:servicebus:orders").Should().BeTrue();
        configured.Enrolls("DEV:servicebus:orders").Should().BeFalse("ids compare ordinally");
        configured.Enrolls("dev:servicebus:other").Should().BeFalse();
        configured.AllIntegrations.Should().BeFalse();
        configured.TrustedBy.Should().BeNull();
        (configured with { AllIntegrations = true }).Enrolls("dev:servicebus:other").Should().BeTrue();
    }

    // ── CompositeTrustedExecutionEnvironmentRegistry ───────────────────────────────────────────────────────────────────

    [Fact]
    public void A_configured_entry_wins_over_Local_Tester_trust()
    {
        var trust = Trust();
        trust.Register(Register("cfg-1", "Development"));
        var composite = new CompositeTrustedExecutionEnvironmentRegistry(new TrustedExecutionEnvironmentRegistry([Configured(integrations: ["i-1"])]), trust);

        var env = composite.Resolve("cfg-1", out var reason)!;

        env.TrustedBy.Should().BeNull("the operator's entry is used");
        env.EnvironmentType.Should().Be("QA");
        env.IntegrationIds.Should().Equal("i-1");
        reason.Should().StartWith("Backend-owned trusted environment Configured cfg-1");
        var described = composite.Describe("cfg-1");
        (described.Trusted, described.DisplayName, described.EnvironmentType).Should().Be((true, "Configured cfg-1", "QA"));
        described.IntegrationIds.Should().Equal("i-1");
    }

    [Fact]
    public void Without_a_configured_entry_Local_Tester_trust_is_used()
    {
        var trust = Trust();
        trust.Register(Register("dev-1", "Development", name: "M2LB DEV"));
        var composite = new CompositeTrustedExecutionEnvironmentRegistry(new TrustedExecutionEnvironmentRegistry([Configured()]), trust);

        var env = composite.Resolve("dev-1", out var reason)!;

        env.TrustedBy.Should().Be("Local Tester trust");
        env.AllIntegrations.Should().BeTrue();
        reason.Should().Be("Trusted by Local Tester trust: M2LB DEV (Development), every integration enabled for active runs.");
        var described = composite.Describe("dev-1");
        described.Trusted.Should().BeTrue();
        described.ExecutionAllowed.Should().BeTrue();
        (described.DisplayName, described.EnvironmentType).Should().Be(("M2LB DEV", "Development"));
        described.IntegrationIds.Should().BeEmpty();
        described.Detail.Should().Be("Trusted by Local Tester trust (every integration enabled).");
    }

    [Fact]
    public void A_Local_environment_is_trusted_but_its_detail_states_the_active_event_rule()
    {
        var trust = Trust();
        trust.Register(Register("local-1", "Local", "http://localhost:5173", "M2LB lokal"));
        var described = new CompositeTrustedExecutionEnvironmentRegistry(new TrustedExecutionEnvironmentRegistry([]), trust).Describe("local-1");

        described.Trusted.Should().BeTrue();
        described.Detail.Should().Be(ActiveEventPolicy.EnvironmentBlock("Local") ?? "Trusted by Local Tester trust (every integration enabled).");
    }

    [Fact]
    public void When_neither_trusts_the_reason_names_both()
    {
        var trust = Trust();
        trust.Register(Register("prod-1", "Production"));
        var composite = new CompositeTrustedExecutionEnvironmentRegistry(new TrustedExecutionEnvironmentRegistry([Configured()]), trust);

        composite.Resolve("unknown", out var reason).Should().BeNull();
        reason.Should().StartWith("This environment is not a trusted execution environment in backend configuration")
            .And.Contain("Local Tester trust: Not registered for Local Tester trust");

        composite.Resolve("prod-1", out var prodReason).Should().BeNull();
        prodReason.Should().Contain("Local Tester trust: Production and RC environments are never trusted");

        var described = composite.Describe("prod-1");
        described.Trusted.Should().BeFalse();
        described.Detail.Should().Contain("TargetEnvironments:Trusted").And.Contain("Local Tester trust: Production and RC");
    }

    [Fact]
    public void Turning_the_switch_off_removes_the_fallback_but_not_the_configured_entry()
    {
        var trust = Trust();
        trust.Register(Register("dev-1"));
        var composite = new CompositeTrustedExecutionEnvironmentRegistry(new TrustedExecutionEnvironmentRegistry([Configured()]), trust);
        trust.Update(new(false, null));

        composite.Resolve("dev-1", out var reason).Should().BeNull();
        reason.Should().Contain("Local Tester trust is off");
        composite.Resolve("cfg-1", out _).Should().NotBeNull();
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "BirkNext.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
