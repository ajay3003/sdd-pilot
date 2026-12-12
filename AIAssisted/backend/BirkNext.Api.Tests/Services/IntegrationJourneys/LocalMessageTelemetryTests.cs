using System.Text.Json;
using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;
using BirkNext.Integrations;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace BirkNext.Api.Tests.Services.IntegrationJourneys;

/// <summary>
/// 2026-12-12: the local stand-in for MM / Skoletjenesten telemetry (<see cref="LocalFileSkoleNaervaerMessageTelemetry"/>) and the rule that selects
/// it (<see cref="SelectingSkoleNaervaerMessageTelemetry"/>): only with an explicit file setting AND Local Tester Mode; every read says it is a local
/// stand-in; relative event times honour the observation window; a missing file is Unavailable, never an empty pass.
/// </summary>
public sealed class LocalMessageTelemetryTests : IDisposable
{
    private static readonly Guid Delivered = Guid.Parse("5b1e2c4d-7a8f-4c3b-9d2e-1f0a6b7c8d01");
    private static readonly Guid Rejected = Guid.Parse("5b1e2c4d-7a8f-4c3b-9d2e-1f0a6b7c8d02");
    private static readonly IntegrationPlatform Platform = new() { Id = "platform-standin" };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-local-telemetry-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FixedClock _clock = new(DateTimeOffset.Parse("2026-12-12T10:00:00Z"));

    public LocalMessageTelemetryTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private string Write(string json)
    {
        var path = Path.Combine(_folder, "events.json");
        File.WriteAllText(path, json);
        return path;
    }

    private const string Events = """
        { "messages": [
          { "messageId": "5b1e2c4d-7a8f-4c3b-9d2e-1f0a6b7c8d01",
            "mm": [ { "ageMinutes": 46, "utfall": "Mottatt", "forsoek": 1, "kvittering": "Sendt", "koeMeldingId": "koe-1", "meldingstype": "Skolenaervaersrapport", "versjon": "2.0.0" },
                    { "ageMinutes": 2000, "utfall": "Midlertidig", "forsoek": 1 } ],
            "skole": [ { "ageMinutes": 46, "utfall": "Mottatt", "aarsakskode": "-", "periode": "2026-11" } ] },
          { "messageId": "5b1e2c4d-7a8f-4c3b-9d2e-1f0a6b7c8d02",
            "mm": [ { "ageMinutes": 31, "utfall": "Avvist", "aarsak": "UGYLDIG_TIMEVERDI", "forsoek": 1 } ],
            "skole": [ { "ageMinutes": 31, "utfall": "Avvist", "aarsakskode": "UGYLDIG_TIMEVERDI", "periode": "2026-11", "tillegg": false } ] } ] }
        """;

    [Fact]
    public async Task Reads_the_events_of_exactly_one_message_id_with_relative_times_and_labels_every_read_as_a_local_stand_in()
    {
        var telemetry = new LocalFileSkoleNaervaerMessageTelemetry(Write(Events), _clock);

        var mm = await telemetry.MmOutcomesAsync(Platform, Delivered, 24, default);
        mm.State.Should().Be(MessageEvidenceProviderState.Available);
        mm.Rows.Should().ContainSingle("the 2000-minute-old event is outside the 24 h window");
        mm.Rows[0].Should().Be(new MmOutcomeEvent(_clock.Now.AddMinutes(-46), "Mottatt", null, 1, "Sendt", "koe-1", "Skolenaervaersrapport", "2.0.0"));
        mm.Detail.Should().StartWith("Local stand-in:").And.Contain("not Azure telemetry").And.Contain("not evidence from MM or Skoletjenesten");
        telemetry.StandInLabel.Should().Be("local stand-in");

        (await telemetry.MmOutcomesAsync(Platform, Delivered, 72, default)).Rows.Select(row => row.Utfall).Should().Equal("Midlertidig", "Mottatt");

        var skole = await telemetry.SkoleIntakeAsync(Platform, Rejected, 24, default);
        skole.Rows.Should().ContainSingle().Which.Should().Be(new SkoleIntakeEvent(_clock.Now.AddMinutes(-31), "Avvist", "UGYLDIG_TIMEVERDI", "2026-11", false));
        (await telemetry.MmOutcomesAsync(Platform, Rejected, 24, default)).Rows.Single().Aarsak.Should().Be("UGYLDIG_TIMEVERDI");
    }

    [Fact]
    public async Task An_unknown_message_id_is_no_evidence_and_a_missing_or_broken_file_is_unavailable_never_an_empty_pass()
    {
        var telemetry = new LocalFileSkoleNaervaerMessageTelemetry(Write(Events), _clock);
        var unknown = await telemetry.SkoleIntakeAsync(Platform, Guid.NewGuid(), 168, default);
        unknown.State.Should().Be(MessageEvidenceProviderState.QueryCompletedNoEvidence);
        unknown.Detail.Should().StartWith("Local stand-in:").And.Contain("Not observed is not failed");

        var missing = await new LocalFileSkoleNaervaerMessageTelemetry(Path.Combine(_folder, "nope.json"), _clock).MmOutcomesAsync(Platform, Delivered, 24, default);
        missing.State.Should().Be(MessageEvidenceProviderState.Unavailable);
        missing.Rows.Should().BeEmpty();
        missing.Detail.Should().Contain("does not exist").And.Contain("no Azure telemetry is used");

        var broken = await new LocalFileSkoleNaervaerMessageTelemetry(Write("{ not json"), _clock).MmOutcomesAsync(Platform, Delivered, 24, default);
        broken.State.Should().Be(MessageEvidenceProviderState.Unavailable);
    }

