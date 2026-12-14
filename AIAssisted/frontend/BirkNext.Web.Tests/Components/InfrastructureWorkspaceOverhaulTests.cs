using BirkNext.SourceArchitecture;
using BirkNext.SourceDomains;
using BirkNext.Ui;
using BirkNext.Web.Components.SourceDomains;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 Infrastructure overhaul (user: «Show QA related information, URLs, other details etc., using BirkNext.Ui») and the same day's
/// decision «Don't show production infrastructure». Synthetic Terraform evidence for qa, tt02 and prod (example.test hosts, no real values):
/// per environment QA first; declared / computed / derived addresses; secret values masked; comparison with the Target Environments by the
/// shared comparer; «Use as QA URL…» asks first and saves only on yes; the headline from the counts; old deep links; nothing from production
/// in the markup; kit-only markup.
/// </summary>
public sealed class InfrastructureWorkspaceOverhaulTests : BunitContext
{
    private static readonly SourceEnvironmentLabel Qa = new(SourceEnvironmentKind.QA, "qa");
    private static readonly SourceEnvironmentLabel Tt02 = new(SourceEnvironmentKind.Test, "tt02");
    private static readonly SourceEnvironmentLabel Dev = new(SourceEnvironmentKind.Development, "dev");
    private static readonly SourceEnvironmentLabel Prod = new(SourceEnvironmentKind.Production, "prod");

    /// <summary>Everything production in the fixture: none of these may reach the markup.</summary>
    private static readonly string[] ProductionValues =
        ["app-shop-prod", "shop-prod.example.test", "kv-shop-prod", "sb-shop-prod", "kv-shop-edge", "infra/prod/", "prod.tfvars", "stshopnonprod", "app-shop-prd01"];

    private const string SecretValue = "AccountKey=c2VjcmV0c2VjcmV0c2VjcmV0c2VjcmV0;EndpointSuffix=core.windows.net";

    private readonly FrontendAnalysisSettings _stored = new();
    private readonly Mock<IFrontendAnalysisSettingsService> _settings = new();
    private readonly FakeConfirm _confirm = new();

    public InfrastructureWorkspaceOverhaulTests()
    {
        _settings.SetupGet(s => s.Settings).Returns(_stored);
        _settings.SetupGet(s => s.IsLoaded).Returns(true);
        _settings.Setup(s => s.SaveAsync(It.IsAny<Microsoft.JSInterop.IJSRuntime>())).Returns(Task.CompletedTask);
        Services.AddSingleton(_settings.Object);
        Services.AddSingleton<IConfirmService>(_confirm);
    }

    private sealed class FakeConfirm : IConfirmService
    {
        public bool Answer { get; set; }
        public List<ConfirmOptions> Asked { get; } = [];
        public Task<bool> AskAsync(ConfirmOptions options) { Asked.Add(options); return Task.FromResult(Answer); }
    }

    private static InfrastructureResource R(string id, string type, string logical, string? name, InfrastructureCategory category, string detail, string file, int line,
        SourceEnvironmentLabel? env = null, List<InfrastructureSetting>? settings = null, List<InfrastructureEnvironmentName>? names = null, List<InfrastructureEnvironmentSetting>? envSettings = null) => new()
    {
        Id = id, Provider = "azurerm", ResourceType = type, LogicalName = logical, DeclaredName = name, Category = category, CategoryDetail = detail, File = file, Line = line,
        Environment = env, Settings = settings ?? [], EnvironmentNames = names ?? [], EnvironmentSettings = envSettings ?? [],
    };

