using BirkNext.Api.Models;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// The update flow (2026-12-06), common to every testplan: Detect → Propose → Decide → new baseline.
/// <list type="bullet">
/// <item>Detect: a source scenario, requirement, success criterion or document section changed (read-time checks), or — for a seeded or protected
/// plan — BirkNext's definition of the case changed since the case was created or last aligned (<see cref="TestCaseDraft.DefinitionUpdate"/>).</item>
/// <item>Propose: <see cref="SourceChangeProposals.Review"/> (shared with the editor, so what the tester sees is exactly what is applied).</item>
/// <item>Decide: a person uses the proposal or keeps the case's text (<see cref="ConfirmSourceLinkRequest"/> with <c>Ref = "*"</c>); either way
/// every pending change gets its new baseline.</item>
/// </list>
/// Nothing is applied automatically. A plan created before the definition was followed is aligned silently the first time (no false alarms).
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>The fingerprint of a definition case's content as a plan receives it (title, purpose, preconditions, steps, performance targets).</summary>
    internal static string DefinitionFingerprintOf(PermanentTestCase def)
    {
        var e = def.Edits(null);
        // 2026-12-07: the fingerprint keeps the case's earlier shape (dependencies as a line after the preconditions, the last step's expected
        // result as the overall one), so the loader no longer copying them does not flag every seeded case as changed by its definition.
        var preconditions = e.Preconditions + (def.Dependencies is { Length: > 0 } dep ? (def.Preconditions.Count > 0 ? "\n\n" : "\n") + "Avhengigheter: " + dep : "");
        var expected = e.ExpectedResult ?? (def.Steps.Count > 0 ? def.Steps[^1].Expected : null);
        var text = string.Join("\u001f", new[] { e.Title, e.Purpose, preconditions, expected, e.Performance?.AcceptanceCriteria, e.Performance?.Workload }
            .Concat(e.Steps ?? []).Concat((e.StepExpected ?? []).Select(x => x ?? "")));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    /// <summary>A newer definition of a case, as a proposal.</summary>
    internal static PermanentCaseUpdate DefinitionUpdateOf(PermanentTestCase def, string fingerprint, DateTimeOffset at)
    {
        var e = def.Edits(null);
        return new PermanentCaseUpdate
        {
            Fingerprint = fingerprint, Title = e.Title ?? "", Purpose = e.Purpose ?? "", Preconditions = e.Preconditions, Steps = [.. e.Steps ?? []],
            StepExpected = [.. e.StepExpected ?? []], ExpectedResult = e.ExpectedResult, Performance = e.Performance, DetectedAt = at,
        };
    }

    /// <summary>
    /// The definition check for one case: unaligned (an older plan) → aligned silently; the same definition → nothing pending; a newer definition →
    /// a proposal waits for a person (an earlier proposal is replaced by the newest one).
    /// </summary>
    internal static TestCaseDraft WithDefinitionCheck(TestCaseDraft c, PermanentTestCase def, DateTimeOffset now)
    {
        var fingerprint = DefinitionFingerprintOf(def);
        if (c.DefinitionFingerprint is null) return c with { DefinitionFingerprint = fingerprint, DefinitionUpdate = null };
        if (c.DefinitionFingerprint == fingerprint) return c.DefinitionUpdate is null ? c : c with { DefinitionUpdate = null };
        return c.DefinitionUpdate?.Fingerprint == fingerprint ? c : c with { DefinitionUpdate = DefinitionUpdateOf(def, fingerprint, now) };
    }

    /// <summary>Checks every definition case of a seeded or protected plan against BirkNext's definition; writes only when something changed.</summary>
    internal async Task<TestPlanDraft> CheckDefinitionUpdatesAsync(PermanentTestPlanDefinition d, TestPlanDraft plan, CancellationToken ct)
    {
        var byId = d.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var checkedCases = plan.Cases.Select(c => StableId(c) is { } sid && byId.TryGetValue(sid, out var def) ? WithDefinitionCheck(c, def, Now) : c).ToList();
        static string Key(TestCaseDraft c) => $"{c.DefinitionFingerprint}|{c.DefinitionUpdate?.Fingerprint}";
        if (checkedCases.Zip(plan.Cases).All(p => Key(p.First) == Key(p.Second))) return plan;
        var row = await Mutable(plan.Id, ct);
        var current = Read(row);
        var fresh = current.Cases.Select(c => checkedCases.FirstOrDefault(x => x.Source.ScenarioId == c.Source.ScenarioId) is { } x
            ? c with { DefinitionFingerprint = x.DefinitionFingerprint, DefinitionUpdate = x.DefinitionUpdate } : c).ToList();
        var proposed = fresh.Count(c => c.DefinitionUpdate is not null);
        return await WriteAsync(row, current with { Cases = fresh, Revision = row.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now }, ct,
            proposed > 0 ? $"Plandefinisjonen er endret: forslag til {proposed} testtilfelle(r)" : "Plandefinisjonen fulgt");
    }

    /// <summary>
    /// Decides every pending change of a case at once (the update flow's «Bruk forslaget» / «Behold teksten»): the proposal is applied when asked,
    /// then every changed scenario and passage the source still has gets its new baseline, and a newer definition is recorded as aligned. A scenario
    /// or passage the source no longer has stays flagged (there is nothing to confirm it against).
    /// </summary>
    private async Task<TestPlanDraft> DecideAllAsync(TestPlanDraftRecord row, TestPlanDraft current, TestCaseDraft target, bool apply, string actor, CancellationToken ct)
    {
        // The case as the tester saw it: its passages checked against the current source (the same read-time check as FlagsAsync).
        if (HasPassages(target)) target = target with { DocumentLinks = CheckDocuments(target, await DocumentContextAsync(current.ProjectKey, ct)) };
        var review = SourceChangeProposals.Review(target);
        if (!review.Pending) throw new TestPlanException(409, "no-source-change", "Testtilfellet har ingen endringer i kilden å ta stilling til.");
        var edits = apply ? SourceChangeProposals.Apply(target, review) : target.Edits;
        var docs = target.DocumentLinks?.Select(l => l.NeedsReview && l.Found
                ? l with { BaselineFingerprint = l.Fingerprint, BaselineText = l.Text, ConfirmedAt = Now, ConfirmedBy = actor } : l)
            // A requirement link's own baseline is the link's; only a confirmed one is stored with the case.
            .Where(l => l.Origin != "requirement-link" || l.ConfirmedAt is not null).ToList();
        if (docs is { Count: 0 }) docs = null;
        var scenarios = target.SourceLinks?.Select(l => l.NeedsReview && l.Found
            ? l with { Match = "confirmed", BaselineFingerprint = l.Fingerprint, BaselineTitle = l.Title, BaselineThen = l.Then, ConfirmedIdentity = l.Identity, ConfirmedAt = Now, ConfirmedBy = actor }
            : l).ToList();
        var what = string.Join(", ", review.Changes.Where(x => !x.Gone).Select(x => x.Id).Concat(review.Definition is null ? [] : ["plandefinisjonen"]));
        var summary = $"{(apply && review.CanApply ? "Forslag brukt" : "Teksten beholdt")} etter endring i kilden: {what}";
        var updated = target with
        {
            Edits = edits, DocumentLinks = docs, SourceLinks = scenarios,
            DefinitionFingerprint = review.Definition?.Fingerprint ?? target.DefinitionFingerprint, DefinitionUpdate = null,
            EditHistory = [.. target.EditHistory.TakeLast(99), new TestCaseEditEvent(actor, Now, [summary])],
        };
        return await WriteAsync(row, current with
        {
            Cases = [.. current.Cases.Select(c => c.Source.ScenarioId == target.Source.ScenarioId ? updated : c)], Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now,
        }, ct, summary);
    }
}
