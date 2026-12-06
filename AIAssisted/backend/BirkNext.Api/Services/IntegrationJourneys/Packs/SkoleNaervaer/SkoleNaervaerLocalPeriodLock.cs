using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Integrations;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;

/// <summary>
/// 2026-12-06 (user: «Implementer» — a Periodeavslutning runner against a local M2LB only): locks one Skolenærvær period in a LOCAL M2LB through
/// SkoleService's local-only endpoint <c>POST /api/skole/v1/local/periods/{period}/lock-now</c> (M2LB LocalEndpoints; it exists only in local
/// mode). The former rule «BirkNext never locks a period» is now: BirkNext locks a period only against a local M2LB (Target Environment type
/// Local and a SkoleService address on this computer), and only when a person clicks. Locking is irreversible per period: a second lock answers
/// 409 LOCK_ALREADY_RUN, which is recorded as «Allerede låst» — not a failure — so the test can be run again. The development login of a local
/// M2LB takes the user's id as the Bearer token (M2LB DevDataSeeder: dev user 11111111-…); it is an id, not a secret. Every attempt is recorded
/// (newest 50). Following the event to Bufdata stays an observation (Service Bus, Parquet Quality Review).
/// </summary>
public sealed class SkoleNaervaerLocalPeriodLock(HttpClient http, string directory)
{
    public const string DefaultDevelopmentUser = "11111111-1111-1111-1111-111111111111";
    private const int Keep = 50;
    private static readonly Regex PeriodPattern = new(@"^\d{4}-(0[1-9]|1[0-2])$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private string HistoryPath => Path.Combine(directory, "skolenaervaer-period-locks.json");

    public SkoleNaervaerLocalPeriodLock(HttpClient http, IHostEnvironment environment) : this(http, Path.Combine(AppDataLocation.Root(environment), "integration-journeys")) { }

    /// <summary>Why this request may not lock anything, or null.</summary>
    public static string? Refusal(LocalPeriodLockRequest request)
    {
        if (!string.Equals(request.EnvironmentType?.Trim(), "Local", StringComparison.OrdinalIgnoreCase))
            return "Periodelås kjøres bare mot en lokal M2LB (målmiljø av typen Local). DEV, QA og produksjon låses av en operatør.";
        if (!Uri.TryCreate(request.SkoleServiceUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !uri.IsLoopback)
            return "SkoleService-adressen må være på denne maskinen (localhost eller 127.0.0.1).";
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query)) return "SkoleService-adressen kan ikke inneholde brukernavn eller spørring.";
        if (!PeriodPattern.IsMatch(request.Period?.Trim() ?? "")) return "Perioden skrives som åååå-mm, for eksempel 2026-11.";
        if (request.DevelopmentUserId is { Length: > 0 } user && !Guid.TryParse(user, out _)) return "Utviklingsbrukeren er en id (GUID).";
        return null;
    }

    public async Task<LocalPeriodLockRun> LockAsync(LocalPeriodLockRequest request, CancellationToken ct)
    {
        var period = request.Period?.Trim() ?? "";
        if (Refusal(request) is { } refusal) return await RecordAsync(new(Guid.NewGuid(), request.EnvironmentId, period, LocalPeriodLockOutcome.Refused, null, refusal, DateTimeOffset.UtcNow), ct);
        var target = new Uri(new Uri(request.SkoleServiceUrl.Trim().TrimEnd('/') + "/"), $"api/skole/v1/local/periods/{Uri.EscapeDataString(period)}/lock-now");
        LocalPeriodLockRun run;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, target);
            message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", string.IsNullOrWhiteSpace(request.DevelopmentUserId) ? DefaultDevelopmentUser : request.DevelopmentUserId.Trim());
            using var response = await http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            run = Interpret(request.EnvironmentId, period, (int)response.StatusCode, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            run = new(Guid.NewGuid(), request.EnvironmentId, period, LocalPeriodLockOutcome.Failed, null,
                ex is TaskCanceledException ? "SkoleService svarte ikke i tide." : "Fikk ikke kontakt med SkoleService på adressen. Kjører M2LB lokalt?", DateTimeOffset.UtcNow);
        }
        return await RecordAsync(run, ct);
    }

    /// <summary>The answer in Norwegian: 200 locked, 409 LOCK_ALREADY_RUN already locked (not a failure), 404 no open period / not local mode.</summary>
    public static LocalPeriodLockRun Interpret(string environmentId, string period, int status, string body)
    {
        var now = DateTimeOffset.UtcNow;
        string? effective = null;
        try { using var doc = JsonDocument.Parse(body); if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("effectiveLockAt", out var at)) effective = at.ToString(); } catch (JsonException) { }
        return status switch
        {
            (int)HttpStatusCode.OK => new(Guid.NewGuid(), environmentId, period, LocalPeriodLockOutcome.Locked, status,
                $"Perioden {period} er låst{(effective is null ? "" : $" (låst {effective})")}. SkolenaervaerPeriodClosed skal nå publiseres én gang.", now, effective),
            (int)HttpStatusCode.Conflict => new(Guid.NewGuid(), environmentId, period, LocalPeriodLockOutcome.AlreadyLocked, status,
                $"Perioden {period} var allerede låst (LOCK_ALREADY_RUN). Det er forventet når testen kjøres flere ganger – ikke en feil.", now),
            (int)HttpStatusCode.NotFound => new(Guid.NewGuid(), environmentId, period, LocalPeriodLockOutcome.NotFound, status,
                $"Ingen åpen periode {period} å låse, eller SkoleService kjører ikke i lokal modus (lock-now finnes bare lokalt).", now),
            _ => new(Guid.NewGuid(), environmentId, period, LocalPeriodLockOutcome.Failed, status, $"SkoleService svarte HTTP {status}.", now),
        };
    }

    /// <summary>Removes this environment's recorded attempts (BirkNext's own records). The period itself stays locked in SkoleService.</summary>
    public int Forget(string environmentId)
    {
        Gate.Wait();
        try
        {
            var all = Read();
            var removed = all.RemoveAll(r => r.EnvironmentId == environmentId);
            if (removed > 0) File.WriteAllText(HistoryPath, JsonSerializer.Serialize(all, Json));
            return removed;
        }
        catch (IOException) { return 0; }
        finally { Gate.Release(); }
    }

    public IReadOnlyList<LocalPeriodLockRun> History(string environmentId) => [.. Read().Where(r => r.EnvironmentId == environmentId).OrderByDescending(r => r.At)];

    private async Task<LocalPeriodLockRun> RecordAsync(LocalPeriodLockRun run, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(directory);
            var all = Read();
            all.Add(run);
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(all.OrderByDescending(r => r.At).Take(Keep).ToList(), Json));
        }
        catch (IOException) { }
        finally { Gate.Release(); }
        return run;
    }

    private List<LocalPeriodLockRun> Read()
    {
        try { return File.Exists(HistoryPath) ? JsonSerializer.Deserialize<List<LocalPeriodLockRun>>(File.ReadAllText(HistoryPath), Json) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; }
    }
}
