using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Integrations;

namespace BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;

/// <summary>
/// 2026-12-12: a deterministic LOCAL STAND-IN for MM's outcome events and Skoletjenesten's intake log, so Runtime Message Verification can be
/// exercised end to end on an isolated BirkNext without Azure. It reads synthetic events for one MU message id from a JSON file named by
/// <see cref="FileSetting"/> (the workflow runner points it at <c>AIAssisted/testdata/journeys/iqr-message-verification/</c>). Every read says it
/// is a local stand-in (provider name, detail and evidence basis): it is never presented as Azure telemetry and proves nothing about MM or
/// Skoletjenesten. Selected only by <see cref="SelectingSkoleNaervaerMessageTelemetry"/> (explicit setting AND Local Tester Mode).
/// <para>File format: <c>{ "messages": [ { "messageId": "uuid", "mm": [ { "ageMinutes", "utfall", "aarsak", "forsoek", "kvittering",
/// "koeMeldingId", "meldingstype", "versjon" } ], "skole": [ { "ageMinutes", "utfall", "aarsakskode", "periode", "tillegg" } ] } ] }</c>.
/// Event times are relative (minutes before the read), so the observation window applies the same way on every run.</para>
/// </summary>
public sealed class LocalFileSkoleNaervaerMessageTelemetry(string path, TimeProvider clock) : ISkoleNaervaerMessageTelemetry
{
    public const string FileSetting = "BirkNext:LocalMessageTelemetryFile";
    public const string Label = "local stand-in";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public string Path { get; } = path;
    public string? StandInLabel => Label;

    private string Source => $"local stand-in file {System.IO.Path.GetFileName(Path)} (synthetic events, not Azure telemetry)";

    public Task<MessageTelemetryRead<MmOutcomeEvent>> MmOutcomesAsync(IntegrationPlatform platform, Guid messageId, int windowHours, CancellationToken ct) =>
        ReadAsync(messageId, windowHours, "MM outcome events", message => message.Mm ?? [], (e, at) => new MmOutcomeEvent(at, e.Utfall ?? "", Blank(e.Aarsak), e.Forsoek,
            Blank(e.Kvittering), Blank(e.KoeMeldingId), Blank(e.Meldingstype), Blank(e.Versjon)), e => e.AgeMinutes, ct);

    public Task<MessageTelemetryRead<SkoleIntakeEvent>> SkoleIntakeAsync(IntegrationPlatform platform, Guid messageId, int windowHours, CancellationToken ct) =>
        ReadAsync(messageId, windowHours, "Skoletjenesten intake log", message => message.Skole ?? [], (e, at) => new SkoleIntakeEvent(at, Blank(e.Utfall), Blank(e.Aarsakskode),
            Blank(e.Periode), e.Tillegg), e => e.AgeMinutes, ct);

