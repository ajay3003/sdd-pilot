using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.CriticalE2E;

namespace BirkNext.Api.Services.CriticalE2E.Automation;

/// <summary>Which scenarios and test cases of test plans are chosen for UI automation. Stored on the automation side only: a test plan is never changed.</summary>
public interface IAutomationLinkStore
{
    IReadOnlyList<AutomationLink> All();
    AutomationLink? Get(string linkId);
    /// <summary>Adds the link unless the same plan + target + environment is already linked (then the existing link is returned).</summary>
    AutomationLink Add(AutomationLink link);
    AutomationLink? Update(string linkId, Func<AutomationLink, AutomationLink> change);
    bool Remove(string linkId);
    /// <summary>Local data reset: links go with the flows they point to.</summary>
    void Clear();
}

/// <summary>File-backed like the Critical E2E store (<c>App_Data/critical-e2e/automation-links.json</c>).</summary>
public sealed class AutomationLinkStore : IAutomationLinkStore
{
    public const int MaxLinks = 5000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<AutomationLink> _links = [];

    public AutomationLinkStore(IHostEnvironment environment) : this(System.IO.Path.Combine(AppDataLocation.Root(environment), "critical-e2e")) { }

    public AutomationLinkStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = System.IO.Path.Combine(directory, "automation-links.json");
        if (File.Exists(_path))
            try { _links.AddRange(JsonSerializer.Deserialize<List<AutomationLink>>(File.ReadAllText(_path), Json) ?? []); }
            catch (JsonException) { /* a corrupt file is never trusted; it is replaced on the next write */ }
    }

    public IReadOnlyList<AutomationLink> All() { lock (_gate) return [.. _links]; }

    public AutomationLink? Get(string linkId) { lock (_gate) return _links.FirstOrDefault(l => l.Id == linkId); }

    public AutomationLink Add(AutomationLink link)
    {
        lock (_gate)
        {
            if (_links.FirstOrDefault(l => l.Key == link.Key) is { } existing) return existing;
            if (_links.Count >= MaxLinks) throw new InvalidOperationException("Too many automation links.");
            _links.Add(link);
            Write();
            return link;
        }
    }

    public AutomationLink? Update(string linkId, Func<AutomationLink, AutomationLink> change)
    {
        lock (_gate)
        {
            var index = _links.FindIndex(l => l.Id == linkId);
            if (index < 0) return null;
            var next = change(_links[index]) with { Id = linkId };
            _links[index] = next;
            Write();
            return next;
        }
    }

    public bool Remove(string linkId)
    {
        lock (_gate)
        {
            var removed = _links.RemoveAll(l => l.Id == linkId) > 0;
            if (removed) Write();
            return removed;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _links.Clear();
            Write();
        }
    }

    private void Write()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_links, Json));
        // Same brief retry as the suggestion store: antivirus can hold the just-written file for milliseconds.
        for (var attempt = 1; ; attempt++)
        {
            try { File.Move(temp, _path, overwrite: true); break; }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException && attempt < 5 && File.Exists(temp)) { Thread.Sleep(40 * attempt); }
        }
    }
}
