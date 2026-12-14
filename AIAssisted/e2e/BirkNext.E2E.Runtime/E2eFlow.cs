using System.Text.Json.Serialization;

namespace BirkNext.E2E.Runtime;

// ── The flow model (design section 4) ─────────────────────────────────────────────────────────────────────────────────────────
// One model for BirkNext (which stores and shows flows), the generator (which writes them as C#) and the runtime (which runs them).
// Values in a step are expressions, never recorded data: «{input:child.birkId}» reads testdata/qa.json, «{var:barnId}» a value captured
// from an earlier step's response.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eStepKind { Rest, GraphQl }

/// <summary>Only <see cref="ReadOnly"/> is allowed in the proof of concept; <see cref="ChangesData"/> needs its own decision (phase 4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eClassification { ReadOnly, ChangesData }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eCheckKind
{
    /// <summary>The HTTP status is 2xx.</summary>
    Status,
    /// <summary>A GraphQL answer has no «errors».</summary>
    NoGraphQlErrors,
    /// <summary>The value at <see cref="E2eCheck.Path"/> is there and not null.</summary>
    Present,
    /// <summary>The value at the path is a non-empty string, array or object.</summary>
    NotEmpty,
    /// <summary>The value at the path is an array.</summary>
    IsArray,
    /// <summary>The array at the path has exactly <see cref="E2eCheck.Expected"/> items.</summary>
    CountEquals,
    /// <summary>The value at the path equals the expression in <see cref="E2eCheck.Expected"/> (an input or a captured variable).</summary>
    EqualsValue,
    /// <summary>
    /// A protected field (Kode 6/7 address and the like) is ABSENT, null, empty or masked («***», «Skjermet»). The value itself is never written:
    /// a failure says only «feltet er synlig».
    /// </summary>
    AbsentOrMasked,
    /// <summary>
    /// The boolean at the path is true. False means the service evaluated the caller's access for this record and refused it (for example
    /// SkoleService's <c>readable: false</c>): Blokkert (rolle, <see cref="E2eCheck.Label"/> names the access), never Feilet and never Bestått.
    /// </summary>
    Readable,
    /// <summary>
    /// 2026-12-14 (Testflyt, «felt fraværende: &lt;sti&gt;»): the field is NOT in the answer at all (absent or JSON null). Stricter than
    /// <see cref="AbsentOrMasked"/>: a masked value is still there and fails. The value is never written: a failure says only «feltet finnes».
    /// </summary>
    Absent,
}

/// <summary>
/// What a step expects when the answer is not an ordinary success. <see cref="Denied"/>: 403 or 404 (or exactly <see cref="E2eExpect.Status"/>)
/// is Bestått, any other answer Feilet with expected vs actual — distinct from Blokkert (an UNexpected 403). <see cref="NotFoundOrEmpty"/>: a lookup
/// of a value that never exists (Test Data's negative values) answers 404 or an empty result; a 5xx is Feilet. <see cref="HiddenOrDenied"/>: a read
/// by an identity without access to a Kode 6/7 child answers 403/404, or 2xx with the protected fields absent or masked
/// (<see cref="E2eCheckKind.AbsentOrMasked"/>). 401 and gateway errors (502/503/504) stay Blokkert in every kind.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum E2eExpectKind { Denied, NotFoundOrEmpty, HiddenOrDenied,
    /// <summary>2026-12-14 (Testflyt, «ikke 5xx»): any answer below 500 is Bestått (a refusal or an empty answer included, and the step's checks
    /// are run on a 2xx); a 5xx is Feilet. 401 and gateway errors (502/503/504) stay Blokkert, as in every kind.</summary>
    NotServerError }

public sealed record E2eExpect(E2eExpectKind Kind, int? Status = null)
{
    /// <summary>«Forventer nektet (403 eller 404)», «Forventer 404 eller tomt svar», «Forventer skjult eller nektet».</summary>
    public string Describe() => Kind switch
    {
        E2eExpectKind.Denied => Status is { } s ? $"Forventer nektet ({s})" : "Forventer nektet (403 eller 404)",
        E2eExpectKind.NotFoundOrEmpty => "Forventer 404 eller tomt svar, aldri 5xx",
        E2eExpectKind.NotServerError => "Forventer ikke 5xx (alt under 500 er bestått)",
        _ => "Forventer skjult eller nektet (403/404, eller feltene mangler)",
    };
}