    internal static SourceEvidenceDomainsSnapshot Evidence(int version = InfrastructureAutomationText.AddressAnalyzerVersion)
    {
        var baseline = SourceEvidenceDomainsUiTests.Evidence();
        var infra = baseline.Infrastructure with
        {
            AnalyzerVersion = version,
            Status = SourceDomainStatus.Complete,
            Resources =
            [
                R("infra/azurerm_linux_web_app.shop", "azurerm_linux_web_app", "shop", "app-shop-dev", InfrastructureCategory.Compute, "App Service (Linux)", "infra/main.tf", 10,
                    settings:
                    [
                        new("public_network_access_enabled", "false", "Networking", true), new("ip_restriction.rules", "2", "Networking", true),
                        new("identity.type", "SystemAssigned", "Identity", true), new("app_settings.STORAGE", SecretValue, "Configuration", true),
                    ],
                    names: [new(Qa, "app-shop-qa", "tfvars infra/qa.tfvars"), new(Tt02, "app-shop-tt02", "tfvars infra/tt02.tfvars"), new(Prod, "app-shop-prod", "tfvars infra/prod.tfvars")]),
                R("infra/azurerm_app_service_custom_hostname_binding.shop", "azurerm_app_service_custom_hostname_binding", "shop", null, InfrastructureCategory.Dns, "Custom host name", "infra/main.tf", 40,
                    settings: [new("hostname", "computed: \"shop-${var.environment}.example.test\"", "Address", false)],
                    envSettings: [new(Qa, "hostname", "shop-qa.example.test", "tfvars infra/qa.tfvars"), new(Tt02, "hostname", "shop-tt02.example.test", "tfvars infra/tt02.tfvars"),
                        new(Prod, "hostname", "shop-prod.example.test", "tfvars infra/prod.tfvars")]),
                R("infra/azurerm_cdn_frontdoor_custom_domain.shop", "azurerm_cdn_frontdoor_custom_domain", "shop", null, InfrastructureCategory.Networking, "Front Door custom domain", "infra/edge.tf", 5,
                    settings: [new("host_name", "computed: azurerm_cdn_frontdoor_endpoint.shop.host_name", "Address", false)]),
                R("infra/azurerm_key_vault.shop", "azurerm_key_vault", "shop", "kv-shop-dev", InfrastructureCategory.SecretStore, "Key Vault", "infra/main.tf", 60,
                    names: [new(Qa, "kv-shop-qa", "tfvars infra/qa.tfvars"), new(Prod, "kv-shop-prod", "tfvars infra/prod.tfvars")]),
                R("infra/azurerm_key_vault_secret.db", "azurerm_key_vault_secret", "db", "db-password", InfrastructureCategory.SecretStore, "Key Vault secret", "infra/main.tf", 70, env: Qa,
                    settings: [new("value", "[sensitive — value not shown]", "Security", false)]),
                R("infra/azurerm_servicebus_namespace.shop", "azurerm_servicebus_namespace", "shop", "sb-shop-tt02", InfrastructureCategory.Messaging, "Service Bus namespace", "infra/bus.tf", 3,
                    names: [new(Tt02, "sb-shop-tt02", "tfvars infra/tt02.tfvars"), new(Prod, "sb-shop-prod", "tfvars infra/prod.tfvars")]),
                R("infra/azurerm_log_analytics_workspace.shared", "azurerm_log_analytics_workspace", "shared", "log-shop-shared", InfrastructureCategory.Observability, "Log Analytics", "infra/main.tf", 90),
                // Production only: a resource in a prod folder, an ambiguous name, and a numbered prod name. All hidden.
                R("infra/prod/azurerm_key_vault.edge", "azurerm_key_vault", "edge", "kv-shop-edge", InfrastructureCategory.SecretStore, "Key Vault", "infra/prod/edge.tf", 1, env: Prod),
                R("infra/azurerm_storage_account.nonprod", "azurerm_storage_account", "nonprod", "stshopnonprod", InfrastructureCategory.Storage, "Storage account", "infra/main.tf", 100),
                R("infra/azurerm_linux_web_app.legacy", "azurerm_linux_web_app", "legacy", "app-shop-prd01", InfrastructureCategory.Compute, "App Service (Linux)", "infra/legacy.tf", 1),
            ],
            Environments = [new(Qa, ["infra/qa.tfvars"], "tfvars file name"), new(Tt02, ["infra/tt02.tfvars"], "tfvars file name"),
                new(Prod, ["infra/prod.tfvars"], "tfvars file name"), new(Dev, ["infra/dev.tfvars"], "tfvars file name")],
            Dependencies = [],
            AccessAssignments = [],
            Variables = [new InfrastructureVariable { Name = "environment", DefaultState = "literal", SafeDefault = "dev", File = "infra/variables.tf", Line = 1,
                Values = [new(Qa, "infra/qa.tfvars", 1, "literal", "qa"), new(Prod, "infra/prod.tfvars", 1, "literal", "prod")] }],
        };
        return baseline with { Infrastructure = infra };
    }

