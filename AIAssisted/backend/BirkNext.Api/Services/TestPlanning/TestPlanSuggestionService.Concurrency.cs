using System.Text.Json;
using BirkNext.Api.Models;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;
using E = BirkNext.Api.Services.TestPlanning.TestPlanSuggestionEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// V4 round 6 (2026-11-29) — a tester's save and the automatic translation of the same plan never cost the tester an edit, and neither writer
/// silently overwrites the other.
/// <para>
/// Root cause: both write the WHOLE plan document as the next revision. «Translate all» (started by Planlegg og klargjør by itself) reads revision
/// N, waits seconds for the translator, then writes N+1. A tester's save from base N in that window met the unique (plan, revision) index or the
/// stale-base check and was refused with 409 «draft-changed». The editor recovers only when the translation was started by its own page; otherwise
/// every further save failed on the old revision and the only way on was a reload — which discards the unsaved edit.
/// </para>
/// <para>
/// Contract now (optimistic concurrency is kept — any other intervening change is still a 409):
/// <list type="bullet">
/// <item>A save whose base revision is older ONLY because of machine-translation revisions is applied onto the newest plan by a three-way merge:
/// the tester's fields come from the save (translation never touches them); a translation text the tester changed (it differs from the base
/// revision) is the tester's; a translation text the tester left alone keeps the newest (machine) text; translations added meanwhile stay.</item>
/// <item>A translation that finishes after someone else saved re-reads the newest plan and adds its result only to items that are still exactly as
/// they were when it started; anything changed meanwhile keeps the newer content.</item>
/// </list>
/// Every write is still one new revision with its reason, so the history stays complete and ordered.
/// </para>
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>The revision reason a machine translation writes (<see cref="TranslateAsync"/>).</summary>
    public const string TranslationReasonPrefix = "Translated to ";

    private static string Json(object? value) => JsonSerializer.Serialize(value, E.Json);
    private static bool Same(object? a, object? b) => Json(a) == Json(b);

    /// <summary>The save rebased onto the newest revision when every revision after its base is a machine translation; null otherwise (then the
    /// caller refuses the save as stale, as before).</summary>
    private async Task<SaveTestPlanDraftRequest?> RebaseOverTranslationsAsync(TestPlanDraftRecord row, SaveTestPlanDraftRequest request, CancellationToken ct)
    {
        if (request.BaseRevision >= row.Revision) return null;
        var between = await db.TestPlanDraftRevisions.AsNoTracking()
            .Where(r => r.DraftId == row.Id && r.Revision > request.BaseRevision && r.Revision <= row.Revision).Select(r => r.Reason).ToListAsync(ct);
        if (between.Count != row.Revision - request.BaseRevision || between.Any(r => !r.StartsWith(TranslationReasonPrefix, StringComparison.Ordinal))) return null;
        var baseJson = await db.TestPlanDraftRevisions.AsNoTracking().Where(r => r.DraftId == row.Id && r.Revision == request.BaseRevision)
            .Select(r => r.ContentJson).SingleOrDefaultAsync(ct);
        if (baseJson is null) return null;
        var basePlan = JsonSerializer.Deserialize<TestPlanDraft>(baseJson, E.Json)!;
        var latest = Read(row);
        if (latest.ProjectKey is null) return null; // guide plans keep the strict check
        return Rebase(request, basePlan, latest) with { BaseRevision = row.Revision };
    }

    /// <summary>The three-way merge of a save (made on <paramref name="basePlan"/>) onto <paramref name="latest"/> (base + machine translations).</summary>
    internal static SaveTestPlanDraftRequest Rebase(SaveTestPlanDraftRequest request, TestPlanDraft basePlan, TestPlanDraft latest)
    {
        var baseCases = basePlan.Cases.ToDictionary(c => c.Source.ScenarioId, StringComparer.Ordinal);
        var cases = request.Cases.Select(part =>
        {
            if (part.Translations is not { Count: > 0 } wanted) return part;
            baseCases.TryGetValue(part.ScenarioId, out var before);
            // Only the languages the tester changed travel; the others keep the newest case's translation (SaveProjectAsync keeps what it is not given).
            var changed = wanted.Where(t => !Same(before?.Translation(t.Key), t.Value)).ToDictionary(t => t.Key, t => t.Value, StringComparer.OrdinalIgnoreCase);
            return part with { Translations = changed.Count == 0 ? null : changed };
        }).ToList();
        List<StoryTranslation>? stories = request.StoryTranslations;
        if (request.StoryTranslations is { } wantedStories)
        {
            static (string, string) Key(StoryTranslation s) => (s.StoryKey, s.Language);
            var baseStories = (basePlan.StoryTranslations ?? []).ToDictionary(Key);
            var wantedByKey = wantedStories.GroupBy(Key).ToDictionary(g => g.Key, g => g.Last());
            var merged = new Dictionary<(string, string), StoryTranslation>();
            foreach (var s in latest.StoryTranslations ?? [])
            {
                var k = Key(s);
                // The tester removed a translation that nobody changed since: it stays removed.
                if (baseStories.TryGetValue(k, out var b) && Same(b, s) && !wantedByKey.ContainsKey(k)) continue;
                merged[k] = s;
            }
            foreach (var (k, w) in wantedByKey)
                if (!baseStories.TryGetValue(k, out var b) || !Same(b, w)) merged[k] = w; // the tester's own change wins
            stories = [.. merged.Values];
        }
        return request with { Cases = cases, StoryTranslations = stories };
    }

    /// <summary>
    /// The plan a finished translation writes onto: <paramref name="translated"/> (computed from <paramref name="started"/>) when nobody saved
    /// meanwhile; otherwise the newest plan with the translation's results only where an item is still as it was at the start.
    /// </summary>
    private async Task<(TestPlanDraftRecord Row, TestPlanDraft Plan)> FreshTranslationTargetAsync(TestPlanDraftRecord row, TestPlanDraft started, TestPlanDraft translated, CancellationToken ct)
    {
        var newest = await db.TestPlanDrafts.AsNoTracking().Where(d => d.Id == row.Id).Select(d => d.Revision).SingleAsync(ct);
        if (newest == started.Revision) return (row, translated);
        await db.Entry(row).ReloadAsync(ct);
        return (row, MergeTranslation(started, translated, Read(row)));
    }

    /// <summary>Three-way merge of a translation (started → translated) onto <paramref name="newer"/>: per case, per story and per requirement text,
    /// the translation's result is taken only when the newer item still equals the started one; otherwise the newer item stays.</summary>
    internal static TestPlanDraft MergeTranslation(TestPlanDraft started, TestPlanDraft translated, TestPlanDraft newer)
    {
        var startCases = started.Cases.ToDictionary(c => c.Source.ScenarioId, StringComparer.Ordinal);
        var ourCases = translated.Cases.ToDictionary(c => c.Source.ScenarioId, StringComparer.Ordinal);
        // What a translation reads and writes of a case: its generated content, the tester's fields and its translations (derived flags a save
        // recomputes on every case are not a change to the case).
        static object Content(TestCaseDraft c) => new { c.Generated, c.Edits, c.Translations, c.LegacyNorwegian };
        var cases = newer.Cases.Select(c => startCases.TryGetValue(c.Source.ScenarioId, out var s) && ourCases.TryGetValue(c.Source.ScenarioId, out var o)
            && !Same(Content(s), Content(o)) && Same(Content(s), Content(c))
                ? c with { Translations = o.Translations, LegacyNorwegian = o.LegacyNorwegian, EditHistory = o.EditHistory } : c).ToList();
        static List<T>? Merge<T, TKey>(List<T>? start, List<T>? ours, List<T>? newer, Func<T, TKey> key) where TKey : notnull
        {
            var s = (start ?? []).GroupBy(key).ToDictionary(g => g.Key, g => g.Last());
            var result = (newer ?? []).GroupBy(key).ToDictionary(g => g.Key, g => g.Last());
            foreach (var o in ours ?? [])
            {
                var k = key(o);
                var unchangedSinceStart = s.TryGetValue(k, out var st) ? result.TryGetValue(k, out var nw) && Same(st, nw) : !result.ContainsKey(k);
                if (unchangedSinceStart) result[k] = o;
            }
            return result.Count == 0 ? null : [.. result.Values];
        }
        return newer with
        {
            Cases = cases,
            StoryTranslations = Merge(started.StoryTranslations, translated.StoryTranslations, newer.StoryTranslations, t => (t.StoryKey, t.Language)),
            RequirementTranslations = Merge(started.RequirementTranslations, translated.RequirementTranslations, newer.RequirementTranslations, t => (t.RequirementId, t.SpecificationPath, t.Language)),
        };
    }
}
