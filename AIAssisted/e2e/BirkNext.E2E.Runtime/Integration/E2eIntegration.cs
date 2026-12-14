using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BirkNext.E2E.Runtime;

// ── Integration flows (design: docs/birknext-headless-e2e-integration-flows-design-2026-12-14.md) ─────────────────────────────────
// A chain that never passes through a browser (Altinn → MU → MM → Skolenærvær → M2LB): the test STARTS it at its edge and then WAITS for
// the outcome further down, stage by stage. Every stage keeps its own result; a stage with no readable API is «Ikke observerbar» (never green).

/// <summary>The test category of integration flows (<c>[Trait("Category", "Integrasjon")]</c>): run nightly only, never on a pull request.</summary>
public static class E2eCategories
{
    public const string Integration = "Integrasjon";
}

/// <summary>
/// The three step kinds of an integration flow plus a plain read: <see cref="Start"/> (Trigger) feeds in what the outside system would send,
/// <see cref="WaitUntil"/> (Eventually) polls a readable place until a condition holds or the limit passes and never resends,
/// <see cref="Follow"/> (Correlate) carries the reference from one stage to the next, <see cref="Read"/> reads once and checks.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eStageKind { Start, WaitUntil, Follow, Read }

/// <summary>What sees a stage. <see cref="NotObservable"/>: no readable API shows it (decision 6: «Ikke observerbar», Ikke vurdert).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eStageObserver
{
    /// <summary>The Altinn TT02 App API answers of the submission itself (create instance, store the form, validate, one process/next).</summary>
    AltinnSubmit,
    /// <summary>The Altinn TT02 instance API: the instance's process has ended.</summary>
    AltinnInstanceEnded,
    /// <summary>The Altinn instance reference carried on (no call: the reference this run holds).</summary>
    AltinnInstanceReference,
    /// <summary>An M2LB API read (REST or GraphQL) as the test account (<see cref="E2eStage.Read"/>).</summary>
    M2lbApi,
    NotObservable,
    /// <summary>
    /// The Altinn TT02 instance API: the instance has a download confirmation (<c>completeConfirmations</c>) from the app's owner org. MU confirms
    /// only after Service Bus has accepted every message of the instance (AckMode AfterConfirmation), so this proves MU picked the report up.
    /// </summary>
    AltinnDownloadConfirmed,
    /// <summary>The stage is not implemented in the system yet («Ikke implementert»): never run, never green, not part of the verdict.</summary>
    NotImplemented,
}

/// <summary>Who acts in a stage: the synthetic ID-porten TEST reporter (Altinn), the test account (M2LB reads), or nobody (not observable).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eIdentity { IdPortenTestReporter, TestAccount, None }

/// <summary>
/// How long a «Wait until» stage polls and how often. <see cref="Assumed"/>: no evidence gave the limit (Messaging/Gateway Review, the pack's
/// documented times), so it is the default (10 min) and BirkNext shows it as «antatt». <see cref="Source"/> says where the limit comes from.
/// </summary>
public sealed record E2eWaitLimit(int Seconds, bool Assumed, string Source, int PollSeconds = 15)
{
    public const int DefaultSeconds = 600;
    public const int MaxSeconds = 7200;
    public static E2eWaitLimit Default(string why) => new(DefaultSeconds, true, why);
    public TimeSpan Limit => TimeSpan.FromSeconds(Seconds);
    public TimeSpan Poll => TimeSpan.FromSeconds(Math.Clamp(PollSeconds, 1, Math.Max(1, Seconds)));

    /// <summary>«10 min», «90 s», «1 t 30 min».</summary>
    public string Describe()
    {
        var t = Limit;
        if (t.TotalMinutes < 1) return $"{Seconds.ToString(CultureInfo.InvariantCulture)} s";
        if (t.TotalHours < 1) return $"{((int)t.TotalMinutes).ToString(CultureInfo.InvariantCulture)} min" + (t.Seconds > 0 ? $" {t.Seconds.ToString(CultureInfo.InvariantCulture)} s" : "");
        return $"{((int)t.TotalHours).ToString(CultureInfo.InvariantCulture)} t" + (t.Minutes > 0 ? $" {t.Minutes.ToString(CultureInfo.InvariantCulture)} min" : "");
    }
}

/// <summary>Where one form value comes from: the synthetic child's identifier, the run's period, or a fixed synthetic value.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eFormValue { ChildIdentifier, PeriodFrom, PeriodTo, Literal }