    private void Target(string id, string name, FrontendEnvironmentType type, string? url = null, string? rest = null) =>
        _stored.Profiles.Add(new FrontendAnalysisProfile { Id = id, Name = name, EnvironmentType = type, TargetUrl = url, RestBaseUrl = rest });

    private IRenderedComponent<InfrastructureWorkspace> Page(string? tab = null, SourceEvidenceDomainsSnapshot? evidence = null) =>
        Render<InfrastructureWorkspace>(p => p.Add(x => x.Evidence, evidence ?? Evidence()).Add(x => x.InitialTab, tab));

    [Fact]
    public void Per_environment_is_the_first_tab_and_QA_comes_first_then_TT02()
    {
        var cut = Page();
        cut.Find("[data-testid=infrastructure-workspace]").GetAttribute("data-tab").Should().Be("environments");
        var envs = cut.FindAll("[data-testid=sd-infra-env]").Select(e => e.GetAttribute("data-env")).ToList();
        envs.Should().Equal("qa-qa", "test-tt02", "development-dev", InfrastructureEnvironmentPresentation.NotTiedKey);
        cut.FindAll("[data-testid=sd-infra-env]")[0].HasAttribute("open").Should().BeTrue("QA opens first");
        cut.FindAll("[data-testid=sd-infra-env]")[1].HasAttribute("open").Should().BeFalse();
        var qa = cut.FindAll("[data-testid=sd-infra-env]")[0];
        qa.QuerySelectorAll("[data-testid=sd-infra-env-section]").Select(s => s.GetAttribute("data-section")).Should()
            .Equal("addresses", "apps", "messaginganddata", "access", "reachability", "secrets");
        qa.TextContent.Should().Contain("app-shop-qa").And.Contain("shop-qa.example.test").And.Contain("kv-shop-qa").And.NotContain("app-shop-tt02");
        cut.FindAll("[data-testid=sd-infra-env]")[1].TextContent.Should().Contain("sb-shop-tt02").And.Contain("shop-tt02.example.test");
    }

    [Fact]
    public void Addresses_say_declared_computed_or_derived_with_file_and_line()
    {
        var cut = Page();
        var qaFacts = cut.FindAll("[data-testid=sd-infra-env]")[0].QuerySelectorAll("[data-testid=sd-infra-fact][data-section=addresses]");
        qaFacts.Should().Contain(f => f.GetAttribute("data-state") == "Declared" && f.TextContent.Contains("shop-qa.example.test") && f.GetAttribute("data-location") == "infra/main.tf:40");
        qaFacts.Should().Contain(f => f.GetAttribute("data-state") == "Derived" && f.TextContent.Contains("https://app-shop-qa.azurewebsites.net"));
        var notTied = cut.Find($"[data-testid=sd-infra-env][data-env={InfrastructureEnvironmentPresentation.NotTiedKey}]");
        var computed = notTied.QuerySelectorAll("[data-testid=sd-infra-fact][data-state=Computed]");
        computed.Should().Contain(f => f.TextContent.Contains("Computed: azurerm_cdn_frontdoor_endpoint.shop.host_name"));
        computed.Should().OnlyContain(f => f.QuerySelector("[data-testid=sd-infra-use-url]") == null, "a computed value is never offered as a URL");
    }

