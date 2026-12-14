using BirkNext.Readiness;

namespace BirkNext.MarkdownDiagnostics;

/// <summary>
/// 2026-12-14 (Explorer Text Coverage overhaul): <see cref="Limited"/> is appended (numbers of the older values are unchanged). It means «nothing
/// failed, but a stage could not be checked» (render without browser evidence), which «Partial» wrongly reported as partial coverage.
/// </summary>
public enum DiagnosticStatus { Pass, Partial, Unsupported, Fail, NotRun, Limited }
public enum CoverageClassification { RepresentedDirectly, RepresentedStructurally, IntentionallyIgnored, Unsupported, Missing }
public enum CoverageEvidenceStatus { Present, Absent, NotVerified, NotApplicable }
public enum ProjectionRenderExecutionStatus { Completed, Unavailable }
public sealed record ProjectionRenderVerification(
    string ArtifactRole,
    string ExpectedDocumentId,
    string? ActualDocumentId,
    string Route,
    ProjectionRenderExecutionStatus ExecutionStatus,
    IReadOnlyList<string> ExpectedProjectionIds,
    IReadOnlyList<string> FoundProjectionIds,
    IReadOnlyList<string> MissingProjectionIds,
    IReadOnlyList<string> DuplicateProjectionIds,
    IReadOnlyList<string> UnexpectedProjectionIds,
    string? UnavailableReason = null)
{
    public static ProjectionRenderVerification Compare(string role, string expectedDocumentId, string actualDocumentId, string route,
        IEnumerable<string> expectedProjectionIds, IEnumerable<string> observedProjectionIds)
    {
        if (!IsSafeId(expectedDocumentId))
            return Unavailable(role, expectedDocumentId, route, expectedProjectionIds, "ExpectedDocumentIdentityInvalid");
        if (!IsSafeId(actualDocumentId))
            return Unavailable(role, expectedDocumentId, route, expectedProjectionIds, "DocumentIdentityUnavailable");
        if (!string.Equals(expectedDocumentId, actualDocumentId, StringComparison.Ordinal))
            return Unavailable(role, expectedDocumentId, route, expectedProjectionIds, "DocumentMismatch", actualDocumentId);

        var expected = expectedProjectionIds.Where(IsSafeId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var observed = observedProjectionIds.Where(IsSafeId).ToArray();
        var counts = observed.GroupBy(id => id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var expectedSet = expected.ToHashSet(StringComparer.Ordinal);
        return new(role, expectedDocumentId, actualDocumentId, route, ProjectionRenderExecutionStatus.Completed, expected,
            expected.Where(id => counts.ContainsKey(id)).ToArray(),
            expected.Where(id => !counts.ContainsKey(id)).ToArray(),
            counts.Where(pair => pair.Value > 1).Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray(),
            counts.Keys.Where(id => !expectedSet.Contains(id)).Order(StringComparer.Ordinal).ToArray());
    }

    public static ProjectionRenderVerification Unavailable(string role, string expectedDocumentId, string route,
        IEnumerable<string> expectedProjectionIds, string reason, string? actualDocumentId = null) =>
        new(role, IsSafeId(expectedDocumentId) ? expectedDocumentId : "", IsSafeId(actualDocumentId) ? actualDocumentId : null,
            route, ProjectionRenderExecutionStatus.Unavailable,
            expectedProjectionIds.Where(IsSafeId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            [], [], [], [], string.IsNullOrWhiteSpace(reason) ? "Browser evidence was unavailable." : reason);

    private static bool IsSafeId(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
public sealed record DiagnosticScenario(string Id, string Name, DiagnosticStatus Status, string Summary, string Expected,
    string Observed, long DurationMilliseconds = 0, IReadOnlyList<string>? Details = null);
public sealed record ContentIntegrityDocument(string DisplayName, string ArtifactRole, string SafeRelativePath,
    long ArchiveBytes, int ArchiveChars, int ArchiveLines, string ArchiveSha256, string ArchiveCanonicalSha256,
    long StoredBytes, int StoredChars, int StoredLines, string StoredSha256, string StoredCanonicalSha256,
    bool ExactMatch, bool CanonicalMatch, string RawImportStatus, bool ParserReachedEof, int ParserConsumedChars,
    int ParserConsumedLines, int LastProcessedLine, string? LastProcessedHeading, IReadOnlyList<string> ParserWarnings,
    bool StartMarkerPreserved, bool MiddleMarkerPreserved, bool EndMarkerPreserved, bool PotentialTruncation, DiagnosticStatus Status,
    // 2026-12-14 (Content Integrity overhaul), appended so older answers still read: where the document came from (samples, the acceptance
    // ZIP or the current project, see ExplorerCoverageOrigins); whether the bounded import reader read it at all (a document it skipped was
    // never compared, so it is «not checked», not «Partial»); whether its ZIP bytes were compared (the current project has no ZIP in the
    // browser); and whether the Explorer extractor of its role read it to the end (null: not an Explorer document).
    string SourceOrigin = "BuiltInFixture", bool ReadByImport = true, bool ArchiveCompared = true, bool? ExtractorCompleted = null);
public sealed record ContentIntegrityRun(Guid RunId, DateTimeOffset StartedAt, DateTimeOffset CompletedAt,
    DiagnosticStatus OverallStatus, IReadOnlyList<ContentIntegrityDocument> Documents,
    bool RealProjectFixtureUsed = false, DiagnosticStatus RealFixtureStatus = DiagnosticStatus.NotRun, string? RealFixtureNote = null,
    DiagnosticStatus CurrentProjectStatus = DiagnosticStatus.NotRun, string? CurrentProjectNote = null)
{
    public int MarkdownFilesChecked => Documents.Count;
    public int ExactImportMatches => Documents.Count(d => d.ExactMatch);
    public int CanonicalMatches => Documents.Count(d => d.CanonicalMatch);
    public int ParserEofReached => Documents.Count(d => d.ParserReachedEof);
    /// <summary>
    /// Warnings of the Markdown reader and the Explorers. 2026-12-14: the note that a file was Windows-1252 (same text, stored as UTF-8) and the
    /// reason a file was not read by the import used to be counted as parser warnings too.
    /// </summary>
    public int ParserWarnings => Documents.Where(d => d.ReadByImport).Sum(d => d.ParserWarnings.Count(w => !w.Contains(", not UTF-8;", StringComparison.Ordinal)));
    public int PotentialTruncations => Documents.Count(d => d.PotentialTruncation);
}

/// <summary>The body of a content-integrity run that also checks the current project (one document per Explorer role).</summary>
public sealed record ContentIntegrityRequest(IReadOnlyList<ExplorerCoverageSourceDocument>? CurrentProjectDocuments = null);

/// <summary>
/// 2026-12-14 (Content Integrity overhaul; user rule: a status is never greener and never redder than its details): ONE place decides the
/// status of a content-integrity document or run, through the shared readiness engine. Facts: text the import changed (the ZIP text and the
/// stored text differ after line-ending/BOM normalisation) or a file the Markdown reader or its Explorer did not read to the end is a Blocker
/// (Fail); a file the bounded import reader skipped, a file whose ZIP bytes could not be compared (current project), or an unclosed code fence
/// (the rest of the file is read as code) is a Limit (Limited, named); the same text with other bytes (line endings, BOM, Windows-1252 stored
/// as UTF-8) is Info; the rest is Ok. Nothing checked is a Limit, never a pass.
/// </summary>
public static class ContentIntegrityAssessment
{
    public const string Area = "content-integrity";
    /// <summary>The start of the tokenizer's unclosed-fence warning.</summary>
    public const string UnclosedFenceWarning = "Unclosed fenced code block";

    /// <summary>The ZIP text and the imported text differ (after line-ending and BOM normalisation).</summary>
    public static bool Changed(ContentIntegrityDocument d) => d.ReadByImport && d.ArchiveCompared && !d.CanonicalMatch;
    /// <summary>The Markdown reader or the Explorer of the file's role stopped before the end.</summary>
    public static bool NotReadToEnd(ContentIntegrityDocument d) => d.ReadByImport && !d.ParserReachedEof;
    /// <summary>The Explorer extractor of the file's role stopped (a subset of <see cref="NotReadToEnd"/>).</summary>
    public static bool ExplorerStopped(ContentIntegrityDocument d) => d.ReadByImport && d.ExtractorCompleted == false;
    /// <summary>The bounded import reader skipped the file (size or count limit): nothing about it was checked.</summary>
    public static bool NotRead(ContentIntegrityDocument d) => !d.ReadByImport;
    /// <summary>The imported text was read, but there was no ZIP to compare it with.</summary>
    public static bool NotCompared(ContentIntegrityDocument d) => d.ReadByImport && !d.ArchiveCompared;
    /// <summary>The file has an unclosed code fence: the reader reached the end, but read the rest of the file as code.</summary>
    public static bool UnclosedFence(ContentIntegrityDocument d) => d.ParserWarnings.Any(w => w.StartsWith(UnclosedFenceWarning, StringComparison.Ordinal));
    /// <summary>The same text with other bytes (line endings, byte-order mark or encoding).</summary>
    public static bool SameTextOtherBytes(ContentIntegrityDocument d) => d.ReadByImport && d.ArchiveCompared && d.CanonicalMatch && !d.ExactMatch;
    /// <summary>The archive was Windows-1252 (or another non-UTF-8 encoding) and the import stored the same text as UTF-8.</summary>
    public static bool ReEncoded(ContentIntegrityDocument d) => d.ParserWarnings.Any(w => w.Contains(", not UTF-8;", StringComparison.Ordinal));

    public static IReadOnlyList<ReadinessFact> Facts(ContentIntegrityDocument d) => Facts([d]);

    public static IReadOnlyList<ReadinessFact> Facts(IEnumerable<ContentIntegrityDocument> documents)
    {
        var docs = documents.ToList();
        var facts = new List<ReadinessFact>();
        if (docs.Count == 0)
            return [ReadinessFact.Limit(Area, "No file was checked", "there was no Markdown file to compare")];
        var changed = docs.Count(Changed);
        var cut = docs.Count(NotReadToEnd);
        var notRead = docs.Count(NotRead);
        var notCompared = docs.Count(NotCompared);
        var fence = docs.Count(UnclosedFence);
        var otherBytes = docs.Count(SameTextOtherBytes);
        if (changed > 0)
            facts.Add(ReadinessFact.Blocker(Area, $"{Files(changed)} changed by the import", "the imported text differs from the ZIP text"));
        if (cut > 0)
            facts.Add(ReadinessFact.Blocker(Area, $"{Files(cut)} not read to the end", "the Markdown reader or the Explorer stopped before the end of the file"));
        if (notRead > 0)
            facts.Add(ReadinessFact.Limit(Area, $"{Files(notRead)} not read by the import", "skipped by the import reader's size or count limit, so not compared"));
        if (notCompared > 0)
            facts.Add(ReadinessFact.Limit(Area, $"ZIP not compared for {Files(notCompared)}", "the browser holds the imported text only, not the ZIP"));
        if (fence > 0)
            facts.Add(ReadinessFact.Limit(Area, $"{Files(fence)} with an unclosed code fence", "read to the end, but everything after the fence is read as code"));
        if (otherBytes > 0)
            facts.Add(ReadinessFact.Info(Area, $"{Files(otherBytes)} with the same text in other bytes", "line endings, byte-order mark or encoding differ; the text is the same"));
        if (facts.All(f => f.Kind == ReadinessFactKind.Info))
            facts.Add(ReadinessFact.Ok(Area, "Every file imported unchanged and read to the end"));
        return facts;
    }

    public static ReadinessEvaluation Evaluate(ContentIntegrityDocument d) => ReadinessEngine.Evaluate(Facts(d));
    public static ReadinessEvaluation Evaluate(IEnumerable<ContentIntegrityDocument> documents) => ReadinessEngine.Evaluate(Facts(documents));

    public static DiagnosticStatus Status(ContentIntegrityDocument d) => ExplorerCoverageAssessment.Status(Evaluate(d));
    public static DiagnosticStatus Status(IEnumerable<ContentIntegrityDocument> documents) => ExplorerCoverageAssessment.Status(Evaluate(documents));

    private static string Files(int n) => n == 1 ? "1 file" : $"{n} files";
}
public sealed record ExplorerCoverageBlock(string BlockId, int StartLine, int EndLine, string BlockType, string SourceFingerprint,
    string Preview, CoverageClassification Classification, string? Destination, string Reason, string? RuleId = null,
    CoverageEvidenceStatus SourceEvidence = CoverageEvidenceStatus.Present,
    CoverageEvidenceStatus ParserEvidence = CoverageEvidenceStatus.NotVerified,
    CoverageEvidenceStatus ExtractorEvidence = CoverageEvidenceStatus.NotVerified,
    CoverageEvidenceStatus PageModelEvidence = CoverageEvidenceStatus.NotVerified,
    CoverageEvidenceStatus RenderEvidence = CoverageEvidenceStatus.NotVerified,
    string? RootCause = null,
    IReadOnlyList<string>? ProjectionIds = null);
public sealed record ExplorerCoverageDocument(string ArtifactRole, string DisplayName, int SourceBlockCount,
    int RepresentedDirectlyCount, int RepresentedStructurallyCount, int IntentionallyIgnoredCount,
    int UnsupportedCount, int MissingCount, DiagnosticStatus Status, IReadOnlyList<ExplorerCoverageBlock> Blocks,
    IReadOnlyList<ProjectionRenderVerification>? RenderVerifications = null,
    string? ExpectedDocumentId = null,
    string SourceOrigin = "BuiltInFixture");
public static class ExplorerCoverageRenderEvidence
{
    /// <summary>Attaches browser evidence to existing structured source accounting; direct blocks remain unverified.</summary>
    public static ExplorerCoverageDocument Apply(ExplorerCoverageDocument document, ProjectionRenderVerification verification)
    {
        if (!string.Equals(document.ArtifactRole, verification.ArtifactRole, StringComparison.Ordinal))
            verification = ProjectionRenderVerification.Unavailable(document.ArtifactRole, verification.ExpectedDocumentId,
                verification.Route, verification.ExpectedProjectionIds, "Browser evidence role did not match the coverage document.", verification.ActualDocumentId);
        else if (string.IsNullOrWhiteSpace(document.ExpectedDocumentId) ||
                 !string.Equals(document.ExpectedDocumentId, verification.ExpectedDocumentId, StringComparison.Ordinal))
            verification = ProjectionRenderVerification.Unavailable(document.ArtifactRole, document.ExpectedDocumentId ?? "",
                verification.Route, verification.ExpectedProjectionIds, "ExpectedDocumentIdentityMismatch", verification.ActualDocumentId);

        if (verification.ExecutionStatus != ProjectionRenderExecutionStatus.Completed)
            return document with { RenderVerifications = (document.RenderVerifications ?? []).Append(verification).ToArray() };

        var found = verification.FoundProjectionIds.ToHashSet(StringComparer.Ordinal);
        var duplicates = verification.DuplicateProjectionIds.ToHashSet(StringComparer.Ordinal);
        var blocks = document.Blocks.Select(block =>
        {
            if (block.Classification != CoverageClassification.RepresentedStructurally || block.ProjectionIds is not { Count: > 0 } ids)
                return block;
            var absent = ids.Where(id => !found.Contains(id)).Distinct(StringComparer.Ordinal).ToArray();
            if (absent.Length > 0)
                return block with
                {
                    RenderEvidence = CoverageEvidenceStatus.Absent,
                    RootCause = "RenderProjectionMissing"
                };
            if (ids.Any(duplicates.Contains))
                return block with { RenderEvidence = CoverageEvidenceStatus.Present, RootCause = "DuplicateRenderProjection" };
            return block with { RenderEvidence = CoverageEvidenceStatus.Present, RootCause = null };
        }).ToArray();
        // 2026-12-14: the status is decided again from the updated blocks by the shared assessment. It used to keep the old status, so a
        // document whose every block was then seen in the browser still said «Partial».
        var updated = document with
        {
            Blocks = blocks,
            RenderVerifications = (document.RenderVerifications ?? []).Append(verification).ToArray(),
        };
        return updated with { Status = ExplorerCoverageAssessment.Status(updated) };
    }
}

/// <summary>Where a coverage document came from.</summary>
public static class ExplorerCoverageOrigins
{
    /// <summary>The generated sample documents that always run.</summary>
    public const string BuiltInFixture = "BuiltInFixture";
    /// <summary>A project ZIP set in the API's configuration (ProjectCompatibility:AcceptanceArchivePath).</summary>
    public const string ConfiguredArchive = "ConfiguredArchive";
    /// <summary>The Markdown documents of the project imported into this browser session, sent with the run.</summary>
    public const string CurrentProject = "CurrentProject";
}

/// <summary>One document of the current project, sent with «Check the current project». Role is one of <see cref="ExplorerCoverageAssessment.Roles"/>.</summary>
public sealed record ExplorerCoverageSourceDocument(string ArtifactRole, string DisplayName, string Text);

/// <summary>The body of a coverage run that also checks the current project.</summary>
public sealed record ExplorerCoverageRequest(IReadOnlyList<ExplorerCoverageSourceDocument>? CurrentProjectDocuments = null);

/// <summary>
/// 2026-12-14 (Explorer Text Coverage overhaul; user rule: a status is never greener and never redder than its details): ONE place decides the
/// status of a coverage document or run, through the shared readiness engine. Facts: a missing block, a block the browser did not show, or a
/// block shown twice is a Blocker (Fail); a represented block whose browser stage was not checked, or unexpected projections in the page, is a
/// Limit (Limited — nothing failed, a stage was not checked); unsupported and ignored blocks are Info with their reasons; the rest is Ok (Pass).
/// </summary>
public static class ExplorerCoverageAssessment
{
    public const string Area = "coverage";
    /// <summary>The Explorer roles a document can have.</summary>
    public static readonly IReadOnlyList<string> Roles = ["Specification", "Constitution", "Plan", "Tasks", "Data Model"];
    /// <summary>Largest current-project document accepted (characters).</summary>
    public const int MaxCurrentProjectChars = 2_000_000;

    private static bool Represented(ExplorerCoverageBlock b) =>
        b.Classification is CoverageClassification.RepresentedDirectly or CoverageClassification.RepresentedStructurally;

    /// <summary>Represented blocks whose browser stage was not checked (no browser evidence, or no block-level identity).</summary>
    public static int RenderNotChecked(ExplorerCoverageDocument d) => d.Blocks.Count(b => Represented(b) && b.RenderEvidence == CoverageEvidenceStatus.NotVerified);
    /// <summary>Represented blocks the browser was checked for and did not show.</summary>
    public static int RenderMissing(ExplorerCoverageDocument d) => d.Blocks.Count(b => b.RenderEvidence == CoverageEvidenceStatus.Absent);
    /// <summary>Blocks the browser showed more than once.</summary>
    public static int RenderDuplicated(ExplorerCoverageDocument d) => d.Blocks.Count(b => b.RootCause == "DuplicateRenderProjection");
    /// <summary>Represented blocks the browser was checked for and showed.</summary>
    public static int RenderShown(ExplorerCoverageDocument d) => d.Blocks.Count(b => Represented(b) && b.RenderEvidence == CoverageEvidenceStatus.Present);
    /// <summary>Elements the browser showed that no source block expected.</summary>
    public static int UnexpectedInPage(ExplorerCoverageDocument d) =>
        d.RenderVerifications?.Where(v => v.ExecutionStatus == ProjectionRenderExecutionStatus.Completed).Sum(v => v.UnexpectedProjectionIds.Count) ?? 0;

    /// <summary>The facts of one document.</summary>
    public static IReadOnlyList<ReadinessFact> Facts(ExplorerCoverageDocument d) => Facts([d]);

    /// <summary>The facts of several documents, counted together.</summary>
    public static IReadOnlyList<ReadinessFact> Facts(IEnumerable<ExplorerCoverageDocument> documents)
    {
        var docs = documents.ToList();
        var facts = new List<ReadinessFact>();
        var missing = docs.Sum(d => d.MissingCount);
        var renderMissing = docs.Sum(RenderMissing);
        var duplicated = docs.Sum(RenderDuplicated);
        var notChecked = docs.Sum(RenderNotChecked);
        var unexpected = docs.Sum(UnexpectedInPage);
        var unsupported = docs.Sum(d => d.UnsupportedCount);
        var ignored = docs.Sum(d => d.IntentionallyIgnoredCount);
        if (missing > 0)
            facts.Add(ReadinessFact.Blocker(Area, $"{Blocks(missing)} missing", "supported text that has no place in the Explorer"));
        if (renderMissing > 0)
            facts.Add(ReadinessFact.Blocker(Area, $"{Blocks(renderMissing)} not shown in the browser", "the Explorer page model has them, the rendered page does not"));
        if (duplicated > 0)
            facts.Add(ReadinessFact.Blocker(Area, $"{Blocks(duplicated)} shown twice in the browser"));
        if (notChecked > 0)
            facts.Add(ReadinessFact.Limit(Area, "Render not checked", $"no browser evidence for {Blocks(notChecked)}"));
        if (unexpected > 0)
            facts.Add(ReadinessFact.Limit(Area, $"{unexpected} unexpected {(unexpected == 1 ? "element" : "elements")} in the page", "the browser showed projections no source block expects"));
        if (unsupported > 0)
            facts.Add(ReadinessFact.Info(Area, $"{Blocks(unsupported)} not supported", "the Explorer does not model this kind of text; each row says why"));
        if (ignored > 0)
            facts.Add(ReadinessFact.Info(Area, $"{Blocks(ignored)} ignored", "layout only (separators and code fences), no content"));
        if (facts.All(f => f.Kind == ReadinessFactKind.Info))
            facts.Add(ReadinessFact.Ok(Area, "Every block reaches the Explorer"));
        return facts;
    }

    public static ReadinessEvaluation Evaluate(ExplorerCoverageDocument d) => ReadinessEngine.Evaluate(Facts(d));
    public static ReadinessEvaluation Evaluate(IEnumerable<ExplorerCoverageDocument> documents) => ReadinessEngine.Evaluate(Facts(documents));

    /// <summary>The engine's state as a diagnostic status: Not ready → Fail, Ready with limits → Limited, Ready → Pass.</summary>
    public static DiagnosticStatus Status(ReadinessEvaluation evaluation) => evaluation.State switch
    {
        ReadinessState.NotReady => DiagnosticStatus.Fail,
        ReadinessState.ReadyWithLimits => DiagnosticStatus.Limited,
        _ => DiagnosticStatus.Pass,
    };

    public static DiagnosticStatus Status(ExplorerCoverageDocument d) => Status(Evaluate(d));
    public static DiagnosticStatus Status(IEnumerable<ExplorerCoverageDocument> documents) => Status(Evaluate(documents));

    /// <summary>Why a current-project request cannot run; null when it can. At most one document per role, each within the size limit.</summary>
    public static string? Validate(IReadOnlyList<ExplorerCoverageSourceDocument>? documents)
    {
        if (documents is null || documents.Count == 0) return "No documents of the current project were sent.";
        if (documents.Count > Roles.Count) return $"At most {Roles.Count} documents (one per Explorer role) can be checked.";
        if (documents.Any(d => d is null || !Roles.Contains(d.ArtifactRole))) return "Each document needs one of the Explorer roles: " + string.Join(", ", Roles) + ".";
        if (documents.GroupBy(d => d.ArtifactRole).Any(g => g.Count() > 1)) return "Each Explorer role can be sent once.";
        if (documents.Any(d => string.IsNullOrEmpty(d.Text))) return "A document without text cannot be checked.";
        if (documents.Any(d => d.Text.Length > MaxCurrentProjectChars)) return $"A document is larger than {MaxCurrentProjectChars:N0} characters.";
        return null;
    }

    /// <summary>A display name safe to return: the file name only, at most 120 characters; the role when there is none.</summary>
    public static string SafeDisplayName(string? name, string role)
    {
        var file = (name ?? "").Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
        if (string.IsNullOrEmpty(file)) return role;
        return file.Length <= 120 ? file : file[..117] + "...";
    }

    private static string Blocks(int n) => n == 1 ? "1 block" : $"{n} blocks";
}

public sealed record ExplorerCoverageRun(Guid RunId, DateTimeOffset StartedAt, DateTimeOffset CompletedAt,
    DiagnosticStatus OverallStatus, IReadOnlyList<ExplorerCoverageDocument> Documents,
    bool RealProjectFixtureUsed = false, DiagnosticStatus RealFixtureStatus = DiagnosticStatus.NotRun, string? RealFixtureNote = null,
    DiagnosticStatus CurrentProjectStatus = DiagnosticStatus.NotRun, string? CurrentProjectNote = null);
