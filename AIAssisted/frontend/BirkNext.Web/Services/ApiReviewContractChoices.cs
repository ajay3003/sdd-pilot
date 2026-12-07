using System.Text.Json;
using BirkNext.ApiReview;
using Microsoft.JSInterop;

namespace BirkNext.Web.Services;

/// <summary>The stored contract version (contract store, "key@vN") each API Quality Review service uses. Chosen only in Contract Testing
/// (?mode=review); API Quality Review shows it read-only and sends it as <see cref="ApiReviewTarget.ContractRef"/> with the review, exactly as
/// before. Nothing is chosen automatically.</summary>
/// <remarks>2026-12-07 (user: «the contract version is lost when the page reloads — can we fix this?»): the choices, and the services API Quality
/// Review last found (so Contract Testing can list them after a reload too), are kept in this browser's local storage and read back once
/// (<see cref="EnsureLoadedAsync"/>). Local Data Reset removes them. Without a browser (tests, prerendering) it is memory only, as before.</remarks>
public sealed class ApiReviewContractChoices(IJSRuntime? js = null)
{
    public const string StorageKey = "birknext.aqr.contract-choices.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Dictionary<string, string> _refs = new(StringComparer.Ordinal);
    private IReadOnlyList<ApiReviewTarget> _targets = [];
    private Task? _loading;

    /// <summary>The services API Quality Review last found for the active Target Environment (Contract Testing lists them to choose from).</summary>
    public IReadOnlyList<ApiReviewTarget> Targets => _targets;
    public IReadOnlyDictionary<string, string> References => _refs;

    public event Action? Changed;

    /// <summary>Reads the kept choices once per app start (later calls wait for the same read). A choice made before the read finishes wins.</summary>
    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        if (js is null) return;
        try
        {
            if (await js.InvokeAsync<string?>("localStorage.getItem", StorageKey) is not { Length: > 0 } text) return;
            if (JsonSerializer.Deserialize<Stored>(text, Json) is not { } stored) return;
            foreach (var (target, reference) in stored.References ?? [])
                if (!string.IsNullOrEmpty(target) && !string.IsNullOrEmpty(reference)) _refs.TryAdd(target, reference);
            if (_targets.Count == 0 && stored.Targets is { Count: > 0 } targets) _targets = targets;
            Changed?.Invoke();
        }
        catch (Exception e) when (e is JSException or JsonException or InvalidOperationException or NotSupportedException or TaskCanceledException) { }
    }

    private async Task SaveAsync()
    {
        if (js is null) return;
        try
        {
            if (_refs.Count == 0 && _targets.Count == 0) await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
            else await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(new Stored(new(_refs), [.. _targets.Select(t => t with { Operations = [] })]), Json)); // the service list only, not its observed calls
        }
        catch (Exception e) when (e is JSException or InvalidOperationException or NotSupportedException or TaskCanceledException) { }
    }

    public void PublishTargets(IEnumerable<ApiReviewTarget> targets) { _targets = [.. targets]; _ = SaveAsync(); }

    public string? For(string targetId) => _refs.GetValueOrDefault(targetId);

    /// <summary>Sets (or, with an empty reference, clears) the stored version a service uses, and keeps it in this browser.</summary>
    public void Choose(string targetId, string? reference)
    {
        if (string.IsNullOrEmpty(reference)) _refs.Remove(targetId); else _refs[targetId] = reference;
        _ = SaveAsync();
        Changed?.Invoke();
    }

    /// <summary>The targets with their chosen stored version applied (the review request API Quality Review sends).</summary>
    public List<ApiReviewTarget> Apply(IEnumerable<ApiReviewTarget> targets) =>
        [.. targets.Select(t => _refs.TryGetValue(t.TargetId, out var reference) ? t with { ContractRef = reference } : t)];

    public void ResetForLocalDataReset() { _refs = new(StringComparer.Ordinal); _targets = []; _ = SaveAsync(); Changed?.Invoke(); }

    private sealed record Stored(Dictionary<string, string>? References, List<ApiReviewTarget>? Targets);
}
