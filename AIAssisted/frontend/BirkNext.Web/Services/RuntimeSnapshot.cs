namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13 (flicker audit): a value snapshot of a polled runtime status, to raise Changed only when the status really changed. Status records
/// hold lists (new instances on every poll), so record equality is never true; their JSON is.
/// </summary>
internal static class RuntimeSnapshot
{
    public static string Of<T>(T? value)
    {
        if (value is null) return "";
        try { return System.Text.Json.JsonSerializer.Serialize(value, value.GetType()); }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return Guid.NewGuid().ToString("N"); // not serializable: treat as changed (the old behaviour)
        }
    }
}
