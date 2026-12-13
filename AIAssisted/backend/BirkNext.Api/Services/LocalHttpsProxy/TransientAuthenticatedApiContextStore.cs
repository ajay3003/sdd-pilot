using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>Non-secret description of an in-memory authenticated API context.</summary>
/// <param name="Generation">How many different credentials the profile has held since the backend started (1 = the first sign-in; it grows when
/// the application renews its token or the tester signs in again). Re-observing the same token keeps the generation.</param>
/// <param name="Identity">Non-reversible reference to the signed-in identity (see <see cref="BearerTokenMetadata.Identity"/>), or null.</param>
public sealed record AuthenticatedApiContextDescriptor(string ObservedHost, DateTimeOffset ObservedAt, DateTimeOffset ExpiresAt, string Format, IReadOnlyList<string> ApprovedAuthorities,
    int Generation = 1, string? Identity = null);

/// <summary>Which attended credential was applied to a request: its generation, identity reference and expiry. Never the value.</summary>
public sealed record AttendedSessionStamp(int Generation, string? Identity, DateTimeOffset ExpiresAt);

/// <summary>
/// Read-only surface for the rest of the application. Deliberately offers no way to obtain the credential: callers ask whether an
/// authenticated API context exists and delegate execution to <see cref="IAuthenticatedApiExecutionService"/>.
/// </summary>
public interface ITransientAuthenticatedApiContextStore
{
    bool IsAuthenticatedApiContextAvailable(string profileId, string contextFingerprint);
    AuthenticatedApiContextDescriptor? Describe(string profileId, string contextFingerprint);
    void Invalidate(string profileId);
    void InvalidateAll();
    int PurgeExpired();
}

/// <summary>Write/apply surface. Only the proxy session (store) and the execution service (apply) use it.</summary>
internal interface ITransientCredentialSink
{
    /// <param name="observedPath">2026-12-10: the path of the request the bearer was observed on. The bearer is also kept for that API area (host +
    /// first two path segments, «/api/person»), because an application may use one token per API (a real M2LB run: a token for
    /// /api/autorisasjon was refused by /api/person, «The audience '(null)' is invalid»).</param>
    void Store(string profileId, string contextFingerprint, string observedHost, ApprovedHostSet scope, string bearerToken, DateTimeOffset expiresAt, string format, string? identity = null,
        string? observedPath = null);
    /// <summary>Applies the credential to an HTTPS request for an approved authority of the same environment. False when unavailable or out of scope.</summary>
    bool TryApply(string profileId, string contextFingerprint, HttpRequestMessage request);
    /// <summary>As <see cref="TryApply(string, string, HttpRequestMessage)"/>, and says which credential generation was applied.</summary>
    bool TryApply(string profileId, string contextFingerprint, HttpRequestMessage request, out AttendedSessionStamp? stamp);
    /// <summary>Approved host set of the current (non-expired) context for the profile, so a review can pre-validate a target host without holding a runtime session. Null when no valid context exists.</summary>
    ApprovedHostSet? ScopeOf(string profileId, string contextFingerprint);
    /// <summary>
    /// The credential for one performance run against <paramref name="target"/> (an approved HTTPS authority of the same environment), with its
    /// expiry. Only the performance execution service calls it, to hand the value to its k6 container's process environment for that run.
    /// False when unavailable, expired or out of scope.
    /// </summary>
    bool TryLease(string profileId, string contextFingerprint, Uri target, out string bearerToken, out DateTimeOffset expiresAt);
}

/// <summary>
/// Memory-only holder of observed Bearer credentials, one per Target Environment profile, bound to the environment's context
/// fingerprint and approved authorities, with automatic expiry. Entries are zeroed on invalidation. Nothing here is serializable:
/// the secret lives in a private byte array of a private class with no accessor.
/// </summary>
public sealed class TransientAuthenticatedApiContextStore(Func<DateTimeOffset>? clock = null) : ITransientAuthenticatedApiContextStore, ITransientCredentialSink, IDisposable
{
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _generations = new(StringComparer.Ordinal);
    /// <summary>The newest bearer per API area («profile|host/api/person»), next to the newest bearer of the environment (the fallback).</summary>
    private readonly ConcurrentDictionary<string, Entry> _areas = new(StringComparer.Ordinal);
    /// <summary>2026-12-10: API areas a run was refused on (HTTP 401) while the dedicated browser had no sign-in for them. 2026-12-13 (audit G4): per
    /// environment context, «profile|fingerprint|area» → when, so a changed environment never shows (or holds runs on) an old refusal.</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _refused = new(StringComparer.Ordinal);

