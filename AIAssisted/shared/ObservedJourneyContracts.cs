using System.Text.Json.Serialization;

namespace BirkNext.CriticalE2E;

/// <summary>
/// Journey recording (2026-12-04): while BirkNext records, the Browser Companion reports what the tester does on approved pages as typed
/// steps. A typed value is never recorded (a filled field is "filled" only), a password field not at all. A recording becomes draft UI Test
/// Automation flows; a step that would change data (save, send, delete …) is left out, so the drafts are read-only.
/// </summary>
/// <remarks>Check (2026-12-04): a check the tester added while recording, by picking an element; it becomes an assertion.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObservedJourneyEventKind { Page, Click, Select, Fill, Check }

/// <summary>One recorded step. <see cref="Element"/> is the element picker's description (identity and ranked selectors, never HTML).</summary>
public sealed record ObservedJourneyEvent
{
    public int Seq { get; init; }
    public DateTimeOffset At { get; init; }
    public ObservedJourneyEventKind Kind { get; init; }
    /// <summary>Set by the extension's worker from the browser's own sender URL, never by the page.</summary>
    public string PageOrigin { get; init; } = "";
    /// <summary>The page's path (no query or fragment).</summary>
    public string Route { get; init; } = "/";
    /// <summary>Page: the document title.</summary>
    public string? Title { get; init; }
    /// <summary>Page: the main heading (first h1).</summary>
    public string? Heading { get; init; }
    /// <summary>Click / Select / Fill: the element.</summary>
    public CompanionElementDescriptor? Element { get; init; }
    /// <summary>Select: the chosen option's list label.</summary>
    public string? OptionText { get; init; }
    /// <summary>Check: the text the element must contain; null = the element must be visible.</summary>
    public string? ExpectedText { get; init; }
    /// <summary>Set by BirkNext: the step looks like it changes data (save, send, delete …) and is left out of the drafts.</summary>
    public bool ChangesData { get; init; }
}

/// <summary>Extension → BirkNext: one step, with the same session proof as evidence.</summary>
public sealed record ObservedJourneyEventEnvelope
{
    public string SessionId { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public ObservedJourneyEvent Event { get; init; } = new();
}

/// <summary>A recording: the steps of one session of clicking through the application, kept until deleted.</summary>
public sealed record ObservedJourney
{
    public string Id { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public string Name { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? StoppedAt { get; init; }
    public List<ObservedJourneyEvent> Events { get; init; } = [];
    /// <summary>Steps not kept because the recording reached its limit.</summary>
    public int Dropped { get; init; }
    /// <summary>Flows created from this recording (ids).</summary>
    public List<string> DraftFlowIds { get; init; } = [];
}

public sealed record ObservedJourneySummary
{
    public string Id { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public string Name { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? StoppedAt { get; init; }
    public bool Recording => StoppedAt is null;
    public int Pages { get; init; }
    public int Steps { get; init; }
    public int ChangesData { get; init; }
    public int Dropped { get; init; }
    public int Drafts { get; init; }
}

public sealed record ObservedJourneyStartRequest(string ProfileId, string? Name);
public sealed record ObservedJourneyStopRequest(string ProfileId);
/// <summary>A check added while recording: the picked element, and whether its text (its accessible name) is checked or only that it is visible.</summary>
public sealed record ObservedJourneyCheckRequest(string ProfileId, CompanionElementDescriptor Element, bool CheckText);
public sealed record ObservedJourneyDraftRequest(string ProfileId, string EnvironmentId, string? Module);
public sealed record ObservedJourneyDraftResult(List<string> FlowIds, List<string> FlowNames, int LeftOut, int WithoutSelector);
