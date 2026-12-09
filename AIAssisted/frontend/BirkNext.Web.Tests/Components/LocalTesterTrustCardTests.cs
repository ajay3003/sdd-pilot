using BirkNext.Web.Components.Admin;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-06: System Settings → Target Environments → Local Tester trust. One switch plus the environment types it covers; locked outside Local
/// Tester Mode; the backend decides and its refusal is shown.
/// </summary>
public sealed class LocalTesterTrustCardTests : BunitContext
{
    private readonly Mock<ILocalTesterTrustApiService> _api = new();

    private static LocalTesterTrustEnvironment Env(string name, string type) => new(name.ToLowerInvariant(), name, type, "http://localhost", DateTimeOffset.UnixEpoch);

    private static LocalTesterTrustSettings Settings(bool enabled, bool modeActive, IReadOnlyList<string>? types = null, params LocalTesterTrustEnvironment[] envs) =>
        new(enabled, types ?? ["Local", "Development"], modeActive, modeActive ? "Local Tester Mode is on." : "Local Tester Mode is off: start BirkNext with the Local Tester launcher.", envs);

    private IRenderedComponent<LocalTesterTrustCard> Open(LocalTesterTrustSettings? settings)
    {
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);
        Services.AddSingleton(_api.Object);
        return Render<LocalTesterTrustCard>();
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Toggle_adds_a_type_once_and_removes_it_without_regard_to_case()
    {
        LocalTesterTrustCard.Toggle(["Local"], "QA", true).Should().Equal("Local", "QA");
        LocalTesterTrustCard.Toggle(["Local", "qa"], "QA", true).Should().Equal("Local", "QA");
        LocalTesterTrustCard.Toggle(["Local", "qa"], "QA", false).Should().Equal("Local");
        LocalTesterTrustCard.Toggle([], "Test", false).Should().BeEmpty();
    }

    [Fact]
    public void An_environment_is_trusted_only_with_the_mode_on_trust_on_and_its_type_covered()
    {
        var dev = Env("DEV", "development");
        LocalTesterTrustCard.Trusted(Settings(true, true), dev).Should().BeTrue("the type is matched without regard to case");
        LocalTesterTrustCard.Trusted(Settings(false, true), dev).Should().BeFalse();
        LocalTesterTrustCard.Trusted(Settings(true, false), dev).Should().BeFalse();
        LocalTesterTrustCard.Trusted(Settings(true, true, ["Local"]), dev).Should().BeFalse();
    }

    [Fact]
    public void The_allowed_types_never_include_RC_or_Production()
    {
        LocalTesterTrustApiService.AllowedTypes.Should().Equal("Local", "Development", "Test", "QA");
    }