    [Fact]
    public void Secret_values_are_masked_and_Key_Vaults_show_names_only()
    {
        var cut = Page();
        cut.Markup.Should().NotContain("c2VjcmV0c2VjcmV0").And.NotContain("AccountKey=");
        var secrets = cut.FindAll("[data-testid=sd-infra-env]")[0].QuerySelector("[data-testid=sd-infra-env-section][data-section=secrets]")!;
        secrets.TextContent.Should().Contain("kv-shop-qa").And.Contain("db-password").And.Contain("Name only");
        InfrastructureEnvironmentPresentation.Mask(SecretValue).Should().Be(InfrastructureEnvironmentPresentation.Masked);
        InfrastructureEnvironmentPresentation.Mask("shop-qa.example.test").Should().Be("shop-qa.example.test");
        InfrastructureEnvironmentPresentation.Mask("11111111-2222-3333-4444-555555555555").Should().NotBe(InfrastructureEnvironmentPresentation.Masked);
        cut.Find("[data-testid=sd-infra-tab-resources]").Click();
        cut.FindAll("[data-testid=sd-infra-resources-all] [data-testid=sd-infra-settings-toggle]")[0].Click();
        cut.Find("[data-testid=sd-infra-settings]").TextContent.Should().Contain(InfrastructureEnvironmentPresentation.Masked).And.NotContain("AccountKey");
    }

    [Fact]
    public void Production_is_not_shown_anywhere_and_the_page_says_so()
    {
        var cut = Page();
        foreach (var tab in new[] { "environments", "resources", "access", "evidence" })
        {
            cut.Find($"[data-testid=sd-infra-tab-{tab}]").Click();
            foreach (var value in ProductionValues) cut.Markup.Should().NotContain(value, $"production never reaches the {tab} tab");
        }
        cut.FindAll("[data-testid=sd-infra-env]").Should().NotContain(e => e.GetAttribute("data-kind") == "Production");
        cut.Find("[data-testid=sd-infra-production-note]").TextContent.Should().Contain(InfrastructureProduction.Notice);
        cut.Find("[data-testid=sd-infra-production-hidden]").TextContent.Should().Contain("3 resources hidden because they may belong to production");
        cut.FindAll("button, input").Should().NotContain(e => e.TextContent.Contains("production", StringComparison.OrdinalIgnoreCase), "there is no switch to reveal production");
    }

    [Fact]
    public void Ambiguous_names_count_as_production()
    {
        foreach (var name in new[] { "app-prod", "kv-shop-prd", "stshopnonprod", "app-shop-prd01", "live-shop", "product-api" })
            InfrastructureProduction.Marked(name).Should().BeTrue(name);
        foreach (var name in new[] { "app-shop-qa", "sb-shop-tt02", "kv-preprod", "deliver-api", "app-shop-dev" })
            InfrastructureProduction.Marked(name).Should().BeFalse(name);
    }

    [Fact]
    public void The_headline_is_computed_from_the_same_counts_as_its_tags()
    {
        var cut = Page();
        var groups = InfrastructureEnvironmentPresentation.Groups(Evidence().Infrastructure);
        var (headline, status, counts) = InfrastructureEnvironmentPresentation.Summary(Evidence().Infrastructure, groups);
        cut.Find("[data-testid=sd-infra-headline]").TextContent.Should().Contain(headline);
        headline.Should().StartWith("7 resources declared in Terraform, 3 environments");
        counts.Select(c => c.Text).Should().Contain(["7 resources", "3 environments"]);
        cut.Find("[data-testid=sd-infra-count-resources]").TextContent.Should().Contain("7 resources");
        status.Should().NotBe(CheckState.Passed, "declared evidence is never shown greener than its details");
    }

