namespace BirkNext.TestPlanning;

// ── Change Review (2026-12-06) ─────────────────────────────────────────────────────────────────────────────────────────────────────────────
// One page for what changed in the project's documents between imports — specification, plan, tasks, constitution, data model and the DPIA
// documents. The explorers only show documents; here a reader sees what changed since the version last reviewed (Detect), what to look at
// because of it (Propose: changed ids, the testplan cases that use the document), and accepts the current version as reviewed (Decide → new
// baseline). Nothing is changed in the documents or the testplans: a testplan case keeps its own source-change flow.

/// <summary>A document version a reader accepted as reviewed: the document's logical key and the content fingerprint.</summary>
public sealed record ReviewedDocument(string Key, string Fingerprint, DateTimeOffset ReviewedAt, string ReviewedBy);

/// <summary>Every reviewed version of a project's documents.</summary>
public sealed record ChangeReviewBaselines(string ProjectKey, List<ReviewedDocument> Documents, bool CanWrite = false);

public sealed record AcceptDocumentRequest(string ProjectKey, string Key, string Fingerprint);

/// <summary>A testplan case that uses a document: its source passages in it, and whether one of them waits for a decision in the testplan.</summary>
public sealed record ChangeReviewCase(Guid PlanId, string PlanName, string CaseId, string Title, List<string> Passages, bool NeedsReview);

/// <summary>One difference between the reviewed and the current version of a DPIA document.</summary>
/// <param name="Area">«document», «risk», «measure», «evidence», «finding» or «question».</param>
/// <param name="What">«added», «removed» or «changed».</param>
public sealed record DpiaChange(string Area, string Id, string What, string Summary, string? Before = null, string? After = null);

/// <summary>A DPIA document whose current version differs from the reviewed one.</summary>
public sealed record DpiaDocumentChanges(string Id, string Title, DpiaDocumentKind Kind, DateTimeOffset? ReviewedAt, string CurrentFingerprint, List<DpiaChange> Changes);

public sealed record AcceptDpiaRequest(string ProjectKey, string Id);

/// <summary>What changed between two versions of a DPIA document: risks and their scores, measures, the risk engine's evidence, review findings
/// and open questions. Pure; identical documents give no change.</summary>
public static class DpiaChanges
{
    public static List<DpiaChange> Compare(DpiaDocument? before, DpiaDocument after)
    {
        if (before is null) return [new("document", after.Id, "added", $"New document: {after.Title}")];
        var list = new List<DpiaChange>();
        var oldRisks = before.Risks.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var newRisks = after.Risks.ToDictionary(r => r.Id, StringComparer.Ordinal);
        foreach (var r in after.Risks.Where(r => !oldRisks.ContainsKey(r.Id)))
            list.Add(new("risk", r.Id, "added", $"New risk: {r.Scenario}", After: Score(r)));
        foreach (var r in before.Risks.Where(r => !newRisks.ContainsKey(r.Id)))
            list.Add(new("risk", r.Id, "removed", $"Risk removed: {r.Scenario}", Before: Score(r)));
        foreach (var r in after.Risks.Where(r => oldRisks.ContainsKey(r.Id)))
        {
            var o = oldRisks[r.Id];
            if ((o.S, o.K, o.S2, o.K2) != (r.S, r.K, r.S2, r.K2))
                list.Add(new("risk", r.Id, "changed", Direction(o, r), Score(o), Score(r)));
            if (!Same(o.ExistingMeasures, r.ExistingMeasures)) list.Add(new("measure", r.Id, "changed", "Existing measures reworded", o.ExistingMeasures, r.ExistingMeasures));
            if (!Same(o.NewMeasures, r.NewMeasures)) list.Add(new("measure", r.Id, "changed", "New measures reworded", o.NewMeasures, r.NewMeasures));
            if (!Same(o.Scenario, r.Scenario)) list.Add(new("risk", r.Id, "changed", "Scenario reworded", o.Scenario, r.Scenario));
            if (o.Evidence is { } oe && r.Evidence is { } ne && (oe.Status != ne.Status || oe.S != ne.S))
                list.Add(new("evidence", r.Id, "changed", Evidence(oe, ne), $"{Label(oe.Status)} · S{oe.S}×K{oe.K}", $"{Label(ne.Status)} · S{ne.S}×K{ne.K}"));
        }
        var oldFindings = before.Findings.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var newFindings = after.Findings.ToDictionary(f => f.Id, StringComparer.Ordinal);
        foreach (var f in after.Findings.Where(f => !oldFindings.ContainsKey(f.Id))) list.Add(new("finding", f.Id, "added", $"New finding: {f.Title}", After: f.Severity));
        foreach (var f in before.Findings.Where(f => !newFindings.ContainsKey(f.Id))) list.Add(new("finding", f.Id, "removed", $"Finding removed: {f.Title}", Before: f.Severity));
        foreach (var f in after.Findings.Where(f => oldFindings.ContainsKey(f.Id)))
        {
            var o = oldFindings[f.Id];
            if (!Same(o.Severity, f.Severity) || !Same(o.Status, f.Status))
                list.Add(new("finding", f.Id, "changed", "Severity or status changed", $"{o.Severity} · {o.Status}", $"{f.Severity} · {f.Status}"));
            else if (!Same(o.Text, f.Text)) list.Add(new("finding", f.Id, "changed", "Finding text changed"));
        }
        var oldQuestions = before.OpenQuestions.Select(q => q.Text).ToHashSet(StringComparer.Ordinal);
        var newQuestions = after.OpenQuestions.Select(q => q.Text).ToHashSet(StringComparer.Ordinal);
        foreach (var q in after.OpenQuestions.Where(q => !oldQuestions.Contains(q.Text))) list.Add(new("question", q.Part, "added", Short(q.Text)));
        foreach (var q in before.OpenQuestions.Where(q => !newQuestions.Contains(q.Text))) list.Add(new("question", q.Part, "removed", Short(q.Text)));
        return list;
    }