    private static string RefusalPrefix(string profileId, string contextFingerprint) => $"{profileId}|{contextFingerprint}|";

    /// <summary>The API area of a request: host and the first two path segments («m2lbqa.example.no/api/person»); null without a path.</summary>
    internal static string? Area(string host, string? path)
    {
        var segments = (path ?? "").Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 ? null : $"{host.ToLowerInvariant()}/{string.Join('/', segments.Take(2)).ToLowerInvariant()}";
    }

    private static string AreaKey(string profileId, string area) => $"{profileId}|{area}";

    /// <summary>2026-12-10: the API areas the dedicated browser has signed in to for this environment: area, last seen, expiry. Never a token.</summary>
    public IReadOnlyList<(string Area, DateTimeOffset SeenAt, DateTimeOffset ExpiresAt)> AreaSignIns(string profileId, string contextFingerprint) =>
        [.. _areas.Where(p => p.Key.StartsWith(profileId + "|", StringComparison.Ordinal) && string.Equals(p.Value.ContextFingerprint, contextFingerprint, StringComparison.Ordinal))
            .Select(p => (p.Key[(profileId.Length + 1)..], p.Value.ObservedAt, p.Value.ExpiresAt))];

    /// <summary>2026-12-10: a run on this API was refused (HTTP 401) without a sign-in of the dedicated browser for it. 2026-12-13 (G4): kept for this
    /// environment context only; refusals of the profile's other (earlier) contexts are dropped.</summary>
    public void NoteRefused(string profileId, string contextFingerprint, Uri uri)
    {
        if (string.IsNullOrWhiteSpace(profileId) || string.IsNullOrWhiteSpace(contextFingerprint) || Area(uri.IdnHost, uri.AbsolutePath) is not { } area) return;
        ForgetRefusalsOfOtherContexts(profileId, contextFingerprint);
        _refused[RefusalPrefix(profileId, contextFingerprint) + area] = _clock();
    }

    /// <summary>The refused API areas of exactly this environment context. Another context's refusals are never shown.</summary>
    public IReadOnlyList<(string Area, DateTimeOffset At)> Refusals(string profileId, string contextFingerprint)
    {
        var prefix = RefusalPrefix(profileId, contextFingerprint);
        return [.. _refused.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(p => (p.Key[prefix.Length..], p.Value))];
    }

    /// <summary>2026-12-13 (G4): the environment changed (a sign-in or refusal under a new context): the old context's refusals go.</summary>
    private void ForgetRefusalsOfOtherContexts(string profileId, string contextFingerprint)
    {
        var keep = RefusalPrefix(profileId, contextFingerprint);
        foreach (var key in _refused.Keys.Where(k => k.StartsWith(profileId + "|", StringComparison.Ordinal) && !k.StartsWith(keep, StringComparison.Ordinal)).ToArray())
            _refused.TryRemove(key, out _);
    }

    public bool IsAuthenticatedApiContextAvailable(string profileId, string contextFingerprint) => Current(profileId, contextFingerprint) is not null;

    /// <summary>2026-12-11 («Kjør som»): the dedicated browser's sign-in (any API area, not expired) is this user. Compared in memory; never a token out.</summary>
    public bool SignedInAs(string profileId, string contextFingerprint, Guid objectId)
    {
        var now = _clock();
        return _areas.Where(p => p.Key.StartsWith(profileId + "|", StringComparison.Ordinal)).Select(p => p.Value)
            .Append(Current(profileId, contextFingerprint)).OfType<Entry>()
            .Any(e => e.ExpiresAt > now && string.Equals(e.ContextFingerprint, contextFingerprint, StringComparison.Ordinal) && e.TryReveal(out var token) && BearerTokenInspector.IsFor(token, objectId));
    }