    [Fact]
    public void Comparison_says_matches_differs_or_not_configured()
    {
        Target("t-qa", "Shop QA", FrontendEnvironmentType.QA, url: "https://shop-qa.example.test/");
        Target("t-tt02", "Shop TT02", FrontendEnvironmentType.Test, url: "https://other.example.test");
        Target("t-dev", "Shop Dev", FrontendEnvironmentType.Development);
        Target("t-prod", "Shop Prod", FrontendEnvironmentType.Production, url: "https://shop-prod.example.test");
        var cut = Page();
        string State(int env, string field) => cut.FindAll("[data-testid=sd-infra-env]")[env].QuerySelector($"[data-testid=sd-infra-compare-row][data-field={field}]")!.GetAttribute("data-state")!;
        State(0, "frontend").Should().Be(nameof(InfraCompareState.Matches));
        State(1, "frontend").Should().Be(nameof(InfraCompareState.Differs));
        cut.FindAll("[data-testid=sd-infra-env]")[1].QuerySelector("[data-testid=sd-infra-compare-row][data-field=frontend]")!.TextContent
            .Should().Contain("https://other.example.test").And.Contain("shop-tt02.example.test", "Differs shows both");
        State(1, "api").Should().Be(nameof(InfraCompareState.NotConfigured), "Shop TT02 has no API base URL");
        State(2, "frontend").Should().Be(nameof(InfraCompareState.NothingDeclared), "Terraform declares no address for dev");
        cut.Markup.Should().NotContain("Shop Prod", "a production Target Environment is never compared");
    }

    [Fact]
    public void Use_as_QA_URL_asks_first_and_saves_nothing_on_cancel()
    {
        Target("t-qa", "Shop QA", FrontendEnvironmentType.QA);
        var cut = Page();
        var button = cut.FindAll("[data-testid=sd-infra-env]")[0].QuerySelectorAll("[data-testid=sd-infra-use-url]")
            .First(b => b.GetAttribute("data-field") == "frontend");
        button.TextContent.Should().Be("Use as QA URL…");
        _confirm.Answer = false;
        button.Click();
        _confirm.Asked.Should().ContainSingle().Which.Title.Should().Be("Use as QA URL?");
        _settings.Verify(s => s.SaveAsync(It.IsAny<Microsoft.JSInterop.IJSRuntime>()), Times.Never);
        _stored.Profiles[0].TargetUrl.Should().BeNull();
    }

    [Fact]
    public void Use_as_QA_URL_saves_through_the_Target_Environment_settings_after_yes()
    {
        Target("t-qa", "Shop QA", FrontendEnvironmentType.QA);
        var cut = Page();
        _confirm.Answer = true;
        cut.FindAll("[data-testid=sd-infra-env]")[0].QuerySelectorAll("[data-testid=sd-infra-fact][data-state=Declared]")
            .First(f => f.TextContent.Contains("shop-qa.example.test")).QuerySelector("[data-testid=sd-infra-use-url]")!.Click();
        _confirm.Asked.Single().Message.Should().Contain("https://shop-qa.example.test").And.Contain("does not prove it answers");
        _settings.Verify(s => s.SaveAsync(It.IsAny<Microsoft.JSInterop.IJSRuntime>()), Times.Once);
        _stored.Profiles[0].TargetUrl.Should().Be("https://shop-qa.example.test");
        cut.Find("[data-testid=sd-infra-use-message]").TextContent.Should().Contain("Saved");
    }

    [Theory]
    [InlineData("Identity & RBAC", "access", "assignments")]
    [InlineData("identity", "access", "assignments")]
    [InlineData("networking", "access", "network")]
    [InlineData("Dependencies", "resources", "dependencies")]
    [InlineData("messaging", "resources", "messaging")]
    [InlineData("variables", "evidence", "variables")]
    [InlineData("Automation & checks", "evidence", "automation")]
    [InlineData("changes", "evidence", "changes")]
    [InlineData("overview", "environments", null)]
    [InlineData("resources", "resources", "resources")]
    public void Old_deep_links_open_the_new_tab_and_group(string old, string tab, string? group)
    {
        InfrastructureEnvironmentPresentation.Resolve(old).Should().Be((tab, group));
        var cut = Page(old);
        cut.Find("[data-testid=infrastructure-workspace]").GetAttribute("data-tab").Should().Be(tab);
        cut.Find($"[data-testid=sd-infra-tab-{tab}]").GetAttribute("aria-selected").Should().Be("true");
        if (group is not null) cut.Find($"[data-group={group}]").Should().NotBeNull();
    }

