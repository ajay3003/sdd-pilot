using BirkNext.ApiReview;

namespace BirkNext.Web.Services;

/// <summary>The stored contract version (contract store, "key@vN") each API Quality Review service uses. Chosen only in Contract Testing
/// (?mode=review); API Quality Review shows it read-only and sends it as <see cref="ApiReviewTarget.ContractRef"/> with the review, exactly as
/// before. Memory only for this browser tab (like the earlier in-page choice): nothing is chosen automatically and nothing is persisted.</summary>
public sealed class ApiReviewContractChoices
{
    private Dictionary<string, string> _refs = new(StringComparer.Ordinal);
    private IReadOnlyList<ApiReviewTarget> _targets = [];

    /// <summary>The services API Quality Review last found for the active Target Environment (Contract Testing lists them to choose from).</summary>
    public IReadOnlyList<ApiReviewTarget> Targets => _targets;
    public IReadOnlyDictionary<string, string> References => _refs;

    public event Action? Changed;

    public void PublishTargets(IEnumerable<ApiReviewTarget> targets) => _targets = [.. targets];

    public string? For(string targetId) => _refs.GetValueOrDefault(targetId);

    /// <summary>Sets (or, with an empty reference, clears) the stored version a service uses.</summary>
    public void Choose(string targetId, string? reference)
    {
        if (string.IsNullOrEmpty(reference)) _refs.Remove(targetId); else _refs[targetId] = reference;
        Changed?.Invoke();
    }

    /// <summary>The targets with their chosen stored version applied (the review request API Quality Review sends).</summary>
    public List<ApiReviewTarget> Apply(IEnumerable<ApiReviewTarget> targets) =>
        [.. targets.Select(t => _refs.TryGetValue(t.TargetId, out var reference) ? t with { ContractRef = reference } : t)];

    public void ResetForLocalDataReset() { _refs = new(StringComparer.Ordinal); _targets = []; Changed?.Invoke(); }
}
