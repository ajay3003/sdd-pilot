using System.Text.Json;
using Path = System.IO.Path;
using System.Text.RegularExpressions;
using BirkNext.CriticalE2E;

namespace BirkNext.Api.Services.CriticalE2E.Automation;

/// <summary>
/// Journey recording (2026-12-04): one active recording per Target Environment, fed by the Browser Companion while the tester clicks through
/// the application, saved to <c>App_Data/critical-e2e/observed-journeys/{id}.json</c> when stopped. Steps arrive only while a recording is
/// active; at any other time they are dropped on arrival. Nothing here holds a typed value: the companion never sends one.
/// </summary>
public sealed partial class ObservedJourneyRecorder
{
    public const int MaxEvents = 500;
    public const int MaxSaved = 50;
    private const int Short = 80;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly object _gate = new();
    private readonly Dictionary<string, ObservedJourney> _active = new(StringComparer.Ordinal);
    private readonly string _directory;
    private readonly TimeProvider _time;

    public ObservedJourneyRecorder(IHostEnvironment environment, TimeProvider time)
        : this(Path.Combine(AppDataLocation.Root(environment), "critical-e2e", "observed-journeys"), time) { }

    public ObservedJourneyRecorder(string directory, TimeProvider time)
    {
        _directory = directory;
        _time = time;
    }

    public bool IsRecording(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return false;
        lock (_gate) return _active.ContainsKey(profileId);
    }