/// <summary>
/// One field of the Altinn form. <see cref="Path"/> names the element, with as many parent names as make it unique (e.g.
/// <c>Klient.Identifikator.Fodselsnummer</c>, <c>AntallTimerEtterPlanen</c>); where it sits comes from the app's data model, read before Start
/// (<see cref="E2eAltinnFormSchema.Find"/>). <see cref="DateFormat"/> is used only when the model gives a date field no format.
/// </summary>
public sealed record E2eAltinnFormField(string Path, E2eFormValue Value, string? Literal = null, string? DateFormat = null);

/// <summary>
/// What a Start stage submits in Altinn TT02: the approved app (org/app), the form data type and its content type, the form's root element and
/// namespace, its fields, and which inputs name the synthetic child and the reporter. The form data type, root element and namespace are the
/// version the flow was made against: the run writes what the app's data model says (missing things 3.12), so a new schema version needs no
/// new flow, and the stage text names the app's version when it differs.
/// </summary>
public sealed record E2eAltinnStart(
    string AppId,
    string FormDataType,
    string ContentType,
    string RootElement,
    string Namespace,
    IReadOnlyList<E2eAltinnFormField> Fields,
    string ChildInput,
    string ReporterInput);

/// <summary>
/// One stage of the chain. <see cref="System"/> is the system it is about («Altinn TT02», «MU», «M2LB»), <see cref="Identity"/> who acts,
/// <see cref="Observer"/> what sees it (<see cref="E2eStageObserver.NotObservable"/> with <see cref="NotObservableReason"/> when nothing does),
/// <see cref="Wait"/> the limit of a «Wait until», <see cref="Follows"/> the reference a «Follow» carries («Altinn-instans → MU-melding»),
/// <see cref="Read"/> the M2LB read of an M2LB stage, and <see cref="Expectation"/> what the stage proves in one line. Only a Start stage may
/// change data.
/// </summary>
public sealed record E2eStage(
    int Number,
    string Name,
    E2eStageKind Kind,
    string System,
    E2eIdentity Identity,
    E2eStageObserver Observer,
    string Expectation,
    bool ChangesData = false,
    E2eWaitLimit? Wait = null,
    string? Follows = null,
    E2eStep? Read = null,
    string? NotObservableReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ConfirmedBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Covers = null)
{
    /// <summary>Something reads this stage (not «Ikke observerbar», not «Ikke implementert»).</summary>
    public bool Observable => Observer is not (E2eStageObserver.NotObservable or E2eStageObserver.NotImplemented);
    /// <summary>The stage exists in the system; a «Ikke implementert» stage is left out of the chain's verdict.</summary>
    public bool Implemented => Observer != E2eStageObserver.NotImplemented;
    /// <summary>The first words of the stage's result line when nothing reads it.</summary>
    public string UnreadText => Implemented
        ? (ConfirmedBy is { } n ? $"Ikke observerbar alene (bekreftes indirekte av stadium {n}): {NotObservableReason}" : $"Ikke observerbar (Ikke vurdert): {NotObservableReason}")
        : $"Ikke implementert: {NotObservableReason}";
    public E2eOutcome UnreadOutcome => Implemented ? E2eOutcome.NotObservable : E2eOutcome.NotImplemented;
}

/// <summary>
/// The integration part of a flow: its category (always «Integrasjon»), the Altinn submission of its Start stage, the stages in order, and
/// where the run reference is kept (<see cref="RunReference"/>: the field the chain keeps it in, or why there is none and what is followed instead).
/// </summary>
public sealed record E2eIntegration(string Category, E2eAltinnStart Altinn, IReadOnlyList<E2eStage> Stages, string RunReference);