    /// <summary>A stable fingerprint of what the comparison looks at (the reviewed baseline is accepted against it).</summary>
    public static string Fingerprint(DpiaDocument d)
    {
        var text = string.Join("\n", d.Risks.Select(r => $"{r.Id}|{r.S}|{r.K}|{r.S2}|{r.K2}|{r.Scenario}|{r.ExistingMeasures}|{r.NewMeasures}|{r.Evidence?.Status}|{r.Evidence?.S}"))
            + "\n" + string.Join("\n", d.Findings.Select(f => $"{f.Id}|{f.Severity}|{f.Status}|{f.Text}"))
            + "\n" + string.Join("\n", d.OpenQuestions.Select(q => q.Text));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    private static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.Ordinal);
    private static string Score(DpiaRisk r) => $"S{r.S}×K{r.K} → S{r.S2}×K{r.K2}";
    private static string Short(string s) => s.Length > 140 ? s[..140] + " …" : s;

    private static string Direction(DpiaRisk o, DpiaRisk r)
    {
        int before = r.S * r.K - o.S * o.K, after = r.S2 * r.K2 - o.S2 * o.K2;
        if (before >= 0 && after >= 0) return "Risk scored higher";
        if (before <= 0 && after <= 0) return "Risk scored lower";
        return "Risk rescored";
    }

    private static string Evidence(DpiaRiskEvidence o, DpiaRiskEvidence n) =>
        Rank(n.Status) < Rank(o.Status) ? "Source evidence weakened" : Rank(n.Status) > Rank(o.Status) ? "Source evidence strengthened" : "Evidence-adjusted score changed";

    private static int Rank(DpiaEvidenceStatus s) => s switch
    {
        DpiaEvidenceStatus.Contradicts => 0, DpiaEvidenceStatus.NotFound => 1, DpiaEvidenceStatus.Partial => 2, DpiaEvidenceStatus.Verified => 3, _ => 2,
    };

    private static string Label(DpiaEvidenceStatus s) => s switch
    {
        DpiaEvidenceStatus.NotFound => "Not found", DpiaEvidenceStatus.NotCheckable => "Not checkable", _ => s.ToString(),
    };
}