    public AuthenticatedApiContextDescriptor? Describe(string profileId, string contextFingerprint) =>
        Current(profileId, contextFingerprint) is { } entry ? new(entry.ObservedHost, entry.ObservedAt, entry.ExpiresAt, entry.Format, entry.Scope.Authorities, entry.Generation, entry.Identity) : null;

    public void Invalidate(string profileId)
    {
        if (_entries.TryRemove(profileId, out var entry)) entry.Wipe();
        foreach (var key in _areas.Keys.Where(k => k.StartsWith(profileId + "|", StringComparison.Ordinal)).ToArray())
            if (_areas.TryRemove(key, out var area)) area.Wipe();
        foreach (var key in _refused.Keys.Where(k => k.StartsWith(profileId + "|", StringComparison.Ordinal)).ToArray()) _refused.TryRemove(key, out _);
    }

    public void InvalidateAll() { foreach (var key in _entries.Keys.ToArray()) Invalidate(key); }

    public int PurgeExpired()
    {
        var now = _clock();
        var purged = 0;
        foreach (var pair in _entries)
            if (pair.Value.ExpiresAt <= now && _entries.TryRemove(pair.Key, out var entry)) { entry.Wipe(); purged++; }
        foreach (var pair in _areas)
            if (pair.Value.ExpiresAt <= now && _areas.TryRemove(pair.Key, out var area)) area.Wipe();
        return purged;
    }

    void ITransientCredentialSink.Store(string profileId, string contextFingerprint, string observedHost, ApprovedHostSet scope, string bearerToken, DateTimeOffset expiresAt, string format, string? identity,
        string? observedPath)
    {
        if (string.IsNullOrWhiteSpace(profileId) || string.IsNullOrWhiteSpace(contextFingerprint) || !BearerTokenInspector.LooksLikeBearerToken(bearerToken))
            throw new ArgumentException("A profile, context fingerprint and well-formed bearer credential are required.");
        ForgetRefusalsOfOtherContexts(profileId, contextFingerprint);
        var bytes = Encoding.UTF8.GetBytes(bearerToken);
        var hash = SHA256.HashData(bytes);
        // The proxy re-stores the credential on every successful observed request: the same token keeps its generation, a new one increments it.
        var same = _entries.TryGetValue(profileId, out var previous) && previous.ContextFingerprint == contextFingerprint && CryptographicOperations.FixedTimeEquals(previous.TokenHash, hash);
        var generation = same ? previous!.Generation : _generations.AddOrUpdate(profileId, 1, (_, g) => g + 1);
        var entry = new Entry(contextFingerprint, observedHost, scope, bytes, _clock(), expiresAt, format, hash, generation, identity);
        // 2026-12-13 (Kode67StandInTests, 2 of 10 runs refused as «another person»): the area's own copy of the secret is made BEFORE either entry is
        // published. The application calls its APIs in parallel with one token, so the proxy stores several times at once; a copy taken after
        // publishing could be taken from an array a parallel Store had already wiped, and the API area then held a token of zero bytes.
        var area = Area(observedHost, observedPath);
        var areaEntry = area is null ? null : new Entry(contextFingerprint, observedHost, scope, Encoding.UTF8.GetBytes(bearerToken), _clock(), expiresAt, format, hash, generation, identity);
        _entries.AddOrUpdate(profileId, entry, (_, old) => { old.Wipe(); return entry; });
        if (area is not null) _areas.AddOrUpdate(AreaKey(profileId, area), areaEntry!, (_, old) => { old.Wipe(); return areaEntry!; });
    }

    /// <summary>
    /// True when the application has sent a bearer to this API area (not expired). Without one, a run falls back to the environment's newest
    /// bearer — usually another API's token, which the API refuses (HTTP 401).
    /// </summary>
    public bool HasAreaSignIn(string profileId, string contextFingerprint, Uri uri) =>
        Area(uri.IdnHost, uri.AbsolutePath) is { } area && _areas.TryGetValue(AreaKey(profileId, area), out var own)
        && own.ExpiresAt > _clock() && string.Equals(own.ContextFingerprint, contextFingerprint, StringComparison.Ordinal);

