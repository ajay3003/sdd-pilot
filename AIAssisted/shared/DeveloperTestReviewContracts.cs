using System.Text.Json.Serialization;

namespace BirkNext.TestEvidence;

// ── Developer Test Coverage Review («Utviklertestgjennomgang», 2026-12-02) ──────────────────────────────────────────────────────────────────────
// Source evidence about HOW a developer test verifies, read from syntax by a catalog of known libraries (never by executing anything). What a rule
// recognises is evidence; what it does not recognise stays unknown. A review group is a prompt for a person, never a test result, a coverage claim
// or an executable case.

/// <summary>Where a recognised pattern was found: in the test method itself, or elsewhere in its class (fields, constructor, helpers, base type) —
/// then it applies to the class, and whether THIS test uses it is not confirmed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DevEvidenceScope { Method, Class }

/// <summary>What a recognised check looks at. A test may have several. <see cref="Trivial"/> = an always-true assertion; <see cref="Custom"/> = a
/// call that looks like an assertion helper but is not in the catalog (recognised as a call, never as proof).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DevCheckKind { HttpStatus, Equality, Collection, Boolean, Null, Exception, Membership, Ui, Storage, Messaging, GraphQl, Authorization, Trivial, Custom }

/// <summary>What a recognised test double or host replaces or provides.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DevDoubleKind { Substitute, MockObject, Fake, HttpStub, TestHost, ComponentHost, Emulator, Container }

/// <param name="Rule">Catalog rule id (for example <c>A-SHOULDLY-EQ</c>).</param>
/// <param name="Library">The library the rule belongs to (xUnit, Shouldly, FluentAssertions …), gated by the project's package references.</param>
/// <param name="Detail">The recognised call as written (bounded), for the reviewer to find it.</param>
public sealed record DevRecognizedCheck(DevCheckKind Kind, string Rule, string Library, int Line, string Detail);

/// <param name="Target">The replaced type when the syntax names it (<c>Substitute.For&lt;IPersonService&gt;</c> → IPersonService); null otherwise.</param>
public sealed record DevRecognizedDouble(DevDoubleKind Kind, string Rule, string Library, string? Target, DevEvidenceScope Scope, int Line);

/// <summary>How one developer test verifies, as far as the catalog recognises it. Null on a test discovered before 2026-12-02 (import again).</summary>
public sealed record SourceTestVerification
{
    /// <summary><see cref="DeveloperTestEvidenceRules.Version"/> the evidence was read with.</summary>
    public int RuleVersion { get; init; }
    public List<DevRecognizedCheck> Checks { get; init; } = [];
    public List<DevRecognizedDouble> Doubles { get; init; } = [];
    /// <summary>Why the test is declared end-to-end (its name, its class or a comment such as «TEST-E-01»); null when nothing declares it. A label,
    /// never proof of an end-to-end run.</summary>
    public string? DeclaredEndToEnd { get; init; }
    /// <summary>False when the file had syntax the parser could not read completely: the evidence may be incomplete.</summary>
    public bool Complete { get; init; } = true;
    /// <summary>The developers' own description of the test class (its XML <c>&lt;summary&gt;</c>, tags removed, bounded) — quoted as written, never
    /// paraphrased; null when the class has none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ClassDescription { get; init; }
}

/// <summary>The catalog of recognised libraries (deterministic, offline). A library a test project references but the catalog does not know is
/// reported as unsupported — its checks are never guessed.</summary>
public static class DeveloperTestEvidenceRules
{
    public const int Version = 2; // 2: the class description is read (2026-12-03)