    private async Task<MessageTelemetryRead<T>> ReadAsync<TFile, T>(Guid messageId, int windowHours, string what, Func<FileMessage, IReadOnlyList<TFile>> rows,
        Func<TFile, DateTimeOffset, T> map, Func<TFile, int> age, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var window = Math.Clamp(windowHours, 1, 168);
        MessageTelemetryRead<T> State(MessageEvidenceProviderState state, string detail) => new(state, detail, [], now);
        FileContent? content;
        try
        {
            if (!File.Exists(Path)) return State(MessageEvidenceProviderState.Unavailable, $"Local stand-in: the events file {System.IO.Path.GetFileName(Path)} does not exist. Nothing was read; no Azure telemetry is used.");
            await using var stream = File.OpenRead(Path);
            content = await JsonSerializer.DeserializeAsync<FileContent>(stream, Json, ct);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return State(MessageEvidenceProviderState.Unavailable, $"Local stand-in: the events file {System.IO.Path.GetFileName(Path)} could not be read ({ex.GetType().Name}). No Azure telemetry is used.");
        }
        var message = content?.Messages?.FirstOrDefault(item => Guid.TryParse(item.MessageId, out var id) && id == messageId);
        var mapped = message is null ? [] : rows(message).Where(item => age(item) >= 0 && age(item) <= window * 60)
            .Select(item => (Row: item, At: now.AddMinutes(-age(item)))).OrderBy(item => item.At).Take(LogAnalyticsSkoleNaervaerMessageTelemetry.MaxRows)
            .Select(item => map(item.Row, item.At)).ToArray();
        return mapped.Length == 0
            ? State(MessageEvidenceProviderState.QueryCompletedNoEvidence, $"Local stand-in: the read of {what} completed: no record for this message id in the last {window} hours of the {Source}. Not observed is not failed.")
            : new(MessageEvidenceProviderState.Available, $"Local stand-in: {mapped.Length} record(s) of {what} in the last {window} hours, from the {Source}. This is not evidence from MM or Skoletjenesten.", mapped, now);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal sealed record FileContent(IReadOnlyList<FileMessage>? Messages);
    internal sealed record FileMessage(string? MessageId, IReadOnlyList<FileMmEvent>? Mm, IReadOnlyList<FileSkoleEvent>? Skole);
    internal sealed record FileMmEvent(int AgeMinutes, string? Utfall, string? Aarsak, int? Forsoek, string? Kvittering, string? KoeMeldingId, string? Meldingstype, string? Versjon);
    internal sealed record FileSkoleEvent(int AgeMinutes, string? Utfall, string? Aarsakskode, string? Periode, [property: JsonPropertyName("tillegg")] bool Tillegg);
}

/// <summary>
/// Chooses the telemetry provider for each read: the local stand-in only while BOTH hold — <see cref="LocalFileSkoleNaervaerMessageTelemetry.FileSetting"/>
/// names a file (set explicitly, e.g. by the workflow runner for its isolated stack) AND Local Tester Mode is active (loopback-only instance).
/// Otherwise — no setting, or a backend that is not in Local Tester Mode — the Log Analytics provider is used, exactly as before. Decided per read,
/// because Local Tester Mode is confirmed only once the listeners are known.
/// </summary>
public sealed class SelectingSkoleNaervaerMessageTelemetry(Func<bool> localTesterModeActive, string? file, ISkoleNaervaerMessageTelemetry azure, TimeProvider clock)
    : ISkoleNaervaerMessageTelemetry
{
    private readonly LocalFileSkoleNaervaerMessageTelemetry? _local = string.IsNullOrWhiteSpace(file) ? null : new LocalFileSkoleNaervaerMessageTelemetry(file.Trim(), clock);

    public SelectingSkoleNaervaerMessageTelemetry(LocalTrustedExecution local, IConfiguration configuration, LogAnalyticsSkoleNaervaerMessageTelemetry azure, TimeProvider clock)
        : this(() => local.ModeActive, configuration[LocalFileSkoleNaervaerMessageTelemetry.FileSetting], azure, clock) { }

    /// <summary>The selection rule: a configured file and an active Local Tester Mode, never one without the other.</summary>
    public static bool UsesLocalStandIn(bool localTesterModeActive, string? file) => localTesterModeActive && !string.IsNullOrWhiteSpace(file);

    /// <summary>The provider used for a read now.</summary>
    public ISkoleNaervaerMessageTelemetry Current => _local is not null && UsesLocalStandIn(localTesterModeActive(), _local.Path) ? _local : azure;

    public string? StandInLabel => Current.StandInLabel;

    public Task<MessageTelemetryRead<MmOutcomeEvent>> MmOutcomesAsync(IntegrationPlatform platform, Guid messageId, int windowHours, CancellationToken ct) =>
        Current.MmOutcomesAsync(platform, messageId, windowHours, ct);

    public Task<MessageTelemetryRead<SkoleIntakeEvent>> SkoleIntakeAsync(IntegrationPlatform platform, Guid messageId, int windowHours, CancellationToken ct) =>
        Current.SkoleIntakeAsync(platform, messageId, windowHours, ct);
}
