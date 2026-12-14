using BirkNext.Api.Services.InfrastructureReview;
using BirkNext.InfrastructureReview;
using BirkNext.Integrations;
using BirkNext.Resilience;

namespace BirkNext.Api.Services.Resilience;

/// <summary>
/// Known gaps 2026-12-14: the Infrastructure layer of the Resilience overview, from Infrastructure Review. It reviews the snapshot with the same
/// rules as <see cref="InfrastructureReviewService"/> (production removed first; only QA, test and development environments) and maps
/// <see cref="InfraReviewResult.Resilience"/> to <see cref="ResilienceFact"/>s: one per resource and environment for its health probe (path and
/// interval when stated) and one per platform for its request timeout (Front Door, Application Gateway, API Management). What Terraform does not
/// state is a gap «not stated in Terraform» — a limit, never a pass. Terraform is read only by Source Analysis; nothing is parsed here.
/// </summary>
public sealed class InfrastructureResilienceFactSource : IResilienceFactSource
{
    public const string NoSnapshot = "No Source Analysis snapshot with Terraform is selected.";
    public const string NothingFound = "Terraform declares no app, Front Door, Application Gateway or API Management in QA, test or development.";
    public const string NotStated = "not stated in Terraform";
    public const string NotRead = "not read: this Terraform was analysed before BirkNext read it; import the ZIP again";

    public ResilienceLayer Layer => ResilienceLayer.Infrastructure;

    /// <summary>The link to Infrastructure Review. The page turns it off when Infrastructure Review is hidden in Feature Visibility.</summary>
    public static ResilienceToolLink Tool => new("Infrastructure Review", "infrastructure-review", true);

    public ResilienceFactSet Read(IqrSourceSnapshot? snapshot)
    {
        if (snapshot is null || !InfrastructureReviewService.HasTerraform(snapshot)) return new(Layer, ResilienceSourceState.NotAnalysed, NoSnapshot, [], Tool);
        return FromReview(InfrastructureReviewService.Review(snapshot, null), snapshot.Archive.FileName);
    }

    /// <summary>One Infrastructure Review as the Infrastructure layer.</summary>
    public static ResilienceFactSet FromReview(InfraReviewResult review, string? archive = null)
    {
        if (review.State == InfraReviewStates.NeedsReanalysis)
            return new(ResilienceLayer.Infrastructure, ResilienceSourceState.NotAnalysed, review.StateReason, [], Tool);
        if (review.State != InfraReviewStates.Reviewed)
            return new(ResilienceLayer.Infrastructure, ResilienceSourceState.NotAvailable, review.StateReason ?? NoSnapshot, [], Tool);
        var facts = review.Resilience.SelectMany(Map).Where(ResilienceProduction.Shown).ToList();
        var environments = review.Environments.Select(e => e.Label).ToList();
        List<string> limitations = ["Declared in Terraform is not proof that a probe or timeout is in effect. BirkNext contacts nothing.",
            "API Management timeouts are set in its policies, which are not read."];
        if (archive is not null) limitations.Insert(0, $"From the Terraform in {archive}, as Infrastructure Review reads it.");
        return new(ResilienceLayer.Infrastructure, facts.Count == 0 ? ResilienceSourceState.NothingFound : ResilienceSourceState.Reviewed, facts.Count == 0 ? NothingFound : null,
            facts, Tool, environments, review.ProductionHidden, limitations);
    }

    /// <summary>One Infrastructure Review fact as a Resilience fact per environment it belongs to («*» when it is tied to none).</summary>
    public static IEnumerable<ResilienceFact> Map(InfraResilienceFact fact)
    {
        var environments = fact.Environments.Count == 0 || fact.Environments.Contains(InfrastructureReviewNames.NotTied) ? ["*"] : fact.Environments;
        var evidence = fact.Evidence is { } e ? new[] { new ResilienceEvidence(e.File, e.Line, e.Fact) } : [];
        var gapReason = fact.State == InfraResilienceFact.NotRead ? NotRead : NotStated;
        foreach (var environment in environments)
        {
            if (fact.Kind == InfraResilienceFact.HealthKind)
            {
                var notes = new List<string>();
                if (fact.Paths.Count > 0)
                    notes.Add($"{fact.Platform} probes {string.Join(", ", fact.Paths)}{(fact.Interval is { } i ? $" ({ResilienceText.Duration(i)} {fact.IntervalMeaning})" : "")}: an instance that fails it is taken out of rotation.");
                yield return new ResilienceFact
                {
                    Layer = ResilienceLayer.Infrastructure, Service = fact.SubjectIn(environment), Dependency = "health probe", Mechanism = $"{fact.Platform} health probe",
                    Environment = environment, Notes = notes, Evidence = evidence,
                    Gaps = fact.Paths.Count > 0 ? [] : [new(ResilienceAspect.HealthProbe, gapReason)],
                };
            }
            else
            {
                yield return new ResilienceFact
                {
                    Layer = ResilienceLayer.Infrastructure, Service = fact.SubjectIn(environment), Dependency = "its backends", Mechanism = $"{fact.Platform} request timeout",
                    Environment = environment, TotalTimeout = fact.Timeout, Evidence = evidence,
                    Notes = fact.Timeout is not null && fact.Setting is { } s ? [$"{s} in Terraform."] : [],
                    Gaps = fact.Timeout is not null ? []
                        : [new(ResilienceAspect.TotalTimeout, fact.ResourceType == "azurerm_api_management" ? $"{NotStated} ({fact.Setting})" : gapReason)],
                };
            }
        }
    }
}
