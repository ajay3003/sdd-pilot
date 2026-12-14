using BirkNext.Integrations;
using BirkNext.SourceDomains;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BirkNext.Api.Filters;

/// <summary>
/// «Don't show production infrastructure» (user decision, 2026-12-14): every response of an action with this attribute goes through the
/// shared production rule before it leaves the API — a source snapshot through <see cref="Controllers.IqrSourceEvidenceController.WithoutProduction"/>
/// (Infrastructure precisely, the rest by <see cref="ProductionScrub"/>), anything else read from a snapshot (technology coverage, pipeline
/// review, schemas, code risk …) by <see cref="ProductionScrub"/>. The stored analysis is never changed. Only on reads: a value a client sends
/// back for a write (a test case id, a decision) must stay the stored one, so write actions do not carry the attribute.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ProductionNotShownAttribute : ResultFilterAttribute
{
    public override void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: { } value } result && value is not string && value is not ProblemDetails)
            result.Value = value is IqrSourceSnapshot snapshot ? Controllers.IqrSourceEvidenceController.WithoutProduction(snapshot) : ProductionScrub.ScrubObject(value);
    }
}
