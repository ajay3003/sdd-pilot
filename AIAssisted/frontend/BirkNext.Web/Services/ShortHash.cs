namespace BirkNext.Web.Services;

/// <summary>2026-12-06 (System Settings audit): the first characters of a hash for display — never throws on a short or empty value
/// (slicing «[..8]» did).</summary>
public static class ShortHash
{
    public static string Of(string? hash, int length = 8) =>
        string.IsNullOrEmpty(hash) ? "—" : hash.Length <= length ? hash : hash[..length];
}
