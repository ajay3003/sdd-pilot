using System.Text;
using BirkNext.CriticalE2E;

namespace BirkNext.Api.Services.CriticalE2E.Automation;

/// <summary>
/// A recording → draft UI Test Automation flows (2026-12-04). Read-only by construction: a step that changes data ends the draft before
/// it, and what follows starts a new draft at the next page. Each draft opens its first page, repeats the recorded clicks, choices and
/// fields (a filled field gets a <c>${data:…}</c> placeholder the tester maps to Test Data — the typed value was never recorded), checks
/// every page reached by its main heading, and ends with the last page as its final assertion. Drafts are disabled and Diagnostic until a
/// person reviews and enables them.
/// </summary>
public static class ObservedJourneyDrafts
{
    public sealed record Result(List<CriticalE2EFlowDefinition> Flows, int LeftOut, int WithoutSelector);

    public static Result Build(ObservedJourney journey, ObservedJourneyDraftRequest request)
    {
        var flows = new List<CriticalE2EFlowDefinition>();
        int leftOut = 0, withoutSelector = 0;
        var segment = new List<ObservedJourneyEvent>();

        void Flush(string? endedBy)
        {
            if (Flow(journey, request, segment, flows.Count + 1, endedBy, ref withoutSelector) is { } flow) flows.Add(flow);
            segment.Clear();
        }

        foreach (var step in journey.Events)
        {
            if (step.ChangesData)
            {
                leftOut++;
                Flush($"«{Name(step)}» on {step.Route}");
                continue;
            }
            segment.Add(step);
        }
        Flush(null);
        return new(flows, leftOut, withoutSelector);
    }

    private static CriticalE2EFlowDefinition? Flow(ObservedJourney journey, ObservedJourneyDraftRequest request, List<ObservedJourneyEvent> events, int number,
        string? endedBy, ref int withoutSelector)
    {
        if (events.Count == 0) return null;
        var steps = new List<CriticalE2EStepDefinition>();
        var variables = new List<string>();
        var start = events[0].Route;
        steps.Add(new() { StepId = "s1", Description = $"Open {start}", BrowserAction = CompanionActionKind.Navigate, Value = start });
        string? lastRoute = null;
        ObservedJourneyEvent? lastPage = null;
        var skipped = 0;
        foreach (var e in events)
        {
            var id = $"s{steps.Count + 1}";
            switch (e.Kind)
            {
                case ObservedJourneyEventKind.Page:
                    steps.Add(new() { StepId = id, Description = $"Page {e.Route} is shown", BrowserAction = CompanionActionKind.WaitForRoute, Value = e.Route, TimeoutMs = 15_000 });
                    if (Heading(e) is { } heading)
                        steps.Add(new() { StepId = $"s{steps.Count + 1}", Description = $"Heading «{e.Heading}» is visible", BrowserAction = CompanionActionKind.AssertVisible, Selector = heading });
                    lastPage = e;
                    lastRoute = e.Route;
                    break;
                case ObservedJourneyEventKind.Check:
                    if (e.Element?.Recommended is not { } checkSelector) { skipped++; continue; }
                    steps.Add(e.ExpectedText is { } expected
                        ? new() { StepId = id, Description = $"{CheckPrefix}«{Name(e)}» shows «{expected}»", BrowserAction = CompanionActionKind.AssertText, Selector = checkSelector, Expected = expected, Match = CompanionTextMatch.Contains, CapturedOnRoute = e.Route }
                        : new() { StepId = id, Description = $"{CheckPrefix}«{Name(e)}» is visible", BrowserAction = CompanionActionKind.AssertVisible, Selector = checkSelector, CapturedOnRoute = e.Route });
                    lastRoute = e.Route;
                    break;
                case ObservedJourneyEventKind.Click or ObservedJourneyEventKind.Select or ObservedJourneyEventKind.Fill:
                    if (e.Element?.Recommended is not { } selector) { skipped++; continue; }
                    steps.Add(e.Kind switch
                    {
                        ObservedJourneyEventKind.Click => new() { StepId = id, Description = $"Click «{Name(e)}»", BrowserAction = CompanionActionKind.Click, Selector = selector, CapturedOnRoute = e.Route },
                        ObservedJourneyEventKind.Select => new() { StepId = id, Description = $"Choose «{e.OptionText}» in «{Name(e)}»", BrowserAction = CompanionActionKind.Select, Selector = selector, Value = e.OptionText ?? "", CapturedOnRoute = e.Route },
                        _ => Fill(id, e, selector, variables),
                    });
                    lastRoute = e.Route;
                    break;
            }
        }
        withoutSelector += skipped;
        // A draft that only opens a page still says something (the page opens); one with nothing to check does not.
        if (lastRoute is null) return null;
        // The tester's own last check is the business assertion when only page loads and heading checks came after it.
        var lastCheck = steps.FindLastIndex(s => s.Description.StartsWith(CheckPrefix, StringComparison.Ordinal));
        if (lastCheck >= 0 && steps.Skip(lastCheck + 1).All(s => s.BrowserAction is CompanionActionKind.WaitForRoute or CompanionActionKind.AssertVisible))
        {
            steps[lastCheck] = steps[lastCheck] with { IsFinalAssertion = true };
            steps.RemoveRange(lastCheck + 1, steps.Count - lastCheck - 1);
            return Definition(journey, request, events, variables, endedBy, skipped, steps, lastPage, lastRoute, number);
        }
        var final = lastPage is not null && Heading(lastPage) is { } h
            ? new CriticalE2EStepDefinition { StepId = $"s{steps.Count + 1}", Description = $"Final check: «{lastPage.Heading}» is visible", BrowserAction = CompanionActionKind.AssertVisible, Selector = h, IsFinalAssertion = true }
            : new CriticalE2EStepDefinition { StepId = $"s{steps.Count + 1}", Description = $"Final check: the page is {lastRoute}", BrowserAction = CompanionActionKind.AssertRoute, Value = lastRoute, Expected = lastRoute, IsFinalAssertion = true };
        steps.Add(final);
        return Definition(journey, request, events, variables, endedBy, skipped, steps, lastPage, lastRoute, number);
    }

