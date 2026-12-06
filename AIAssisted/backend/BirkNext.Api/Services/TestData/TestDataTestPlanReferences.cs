using BirkNext.TestData;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestData;

/// <summary>
/// 2026-12-06 (Test Data → Details → «Used by»): which testplan cases name a Test Data alias. Read-only and deterministic: a case uses an alias when
/// the exact alias occurs in its own text (title, purpose, preconditions, steps, expected results, test data, roles, dependencies, comments …), in
/// its technical template values, or as a linked Test Data asset. The alias must stand on word boundaries: the characters before and after it are
/// not letters, digits, «-» or «_», so «order-a» is not found in «order-a-copy» or «xorder-a». No similarity, prefix or substring guess.
/// </summary>
public static class TestDataTestPlanReferences
{
    /// <summary>At most this many usages are returned (the rest is reported as truncated).</summary>
    public const int MaxUsages = 500;

    /// <summary>Text longer than this (per field) is read up to this length only.</summary>
    private const int MaxFieldLength = 200_000;

    /// <summary>The usages of <paramref name="aliases"/> in the active ordinary plans of <paramref name="projectKey"/> (other projects' plans and
    /// developer-test reviews are skipped). Protected and seeded plans are included like every other plan.</summary>
    public static TestDataTestPlanUsages Find(string projectKey, IEnumerable<TestPlanDraft> plans, IEnumerable<string> aliases, int max = MaxUsages)
    {
        var names = aliases.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Distinct(StringComparer.Ordinal).ToList();
        var own = plans.Where(p => p.Purpose is null && string.Equals(p.ProjectKey, projectKey, StringComparison.Ordinal))
            .OrderBy(p => p.PlanName, StringComparer.CurrentCulture).ThenBy(p => p.Id).ToList();
        var usages = new List<TestDataTestPlanUsage>();
        var truncated = false;
        foreach (var plan in own)
        {
            foreach (var c in plan.Cases)
            {
                var fields = Fields(c).ToList();
                foreach (var alias in names)
                {
                    var found = fields.Where(f => f.Texts.Any(t => Mentions(t, alias))).Select(f => f.Name).ToList();
                    if (c.TestData.Any(link => string.Equals(link.Alias, alias, StringComparison.Ordinal))) found.Add("Linked Test Data");
                    if (found.Count == 0) continue;
                    if (usages.Count >= max) { truncated = true; break; }
                    usages.Add(new TestDataTestPlanUsage(alias, plan.Id, plan.PlanName, plan.Kind, c.Source.ScenarioId, CaseTitle(c), found)
                    {
                        FromBirkNext = plan.PermanentKey is not null || plan.SeedKey is not null,
                    });
                }
                if (truncated) break;
            }
            if (truncated) break;
        }
        return new TestDataTestPlanUsages(projectKey, own.Count, usages, truncated);
    }

    /// <summary>True when <paramref name="alias"/> occurs in <paramref name="text"/> with no letter, digit, «-» or «_» directly before or after it.</summary>
    public static bool Mentions(string? text, string alias)
    {
        if (string.IsNullOrEmpty(text) || alias.Length == 0) return false;
        var span = text.Length > MaxFieldLength ? text.AsSpan(0, MaxFieldLength) : text.AsSpan();
        var start = 0;
        while (start <= span.Length - alias.Length)
        {
            var i = span[start..].IndexOf(alias.AsSpan(), StringComparison.Ordinal);
            if (i < 0) return false;
            i += start;
            var end = i + alias.Length;
            if ((i == 0 || !IsAliasChar(span[i - 1])) && (end == span.Length || !IsAliasChar(span[end]))) return true;
            start = i + 1;
        }
        return false;
    }

    private static bool IsAliasChar(char c) => char.IsLetterOrDigit(c) || c is '-' or '_';

    /// <summary>The case as testers see it: the stored title, with its stable id («API-01») first when the title does not start with it.</summary>
    private static string CaseTitle(TestCaseDraft c)
    {
        var title = c.EffectiveTitle.Trim();
        var stable = c.Edits.TemplateValues?.GetValueOrDefault("Fast test-ID");
        return stable is { Length: > 0 } id && !title.StartsWith(id, StringComparison.Ordinal) ? $"{id} {title}".Trim() : title;
    }

    private sealed record Field(string Name, IReadOnlyList<string?> Texts);

    private static IEnumerable<Field> Fields(TestCaseDraft c)
    {
        yield return new("Title", [c.EffectiveTitle]);
        yield return new("Purpose", [c.EffectivePurpose]);
        yield return new("Preconditions", [c.EffectivePreconditions, c.EffectiveEnvironment]);
        yield return new("Steps", [.. c.EffectiveSteps]);
        yield return new("Expected results", [.. c.EffectiveStepExpected, c.EffectiveExpected, c.EffectiveObservation]);
        yield return new("Test data", [c.Edits.TestDataDescription, c.Generated.RequiredTestData]);
        yield return new("Roles and dependencies", [c.Edits.Roles, c.Edits.Dependencies, c.Edits.BlockedBy]);
        yield return new("Comments", [c.Edits.Comments]);
        yield return new("Technical fields", [.. (c.Edits.TemplateValues ?? []).Where(kv => kv.Key != "Fast test-ID").Select(kv => (string?)kv.Value),
            .. c.Generated.Template.Select(t => t.Value)]);
    }
}
