using System.Text.Json;
using Microsoft.JSInterop;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13 (user approved: «include the components the project references by default; the user can still remove them with ×»): Dependency
/// Review's related-source choice per project (keyed by the primary source's repository key). The first time a review scope is set up for a
/// project, the page pre-includes every imported component the project references and the infrastructure linked to the same application, and
/// saves that as the choice. From then on the saved choice is what is included: a removal is remembered and never re-added automatically, and
/// a component imported after the choice is not added by itself (it shows as a readiness limit with its Add fix).
/// </summary>
/// <remarks>The backend stores a review scope only with a run, so the choice made before a run is kept here, in this browser's local storage
/// (read once, <see cref="EnsureLoadedAsync"/>). Local Data Reset removes it. Without a browser (tests, prerendering) it is memory only.</remarks>
public sealed class DependencyReviewScopeChoices(IJSRuntime? js = null)
{
    public const string StorageKey = "birknext.dr.scope-choices.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>One project's choice: the related repositories included, those the user removed, and those included by default (not by a click).</summary>
    public sealed record Choice(IReadOnlyList<string> Included, IReadOnlyList<string> Removed, IReadOnlyList<string> AddedByDefault)
    {
        public bool WasRemoved(string repositoryKey) => Removed.Contains(repositoryKey, StringComparer.Ordinal);
        public bool IsDefault(string repositoryKey) => AddedByDefault.Contains(repositoryKey, StringComparer.Ordinal);
    }

    private Dictionary<string, Choice> _choices = new(StringComparer.Ordinal);
    private Task? _loading;

    /// <summary>Reads the kept choices once per app start (later calls wait for the same read). A choice made before the read finishes wins.</summary>
    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    /// <summary>The saved choice of a project, or null when its review scope was never set up.</summary>
    public Choice? For(string projectKey) => _choices.GetValueOrDefault(projectKey);

    public void Save(string projectKey, Choice choice)
    {
        _choices[projectKey] = new Choice(Distinct(choice.Included), Distinct(choice.Removed.Except(choice.Included, StringComparer.Ordinal)),
            Distinct(choice.AddedByDefault.Intersect(choice.Included, StringComparer.Ordinal)));
        _ = SaveAsync();
    }

    /// <summary>
    /// The choice after an explicit change: <paramref name="included"/> is what the review now includes. A repository that was included and is
    /// not any more is remembered as removed; one included again is no longer removed; «included by default» is kept only while it stays included.
    /// </summary>
    public Choice Record(string projectKey, IEnumerable<string> included)
    {
        var now = included.ToList();
        var prior = For(projectKey) ?? new Choice([], [], []);
        var removed = prior.Removed.Concat(prior.Included.Except(now, StringComparer.Ordinal)).Except(now, StringComparer.Ordinal);
        Save(projectKey, new Choice(now, [.. removed], [.. prior.AddedByDefault]));
        return For(projectKey)!;
    }

    public void ResetForLocalDataReset() { _choices = new(StringComparer.Ordinal); _ = SaveAsync(); }

    private static List<string> Distinct(IEnumerable<string> keys) => [.. keys.Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private async Task LoadAsync()
    {
        if (js is null) return;
        try
        {
            if (await js.InvokeAsync<string?>("localStorage.getItem", StorageKey) is not { Length: > 0 } text) return;
            if (JsonSerializer.Deserialize<Dictionary<string, Stored>>(text, Json) is not { } stored) return;
            foreach (var (project, choice) in stored)
                if (!string.IsNullOrEmpty(project) && choice is not null)
                    _choices.TryAdd(project, new Choice(Distinct(choice.Included ?? []), Distinct(choice.Removed ?? []), Distinct(choice.AddedByDefault ?? [])));
        }
        catch (Exception e) when (e is JSException or JsonException or InvalidOperationException or NotSupportedException or TaskCanceledException) { }
    }

    private async Task SaveAsync()
    {
        if (js is null) return;
        try
        {
            if (_choices.Count == 0) await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
            else await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(
                _choices.ToDictionary(c => c.Key, c => new Stored([.. c.Value.Included], [.. c.Value.Removed], [.. c.Value.AddedByDefault])), Json));
        }
        catch (Exception e) when (e is JSException or InvalidOperationException or NotSupportedException or TaskCanceledException) { }
    }

    private sealed record Stored(List<string>? Included, List<string>? Removed, List<string>? AddedByDefault);
}