/// <summary>A named test data key the flow reads from <c>testdata/qa.json</c> (e.g. <c>child.birkId</c>) and where BirkNext takes it from.</summary>
public sealed record E2eInput(string Key, string Description, string TestDataReference);

/// <summary>A value taken from a step's response (a dotted path such as <c>data.searchBarn.results[0].barnRegistreringId</c>).</summary>
public sealed record E2eCapture(string Name, string Path);

/// <summary>One check on a step's response. Checks look at what matters, never at the whole body.</summary>
public sealed record E2eCheck(E2eCheckKind Kind, string? Path = null, string? Expected = null, string? Label = null)
{
    /// <summary>The check in one plain line («data.barn.birkId er {input:child.birkId}»), used in failure messages and in BirkNext.</summary>
    public string Describe() => Label ?? Kind switch
    {
        E2eCheckKind.Status => "HTTP-status er 2xx",
        E2eCheckKind.NoGraphQlErrors => "GraphQL-svaret har ingen feil",
        E2eCheckKind.Present => $"{Path} finnes",
        E2eCheckKind.NotEmpty => $"{Path} er ikke tom",
        E2eCheckKind.IsArray => $"{Path} er en liste",
        E2eCheckKind.CountEquals => $"{Path} har {Expected} treff",
        E2eCheckKind.EqualsValue => $"{Path} er {Expected}",
        E2eCheckKind.AbsentOrMasked => $"{Path} mangler eller er skjermet",
        E2eCheckKind.Readable => $"{Path} er true (tilgang til posten)",
        E2eCheckKind.Absent => $"{Path} er fraværende",
        _ => Kind.ToString(),
    };
}

/// <summary>
/// One API call of a flow. <see cref="ApiArea"/> is the API the token is for («/api/person»). REST: <see cref="Method"/> and <see cref="Path"/>
/// (expressions allowed in the path). GraphQL: <see cref="Path"/> is the endpoint, <see cref="Document"/> the operation and
/// <see cref="VariablesJson"/> its variables as JSON in which a whole string «{input:…}» or «{var:…}» is replaced by its value.
/// Headers never carry tokens: the runtime adds the bearer.
/// </summary>
public sealed record E2eStep(
    int Number,
    string Name,
    string ApiArea,
    E2eStepKind Kind,
    string Method,
    string Path,
    string? OperationName,
    string? Document,
    string? VariablesJson,
    IReadOnlyList<E2eCapture> Captures,
    IReadOnlyList<E2eCheck> Checks,
    string Origin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] E2eExpect? Expect = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Identity = null);

/// <summary>
/// A flow: an ordered list of API steps that together prove one business behaviour. <see cref="FlowId"/> is stable and carries through to the
/// test (trait «BirkNextFlowId») and back from the TRX result. <see cref="NotCovered"/> names steps of the business flow that have no API yet
/// (they are shown in BirkNext, never generated, and never counted as passed).
/// <see cref="Integration"/> (integration flows, design «integration flows» 2026-12-14) makes the flow a chain of stages — Start, Wait until,
/// Follow, Read — instead of API steps; it is null for every read flow (and then not written, so read flows keep their content hash).
/// </summary>
public sealed record E2eFlow(
    string FlowId,
    string Name,
    string Description,
    string RequiredRole,
    E2eClassification Classification,
    IReadOnlyList<E2eInput> Inputs,
    IReadOnlyList<E2eStep> Steps,
    IReadOnlyList<E2eNotCoveredStep>? NotCovered = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] E2eIntegration? Integration = null)
{
    /// <summary>The numbered units a result line refers to: the steps of a read flow, the stages of an integration flow.</summary>
    public IReadOnlyList<(int Number, string Name)> Units() => Integration is { } integration
        ? [.. integration.Stages.OrderBy(s => s.Number).Select(s => (s.Number, s.Name))]
        : [.. Steps.OrderBy(s => s.Number).Select(s => (s.Number, s.Name))];
}

/// <summary>A step of the business flow that cannot be generated yet, and why (e.g. «M2LB-frontenden bruker en stub; det finnes ikke noe API»).</summary>
public sealed record E2eNotCoveredStep(int Number, string Name, string Reason);
