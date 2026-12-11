using BirkNext.Api.Services.AltinnTesting;
using BirkNext.Integrations;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.AltinnTesting;

/// <summary>2026-12-11 (one owner per value): the message-flow Altinn copy moves once into EMPTY Connected Systems → Altinn fields only.</summary>
public sealed class AltinnSettingsOwnerMigrationTests
{
    private static readonly AltinnTestConfiguration Old = new()
    {
        Environment = ExternalTestEnvironment.Test, AppIdentifier = " buf/skolenaervaer ", BaseUrlReference = "https://buf.apps.tt02.altinn.no/buf/skolenaervaer",
    };

    [Fact]
    public void Empty_Connected_Systems_fields_are_filled_one_field_at_a_time()
    {
        var updates = AltinnSettingsOwnerMigration.Updates(Old, new AltinnEnvironmentSettings());
        updates.Should().HaveCount(3);
        updates.Select(u => (u.Environment, u.AppIdentifier, u.AppBaseUrl)).Should().Equal(
            ("Test", null, null), (null, "buf/skolenaervaer", null), (null, null, "https://buf.apps.tt02.altinn.no/buf/skolenaervaer"));
    }

    [Fact]
    public void A_value_already_in_Connected_Systems_is_never_overwritten_and_Production_is_never_copied()
    {
        var saved = new AltinnEnvironmentSettings { Environment = ExternalTestEnvironment.Test, AppIdentifier = "buf/other", AppBaseUrl = "https://buf.apps.tt02.altinn.no/buf/other" };
        AltinnSettingsOwnerMigration.Updates(Old, saved).Should().BeEmpty();
        AltinnSettingsOwnerMigration.Updates(new AltinnTestConfiguration { Environment = ExternalTestEnvironment.Production }, new AltinnEnvironmentSettings()).Should().BeEmpty();
        AltinnSettingsOwnerMigration.Updates(new AltinnTestConfiguration(), new AltinnEnvironmentSettings()).Should().BeEmpty();
    }

    private static IntegrationDefinition Intake(string? endpoint = null) => new()
    {
        Id = "dev:intake", EnvironmentId = "dev", DisplayName = "Skolenærvær – Altinn report intake", Kind = IntegrationKind.HttpApi, Enabled = true,
        Producer = "Altinn (TT02)", Consumer = new IntegrationConsumer { DisplayName = "MU" }, EndpointOrTopic = endpoint,
    };

    [Fact]
    public void The_old_webhook_fills_only_an_empty_report_intake_record_and_never_in_Production()
    {
        var hook = Old with { EndpointReference = "https://meldingsutvekslerqa.bufetat.no/api/altinn/webhook" };
        AltinnSettingsOwnerMigration.WebhookTarget("dev", hook, [Intake()])!.Id.Should().Be("dev:intake");
        AltinnSettingsOwnerMigration.WebhookTarget("dev", hook, [Intake("https://kept.example.invalid/hook")]).Should().BeNull("a value in the catalog is never overwritten");
        AltinnSettingsOwnerMigration.WebhookTarget("prod", hook, [Intake()]).Should().BeNull("never a Production environment");
        AltinnSettingsOwnerMigration.WebhookTarget("dev", hook with { Environment = ExternalTestEnvironment.Production }, [Intake()]).Should().BeNull();
        AltinnSettingsOwnerMigration.WebhookTarget("dev", hook with { EndpointReference = "https://x.example.invalid/hook?client_secret=abc123def456" }, [Intake()]).Should().BeNull("never a credential");
        AltinnSettingsOwnerMigration.WebhookTarget("dev", Old, [Intake()]).Should().BeNull("nothing to move");
        AltinnSettingsOwnerMigration.WebhookTarget("dev", hook, []).Should().BeNull("no report-intake record");
    }
}