    private const string CheckPrefix = "Check: ";

    private static CriticalE2EFlowDefinition Definition(ObservedJourney journey, ObservedJourneyDraftRequest request, List<ObservedJourneyEvent> events, List<string> variables,
        string? endedBy, int skipped, List<CriticalE2EStepDefinition> steps, ObservedJourneyEvent? lastPage, string lastRoute, int number)
    {
        var title = lastPage?.Heading ?? lastPage?.Title ?? lastRoute;
        return new CriticalE2EFlowDefinition
        {
            Id = "",
            Name = Trim($"{journey.Name} – {number}: {title}", 200),
            Module = string.IsNullOrWhiteSpace(request.Module) ? "UI" : request.Module.Trim(),
            Description = Description(journey, events, variables, endedBy, skipped),
            Kind = CriticalE2EFlowKind.Diagnostic,
            Mode = CriticalE2EExecutionMode.CompanionBrowser,
            ProfileId = request.ProfileId.Trim(),
            EnvironmentId = request.EnvironmentId?.Trim() ?? "",
            Enabled = false,
            Source = CriticalE2EFlowSource.ObservedJourney,
            Tags = ["observed-journey", "read-only"],
            AutomationBoundary = "Read-only: opens pages, clicks, chooses and searches. Steps that save, send or delete are left out.",
            TestDataPolicy = variables.Count == 0 ? "" : "Fields use ${data:…}; map them to Test Data before running.",
            Steps = steps,
        };
    }

    private static CriticalE2EStepDefinition Fill(string id, ObservedJourneyEvent e, CompanionSelector selector, List<string> variables)
    {
        var variable = Variable(e.Element?.Label ?? e.Element?.AccessibleName ?? "felt", variables);
        variables.Add(variable);
        return new() { StepId = id, Description = $"Fill «{Name(e)}» (Test Data: {variable})", BrowserAction = CompanionActionKind.Fill, Selector = selector, Value = $"${{data:{variable}}}", CapturedOnRoute = e.Route };
    }

    private static CompanionSelector? Heading(ObservedJourneyEvent page) =>
        string.IsNullOrWhiteSpace(page.Heading) ? null : new CompanionSelector { Kind = CompanionSelectorKind.Role, Role = "heading", Name = page.Heading };

    private static string Name(ObservedJourneyEvent e) => e.Element?.AccessibleName ?? e.Element?.Label ?? e.Element?.TestId ?? e.Element?.TagName ?? e.Route;

    /// <summary>A placeholder name from the field's label: lower-case ASCII letters, digits and underscores, unique in the flow.</summary>
    private static string Variable(string label, List<string> taken)
    {
        var sb = new StringBuilder();
        foreach (var c in label.ToLowerInvariant().Replace("æ", "ae").Replace("ø", "o").Replace("å", "a"))
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        var name = string.Join('_', sb.ToString().Split('_', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) name = "felt";
        if (name.Length > 40) name = name[..40];
        var unique = name;
        for (var i = 2; taken.Contains(unique); i++) unique = $"{name}_{i}";
        return unique;
    }

    private static string Description(ObservedJourney journey, List<ObservedJourneyEvent> events, List<string> variables, string? endedBy, int skipped)
    {
        var lines = new List<string> { $"Draft from the recording «{journey.Name}» ({journey.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm}). Review the steps before you enable the test." };
        lines.Add($"Pages: {string.Join(" → ", events.Where(e => e.Kind == ObservedJourneyEventKind.Page).Select(e => e.Route).Distinct())}");
        if (variables.Count > 0) lines.Add($"Map Test Data for: {string.Join(", ", variables)}.");
        if (endedBy is not null) lines.Add($"The test stops before {endedBy}: that step changes data and is left out.");
        if (skipped > 0) lines.Add($"{skipped} step(s) had no unique selector and are not included; add them with Pick element if needed.");
        lines.Add("Order and selectors reflect the test data used while recording.");
        return string.Join("\n", lines);
    }

    private static string Trim(string text, int max) => text.Length > max ? text[..max] : text;
}