    /// <summary>(library, package prefix, what it is). The catalog the extraction applies; documented in the review plan and the report.</summary>
    public static readonly IReadOnlyList<(string Library, string Package, string Role)> Libraries =
    [
        ("xUnit", "xunit", "assertions"),
        ("Shouldly", "Shouldly", "assertions"),
        ("FluentAssertions", "FluentAssertions", "assertions"),
        ("AwesomeAssertions", "AwesomeAssertions", "assertions"),
        ("MSTest", "MSTest", "assertions"),
        ("NUnit", "NUnit", "assertions"),
        ("bUnit", "bunit", "component host and UI checks"),
        ("NSubstitute", "NSubstitute", "test doubles"),
        ("Moq", "Moq", "test doubles"),
        ("FakeItEasy", "FakeItEasy", "test doubles"),
        ("WireMock.Net", "WireMock.Net", "HTTP stubs"),
        ("MockHttp", "RichardSzalay.MockHttp", "HTTP stubs"),
        ("Mvc.Testing", "Microsoft.AspNetCore.Mvc.Testing", "in-process test host"),
        ("Testcontainers", "Testcontainers", "containers"),
    ];

    /// <summary>Package names that look like assertion or mocking libraries (used to say «not supported» for one the catalog does not know).</summary>
    public static readonly IReadOnlyList<string> LookAlikes = ["Assert", "Should", "Mock", "Fake", "Stub", "Verify", "Expect", "Fluent", "Substitute"];

    /// <summary>Packages whose names look alike but are not assertion or mocking libraries (never reported as unsupported).</summary>
    public static readonly IReadOnlyList<string> NotLookAlikes = ["FluentValidation", "FluentMigrator", "FluentEmail", "FluentResults", "Microsoft.Extensions.Diagnostics.HealthChecks", "AspNetCore.HealthChecks", "Polly"];
}

// ── Review model ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DevReviewPriority { High, Medium, Normal, NeedsClassification }

/// <summary>Who a group is for (2026-12-03): a manual tester's queue holds only groups whose relevance to business testing the source establishes;
/// technical parts go to technical review; what the source does not explain stays unclassified evidence — never mandatory manual work.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DevReviewTrack { Manual, Technical, NeedsClassification, SupportingEvidence }

/// <summary>Review outcomes — never execution outcomes (no Passed / Failed / Blocked).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DevReviewStatus { NotReviewed, NoFurtherTest, PossibleGap, NeedsClarification, ManualTestProposed, TechnicalTestProposed, Completed, NotRelevant }

/// <summary>A requirement id a test names, resolved within the test's own module (never across modules or by name similarity).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DevLinkState { Confirmed, Ambiguous, NotInModule, Mentioned }

public sealed record DevRequirementLink(string RequirementId, DevLinkState State, List<string> Specifications, string Basis);

/// <summary>One generated review question or note: the rule that produced it, the evidence that triggered it, and what it does NOT establish.</summary>
public sealed record DevReviewQuestion(string Rule, int RuleVersion, string Text, string Reason, List<string> Evidence, string Limitation, bool IsQuestion = true);

/// <summary>One developer test inside a review group (light: the full evidence is on the source snapshot).</summary>
public sealed record DevReviewTest(string TestDefinitionId, string Method, string ClassName, string FilePath, int Line, string Kind, int InlineDataRows, bool DynamicData,
    List<DevRecognizedCheck> Checks, List<DevRecognizedDouble> Doubles, string? DeclaredEndToEnd, List<DevRequirementLink> Requirements, bool Analyzed, string SourceFingerprint);

