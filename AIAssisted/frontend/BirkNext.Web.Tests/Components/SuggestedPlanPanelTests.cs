using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>«Foreslått testplan» (2026-11-30): presets with their visible criterion, the server's preview of exactly the chosen presets and options,
/// what is left out and why, and a promise that nothing is approved, run or passed.</summary>
public sealed class SuggestedPlanPanelTests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private readonly List<SuggestPlanRequest> _sent = [];

    private static readonly List<SuggestedPlanPreset> Presets =
    [
        new("pack:skolenaervaer", SuggestedPlanPresetKind.TestPack, "Testpakke Skolenærvær 1.0", "Reisene og scenarioene i testpakken (skolenaervaer).", 19),
        new("module:SkoleService", SuggestedPlanPresetKind.Module, "Modul SkoleService", "Akseptansescenarioer og krav fra spesifikasjonene i SkoleService/specs/.", 127),
    ];

    private void Host()
    {
        _api.Setup(a => a.SuggestPlanAsync(It.IsAny<SuggestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SuggestPlanRequest, CancellationToken>((r, _) => _sent.Add(r))
            .ReturnsAsync((SuggestPlanRequest r, CancellationToken _) => (new SuggestedPlanPreview
            {
                DiscoveryId = "d1", Presets = Presets, Chosen = r.PresetIds, Options = r.Options, Limit = 300,
                Included = r.PresetIds.Count == 0 && !r.Options.OnlyE2E ? [] : [new SuggestedPlanItem("c1", "Close valid period", "Periodeavslutning", "Integration journey", ["pack:skolenaervaer"],
                    [SuggestedPlanFlag.SourceConfirmedE2E, SuggestedPlanFlag.NotAssessedDownstream])],
                Excluded = r.PresetIds.Count == 0 && !r.Options.OnlyE2E ? [] : [new SuggestedPlanItem("c2", "Valid report", "Rapportmottak", "Integration journey", ["pack:skolenaervaer"], [SuggestedPlanFlag.E2ECandidate],
                    SuggestedPlanExclusion.WithoutExpectedResult)],
                ProposedName = "Forslag – Testpakke Skolenærvær 1.0",
            }, (string?)null));
        Services.AddSingleton(_api.Object);
    }

    [Fact]
    public void Presets_show_their_criterion_and_choosing_one_previews_included_and_excluded_scenarios_with_reasons()
    {
        Host();
        SuggestedPlanPreview? changed = null;
        var cut = Render<SuggestedPlanPanel>(p => p.Add(c => c.ProjectKey, "m2lb").Add(c => c.OnChanged, EventCallback.Factory.Create<SuggestedPlanPreview?>(this, s => changed = s)));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=sgp-preset]").Should().HaveCount(2));
        cut.FindAll("[data-testid=sgp-preset-criterion]")[1].TextContent.Should().Contain("SkoleService/specs/");
        cut.FindAll("[data-testid=sgp-summary]").Should().BeEmpty("nothing is suggested before a preset is chosen");
        changed.Should().BeNull();

        cut.FindAll("[data-testid=sgp-preset-check]")[0].Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=sgp-included-count]").TextContent.Should().Be("1"));
        _sent[^1].PresetIds.Should().Equal("pack:skolenaervaer");
        _sent[^1].ProjectKey.Should().Be("m2lb");
        cut.Find("[data-testid=sgp-excluded-count]").TextContent.Should().Be("1");
        cut.Find("[data-testid=sgp-excluded-reason]").TextContent.Should().Contain("Mangler forventet resultat i kilden");
        cut.FindAll("[data-testid=sgp-flag]").Select(f => f.TextContent).Should().Contain(t => t.Contains("Resultat som ikke kan observeres ennå"));
        cut.Find("[data-testid=sgp-promise]").TextContent.Should().Contain("Ingenting godkjennes, kjøres eller markeres som bestått");
        changed!.Included.Select(i => i.CandidateId).Should().Equal("c1");
    }

    [Fact]
    public void An_option_is_sent_to_the_server_and_unchoosing_every_preset_clears_the_suggestion()
    {
        Host();
        SuggestedPlanPreview? changed = null;
        var cut = Render<SuggestedPlanPanel>(p => p.Add(c => c.ProjectKey, "m2lb").Add(c => c.OnChanged, EventCallback.Factory.Create<SuggestedPlanPreview?>(this, s => changed = s)));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=sgp-preset-check]").Should().HaveCount(2));
        cut.FindAll("[data-testid=sgp-preset-check]")[0].Change(true);
        cut.Find("[data-testid=sgp-opt-unclear]").Change(true);
        cut.WaitForAssertion(() => _sent[^1].Options.IncludeWithoutExpectedResult.Should().BeTrue());
        _sent[^1].Options.IncludeE2ECandidates.Should().BeTrue("E2E candidates are included by default and stay candidates");
        changed.Should().NotBeNull();
        cut.FindAll("[data-testid=sgp-preset-check]")[0].Change(false);
        cut.WaitForAssertion(() => changed.Should().BeNull());
    }

    /// <summary>2026-12-01: an end-to-end-only plan needs no source — the whole project's end-to-end flows are suggested; priority and «already
    /// planned» are sent with every request, and the modules are one compact group.</summary>
    [Fact]
    public void End_to_end_only_suggests_without_a_source_and_the_narrowing_is_sent()
    {
        Host();
        SuggestedPlanPreview? changed = null;
        var cut = Render<SuggestedPlanPanel>(p => p.Add(c => c.ProjectKey, "m2lb").Add(c => c.OnChanged, EventCallback.Factory.Create<SuggestedPlanPreview?>(this, s => changed = s)));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=sgp-preset]").Should().HaveCount(2));
        cut.Find("[data-testid=sgp-modules]").QuerySelectorAll("[data-testid=sgp-preset]").Should().ContainSingle("modules are one compact group");
        cut.Find("[data-testid=sgp-opt-skip-planned]").HasAttribute("checked").Should().BeFalse("2026-12-02: a scenario in another active plan is included and marked by default");

        cut.Find("[data-testid=sgp-focus-e2e]").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=sgp-included-count]").TextContent.Should().Be("1"));
        _sent[^1].Options.OnlyE2E.Should().BeTrue();
        _sent[^1].PresetIds.Should().BeEmpty("no source is needed for the whole project's end-to-end flows");
        changed.Should().NotBeNull("an end-to-end-only suggestion can be created");

        cut.Find("[data-testid=sgp-priority]").Change("1");
        cut.WaitForAssertion(() => _sent[^1].Options.MaxPriority.Should().Be(1));
        cut.Find("[data-testid=sgp-opt-skip-planned]").Change(true);
        cut.WaitForAssertion(() => _sent[^1].Options.SkipPlanned.Should().BeTrue("leaving them out is the tester's explicit choice"));
        _sent[^1].Options.OnlyE2E.Should().BeTrue("every option keeps the others");
    }
}
