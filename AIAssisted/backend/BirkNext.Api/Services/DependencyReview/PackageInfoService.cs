using System.Net;
using Path = System.IO.Path;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Dependencies;
using Microsoft.Extensions.Options;

namespace BirkNext.Api.Services.DependencyReview;

/// <summary>
/// 2026-12-08 (user: «Update from nuget, but keep local copy and use local copy»): the official nuget.org description of a public package, fetched
/// only when someone asks (one package, or every package of a review), then kept in App_Data and always shown from that local copy.
/// Never sent to nuget.org: a package a reviewed source publishes, or one that shares its first name part with one (M2LB.*), or one matching
/// DependencyReview:PrivatePackagePatterns. GET only, no credentials, nothing else is sent.
/// </summary>
public sealed partial class PackageInfoService(HttpClient http, IHostEnvironment environment, IOptions<DependencyHealthOptions> options)
{
    public const string RegistrationBase = PackageInfoSettings.DefaultRegistrationAddress;
    private static readonly SemaphoreSlim StoreLock = new(1, 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,127}$")]
    private static partial Regex ValidId();

    private string StorePath => Path.Combine(AppDataLocation.Root(environment), "package-info", "nuget-packages.json");
    private string SettingsPath => Path.Combine(AppDataLocation.Root(environment), "package-info", "settings.json");
    /// <summary>Packages nuget.org did not know: their name family is then treated as private (never sent again).</summary>
    private string NotFoundPath => Path.Combine(AppDataLocation.Root(environment), "package-info", "not-on-nuget.json");

