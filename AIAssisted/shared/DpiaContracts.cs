using System.Text.Json.Serialization;

namespace BirkNext.TestPlanning;

// ── DPIA explorer (2026-12-06) ─────────────────────────────────────────────────────────────────────────────────────────────────────────────
// The DPIA and risk documents an import contains — a DPIA assembled from its source JSON (dpia-kilder/del1.json, del2.json, vedlegg1.json:
// the format of the bufdir-dpia skill), a DPIA review (findings DP-01 …), and ROS or risk analyses in Markdown — read at import, kept per
// project, and shown in the DPIA explorer. Only what the documents say is shown; nothing is inferred about the implementation.

/// <summary>What a DPIA or risk document is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DpiaDocumentKind
{
    /// <summary>A DPIA from its source JSON (Del 1 initial assessment, Del 2 full assessment, Vedlegg 1 risk analysis).</summary>
    Assessment,
    /// <summary>A review of a DPIA (findings with severity and status).</summary>
    Review,
    /// <summary>A ROS or risk analysis in Markdown.</summary>
    RiskAnalysis,
}

/// <summary>One choice in the explorer's document box.</summary>
public sealed record DpiaSourceSummary(string Id, string Title, DpiaDocumentKind Kind, List<string> Paths, int Risks, int Findings, int OpenQuestions, int Clarifications);

/// <summary>A block of a DPIA section: a paragraph, a note, question/answer rows or a table.</summary>
public sealed record DpiaBlock
{
    public string Type { get; init; } = "p";
    public string? Text { get; init; }
    public List<string>? Columns { get; init; }
    public List<List<string>>? Rows { get; init; }
}

public sealed record DpiaSection(string Part, string Heading, int Level, List<DpiaBlock> Blocks);

public sealed record DpiaQuestion(string Part, string Text);

/// <summary>A risk of the risk analysis, scored before (S, K) and after the measures (S2, K2): probability × consequence, each 1–5.</summary>
public sealed record DpiaRisk
{
    public string Id { get; init; } = "";
    public string Scenario { get; init; } = "";
    public string Area { get; init; } = "";
    public string? Detail { get; init; }
    public string? Activities { get; init; }
    public string? Affected { get; init; }
    public string? Principles { get; init; }
    public string? Consequences { get; init; }
    public string? ExistingMeasures { get; init; }
    public string? NewMeasures { get; init; }
    public int S { get; init; }
    public int K { get; init; }
    public int S2 { get; init; }
    public int K2 { get; init; }
    /// <summary>The identifiers the risk refers to (DEC-…, ROS-…, OQ-…).</summary>
    public List<string> References { get; init; } = [];
    /// <summary>The risk engine's check of the measures against the import's source (null when the import had no source to check).</summary>
    public DpiaRiskEvidence? Evidence { get; init; }
}

// ── Risk engine (2026-12-06) ───────────────────────────────────────────────────────────────────────────────────────────────────────────────
// Each measure of a risk is checked against the source of the same import: a measure that names a technical control (access control, screening,
// logging without identities, encryption, secrets, passwordless sign-in, deletion, audit trail, schema validation, checksums, pseudonyms) is
// Verified when the control is in production code AND in tests, Partial when only one of them is found, Not found when neither is, and Contradicts
// when deployable source does the opposite (a key in deployable configuration, an identity number written to a log). Organisational measures and
// points the document marks [AVKLARES …] are Not checkable. The evidence-adjusted residual risk credits a documented reduction only as far as the
// source supports it; it never goes beyond what the document scored (never below the documented after-score, never above the before-score).

/// <summary>What the source says about a measure or a control.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DpiaEvidenceStatus
{
    /// <summary>In production code and in tests.</summary>
    Verified,
    /// <summary>In production code or in tests, not both.</summary>
    Partial,
    /// <summary>Neither in production code nor in tests.</summary>
    NotFound,
    /// <summary>Deployable source does the opposite.</summary>
    Contradicts,
    /// <summary>Organisational, a decision still to make, or outside this source.</summary>
    NotCheckable,
}

/// <summary>A place in the source: path and line, with the line's text (values of keys, passwords and tokens are never shown).</summary>
public sealed record DpiaEvidenceRef(string Path, int Line, string Text);

/// <summary>One technical control a measure names, and where the source has it (the first line per file, at most five files per list).</summary>
public sealed record DpiaControlCheck
{
    public string Control { get; init; } = "";
    public string Label { get; init; } = "";
    public DpiaEvidenceStatus Status { get; init; }
    public string Reason { get; init; } = "";
    public int CodeFiles { get; init; }
    public int TestFiles { get; init; }
    public int AgainstFiles { get; init; }
    public List<DpiaEvidenceRef> Code { get; init; } = [];
    public List<DpiaEvidenceRef> Tests { get; init; } = [];
    public List<DpiaEvidenceRef> Against { get; init; } = [];
}