/// <summary>
/// A review group: the tests of one test class in one module (the source's own ownership — no invented business names). One canonical group per
/// test. <see cref="GroupId"/> is stable across imports (module + project + class), <see cref="EvidenceFingerprint"/> changes when a test, its
/// recognised evidence or the rule version changes.
/// </summary>
public sealed record DevReviewGroup
{
    public string GroupId { get; init; } = "";
    public string Module { get; init; } = "";
    public string Project { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string GroupingBasis { get; init; } = "";
    public string Category { get; init; } = "";
    public int Tests { get; init; }
    public int Analyzed { get; init; }
    public DevReviewPriority Priority { get; init; }
    public List<string> PriorityReasons { get; init; } = [];
    public List<DevReviewQuestion> Questions { get; init; } = [];
    /// <summary>«Hva er testet av utviklerne?» — facts written from templates over the recognised evidence (never invented behaviour).</summary>
    public List<string> Facts { get; init; } = [];
    /// <summary>«Hva er ukjent?» — what the analysis cannot establish for this group.</summary>
    public List<string> Unknowns { get; init; } = [];

    // ── For the manual tester (2026-12-03): plain Norwegian from verified sources only; the technical facts above stay in «Vis kildebevis». ──
    public DevReviewTrack Track { get; init; }
    /// <summary>Why the group is on its track (the rule, in words).</summary>
    public string TrackReason { get; init; } = "";
    /// <summary>A readable title: the kind of part in Norwegian (from the term list) and the source's own name.</summary>
    public string Title { get; init; } = "";
    /// <summary>«Hva handler dette om?» — sentences from the requirement titles, the developers' class description (quoted) or the term list.</summary>
    public List<string> About { get; init; } = [];
    /// <summary>Where «Hva handler dette om?» comes from (requirement, developers' description, term list, or «kilden sier lite»).</summary>
    public string AboutBasis { get; init; } = "";
    /// <summary>«Hva vet vi fra utviklertestene?» in plain words, no type or library names.</summary>
    public List<string> Known { get; init; } = [];
    /// <summary>«Hva betyr dette for deg som manuell tester?»</summary>
    public string Meaning { get; init; } = "";
    /// <summary>«Hva bør skje videre?»</summary>
    public string NextStep { get; init; } = "";
    /// <summary>The one decision the page preselects (the reviewer can choose another).</summary>
    public DevReviewStatus SuggestedStatus { get; init; }
    /// <summary>At most two questions in plain language for the manual tester (the rule questions stay in the evidence).</summary>
    public List<string> PlainQuestions { get; init; } = [];
    /// <summary>The test names, in words — what the developers SAY the tests check (a name is not proof).</summary>
    public List<string> TestNames { get; init; } = [];
    public Dictionary<string, int> CheckCounts { get; init; } = [];
    public Dictionary<string, int> DoubleCounts { get; init; } = [];
    public int ConfirmedRequirementLinks { get; init; }
    public string EvidenceFingerprint { get; init; } = "";
    public string PrimaryFile { get; init; } = "";
}

public sealed record DevReviewModule(string Module, int Groups, int Tests, int High, int Medium)
{
    /// <summary>Groups per review track in this module.</summary>
    public Dictionary<string, int> Tracks { get; init; } = [];
}

/// <summary>The engine's result for one source snapshot (deterministic: the same inventory and catalog give the same groups, in the same order).</summary>
public sealed record DevReviewModel
{
    public Guid SnapshotId { get; init; }
    public string SnapshotFingerprint { get; init; } = "";
    public int RuleVersion { get; init; }
    public int Declarations { get; init; }
    public int Analyzed { get; init; }
    /// <summary>The inventory was read before the evidence rules existed: groups are shown, checks and doubles are not known (import again).</summary>
    public bool EvidenceMissing { get; init; }
    public List<DevReviewModule> Modules { get; init; } = [];
    public List<DevReviewGroup> Groups { get; init; } = [];
    public Dictionary<string, int> RuleHits { get; init; } = [];
    public List<string> UnsupportedLibraries { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
}

/// <summary>A reviewer's decision on one group: an event; the earlier ones stay as history. <see cref="EvidenceFingerprint"/> and
/// <see cref="SnapshotKey"/> record what was reviewed, so a later source version can ask for a new review without overwriting this one.</summary>
public sealed record DevReviewDecision
{
    public string GroupId { get; init; } = "";
    public DevReviewStatus Status { get; init; }
    public string Rationale { get; init; } = "";
    public string Reviewer { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public string EvidenceFingerprint { get; init; } = "";
    public string SnapshotKey { get; init; } = "";
    public int RuleVersion { get; init; }
}

/// <summary>A test case prepared from — or an existing case linked to — a reviewed group, in an ORDINARY plan (the review plan holds no cases).
/// <see cref="Kind"/>: Manual / Technical (a new draft case, origin review|group) or Linked (an existing case; nothing is created).</summary>
public sealed record DevReviewFollowUp(string GroupId, Guid PlanId, string CaseId, string Kind, string Title, string By, DateTimeOffset At);

/// <summary>An open question about a group, with who is to answer it. Kept in the review plan (no separate issue tracker); resolved with a resolution.</summary>
public sealed record DevReviewClarification
{
    public string Id { get; init; } = "";
    public string GroupId { get; init; } = "";
    public string Question { get; init; } = "";
    public string Owner { get; init; } = "";
    public string? EvidenceRef { get; init; }
    public string CreatedBy { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; }
    public List<DevReviewComment> Comments { get; init; } = [];
    public bool Resolved { get; init; }
    public string? Resolution { get; init; }
    public string? ResolvedBy { get; init; }
    public DateTimeOffset? ResolvedAt { get; init; }
}

public sealed record DevReviewComment(string Text, string By, DateTimeOffset At);

/// <summary>A group the review plan covers, as it was when the plan was made or last reviewed.</summary>
public sealed record DevReviewPlanGroup(string GroupId, string Module, string DisplayName, int Tests, string EvidenceFingerprint);

/// <summary>The content of a developer-test review plan (stored with the plan; the evidence itself is read from the source snapshot).</summary>
public sealed record DevReviewPlanContent
{
    public Guid SnapshotId { get; init; }
    public string SnapshotFingerprint { get; init; } = "";
    public int RuleVersion { get; init; }
    public List<string> Modules { get; init; } = [];
    public List<DevReviewPlanGroup> Groups { get; init; } = [];
    public List<DevReviewDecision> Decisions { get; init; } = [];
    public List<DevReviewFollowUp> FollowUps { get; init; } = [];
    public List<DevReviewClarification> Clarifications { get; init; } = [];
}

/// <summary>A group of a review plan as shown: its decision, and whether the current source version asks for a new review.</summary>
public sealed record DevReviewPlanGroupState(DevReviewPlanGroup Planned, DevReviewGroup? Current, DevReviewDecision? Decision, bool NeedsReassessment, string? ReassessmentReason,
    List<DevReviewFollowUp> FollowUps, List<DevReviewClarification> Clarifications, List<DevReviewDecision> History);

public sealed record DevReviewPlanView(Guid PlanId, string PlanName, int Revision, string ProjectKey, DevReviewPlanContent Content, DevReviewModel? Current,
    List<DevReviewPlanGroupState> Groups, DateTimeOffset UpdatedAt, string UpdatedBy)
{
    /// <summary>2026-12-09: test classes in the current source version that the review does not hold (added since it was made), in the engine's
    /// order. Shown so a newer import's tests are not silently missing from the review; nothing is added to the plan by itself.</summary>
    public List<DevReviewGroup> NewGroups { get; init; } = [];
}

public sealed record DevReviewPlanSummary(Guid PlanId, string PlanName, int Revision, int Groups, int Reviewed, int PossibleGaps, int OpenClarifications, DateTimeOffset UpdatedAt);

public sealed record CreateDevReviewPlanRequest(string ProjectKey, Guid SnapshotId, List<string>? Modules, string? PlanName);
public sealed record DevReviewDecisionRequest(int BaseRevision, string GroupId, DevReviewStatus Status, string? Rationale);
/// <param name="Kind">Manual / Technical = a new draft case in the target plan; Linked = link the existing case <paramref name="LinkCaseId"/>.</param>
public sealed record DevReviewFollowUpRequest(int BaseRevision, string GroupId, Guid TargetPlanId, int TargetPlanRevision, string Title, string? Purpose, string Kind, string? LinkCaseId = null);
/// <summary>2026-12-09: add test classes that are new in <paramref name="SnapshotId"/> (a newer import of the same project) to the review.</summary>
public sealed record DevReviewAddGroupsRequest(int BaseRevision, Guid SnapshotId, List<string> GroupIds);
public sealed record DevReviewClarificationRequest(int BaseRevision, string GroupId, string Question, string Owner, string? EvidenceRef);
/// <param name="Resolution">Set to resolve the clarification; <paramref name="Comment"/> adds a comment.</param>
public sealed record DevReviewClarificationUpdate(int BaseRevision, string? Comment, string? Resolution);