/// <summary>
/// The rules an integration flow must meet before it is generated or sent: category «Integrasjon» and classification ChangesData; the first stage
/// is the only one that changes data, and it is a Start in Altinn TT02 as the synthetic reporter; every observable «Wait until» has a limit;
/// every M2LB stage reads as the test account and its read is a read; a stage nobody can observe says why.
/// </summary>
public static class E2eIntegrationRules
{
    private static readonly Regex AppId = new("^[a-z0-9][a-z0-9-]{0,62}/[a-z0-9][a-z0-9-]{0,62}$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> Violations(E2eFlow flow)
    {
        var problems = new List<string>();
        if (flow.Integration is not { } integration) return ["Testflyten er ikke en integrasjonsflyt."];
        if (integration.Category != E2eCategories.Integration) problems.Add($"En integrasjonsflyt har kategorien «{E2eCategories.Integration}».");
        if (flow.Classification != E2eClassification.ChangesData) problems.Add("En integrasjonsflyt endrer data (Start-steget sender inn noe) og må merkes «Endrer data».");
        if (flow.Steps.Count > 0) problems.Add("En integrasjonsflyt har stadier, ikke API-steg.");
        if (!AppId.IsMatch(integration.Altinn.AppId)) problems.Add($"«{integration.Altinn.AppId}» er ikke en Altinn-app-id på formen org/app.");
        if (integration.Altinn.Fields.Count == 0) problems.Add("Start-steget har ingen skjemafelt.");
        if (integration.Altinn.Fields.Count(f => f.Value == E2eFormValue.ChildIdentifier) != 1) problems.Add("Skjemaet må ha nøyaktig ett felt for barnets identifikator.");
        var stages = integration.Stages.OrderBy(s => s.Number).ToList();
        if (stages.Count == 0) { problems.Add("Testflyten har ingen stadier."); return problems; }
        if (!stages.Select(s => s.Number).SequenceEqual(Enumerable.Range(1, stages.Count))) problems.Add("Stadiene må være nummerert 1, 2, 3 … uten hull.");
        var first = stages[0];
        if (first.Kind != E2eStageKind.Start || first.Observer != E2eStageObserver.AltinnSubmit || !first.ChangesData || first.Identity != E2eIdentity.IdPortenTestReporter)
            problems.Add("Første stadium må være Start: innsending i Altinn TT02 som den syntetiske innsenderen (endrer data).");
        foreach (var stage in stages.Skip(1))
        {
            if (stage.Kind == E2eStageKind.Start || stage.ChangesData) problems.Add($"Stadium {stage.Number}: bare det første stadiet kan starte kjeden og endre data.");
            if (stage.Observer == E2eStageObserver.AltinnSubmit) problems.Add($"Stadium {stage.Number}: Altinn-innsendingen hører bare til Start-stadiet.");
        }
        foreach (var stage in stages)
        {
            if (!stage.Observable && string.IsNullOrWhiteSpace(stage.NotObservableReason))
                problems.Add($"Stadium {stage.Number}: si hvorfor stadiet ikke kan observeres eller ikke er implementert.");
            if (stage.ConfirmedBy is { } by && (stage.Observable || by <= stage.Number || stages.All(s => s.Number != by || !s.Observable)))
                problems.Add($"Stadium {stage.Number}: et stadium som bekreftes indirekte må være uten egen lesing og vise til et senere stadium som leses.");
            if (stage.Kind == E2eStageKind.WaitUntil && stage.Observable)
            {
                if (stage.Wait is not { } wait) problems.Add($"Stadium {stage.Number}: «Vent til» trenger en tidsgrense.");
                else if (wait.Seconds is < 1 or > E2eWaitLimit.MaxSeconds) problems.Add($"Stadium {stage.Number}: tidsgrensen må være mellom 1 sekund og 2 timer.");
            }
            if (stage.Observer == E2eStageObserver.M2lbApi)
            {
                if (stage.Identity != E2eIdentity.TestAccount) problems.Add($"Stadium {stage.Number}: M2LB leses som testkontoen.");
                if (stage.Read is not { } read) problems.Add($"Stadium {stage.Number}: M2LB-stadiet mangler lesingen.");
                else if (E2eReadOnlyRule.Violation(read) is { } violation) problems.Add($"Stadium {stage.Number}: {violation}");
                else if (read.Checks.Count == 0) problems.Add($"Stadium {stage.Number}: lesingen har ingen sjekker.");
            }
            else if (stage.Read is not null) problems.Add($"Stadium {stage.Number}: bare et M2LB-stadium har en lesing.");
            if (stage.Observer is E2eStageObserver.AltinnSubmit or E2eStageObserver.AltinnInstanceEnded or E2eStageObserver.AltinnDownloadConfirmed && stage.Identity != E2eIdentity.IdPortenTestReporter)
                problems.Add($"Stadium {stage.Number}: Altinn leses som den syntetiske innsenderen.");
        }
        if (integration.Altinn.ChildInput == integration.Altinn.ReporterInput) problems.Add("Barnet og innsenderen må være to forskjellige innganger.");
        foreach (var key in new[] { integration.Altinn.ChildInput, integration.Altinn.ReporterInput })
            if (flow.Inputs.All(i => i.Key != key)) problems.Add($"Inngangen «{key}» mangler i testflyten.");
        return problems;
    }
}

/// <summary>
/// The test-data guard of integration flows (design section 7): a Start step may only use a child marked for integration flows in Test Data
/// (a synthetic Test-Norge child, by alias, whose identifier comes from an environment variable). An ordinary QA child — a BirkId such as
/// «Bnnn-nnnn», or any child not marked — is refused, as is a child whose identifier is not a synthetic test person or is the reporter itself.
/// </summary>
public static class E2eIntegrationTestData
{
    private static readonly Regex BirkId = new(@"^B\d{3}-\d{2,4}$", RegexOptions.CultureInvariant);
    private static readonly Regex Alias = new("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant);
    private static readonly Regex VariableName = new("^[A-Z][A-Z0-9_]{2,63}$", RegexOptions.CultureInvariant);

    /// <summary>Why the input of a child or reporter cannot be used (checked by the generator and again at run time), or null.</summary>
    public static string? InputProblem(string role, string key, IReadOnlyDictionary<string, E2eInputValue> inputs)
    {
        if (!inputs.TryGetValue(key, out var value)) return $"Testdata mangler «{key}» ({role}).";
        if (BirkId.IsMatch(value.Value.Trim()))
            return $"«{value.Value.Trim()}» er et vanlig QA-barn. Integrasjonsflyter bruker bare syntetiske barn som er merket for integrasjonsflyter i Test Data.";
        if (!value.IntegrationFlows) return $"{Capital(role)} «{value.Value}» er ikke merket for integrasjonsflyter i Test Data.";
        if (!Alias.IsMatch(value.Value)) return $"{Capital(role)} skal oppgis med alias (små bokstaver, tall og bindestrek), aldri med identifikatoren.";
        if (value.IdentifierVariable is not { } variable || !VariableName.IsMatch(variable))
            return $"{Capital(role)} «{value.Value}» mangler navnet på miljøvariabelen som har identifikatoren (fra variabelgruppen).";
        return null;
    }

    /// <summary>Why the child's identifier (read from its environment variable) cannot be used, or null. The identifier is never in the text.</summary>
    public static string? ChildIdentifierProblem(string alias, string variable, string? childIdentifier, string? reporterIdentifier)
    {
        if (string.IsNullOrWhiteSpace(childIdentifier)) return $"{variable} er ikke satt: legg identifikatoren til barnet «{alias}» i variabelgruppen.";
        var child = childIdentifier.Trim();
        if (!E2eSyntheticPerson.IsTestPerson(child)) return $"{variable} er ikke en syntetisk testperson (11 siffer med gyldige kontrollsiffer).";
        if (reporterIdentifier is { Length: > 0 } reporter && string.Equals(reporter.Trim(), child, StringComparison.Ordinal))
            return "Barnet kan ikke være innsenderens egen syntetiske person: innsenderen er aktøren i Altinn, barnet er skjemadata.";
        return null;
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>
/// Synthetic Norwegian person identifiers, written to the same rule as BirkNext's <c>SyntheticPersonIdentifier</c> (kept in step by the shared
/// contract test suite in BirkNext.Api.Tests): <see cref="IsSynthetic"/> is the Test-Norge TestID form (month + 80) a reporter must have;
/// <see cref="IsTestPerson"/> is any test child identifier (11 digits, valid control digits, a plausible date part).
/// </summary>
public static class E2eSyntheticPerson
{
    private static readonly int[] K1 = [3, 7, 6, 1, 8, 9, 4, 5, 2];
    private static readonly int[] K2 = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];

    public static bool IsTestPerson(string? value)
    {
        if (value is not { Length: 11 } || !value.All(char.IsAsciiDigit)) return false;
        var day = int.Parse(value[..2], CultureInfo.InvariantCulture);
        var month = int.Parse(value[2..4], CultureInfo.InvariantCulture);
        return day is (>= 1 and <= 31) or (>= 41 and <= 71) && month is (>= 1 and <= 12) or (>= 41 and <= 52) or (>= 81 and <= 92)
            && Control(value, K1, 9) == value[9] - '0' && Control(value, K2, 10) == value[10] - '0';
    }

    public static bool IsSynthetic(string? value)
    {
        if (value is not { Length: 11 } || !value.All(char.IsAsciiDigit)) return false;
        var day = int.Parse(value[..2], CultureInfo.InvariantCulture);
        var month = int.Parse(value[2..4], CultureInfo.InvariantCulture);
        return day is (>= 1 and <= 31) or (>= 41 and <= 71) && month is >= 81 and <= 92 && Control(value, K1, 9) == value[9] - '0' && Control(value, K2, 10) == value[10] - '0';
    }

    private static int Control(string digits, int[] weights, int count)
    {
        var sum = 0;
        for (var i = 0; i < count; i++) sum += (digits[i] - '0') * weights[i];
        var control = 11 - sum % 11;
        return control == 11 ? 0 : control == 10 ? -1 : control;
    }
}
