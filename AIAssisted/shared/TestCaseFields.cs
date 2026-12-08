namespace BirkNext.TestPlanning;

/// <summary>How a field of <see cref="TestCaseEdits"/> is used (2026-12-08, user: «create a test to discover all the impacts of field changes in the
/// testcase form»).</summary>
public enum CaseFieldUse
{
    /// <summary>Edited in the case form; carried by every copy (twin move, duplicate, shared plan file) and shown in the change history.</summary>
    Form,
    /// <summary>No longer in the form: an existing value is kept on save (nothing a tester wrote is lost) but never copied, exported or counted
    /// as a change.</summary>
    Legacy,
}

/// <summary>One field of a test case as the consumers see it.</summary>
/// <param name="Property">The <see cref="TestCaseEdits"/> property.</param>
/// <param name="Label">The Norwegian name in the change history («Endret: …»).</param>
/// <param name="OnDuplicate">Whether «Dupliser» copies it (a title is given anew, a hindrance belongs to the case it was found on).</param>
public sealed record CaseField(string Property, string Label, CaseFieldUse Use, bool OnDuplicate = true);

/// <summary>
/// The single list of a test case's human-owned fields and how each is used. Every consumer (form round-trip, «Lagre» dirty check, twin move,
/// duplicate, shared/protected plan file, change history, server clean-up) is tested against it, so a field that is added, removed or retired
/// fails loudly wherever it is not handled (TestCaseFieldImpactTests, backend TestCaseFieldImpactTests).
/// </summary>
public static class TestCaseFields
{
    /// <summary>Template-value key of «Ta vare på» — the evidence a tester keeps from the run (a protected plan's «evidence»; before 2026-12-08 it
    /// was written into the retired «Slik ser du resultatet»).</summary>
    public const string EvidenceKey = "case.evidence";

    public static readonly IReadOnlyList<CaseField> All =
    [
        new(nameof(TestCaseEdits.Title), "tittel", CaseFieldUse.Form, OnDuplicate: false),
        new(nameof(TestCaseEdits.Purpose), "formål", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.Preconditions), "forutsetninger", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.Steps), "teststeg", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.StepExpected), "forventet resultat per steg", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.ExpectedResult), "samlet forventet resultat", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.EnvironmentPrerequisites), "tilgang og miljø", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.Roles), "roller", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.Dependencies), "avhengigheter", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.TestDataNeed), "testdatabehov", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.TestDataDescription), "testdatabeskrivelse", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.BlockedBy), "hindring", CaseFieldUse.Form, OnDuplicate: false),
        new(nameof(TestCaseEdits.TestKind), "testform", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.TestType), "testtype", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.ExecutionMethod), "utførelse", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.TestLevel), "testnivå", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.ScenarioType), "scenariotype", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.Priority), "prioritet", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.EstimateMinutes), "estimert tid", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.Performance), "ytelsesfelt", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.TemplateValues), "tekniske detaljer", CaseFieldUse.Form),
        new(nameof(TestCaseEdits.Comments), "kommentarer", CaseFieldUse.Form),
        // 2026-12-08 (user: «I dont think we need … Slik ser du resultatet»): each step's expected result says what the tester sees.
        new(nameof(TestCaseEdits.ObservationMethod), "slik ser du resultatet", CaseFieldUse.Legacy),
    ];

    public static IEnumerable<CaseField> InForm => All.Where(f => f.Use == CaseFieldUse.Form);

    public static bool IsLegacy(string property) => All.Any(f => f.Property == property && f.Use == CaseFieldUse.Legacy);

    /// <summary>«Ta vare på» of a case: its own value, else (an older case) the text a protected plan once wrote into «Slik ser du resultatet».</summary>
    public static string? Evidence(TestCaseEdits e) =>
        e.TemplateValues?.GetValueOrDefault(EvidenceKey) is { Length: > 0 } own ? own
        : e.ObservationMethod?.Trim() is { Length: > 0 } old && old.StartsWith("Dokumentasjon:", StringComparison.Ordinal) ? old["Dokumentasjon:".Length..].Trim()
        : null;
}
