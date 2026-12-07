using System.Text.RegularExpressions;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-07 (user, open item: «Kilden sier: at brukeren er innlogget» under Testdata): what the source calls test data is sometimes a state the tester
/// must be in («the user is logged in»). A state is shown under «Forutsetninger» (and not at all when the preconditions already say it); only real data
/// (a child, a period, a reporter) stays under «Testdata».
/// </summary>
public static partial class PlanPreparePresentation
{
    /// <summary>Where the source's «test data» line belongs: <c>TestData</c> or <c>Precondition</c> (both null when there is nothing to show).</summary>
    public static (string? TestData, string? Precondition) SourceTestData(string? required, string? preconditions)
    {
        if (string.IsNullOrWhiteSpace(required)) return (null, null);
        var text = required.Trim();
        if (!StatePattern().IsMatch(text)) return (text, null);
        var said = (preconditions ?? "").Contains(text.TrimStart().StartsWith("at ", StringComparison.OrdinalIgnoreCase) ? text[3..] : text, StringComparison.OrdinalIgnoreCase)
            || StatePattern().Match(text) is { } m && (preconditions ?? "").Contains(m.Value, StringComparison.OrdinalIgnoreCase);
        return (null, said ? null : text);
    }

    [GeneratedRegex(@"\b(innlogget|logget\s+inn|pålogget|autentisert|logged\s+in|signed\s+in|authenticated|har\s+tilgang|has\s+access)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StatePattern();
}
