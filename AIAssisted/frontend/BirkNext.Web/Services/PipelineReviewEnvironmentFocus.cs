using BirkNext.PipelineReview;
using BirkNext.Web.Models;
using G = BirkNext.Web.Services.PipelineReviewGrouping;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-11 (user, QA selected: «why dev in qa environment ??»): Pipeline Review reads the pipeline source, which deploys to every stage
/// (DEV, then QA, …). The page leads with the selected Target Environment: its deployment, its findings and its validation card come first;
/// the stage before it is shown as «Comes from», the stage after it as «Goes to», both collapsed. Without a selected environment (or a Local
/// one) nothing is focused and every stage is shown as before.
/// </summary>
public static class PipelineReviewEnvironmentFocus
{
    /// <summary>The selected environment as the pipelines name it, or null when there is nothing to focus on.</summary>
    public static string? Label(FrontendAnalysisProfile? profile) => profile?.EnvironmentType switch
    {
        null or FrontendEnvironmentType.Local => null,
        FrontendEnvironmentType.Development => "DEV",
        FrontendEnvironmentType.QA => "QA",
        FrontendEnvironmentType.Test => "TEST",
        FrontendEnvironmentType.RC => "RC",
        FrontendEnvironmentType.Production => "PROD",
        _ => string.IsNullOrWhiteSpace(profile.Name) ? null : profile.Name.Trim(),
    };

    /// <summary>The focused stage of the release path. <see cref="Present"/> false = the pipelines never deploy to <see cref="Environment"/>.</summary>
    public sealed record Focus(string Environment, bool Present, string? Previous, string? Next)
    {
        public string Explanation => Present
            ? Previous is { } previous
                ? $"Pipeline Review reads the pipeline source, which deploys to {previous} and then {Environment}; {Environment} is shown because it is your selected environment."
                : $"Pipeline Review reads the pipeline source; {Environment} is shown first because it is your selected environment."
            : $"The pipeline source has no deployment to {Environment}, your selected environment. Every stage the pipelines deploy to is shown below.";
    }

    public static Focus? For(PipelineReviewResult r, string? environment)
    {
        if (environment is null) return null;
        var stages = G.Validation(r).Select(v => v.Environment).ToList();
        var index = stages.FindIndex(s => Same(s, environment));
        if (index < 0) return new(environment, false, null, null);
        return new(stages[index], true, index > 0 ? stages[index - 1] : null, index + 1 < stages.Count ? stages[index + 1] : null);
    }

    public static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The validation cards with the focused environment first; the others keep their pipeline order.</summary>
    public static IReadOnlyList<G.EnvironmentValidation> OrderedValidation(PipelineReviewResult r, Focus? focus) =>
        focus is { Present: true } f ? [.. G.Validation(r).OrderBy(v => Same(v.Environment, f.Environment) ? 0 : 1)] : G.Validation(r);

    /// <summary>The release path split around the focused stage: the steps to show, the earlier ones and the later ones (each collapsed).
    /// Without a present focus every step is «shown».</summary>
    public sealed record SplitPath(IReadOnlyList<G.ReleaseStep> Before, IReadOnlyList<G.ReleaseStep> Shown, IReadOnlyList<G.ReleaseStep> After);

    public static SplitPath Split(PipelineReviewResult r, Focus? focus)
    {
        var steps = G.ReleasePath(r);
        if (focus is not { Present: true } f) return new([], steps, []);
        var deployment = $"{f.Environment} deployment";
        var at = steps.ToList().FindIndex(s => string.Equals(s.Label, deployment, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return new([], steps, []);
        var shown = new List<G.ReleaseStep>();
        // PR / test validation (no environment) stays visible: it is what every stage starts from.
        var before = new List<G.ReleaseStep>();
        for (var i = 0; i < at; i++)
        {
            var s = steps[i];
            var isLinkIntoFocus = i == at - 1 && s.Label.Contains('→');
            if (isLinkIntoFocus || (!s.Label.Contains('→') && !s.Label.EndsWith(" deployment", StringComparison.OrdinalIgnoreCase))) shown.Add(s);
            else before.Add(s);
        }
        shown.Add(steps[at]);
        return new(before, shown, [.. steps.Skip(at + 1)]);
    }

    /// <summary>Findings about the focused environment, plus the ones about no environment (they apply to every stage).</summary>
    public static bool Concerns(PipelineReviewFinding f, Focus? focus) =>
        focus is not { Present: true } x || f.Environment is null || Same(f.Environment, x.Environment);
}
