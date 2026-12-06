using BirkNext.Integrations;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-06: the Norwegian words and rules of «Kjør alle Skolenærvær-tester», «Lås testperiode lokalt» and the default setup note.</summary>
public sealed class SkoleNaervaerQuickRunTests
{
    private static SkoleNaervaerDryRunScenario Scenario(string id, bool ready) =>
        new("rapportmottak", "Rapportmottak", id, $"Scenario {id}", ready, ready, ready ? [] : ["Mangler Altinn-miljø."]);

    private static SkoleNaervaerDryRun Run(params SkoleNaervaerDryRunScenario[] scenarios) => new(Guid.NewGuid(), "dev", DateTimeOffset.UnixEpoch, scenarios);

    [Theory]
    [InlineData(FrontendEnvironmentType.Local, true)]
    [InlineData(FrontendEnvironmentType.Development, false)]
    [InlineData(FrontendEnvironmentType.Test, false)]
    [InlineData(FrontendEnvironmentType.QA, false)]
    [InlineData(FrontendEnvironmentType.RC, false)]
    [InlineData(FrontendEnvironmentType.Production, false)]
    [InlineData(FrontendEnvironmentType.Custom, false)]
    public void The_period_lock_is_offered_only_for_a_Local_environment(FrontendEnvironmentType type, bool local) =>
        SkoleNaervaerQuickRun.IsLocal(type).Should().Be(local);

    [Theory]
    [InlineData("2026-12-06", "2026-11")]
    [InlineData("2026-01-15", "2025-12")]
    [InlineData("2026-03-31", "2026-02")]
    [InlineData("2026-10-01", "2026-09")]
    public void The_default_period_is_the_previous_month(string today, string period) =>
        SkoleNaervaerQuickRun.DefaultPeriod(DateTimeOffset.Parse(today + "T12:00:00+01:00", System.Globalization.CultureInfo.InvariantCulture)).Should().Be(period);

    [Fact]
    public void The_default_period_uses_invariant_digits_in_any_culture()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-SA");
            SkoleNaervaerQuickRun.DefaultPeriod(new DateTimeOffset(2026, 5, 10, 0, 0, 0, TimeSpan.Zero)).Should().Be("2026-04");
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Summary_says_none_all_ready_or_how_many_are_blocked()
    {
        SkoleNaervaerQuickRun.Summary(Run()).Should().Be("Ingen scenarioer kan kjøres i dette målmiljøet.");
        SkoleNaervaerQuickRun.Summary(Run(Scenario("a", true), Scenario("b", true))).Should().Be("Alle 2 scenarioer er klare (tørrkjøring).");
        SkoleNaervaerQuickRun.Summary(Run(Scenario("a", true), Scenario("b", false), Scenario("c", false)))
            .Should().Be("1 av 3 scenarioer er klare – 2 mangler noe (se under).");
    }

    [Theory]
    [InlineData(LocalPeriodLockOutcome.Locked, true, "Låst")]
    [InlineData(LocalPeriodLockOutcome.AlreadyLocked, true, "Allerede låst")]
    [InlineData(LocalPeriodLockOutcome.NotFound, false, "Ingen åpen periode")]
    [InlineData(LocalPeriodLockOutcome.Refused, false, "Ikke tillatt")]
    [InlineData(LocalPeriodLockOutcome.Failed, false, "Feilet")]
    public void A_lock_already_in_place_is_not_a_failure(LocalPeriodLockOutcome outcome, bool ok, string label)
    {
        SkoleNaervaerQuickRun.LockOk(outcome).Should().Be(ok);
        SkoleNaervaerQuickRun.LockLabel(outcome).Should().Be(label);
    }

    [Theory]
    [InlineData("altinn-environment", "Altinn-miljø (TT02)")]
    [InlineData("altinn-app-route", "Altinn-app")]
    [InlineData("altinn-base-url", "Altinn-adresse")]
    [InlineData("altinn-event-webhook", "Meldingsutveksler-webhook")]
    [InlineData("integration:skolenaervaer-report-intake", "integrasjonen Rapportmottak")]
    [InlineData("something-new", "something-new")]
    public void Default_setup_keys_have_Norwegian_labels_and_unknown_keys_stay_as_written(string key, string label) =>
        SkoleNaervaerQuickRun.DefaultSetupLabel(key).Should().Be(label);

    [Fact]
    public void The_SkoleService_default_is_its_local_http_address() =>
        SkoleNaervaerQuickRun.DefaultSkoleServiceUrl.Should().Be("http://localhost:5019");
}
