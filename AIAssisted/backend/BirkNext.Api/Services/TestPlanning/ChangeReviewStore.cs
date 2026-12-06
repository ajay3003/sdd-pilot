using System.Text.Json;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Change Review (2026-12-06): the document versions a reader accepted as reviewed, per project (App_Data <c>change-review/{project}.json</c>).
/// A document is identified by its logical key (role + project + stable path, the same identity the explorers' revision history uses) and a
/// version by its content fingerprint. Accepting changes nothing in the documents or the testplans.
/// </summary>
public sealed class ChangeReviewStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };
    private readonly object _gate = new();

    public static string DefaultDirectory(IHostEnvironment environment) =>
        System.IO.Path.Combine(ManualTestingDashboardSettingsStore.DefaultDirectory(environment), "change-review");

    private string FileOf(string projectKey)
    {
        var safe = new string(projectKey.Trim().ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray()).Trim('.');
        if (safe.Length == 0) throw new ArgumentException("A project is required.");
        return System.IO.Path.Combine(directory, safe + ".json");
    }

    public ChangeReviewBaselines Read(string projectKey)
    {
        lock (_gate)
        {
            try
            {
                var file = FileOf(projectKey);
                if (File.Exists(file) && JsonSerializer.Deserialize<ChangeReviewBaselines>(File.ReadAllText(file), Json) is { } stored) return stored with { ProjectKey = projectKey };
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            return new ChangeReviewBaselines(projectKey, []);
        }
    }

    /// <summary>Records <paramref name="fingerprint"/> as the reviewed version of <paramref name="key"/> (replacing the earlier one).</summary>
    public ChangeReviewBaselines Accept(string projectKey, string key, string fingerprint, string actor)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(fingerprint)) throw new ArgumentException("A document and its version are required.");
        lock (_gate)
        {
            var current = Read(projectKey);
            var documents = current.Documents.Where(d => !string.Equals(d.Key, key, StringComparison.Ordinal)).ToList();
            documents.Add(new ReviewedDocument(key, fingerprint, DateTimeOffset.UtcNow, actor));
            var next = current with { Documents = [.. documents.OrderBy(d => d.Key, StringComparer.Ordinal)] };
            Directory.CreateDirectory(directory);
            var file = FileOf(projectKey);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(next with { CanWrite = false }, Json));
            File.Move(temp, file, overwrite: true);
            return next;
        }
    }
}