    [Fact]
    public void Four_short_kit_tabs_replace_the_twelve_views()
    {
        var cut = Page();
        var tabs = cut.FindAll("[role=tab]");
        tabs.Select(t => t.GetAttribute("data-testid")).Should().Equal("sd-infra-tab-environments", "sd-infra-tab-resources", "sd-infra-tab-access", "sd-infra-tab-evidence");
        tabs[0].TextContent.Should().Contain("Per environment");
        cut.FindAll("nav.sa-subnav").Should().BeEmpty("the old view navigation is gone");
    }

    [Fact]
    public void A_person_s_open_or_closed_choice_is_kept_across_tabs()
    {
        var cut = Page();
        var tt02 = cut.FindAll("[data-testid=sd-infra-env]")[1];
        tt02.HasAttribute("open").Should().BeFalse();
        tt02.TriggerEvent("ondetailstoggle", new DetailsToggleEventArgs { Open = true });
        cut.Find("[data-testid=sd-infra-tab-resources]").Click();
        cut.Find("[data-testid=sd-infra-tab-environments]").Click();
        cut.FindAll("[data-testid=sd-infra-env]")[1].HasAttribute("open").Should().BeTrue("the choice is kept, not reset to the default");
    }

    [Fact]
    public void Older_analysis_says_re_import_and_partial_says_what_was_not_read()
    {
        var old = Page(evidence: Evidence(version: 4));
        old.Find("[data-testid=sd-infra-reimport]").TextContent.Should().Contain("Re-import the Terraform ZIP");
        var partial = Evidence();
        partial = partial with { Infrastructure = partial.Infrastructure with { Status = SourceDomainStatus.Partial, UnresolvedReferences = ["var.unknown"],
            Modules = [new InfrastructureModule { Id = "infra/module.naming", Name = "naming", Source = "Azure/naming/azurerm", Analyzed = false }] } };
        var cut = Page(evidence: partial);
        cut.Find("[data-testid=sd-infra-partial]").TextContent.Should().Contain("naming").And.Contain("1 reference(s)");
        cut.Find("[data-testid=sd-infra-headline]").TextContent.Should().Contain("partly read");
        cut.FindAll("[data-testid=sd-infra-reimport]").Should().BeEmpty();
    }

    [Fact]
    public void Markup_is_kit_only_and_fits_a_narrow_screen()
    {
        var cut = Page();
        foreach (var tab in new[] { "environments", "resources", "access", "evidence" })
        {
            cut.Find($"[data-testid=sd-infra-tab-{tab}]").Click();
            cut.FindAll("[data-testid=sd-infra-panel] table").Should().OnlyContain(t => t.ParentElement!.ClassList.Contains("ui-table-wrap"), "every table scrolls inside its own kit wrapper at 390px");
            cut.FindAll("[data-testid=sd-infra-panel] button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-", StringComparison.Ordinal)), "buttons come from the kit");
            cut.FindAll("[data-testid=sd-infra-panel] details").Should().OnlyContain(d => d.ClassList.Any(c => c.StartsWith("ui-", StringComparison.Ordinal)), "groups are kit Details");
            cut.Markup.Should().NotContain("style=\"color").And.NotContain("width:1");
        }
        cut.Find("[data-testid=sd-infra-how-to-read]").HasAttribute("open").Should().BeFalse("the explanation is collapsed");
        cut.FindAll("[data-testid=sd-infra-production-note] [role=tooltip], [data-testid=sd-infra-production-note] .ui-tooltip").Should().NotBeEmpty("the notice has a tooltip");
    }

    [Fact]
    public void Without_Target_Environments_the_page_still_renders_and_offers_nothing_to_save()
    {
        var bare = new BunitContext();
        bare.Services.AddSingleton<IConfirmService>(_confirm);
        var cut = bare.Render<InfrastructureWorkspace>(p => p.Add(x => x.Evidence, Evidence()));
        cut.FindAll("[data-testid=sd-infra-compare-unavailable]").Should().NotBeEmpty();
        cut.FindAll("[data-testid=sd-infra-use-url]").Should().BeEmpty();
        bare.Dispose();
    }
}
