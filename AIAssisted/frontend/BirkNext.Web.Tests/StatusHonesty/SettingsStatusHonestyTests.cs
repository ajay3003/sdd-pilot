using BirkNext.BuildInfo;
using BirkNext.Integrations;
using BirkNext.LocalHttpsProxy;
using BirkNext.Readiness;
using BirkNext.Specifications;
using BirkNext.Ui;
using BirkNext.Web.Components;
using BirkNext.Web.Components.Admin;
using BirkNext.Web.Layout;
using BirkNext.Web.Pages.Admin;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Operations;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.StatusHonesty;

/// <summary>
/// 2026-12-13 (status honesty audit, user: «Check other pages as well for such issues»): in the header and System Settings a summary (pill, tile,
/// headline, chip) is never greener than the details beside it. Each test renders or computes the limited state and asserts the summary is not
/// green / Ready. Audit: AIAssisted/docs/testing/status-honesty-audit-2026-12-13.md.
/// </summary>
public sealed class SettingsStatusHonestyTests : BunitContext
{
    // ── Header: sign-in pill (F1) ─────────────────────────────────────────────────────────────────────────────────────

    private static readonly LocalHttpsProxyBinding Bound = new(LocalHttpsProxyBindingState.Bound, "Automated runs use your sign-in from the Local HTTPS proxy (m2lbqa.example.no).", "qa", "m2lbqa.example.no");

    private static readonly IReadOnlyList<ObservedAuthenticatedEndpoint> Verified =
        [new() { EndpointType = ObservedEndpointType.Rest, Confidence = ObservedEndpointConfidence.Verified, Origin = "https://m2lbqa.example.no", Path = "/api/person", Method = "GET", ResponseStatus = 200 }];

    private static ApiSignInArea Api(string name, ApiSignInState state) =>
        new(name, "/api/" + name.ToLowerInvariant(), state, state == ApiSignInState.SignedIn ? DateTimeOffset.UtcNow : null, null, $"https://m2lbqa.example.no/{name.ToLowerInvariant()}", "advice");

    [Fact]
    public void F1_header_pill_is_not_green_Attended_while_APIs_are_not_signed_in()
    {
        var proxy = new LocalHttpsProxyStatus { AuthenticatedCredentialAvailable = true, ObservedEndpoints = Verified };
        var s = SignInStatusLight.Decide(null, proxy, Bound, "qa", apiSignIns: [Api("Person", ApiSignInState.SignedIn), Api("Skole", ApiSignInState.NotSignedIn), Api("Kodeverk", ApiSignInState.NoSignInNeeded)]);

        s.Key.Should().Be(SignInStatusLight.AttendedLimited);
        s.Tone.Should().Be("warn").And.NotBe("ok");
        s.Label.Should().Be("Attended · 1 API not signed in");
        s.Tooltip.Should().Contain("Ready with limits").And.Contain("1 API not signed in");
        s.Href.Should().EndWith("&focus=step-api-sign-ins", "the pill opens the step that fixes it");
        SignInStatusLight.NoPersonSignIn(s).Should().BeFalse("runs still use the sign-in for the APIs that have one");
    }

    [Fact]
    public void F1_header_pill_is_not_green_Attended_while_the_session_is_not_verified()
    {
        var s = SignInStatusLight.Decide(null, new LocalHttpsProxyStatus { AuthenticatedCredentialAvailable = true }, Bound, "qa");

        (s.Key, s.Label, s.Tone).Should().Be((SignInStatusLight.AttendedLimited, "Attended · verify session", "warn"));
        s.Href.Should().EndWith("&focus=step-verify");
        SignInStatusLight.JustExpired(SignInStatusLight.AttendedLimited, SignInStatusLight.Expired).Should().BeTrue("a limited sign-in that expires is still told");
    }

    [Fact]
    public void F1_header_pill_is_green_Attended_only_when_verified_and_every_API_is_signed_in()
    {
        var proxy = new LocalHttpsProxyStatus { AuthenticatedCredentialAvailable = true, ObservedEndpoints = Verified };
        var s = SignInStatusLight.Decide(null, proxy, Bound, "qa", apiSignIns: [Api("Person", ApiSignInState.SignedIn)]);
        (s.Key, s.Tone).Should().Be(("attended", "ok"));
        SignInStatusLight.BoundReadiness(proxy, [Api("Person", ApiSignInState.SignedIn)], "/auth").State.Should().Be(ReadinessState.Ready);
    }