    [Theory]
    [InlineData(true, "C:/x/events.json", true)]
    [InlineData(false, "C:/x/events.json", false)]
    [InlineData(true, null, false)]
    [InlineData(true, "  ", false)]
    [InlineData(false, null, false)]
    public void The_stand_in_is_selected_only_with_both_the_setting_and_Local_Tester_Mode(bool mode, string? file, bool expected) =>
        SelectingSkoleNaervaerMessageTelemetry.UsesLocalStandIn(mode, file).Should().Be(expected);

    [Fact]
    public void Without_Local_Tester_Mode_or_without_the_setting_the_Azure_provider_is_used_and_nothing_is_labelled_a_stand_in()
    {
        var path = Write(Events);
        var azure = new AzureMarker();
        new SelectingSkoleNaervaerMessageTelemetry(() => false, path, azure, _clock).Current.Should().BeSameAs(azure, "a backend outside Local Tester Mode never reads the file");
        new SelectingSkoleNaervaerMessageTelemetry(() => true, null, azure, _clock).Current.Should().BeSameAs(azure, "no explicit setting, no stand-in");
        new SelectingSkoleNaervaerMessageTelemetry(() => false, path, azure, _clock).StandInLabel.Should().BeNull();

        var mode = true;
        var selecting = new SelectingSkoleNaervaerMessageTelemetry(() => mode, path, azure, _clock);
        selecting.Current.Should().BeOfType<LocalFileSkoleNaervaerMessageTelemetry>();
        selecting.StandInLabel.Should().Be("local stand-in");
        mode = false; // e.g. a non-loopback listener was found after start: decided per read
        selecting.Current.Should().BeSameAs(azure);
    }

    [Theory]
    [InlineData("true", "C:/x/events.json", true)]
    [InlineData("false", "C:/x/events.json", false)]
    [InlineData(null, "C:/x/events.json", false)]
    [InlineData("true", null, false)]
    public void The_service_constructor_follows_the_configured_mode_and_setting(string? mode, string? file, bool local)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [LocalTrustedExecution.ModeSetting] = mode, [LocalFileSkoleNaervaerMessageTelemetry.FileSetting] = file,
        }).Build();
        var trusted = new LocalTrustedExecution(new StubHost(), configuration);
        trusted.ObserveListeners(["http://localhost:5099"]);
        var azure = new LogAnalyticsSkoleNaervaerMessageTelemetry(null!, _clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<LogAnalyticsSkoleNaervaerMessageTelemetry>.Instance);
        var selecting = new SelectingSkoleNaervaerMessageTelemetry(trusted, configuration, azure, _clock);
        (selecting.Current is LocalFileSkoleNaervaerMessageTelemetry).Should().Be(local);
        if (local)
        {
            trusted.ObserveListeners(["http://0.0.0.0:5099"]);
            selecting.Current.Should().BeSameAs(azure, "a non-loopback listener ends Local Tester Mode and with it the stand-in");
        }
    }

    [Fact]
    public async Task The_committed_journey_file_parses_and_holds_the_delivered_and_the_rejected_message()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "testdata", "journeys"))) dir = dir.Parent;
        dir.Should().NotBeNull("AIAssisted/testdata/journeys is found above the test output folder");
        var path = Path.Combine(dir!.FullName, "testdata", "journeys", "iqr-message-verification", "message-telemetry.json");
        JsonDocument.Parse(await File.ReadAllTextAsync(path)).RootElement.GetProperty("messages").GetArrayLength().Should().Be(2);
        var telemetry = new LocalFileSkoleNaervaerMessageTelemetry(path, _clock);
        (await telemetry.MmOutcomesAsync(Platform, Delivered, 24, default)).Rows.Should().ContainSingle(row => row.Utfall == "Mottatt" && row.Kvittering == "Sendt");
        (await telemetry.SkoleIntakeAsync(Platform, Delivered, 24, default)).Rows.Should().ContainSingle(row => row.Utfall == "Mottatt");
        (await telemetry.MmOutcomesAsync(Platform, Rejected, 24, default)).Rows.Should().ContainSingle(row => row.Utfall == "Avvist" && row.Aarsak == "UGYLDIG_TIMEVERDI");
        (await telemetry.SkoleIntakeAsync(Platform, Rejected, 24, default)).Rows.Should().ContainSingle(row => row.Aarsakskode == "UGYLDIG_TIMEVERDI");
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now => now;
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class AzureMarker : ISkoleNaervaerMessageTelemetry
    {
        public Task<MessageTelemetryRead<MmOutcomeEvent>> MmOutcomesAsync(IntegrationPlatform platform, Guid messageId, int windowHours, CancellationToken ct) => throw new NotSupportedException();
        public Task<MessageTelemetryRead<SkoleIntakeEvent>> SkoleIntakeAsync(IntegrationPlatform platform, Guid messageId, int windowHours, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "BirkNext.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
