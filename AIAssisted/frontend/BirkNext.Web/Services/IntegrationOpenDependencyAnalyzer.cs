using System.Text.RegularExpressions;
using BirkNext.Reviews;

namespace BirkNext.Web.Services;

/// <summary>Finds unresolved external commitments in the selected authored specification, plan and task checklist.</summary>
public static partial class IntegrationOpenDependencyAnalyzer
{
    public sealed record Document(string Role, string Path, string Content);

    public static IReadOnlyList<ReviewFinding> Analyze(IEnumerable<Document> documents, string? integrationId = null)
    {
        var findings = new List<ReviewFinding>();
        foreach (var document in documents.Where(d => !string.IsNullOrWhiteSpace(d.Content)))
        {
            var lines = document.Content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index].Trim();
                if (line.Length == 0 || IsResolved(line) || !IsOpenExternalDependency(line)) continue;
                var itemIds = ItemId().Matches(line).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var id = itemIds.FirstOrDefault() ?? $"line-{index + 1}";
                var evidenceLabel = itemIds.Length == 0 ? id : string.Join(" / ", itemIds);
                var title = line.Contains("MU", StringComparison.OrdinalIgnoreCase) || line.Contains("Meldingsutveksler", StringComparison.OrdinalIgnoreCase)
                    ? "External routing awaits confirmation" : "External dependency awaits confirmation";
                findings.Add(new ReviewFinding($"I-OPENDEP:{document.Path}:{index + 1}:{id}", title, ReviewSeverity.Low, "External dependencies")
                {
                    Fix = "Confirm the dependency with its owner",
                    Tip = "An external team or dependency is still awaiting confirmation.",
                    Nodes = integrationId is { Length: > 0 } key ? [$"integration:{key}"] : [],
                    Evidence = [new($"{evidenceLabel} · {document.Role}", document.Path, index + 1)],
                });
            }
        }
        return findings;
    }

    private static bool IsOpenExternalDependency(string line)
    {
        var open = line.Contains("unconfirmed", StringComparison.OrdinalIgnoreCase)
            || line.Contains("awaiting confirmation", StringComparison.OrdinalIgnoreCase)
            || line.Contains("awaiting a decision", StringComparison.OrdinalIgnoreCase)
            || line.Contains("avventer", StringComparison.OrdinalIgnoreCase)
            || line.Contains("ikke bekreftet", StringComparison.OrdinalIgnoreCase)
            || line.Contains("MU must", StringComparison.OrdinalIgnoreCase)
            || line.Contains("must confirm", StringComparison.OrdinalIgnoreCase)
            || line.Contains("confirmation from", StringComparison.OrdinalIgnoreCase)
            || line.Contains("awaiting MU", StringComparison.OrdinalIgnoreCase);
        var namesExternalOwner = Regex.IsMatch(line, @"\b(MU|Meldingsutveksler|another team|external team|external dependency|routing|ruting)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return namesExternalOwner && (open || Regex.IsMatch(line, @"\b(must|will|needs?|await|bekref|avklar)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    private static bool IsResolved(string line)
    {
        if (Regex.IsMatch(line, @"\b(unconfirmed|not confirmed|ikke bekreftet|awaiting confirmation)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
        return Regex.IsMatch(line, @"\b(resolved|confirmed|closed|avklart|bekreftet|ferdigstilt)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"\b(?:OQ|DEP|FR|US|TASK)-?\d+(?:\.\d+)*\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ItemId();
}