    /// <summary>Name families that are public on nuget.org whatever one package of them says: a missing Microsoft.X never hides Microsoft.*.</summary>
    private static readonly HashSet<string> PublicFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "System", "Azure", "AspNetCore", "Aspire", "NuGet", "Newtonsoft", "Serilog", "xunit", "NUnit", "MSTest", "Moq", "FluentAssertions",
        "AutoMapper", "Polly", "Dapper", "Npgsql", "Swashbuckle", "OpenTelemetry", "HotChocolate", "Grpc", "Google", "Amazon", "AWSSDK", "StackExchange",
        "MediatR", "FluentValidation", "Hangfire", "Quartz", "MassTransit", "WolverineFx", "Wolverine", "Testcontainers", "Bogus", "Humanizer", "Scalar",
    };

    private HashSet<string> NotFoundFamilies()
    {
        try
        {
            var ids = File.Exists(NotFoundPath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(NotFoundPath), Json) ?? [] : [];
            return new(ids.Select(Family).Where(f => f.Length > 0 && !PublicFamilies.Contains(f)), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(StringComparer.OrdinalIgnoreCase); }
    }

    private void RememberNotFound(string packageId)
    {
        try
        {
            var ids = File.Exists(NotFoundPath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(NotFoundPath), Json) ?? [] : [];
            if (ids.Contains(packageId, StringComparer.OrdinalIgnoreCase)) return;
            ids.Add(packageId);
            Directory.CreateDirectory(Path.GetDirectoryName(NotFoundPath)!);
            File.WriteAllText(NotFoundPath, JsonSerializer.Serialize(ids.TakeLast(2000).ToList(), Json));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
    }

    public static string Family(string packageId) => packageId.Contains('.') ? packageId.Split('.')[0] : "";
    public static bool IsPublicFamily(string family) => PublicFamilies.Contains(family);

    /// <summary>The order one «update all» asks nuget.org in: first one package of every unknown name family with more than one package, alone
    /// in its round, so a private family (a company feed) is learned from one name before its siblings are sent; then all the rest.</summary>
    public static (List<string> Probes, List<string> Others) SendOrder(IReadOnlyList<string> packages)
    {
        var probes = packages.GroupBy(Family, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && g.Count() > 1 && !IsPublicFamily(g.Key)).Select(g => g.First()).ToList();
        return (probes, [.. packages.Where(p => !probes.Contains(p, StringComparer.OrdinalIgnoreCase))]);
    }
    public const string ServiceIndex = "https://api.nuget.org/v3/index.json";

    // ── System Settings → Package descriptions ─────────────────────────────────────────────────────────────────────

    public PackageInfoSettings Settings()
    {
        try { return File.Exists(SettingsPath) ? JsonSerializer.Deserialize<PackageInfoSettings>(File.ReadAllText(SettingsPath), Json) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public PackageInfoSettings SaveSettings(PackageInfoSettings settings)
    {
        var address = settings.RegistrationAddress?.Trim() ?? "";
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("The registration address must be an https address.");
        static List<string> Clean(IEnumerable<string>? values) => [.. (values ?? []).Select(v => v.Trim()).Where(v => v.Length is > 0 and <= 200).Distinct(StringComparer.OrdinalIgnoreCase).Take(100)];
        var clean = settings with
        {
            MaxAgeDays = Math.Clamp(settings.MaxAgeDays, 1, 365), TimeoutSeconds = Math.Clamp(settings.TimeoutSeconds, 3, 120), Parallel = Math.Clamp(settings.Parallel, 1, 8),
            MaxPackagesPerUpdate = Math.Clamp(settings.MaxPackagesPerUpdate, 10, 2000), RegistrationAddress = address.EndsWith('/') ? address : address + "/",
            NeverSendPatterns = Clean(settings.NeverSendPatterns), FreeLicenses = Clean(settings.FreeLicenses), ConditionLicenses = Clean(settings.ConditionLicenses),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(clean, Json));
        return clean;
    }

    public async Task<PackageInfoOverview> OverviewAsync(bool canWrite, CancellationToken ct = default)
    {
        var all = await AllAsync(ct);
        return new(Settings(), all.Count, all.Count(p => p.Replacement is not null), all.Count == 0 ? null : all.Min(p => p.FetchedAt), all.Count == 0 ? null : all.Max(p => p.FetchedAt), canWrite);
    }

    /// <summary>Asks nuget.org's service index once (only when someone clicks «Check connection»). Nothing is sent but the request itself.</summary>
    public async Task<PackageInfoConnection> CheckConnectionAsync(CancellationToken ct = default)
    {
        if (!Settings().FetchEnabled) return new(false, "Fetching from nuget.org is switched off.", null, DateTimeOffset.UtcNow);
        var settings = Settings();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        var probe = settings.RegistrationAddress == PackageInfoSettings.DefaultRegistrationAddress ? ServiceIndex : $"{settings.RegistrationAddress}newtonsoft.json/index.json";
        try
        {
            using var response = await http.GetAsync(probe, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return response.IsSuccessStatusCode
                ? new(true, "nuget.org answered.", (int)watch.ElapsedMilliseconds, DateTimeOffset.UtcNow)
                : new(false, $"nuget.org answered HTTP {(int)response.StatusCode}.", (int)watch.ElapsedMilliseconds, DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(false, $"No answer within {settings.TimeoutSeconds} seconds.", null, DateTimeOffset.UtcNow); }
        catch (HttpRequestException) { return new(false, "Could not be reached (no internet, proxy or firewall?).", null, DateTimeOffset.UtcNow); }
    }

    /// <summary>Removes the whole local copy (descriptions are fetched again on request).</summary>
    public async Task<int> ClearAsync(CancellationToken ct = default)
    {
        await StoreLock.WaitAsync(ct);
        try
        {
            var count = (await ReadAsync(ct)).Count;
            if (File.Exists(StorePath)) File.Delete(StorePath);
            return count;
        }
        finally { StoreLock.Release(); }
    }

    /// <summary>True when the package has no local copy, or one older than the configured age.</summary>
    public async Task<bool> IsStaleAsync(string packageId, CancellationToken ct = default)
    {
        var maxAge = TimeSpan.FromDays(Settings().MaxAgeDays);
        await StoreLock.WaitAsync(ct);
        try { return (await ReadAsync(ct)).GetValueOrDefault(packageId.ToLowerInvariant()) is not { } local || DateTimeOffset.UtcNow - local.FetchedAt > maxAge; }
        finally { StoreLock.Release(); }
    }

    /// <summary>Every stored copy (the page reads these; no network).</summary>
    public async Task<List<PackageInfo>> AllAsync(CancellationToken ct = default)
    {
        await StoreLock.WaitAsync(ct);
        try { return [.. (await ReadAsync(ct)).Values.OrderBy(p => p.PackageId, StringComparer.OrdinalIgnoreCase)]; }
        finally { StoreLock.Release(); }
    }

    /// <summary>Why a package is never sent to nuget.org, or null when it may be.</summary>
    public string? NotSentBecause(string packageId, IReadOnlyCollection<string> ownPackages)
    {
        if (!ValidId().IsMatch(packageId)) return "Not a NuGet package name.";
        if (options.Value.PrivatePackagePatterns.Any(p => RenovatePolicyEvaluator.Glob(p).IsMatch(packageId)))
            return "Not sent to nuget.org: it matches your private package patterns.";
        var settings = Settings();
        if (settings.NeverSendPatterns.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && RenovatePolicyEvaluator.Glob(p.Trim()).IsMatch(packageId)) is { } pattern)
            return $"Not sent to nuget.org: it matches «{pattern.Trim()}» in System Settings → Package descriptions.";
        var first = packageId.Split('.')[0];
        if (ownPackages.Any(own => string.Equals(own, packageId, StringComparison.OrdinalIgnoreCase)))
            return "Not sent to nuget.org: one of your own sources publishes it.";
        if (settings.ProtectOwnNamePrefix && first.Length > 0 && ownPackages.Any(own => own.Contains('.') && string.Equals(own.Split('.')[0], first, StringComparison.OrdinalIgnoreCase)))
            return $"Not sent to nuget.org: it looks like one of your own packages ({first}.*).";
        // 2026-12-08 (real-data check): nuget.org did not know another package of this name family, so the family is private (a company feed).
        if (settings.ProtectOwnNamePrefix && Family(packageId) is { Length: > 0 } family && NotFoundFamilies().Contains(family))
            return $"Not sent to nuget.org: nuget.org did not know another {family}.* package, so {family}.* is treated as private.";
        return null;
    }

    /// <summary>Fetches one package's description from nuget.org and keeps it as the local copy. A failure keeps the previous copy.</summary>
    public async Task<PackageInfoResult> RefreshAsync(string packageId, IReadOnlyCollection<string> ownPackages, CancellationToken ct = default)
    {
        packageId = packageId.Trim();
        if (NotSentBecause(packageId, ownPackages) is { } reason) return new(packageId, PackageInfoState.Private, reason, null);
        if (!Settings().FetchEnabled)
            return new(packageId, PackageInfoState.SwitchedOff, "Fetching from nuget.org is switched off in System Settings → Package descriptions.", (await AllAsync(ct)).FirstOrDefault(p => p.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase)));
        var (state, message, info) = await FetchAsync(packageId, ct);
        if (state == PackageInfoState.NotFound) RememberNotFound(packageId);
        await StoreLock.WaitAsync(ct);
        try
        {
            var store = await ReadAsync(ct);
            if (info is not null)
            {
                store[info.PackageId.ToLowerInvariant()] = info;
                await WriteAsync(store, ct);
            }
            var local = store.GetValueOrDefault(packageId.ToLowerInvariant());
            return new(packageId, state, info is null && local is not null ? $"{message} The local copy from {local.FetchedAt:yyyy-MM-dd} is kept." : message, info ?? local);
        }
        finally { StoreLock.Release(); }
    }

    private async Task<(PackageInfoState, string, PackageInfo?)> FetchAsync(string packageId, CancellationToken outer)
    {
        var settings = Settings();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(outer);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        var ct = timeout.Token;
        try
        {
            using var index = await GetAsync($"{settings.RegistrationAddress}{Uri.EscapeDataString(packageId.ToLowerInvariant())}/index.json", ct);
            if (index.Status == HttpStatusCode.NotFound) return (PackageInfoState.NotFound, "Not on nuget.org. It may come from a private feed.", null);
            if (index.Document is null) return (PackageInfoState.Unavailable, $"nuget.org answered HTTP {(int)index.Status}.", null);
            var pages = index.Document.RootElement.GetProperty("items").EnumerateArray().ToList();
            for (var p = pages.Count - 1; p >= 0; p--)
            {
                JsonElement items;
                PageDocument? page = null;
                if (pages[p].TryGetProperty("items", out var inline)) items = inline;
                else
                {
                    page = await GetAsync(pages[p].GetProperty("@id").GetString()!, ct);
                    if (page.Document is null) return (PackageInfoState.Unavailable, $"nuget.org answered HTTP {(int)page.Status}.", null);
                    items = page.Document.RootElement.GetProperty("items");
                }
                using (page)
                {
                    var entries = items.EnumerateArray().Select(i => i.GetProperty("catalogEntry")).ToList();
                    for (var e = entries.Count - 1; e >= 0; e--)
                    {
                        var entry = entries[e];
                        if (entry.TryGetProperty("listed", out var listed) && listed.ValueKind == JsonValueKind.False) continue;
                        return (PackageInfoState.Stored, "Fetched from nuget.org.", ToInfo(entry));
                    }
                }
            }
            return (PackageInfoState.NotFound, "nuget.org lists no version of it.", null);
        }
        catch (OperationCanceledException) when (!outer.IsCancellationRequested) { return (PackageInfoState.Unavailable, $"nuget.org did not answer within {settings.TimeoutSeconds} seconds.", null); }
        catch (HttpRequestException) { return (PackageInfoState.Unavailable, "nuget.org could not be reached.", null); }
        catch (Exception e) when (e is JsonException or System.Collections.Generic.KeyNotFoundException or InvalidOperationException) { return (PackageInfoState.Unavailable, "nuget.org's answer could not be read.", null); }
    }

    private static string? Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() is { Length: > 0 } s ? s.Trim() : null,
            JsonValueKind.Array => string.Join(", ", v.EnumerateArray().Select(x => x.GetString()).OfType<string>()) is { Length: > 0 } joined ? joined : null,
            _ => null,
        } : null;

    private static PackageInfo ToInfo(JsonElement entry) => new()
    {
        PackageId = Text(entry, "id") ?? "", LatestVersion = Text(entry, "version"), Title = Text(entry, "title"), Summary = Text(entry, "summary"),
        Description = Text(entry, "description") is { } d ? (d.Length > 4000 ? d[..4000] + " …" : d) : null,
        ProjectUrl = Text(entry, "projectUrl") is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? url : null,
        Authors = Text(entry, "authors"),
        Tags = entry.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array ? [.. tags.EnumerateArray().Select(t => t.GetString()).OfType<string>().Take(12)]
            : Text(entry, "tags")?.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Take(12).ToList() ?? [],
        FetchedAt = DateTimeOffset.UtcNow,
        Replacement = Deprecation(entry),
        LicenseExpression = Text(entry, "licenseExpression"),
        LicenseUrl = Text(entry, "licenseUrl") is { } license && Uri.TryCreate(license, UriKind.Absolute, out var lu) && lu.Scheme == Uri.UriSchemeHttps ? license : null,
    };

    /// <summary>The author's deprecation note on the newest listed version: reasons, message and the package to use instead (if named).</summary>
    private static PackageReplacement? Deprecation(JsonElement entry)
    {
        if (!entry.TryGetProperty("deprecation", out var d) || d.ValueKind != JsonValueKind.Object) return null;
        var reasons = d.TryGetProperty("reasons", out var r) && r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().Select(x => x.GetString()).OfType<string>().ToList() : [];
        string? alternate = null, range = null;
        if (d.TryGetProperty("alternatePackage", out var alt) && alt.ValueKind == JsonValueKind.Object)
        {
            alternate = Text(alt, "id");
            range = Text(alt, "range");
        }
        var message = Text(d, "message") is { } m ? (m.Length > 1000 ? m[..1000] + " …" : m) : null;
        return new PackageReplacement(reasons, message, alternate, range is "*" or "" ? null : range);
    }

    private sealed class PageDocument(HttpStatusCode status, JsonDocument? document) : IDisposable
    {
        public HttpStatusCode Status { get; } = status;
        public JsonDocument? Document { get; } = document;
        public void Dispose() => Document?.Dispose();
    }

    private async Task<PageDocument> GetAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.OK) return new(response.StatusCode, null);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return new(HttpStatusCode.OK, await JsonDocument.ParseAsync(stream, cancellationToken: ct));
    }

    private async Task<Dictionary<string, PackageInfo>> ReadAsync(CancellationToken ct)
    {
        if (!File.Exists(StorePath)) return new(StringComparer.Ordinal);
        try
        {
            await using var stream = File.OpenRead(StorePath);
            return await JsonSerializer.DeserializeAsync<Dictionary<string, PackageInfo>>(stream, Json, ct) ?? new(StringComparer.Ordinal);
        }
        catch (JsonException) { return new(StringComparer.Ordinal); }
    }

    private async Task WriteAsync(Dictionary<string, PackageInfo> store, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        var temp = StorePath + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(store, Json), ct);
        File.Move(temp, StorePath, overwrite: true);
    }
}