    // ── Rendering ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Outside_Local_Tester_Mode_the_switch_is_locked_and_says_why()
    {
        var cut = Open(Settings(false, modeActive: false));

        cut.Find("[data-testid=ltt-mode-off]").TextContent.Should().Contain("Local Tester Mode is off");
        cut.Find("[data-testid=ltt-toggle]").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ltt-switch").ClassList.Should().Contain("is-locked");
        cut.Find("[data-testid=ltt-types]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void In_Local_Tester_Mode_the_switch_turns_trust_off_with_the_same_types()
    {
        var cut = Open(Settings(true, modeActive: true));
        _api.Setup(a => a.UpdateAsync(false, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Settings(false, true), (string?)null));

        cut.FindAll("[data-testid=ltt-mode-off]").Should().BeEmpty();
        var toggle = cut.Find("[data-testid=ltt-toggle]");
        toggle.HasAttribute("disabled").Should().BeFalse();
        toggle.HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=ltt-types]").HasAttribute("disabled").Should().BeFalse();

        toggle.Change(false);

        _api.Verify(a => a.UpdateAsync(false, It.Is<IReadOnlyList<string>>(t => t.SequenceEqual(new[] { "Local", "Development" })), It.IsAny<CancellationToken>()), Times.Once);
        cut.Find("[data-testid=ltt-toggle]").HasAttribute("checked").Should().BeFalse();
        cut.Find("[data-testid=ltt-types]").HasAttribute("disabled").Should().BeTrue("the types only matter while trust is on");
    }

    [Fact]
    public void The_type_checkboxes_reflect_and_change_the_covered_types()
    {
        var cut = Open(Settings(true, modeActive: true));
        _api.Setup(a => a.UpdateAsync(It.IsAny<bool>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((bool on, IReadOnlyList<string> types, CancellationToken _) => (Settings(on, true, types), (string?)null));

        cut.FindAll("[data-testid=ltt-type]").Where(t => t.HasAttribute("checked")).Select(t => t.GetAttribute("data-type")).Should().Equal("Local", "Development");

        cut.Find("[data-testid=ltt-type][data-type=QA]").Change(true);
        _api.Verify(a => a.UpdateAsync(true, It.Is<IReadOnlyList<string>>(t => t.SequenceEqual(new[] { "Local", "Development", "QA" })), It.IsAny<CancellationToken>()), Times.Once);

        cut.Find("[data-testid=ltt-type][data-type=Local]").Change(false);
        _api.Verify(a => a.UpdateAsync(true, It.Is<IReadOnlyList<string>>(t => t.SequenceEqual(new[] { "Development", "QA" })), It.IsAny<CancellationToken>()), Times.Once);
        cut.FindAll("[data-testid=ltt-type]").Where(t => t.HasAttribute("checked")).Select(t => t.GetAttribute("data-type")).Should().Equal("Development", "QA");
    }

    [Fact]
    public void Registered_environments_show_whether_they_are_trusted()
    {
        var cut = Open(Settings(true, true, ["Local"], Env("Lokal", "Local"), Env("DEV", "Development")));

        var envs = cut.FindAll("[data-testid=ltt-environment]");
        envs.Select(e => e.GetAttribute("data-trusted")).Should().Equal("true", "false");
        envs[0].TextContent.Should().Contain("Trusted").And.Contain("Lokal").And.Contain("Local");
        envs[1].TextContent.Should().Contain("Not trusted").And.Contain("Development");
        cut.FindAll("[data-testid=ltt-no-environments]").Should().BeEmpty();
    }

    /// <summary>2026-12-09 (user screenshot): «QA QA», «Development Development», and type boxes (Local, Test) that did not match the environments
    /// QA, Development, Local (disabled) and Production (disabled). Now one row per environment with its own box.</summary>
    [Fact]
    public void Each_environment_has_its_own_box_its_type_only_when_different_and_disabled_or_never_trusted_is_said()
    {
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Settings(true, true, ["Development", "QA", "Test"]));
        Services.AddSingleton(_api.Object);
        var profiles = new List<BirkNext.Web.Models.FrontendAnalysisProfile>
        {
            new() { Id = "qa", Name = "QA", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.QA },
            new() { Id = "dev", Name = "Development", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.Development },
            new() { Id = "local", Name = "Local", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.Local },
            new() { Id = "prod", Name = "Production", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.Production },
        };
        var cut = Render<LocalTesterTrustCard>(p => p.Add(c => c.Profiles, profiles));
        var rows = cut.FindAll("[data-testid=ltt-environment]");
        AngleSharp.Dom.IElement Row(string name) => rows.Single(r => r.QuerySelector(".ltt-env-name")!.TextContent == name);

        Row("QA").TextContent.Should().NotMatchRegex(@"QA\s+QA", "the type is not repeated when it is the name");
        Row("QA").QuerySelector("[data-testid=ltt-type]")!.HasAttribute("checked").Should().BeTrue();
        Row("Development").TextContent.Split("Development").Length.Should().Be(2, "Development once");
        Row("Local").TextContent.Should().Contain("Disabled");
        Row("Local").QuerySelector("[data-testid=ltt-type]")!.HasAttribute("disabled").Should().BeTrue("a disabled environment cannot be ticked");
        Row("Production").QuerySelector("[data-testid=ltt-type]").Should().BeNull("Production is never trusted");
        Row("Production").TextContent.Should().Contain("Never trusted");
        cut.Find("[data-testid=ltt-orphan-type]").TextContent.Should().Contain("Test").And.Contain("no Target Environment has this type");
        cut.FindAll("[data-testid=ltt-type]").Select(t => t.GetAttribute("data-type")).Should().Equal("QA", "Development", "Local", "Test");
    }

    [Fact]
    public void The_list_is_the_Target_Environments_each_once_with_an_icon_status()
    {
        // 2026-12-07 (user): the backend had registered QA twice and not Development; the list now follows the Target Environments below.
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Settings(true, true, ["Local", "Development", "QA"], Env("QA", "QA"), Env("QA", "QA")));
        Services.AddSingleton(_api.Object);
        var profiles = new List<BirkNext.Web.Models.FrontendAnalysisProfile>
        {
            new() { Id = "qa", Name = "QA", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.QA },
            new() { Id = "dev", Name = "Development", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.Development },
            new() { Id = "prod", Name = "Production", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.Production },
        };
        var cut = Render<LocalTesterTrustCard>(p => p.Add(c => c.Profiles, profiles));

        var envs = cut.FindAll("[data-testid=ltt-environment]");
        envs.Select(e => e.QuerySelector(".ltt-env-name")!.TextContent).Should().BeEquivalentTo(["QA", "Development", "Production"]);
        envs.Single(e => e.TextContent.Contains("Production")).GetAttribute("data-trusted").Should().Be("false");
        envs.Single(e => e.TextContent.Contains("Production")).TextContent.Should().Contain("Never trusted");
        cut.Find("[data-testid=ltt-status]").GetAttribute("data-state").Should().Be("on");
        cut.Find("[data-testid=ltt-more]").HasAttribute("open").Should().BeFalse("the details are folded");
    }

    [Fact]
    public void The_status_says_locked_outside_Local_Tester_Mode()
    {
        Open(Settings(true, modeActive: false)).Find("[data-testid=ltt-status]").GetAttribute("data-state").Should().Be("locked");
    }

    [Fact]
    public void Without_registered_environments_it_says_when_one_appears()
    {
        Open(Settings(true, true)).FindAll("[data-testid=ltt-no-environments]").Should().ContainSingle();
    }

    [Fact]
    public void When_the_backend_does_not_answer_the_card_says_so_and_offers_no_switch()
    {
        var cut = Open(null);
        cut.Find("[data-testid=ltt-unavailable]").TextContent.Should().Contain("did not answer");
        cut.FindAll("[data-testid=ltt-toggle], [data-testid=ltt-types]").Should().BeEmpty();
    }

    [Fact]
    public void Without_the_service_the_card_is_unavailable()
    {
        Render<LocalTesterTrustCard>().FindAll("[data-testid=ltt-unavailable]").Should().ContainSingle();
    }

    [Fact]
    public void A_refused_change_shows_the_backend_message_and_keeps_the_current_settings()
    {
        var cut = Open(Settings(true, modeActive: true));
        _api.Setup(a => a.UpdateAsync(It.IsAny<bool>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((LocalTesterTrustSettings?)null, "Local Tester trust needs a loopback-only BirkNext."));

        cut.Find("[data-testid=ltt-toggle]").Change(false);

        cut.Find("[data-testid=ltt-error]").TextContent.Should().Be("Local Tester trust needs a loopback-only BirkNext.");
        cut.Find("[data-testid=ltt-toggle]").HasAttribute("checked").Should().BeTrue("nothing changed");
        cut.Find("[data-testid=ltt-toggle]").HasAttribute("disabled").Should().BeFalse("the switch is usable again after the answer");
    }

    [Fact]
    public void Real_calls_without_trust_point_to_Endpoint_Discovery_and_API_Quality_Review()
    {
        var cut = Open(Settings(false, true));
        cut.Find("[data-testid=ltt-endpoint-discovery]").GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments&tab=endpoint");
        cut.Find("[data-testid=ltt-aqr]").GetAttribute("href").Should().Be("/api-quality-review#testplaner");
    }
}
