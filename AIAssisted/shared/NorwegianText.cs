using System.Text.RegularExpressions;

namespace BirkNext.TestPlanning;

/// <summary>
/// Whether a text is already Norwegian (2026-12-03, shared by the backend and the browser): text that is Norwegian is never sent for translation
/// into Norwegian and never stored as a «machine translation» of itself. Word-based: more Norwegian than English function words, or Norwegian
/// letters and no English word (the rule the offline translator used, now one place for every translator and every view).
/// </summary>
public static partial class NorwegianText
{
    private static readonly HashSet<string> NorwegianWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "og", "ikke", "er", "som", "til", "av", "med", "på", "det", "en", "et", "ei", "at", "skal", "kan", "har", "blir", "når", "fra", "den", "de", "eller", "om", "ved",
        "gir", "samme", "ingen", "ny", "nytt", "sjekk", "send", "barnet", "skolen", "meldingen", "rapporten", "perioden", "hvis", "uten", "etter", "før", "også", "må",
    };

    private static readonly HashSet<string> EnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "is", "are", "of", "to", "with", "that", "this", "not", "be", "when", "from", "should", "must", "can", "has", "have", "will", "an", "in", "on",
        "it", "its", "as", "by", "for", "or", "if", "then", "each", "no", "same", "send", "check", "open", "select", "child", "report", "message",
    };

    [GeneratedRegex(@"<\s*x\s*(\d+)\s*>", RegexOptions.IgnoreCase)] private static partial Regex Marker();
    [GeneratedRegex(@"[\p{L}]+")] private static partial Regex Word();

    /// <summary>Whether a (possibly masked) text is already Norwegian: more Norwegian than English function words, or Norwegian letters and no English word.</summary>
    public static bool Looks(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var words = Word().Matches(Marker().Replace(text, " ")).Select(m => m.Value).ToList();
        if (words.Count == 0) return false;
        var nb = words.Count(w => NorwegianWords.Contains(w) && !EnglishWords.Contains(w));
        var en = words.Count(w => EnglishWords.Contains(w) && !NorwegianWords.Contains(w));
        var letters = words.Any(w => w.IndexOfAny(['æ', 'ø', 'å', 'Æ', 'Ø', 'Å']) >= 0);
        return en == 0 ? nb > 0 || letters : nb >= 2 && nb > en * 2;
    }

    /// <summary>Whether a translation target is Norwegian (Bokmål, Nynorsk or the macro language).</summary>
    public static bool IsNorwegianTarget(string? language) => language?.Trim().ToLowerInvariant() is "nb" or "nn" or "no" or "nob" or "nno" or "nor";
}

public static partial class ScenarioPlanning
{
    /// <summary>
    /// 2026-12-03: the case is written in Norwegian — its title, purpose, preconditions, steps and expected results read together are Norwegian.
    /// Such a case is its own Norwegian text: it is not translated into Norwegian, shows one Norwegian view, and exports its original as Norwegian.
    /// Computed from the text (never stored), so a case a tester rewrites in English is translated again.
    /// </summary>
    public static bool OriginalIsNorwegian(TestCaseDraft c) =>
        NorwegianText.Looks(string.Join("\n", new[] { c.EffectiveTitle, c.EffectivePurpose, c.EffectivePreconditions, c.EffectiveExpected }
            .Concat(c.EffectiveSteps).Concat(c.EffectiveStepExpected).Where(t => !string.IsNullOrWhiteSpace(t))));
}
