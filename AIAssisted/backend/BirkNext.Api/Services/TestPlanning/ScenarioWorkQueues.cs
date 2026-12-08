using System.Text.RegularExpressions;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Finn og forstå's work queues (<see cref="ScenarioWorkQueue"/>), from facts the discovery and the saved plans already hold — no new engine, no
/// score. Eligibility and ranking are separate: a scenario is recommended only when it is ready for test-case preparation (relevant facts known,
/// expected result stated and supported, nothing to clarify, current source, no current test case); missing steps are preparation work, not a
/// clarification. Among those, the order follows the user story's declared priority, then how the expected result is supported, then described
/// preconditions, then written steps before steps still to write, then the specification's own order. Every
/// membership carries plain Norwegian reasons. Ready to prepare is never presented as ready to execute: test data, access and observation needs
/// are listed separately (<see cref="ScenarioWorkItem.ExecutionNeeds"/>).
/// </summary>
public static partial class ScenarioWorkQueues
{
    [GeneratedRegex(@"^\s*P\s*(\d+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PriorityPattern();

    /// <summary>The declared priority as a number (P1 → 1); null when none is declared or it is not in the P&lt;n&gt; form.</summary>
    public static int? PriorityNumber(string? priority) =>
        priority is not null && PriorityPattern().Match(priority) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) ? n : null;

    /// <summary>An expected result a tester can prepare from: stated in the specification or a contract, by an existing test, or confirmed by a person.</summary>
    public static bool ExpectedSupported(DiscoveredScenario c) => c.ExpectedBehaviour is { Length: > 0 }
        && c.Confidence is CandidateConfidence.ExplicitSpecification or CandidateConfidence.ContractDerived or CandidateConfidence.ExistingTest or CandidateConfidence.HumanConfirmed;

    /// <summary>What must be clarified before a test case can be prepared. Empty = nothing.</summary>
    public static List<string> Clarifications(DiscoveredScenario c, ScenarioCaseCoverage? coverage)
    {
        var list = new List<string>();
        var expectedMissing = c.ExpectedBehaviour is not { Length: > 0 };
        if (expectedMissing) list.Add("Forventet resultat mangler i kilden");
        // 2026-12-02 (noise on M2LB: 46 items needing clarification («Mangler grunnlag» since 2026-12-02), 31 of them only because of their SOURCE): an expected result stated by a source
        // nobody has reviewed yet (a Draft guide, a test pack linked by recognised roles) is a note about that source (SourceNotes), not a question
        // about the scenario — the test case's own approval is where its expected result is confirmed.
        else if (!ExpectedSupported(c) && c.Confidence != CandidateConfidence.CandidateAssociation)
            list.Add(c.Confidence switch
            {
                CandidateConfidence.SourceDerived => "Forventet resultat er bare utledet fra koden — må bekreftes",
                _ => "Utilstrekkelig grunnlag for forventet resultat",
            });
        if (c.Conflicts.Count > 0) list.Add("Kildene beskriver ulike forventede resultater");
        foreach (var gap in c.Gaps.Select(g => g.Kind).Distinct())
        {
            var text = gap switch
            {
                // A pack adds «unclear expectation» whenever it states no outcome: the same fact as «Forventet resultat mangler» — said once.
                EvidenceGapKind.BusinessExpectationUnclear when !expectedMissing => "Forretningsforventningen er uklar",
                EvidenceGapKind.ContradictoryEvidence => "Kildene er motstridende",
                // The pack's link to the project is one decision for the whole pack (SourceNotes), not one per scenario.
                _ => null,
            };
            if (text is not null && !list.Contains(text)) list.Add(text);
        }
        // The discovery's own questions, named by what they mean for a tester; other questions are counted and shown in full in the details.
        // Missing steps are not a clarification: writing the steps IS test-case preparation (2026-11-24) — see PreparationNotes.
        var other = 0;
        foreach (var question in c.OpenQuestions)
        {
            if (StepsMissing(question)) continue;
            // 2026-12-02: a question that restates one of the scenario's own evidence gaps is already said — as a clarification above, or as an
            // execution need (prerequisite, observation) or run evidence in the details — and is not counted again. A guide's follow-up on a
            // scenario with a stated expected result is a note on how to run it, not a question; the step-check note is a source review (SourceNotes).
            if (RestatesGap(c, question) || NotAQuestion(c, question, expectedMissing)) continue;
            // 2026-12-02: the author's own marker is shown word for word (never translated into BirkNext's label): «NEEDS CLARIFICATION» in a
            // specification, or an open item of its «Clarifications» section.
            var text = question.StartsWith("Older snapshot: only parameter names are known", StringComparison.Ordinal) ? "Eldre kildeanalyse: bare parameternavn er kjent — analyser kilden på nytt"
                : question.StartsWith(MarkerQuestion, StringComparison.Ordinal) ? "Spesifikasjonen er merket NEEDS CLARIFICATION" + question[MarkerQuestion.Length..].TrimEnd('.')
                : question.StartsWith(OpenClarificationQuestion, StringComparison.Ordinal) ? "Åpen avklaring i spesifikasjonen: " + question[OpenClarificationQuestion.Length..]
                : null;
            if (text is null) other++;
            else if (!list.Contains(text)) list.Add(text);
        }
        if (other > 0) list.Add(other == 1 ? "1 åpent spørsmål (se spørsmålene)" : $"{other} åpne spørsmål (se spørsmålene)");
        if (coverage is { Conflicts: > 0 } k) list.Add(k.Conflicts == 1 ? "Et testtilfelle har en uløst kildekonflikt" : $"{k.Conflicts} testtilfeller har en uløst kildekonflikt");
        return list;
    }

    /// <summary>The discovery's wording for an inline marker and for an open «Clarifications» item (TestScenarioDiscoveryEngine.WithClarifications).</summary>
    private const string MarkerQuestion = "The specification marks this as NEEDS CLARIFICATION";
    private const string OpenClarificationQuestion = "Open clarification in the specification: ";

    private static bool RestatesGap(DiscoveredScenario c, string question) =>
        c.Gaps.Any(g => question.StartsWith(EvidenceGaps.Label(g.Kind) + ":", StringComparison.Ordinal));

    private static bool NotAQuestion(DiscoveredScenario c, string question, bool expectedMissing) =>
        c.CapabilityId == TestScenarioDiscoveryEngine.SystemGuide && !expectedMissing
        && question != "The guide marks this scenario as needing clarification.";

    /// <summary>
    /// 2026-12-02: what a tester should know about the SOURCE of the scenario — said once per scenario (and once per source on the page), never as a
    /// clarification: the source is not reviewed (a Draft guide, a declared or pack journey), or a test pack is linked to the project only by recognised
    /// source roles. Does not block preparation; the test case's approval confirms its expected result.
    /// </summary>
    public static List<string> SourceNotes(DiscoveredScenario c)
    {
        var list = new List<string>();
        if (c.ExpectedBehaviour is { Length: > 0 } && c.Confidence == CandidateConfidence.CandidateAssociation)
            list.Add(c.CapabilityId == TestScenarioDiscoveryEngine.SystemGuide ? "Fra en guide som ikke er publisert — forventet resultat bekreftes når testtilfellet godkjennes"
                : "Fra en kilde som ikke er gjennomgått — forventet resultat bekreftes når testtilfellet godkjennes");
        if (c.Gaps.Any(g => g.Kind == EvidenceGapKind.AssociationNeedsReview))
            list.Add("Testpakken er koblet til prosjektet via gjenkjente kilderoller — koblingen er ikke bekreftet");
        return list;
    }

    private static bool StepsMissing(string question) =>
        question.StartsWith("No acceptance scenario describes how to exercise", StringComparison.Ordinal)
        || question.StartsWith("The scenario states no action (When)", StringComparison.Ordinal);

    /// <summary>
    /// What the tester writes while preparing (does not block preparation): no acceptance scenario describes the steps, or the scenario states no
    /// action. Measured on M2LB: 740 of 1,752 scenarios — with a stated, supported expected result they are preparable; the steps are the work.
    /// </summary>
    public static List<string> PreparationNotes(DiscoveredScenario c)
    {
        var list = new List<string>();
        if (c.OpenQuestions.Any(q => q.StartsWith("No acceptance scenario describes how to exercise", StringComparison.Ordinal)))
            list.Add("Ingen akseptansescenario beskriver stegene — de skrives under klargjøring");
        if (c.OpenQuestions.Any(q => q.StartsWith("The scenario states no action (When)", StringComparison.Ordinal)))
            list.Add("Scenarioet sier ikke hva som gjøres — handlingen skrives under klargjøring");
        return list;
    }

    /// <summary>What the execution still needs (does not block preparation).</summary>
    public static List<string> ExecutionNeeds(DiscoveredScenario c)
    {
        var list = new List<string>();
        if (c.TestDataNeeds.Count > 0) list.Add("Trenger testdata: " + string.Join(", ", c.TestDataNeeds.Take(3)) + (c.TestDataNeeds.Count > 3 ? " …" : ""));
        if (c.Gaps.Any(g => g.Kind == EvidenceGapKind.TestPrerequisiteMissing)) list.Add("Trenger testdata, tilgang eller oppsett før kjøring");
        if (c.Gaps.Any(g => g.Kind == EvidenceGapKind.VerificationMechanismMissing)) list.Add("Mangler en måte å observere resultatet på");
        return list;
    }

    private static string Supported(DiscoveredScenario c) => c.Confidence switch
    {
        CandidateConfidence.ExplicitSpecification => "Forventet resultat dokumentert i spesifikasjonen",
        CandidateConfidence.ContractDerived => "Forventet resultat dokumentert i API-kontrakten",
        CandidateConfidence.ExistingTest => "Forventet resultat dokumentert i en eksisterende test",
        CandidateConfidence.CandidateAssociation => "Forventet resultat fra en kilde som ikke er gjennomgått",
        _ => "Forventet resultat bekreftet av en person",
    };

    private static int SupportOrder(DiscoveredScenario c) => c.Confidence switch
    {
        CandidateConfidence.ExplicitSpecification or CandidateConfidence.HumanConfirmed => 0,
        CandidateConfidence.ContractDerived => 1,
        _ => 2,
    };

    /// <summary>Classifies every candidate. <paramref name="coverage"/> holds the scenarios that have saved cases; <paramref name="coverageComplete"/>
    /// false means a plan could not be read, so "no saved case" is unknown and nothing is recommended on it.</summary>
    public static List<ScenarioWorkItem> Classify(IReadOnlyList<DiscoveredScenario> candidates, IReadOnlyDictionary<string, ScenarioCaseCoverage> coverage,
        bool coverageComplete, bool discoveryCurrent)
    {
        var items = new List<(DiscoveredScenario C, ScenarioWorkItem Item)>(candidates.Count);
        foreach (var c in candidates)
        {
            coverage.TryGetValue(c.CandidateId, out var cov);
            var clarify = Clarifications(c, cov);
            var queues = new List<ScenarioWorkQueue>();
            var reasons = new List<string>();
            var current = cov?.Current ?? 0;
            var changed = cov is { SourceChanged: > 0 } || (current > 0 && !discoveryCurrent);
            if (changed)
            {
                queues.Add(ScenarioWorkQueue.SourceChanged);
                reasons.Add(cov is { SourceChanged: > 0 } s
                    ? (s.SourceChanged == 1 ? "Kildegrunnlaget er endret for 1 testtilfelle" : $"Kildegrunnlaget er endret for {s.SourceChanged} testtilfeller")
                    : "Funnet i en eldre kildeversjon enn den gjeldende");
            }
            if (clarify.Count > 0) { queues.Add(ScenarioWorkQueue.NeedsClarification); reasons.Add("Mangler grunnlag for et testtilfelle"); }
            if (current > 0)
            {
                queues.Add(ScenarioWorkQueue.Prepared);
                reasons.Add(cov!.Approved > 0 && cov.Approved == current ? (current == 1 ? "Har 1 godkjent testtilfelle" : $"Har {current} godkjente testtilfeller")
                    : current == 1 ? "Har 1 testtilfelle" : $"Har {current} testtilfeller");
            }
            var recommended = clarify.Count == 0 && current == 0 && coverageComplete && discoveryCurrent && !changed && (cov?.Excluded ?? 0) == 0;
            if (recommended)
            {
                queues.Add(ScenarioWorkQueue.Recommended);
                var priority = PriorityNumber(c.Story?.Priority);
                reasons.Add("Mangler testtilfelle");
                reasons.Add(Supported(c));
                reasons.Add(priority == 1 ? "Høy prioritet (P1)" : priority is { } p ? $"Prioritet P{p}" : "Prioritet ikke oppgitt i kilden");
                reasons.Add(c.Preconditions.Count > 0 ? "Forutsetninger beskrevet" : "Ingen forutsetninger beskrevet");
                reasons.AddRange(PreparationNotes(c));
                reasons.AddRange(SourceNotes(c));
                reasons.Add("Kildegrunnlaget er oppdatert");
                if (cov is { Archived: > 0 }) reasons.Add("Finnes også i en arkivert plan");
            }
            else if (current == 0 && clarify.Count == 0 && !changed)
            {
                // Not recommended, and no other queue explains why: say it.
                if (!coverageComplete) reasons.Add("Ukjent om det finnes testtilfeller (en plan kunne ikke leses)");
                else if (!discoveryCurrent) reasons.Add("Funnet i en eldre kildeversjon enn den gjeldende");
                else if (cov is { Excluded: > 0 }) reasons.Add("Fjernet fra en testplan med begrunnelse");
            }
            items.Add((c, new ScenarioWorkItem
            {
                CandidateId = c.CandidateId, Queues = queues, Priority = c.Story?.Priority, Coverage = cov, Reasons = reasons, Clarifications = clarify,
                ExecutionNeeds = ExecutionNeeds(c), SourceNotes = SourceNotes(c),
            }));
        }
        // Ranking among the recommended only: declared priority, then how the expected result is supported, then described preconditions, then the
        // specification's own order (story, number in story), then title and id — deterministic for the same input.
        var rank = 0;
        var ranked = items.Where(x => x.Item.Queues.Contains(ScenarioWorkQueue.Recommended))
            .OrderBy(x => PriorityNumber(x.C.Story?.Priority) ?? int.MaxValue)
            .ThenBy(x => SupportOrder(x.C))
            .ThenBy(x => x.C.Preconditions.Count > 0 ? 0 : 1)
            .ThenBy(x => PreparationNotes(x.C).Count > 0 ? 1 : 0)
            .ThenBy(x => x.C.Story?.Ordinal ?? int.MaxValue).ThenBy(x => x.C.NumberInStory ?? int.MaxValue)
            .ThenBy(x => x.C.Title, StringComparer.Ordinal).ThenBy(x => x.C.CandidateId, StringComparer.Ordinal)
            .Select(x => x.C.CandidateId).ToDictionary(id => id, _ => ++rank, StringComparer.Ordinal);
        return [.. items.Select(x => ranked.TryGetValue(x.C.CandidateId, out var r) ? x.Item with { Rank = r } : x.Item)];
    }
}