    /// <summary>The bearer the application used for the request's API area, else the environment's newest bearer.</summary>
    private Entry? For(string profileId, string contextFingerprint, Uri uri)
    {
        if (Area(uri.IdnHost, uri.AbsolutePath) is { } area && _areas.TryGetValue(AreaKey(profileId, area), out var own)
            && own.ExpiresAt > _clock() && string.Equals(own.ContextFingerprint, contextFingerprint, StringComparison.Ordinal))
            return own;
        return Current(profileId, contextFingerprint);
    }

    bool ITransientCredentialSink.TryApply(string profileId, string contextFingerprint, HttpRequestMessage request) =>
        ((ITransientCredentialSink)this).TryApply(profileId, contextFingerprint, request, out _);

    bool ITransientCredentialSink.TryApply(string profileId, string contextFingerprint, HttpRequestMessage request, out AttendedSessionStamp? stamp)
    {
        stamp = null;
        if (request.RequestUri is not { IsAbsoluteUri: true } uri || Readable(profileId, contextFingerprint, uri) is not { } read) return false;
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", read.Secret);
        stamp = new(read.Entry.Generation, read.Entry.Identity, read.Entry.ExpiresAt);
        return true;
    }

    /// <summary>The entry for <paramref name="uri"/> and its secret. An entry wiped while it is read was replaced by a newer sign-in at that moment:
    /// the current entry is read again (a few times at most), never the wiped value.</summary>
    private (Entry Entry, string Secret)? Readable(string profileId, string contextFingerprint, Uri uri)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var entry = For(profileId, contextFingerprint, uri);
            if (entry is null || !entry.Scope.ContainsUri(uri)) return null;
            if (entry.TryReveal(out var secret)) return (entry, secret);
        }
        return null;
    }

    ApprovedHostSet? ITransientCredentialSink.ScopeOf(string profileId, string contextFingerprint) => Current(profileId, contextFingerprint)?.Scope;

    bool ITransientCredentialSink.TryLease(string profileId, string contextFingerprint, Uri target, out string bearerToken, out DateTimeOffset expiresAt)
    {
        (bearerToken, expiresAt) = ("", default);
        if (!target.IsAbsoluteUri || Readable(profileId, contextFingerprint, target) is not { } read) return false;
        (bearerToken, expiresAt) = (read.Secret, read.Entry.ExpiresAt);
        return true;
    }

    private Entry? Current(string profileId, string contextFingerprint)
    {
        if (!_entries.TryGetValue(profileId, out var entry)) return null;
        if (entry.ExpiresAt <= _clock()) { Invalidate(profileId); return null; }
        return string.Equals(entry.ContextFingerprint, contextFingerprint, StringComparison.Ordinal) ? entry : null;
    }

    public void Dispose() => InvalidateAll();

    private sealed class Entry(string contextFingerprint, string observedHost, ApprovedHostSet scope, byte[] secret, DateTimeOffset observedAt, DateTimeOffset expiresAt, string format,
        byte[] tokenHash, int generation, string? identity)
    {
        public byte[] TokenHash { get; } = tokenHash;
        public int Generation { get; } = generation;
        public string? Identity { get; } = identity;
        private readonly byte[] _secret = secret;
        private volatile bool _wiped;
        public string ContextFingerprint { get; } = contextFingerprint;
        public string ObservedHost { get; } = observedHost;
        public ApprovedHostSet Scope { get; } = scope;
        public DateTimeOffset ObservedAt { get; } = observedAt;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public string Format { get; } = format;
        /// <summary>Only the credential sink calls this, immediately before writing an Authorization header on an approved request. The secret,
        /// or false when the entry is wiped — also when it was wiped while being read (a newer sign-in replaced it), so a half-zeroed value is
        /// never returned.</summary>
        public bool TryReveal(out string secret)
        {
            secret = "";
            if (_wiped) return false;
            var read = Encoding.UTF8.GetString(_secret);
            if (_wiped) return false;
            secret = read;
            return true;
        }
        public void Wipe() { _wiped = true; CryptographicOperations.ZeroMemory(_secret); }
        public override string ToString() => "TransientAuthenticatedApiContext";
    }
}
