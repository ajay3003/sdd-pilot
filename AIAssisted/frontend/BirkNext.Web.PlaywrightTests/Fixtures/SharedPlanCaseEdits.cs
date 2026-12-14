using System.Text.Json.Nodes;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// 2026-12-14 (missing things, section 6): a seeded testplan is ONE plan per application in the installation, shared by every journey that
/// imports the same archive. A journey that changes a case of it (a draft PUT, as a tester does in the case editor) must put the case back, or
/// the next journey sees its change: PerformanceTestplans turned case 0 of US 52881 into a Performance case, so ApiReviewChecked, run after it,
/// no longer found that case «also in Automated testplans». <see cref="ChangeCaseAsync"/> returns the case's edits as they were;
/// <see cref="RestoreCaseAsync"/> writes them back.
/// </summary>
internal static class SharedPlanCaseEdits
{
    /// <summary>Changes the edits of <paramref name="caseId"/> (the other cases are sent unchanged) and returns its edits before the change.</summary>
    public static async Task<JsonNode> ChangeCaseAsync(Func<string, string, object?, Task<JsonNode>> api, string planId, string caseId, Action<JsonObject> change)
    {
        JsonNode? before = null;
        await PutAsync(api, planId, caseId, edits =>
        {
            before = edits.DeepClone();
            change(edits);
            return edits;
        });
        return before ?? throw new InvalidOperationException($"Case {caseId} is not in plan {planId}.");
    }

    /// <summary>Writes <paramref name="original"/> back as the edits of <paramref name="caseId"/>.</summary>
    public static Task RestoreCaseAsync(Func<string, string, object?, Task<JsonNode>> api, string planId, string caseId, JsonNode original) =>
        PutAsync(api, planId, caseId, _ => (JsonObject)original.DeepClone());

    private static async Task PutAsync(Func<string, string, object?, Task<JsonNode>> api, string planId, string caseId, Func<JsonObject, JsonObject> edit)
    {
        var draft = await api("GET", $"/api/test-plan-suggestions/drafts/{planId}", null);
        var cases = draft["cases"]!.AsArray();
        var parts = new JsonArray();
        foreach (var c in cases)
        {
            var edits = c!["edits"]!.DeepClone();
            if (c["source"]!["scenarioId"]!.GetValue<string>() == caseId) edits = edit((JsonObject)edits);
            parts.Add(new JsonObject
            {
                ["scenarioId"] = c["source"]!["scenarioId"]!.DeepClone(), ["suiteId"] = c["suiteId"]!.DeepClone(), ["edits"] = edits, ["risk"] = c["risk"]?.DeepClone(),
                ["requirementLinks"] = c["requirementLinks"]?.DeepClone() ?? new JsonArray(), ["rejectedSuggestions"] = c["rejectedSuggestions"]?.DeepClone(),
            });
        }
        await api("PUT", $"/api/test-plan-suggestions/drafts/{planId}", new JsonObject
        {
            ["baseRevision"] = draft["revision"]!.DeepClone(), ["planName"] = draft["planName"]!.DeepClone(), ["deliveryLabel"] = draft["deliveryLabel"]?.DeepClone(),
            ["scenarioIds"] = new JsonArray([.. cases.Select(c => (JsonNode)JsonValue.Create(c!["source"]!["scenarioId"]!.GetValue<string>())!)]),
            ["suites"] = draft["suites"]!.DeepClone(), ["cases"] = parts,
        });
    }
}