    // ── Authentication tab status box (F2) ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void F2_Authentication_status_box_is_not_green_above_a_partly_signed_in_per_API_step()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        IReadOnlyList<ApiSignInArea> apis = [Api("Person", ApiSignInState.SignedIn), Api("Skole", ApiSignInState.NotSignedIn), Api("Barnehage", ApiSignInState.NotSignedIn)];
        var step = AuthenticationWorkflow.ApiSignInsStep(apis, AuthSessionDimension.Authenticated);
        step.Pending.Should().Be(2);
        var state = new AuthenticationWorkflowState(AuthenticationMode.Attended, AuthConfigurationDimension.Validated, AuthSessionDimension.Authenticated,
            AuthTestingDimension.Verified, "Signed in — Session verified · 2 APIs not signed in", "", [step]);

        var readiness = AuthenticationWorkflow.Readiness(state);
        readiness.State.Should().Be(ReadinessState.ReadyWithLimits);
        readiness.Summary.Should().Contain("2 APIs not signed in");

        var panel = Render<AuthenticationWorkflowPanel>(p => p.Add(c => c.State, state).Add(c => c.ApiSignIns, apis));
        panel.Find("[data-testid=awf-status]").ClassList.Should().NotContain("awf-tone-ready").And.Contain("awf-tone-review");
    }

    // ── Header: activity pill (F3) ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void F3_activity_pill_says_a_failed_operation_when_nothing_runs()
    {
        ActivityCenter.PillColor(0, 1).Should().Be(UiColor.Warning);
        ActivityCenter.SummaryText(0, 2).Should().Be("Activity · 2 failed");
        ActivityCenter.PillColor(0, 0).Should().Be(UiColor.Neutral);

        var ops = new BackgroundOperationService();
        Services.AddSingleton(ops);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<ActivityCenter>();
        ops.Start(new(OperationKind.ProjectImport, "Importing project", new OperationContext("M2LB"), "project-import"),
            (_, _) => Task.FromResult(OperationOutcome.Failure("The archive could not be read.")));

        cut.WaitForAssertion(() => cut.Find("[data-testid=activity-summary]").TextContent.Should().Be("Activity · 1 failed"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid=activity-toggle]").GetAttribute("data-color").Should().Be(nameof(UiColor.Warning));
    }

    // ── System Settings overview tiles (F4–F6) ─────────────────────────────────────────────────────────────────────

    private sealed class BuildApi(BuildInfoResponse? build, RuntimeEnvironmentInfo? runtime) : IBuildInfoApiService
    {
        public Task<(BuildInfoResponse? Info, string? Error)> GetAsync(CancellationToken ct = default) => Task.FromResult((build, (string?)null));
        public Task<(RuntimeEnvironmentInfo? Info, string? Error)> GetRuntimeAsync(CancellationToken ct = default) => Task.FromResult((runtime, (string?)null));
    }

    private static RuntimeEnvironmentInfo Runtime() => new()
    {
        Profile = RuntimeProfile.DeveloperContainer, ProfileName = RuntimeProfiles.DisplayName(RuntimeProfile.DeveloperContainer), Distribution = "Source checkout",
        DatabaseStatus = "Connected", DatabaseServerVersion = "16.13", PerformanceRunner = "k6 container (Podman)", PerformanceRunnerAvailability = "Available", K6Version = "1.0.0",
    };

    private IRenderedComponent<SettingsOverview> Overview(BuildInfoResponse? build, Action<ComponentParameterCollectionBuilder<SettingsOverview>> parameters)
    {
        Services.AddSingleton<IBuildInfoApiService>(new BuildApi(build, Runtime()));
        var cut = Render<SettingsOverview>(parameters);
        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-overview]").GetAttribute("aria-busy").Should().Be("false"));
        return cut;
    }

    private static BuildInfoResponse CurrentSchema() => new()
    {
        Backend = FrontendBuildIdentity.Current, Database = [new SchemaState("Ctx0", 10, 10, 0, null, SchemaCompatibility.Current, "")],
    };

    [Theory]
    [InlineData(SettingsOverview.ConfigHealthFailed, "unread", "Could not be read")]
    [InlineData(SettingsOverview.ConfigHealthLoading, "checking", "Checking…")]
    public void F4_configuration_tile_is_never_All_clear_when_Configuration_Health_was_not_read(string health, string state, string label)
    {
        var cut = Overview(CurrentSchema(), p => p.Add(x => x.ConfigIssueCount, 0).Add(x => x.ConfigHealth, health));
        var tile = cut.Find("[data-testid=ss-config-health]");
        (tile.GetAttribute("data-state"), tile.TextContent).Should().Be((state, label));
        cut.Find("[data-testid=ss-ov-configuration]").GetAttribute("data-tone").Should().NotBe("ok");
    }

    [Fact]
    public void F4_configuration_tile_with_only_unavailable_checks_is_amber_not_All_clear()
    {
        var cut = Overview(CurrentSchema(), p => p.Add(x => x.ConfigIssueCount, 0).Add(x => x.ConfigUnavailableCount, 3));
        cut.Find("[data-testid=ss-config-health]").TextContent.Should().Be("Some checks unavailable");
        cut.Find("[data-testid=ss-ov-configuration]").GetAttribute("data-tone").Should().Be("warn");
    }

    [Fact]
    public void F5_optional_warnings_are_amber_and_never_called_failing()
    {
        var cut = Overview(CurrentSchema(), p => p.Add(x => x.ConfigIssueCount, 2).Add(x => x.ConfigFailCount, 0));
        cut.Find("[data-testid=ss-ov-configuration]").GetAttribute("data-tone").Should().Be("warn", "two warnings are not «Required configuration is failing»");
        cut.Find("[data-testid=ss-config-health]").TextContent.Should().Be("2 warnings · no failures");
        cut.Find("[data-testid=ss-ov-configuration]").TextContent.Should().NotContain("failing;");
    }

    [Fact]
    public void F6_database_tile_is_not_green_when_the_schema_was_not_checked()
    {
        var cut = Overview(new BuildInfoResponse { Backend = FrontendBuildIdentity.Current, Database = [] }, p => p.Add(x => x.ConfigIssueCount, 0));
        cut.Find("[data-testid=ss-ov-database]").TextContent.Should().Contain("schema not checked");
        cut.Find("[data-testid=ss-ov-database]").GetAttribute("data-tone").Should().Be("warn");
    }

    // ── Configuration Health / Diagnostics / Documentation Health (F7–F11) ────────────────────────────────────────

    [Fact]
    public void F7_overall_status_with_only_unavailable_checks_is_neutral_and_says_so()
    {
        var report = new ConfigurationHealthReport { OverallStatus = SystemSettingsStatus.Warning, PassCount = 5, UnavailableCount = 2 };
        SystemSettings.OverallText(report).Should().Be("Some checks unavailable");
        SystemSettings.OverallPillClass(report).Should().NotContain("warn").And.NotContain("ok");
        SystemSettings.OverallTooltip(report).Should().Contain("2 could not be read");
    }

    [Theory]
    [InlineData(10, 0, 2, 0, AlertSeverity.Danger)]
    [InlineData(10, 1, 0, 0, AlertSeverity.Warning)]
    [InlineData(10, 0, 0, 3, AlertSeverity.Info)]
    [InlineData(0, 0, 0, 0, AlertSeverity.Info)]
    [InlineData(10, 0, 0, 0, AlertSeverity.Success)]
    public void F8_F9_diagnostics_message_is_green_only_when_every_check_passed(int pass, int warning, int fail, int unavailable, AlertSeverity expected) =>
        SystemSettings.DiagnosticMessageSeverity(new StatusSummaryDto { PassCount = pass, WarningCount = warning, FailCount = fail, UnavailableCount = unavailable })
            .Should().Be(expected);

    [Fact]
    public void F10_a_not_configured_value_is_never_a_passed_row()
    {
        SystemSettings.Present(null).Should().Be(SystemSettingsStatus.Unavailable);
        SystemSettings.Present(" ").Should().Be(SystemSettingsStatus.Unavailable);
        SystemSettings.Present("Development").Should().Be(SystemSettingsStatus.Pass);
    }

    [Fact]
    public void F11_documentation_health_shows_unavailable_as_unavailable_not_as_a_warning()
    {
        SystemSettings.DocHealthStatus("Unavailable").Should().Be(SystemSettingsStatus.Unavailable);
        SystemSettings.DocHealthStatus("Info").Should().Be(SystemSettingsStatus.Info);
        SystemSettings.DocHealthStatus("Warning").Should().Be(SystemSettingsStatus.Warning);
        SystemSettings.DocHealthStatus("Error").Should().Be(SystemSettingsStatus.Fail);
    }

    // ── Target Environments › Integrations (F12–F15) ──────────────────────────────────────────────────────────────

    private static IntegrationPlatform ServiceBusPlatform() => new()
    {
        Id = "dev:servicebus:m2lb", Kind = IntegrationKind.ServiceBus, RuntimeEvidence = new IntegrationRuntimeEvidenceSettings { SubscriptionId = "00000000-0000-0000-0000-000000000001" },
    };

    [Fact]
    public void F12_overview_is_not_Sources_configured_while_a_row_says_Not_configured()
    {
        var catalog = new IntegrationCatalog
        {
            AzureRuntimeEnabled = true, Platforms = [ServiceBusPlatform()],
            Integrations = [new IntegrationDefinition { Id = "a", Kind = IntegrationKind.ServiceBus, PlatformId = "dev:servicebus:m2lb" },
                            new IntegrationDefinition { Id = "b", Kind = IntegrationKind.EventHub, PlatformId = "unknown-platform" }],
        };
        IntegrationsOverviewPresentation.Runtime(new IntegrationDefinition { Kind = IntegrationKind.EventHub }, null).Should().Be(RuntimeEvidenceStatus.NotConfigured, "the row");
        var overview = IntegrationsOverviewPresentation.Runtime(catalog);
        overview.Should().Be(RuntimeEvidenceStatus.Partial);
        IntegrationsOverviewPresentation.OverviewRuntimeLabel(catalog, overview).Should().Be("Partly set up");
    }

    [Fact]
    public void F13_overview_is_not_green_while_Azure_runtime_reading_is_off()
    {
        var catalog = new IntegrationCatalog
        {
            AzureRuntimeEnabled = false, Platforms = [ServiceBusPlatform()],
            Integrations = [new IntegrationDefinition { Id = "a", Kind = IntegrationKind.ServiceBus, PlatformId = "dev:servicebus:m2lb" }],
        };
        var status = IntegrationsOverviewPresentation.Runtime(catalog);
        status.Should().Be(RuntimeEvidenceStatus.Configured);
        IntegrationsOverviewPresentation.OverviewRuntimeLabel(catalog, status).Should().Be("Sources configured · Azure reading off");
        UiTone.Color(IntegrationsOverviewPresentation.OverviewTone(catalog, status)).Should().NotBe(UiColor.Success);
        IntegrationsOverviewPresentation.OverviewMeaning(catalog, status).Should().Contain("not enabled");
    }

    private static ServiceBusEvidenceCheck ConsistentCheck(DateTimeOffset captured, params ServiceBusRouteCorrelation[] routes) => new()
    {
        OverallState = ServiceBusEvidenceState.Consistent, WindowHours = 24, RouteAnalysis = ServiceBusRouteAnalysis.Current, Routes = [.. routes],
        Runtime = new ServiceBusRuntimeEvidence { State = IntegrationEvidenceState.Available, CapturedAt = captured },
    };

    private static ServiceBusRouteCorrelation Route(ServiceBusCheckState state) =>
        new() { Application = "m2lb-api", Direction = nameof(MessagingRouteDirection.Publish), Entity = "leselogg", Configuration = state };

    [Fact]
    public void F14_evidence_headline_is_not_green_Consistent_next_to_stale_or_unassessed_evidence()
    {
        var now = DateTimeOffset.UtcNow;
        var stale = ServiceBusPresentation.Overall(ConsistentCheck(now.AddDays(-3), Route(ServiceBusCheckState.Matched)), now);
        (stale.Label, stale.Tone).Should().Be(("Consistent with limits", "attention"));
        stale.Tooltip.Should().Contain("stale");

        var runtimeDecided = ServiceBusPresentation.Overall(ConsistentCheck(now, Route(ServiceBusCheckState.Matched), Route(ServiceBusCheckState.NotAssessed)), now);
        UiTone.Color(runtimeDecided.Tone).Should().Be(UiColor.Warning);
        runtimeDecided.Tooltip.Should().Contain("decided at runtime");

        ServiceBusPresentation.Overall(ConsistentCheck(now, Route(ServiceBusCheckState.Matched)), now).Tone.Should().Be("ready", "green only when every part was compared");
    }

    [Fact]
    public void F15_code_route_chip_is_not_Matched_when_routes_were_not_compared_and_properties_not_Pass_when_none_compared()
    {
        var now = DateTimeOffset.UtcNow;
        ServiceBusPresentation.RouteStatus(ConsistentCheck(now, Route(ServiceBusCheckState.NotAssessed), Route(ServiceBusCheckState.NotAssessed))).Should().Be(("Not assessed", "muted"));
        ServiceBusPresentation.RouteStatus(ConsistentCheck(now, Route(ServiceBusCheckState.Matched), Route(ServiceBusCheckState.NotAssessed))).Should().Be(("Partly matched", "attention"));
        ServiceBusPresentation.RouteStatus(ConsistentCheck(now, Route(ServiceBusCheckState.Matched))).Should().Be(("Matched", "ready"));
        ServiceBusPresentation.PropertyStatus(ConsistentCheck(now)).Should().Be(("Not assessed", "muted"));
    }

    // ── Altinn (F17), spec format and Target Environment reachability (minor notes) ────────────────────────────────

    [Theory]
    [InlineData(AltinnContractFreshness.RefreshRecommended, "Contract complete · refresh recommended")]
    [InlineData(AltinnContractFreshness.NotRead, "Complete from source only")]
    [InlineData(AltinnContractFreshness.Changed, "Contract complete · changed")]
    public void F17_contract_complete_is_green_only_when_the_deployed_contract_is_current(AltinnContractFreshness freshness, string label)
    {
        var state = AltinnTestSetupPanel.ContractState(new AltinnAppContractView { Complete = true, Freshness = freshness });
        (state.Label, state.Tone).Should().Be((label, "attention"));
        AltinnTestSetupPanel.ContractState(new AltinnAppContractView { Complete = true, Freshness = AltinnContractFreshness.Current }).Tone.Should().Be("ready");
    }

    [Fact]
    public void Specification_format_pill_is_neutral_for_every_valid_format()
    {
        var api = new Mock<ISpecificationFormatApiService>();
        var view = new SpecificationFormatSettingsView
        {
            CanWrite = true,
            Applications = [new() { ApplicationKey = "repo:demo", ApplicationName = "Demo", Format = SpecificationFormat.OpenSpec, IsDefault = false, Imports = 1, Projects = ["import:d1"] }],
        };
        api.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync((view, (string?)null));
        api.Setup(x => x.ConsumersAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<FormatConsumerStatus>(), (string?)null));
        Services.AddSingleton(api.Object);
        var cut = Render<SpecificationFormatSettingsCard>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=sfx-active]").TextContent.Should().Contain("OpenSpec"));
        cut.Find("[data-testid=sfx-active]").GetAttribute("data-color").Should().Be(nameof(UiColor.Neutral), "a valid choice is neither a warning nor a pass");
    }

    [Fact]
    public void Target_reachability_from_an_earlier_check_is_not_green()
    {
        var cut = Render<TargetEnvironmentStateSummary>(p => p.Add(x => x.Profile, new BirkNext.Web.Models.FrontendAnalysisProfile { Id = "qa", TargetUrl = "https://qa.example.no" })
            .Add(x => x.Detection, "Reachable (last check)"));
        var tag = cut.Find("[data-testid=te-state-detection]");
        tag.GetAttribute("data-color").Should().NotBe(nameof(UiColor.Success));
        tag.GetAttribute("title").Should().Contain("earlier check");
    }
}