    public ObservedJourneySummary Start(ObservedJourneyStartRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ProfileId)) throw new ArgumentException("Select a Target Environment first.");
        lock (_gate)
        {
            if (_active.ContainsKey(request.ProfileId)) throw new InvalidOperationException("A recording is already running in this environment. Stop it first.");
            var now = _time.GetUtcNow();
            var name = Clean(request.Name, 120) ?? $"Recording {now.ToLocalTime():yyyy-MM-dd HH:mm}";
            var journey = new ObservedJourney { Id = $"oj-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..28], ProfileId = request.ProfileId.Trim(), Name = name, StartedAt = now };
            _active[journey.ProfileId] = journey;
            return Summary(journey);
        }
    }

    /// <summary>Stops the environment's recording and saves it. Null when nothing was recording.</summary>
    public ObservedJourneySummary? Stop(string profileId)
    {
        ObservedJourney journey;
        lock (_gate)
        {
            if (!_active.Remove(profileId, out var active)) return null;
            journey = active with { StoppedAt = _time.GetUtcNow() };
        }
        Save(journey);
        Prune();
        return Summary(journey);
    }

    /// <summary>The active recording of the environment, or null.</summary>
    public ObservedJourney? Current(string profileId)
    {
        lock (_gate) return _active.TryGetValue(profileId, out var j) ? j with { Events = [.. j.Events] } : null;
    }

    /// <summary>
    /// One step from the companion. Kept only while the environment is recording, from an origin the session approved; trimmed to safe
    /// lengths; a page reached twice in a row is one step. Returns whether it was kept.
    /// </summary>
    public bool Accept(string profileId, IReadOnlyCollection<string> approvedOrigins, ObservedJourneyEvent step)
    {
        if (!approvedOrigins.Contains(step.PageOrigin, StringComparer.OrdinalIgnoreCase)) return false;
        lock (_gate)
        {
            if (!_active.TryGetValue(profileId, out var journey)) return false;
            var route = Route(step.Route);
            var clean = step with
            {
                Seq = journey.Events.Count + journey.Dropped + 1, At = _time.GetUtcNow(), Route = route,
                Title = Clean(step.Title, Short), Heading = Clean(step.Heading, Short), OptionText = Clean(step.OptionText, Short),
                Element = step.Kind == ObservedJourneyEventKind.Page ? null : step.Element, ExpectedText = null,
            };
            if (clean.Kind != ObservedJourneyEventKind.Page && clean.Element is null) return false;
            if (clean.Kind == ObservedJourneyEventKind.Check) return false; // checks come from the tester in BirkNext, never from the page
            clean = clean with { ChangesData = ChangesData(clean) };
            if (clean.Kind == ObservedJourneyEventKind.Page && journey.Events.LastOrDefault() is { Kind: ObservedJourneyEventKind.Page } last && last.Route == route)
            {
                journey.Events[^1] = last with { Title = clean.Title ?? last.Title, Heading = clean.Heading ?? last.Heading };
                return true;
            }
            if (journey.Events.Count >= MaxEvents) { _active[profileId] = journey with { Dropped = journey.Dropped + 1 }; return false; }
            journey.Events.Add(clean);
            return true;
        }
    }

    /// <summary>
    /// A check the tester added while recording (2026-12-04): the element they picked must be visible, or contain its text. Appended to the
    /// environment's active recording; refused when nothing is recording or the element has no usable selector.
    /// </summary>
    public ObservedJourneyEvent AddCheck(ObservedJourneyCheckRequest request)
    {
        if (request.Element is not { Recommended: not null } element) throw new ArgumentException("That element has no unique selector. Pick another element (a heading, label or button works best).");
        var text = request.CheckText ? Clean(element.AccessibleName, Short) : null;
        if (request.CheckText && text is null) throw new ArgumentException("That element has no text to check. Choose «Check it is visible» instead.");
        lock (_gate)
        {
            if (!_active.TryGetValue(request.ProfileId ?? "", out var journey)) throw new InvalidOperationException("Start a recording before adding a check.");
            if (journey.Events.Count >= MaxEvents) throw new InvalidOperationException("The recording is full. Stop it and start a new one.");
            var step = new ObservedJourneyEvent
            {
                Seq = journey.Events.Count + journey.Dropped + 1, At = _time.GetUtcNow(), Kind = ObservedJourneyEventKind.Check,
                PageOrigin = element.PageOrigin, Route = Route(element.PageRoute), Element = element, ExpectedText = text,
            };
            journey.Events.Add(step);
            return step;
        }
    }

    public IReadOnlyList<ObservedJourneySummary> List()
    {
        var saved = Directory.Exists(_directory)
            ? Directory.EnumerateFiles(_directory, "oj-*.json").Select(Read).OfType<ObservedJourney>().ToList()
            : [];
        lock (_gate) saved.AddRange(_active.Values);
        return [.. saved.OrderByDescending(j => j.StartedAt).Select(Summary)];
    }

    public ObservedJourney? Get(string id)
    {
        lock (_gate) { if (_active.Values.FirstOrDefault(j => j.Id == id) is { } active) return active with { Events = [.. active.Events] }; }
        return SafeId(id) ? Read(Path.Combine(_directory, id + ".json")) : null;
    }

    public bool Delete(string id)
    {
        if (!SafeId(id)) return false;
        var path = Path.Combine(_directory, id + ".json");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    /// <summary>Creates the recording's draft flows (disabled, «Observed journey») and remembers their ids on the recording.</summary>
    public ObservedJourneyDraftResult CreateDrafts(string id, ObservedJourneyDraftRequest request, ICriticalE2EService critical)
    {
        var journey = Get(id) ?? throw new ArgumentException("The recording does not exist.");
        if (journey.StoppedAt is null) throw new InvalidOperationException("Stop the recording before creating draft tests.");
        if (string.IsNullOrWhiteSpace(request.ProfileId)) throw new ArgumentException("Select a Target Environment first.");
        var drafts = ObservedJourneyDrafts.Build(journey, request);
        if (drafts.Flows.Count == 0) throw new InvalidOperationException("The recording has no steps that can become a test (none, or only steps that change data).");
        var saved = drafts.Flows.Select(critical.SaveFlow).ToList();
        Save(journey with { DraftFlowIds = [.. journey.DraftFlowIds, .. saved.Select(f => f.Id)] });
        return new([.. saved.Select(f => f.Id)], [.. saved.Select(f => f.Name)], drafts.LeftOut, drafts.WithoutSelector);
    }

    /// <summary>
    /// Whether a step changes data: a submit button, or a control whose name says save, send, delete, approve … (Norwegian and English).
    /// Navigation, tabs, search and filters are not changes. Erring towards «changes» only leaves a step out of a draft.
    /// </summary>
    public static bool ChangesData(ObservedJourneyEvent step)
    {
        if (step.Kind != ObservedJourneyEventKind.Click || step.Element is not { } e) return false;
        if (e.Role is "tab" or "link" || e.TagName == "a") return false;
        var name = $"{e.AccessibleName} {e.TestId}";
        if (Searchy().IsMatch(name)) return false;
        if (e.InputType == "submit") return true;
        return Changing().IsMatch(name);
    }

    [GeneratedRegex(@"\b(lagre|send|sende|slett|slette|fjern|godkjenn|avvis|bekreft|opprett|registrer|oppdater|endre|arkiver|avslutt\s+sak|fatt|signer|publiser|importer|last\s+opp|save|submit|delete|remove|approve|reject|confirm|create|update|archive|upload|publish)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Changing();

    [GeneratedRegex(@"\b(søk|sok|filtrer|filter|search|vis|åpne|tilbake|neste side|forrige)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Searchy();

    private static ObservedJourneySummary Summary(ObservedJourney j) => new()
    {
        Id = j.Id, ProfileId = j.ProfileId, Name = j.Name, StartedAt = j.StartedAt, StoppedAt = j.StoppedAt,
        Pages = j.Events.Count(e => e.Kind == ObservedJourneyEventKind.Page), Steps = j.Events.Count(e => e.Kind != ObservedJourneyEventKind.Page),
        ChangesData = j.Events.Count(e => e.ChangesData), Dropped = j.Dropped, Drafts = j.DraftFlowIds.Count,
    };

    private void Save(ObservedJourney journey)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, journey.Id + ".json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(journey, Json));
        File.Move(temp, path, overwrite: true);
    }

    private void Prune()
    {
        if (!Directory.Exists(_directory)) return;
        foreach (var old in new DirectoryInfo(_directory).GetFiles("oj-*.json").OrderByDescending(f => f.Name).Skip(MaxSaved))
            try { old.Delete(); } catch (IOException) { /* next stop prunes it */ }
    }

    private static ObservedJourney? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<ObservedJourney>(File.ReadAllText(path), Json) : null; }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    private static bool SafeId(string? id) => !string.IsNullOrWhiteSpace(id) && SafeIdPattern().IsMatch(id);

    [GeneratedRegex(@"^oj-[0-9]{14}-[0-9a-f]{1,32}$")]
    private static partial Regex SafeIdPattern();

    private static string Route(string? route)
    {
        var path = (route ?? "/").Split('?', '#')[0].Trim();
        if (!path.StartsWith('/') || path.StartsWith("//")) path = "/" + path.TrimStart('/');
        return path.Length > 300 ? path[..300] : path;
    }

    private static string? Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var collapsed = Regex.Replace(text, @"\s+", " ").Trim();
        return collapsed.Length > max ? collapsed[..max] : collapsed;
    }
}