/// <summary>One measure of a risk — an existing measure (a sentence) or a new one (a numbered item) — and its check.</summary>
public sealed record DpiaMeasureCheck
{
    /// <summary>«existing» or «new».</summary>
    public string Origin { get; init; } = "new";
    public string Statement { get; init; } = "";
    public string? Owner { get; init; }
    /// <summary>The document says the measure is built («Laget: …»).</summary>
    public bool ClaimedBuilt { get; init; }
    public DpiaEvidenceStatus Status { get; init; }
    public string Reason { get; init; } = "";
    public List<DpiaControlCheck> Controls { get; init; } = [];
}

/// <summary>A risk's measures checked against the source, and the residual risk the evidence supports.</summary>
public sealed record DpiaRiskEvidence
{
    /// <summary>The new measures taken together (Not checkable when none of them can be checked in source).</summary>
    public DpiaEvidenceStatus Status { get; init; }
    /// <summary>Evidence-adjusted probability and consequence after the measures.</summary>
    public int S { get; init; }
    public int K { get; init; }
    public string Reason { get; init; } = "";
    public List<DpiaMeasureCheck> Measures { get; init; } = [];
}

/// <summary>A finding of a DPIA review («DP-05»), with the severity and status its overview table gives.</summary>
public sealed record DpiaFinding
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Summary { get; init; }
    public string? Severity { get; init; }
    public string? Status { get; init; }
    public string? Action { get; init; }
    public string Text { get; init; } = "";
    /// <summary>Risk ids of the assessment the finding names («PV-01»).</summary>
    public List<string> Risks { get; init; } = [];
}

/// <summary>A testplan case that verifies a finding (from BirkNext's plan definitions).</summary>
public sealed record DpiaCaseLink(string FindingId, string PlanKey, string PlanName, string CaseId, string CaseTitle);

public sealed record DpiaDocument
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public DpiaDocumentKind Kind { get; init; }
    public List<string> Paths { get; init; } = [];
    public List<KeyValuePair<string, string>> Meta { get; init; } = [];
    public List<string> Intro { get; init; } = [];
    public List<DpiaSection> Sections { get; init; } = [];
    public List<DpiaQuestion> OpenQuestions { get; init; } = [];
    public List<DpiaRisk> Risks { get; init; } = [];
    public string? ResidualRisk { get; init; }
    public List<DpiaFinding> Findings { get; init; } = [];
    /// <summary>Points the document itself marks as not settled («[AVKLARES …]»).</summary>
    public int Clarifications { get; init; }
    /// <summary>The number of source files the risk engine read (0 = the import had no source; the risks carry no evidence).</summary>
    public int SourceFiles { get; init; }
    /// <summary>Filled when read: the testplan cases that verify the findings.</summary>
    public List<DpiaCaseLink> Cases { get; init; } = [];

    public DpiaSourceSummary Summary() => new(Id, Title, Kind, Paths, Risks.Count, Findings.Count, OpenQuestions.Count, Clarifications);
}

/// <summary>The explorer's choices: whether the latest import was read for DPIA documents (an import before 2026-12-06 was not), and its documents.</summary>
public sealed record DpiaSourceList(bool Captured, DateTimeOffset? CapturedAt, List<DpiaSourceSummary> Documents);

/// <summary>Every DPIA and risk document of a project's latest import.</summary>
public sealed record DpiaProjectSources(string ProjectKey, DateTimeOffset CapturedAt, List<DpiaDocument> Documents);

/// <summary>Bufdir's risk matrix (Vedlegg 1): R = S × K. 1–4 low (green), 5–10 moderate (yellow; 5 is not named and is treated as moderate), 12+ high (red).</summary>
public static class DpiaRiskLevels
{
    public const string Low = "low", Moderate = "moderate", High = "high";

    public static string Of(int s, int k) => (s * k) switch { <= 0 => "none", <= 4 => Low, <= 10 => Moderate, _ => High };

    public static string Label(string level) => level switch { Low => "Lav", Moderate => "Moderat", High => "Høy", _ => "Ikke vurdert" };

    /// <summary>The probability after the measures that the evidence supports: the documented after-score when the new measures are verified,
    /// halfway when they are partly found, the before-score when they are not found or contradicted; unchanged when nothing can be checked.</summary>
    public static int Adjusted(int before, int after, DpiaEvidenceStatus evidence)
    {
        if (after >= before) return after;
        return evidence switch
        {
            DpiaEvidenceStatus.Verified or DpiaEvidenceStatus.NotCheckable => after,
            DpiaEvidenceStatus.Partial => after + (before - after + 1) / 2,
            _ => before,
        };
    }
}
