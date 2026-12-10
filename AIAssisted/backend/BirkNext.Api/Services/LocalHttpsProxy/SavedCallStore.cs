using System.Text.Json;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-10 (user: «use review real calls to manipulate the calls and save … select which calls to save»; «Request + response»; «delete and
/// delete all»): real calls kept on this PC in App_Data (never pushed), per environment, with request and response. The sign-in is never kept:
/// captured calls carry no token (it is masked when captured), and «Run again» always uses the current sign-in.
/// </summary>
public sealed class SavedCallStore
{
    /// <summary>Per environment; the oldest go first beyond this.</summary>
    public const int Keep = 1000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _file;
    private List<SavedCall>? _all;

    public SavedCallStore(string directory) => _file = System.IO.Path.Combine(directory, "saved-calls.json");
    public SavedCallStore(IHostEnvironment environment) : this(System.IO.Path.Combine(AppDataLocation.Root(environment), "api-quality")) { }

    public IReadOnlyList<SavedCall> For(string profileId)
    {
        lock (_gate) return [.. Load().Where(c => c.ProfileId == profileId).OrderByDescending(c => c.SavedAt)];
    }

    /// <summary>Saves calls; one already saved (same call id, same environment) is not saved twice.</summary>
    public IReadOnlyList<SavedCall> Add(string profileId, IEnumerable<ObservedCall> calls, IReadOnlyList<string>? tags = null)
    {
        lock (_gate)
        {
            var all = Load();
            var added = new List<SavedCall>();
            foreach (var call in calls)
            {
                if (all.Any(c => c.ProfileId == profileId && c.Call.Id == call.Id)) continue;
                var saved = new SavedCall
                {
                    Id = Guid.NewGuid().ToString("N"), ProfileId = profileId, Name = DefaultName(call), Tags = [.. tags ?? []],
                    SavedAt = DateTimeOffset.UtcNow, Edited = call.Resent, Call = call,
                    Group = RealCallGrouping.For(call).Group, SubGroup = RealCallGrouping.For(call).SubGroup,
                };
                all.Insert(0, saved);
                added.Add(saved);
            }
            var mine = all.Where(c => c.ProfileId == profileId).OrderByDescending(c => c.SavedAt).Skip(Keep).ToHashSet();
            all.RemoveAll(mine.Contains);
            Save(all);
            return added;
        }
    }

    public SavedCall? Update(string profileId, string id, SavedCallUpdate update) => Change(profileId, id, c => c with
    {
        Name = string.IsNullOrWhiteSpace(update.Name) ? c.Name : update.Name.Trim(),
        Tags = [.. update.Tags.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
        Note = string.IsNullOrWhiteSpace(update.Note) ? null : update.Note.Trim(),
        SubGroup = string.IsNullOrWhiteSpace(update.SubGroup) ? c.SubGroup : update.SubGroup.Trim(),
    });

    public SavedCall? SetLastRun(string profileId, string id, ObservedCall run) => Change(profileId, id, c => c with { LastRun = run });

    public bool Delete(string profileId, string id)
    {
        lock (_gate)
        {
            var all = Load();
            var removed = all.RemoveAll(c => c.ProfileId == profileId && c.Id == id) > 0;
            if (removed) Save(all);
            return removed;
        }
    }

    /// <summary>«Delete all»: every saved call of the environment (other environments keep theirs).</summary>
    public int DeleteAll(string profileId)
    {
        lock (_gate)
        {
            var all = Load();
            var removed = all.RemoveAll(c => c.ProfileId == profileId);
            if (removed > 0) Save(all);
            return removed;
        }
    }

    public SavedCall? Find(string profileId, string id)
    {
        lock (_gate) return Load().FirstOrDefault(c => c.ProfileId == profileId && c.Id == id);
    }

    /// <summary>«getBarn» for GraphQL, «GET /api/skole/v1/…» for REST.</summary>
    public static string DefaultName(ObservedCall call) =>
        call.GraphQlOperationName is { Length: > 0 } op ? op : $"{call.Method} {call.Path}";

    private SavedCall? Change(string profileId, string id, Func<SavedCall, SavedCall> change)
    {
        lock (_gate)
        {
            var all = Load();
            var i = all.FindIndex(c => c.ProfileId == profileId && c.Id == id);
            if (i < 0) return null;
            all[i] = change(all[i]);
            Save(all);
            return all[i];
        }
    }

    private List<SavedCall> Load()
    {
        if (_all is not null) return _all;
        try { _all = File.Exists(_file) ? JsonSerializer.Deserialize<List<SavedCall>>(File.ReadAllText(_file), Json) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _all = []; }
        return _all;
    }

    private void Save(List<SavedCall> all)
    {
        try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_file)!); File.WriteAllText(_file, JsonSerializer.Serialize(all, Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
